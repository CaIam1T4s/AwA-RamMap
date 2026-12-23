using AwA.Arc;

namespace AwA.RamMap;

internal sealed partial class SnapshotTables
{
    // x64 4 KiB 页使用六位小数以内的紧凑表示，单页不会显示为零。
    private string PageMiB(int? count) => PageSize(count);

    public int[,]? UsageCounts { get; private set; }
    internal static readonly int[] StateOrder = [6, 2, 3, 4, 7, 0, 1, 5];

    private void BuildUsage(int[,] counts)
    {
        UsageCounts = counts;
        if (Snapshot.RmpPageUseCounts is { Length: 128 } raw)
        {
            string[] names = ["已清零", "空闲", "备用", "已修改", "修改未写回", "损坏", "活动", "转换中",
                "进程私有", "映射文件", "可共享", "页表", "分页池", "非分页池", "系统 PTE", "会话私有"];
            var official = new List<TableRow>();
            for (int use = 0; use < 16; use++)
            {
                long sum = Enumerable.Range(0, 8).Sum(state => raw[use * 8 + state]);
                if (sum == 0) continue;
                official.Add(MemoryPage.Usage.Row(names[use], [names[use], PageSize((int)sum),
                    .. StateOrder.Select(state => PageSize((int)raw[use * 8 + state]))]));
            }
            rows[MemoryPage.Usage] = official.ToArray();
            return;
        }
        int total = PhysicalPages.Uses.Length;
        var order = StateOrder;

        var usage = new List<TableRow>();
        for (int i = 0; i <= total; i++)
        {
            int sum = order.Sum(state => counts[i, state]);
            if (sum == 0) continue;
            string name = i == total ? "总计" : PhysicalPages.Uses[i];
            usage.Add(MemoryPage.Usage.Row(name, [name, PageMiB(sum), .. order.Select(state => PageMiB(counts[i, state]))]));
        }
        rows[MemoryPage.Usage] = [.. usage];
    }

    public TableRow[] PageRows(PageSelection selection, int batch)
    {
        if (Snapshot.PageMap is not { } pages) return [];
        return [.. selection.ReadBatch(batch, Snapshot.Ranges).Select(entry =>
        {
            var (i, address) = entry;
            byte flags = pages.Flags[i];
            var process = pages.ProcessIndex(i) is int owner ? Snapshot.Processes[owner] : null;
            string label = $"0x{address:X16}";
            return MemoryPage.Pages.Row(label, label, (address / 4096).ToString("N0"),
                PhysicalPages.Uses[PhysicalPages.Use(flags)], PhysicalPages.States[PhysicalPages.State(flags)],
                pages.Priority(i)?.ToString() ?? "—", process?.Name ?? "—", process?.Id.ToString() ?? "—",
                process?.SessionId?.ToString() ?? "—", pages.FileGroup(i)?.ToString() ?? "—", pages.IsImage(i) switch { true => "是", false => "否", _ => "—" },
                pages.IsPrivate(i) switch { true => "是", false => "否", _ => "—" },
                pages.FileOffset(i) is ulong offset ? $"0x{offset:X16}" : "—",
                pages.VirtualAddress(i) is ulong va ? $"0x{va:X16}" : "—", pages.PoolTag(i) ?? "—",
                pages.FilePath(i) ?? "—");
        })];
    }
}
