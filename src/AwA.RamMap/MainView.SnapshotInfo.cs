using AwA.Arc;
using AwAUI.UI;

namespace AwA.RamMap;

internal sealed partial class MainView
{
    private Dialog SnapshotInfoDialog()
    {
        var snapshot = tables?.Snapshot;
        if (snapshot is null) return new Dialog { Open = false };
        string source = snapshot.Source switch
        {
            "rammap-rmp" => "RAMMap 1.62 amd64 RMP（离线）",
            "awaram" => "AwA-RamMap 快照（离线）",
            _ => "当前计算机实时采集"
        };
        string page = snapshot.PageMap is { } pages
            ? $"已采集 {pages.Count:N0} 页"
            : snapshot.PageError is { Length: > 0 } error ? $"失败：{error}" : "未采集";
        string files = snapshot.WorkingSets is { } sets
            ? $"已扫描 {sets.ScannedProcesses:N0} 个进程，记录 {sets.Files.Length:N0} 个文件"
            : snapshot.PageMap?.FilePaths is not null ? "有物理页文件路径，未采集映射工作集" : "未采集";
        string performance = snapshot.ImportedFromRamMap ? "官方 RMP 不包含完整系统性能历史，显示为未知" : "来自当前采样";
        string format = snapshot.ImportedFromRamMap
            ? $"RAMMap XML {snapshot.RmpFormatVersion ?? "未知"} · {snapshot.RmpArchitecture ?? "未知架构"} · {snapshot.RmpPageCount?.ToString("N0") ?? "未知页数"}"
            : "AwA-RamMap 原生快照格式";
        string missing = string.Join("；", new[] { snapshot.PageDataMessage, snapshot.FileDataMessage }
            .Where(message => !string.IsNullOrWhiteSpace(message)));
        return new Dialog
        {
            Open = showSnapshotInfo,
            OpenChanged = open => { showSnapshotInfo = open; Invalidate(); },
            Children = [new DialogContent
            {
                CloseLabel = "关闭",
                Children = [
                    new DialogTitle { Children = ["快照信息"] },
                    new DialogDescription { Children = [$"来源：{source}"] },
                    InfoRow("采集时间", snapshot.CapturedAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss")),
                    InfoRow("物理页", page),
                    InfoRow("文件数据", files),
                    InfoRow("文件格式", format),
                    snapshot.ImportedFromRamMap ? InfoRow("兼容范围", RamMapCompatibility.Description) : new Div(),
                    InfoRow("系统性能", performance),
                    InfoRow("工作集", snapshot.WorkingSets is null ? "未提供" : "已提供"),
                    string.IsNullOrEmpty(missing) ? new Div() : new Div
                    {
                        Class = "text-secondary text-xs", Style = "max-width:560px;",
                        Children = [$"字段说明：{missing}"]
                    }
                ]
            }]
        };
    }

    private static Div InfoRow(string label, string value) => new Div
    {
        Style = "display:flex;gap:12px;padding:3px 0;",
        Children = [new Div { Style = "width:92px;flex-shrink:0;", Children = [label] },
            new Div { Class = "text-secondary", Children = [value] }]
    };
}
