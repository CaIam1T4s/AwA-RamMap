using AwA.Arc;
using AwAUI;
using AwAUI.UI;
using Button = AwA.Arc.Button;

namespace AwA.RamMap;

internal sealed partial class MainView
{
    private bool showUsage;
    private int batch;
    private double targetBatch = 1;
    private TableRow[] pageRows = [];
    private MemoryPage GridPage => current == MemoryPage.Overview && showUsage ? MemoryPage.Usage : current;

    private string PageHint() => snapshotName is not null ? "此快照不含物理页数据。"
        : busy ? "正在采集…" : "需管理员权限。仅手动采集时临时启用分析与调试权限。";

    private void SetBatch(int index)
    {
        batch = index;
        targetBatch = index + 1;
        pageRows = tables?.PageRows(index) ?? [];
    }

    private static readonly SegmentedOption[] UsageOptions = [new("overview", "常规指标"), new("usage", "用途统计")];

    private SegmentedControl UsageToggle() => new()
    {
        Size = ControlSize.Small,
        Options = UsageOptions,
        Value = showUsage ? "usage" : "overview",
        ValueChanged = value => { showUsage = value == "usage"; Invalidate(); }
    };

    // Arc 导航使用从 1 开始的组号，采集层使用从 0 开始的索引。
    private void GoToBatch(int number)
    {
        if (tables is null || number < 1 || number > tables.BatchCount) return;
        SetBatch(number - 1);
        Invalidate();
    }

    private Node PageContent(Div table)
    {
        int count = tables!.BatchCount;
        bool valid = double.IsInteger(targetBatch) && targetBatch >= 1 && targetBatch <= count;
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
                            Children = [count == 0 ? "采集后可查看用途与页面状态交叉表。" : $"共 {tables.Snapshot.PageMap!.Count:N0} 个物理页 · 组内排序"]
                        }
                    ]
                },
                table,
                count == 0 ? new Div() : new Div
                {
                    Style = "display:flex;align-items:center;justify-content:flex-end;flex-shrink:0;padding:6px;gap:6px;",
                    Children = [
                        new Pagination
                        {
                            Page = batch + 1, TotalPages = count, SiblingCount = 0,
                            PageChanged = GoToBatch
                        },
                        new Div
                        {
                            Style = "width:80px;flex-shrink:0;",
                            Children = [new NumberField
                            {
                                Size = ControlSize.Small, ShowSteppers = false,
                                Min = 1, Max = count, Step = 1, Value = targetBatch,
                                ValueChanged = value => { targetBatch = value; Invalidate(); }
                            }]
                        },
                        new Button
                        {
                            Size = ControlSize.Small, Variant = ButtonVariant.Secondary,
                            Disabled = !valid || targetBatch == batch + 1,
                            Children = ["跳转"], OnClick = _ => GoToBatch((int)targetBatch)
                        }
                    ]
                }
            ]
        };
    }
}
