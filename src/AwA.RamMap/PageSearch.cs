using System.Globalization;

namespace AwA.RamMap;

// 查找只用当前快照的范围和归属，不访问本机进程或文件。
internal sealed class PageSearch
{
    public string Query { get; }
    public int? Index { get; }
    private enum Field { Owner, Physical, Virtual, Offset, Tag }
    private readonly Field field;
    private readonly ulong first, last;
    private readonly bool[] processes = [];
    private readonly bool[] files = [];

    public PageSearch(MemorySnapshot snapshot, string query)
    {
        Query = query.Trim();
        if (Query.Length == 0) throw new ArgumentException("请输入查找条件。");
        if (Query.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
        {
            var (start, end) = ParseInterval(Query);
            if (start == end) Index = FindIndex(snapshot.Ranges, start);
            else
            {
                field = Field.Physical;
                // 地址范围可能始于或止于空洞，按实际物理段累加，转换成半开索引区间。
                first = PagesBefore(snapshot.Ranges, start >> 12);
                last = PagesBefore(snapshot.Ranges, (end >> 12) + 1);
            }
            return;
        }
        if (Query.StartsWith("va:", StringComparison.OrdinalIgnoreCase) || Query.StartsWith("offset:", StringComparison.OrdinalIgnoreCase))
        {
            field = Query.StartsWith("va:", StringComparison.OrdinalIgnoreCase) ? Field.Virtual : Field.Offset;
            var (start, end) = ParseInterval(Query[(Query.IndexOf(':') + 1)..]);
            first = start & ~4095UL;
            last = end & ~4095UL;
            return;
        }
        if (Query.StartsWith("tag:", StringComparison.OrdinalIgnoreCase))
        {
            field = Field.Tag;
            string tag = Query[4..].Trim();
            if (tag.Length is < 1 or > 4 || tag.Any(c => c is < ' ' or > '~'))
                throw new ArgumentException("tag: 后请输入 1–4 个可打印 ASCII 字符，区分大小写。");
            foreach (char c in tag.PadRight(4)) first = first << 8 | c;
            return;
        }
        if (Query.All(char.IsAsciiDigit))
        {
            if (!ulong.TryParse(Query, out var frame) || frame > ulong.MaxValue / 4096)
                throw new ArgumentException("页框号超出范围。");
            Index = FindIndex(snapshot.Ranges, frame * 4096);
            return;
        }

        // 预先匹配归属字典，避免为数百万个物理页逐个做字符串比较。
        if (Query.StartsWith("pid:", StringComparison.OrdinalIgnoreCase))
        {
            if (!int.TryParse(Query.AsSpan(4).Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int pid) || pid <= 0)
                throw new ArgumentException("请在 pid: 后输入有效的进程 ID。");
            processes = Array.ConvertAll(snapshot.Processes, p => p.Id == pid);
            return;
        }
        processes = Array.ConvertAll(snapshot.Processes, p => p.Name.Contains(Query, StringComparison.OrdinalIgnoreCase));
        if (snapshot.PageMap?.FilePaths is { } paths)
            files = Array.ConvertAll(paths, p => p?.Contains(Query, StringComparison.OrdinalIgnoreCase) == true);
    }

    private static (ulong Start, ulong End) ParseInterval(string text)
    {
        static ulong parse(string value)
        {
            value = value.Trim();
            if (!value.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ||
                !ulong.TryParse(value.AsSpan(2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var n))
                throw new ArgumentException("请输入十六进制地址或范围，例如 0x1000 或 0x1000-0x2FFF。");
            return n;
        }
        string[] parts = text.Split('-', 2);
        ulong start = parse(parts[0]);
        ulong end = parts.Length == 2 ? parse(parts[1]) : start;
        if (start > end) throw new ArgumentException("范围起点不能大于终点。");
        return (start, end);
    }

    private static ulong PagesBefore(PhysicalRange[] ranges, ulong frame)
    {
        ulong count = 0;
        foreach (var range in ranges)
        {
            ulong start = range.Start / 4096;
            if (frame <= start) break;
            count += Math.Min(frame - start, range.Length / 4096);
        }
        return count;
    }

    private static int FindIndex(PhysicalRange[] ranges, ulong address)
    {
        int offset = 0;
        foreach (var range in ranges)
        {
            if (address < range.Start) break;
            if (address - range.Start < range.Length) return offset + (int)((address - range.Start) / 4096);
            offset += (int)(range.Length / 4096);
        }
        return -1;
    }

    public bool Matches(PhysicalPageMap pages, int i)
    {
        if (Index is int target) return target == i;
        if (field == Field.Physical) return (ulong)i >= first && (ulong)i < last;
        if (field == Field.Tag) return pages.TagValue(i) == first;
        if (field is Field.Virtual or Field.Offset)
        {
            ulong? value = field == Field.Virtual ? pages.VirtualAddress(i) : pages.FileOffset(i);
            return value >= first && value <= last;
        }
        if (pages.ProcessIndex(i) is int owner) return processes[owner];
        return pages.FileGroup(i) is int group && group <= files.Length && files[group - 1];
    }
}
