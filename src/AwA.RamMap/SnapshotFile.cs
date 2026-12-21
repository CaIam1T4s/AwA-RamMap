using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace AwA.RamMap;

// 使用独立扩展名和版本，避免将本项目的统计快照误当作 Sysinternals 的 RMP 文件。
internal static class SnapshotFile
{
    public const string Extension = "awaram";
    private const int Version = 1;
    private const int MaxBytes = 16 * 1024 * 1024;
    internal sealed record Document(string Format, int Version, MemorySnapshot Snapshot,
        byte[]? CompressedPages = null, byte[]? CompressedPageDetails = null, string?[]? PageFilePaths = null);

    public static void Save(string path, MemorySnapshot snapshot, bool overwrite = true)
    {
        if (!Path.GetExtension(path).Equals("." + Extension, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException($"请使用 .{Extension} 扩展名。");

        Validate(snapshot);
        var map = snapshot.PageMap;
        map?.Validate(snapshot);
        var document = new Document("AwA-RamMap", Version, snapshot, Compress(map?.Flags), Compress(map?.Details), map?.FilePaths);
        byte[] data = JsonSerializer.SerializeToUtf8Bytes(document, SnapshotJsonContext.Default.Document);
        if (data.Length > MaxBytes) throw new InvalidDataException("快照超过 16 MiB 上限。");

        // 在同一目录写完再替换，失败时保留已有快照。
        string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllBytes(temporary, data);
            File.Move(temporary, path, overwrite);
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    public static MemorySnapshot Open(string path)
    {
        using var stream = File.OpenRead(path);
        if (stream.Length is <= 0 or > MaxBytes) throw new InvalidDataException("快照为空或超过 16 MiB。");
        Document? document;
        try
        {
            document = JsonSerializer.Deserialize(stream, SnapshotJsonContext.Default.Document);
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException("文件不是有效的 AwA-RamMap 快照。", ex);
        }
        if (document is not { Format: "AwA-RamMap", Version: Version, Snapshot: { } snapshot })
            throw new InvalidDataException("不支持此快照格式或版本。");

        Validate(snapshot);
        if (document.CompressedPages is not { } compressed)
        {
            if (document.CompressedPageDetails is not null || document.PageFilePaths is not null)
                throw new InvalidDataException("快照缺少物理页分类。");
            return snapshot;
        }
        int count = PhysicalPages.ValidateRanges(snapshot);
        var map = new PhysicalPageMap(Decompress(compressed, count), document.CompressedPageDetails is { } details
            ? Decompress(details, checked(count * PhysicalPageMap.DetailBytes)) : null) { FilePaths = document.PageFilePaths };
        map.Validate(snapshot);
        return snapshot with { PageMap = map };
    }

    private static byte[]? Compress(byte[]? data)
    {
        if (data is null) return null;
        using var buffer = new MemoryStream();
        using (var zip = new BrotliStream(buffer, CompressionLevel.Fastest)) zip.Write(data);
        return buffer.ToArray();
    }

    private static byte[] Decompress(byte[] compressed, int size)
    {
        var data = new byte[size];
        using var decoder = new BrotliDecoder();
        var status = decoder.Decompress(compressed, data, out int consumed, out int written);
        if (status != System.Buffers.OperationStatus.Done || consumed != compressed.Length || written != size)
            throw new InvalidDataException("快照中的物理页数据无效。");
        return data;
    }

    private static void Validate(MemorySnapshot snapshot)
    {
        var m = snapshot.Memory;
        if (snapshot.CapturedAt == default || m.PageSize is < 4096 or > 65536 || m.PhysicalTotal <= 0 ||
            m.PhysicalAvailable < 0 || m.PhysicalAvailable > m.PhysicalTotal ||
            new[] { m.PhysicalTotal, m.CommitTotal, m.CommitPeak, m.CommitLimit, m.SystemCache,
                m.KernelTotal, m.KernelPaged, m.KernelNonpaged }.Any(n => n < 0 || n > long.MaxValue / m.PageSize))
            throw new InvalidDataException("快照的内存计数无效。");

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
                    if (entry.Pages <= 0 || pages > long.MaxValue / m.PageSize || !ids.Contains(entry.ProcessId) ||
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
