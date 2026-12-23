using AwA.Arc;
using AwAUI.UI;

namespace AwA.RamMap;

internal sealed partial class MainView
{
    private static readonly MemoryPage[] ConfigurablePages =
        [MemoryPage.Overview, MemoryPage.Usage, MemoryPage.Processes, MemoryPage.Priority,
            MemoryPage.Pages, MemoryPage.Ranges, MemoryPage.Files, MemoryPage.FileDetails];
    private static readonly SelectOption[] ColumnPageOptions =
        [.. ConfigurablePages.Select(page => new SelectOption(page.Name, page.Name))];

    private void EditColumns()
    {
        columnsPageName = GridPage.Name;
        showColumns = true;
        Invalidate();
    }

    private void CloseColumns()
    {
        showColumns = false;
        Invalidate();
    }

    private Dialog ColumnDialog()
    {
        var page = ConfigurablePages.FirstOrDefault(candidate => candidate.Name == columnsPageName) ?? GridPage;
        var columns = page.ColumnsFor(settings.Unit);
        int visible = settings.VisibleColumnCount(page.Name, columns);
        return new Dialog
        {
            Open = showColumns,
            OpenChanged = open => { if (!open) CloseColumns(); },
            Children = [new DialogContent
            {
                CloseLabel = "关闭",
                Children = [
                    new DialogTitle { Children = ["显示列"] },
                    new Select
                    {
                        Size = ControlSize.Small, Options = ColumnPageOptions, Value = page.Name,
                        ValueChanged = name => { columnsPageName = name; Invalidate(); }
                    },
                    new Div
                    {
                        Class = "mt-3",
                        Style = "display:flex;flex-direction:column;gap:8px;max-height:52vh;overflow-y:auto;padding:2px;",
                        Children = [.. columns.Select(column =>
                        {
                            bool isVisible = settings.IsColumnVisible(page.Name, column.Key);
                            return new Checkbox
                            {
                                Label = column.Header,
                                Checked = isVisible,
                                Disabled = isVisible && visible <= 1,
                                CheckedChanged = value =>
                                {
                                    settings.SetColumnVisible(page.Name, column.Key, value);
                                    if (!value && settings.TableSort(page.Name)?.Key == column.Key)
                                        settings.SetTableSort(page.Name, null, null);
                                    if (page == GridPage)
                                    {
                                        tableFindOrdinal = -1;
                                        tableFindSelected = null;
                                        viewport.Detach();
                                    }
                                    settings.Save(window, current.Name);
                                    Invalidate();
                                }
                            };
                        })]
                    },
                    new DialogDescription { Children = ["至少保留一列。列宽和各表排序分别保存。"] }
                ]
            }]
        };
    }
}
