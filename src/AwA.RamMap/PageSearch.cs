using System.Globalization;

namespace AwA.RamMap;

// 查找只用当前快照的范围和归属，不访问本机进程或文件。
internal sealed class PageSearch
{
    public string Query { get; }
    public int? Index { get; }
    private readonly bool[] processes = [];
    private readonly bool[] files = [];

    public PageSearch(MemorySnapshot snapshot, string query)
    {
        Query = query.Trim();
        if (Query.Length == 0) throw new ArgumentException("请输入查找条件。");
        if (Query.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
        {
            if (!ulong.TryParse(Query.AsSpan(2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var address))
                throw new ArgumentException("物理地址应为 0x 开头的十六进制数。");
            Index = FindIndex(snapshot.Ranges, address);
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
        if (pages.ProcessIndex(i) is int owner) return processes[owner];
        return pages.FileGroup(i) is int group && group <= files.Length && files[group - 1];
    }
}
