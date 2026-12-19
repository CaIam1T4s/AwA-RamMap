using System.Globalization;
using AwA.Arc;

namespace AwA.RamMap;

// 只生成表格数据，不在采集线程创建 UI 节点。
internal sealed class MemoryPage(string name, params (string Header, int Width)[] fields)
{
    public string Name { get; } = name;
    public bool Enabled => fields.Length > 0;

    // 表头与表体分属不同滚动容器，不能分别按可用空间做 flex 等分。
    public TableColumn[] CreateColumns(int availableWidth)
    {
        int spare = Math.Max(0, availableWidth - fields.Sum(field => field.Width));
        return fields.Select((field, index) =>
        {
            int width = field.Width + spare / fields.Length + (index < spare % fields.Length ? 1 : 0);
            return new TableColumn(field.Header, field.Header, AlignRight: index > 0, Sortable: true,
                Width: $"{width}px", MinWidth: field.Header == "PID" ? 66 : 86, Comparer: Compare);
        }).ToArray();
    }

    private static int Compare(string a, string b)
    {
        if (a.StartsWith("0x", StringComparison.Ordinal) && b.StartsWith("0x", StringComparison.Ordinal))
            return string.CompareOrdinal(a, b);
        bool numericA = decimal.TryParse(a, out var first);
        bool numericB = decimal.TryParse(b, out var second);
        if (numericA != numericB) return numericA ? -1 : 1;
        if (numericA) return first.CompareTo(second);
        return StringComparer.CurrentCultureIgnoreCase.Compare(a, b);
    }

    public TableRow Row(string id, params string[] values) =>
        new(id, fields.Zip(values).ToDictionary(pair => pair.First.Header, pair => pair.Second));

    public static readonly MemoryPage Overview = new("使用统计",
        ("内存指标", 182), ("大小 (MiB)", 162), ("页数", 138));
    public static readonly MemoryPage Processes = new("进程",
        ("进程名称", 220), ("PID", 96), ("工作集 (MiB)", 168), ("私有提交 (MiB)", 186), ("峰值工作集 (MiB)", 208));
    public static readonly MemoryPage Priority = new("优先级摘要",
        ("优先级", 120), ("备用 (MiB)", 164), ("备用页数", 156), ("累计重新分配页数", 206));
    public static readonly MemoryPage Ranges = new("物理范围",
        ("起始地址", 206), ("结束地址（含）", 206), ("大小 (MiB)", 154), ("页数", 130));
    public static readonly MemoryPage[] All = [
        Overview, Processes, Priority, new("物理页"), Ranges, new("文件摘要"), new("文件详细信息")
    ];
}

internal sealed class SnapshotTables(MemorySnapshot snapshot)
{
    public MemorySnapshot Snapshot { get; } = snapshot;
    private readonly Dictionary<MemoryPage, TableRow[]> rows = [];

    public static SnapshotTables Load()
    {
        var snapshot = MemorySnapshot.Capture();
        var tables = new SnapshotTables(snapshot);
        var m = snapshot.Memory;
        string size(long pages) => MiB(pages * m.PageSize);
        TableRow metric(string name, long pages) => MemoryPage.Overview.Row(name, name, size(pages), pages.ToString("N0"));

        var overview = new List<TableRow>
        {
            metric("物理内存总量", m.PhysicalTotal),
            metric("已用物理内存", m.PhysicalTotal - m.PhysicalAvailable),
            metric("可用物理内存", m.PhysicalAvailable)
        };
        if (snapshot.Lists is { } lists)
        {
            overview.Add(metric("备用", lists.Standby.Sum()));
            overview.Add(metric("已清零", lists.Zeroed));
            overview.Add(metric("空闲", lists.Free));
            overview.Add(metric("已修改", lists.Modified));
            overview.Add(metric("修改未写回", lists.ModifiedNoWrite));
            overview.Add(metric("损坏", lists.Bad));
            tables.rows[MemoryPage.Priority] = [.. lists.Standby.Select((pages, index) =>
                MemoryPage.Priority.Row(index.ToString(), index.ToString(), size(pages), pages.ToString("N0"),
                    lists.Repurposed[index].ToString("N0")))];
        }
        overview.Add(metric("系统缓存", m.SystemCache));
        overview.Add(metric("分页池", m.KernelPaged));
        overview.Add(metric("非分页池", m.KernelNonpaged));
        overview.Add(metric("已提交", m.CommitTotal));
        overview.Add(metric("提交上限", m.CommitLimit));
        tables.rows[MemoryPage.Overview] = [.. overview];
        tables.rows[MemoryPage.Processes] = [.. snapshot.Processes.Select(p =>
            MemoryPage.Processes.Row(p.Id.ToString(), p.Name, p.Id.ToString(), MiB(p.WorkingSet),
                MiB(p.PrivateBytes), MiB(p.PeakWorkingSet)))];
        tables.rows[MemoryPage.Ranges] = [.. snapshot.Ranges.Select(range =>
            MemoryPage.Ranges.Row(range.Start.ToString(), $"0x{range.Start:X16}", $"0x{range.Start + (range.Length - 1):X16}",
                (range.Length / 1048576d).ToString("N3"), (range.Length / (ulong)m.PageSize).ToString("N0")))];
        return tables;
    }

    public TableRow[] Rows(MemoryPage page) => rows.GetValueOrDefault(page) ?? [];
    public static string MiB(long bytes) => (bytes / 1048576d).ToString("N2", CultureInfo.CurrentCulture);
}
