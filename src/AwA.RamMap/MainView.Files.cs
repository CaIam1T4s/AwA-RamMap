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
        Children = [new TreeTable
        {
            Key = selectedFile,
            Columns = [new("name", "文件对象 / 状态"), new("pages", "页数", true), new("size", "大小 (MiB)", true)],
            Rows = fileTree,
            DefaultExpandedIds = ["total", fileTree[0].Children![0].Id],
            Density = TreeTableDensity.Compact,
            ViewportHeight = fileTreeHeight,
            Striped = true,
            MotionLevelOverride = ArcMotionLevel.Full
        }]
    };

    private void SwitchPage(MemoryPage page)
    {
        current = page;
        if (current.IsFilePage && snapshotName is null && tables?.Snapshot.WorkingSets is null && !busy)
            Refresh();
        else
            Invalidate();
    }

    private void SetFileQuery(string query)
    {
        if (fileQuery == query) return;
        fileQuery = query;
        UpdateFileRows();
        Invalidate();
    }

    private void UpdateFileRows()
    {
        filteredFiles = tables?.FileRows(fileQuery) ?? [];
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
        fileTree = tables?.TreeFor(selectedFile) ?? [];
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
        if (summary)
        {
            grid.SelectionMode = TableSelectionMode.Single;
            grid.SelectedIndexChanged = OpenFileDetails;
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
                        summary ? new Div { Children = [files is null ? "仅物理页" : $"已扫描 {files.ScannedProcesses}/{tables.Snapshot.Processes.Length} 个进程"] }
                            : new Button
                            {
                                Size = ControlSize.Small, Variant = ButtonVariant.Secondary,
                                Children = ["返回文件摘要"], OnClick = _ => SwitchPage(MemoryPage.Files)
                            },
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
                ShowingFileTree ? FileTree() : table
            ]
        };
    }
}
