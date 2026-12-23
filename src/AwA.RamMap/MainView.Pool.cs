using AwA.Arc;
using AwAUI.UI;
using Button = AwA.Arc.Button;

namespace AwA.RamMap;

internal sealed partial class MainView
{
    private string? allocationTag;
    private int allocationPage;

    private Node PoolContent(Div table) => new Div
    {
        Style = "display:flex;flex-direction:column;flex:1;min-height:0;",
        Children = [
            new Div { Class = "text-secondary text-xs", Style = "padding:6px 10px 4px;", Children = [tables?.PoolInfoStatus ?? "未读取 PoolInfo。"] },
            TableFindToolbar(true),
            TableContext(table)
        ]
    };

    private TableRow[] PoolSummary(SnapshotTables data) => [.. data.PoolRows.Select(row => row with
    {
        CellNodes = new Dictionary<string, Node>
        {
            ["分配记录数"] = new Button
            {
                Size = ControlSize.Small, Variant = ButtonVariant.Ghost, Class = "w-full justify-end px-1",
                Children = [row.Cells["分配记录数"]],
                OnClick = e =>
                {
                    e.StopPropagation();
                    if (busy) return;
                    allocationTag = row.Id;
                    allocationPage = 1;
                    Invalidate();
                }
            }
        }
    })];

    private Dialog PoolDialog()
    {
        const int batchSize = 128;
        if (allocationTag is not { } tag || tables?.PoolDetails.GetValueOrDefault(tag) is not { } records)
            return new Dialog { Open = false };
        int start = (allocationPage - 1) * batchSize;
        var rows = new TableRow[Math.Min(batchSize, records.Length - start)];
        for (int i = 0; i < rows.Length; i++)
        {
            var item = records[start + i];
            rows[i] = new TableRow((start + i).ToString(), new Dictionary<string, string>
            {
                ["start"] = $"0x{item.Start:X16}",
                ["allocation"] = $"{(item.NonPaged ? "非分页池" : "分页池")} · {item.Size:N0}"
            });
        }
        return new Dialog
        {
            Open = true,
            OpenChanged = open => { if (!open) { allocationTag = null; Invalidate(); } },
            Children = [new DialogContent
            {
                CloseLabel = "关闭",
                Children = [
                    new DialogTitle { Children = [$"大池分配 · {tag} · {records.Length:N0} 条"] },
                    new DialogDescription { Children = ["按起始虚拟地址排列。物理页只按标签关联，不按单条分配估算。"] },
                    new Table
                    {
                        Key = $"{tag}:{allocationPage}", Density = TableDensity.Compact, MaxHeight = 224,
                        StickyHeader = true, ShowFooter = false, Rows = rows,
                        Columns = [new(Header: "起始虚拟地址", Key: "start", Sortable: false, MinWidth: 184),
                            new(Header: "类型 · 大小 (B)", Key: "allocation", AlignRight: true, Sortable: false, MinWidth: 180)]
                    },
                    new Pagination { Page = allocationPage, TotalPages = (records.Length + batchSize - 1) / batchSize,
                        SiblingCount = 0, PageChanged = page => { allocationPage = page; Invalidate(); } }
                ]
            }]
        };
    }
}
