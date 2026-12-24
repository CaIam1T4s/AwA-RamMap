using System.Globalization;
using AwA.Arc;

namespace AwA.RamMap;

// 只生成表格数据，不在采集线程创建 UI 节点。
internal sealed class MemoryPage(string name, params (string Header, int MinWidth)[] fields)
{
    private TableColumn[]? gibColumns;
    public string Name { get; } = name;
    public bool Enabled => fields.Length > 0;

    // 与 Arc Gallery 一样只给弹性列设下限；拖动后由 Table 接管该列的宽度。
    public TableColumn[] Columns { get; } = fields.Select((field, index) =>
        new TableColumn(field.Header, field.Header, AlignRight: index > 0 && field.Header != "完整路径", Sortable: true,
            MinWidth: field.MinWidth, Resizable: true, Comparer: PageSort.Compare)).ToArray();

    public TableColumn[] ColumnsFor(MemoryUnit unit) => unit == MemoryUnit.MiB
        ? Columns : gibColumns ??= [.. Columns.Select(column => column with { Header = column.Header.Replace("MiB", "GiB", StringComparison.Ordinal) })];

    public TableRow Row(string id, params ReadOnlySpan<string> values)
    {
        int count = Math.Min(fields.Length, values.Length);
        var cells = new Dictionary<string, string>(count);
        for (int i = 0; i < count; i++) cells.Add(fields[i].Header, values[i]);
        return new(id, cells);
    }

    public static readonly MemoryPage Overview = new("使用统计",
        ("内存指标", 130), ("大小 (MiB)", 130), ("页数", 112));
    public static readonly MemoryPage Processes = new("进程",
        ("进程名称", 155), ("会话 ID", 100), ("PID", 84), ("私有 (MiB)", 140), ("备用 (MiB)", 140),
        ("已修改 (MiB)", 152), ("页表 (MiB)", 128), ("合计 (MiB)", 158), ("工作集 (MiB)", 148),
        ("私有提交 (MiB)", 162), ("峰值工作集 (MiB)", 182), ("私有物理 (MiB)", 162),
        ("私有修改未写回 (MiB)", 208), ("私有转换中 (MiB)", 182), ("私有损坏 (MiB)", 162));
    public static readonly MemoryPage Priority = new("优先级摘要",
        ("优先级", 120), ("备用 (MiB)", 144), ("备用占比 (%)", 146), ("备用页数", 140), ("累计重新分配页数", 206),
        ("累计重新分配 (MiB)", 208), ("逐页备用页数", 154));
    public static readonly MemoryPage Pages = new("物理页",
        ("物理地址", 179), ("页框号", 114), ("用途", 123), ("状态", 122),
        ("备用优先级", 142), ("进程", 174), ("PID", 96), ("会话", 96), ("文件对象编号", 158), ("映像", 98), ("Private", 100),
        ("文件偏移 (B)", 179), ("用户虚拟地址", 179), ("Pool Tag", 126), ("完整路径", 510));
    public static readonly MemoryPage Usage = new("用途统计",
        ("用途 (MiB)", 164), ("合计", 128), ("活动", 128), ("备用", 128), ("已修改", 124),
        ("修改未写回", 154), ("转换中", 124), ("已清零", 124), ("空闲", 124), ("损坏", 116));
    public static readonly MemoryPage Ranges = new("物理范围",
        ("起始地址", 206), ("结束地址（含）", 206), ("大小 (MiB)", 154), ("页数", 130),
        ("起始页框号", 148), ("结束页框号（含）", 184), ("结束地址（不含）", 206));
    public static readonly MemoryPage Files = new("文件摘要",
        ("文件名", 208), ("唯一物理页 (MiB)", 166), ("活动 (MiB)", 138), ("备用 (MiB)", 138), ("已修改 (MiB)", 150),
        ("修改未写回 (MiB)", 180), ("映射驻留合计 (MiB)", 206), ("进程数", 116), ("文件对象数", 134),
        ("驻留视图数", 134), ("多进程共享引用 (MiB)", 212), ("转换中 (MiB)", 150), ("损坏 (MiB)", 138), ("完整路径", 510));
    public static readonly MemoryPage Pool = new("内存池",
        ("Pool Tag", 126), ("分配记录数", 130), ("分配容量 (MiB)", 170), ("已识别物理页", 150), ("物理容量 (MiB)", 170));
    public static readonly MemoryPage FileDetails = new("文件详细信息",
        ("进程名称", 170), ("PID", 84), ("映射驻留 (MiB)", 162), ("驻留页数", 125),
        ("驻留视图数", 134), ("多进程共享引用 (MiB)", 212));
    public bool IsFilePage => this == Files || this == FileDetails;
    public static readonly MemoryPage[] All = [
        Overview, Processes, Priority, Pages, Ranges, Files, Pool, FileDetails
    ];
    public static MemoryPage? Find(string? name) => All.FirstOrDefault(page => page.Name == name);

    public static (string Prefix, bool Descending)? DefaultSort(MemoryPage page) => page switch
    {
        var value when value == Processes => null,
        var value when value == Priority => ("优先级", false),
        var value when value == Usage => ("用途", false),
        var value when value == Ranges => ("起始地址", false),
        var value when value == Files => null,
        var value when value == Pool => ("物理容量", true),
        var value when value == FileDetails => null,
        _ => null
    };
}

internal sealed partial class SnapshotTables
{
    public SnapshotTables(MemorySnapshot snapshot, MemoryUnit unit = MemoryUnit.MiB)
    {
        Snapshot = snapshot;
        Unit = unit;
    }

    public MemorySnapshot Snapshot { get; }
    public MemoryUnit Unit { get; }
    public string UnitLabel => MemoryUnits.Label(Unit);
    public string Size(long bytes) => MemoryUnits.Bytes(bytes, Unit);
    public string PageSize(int? pages) => MemoryUnits.Pages(pages, Unit);
    public (int Total, int Assigned)? PrivateCoverage { get; private set; }
    public long? StandbyTotal { get; private set; }
    public long? StandbyPageTotal { get; private set; }
    public decimal RangeBytes { get; private set; }
    public decimal? RepurposedTotal { get; private set; }
    public TableRow[] PoolRows { get; private set; } = [];
    public string PoolInfoStatus { get; private set; } = "当前快照没有 PoolInfo 原始记录。";
    public Dictionary<string, PoolAllocation[]> PoolDetails { get; } = new(StringComparer.Ordinal);
    private readonly Dictionary<MemoryPage, TableRow[]> rows = [];

    private Dictionary<string, FilePageTotals> filePages = new(StringComparer.OrdinalIgnoreCase);
    public FilePageTotals? FilePagesFor(string? path) => path is null ? null : filePages.GetValueOrDefault(path);

    public static SnapshotTables FromSnapshot(MemorySnapshot snapshot, bool includeFileRows = true, MemoryUnit unit = MemoryUnit.MiB)
    {
        var tables = new SnapshotTables(snapshot, unit);
        var m = snapshot.Memory;
        string size(long pages) => tables.Size(pages * m.PageSize);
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
            tables.RepurposedTotal = lists.Repurposed.Sum(n => (decimal)n);
        }
        TableRow performance(string name, long pages) => snapshot.ImportedFromRamMap
            ? MemoryPage.Overview.Row(name, name, "—", "—") : metric(name, pages);
        overview.Add(performance("系统缓存", m.SystemCache));
        overview.Add(performance("分页池", m.KernelPaged));
        overview.Add(performance("非分页池", m.KernelNonpaged));
        overview.Add(performance("已提交", m.CommitTotal));
        overview.Add(performance("提交上限", m.CommitLimit));
        tables.rows[MemoryPage.Overview] = [.. overview];
        tables.BuildPoolRows();
        var counts = snapshot.PageMap?.CountByState(snapshot.Processes.Length);
        if (counts is { } summary)
        {
            tables.BuildUsage(summary.Usage);
            tables.PrivateCoverage = PageDistribution.PrivateCoverage(summary.Usage, summary.PrivateByProcess);
        }
        // 实时列表与逐页查询时间不同；优先用可跳转到的实际页面统计。
        tables.StandbyPageTotal = counts?.Standby?.Sum();
        if ((snapshot.RmpStandby ?? counts?.Standby ?? snapshot.Lists?.Standby) is { } standby)
        {
            long total = standby.Sum();
            tables.StandbyTotal = total;
            tables.rows[MemoryPage.Priority] = [.. standby.Select((pages, index) =>
                MemoryPage.Priority.Row(index.ToString(), index.ToString(), MemoryUnits.PageCapacity(pages, m.PageSize, unit),
                    total == 0 ? "—" : (100d * pages / total).ToString("0.00"), pages.ToString("N0"),
                    snapshot.Lists?.Repurposed[index].ToString("N0") ?? "—",
                    MemoryUnits.PageCapacity(snapshot.Lists?.Repurposed[index], m.PageSize, unit),
                    counts?.Standby?[index].ToString("N0") ?? "—"))];
        }
        string processSize(long bytes) => snapshot.ImportedFromRamMap ? "—" : tables.Size(bytes);
        tables.rows[MemoryPage.Processes] = [.. snapshot.Processes.Select((p, index) =>
        {
            var states = counts?.PrivateByProcess[index];
            int? pageTables = counts?.PageTables?[index];
            int? modified = PageDistribution.ProcessModified(states);
            int? assigned = PageDistribution.ProcessTotal(states, pageTables);
            return MemoryPage.Processes.Row(p.Id.ToString(), p.Name, p.SessionId?.ToString() ?? "—", p.Id.ToString(),
                tables.PageSize(states?[6]), tables.PageSize(states?[2]), tables.PageSize(modified),
                tables.PageSize(pageTables), tables.PageSize(assigned), processSize(p.WorkingSet), processSize(p.PrivateBytes),
                processSize(p.PeakWorkingSet), tables.PageSize(states?.Sum()), tables.PageSize(states?[4]),
                tables.PageSize(states?[7]), tables.PageSize(states?[5]));
        })];
        var rangeRows = snapshot.Ranges.Select(range =>
        {
            tables.RangeBytes += range.Length;
            var frames = range.Frames((ulong)m.PageSize);
            return MemoryPage.Ranges.Row(range.Start.ToString(), $"0x{range.Start:X16}", $"0x{range.EndInclusive:X16}",
                MemoryUnits.PreciseBytes(range.Length, unit),
                frames is { } span ? (span.Last - span.First + 1).ToString("N0") : "—",
                frames?.First.ToString() ?? "—", frames?.Last.ToString() ?? "—",
                range.EndInclusive == ulong.MaxValue ? "—" : $"0x{range.EndInclusive + 1:X16}");
        }).ToList();
        ulong totalPages = snapshot.Ranges.Aggregate<PhysicalRange, ulong>(0, (sum, range) => checked(sum + range.Length / (ulong)m.PageSize));
        rangeRows.Add(MemoryPage.Ranges.Row("total", "总计", "—", MemoryUnits.PreciseBytes(tables.RangeBytes, unit),
            totalPages.ToString("N0"), "—", "—", "—"));
        tables.rows[MemoryPage.Ranges] = [.. rangeRows];
        if (includeFileRows)
        {
            tables.filePages = FilePageTotals.Build(snapshot.PageMap);
            var residents = (snapshot.WorkingSets?.Files ?? []).ToDictionary(file => file.Path, StringComparer.OrdinalIgnoreCase);
            var paths = residents.Keys.Union(tables.filePages.Keys, StringComparer.OrdinalIgnoreCase)
                .OrderBy(path => path, StringComparer.OrdinalIgnoreCase);
            tables.rows[MemoryPage.Files] = [.. paths.Select(path =>
            {
                var physical = tables.FilePagesFor(path);
                var file = residents.GetValueOrDefault(path);
                return MemoryPage.Files.Row(path, Path.GetFileName(path), tables.PageSize(physical?.Total),
                    tables.PageSize(physical?.States[6]), tables.PageSize(physical?.States[2]), tables.PageSize(physical?.States[3]),
                    tables.PageSize(physical?.States[4]), file is null ? "—" : size(file.Processes.Sum(p => (long)p.Pages)),
                    file?.Processes.Length.ToString("N0") ?? "—", physical?.Objects.Count.ToString("N0") ?? "—",
                    file?.Views?.ToString("N0") ?? "—", file?.SharedPages is long shared ? size(shared) : "—",
                    tables.PageSize(physical?.States[7]), tables.PageSize(physical?.States[5]), path);
            })];
        }
        return tables;
    }

    private void BuildPoolRows()
    {
        if (Snapshot.PageMap?.PoolInfo is not { } raw)
        {
            PoolInfoStatus = "当前快照没有 PoolInfo 原始记录。";
            return;
        }
        if (PoolTags.Parse(raw) is not { } pool)
        {
            PoolInfoStatus = "PoolInfo 原始记录损坏或不支持，无法建立 Pool Tag 索引。";
            return;
        }
        PoolInfoStatus = pool.RawRecordCount == 0
            ? "PoolInfo 存在，但原始记录数为 0。"
            : $"原始记录 {pool.RawRecordCount:N0} 条 · 有效 {pool.Allocations.Count:N0} 条 · 无效 {pool.InvalidRecordCount:N0} 条 · 重叠 {pool.OverlapCount:N0} 条 · 索引范围 {pool.IndexedRangeCount:N0} 条；物理页只按可靠 Pool Tag 关联。";
        // 物理页和原始分配使用同一四字节标签；只为最终显示的分组生成字符串。
        var physical = new Dictionary<uint, int>();
        if (Snapshot.PageMap.Locations is not null)
            for (int i = 0; i < Snapshot.PageMap.Count; i++)
                if (Snapshot.PageMap.TagValue(i) is ulong tag)
                    physical[(uint)tag] = physical.GetValueOrDefault((uint)tag) + 1;
        PoolRows = pool.Allocations.GroupBy(item => item.Tag)
            .Select(group =>
            {
                string name = group.First().TagText;
                int pages = physical.GetValueOrDefault(group.Key);
                var records = PoolDetails[name] = [.. group.OrderBy(item => item.Start)];
                decimal bytes = records.Sum(item => (decimal)item.Size);
                bool known = group.Key != 0 && Snapshot.PageMap.Locations is not null;
                var row = MemoryPage.Pool.Row(name, name, records.Length.ToString("N0"),
                    MemoryUnits.PreciseBytes(bytes, Unit),
                    known ? pages.ToString("N0") : "—", known ? PageSize(pages) : "—");
                return (pages, row);
            }).OrderByDescending(item => item.pages).ThenBy(item => item.row.Id, StringComparer.Ordinal)
            .Select(item => item.row).ToArray();
        rows[MemoryPage.Pool] = PoolRows;
    }

    public TableRow[] FileRows(string query)
    {
        string term = query.Trim();
        var files = Rows(MemoryPage.Files);
        return term.Length == 0 ? files : [.. files.Where(row => row.Id.Contains(term, StringComparison.OrdinalIgnoreCase))];
    }

    public TreeTableRow[] TreeFor(string? path, string? branch = null, PageSelection? selection = null, int batch = 0)
    {
        if (FilePagesFor(path) is not { } file) return [];
        TreeTableRow row(string id, string name, int pages, TreeTableRow[]? children = null) =>
            new(id, new Dictionary<string, string>
            {
                ["name"] = name, ["pages"] = pages.ToString("N0"), ["size"] = PageMiB(pages)
            }, children);
        TreeTableRow stateRow(int group, int state, int count)
        {
            string id = $"state-{group}-{state}";
            TreeTableRow[] children = [new($"pending-{id}", new Dictionary<string, string> { ["name"] = "正在读取物理页…" })];
            if (branch == id && selection is not null && Snapshot.PageMap is { } map)
            {
                children = [.. selection.ReadBatch(batch, Snapshot.Ranges).Select(entry =>
                {
                    int i = entry.Index;
                    return new TreeTableRow($"page-{i}", new Dictionary<string, string>
                    {
                        ["name"] = $"0x{entry.Address:X16}",
                        ["pages"] = map.FileOffset(i) is ulong offset ? $"0x{offset:X16}" : "—",
                        ["size"] = map.IsImage(i) switch { true => "映像", false => "非映像", _ => "—" }
                    });
                })];
            }
            return row(id, PhysicalPages.States[state], count, children);
        }
        return [row("total", "物理页合计", file.Total, [.. file.Objects.Select(item =>
            row($"file-{item.Group}", $"文件对象 {item.Group}", item.States.Sum(),
                [.. Enumerable.Range(0, item.States.Length).Where(state => item.States[state] > 0)
                    .Select(state => stateRow(item.Group, state, item.States[state]))]))])];
    }

    public TableRow[] DetailsFor(string? path)
    {
        var file = Snapshot.WorkingSets?.Files.FirstOrDefault(f => string.Equals(f.Path, path, StringComparison.OrdinalIgnoreCase));
        if (file is null) return [];
        var names = Snapshot.Processes.ToDictionary(p => p.Id, p => p.Name);
        return [.. file.Processes.OrderBy(p => names.GetValueOrDefault(p.ProcessId, "—"), StringComparer.OrdinalIgnoreCase)
            .ThenBy(p => p.ProcessId).Select(p => MemoryPage.FileDetails.Row(p.ProcessId.ToString(),
            names[p.ProcessId], p.ProcessId.ToString(), Size(p.Pages * Snapshot.Memory.PageSize), p.Pages.ToString("N0"),
            p.Views?.ToString("N0") ?? "—", PageSize(p.SharedPages)))];
    }

    public TableRow[] FilterProcesses(string query)
    {
        var all = Rows(MemoryPage.Processes);
        string term = query.Trim();
        if (term.Length == 0) return all;
        bool byId = int.TryParse(term, NumberStyles.None, CultureInfo.InvariantCulture, out int id);
        return all.Where((_, i) => byId ? Snapshot.Processes[i].Id == id
            : Snapshot.Processes[i].Name.Contains(term, StringComparison.OrdinalIgnoreCase)).ToArray();
    }

    public TableRow[] Rows(MemoryPage page) => rows.GetValueOrDefault(page) ?? [];
    public static string MiB(long bytes) => (bytes / 1048576d).ToString("N2", CultureInfo.CurrentCulture);
}
