using AwA.Arc;
using AwAUI;
using AwAUI.UI;
using Button = AwA.Arc.Button;

namespace AwA.RamMap;

internal sealed partial class MainView
{
    private bool showUsage;
    private int batch;
    private string targetBatch = "1";
    private TableRow[] pageRows = [];
    private MemoryPage GridPage => current == MemoryPage.Overview && showUsage ? MemoryPage.Usage : current;

    private string PageHint() => snapshotName is not null ? "此快照不含物理页数据。"
        : busy ? "正在采集…" : "需管理员权限。仅手动采集时临时启用分析与调试权限。";

    private void SetBatch(int index)
    {
        batch = index;
        targetBatch = (index + 1).ToString();
        pageRows = tables?.PageRows(index) ?? [];
    }

    private Button UsageToggle() => new()
    {
        Size = ControlSize.Small, Variant = ButtonVariant.Secondary,
        Children = [showUsage ? "查看常规指标" : "查看用途统计"],
        OnClick = _ => { showUsage = !showUsage; Invalidate(); }
    };

    private Node PageContent(Div table)
    {
        int count = tables!.BatchCount;
        bool valid = int.TryParse(targetBatch, out int target) && target >= 1 && target <= count;
        Button navigate(string title, int index) => new()
        {
            Size = ControlSize.Small, Variant = ButtonVariant.Secondary,
            Disabled = index < 0 || index >= count || index == batch,
            Children = [title], OnClick = _ => { SetBatch(index); Invalidate(); }
        };
        return new Div
        {
            Style = "display:flex;flex-direction:column;flex:1;min-height:0;",
            Children = [
                new Div
                {
                    Style = "display:flex;align-items:center;flex-shrink:0;padding:6px;gap:6px;",
                    Children = [
                        new Button
                        {
                            Size = ControlSize.Small, Variant = ButtonVariant.Secondary,
                            Disabled = busy || snapshotName is not null,
                            Children = ["采集物理页"], OnClick = e => _ = RunAsync(Operation.CapturePages)
                        },
                        count == 0 ? new Div() : new Button
                        {
                            Size = ControlSize.Small, Variant = ButtonVariant.Secondary,
                            Children = ["用途统计"],
                            OnClick = _ => { showUsage = true; SwitchPage(MemoryPage.Overview); }
                        },
                        new Div
                        {
                            Class = "text-secondary truncate", Style = "flex:1;min-width:0;",
                            Children = [count == 0 ? "采集后可查看用途与页面状态交叉表。" : $"共 {tables.Snapshot.PageFlags!.Length:N0} 个物理页"]
                        }
                    ]
                },
                table,
                count == 0 ? new Div() : new Div
                {
                    Style = "display:flex;align-items:center;justify-content:flex-end;flex-shrink:0;padding:6px;gap:6px;",
                    Children = [
                        new Div { Class = "text-secondary", Children = [$"第 {batch + 1} / {count} 组 · 组内排序"] },
                        navigate("上一组", batch - 1), navigate("下一组", batch + 1),
                        new Div
                        {
                            Style = "width:80px;",
                            Children = [new AwA.Arc.Input
                            {
                                Size = ControlSize.Small, Value = targetBatch,
                                ValueChanged = value => { targetBatch = value; Invalidate(); }
                            }]
                        },
                        navigate("跳转", valid ? target - 1 : -1)
                    ]
                }
            ]
        };
    }
}
