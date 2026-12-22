using AwA.Arc;
using AwAUI.UI;
using Button = AwA.Arc.Button;

namespace AwA.RamMap;

internal sealed partial class MainView
{
    private int distributionUse = -1;
    private int distributionState = -1;

    // 顺序对应 PhysicalPages.States 和 PhysicalPages.Uses，不能根据非空项重新编号。
    private static readonly string[] DefaultStateColors = [
        "#91cbbc", "#e4ae49", "#179884", "#d97745", "#b05c87", "#c33d49", "#4784d4", "#9672cf"
    ];
    private static readonly string[] DefaultUseColors = [
        "#4784d4", "#179884", "#a474c4", "#e4ae49", "#d97745", "#c05b83", "#6d80af", "#78ac55",
        "#22a4c5", "#d45b4a", "#8a76c8", "#b48f5d", "#8d97a3", "#467567", "#6378b0", "#b2695e", "#91cbbc"
    ];

    private Div UsageDistribution(int[,] usage) => new()
    {
        Style = "display:flex;flex-direction:column;gap:4px;margin:4px 0 6px;flex-shrink:0;",
        Children = [
            DistributionRow("状态分布", UseOptions, distributionUse, value => distributionUse = value,
                PageDistribution.ByState(usage, distributionUse), PhysicalPages.States, palette.States,
                SnapshotTables.StateOrder, () => _ = FilterPagesAsync(distributionUse, -1)),
            DistributionRow("用途分布", StateOptions, distributionState, value => distributionState = value,
                PageDistribution.ByUse(usage, distributionState), PhysicalPages.Uses, palette.Uses,
                Enumerable.Range(0, PhysicalPages.Uses.Length), () => _ = FilterPagesAsync(-1, distributionState))
        ]
    };

    private Div DistributionRow(string title, SelectOption[] options, int selected, Action<int> change,
        int[] counts, string[] labels, string[] colors, IEnumerable<int> order, Action view)
    {
        int total = counts.Sum();
        return new Div
        {
            Style = "display:flex;align-items:center;gap:8px;flex-shrink:0;",
            Children = [
                new Div
                {
                    Style = "width:132px;flex-shrink:0;",
                    Children = [new Select
                    {
                        Size = ControlSize.Small, Options = options, Value = selected.ToString(),
                        ValueChanged = value => { change(int.Parse(value)); Invalidate(); }
                    }]
                },
                new Div { Class = "text-secondary text-xs", Children = [title] },
                total == 0 ? new Div { Class = "flex-1 text-secondary text-xs", Children = ["没有匹配的物理页"] }
                    : new Div
                    {
                        Style = "display:flex;flex:1;min-width:0;height:14px;border-radius:6px;overflow:hidden;",
                        Children = [.. order.Where(i => counts[i] > 0).Select(i =>
                            DistributionPart(labels[i], colors[i], counts[i], total))]
                    },
                new Button
                {
                    Size = ControlSize.Small, Variant = ButtonVariant.Secondary, Disabled = busy || total == 0,
                    Children = ["查看页"], OnClick = _ => view()
                }
            ]
        };
    }

    private Div DistributionPart(string name, string color, int count, int total)
    {
        double ratio = (double)count / total;
        string details = $"{name} · {ratio:P2} · {count:N0} 页 · {MemoryUnits.Pages(count, tables?.Unit ?? MemoryUnit.MiB)} {tables?.UnitLabel ?? "MiB"}";
        return new Div
        {
            Key = name, AriaLabel = details,
            Style = FormattableString.Invariant($"display:flex;flex-direction:column;width:{ratio * 100:F6}%;background:{color};"),
            Children = [new Tooltip
            {
                Content = details,
                Children = [new Div { Style = "width:100%;height:14px;" }]
            }]
        };
    }
}
