using AwA.Arc;
using AwAUI;
using AwAUI.UI;
using Button = AwA.Arc.Button;

namespace AwA.RamMap;

internal sealed partial class MainView
{
    private string fileQuery = string.Empty;
    private TableRow[] filteredFiles = [];
    private TableRow[] fileDetails = [];
    private string? selectedFile;
    private TreeTableRow[] fileTree = [];
    private bool showFileProcesses;
    private string[] expandedFiles = [];
    private sealed record FileTreeState(string[] Expanded, string? Branch, int Batch);
    private readonly Dictionary<string, FileTreeState> expandedFileStates = new(StringComparer.OrdinalIgnoreCase);
    private string? fileBranch;
    private PageSelection? branchPages;
    private int fileBatch;
    private int branchRevision;
    private readonly Ref<Element> fileTreeHost = new();
    private int fileTreeHeight = 300;
    private bool ShowingFileTree => current == MemoryPage.FileDetails && fileTree.Length > 0 &&
        (!showFileProcesses || fileDetails.Length == 0);

    private SegmentedControl FileViewToggle() => new()
    {
        Size = ControlSize.Small,
        Options = [new("physical", "物理页分布"), new("processes", "映射进程")],
        Value = showFileProcesses ? "processes" : "physical",
        ValueChanged = value => { showFileProcesses = value == "processes"; Invalidate(); }
    };

    private Div FileTree() => new()
    {
        Ref = fileTreeHost,
        Style = "flex:1;min-width:0;min-height:0;overflow:auto;",
        Children = [new Div { Style = "display:flex;flex-direction:column;height:100%;min-width:680px;", Children = [new TreeTable
        {
            Class = "flex-1 min-h-0 h-full",
            Key = selectedFile,
            Columns = [new("name", "对象 / 状态 / 物理地址", Width: "42%"), new("pages", "页数 / 文件偏移 (B)", true, Width: "33%"),
                new("size", $"大小 ({tables?.UnitLabel ?? "MiB"}) / 类型", true, Width: "25%")],
            Rows = fileTree,
            ExpandedIds = expandedFiles,
            ExpandedIdsChanged = ids => _ = ExpandFilesAsync(ids),
            Density = TreeTableDensity.Compact,
            Virtualized = true,
            VirtualizationThreshold = 0,
            ViewportHeight = fileTreeHeight,
            Striped = true,
            MotionLevelOverride = ArcMotionLevel.Full
        }] }]
    };

    // 同时只展开一个状态的逐页明细，避免为大型映射文件创建数百万个树节点。
    private async Task ExpandFilesAsync(IReadOnlyCollection<string> ids)
    {
        if (tables?.Snapshot.PageMap is not { } pages || Root?.Host?.Dispatcher is not { } dispatcher) return;
        var expanded = ids.Where(id => !id.StartsWith("state-", StringComparison.Ordinal)).ToList();
        string? next = ids.FirstOrDefault(id => id.StartsWith("state-", StringComparison.Ordinal) && id != fileBranch)
            ?? (fileBranch is not null && ids.Contains(fileBranch) ? fileBranch : null);
        var parts = next?.Split('-');
        if (parts is null || !expanded.Contains("total") || !expanded.Contains($"file-{parts[1]}")) next = null;
        if (next is not null) expanded.Add(next);
        expandedFiles = [.. expanded];
        if (selectedFile is { } path)
            expandedFileStates[path] = new(expandedFiles, next, fileBatch);
        if (next == fileBranch) { Invalidate(); return; }
        int revision = ++branchRevision;
        fileBranch = next;
        branchPages = null;
        int desiredBatch = selectedFile is { } selected && expandedFileStates.TryGetValue(selected, out var savedState) &&
            savedState.Branch == next ? savedState.Batch : 0;
        SetFileBatch(desiredBatch);
        if (next is null) return;
        int group = int.Parse(parts![1]), state = int.Parse(parts[2]);
        try
        {
            var result = await Task.Run(() => new PageSelection(new PageSelection(pages, state: state, fileGroup: group),
                new PageSort(PageField.Offset, false), []));
            dispatcher.Post(() =>
            {
                if (!IsMounted || revision != branchRevision) return;
                branchPages = result;
                SetFileBatch(Math.Min(desiredBatch, Math.Max(0, result.BatchCount - 1)));
            });
        }
        catch (Exception ex)
        {
            dispatcher.Post(() =>
            {
                if (!IsMounted || revision != branchRevision) return;
                expandedFiles = [.. expandedFiles.Where(id => id != next)];
                if (selectedFile is { } path && expandedFileStates.TryGetValue(path, out var state))
                    expandedFileStates[path] = state with { Expanded = expandedFiles, Branch = null, Batch = 0 };
                fileBranch = null;
                notifications.Show($"读取文件页失败：{ex.Message}", tone: ToastTone.Danger, durationMs: 0);
                Invalidate();
            });
        }
    }

    private void SetFileBatch(int index)
    {
        fileBatch = index;
        if (selectedFile is { } path)
            expandedFileStates[path] = new(expandedFiles, fileBranch, fileBatch);
        fileTree = tables?.TreeFor(selectedFile, fileBranch, branchPages, index) ?? [];
        Invalidate();
    }

    private void SwitchPage(MemoryPage page)
    {
        viewport.CaptureWidths(GridPage.Name);
        current = page;
        tableFindOrdinal = -1;
        selectedTableIdsByPage.TryGetValue(page.Name, out _);
        tableFindSelected = null;
        tableFindSelectedId = null;
        tableFindHits = [];
        tableFindQuery = string.Empty;
        settings.Save(window, current.Name);
        if (current.IsFilePage && snapshotName is null && tables?.Snapshot.WorkingSets is null && !busy)
            Refresh();
        else
            Invalidate();
    }

    private void SetFileQuery(string query)
    {
        if (fileQuery == query) return;
        tableFindOrdinal = -1;
        tableFindSelected = null;
        fileQuery = query;
        UpdateFileRows();
        Invalidate();
    }

    private void UpdateFileRows()
    {
        filteredFiles = tables?.FileRows(fileQuery) ?? [];
        tableFindHits = TableSearch.Find(filteredFiles, fileQuery, EffectiveTableSort());
        if (!filteredFiles.Any(row => row.Id == selectedFile))
        {
            if (selectedFile is not null && current == MemoryPage.FileDetails) current = MemoryPage.Files;
            selectedFile = filteredFiles.FirstOrDefault()?.Id;
        }
        UpdateFileDetails();
    }

    private void UpdateFileDetails()
    {
        fileDetails = tables?.DetailsFor(selectedFile) ?? [];
        branchRevision++;
        branchPages = null;
        fileBranch = null;
        fileTree = tables?.TreeFor(selectedFile) ?? [];
        string[] defaultExpanded = fileTree.Length == 0 ? [] : ["total", fileTree[0].Children![0].Id];
        if (selectedFile is { } path && expandedFileStates.TryGetValue(path, out var saved))
        {
            var valid = new HashSet<string>(StringComparer.Ordinal);
            foreach (var root in fileTree)
                foreach (var file in root.Children ?? [])
                {
                    valid.Add(file.Id);
                    foreach (var state in file.Children ?? []) valid.Add(state.Id);
                }
            expandedFiles = [.. saved.Expanded.Where(id => id == "total" || valid.Contains(id))];
            if (expandedFiles.Length == 0) expandedFiles = defaultExpanded;
            if (saved.Branch is not null && expandedFiles.Contains(saved.Branch))
                _ = ExpandFilesAsync(expandedFiles);
        }
        else expandedFiles = defaultExpanded;
    }

    private async Task ShowPageFileAsync(string path)
    {
        if (busy || tables is not { } source || Root?.Host?.Dispatcher is not { } dispatcher) return;
        // 实时视图首次从物理页反查时只构建原快照的文件索引，不刷新导致目标页变化。
        busy = true;
        Invalidate();
        try
        {
            var indexed = source.FilePagesFor(path) is null
                ? await Task.Run(() => SnapshotTables.FromSnapshot(source.Snapshot, unit: settings.Unit)) : source;
            dispatcher.Post(() =>
            {
                if (!IsMounted) return;
                busy = false;
                if (current == MemoryPage.Pages && tables == source && indexed.FilePagesFor(path) is not null)
                {
                    tables = indexed;
                    fileQuery = string.Empty;
                    selectedFile = indexed.Rows(MemoryPage.Files).First(row => StringComparer.OrdinalIgnoreCase.Equals(row.Id, path)).Id;
                    showFileProcesses = false;
                    UpdateFileRows();
                    current = MemoryPage.FileDetails;
                }
                Invalidate();
            });
        }
        catch (Exception ex)
        {
            dispatcher.Post(() =>
            {
                if (!IsMounted) return;
                busy = false;
                notifications.Show($"读取文件明细失败：{ex.Message}", tone: ToastTone.Danger, durationMs: 0);
                Invalidate();
            });
        }
    }

    private void OpenFileDetails(int index)
    {
        if ((uint)index >= (uint)filteredFiles.Length || tables is null) return;
        selectedFile = filteredFiles[index].Id;
        UpdateFileDetails();
        SwitchPage(MemoryPage.FileDetails);
    }

    private string FileEmptyText() => tables?.Snapshot.WorkingSets is null && tables?.Snapshot.PageMap?.FilePaths is null
        ? snapshotName is not null ? "此快照未采集文件工作集。" : busy ? "正在采集文件工作集…" : "请刷新以采集文件工作集。"
        : filteredFiles.Length == 0 && fileQuery.Length > 0 ? "没有匹配的文件。" : "没有可读取的文件映射。";

    private Node FileContent(Table grid, Div table)
    {
        if (tables is null) return table;
        var files = tables.Snapshot.WorkingSets;
        if (files is null && tables.Rows(MemoryPage.Files).Length == 0) return table;
        bool summary = current == MemoryPage.Files;
        if (summary && !multiSelectTables)
        {
            grid.SelectionMode = TableSelectionMode.Single;
            grid.SelectedIndexChanged = index => { SelectTableRow(index, filteredFiles); OpenFileDetails(index); };
            grid.OnRowActivated = (row, _) => OpenFileDetails(Array.IndexOf(filteredFiles, row));
        }
        return new Div
        {
            Style = "display:flex;flex-direction:column;flex:1;min-height:0;",
            Children = [
                new Div
                {
                    Style = "display:flex;align-items:center;flex-shrink:0;padding:6px 10px;gap:8px;",
                    Children = [
                        summary ? new Div { Children = [files is null ? "唯一物理页" : $"唯一物理页 · 已扫描 {files.ScannedProcesses}/{tables.Snapshot.Processes.Length} 个进程"] }
                            : new Button
                            {
                                Size = ControlSize.Small, Variant = ButtonVariant.Secondary,
                                Children = ["返回文件摘要"], OnClick = _ => SwitchPage(MemoryPage.Files)
                            },
                        summary ? MultiSelectToggle() : new Div(),
                        !summary && selectedFile is { } path && fileTree.Length > 0 ? new Button
                        {
                            Size = ControlSize.Small, Variant = ButtonVariant.Secondary, Disabled = busy,
                            Children = ["查看物理页"], OnClick = e => _ = FilterPagesAsync(1, -1, filePath: path)
                        } : new Div(),
                        new Div
                        {
                            Class = "text-secondary truncate", Style = "flex:1;min-width:0;",
                            Children = [summary ? "物理页按地址计数，映射驻留可能重复" : selectedFile is null ? "未选择文件" : $"{Path.GetFileName(selectedFile)}  ·  {selectedFile}"]
                        }
                    ]
                },
                ShowingFileTree ? new Div() : TableFindToolbar(!summary && (showFileProcesses || fileTree.Length == 0)),
                ShowingFileTree ? FileTree() : TableContext(table),
                ShowingFileTree && branchPages is { BatchCount: > 1 } branch ? new Div
                {
                    Style = "display:flex;justify-content:flex-end;align-items:center;flex-shrink:0;gap:8px;padding:6px;",
                    Children = [new Div { Class = "text-secondary", Children = [$"按偏移排序 · {branch.Count:N0} 页"] },
                        new Pagination { Page = fileBatch + 1, TotalPages = branch.BatchCount, SiblingCount = 0,
                            PageChanged = page => SetFileBatch(page - 1) }]
                } : new Div()
            ]
        };
    }
}
