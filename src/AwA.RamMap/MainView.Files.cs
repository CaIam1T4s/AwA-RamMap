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

    private void SwitchPage(MemoryPage page)
    {
        current = page;
        if (!busy && tables is not null) message = null;
        showAbout = false;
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
        fileDetails = tables?.DetailsFor(selectedFile) ?? [];
    }

    private void OpenFileDetails(int index)
    {
        if ((uint)index >= (uint)filteredFiles.Length || tables is null) return;
        selectedFile = filteredFiles[index].Id;
        fileDetails = tables.DetailsFor(selectedFile);
        SwitchPage(MemoryPage.FileDetails);
    }

    private string FileEmptyText() => tables?.Snapshot.WorkingSets is null
        ? snapshotName is not null ? "此快照未采集文件工作集。" : busy ? "正在采集文件工作集…" : "请刷新以采集文件工作集。"
        : filteredFiles.Length == 0 && fileQuery.Length > 0 ? "没有匹配的文件。" : "没有可读取的文件映射。";

    private Node FileContent(Table grid, Div table)
    {
        if (tables?.Snapshot.WorkingSets is not { } files) return table;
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
                        summary ? new Div { Children = [$"已扫描 {files.ScannedProcesses}/{tables.Snapshot.Processes.Length} 个进程"] }
                            : new Button
                            {
                                Size = ControlSize.Small, Variant = ButtonVariant.Secondary,
                                Children = ["返回文件摘要"], OnClick = _ => SwitchPage(MemoryPage.Files)
                            },
                        new Div
                        {
                            Class = "text-secondary truncate", Style = "flex:1;min-width:0;",
                            Children = [summary ? "共享页按映射重复计数，点击文件查看进程" : selectedFile is null ? "未选择文件" : $"{Path.GetFileName(selectedFile)}  ·  {selectedFile}"]
                        }
                    ]
                },
                table
            ]
        };
    }
}
