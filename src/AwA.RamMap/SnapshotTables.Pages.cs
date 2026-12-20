using AwA.Arc;

namespace AwA.RamMap;

internal sealed partial class SnapshotTables
{
    public const int PageBatch = 256;
    public int BatchCount => ((Snapshot.PageMap?.Count ?? 0) + PageBatch - 1) / PageBatch;

    // x64 4 KiB 页使用六位小数以内的紧凑表示，单页不会显示为零。
    private static string PageMiB(int? count) => count is int n ? (n / 256d).ToString("#,##0.00####") : "—";

    private void BuildUsage(int[,] counts)
    {
        int total = PhysicalPages.Uses.Length;
        int[] order = [6, 2, 3, 4, 7, 0, 1, 5];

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

    public TableRow[] PageRows(int batch)
    {
        if (Snapshot.PageMap is not { } pages || batch < 0 || batch >= BatchCount) return [];
        int start = batch * PageBatch;
        int end = Math.Min(start + PageBatch, pages.Count);
        int offset = 0;
        var result = new TableRow[end - start];
        foreach (var range in Snapshot.Ranges)
        {
            int limit = offset + (int)(range.Length / 4096);
            for (int i = Math.Max(start, offset); i < Math.Min(end, limit); i++)
            {
                ulong address = range.Start + (ulong)(i - offset) * 4096;
                byte flags = pages.Flags[i];
                var process = pages.ProcessIndex(i) is int owner ? Snapshot.Processes[owner] : null;
                string label = $"0x{address:X16}";
                result[i - start] = MemoryPage.Pages.Row(label, label, (address / 4096).ToString("N0"),
                    PhysicalPages.Uses[PhysicalPages.Use(flags)], PhysicalPages.States[PhysicalPages.State(flags)],
                    pages.Priority(i)?.ToString() ?? "—", process?.Name ?? "—", process?.Id.ToString() ?? "—",
                    pages.FileGroup(i)?.ToString() ?? "—", pages.IsImage(i) switch { true => "是", false => "否", _ => "—" });
            }
            if (limit >= end) break;
            offset = limit;
        }
        return result;
    }
}
