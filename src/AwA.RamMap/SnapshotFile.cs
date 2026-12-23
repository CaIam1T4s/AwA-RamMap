using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace AwA.RamMap;

// 使用独立扩展名和版本，避免将本项目的统计快照误当作 Sysinternals 的 RMP 文件。
internal static class SnapshotFile
{
    public const string Extension = "awaram";
    private const int MaxMetadata = 64 * 1024 * 1024;
    private const int BlockSize = 1024 * 1024;
    private static ReadOnlySpan<byte> Magic => "AwA-RamMap\u0002"u8;
    internal sealed record Document(string Format, int Version, MemorySnapshot Snapshot,
        byte[]? CompressedPages = null, byte[]? CompressedPageDetails = null, string?[]? PageFilePaths = null,
        byte[]? CompressedPoolInfo = null);

    public static void Save(string path, MemorySnapshot snapshot, bool overwrite = true, Action<string, int>? progress = null)
    {
        if (!Path.GetExtension(path).Equals("." + Extension, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException($"请使用 .{Extension} 扩展名。");

        Validate(snapshot);
        progress?.Invoke("准备写入", 0);
        var map = snapshot.PageMap;
        map?.Validate(snapshot);
        var document = new Document("AwA-RamMap", 2, snapshot, PageFilePaths: map?.FilePaths,
            CompressedPoolInfo: map?.PoolInfo is { } pool ? CompressBlob(pool) : null);
        byte[] metadata = JsonSerializer.SerializeToUtf8Bytes(document, SnapshotJsonContext.Default.Document);
        if (metadata.Length > MaxMetadata) throw new InvalidDataException("快照元数据超过 64 MiB 上限。");

        // 在同一目录写完再替换，失败时保留已有快照。
        string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var writer = new BinaryWriter(new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None)))
            {
                writer.Write(Magic);
                writer.Write(metadata.Length);
                writer.Write(metadata);
                writer.Write((byte)(map is null ? 0 : map.Locations is not null ? 3 : map.HasDetails ? 2 : 1));
                if (map is not null)
                {
                    var buffer = new byte[BrotliEncoder.GetMaxCompressedLength(BlockSize)];
                    WriteColumn(writer, buffer, map.Flags);
                    progress?.Invoke("写入物理页分类", 40);
                    if (map.Details is not null) WriteColumn(writer, buffer, map.Details);
                    progress?.Invoke("写入物理页属性", map.Locations is null ? 70 : 60);
                    if (map.Locations is not null) WriteColumn(writer, buffer, map.Locations);
                    progress?.Invoke("写入物理页位置", 90);
                }
            }
            File.Move(temporary, path, overwrite);
            progress?.Invoke("完成", 100);
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    public static MemorySnapshot Open(string path, Action<string, int>? progress = null)
    {
        using var stream = File.OpenRead(path);
        if (Path.GetExtension(path).Equals(".rmp", StringComparison.OrdinalIgnoreCase))
        {
            var imported = RamMapImport.Open(stream, progress);
            Validate(imported);
            imported.PageMap!.Validate(imported);
            return imported;
        }
        if (stream.Length is <= 0 or > 4L * 1024 * 1024 * 1024) throw new InvalidDataException("快照为空或超过 4 GiB。");
        Document? document;
        try
        {
            Span<byte> prefix = stackalloc byte[Magic.Length];
            if (stream.Read(prefix) == prefix.Length && prefix.SequenceEqual(Magic)) return ReadColumns(stream, progress);
            stream.Position = 0;
            if (stream.Length > 16 * 1024 * 1024) throw new InvalidDataException("旧格式快照超过 16 MiB。");
            document = JsonSerializer.Deserialize(stream, SnapshotJsonContext.Default.Document);
        }
        catch (EndOfStreamException ex)
        {
            throw new InvalidDataException("快照不完整。", ex);
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException("文件不是有效的 AwA-RamMap 快照。", ex);
        }
        if (document is not { Format: "AwA-RamMap", Version: 1, Snapshot: { } snapshot })
            throw new InvalidDataException("不支持此快照格式或版本。");

        Validate(snapshot);
        if (document.CompressedPages is not { } compressed)
        {
            if (document.CompressedPageDetails is not null || document.PageFilePaths is not null)
                throw new InvalidDataException("快照缺少物理页分类。");
            return snapshot with { Source = "awaram" };
        }
        int count = PhysicalPages.ValidateRanges(snapshot);
        if (count > 64 * 1024 * 1024) throw new InvalidDataException("旧格式快照超出物理页限制。");
        var map = new PhysicalPageMap(Decompress(compressed, count), document.CompressedPageDetails is { } details
            ? Decompress(details, checked(count * PhysicalPageMap.DetailBytes)) : null) { FilePaths = document.PageFilePaths };
        map.Validate(snapshot);
        return snapshot with { PageMap = map, Source = "awaram" };
    }

    // 分列分块，避免整份压缩数据及其 Base64 副本同时驻留。
    private static void WriteColumn(BinaryWriter writer, byte[] buffer, ReadOnlySpan<byte> data)
    {
        while (!data.IsEmpty)
        {
            int size = Math.Min(BlockSize, data.Length);
            if (!BrotliEncoder.TryCompress(data[..size], buffer, out int written, quality: 1, window: 20))
                throw new IOException("无法压缩物理页数据。");
            writer.Write(written);
            writer.Write(buffer, 0, written);
            data = data[size..];
        }
    }

    private static MemorySnapshot ReadColumns(Stream stream, Action<string, int>? progress = null)
    {
        using var reader = new BinaryReader(stream, System.Text.Encoding.UTF8, leaveOpen: true);
        int length = reader.ReadInt32();
        if (length is <= 0 or > MaxMetadata || length >= stream.Length - stream.Position)
            throw new InvalidDataException("快照元数据长度无效。");
        var document = JsonSerializer.Deserialize(reader.ReadBytes(length), SnapshotJsonContext.Default.Document);
        if (document is not { Format: "AwA-RamMap", Version: 2, Snapshot: { } snapshot, CompressedPages: null, CompressedPageDetails: null })
            throw new InvalidDataException("不支持此快照格式或版本。");
        Validate(snapshot);
        int columns = reader.ReadByte();
        if (columns > 3 || columns < 2 && document.PageFilePaths is not null) throw new InvalidDataException("快照列无效。");
        if (columns > 0)
        {
            int count = PhysicalPages.ValidateRanges(snapshot);
            var buffer = new byte[BrotliEncoder.GetMaxCompressedLength(BlockSize)];
            var map = new PhysicalPageMap(ReadColumn(count), columns >= 2 ? ReadColumn(count * PhysicalPageMap.DetailBytes) : null)
            {
                FilePaths = document.PageFilePaths,
                Locations = columns == 3 ? ReadColumn(count * PhysicalPageMap.LocationBytes) : null,
                PoolInfo = document.CompressedPoolInfo is { } pool ? DecompressBlob(pool) : null
            };
            map.Validate(snapshot);
            snapshot = snapshot with { PageMap = map };

            byte[] ReadColumn(int size)
            {
                var data = GC.AllocateUninitializedArray<byte>(size);
                for (int i = 0; i < size; i += BlockSize)
                {
                    int compressed = reader.ReadInt32();
                    if (compressed <= 0 || compressed > buffer.Length) throw new InvalidDataException("快照块长度无效。");
                    stream.ReadExactly(buffer.AsSpan(0, compressed));
                    DecodeBlock(buffer.AsSpan(0, compressed), data.AsSpan(i, Math.Min(size - i, BlockSize)));
                    progress?.Invoke("解码物理页", (int)Math.Min(99, stream.Position * 100L / Math.Max(1, stream.Length)));
                }
                return data;
            }
        }
        if (stream.Position != stream.Length) throw new InvalidDataException("快照存在多余数据。");
        return snapshot with { Source = "awaram" };
    }

    private static byte[] CompressBlob(byte[] data)
    {
        using var buffer = new MemoryStream();
        using (var zip = new BrotliStream(buffer, CompressionLevel.Fastest)) zip.Write(data);
        var compressed = buffer.ToArray();
        var result = new byte[sizeof(int) + compressed.Length];
        BitConverter.TryWriteBytes(result, data.Length);
        compressed.CopyTo(result, sizeof(int));
        return result;
    }

    private static byte[] DecompressBlob(byte[] blob)
    {
        if (blob.Length < sizeof(int)) throw new InvalidDataException("快照中的 PoolInfo 数据无效。");
        int size = BitConverter.ToInt32(blob, 0);
        if (size is <= 0 or > 32 * 1024 * 1024) throw new InvalidDataException("快照中的 PoolInfo 长度无效。");
        var data = new byte[size];
        DecodeBlock(blob.AsSpan(sizeof(int)), data);
        return data;
    }

    private static byte[] Decompress(byte[] compressed, int size)
    {
        var data = new byte[size];
        DecodeBlock(compressed, data);
        return data;
    }

    private static void DecodeBlock(ReadOnlySpan<byte> compressed, Span<byte> data)
    {
        using var decoder = new BrotliDecoder();
        var status = decoder.Decompress(compressed, data, out int consumed, out int written);
        if (status != System.Buffers.OperationStatus.Done || consumed != compressed.Length || written != data.Length)
            throw new InvalidDataException("快照中的物理页数据无效。");
    }

    private static void Validate(MemorySnapshot snapshot)
    {
        var m = snapshot.Memory;
        if (snapshot.CapturedAt == default || m.PageSize is < 4096 or > 65536 || m.PhysicalTotal <= 0 ||
            m.PhysicalAvailable < 0 || m.PhysicalAvailable > m.PhysicalTotal ||
            new[] { m.PhysicalTotal, m.CommitTotal, m.CommitPeak, m.CommitLimit, m.SystemCache,
                m.KernelTotal, m.KernelPaged, m.KernelNonpaged }.Any(n => n < 0 || n > long.MaxValue / m.PageSize))
            throw new InvalidDataException("快照的内存计数无效。");

        if (snapshot.RmpStandby is { } levels && (!snapshot.ImportedFromRamMap || levels.Length != 8 ||
            levels.Any(n => n < 0 || n > m.PhysicalTotal) || levels.Sum(n => (decimal)n) > m.PhysicalTotal))
            throw new InvalidDataException("RMP 备用优先级计数无效。");

        if (snapshot.Lists is { } lists && (lists.Standby is not { Length: 8 } ||
            lists.Repurposed is not { Length: 8 } || lists.Repurposed.Any(n => n < 0) ||
            lists.Standby.Any(n => n < 0 || n > m.PhysicalTotal) || lists.Standby.Sum() > m.PhysicalTotal ||
            new[] { lists.Free, lists.Zeroed, lists.Modified, lists.ModifiedNoWrite, lists.Bad }
                .Any(n => n < 0 || n > long.MaxValue / m.PageSize)))
            throw new InvalidDataException("快照的页面列表无效。");

        var ids = new HashSet<int>();
        if (snapshot.Processes is null || snapshot.Processes.Any(p => p is null || p.Id <= 0 || p.SessionId < 0 || !ids.Add(p.Id) ||
            string.IsNullOrEmpty(p.Name) || p.WorkingSet < 0 || p.PrivateBytes < 0 || p.PeakWorkingSet < 0))
            throw new InvalidDataException("快照的进程数据无效。");

        if (snapshot.WorkingSets is { } sets)
        {
            var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var scanned = new HashSet<int>();
            if (sets.Files is null || sets.ScannedProcesses < 0 || sets.ScannedProcesses > ids.Count)
                throw new InvalidDataException("快照的文件采集范围无效。");
            foreach (var file in sets.Files)
            {
                if (file is null || string.IsNullOrWhiteSpace(file.Path) || !paths.Add(file.Path) ||
                    file.Processes is not { Length: > 0 })
                    throw new InvalidDataException("快照中的文件记录无效。");
                var references = new HashSet<int>();
                long pages = 0;
                foreach (var entry in file.Processes)
                {
                    scanned.Add(entry.ProcessId);
                    pages += entry.Pages;
                    if (entry.Pages <= 0 || entry.Views is <= 0 || entry.Views > entry.Pages ||
                        entry.SharedPages is < 0 || entry.SharedPages > entry.Pages ||
                        pages > long.MaxValue / m.PageSize || !ids.Contains(entry.ProcessId) ||
                        !references.Add(entry.ProcessId) || scanned.Count > sets.ScannedProcesses)
                        throw new InvalidDataException("快照的文件工作集无效。");
                }
            }
        }

        var starts = new HashSet<ulong>();
        if (snapshot.Ranges is null || snapshot.Ranges.Any(r => !starts.Add(r.Start) || r.Length == 0 ||
            r.Length - 1 > ulong.MaxValue - r.Start))
            throw new InvalidDataException("快照的物理地址范围无效。");
    }
}

[JsonSourceGenerationOptions(IncludeFields = true, RespectRequiredConstructorParameters = true,
    RespectNullableAnnotations = true, GenerationMode = JsonSourceGenerationMode.Metadata)]
[JsonSerializable(typeof(SnapshotFile.Document))]
internal partial class SnapshotJsonContext : JsonSerializerContext;
