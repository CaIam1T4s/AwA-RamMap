using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using System.Xml;

namespace AwA.RamMap;

// RAMMap 1.6x 的 amd64 XML 1.0（实测 1.62、1.64）。只输出快照内可重建的逐页信息，不生成内核指针或未保存的 PFN 关联。
internal static class RamMapExport
{
    private const ulong KeyMask = (1UL << 48) - 1;
    private const int RecordsPerBlock = 8192;

    public static void Save(string path, MemorySnapshot snapshot, bool overwrite = true, Action<string, int>? progress = null)
    {
        if (!Path.GetExtension(path).Equals(".rmp", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("请使用 .rmp 扩展名。");
        if (snapshot.PageMap is not { } pages) throw new InvalidDataException("快照不含物理页数据，无法导出 RMP。");
        pages.Validate(snapshot);
        progress?.Invoke("准备导出", 0);
        var processKeys = snapshot.Processes.Select((process, index) => (Index: index, Key: ProcessKey(process.Id)))
            .ToDictionary(item => item.Index, item => item.Key);
        var processPfns = BuildProcessPfns(pages, snapshot.Processes.Length);

        var states = new long[8];
        var standby = new long[8];
        var uses = new long[16];
        var cross = new long[128];
        for (int i = 0; i < pages.Count; i++)
        {
            int state = PhysicalPages.State(pages.Flags[i]);
            int use = PhysicalPages.Use(pages.Flags[i]);
            states[state]++;
            if (pages.Priority(i) is int level) standby[level]++;
            uses[use]++;
            cross[use * 8 + state]++;
        }
        ValidateCounts(pages.Count, states, uses, cross);
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            using (var writer = XmlWriter.Create(stream, new XmlWriterSettings { Encoding = new UTF8Encoding(false), Indent = false, CloseOutput = false }))
            {
                writer.WriteStartElement("root");
                writer.WriteAttributeString("Application", RamMapCompatibility.Application);
                writer.WriteAttributeString("Version", RamMapCompatibility.Version);
                writer.WriteAttributeString("Architecture", RamMapCompatibility.Architecture);
                writer.WriteElementString("PhysRanges", Hex(Ranges(snapshot.Ranges)));
                WriteProcesses(writer, snapshot.Processes, processKeys, processPfns);
                WriteFiles(writer, pages.FilePaths);
                writer.WriteElementString("PoolInfo", Hex(pages.PoolInfo ?? new byte[8]));
                writer.WriteElementString("ListCounts", Hex(states));
                writer.WriteElementString("UseCounts", Hex(uses));
                writer.WriteElementString("PageUseCounts", Hex(cross));
                writer.WriteStartElement("PfnDatabase");
                WriteDatabase(writer, snapshot, pages, processKeys, states, snapshot.RmpStandby ?? snapshot.Lists?.Standby ?? standby, progress);
                writer.WriteEndElement();
                writer.WriteEndElement();
                writer.Flush();
            }
            File.Move(temporary, path, overwrite);
            progress?.Invoke("完成", 100);
        }
        finally { File.Delete(temporary); }
    }

    internal static void ValidateCounts(int pageCount, long[] states, long[] uses, long[] cross)
    {
        if (pageCount < 0 || states.Length != 8 || uses.Length != 16 || cross.Length != 128 ||
            states.Any(value => value < 0) || uses.Any(value => value < 0) || cross.Any(value => value < 0) ||
            states.Sum() != pageCount || uses.Sum() != pageCount)
            throw new InvalidDataException("RMP 汇总计数与物理页数量不一致。");
        for (int use = 0; use < 16; use++)
            if (Enumerable.Range(0, 8).Sum(state => cross[use * 8 + state]) != uses[use])
                throw new InvalidDataException("RMP 用途交叉计数不一致。");
        for (int state = 0; state < 8; state++)
            if (Enumerable.Range(0, 16).Sum(use => cross[use * 8 + state]) != states[state])
                throw new InvalidDataException("RMP 状态交叉计数不一致。");
    }

    private static void WriteProcesses(XmlWriter writer, ProcessMemory[] processes, Dictionary<int, ulong> keys, List<uint>[] pfns)
    {
        writer.WriteStartElement("ProcessList");
        for (int i = 0; i < processes.Length; i++)
        {
            var process = processes[i];
            writer.WriteStartElement("Process");
            writer.WriteAttributeString("Key", Signed(keys[i]).ToString(CultureInfo.InvariantCulture));
            writer.WriteAttributeString("Name", process.Name);
            writer.WriteAttributeString("ProcessId", process.Id.ToString(CultureInfo.InvariantCulture));
            writer.WriteAttributeString("SessionId", process.SessionId?.ToString(CultureInfo.InvariantCulture) ?? uint.MaxValue.ToString(CultureInfo.InvariantCulture));
            writer.WriteElementString("PFNs", Hex(pfns[i].ToArray()));
            writer.WriteEndElement();
        }
        writer.WriteEndElement();
    }

    private static List<uint>[] BuildProcessPfns(PhysicalPageMap pages, int processCount)
    {
        var result = Enumerable.Range(0, processCount).Select(_ => new List<uint>()).ToArray();
        for (int i = 0; i < pages.Count; i++)
            // 官方 Process/PFNs 只列活动私有页，其他状态与页表仍通过逐页进程键关联。
            if (pages.Flags[i] == 0x60 && pages.ProcessIndex(i) is int owner && (uint)owner < (uint)result.Length)
                result[owner].Add((uint)i);
        return result;
    }

    private static void WriteFiles(XmlWriter writer, string?[]? paths)
    {
        writer.WriteStartElement("FileList");
        if (paths is not null)
            for (int i = 0; i < paths.Length; i++)
                if (paths[i] is { } path)
                {
                    writer.WriteStartElement("File");
                    writer.WriteAttributeString("Key", Signed(FileKey(i + 1)).ToString(CultureInfo.InvariantCulture));
                    writer.WriteAttributeString("Path", path);
                    writer.WriteEndElement();
                }
        writer.WriteEndElement();
    }

    private static void WriteDatabase(XmlWriter writer, MemorySnapshot snapshot, PhysicalPageMap pages,
        Dictionary<int, ulong> processKeys, long[] states, long[] standby, Action<string, int>? progress)
    {
        var header = new ulong[24];
        header[0] = 0x100000001UL;
        header[1] = (ulong)pages.Count;
        int[] listOrder = [0, 1, 3, 4, 5];
        for (int i = 0; i < listOrder.Length; i++) header[2 + i] = (ulong)states[listOrder[i]];
        for (int i = 0; i < 8; i++)
        {
            header[7 + i] = checked((ulong)standby[i]);
            header[15 + i] = checked((ulong)(snapshot.Lists?.Repurposed[i] ?? 0));
        }
        writer.WriteString(Hex(header));
        var block = new ulong[RecordsPerBlock * 3];
        int count = 0, index = 0;
        foreach (var range in snapshot.Ranges)
        {
            ulong end = range.Start / 4096 + range.Length / 4096;
            for (ulong frame = range.Start / 4096; frame < end; frame++, index++)
            {
                byte flags = pages.Flags[index];
                int use = PhysicalPages.Use(flags);
                ulong encoded = (ulong)((flags & 0x70) | use);
                if (PhysicalPages.State(flags) == 2 && pages.Priority(index) is int priority) encoded |= (ulong)priority << 57;
                ulong reference = 0;
                if (use is 0 or 3)
                {
                    if (pages.ProcessIndex(index) is int owner && processKeys.TryGetValue(owner, out ulong processKey))
                        encoded |= (processKey & KeyMask) << 9;
                    reference = pages.VirtualAddress(index) ?? 0;
                }
                else if (use == 1)
                {
                    if (pages.FileOffset(index) is ulong offset) encoded |= ((offset >> 12) & KeyMask) << 9;
                    // 路径缺失不代表文件对象不存在；映像标志也独立于对象归属。
                    if (pages.FileGroup(index) is int group) reference = FileKey(group);
                    if (pages.IsImage(index) == true) reference |= 1UL;
                }
                int slot = count++ * 3;
                block[slot] = encoded;
                block[slot + 1] = frame;
                block[slot + 2] = reference;
                if (index % RecordsPerBlock == 0 || index == pages.Count)
                    progress?.Invoke("编码物理页", (int)Math.Min(99, (long)index * 100 / Math.Max(1, pages.Count)));
                if (count == RecordsPerBlock)
                {
                    writer.WriteString(Hex(block));
                    Array.Clear(block);
                    count = 0;
                }
            }
        }
        if (count != 0) writer.WriteString(Hex(block.AsSpan(0, count * 3).ToArray()));
    }

    private static byte[] Ranges(PhysicalRange[] ranges)
    {
        var words = new ulong[2 + ranges.Length * 2];
        words[0] = 2;
        words[1] = (ulong)ranges.Length;
        for (int i = 0; i < ranges.Length; i++)
        {
            words[2 + i * 2] = ranges[i].Start / 4096;
            words[3 + i * 2] = ranges[i].Length / 4096;
        }
        return ToBytes(words);
    }


    private static ulong ProcessKey(int pid) => 0x100000000UL + (uint)pid;
    // PFN 文件引用的低两位是标志，不能参与对象编号。
    private static ulong FileKey(int group) => 0x200000000UL + ((ulong)group << 2);
    private static long Signed(ulong value) => unchecked((long)value);
    private static string Hex(ulong[] words) => Convert.ToHexString(ToBytes(words));
    private static string Hex(long[] values) => Hex(values.Select(value => (ulong)value).ToArray());
    private static string Hex(byte[] bytes) => Convert.ToHexString(bytes);
    private static string Hex(uint[] values)
    {
        var bytes = new byte[values.Length * sizeof(uint)];
        Buffer.BlockCopy(values, 0, bytes, 0, bytes.Length);
        return Hex(bytes);
    }
    private static byte[] ToBytes(ulong[] words)
    {
        var bytes = new byte[words.Length * sizeof(ulong)];
        Buffer.BlockCopy(words, 0, bytes, 0, bytes.Length);
        return bytes;
    }
}
