using System.Buffers.Binary;
using System.Globalization;
using System.Xml;

namespace AwA.RamMap;

// RAMMap 1.62 的 amd64 XML 1.0。只读取本文件，不查询本机进程、路径或物理范围。
internal static class RamMapImport
{
    private const long MaxFileBytes = 16L << 30;
    private const int HeaderSize = 192;
    private const int RecordSize = 24;
    private static InvalidDataException Invalid(string section) => new($"RAMMap 快照中的 {section} 无效或不完整。");

    public static MemorySnapshot Open(FileStream stream, Action<string, int>? progress = null)
    {
        if (stream.Length is <= 0 or > MaxFileBytes) throw Invalid("文件长度");
        using var xml = XmlReader.Create(stream, new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = MaxFileBytes,
            IgnoreWhitespace = true, IgnoreComments = true
        });
        try
        {
            if (!xml.IsStartElement("root")) throw new InvalidDataException("RMP 根元素缺失。");
            string? application = xml.GetAttribute("Application");
            string? version = xml.GetAttribute("Version");
            string? architecture = xml.GetAttribute("Architecture");
            if (application != "RamMap") throw new InvalidDataException($"不支持的 RMP 应用：{application ?? "未提供"}。");
            if (version != "1.0") throw new InvalidDataException($"不支持的 RAMMap RMP 版本：{version ?? "未提供"}。");
            if (architecture != "amd64") throw new InvalidDataException($"不支持的 RAMMap RMP 架构：{architecture ?? "未提供"}。");
            xml.ReadStartElement("root");
            var ranges = ReadRanges(xml);
            var owners = new Dictionary<ulong, ushort>();
            var processPfns = new Dictionary<int, HashSet<uint>>();
            var processes = ReadProcesses(xml, owners, processPfns);
            var paths = ReadFiles(xml);
            var pool = xml.IsStartElement("PoolInfo") ? PoolTags.Parse(ReadHex(xml, "PoolInfo", 32 << 20)) : null;
            var states = ReadHex(xml, "ListCounts", 64);
            var uses = ReadHex(xml, "UseCounts", 128);
            var cross = ReadHex(xml, "PageUseCounts", 1024);
            if (states.Length != 64 || uses.Length != 128 || cross.Length != 1024) throw Invalid("汇总表");
            var snapshot = new MemorySnapshot(File.GetLastWriteTime(stream.SafeFileHandle), new PerformanceInfo { PageSize = 4096 },
                null, processes, ranges, null) { ImportedFromRamMap = true, Source = "rammap-rmp",
                PageDataMessage = "物理页来自官方 RAMMap RMP。系统性能计数和工作集未由此格式提供。",
                FileDataMessage = "文件路径来自官方 RMP 的 FileList；当前进程映射工作集未由此格式提供。",
                RmpFormatVersion = version, RmpArchitecture = architecture,
                RmpUseCounts = Words(uses, 16), RmpPageUseCounts = Words(cross, 128) };
            int count = PhysicalPages.ValidateRanges(snapshot);
            if (stream.Length < (HeaderSize + count * (long)RecordSize) * 2) throw Invalid("PfnDatabase 长度");
            var result = ReadDatabase(xml, snapshot, count, owners, processPfns, paths, pool, states, uses, cross, progress);
            xml.ReadEndElement();
            if (xml.MoveToContent() != XmlNodeType.None) throw Invalid("尾部");
            return result;
        }
        catch (XmlException ex) { throw new InvalidDataException($"RAMMap XML 无效（第 {ex.LineNumber} 行）。", ex); }
        catch (OverflowException ex) { throw new InvalidDataException("RAMMap 数值越界。", ex); }
    }

    private static ulong Word(ReadOnlySpan<byte> bytes, int index) => BinaryPrimitives.ReadUInt64LittleEndian(bytes[(index * 8)..]);

    private static PhysicalRange[] ReadRanges(XmlReader xml)
    {
        var raw = ReadHex(xml, "PhysRanges", 16 + 65536 * 16);
        if (raw.Length < 32 || (raw.Length & 15) != 0 || Word(raw, 0) != 2 || Word(raw, 1) != (ulong)(raw.Length / 16 - 1))
            throw Invalid("PhysRanges");
        var ranges = new PhysicalRange[raw.Length / 16 - 1];
        for (int i = 0; i < ranges.Length; i++)
            ranges[i] = new(checked(Word(raw, 2 + 2 * i) * 4096), checked(Word(raw, 3 + 2 * i) * 4096));
        return ranges;
    }

    private static ulong Key(XmlReader xml) => long.TryParse(xml.GetAttribute("Key"), NumberStyles.AllowLeadingSign,
        CultureInfo.InvariantCulture, out long value) && value != 0 ? unchecked((ulong)value) : throw Invalid("Key");

    private static ProcessMemory[] ReadProcesses(XmlReader xml, Dictionary<ulong, ushort> owners,
        Dictionary<int, HashSet<uint>> processPfns)
    {
        var result = new List<ProcessMemory>();
        if (!xml.IsStartElement("ProcessList")) throw Invalid("ProcessList");
        bool empty = xml.IsEmptyElement;
        xml.ReadStartElement();
        if (empty) return [];
        while (xml.IsStartElement("Process"))
        {
            if (result.Count == ushort.MaxValue || xml.GetAttribute("Name") is not { Length: > 0 and <= 32767 } name ||
                !int.TryParse(xml.GetAttribute("ProcessId"), out int pid) || pid <= 0 ||
                !uint.TryParse(xml.GetAttribute("SessionId"), out uint session) ||
                !owners.TryAdd(Key(xml) & 0xffffffffffffUL, (ushort)(result.Count + 1))) throw Invalid("Process");
            int processIndex = result.Count;
            result.Add(new(name, pid, 0, 0, 0, session == uint.MaxValue ? null : checked((int)session)));
            if (!xml.IsStartElement("Process")) throw Invalid("Process");
            bool emptyProcess = xml.IsEmptyElement;
            xml.ReadStartElement();
            if (!emptyProcess)
            {
                if (!xml.IsStartElement("PFNs")) throw Invalid("Process PFNs");
                byte[] raw = ReadHex(xml, "PFNs", 256 * 1024 * 1024);
                if ((raw.Length & 3) != 0) throw Invalid("Process PFNs");
                var values = new HashSet<uint>();
                for (int i = 0; i < raw.Length; i += 4)
                {
                    uint value = BinaryPrimitives.ReadUInt32LittleEndian(raw.AsSpan(i));
                    if (value >= 64 * 1024 * 1024 || !values.Add(value)) throw Invalid("重复或越界 Process PFN");
                }
                processPfns[processIndex] = values;
                xml.ReadEndElement();
            }
        }
        xml.ReadEndElement();
        return [.. result];
    }

    private static Dictionary<ulong, string> ReadFiles(XmlReader xml)
    {
        var paths = new Dictionary<ulong, string>();
        if (!xml.IsStartElement("FileList")) throw Invalid("FileList");
        bool empty = xml.IsEmptyElement;
        xml.ReadStartElement();
        if (empty) return paths;
        long chars = 0;
        while (xml.IsStartElement("File"))
        {
            if (paths.Count >= 1_000_000 || xml.GetAttribute("Path") is not { Length: > 0 and <= 32767 } path ||
                (chars += path.Length) > 64 * 1024 * 1024 || !paths.TryAdd(Key(xml), path)) throw Invalid("File");
            xml.Skip();
        }
        xml.ReadEndElement();
        return paths;
    }

    private static MemorySnapshot ReadDatabase(XmlReader xml, MemorySnapshot snapshot, int count,
        Dictionary<ulong, ushort> owners, Dictionary<int, HashSet<uint>> processPfns,
        Dictionary<ulong, string> paths, PoolTags? pool,
        byte[] states, byte[] uses, byte[] cross, Action<string, int>? progress)
    {
        if (!xml.IsStartElement("PfnDatabase")) throw Invalid("PfnDatabase");
        var buffer = new byte[8192 * RecordSize];
        ReadExactly(HeaderSize);
        if (Word(buffer, 0) != 0x100000001UL || Word(buffer, 1) != (ulong)count) throw Invalid("PfnDatabase 头");
        // 旧版导出器只写了累计重新分配计数，未填列表头时回退到逐页统计。
        long[]? sampledStandby = Enumerable.Range(2, 13).Any(i => Word(buffer, i) != 0)
            ? [.. Enumerable.Range(7, 8).Select(i => checked((long)Word(buffer, i)))] : null;
        long[] repurposed = [.. Enumerable.Range(15, 8).Select(i => checked((long)Word(buffer, i)))];
        var pages = PhysicalPageMap.Create(count);
        if (pool is not null) pages.PoolInfo = pool.Raw;
        var files = new Dictionary<ulong, ushort>();
        long[] standby = new long[8];
        long[] lists = new long[8];
        long[] usages = new long[16];
        long[] matrix = new long[128];
        int index = 0;
        foreach (var range in snapshot.Ranges)
        {
            int length = (int)(range.Length / 4096);
            for (int first = 0; first < length; first += 8192)
            {
                int n = Math.Min(8192, length - first);
                ReadExactly(n * RecordSize);
                progress?.Invoke("解码物理页", (int)Math.Min(99, (long)index * 100 / Math.Max(1, count)));
                for (int j = 0; j < n; j++, index++)
                {
                    ulong frame = Word(buffer, 3 * j);
                    if (Word(buffer, 3 * j + 1) != range.Start / 4096 + (ulong)(first + j)) throw Invalid("物理页号");
                    PhysicalPages.Decode(pages, index, frame, Word(buffer, 3 * j + 2), owners, files, pool);
                    // PFNs 列表是官方内部的压缩物理范围索引，不能直接当作本项目的全局页索引。
                    // 已完成语法和范围校验；归属仍以 PfnDatabase 的 UniqueProcessKey 为准，避免错误关联。
                    int state = PhysicalPages.State(pages.Flags[index]);
                    int use = (int)(frame & 15);
                    lists[state]++;
                    usages[use]++;
                    matrix[use * 8 + state]++;
                    if (pages.Priority(index) is int priority) standby[priority]++;
                }
            }
        }
        if (xml.ReadElementContentAsBinHex(buffer, 0, 1) != 0) throw Invalid("PfnDatabase 尾部");
        Array.Clear(buffer);
        progress?.Invoke("校验进程 PFN", 99);
        ApplyProcessPfnLists(pages, snapshot.Ranges, processPfns);
        progress?.Invoke("完成", 100);
        CheckCounts(states, lists);
        CheckCounts(uses, usages);
        CheckCounts(cross, matrix);
        if (files.Count != 0)
        {
            pages.FilePaths = new string?[files.Count];
            foreach (var (key, group) in files)
                if (paths.TryGetValue(key, out string? path) && (Path.IsPathFullyQualified(path) ||
                    path.StartsWith(@"\Device\", StringComparison.OrdinalIgnoreCase))) pages.FilePaths[group - 1] = path;
        }
        var memory = snapshot.Memory;
        memory.PhysicalTotal = count;
        memory.PhysicalAvailable = lists[0] + lists[1] + lists[2];
        return snapshot with { PageMap = pages, Memory = memory, RmpPageCount = count, RmpStandby = sampledStandby,
            Lists = new(lists[0], lists[1], lists[3], lists[4], lists[5], standby, repurposed) };

        void ReadExactly(int length)
        {
            int offset = 0;
            while (offset < length)
            {
                int read = xml.ReadElementContentAsBinHex(buffer, offset, length - offset);
                if (read == 0) throw Invalid("PfnDatabase 数据");
                offset += read;
            }
        }
    }

    private static void ApplyProcessPfnLists(PhysicalPageMap pages, PhysicalRange[] ranges,
        Dictionary<int, HashSet<uint>> processPfns)
    {
        var starts = new int[ranges.Length];
        var cumulative = new ulong[ranges.Length];
        int global = 0;
        ulong compressedStart = 0;
        for (int i = 0; i < ranges.Length; i++)
        {
            starts[i] = global;
            cumulative[i] = compressedStart;
            int length = checked((int)(ranges[i].Length / 4096));
            global += length;
            compressedStart += (uint)length;
        }
        foreach (var (processIndex, compressedIndexes) in processPfns)
        {
            foreach (uint compressed in compressedIndexes)
            {
                int globalIndex = ExpandCompressedIndex(ranges, starts, cumulative, compressed);
                if ((uint)globalIndex >= (uint)pages.Count || PhysicalPages.Use(pages.Flags[globalIndex]) != 0)
                    throw Invalid("Process PFNs 用途");
                int? existing = pages.ProcessIndex(globalIndex);
                ushort owner = checked((ushort)(processIndex + 1));
                if (existing is int value && value != processIndex)
                    throw Invalid("Process PFNs 归属冲突");
                pages.SetProcessOwner(globalIndex, owner);
            }
        }
    }

    internal static int ExpandCompressedIndex(PhysicalRange[] ranges, int[] starts, ulong[] cumulative, uint compressed)
    {
        int low = 0, high = ranges.Length;
        while (low < high)
        {
            int mid = (low + high) / 2;
            ulong end = cumulative[mid] + ranges[mid].Length / 4096;
            if ((ulong)compressed < end) high = mid;
            else low = mid + 1;
        }
        if (low >= ranges.Length) throw Invalid("Process PFNs 页号越界");
        return checked(starts[low] + (int)((ulong)compressed - cumulative[low]));
    }

    private static void CheckCounts(byte[] raw, long[] counts)
    {
        for (int i = 0; i < counts.Length; i++)
            if (Word(raw, i) != (ulong)counts[i]) throw Invalid("物理页汇总计数");
    }

    private static long[] Words(byte[] raw, int count) =>
        Enumerable.Range(0, count).Select(i => checked((long)Word(raw, i))).ToArray();

    private static byte[] ReadHex(XmlReader xml, string name, int max)
    {
        if (!xml.IsStartElement(name)) throw Invalid(name);
        var buffer = new byte[Math.Min(65536, max)];
        using var result = new MemoryStream();
        int n;
        while ((n = xml.ReadElementContentAsBinHex(buffer, 0, buffer.Length)) > 0)
        {
            if (result.Length + n > max) throw Invalid(name);
            result.Write(buffer, 0, n);
        }
        return result.ToArray();
    }
}
