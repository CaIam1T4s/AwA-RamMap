using AwA.Arc;
using AwAUI.UI;
using Button = AwA.Arc.Button;

namespace AwA.RamMap;

internal sealed partial class MainView
{
    private (string Key, bool Descending)? EffectiveTableSort()
    {
        var page = GridPage;
        var visible = settings.VisibleColumns(page.Name, page.ColumnsFor(settings.Unit));
        if (settings.TableSort(page.Name) is { } saved)
        {
            if (saved.Key.Length == 0) return null; // 用户明确取消排序，区别于尚未设置。
            foreach (var column in visible)
                if (column.Key == saved.Key) return saved;
        }
        if (MemoryPage.DefaultSort(page) is { } fallback)
            foreach (var column in visible)
                if (column.Key.StartsWith(fallback.Prefix, StringComparison.Ordinal)) return (column.Key, fallback.Descending);
        return null;
    }

    private string CurrentFindQuery()
    {
        if (current == MemoryPage.Processes) return processQuery;
        if (current == MemoryPage.Files) return fileQuery;
        if (current == MemoryPage.Pages) return pageQuery;
        return tableFindQuery;
    }

    private TableRow[] CurrentFindRows()
    {
        if (current == MemoryPage.Processes) return filteredProcesses ?? [];
        if (current == MemoryPage.Files) return filteredFiles;
        if (current == MemoryPage.FileDetails) return showFileProcesses || fileTree.Length == 0 ? fileDetails : [];
        if (current == MemoryPage.Pages) return pageRows;
        return tables?.Rows(GridPage) ?? [];
    }

    private void SetTableFindQuery(string query)
    {
        if (tableFindQuery == query) return;
        tableFindQuery = query;
        tableFindOrdinal = -1;
        ResetTableSelection();
        Invalidate();
    }

    // 行数组只在筛选、换单位或换数据时替换。只保留最近一次查询，不按输入历史累积。
    private (TableRow[] Rows, string Query, (string Key, bool Descending)? Sort, TableSearchHit[] Hits)? lastSearch;
    private TableRow[]? prunedRows;

    private TableSearchHit[] FindTableRows(TableRow[] rows)
    {
        string query = CurrentFindQuery();
        if (string.IsNullOrWhiteSpace(query))
        {
            lastSearch = null;
            return [];
        }
        var sort = EffectiveTableSort();
        if (lastSearch is { } cache && cache.Rows == rows && cache.Query == query && cache.Sort == sort)
            return cache.Hits;
        var hits = TableSearch.Find(rows, query, sort);
        lastSearch = (rows, query, sort, hits);
        return hits;
    }

    private void NavigateTableFind(int direction)
    {
        if (busy || current == MemoryPage.Pages || currentTable is null) return;
        var rows = CurrentFindRows();
        var hits = FindTableRows(rows);
        if (hits.Length == 0) return;
        tableFindOrdinal = SearchCursor.Move(tableFindOrdinal, hits.Length, direction);
        var hit = hits[tableFindOrdinal];
        var origin = GridPage;
        string query = CurrentFindQuery();
        tableFindSelected = hit.SourceIndex;
        tableFindSelectedId = rows[hit.SourceIndex].Id;
        currentTable.SelectedIndex = hit.SourceIndex;
        Invalidate();
        if (Root is { Clock: { } clock })
            clock.Schedule(TimeSpan.FromMilliseconds(80), () =>
            {
                if (!IsMounted || GridPage != origin || CurrentFindQuery() != query ||
                    tableFindSelected != hit.SourceIndex || currentTable is null) return;
                currentTable.ScrollToRow(hit.DisplayIndex);
                Invalidate();
            });
    }

    private Node TableFindContent(Node table) => new Div
    {
        Style = "display:flex;flex-direction:column;flex:1;min-height:0;",
        Children = [TableFindToolbar(current != MemoryPage.Processes && current != MemoryPage.Ranges && current != MemoryPage.Priority), table]
    };

    private Node TableContext(Node content) => new ContextMenu
    {
        Items =
        [
            new ArcMenuItem("copy-selected", "复制选中行", OnClick: CopySelectedRows,
                IsEnabled: SelectedTableIds.Count > 0),
            new ArcMenuItem("copy-row", "复制当前行", "Ctrl+C", OnClick: CopySelectedRow,
                IsEnabled: SelectedTableIds.Count == 0 && SelectedTableRow() is not null),
            new ArcMenuItem("copy-table", "复制当前表格", OnClick: CopyCurrentTable,
                IsEnabled: CurrentFindRows().Length > 0),
            new ArcMenuItem("copy-path", "复制完整路径", OnClick: CopySelectedPath,
                IsEnabled: SelectedPath() is not null),
            new ArcMenuItem("open-folder", "打开所在文件夹", OnClick: OpenSelectedFolder,
                IsEnabled: SelectedPath() is { } path && Path.IsPathFullyQualified(path) && !path.StartsWith(@"\\Device\", StringComparison.OrdinalIgnoreCase))
        ],
        Children = [content]
    };

    private void ResetTableSelection()
    {
        tableFindSelected = null;
        tableFindSelectedId = null;
        SelectedTableIds.Clear();
    }

    private IReadOnlyList<TableRow> SelectedTableRows()
    {
        var rows = CurrentFindRows();
        var selected = SelectedTableIds;
        if (selected.Count == 0) return [];
        return [.. rows.Where(row => selected.Contains(row.Id))];
    }

    private void SelectTableRow(int index, IReadOnlyList<TableRow> rows)
    {
        if ((uint)index >= (uint)rows.Count) return;
        tableFindSelected = index;
        tableFindSelectedId = rows[index].Id;
        Invalidate();
    }

    private int? SelectedTableIndex(IReadOnlyList<TableRow> rows)
    {
        if (tableFindSelected is null) return null;
        if (tableFindSelectedId is { } id)
        {
            int index = tableFindSelected.Value;
            if ((uint)index < (uint)rows.Count && rows[index].Id == id) return index;
            for (int i = 0; i < rows.Count; i++)
                if (rows[i].Id == id) return i;
            return null;
        }
        return tableFindSelected.Value < rows.Count ? tableFindSelected : null;
    }

    private TableRow? SelectedTableRow()
    {
        var rows = CurrentFindRows();
        int? index = SelectedTableIndex(rows);
        return index is int value ? rows[value] : null;
    }

    private string? SelectedPath() => SelectedTableRow()?.Cells.GetValueOrDefault("完整路径")
        ?? (current.IsFilePage ? selectedFile : null);

    private string FormatRows(IEnumerable<TableRow> rows)
    {
        var columns = settings.VisibleColumns(GridPage.Name, GridPage.ColumnsFor(settings.Unit));
        return string.Join(Environment.NewLine, rows.Select(row =>
            string.Join("\t", columns.Select(column => row.Cells.GetValueOrDefault(column.Key, "")))));
    }

    private void CopySelectedRows()
    {
        var rows = SelectedTableRows();
        if (rows.Count > 0) CopyText(FormatRows(rows));
    }

    private void CopySelectedRow()
    {
        if (SelectedTableIds.Count > 0) { CopySelectedRows(); return; }
        var row = SelectedTableRow();
        if (row is null) return;
        CopyText(FormatRows([row]));
    }

    private void CopyCurrentTable()
    {
        var rows = CurrentFindRows();
        var columns = settings.VisibleColumns(GridPage.Name, GridPage.ColumnsFor(settings.Unit));
        string text = string.Join(Environment.NewLine,
            new[] { string.Join("\t", columns.Select(column => column.Header)) }
                .Concat(rows.Select(row => string.Join("\t", columns.Select(column => row.Cells.GetValueOrDefault(column.Key, ""))))));
        CopyText(text);
    }

    private void CopySelectedPath()
    {
        if (SelectedPath() is { } path) CopyText(path);
    }

    private void OpenSelectedFolder()
    {
        if (SelectedPath() is not { } path || !Path.IsPathFullyQualified(path) ||
            path.StartsWith(@"\\Device\", StringComparison.OrdinalIgnoreCase)) return;
        try
        {
            string target = File.Exists(path) ? $"/select,\"{path}\"" : $"\"{Path.GetDirectoryName(path) ?? path}\"";
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = "explorer.exe", Arguments = target, UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            notifications.Show($"打开文件夹失败：{ex.Message}", tone: ToastTone.Danger, durationMs: 0);
        }
    }

    private void CopyText(string text)
    {
        try
        {
            WindowsClipboard.SetText(text);
            notifications.Show("已复制到剪贴板", tone: ToastTone.Success);
        }
        catch (Exception ex)
        {
            notifications.Show($"复制失败：{ex.Message}", tone: ToastTone.Danger, durationMs: 0);
        }
        Invalidate();
    }

    private void PruneSelectedTableIds(TableRow[] rows)
    {
        if (prunedRows == rows) return;
        prunedRows = rows;
        var selected = SelectedTableIds;
        if (selected.Count == 0) return;
        // 按已选数量分配，而非复制整个文件摘要的所有路径。
        var missing = new HashSet<string>(selected, StringComparer.Ordinal);
        foreach (var row in rows)
            if (missing.Remove(row.Id) && missing.Count == 0) return;
        selected.ExceptWith(missing);
    }

    private Node TableFindToolbar(bool includeInput)
    {
        var currentRows = CurrentFindRows();
        var hits = FindTableRows(currentRows);
        string query = CurrentFindQuery();
        var children = new List<Node>();
        if (includeInput)
        {
            children.Add(new Div
            {
                Ref = searchHost,
                Style = "flex:1;min-width:0;",
                Children = [new SearchField
                {
                    Size = ControlSize.Small, Value = tableFindQuery, Placeholder = "查找当前表格",
                    ValueChanged = SetTableFindQuery,
                    OnSubmit = _ => NavigateTableFind(1)
                }]
            });
        }
        if (current != MemoryPage.Pages) children.Add(MultiSelectToggle());
        if (query.Length > 0)
        {
            children.Add(new Badge { Children = [$"{hits.Length} 项"] });
            if (hits.Length > 0)
            {
                children.Add(new Button
                {
                    Size = ControlSize.Small, Variant = ButtonVariant.Secondary,
                    Children = ["上一个"], OnClick = e => NavigateTableFind(-1)
                });
                children.Add(new Button
                {
                    Size = ControlSize.Small, Variant = ButtonVariant.Secondary,
                    Children = ["下一个"], OnClick = e => NavigateTableFind(1)
                });
            }
        }
        if (current == MemoryPage.Ranges && query.Length == 0 && tables is { RangeBytes: > 0 })
            children.Add(new Div { Children = [$"物理范围合计 {MemoryUnits.PreciseBytes(tables.RangeBytes, tables.Unit)} {tables.UnitLabel}"] });
        if (current == MemoryPage.Processes && query.Length == 0 && tables?.PrivateCoverage is { } coverage)
        {
            children.Add(new Div
            {
                Class = "text-secondary text-xs",
                Children = [$"进程私有页 {coverage.Total:N0} · 已归属 {coverage.Assigned:N0} · 未归属 {coverage.Total - coverage.Assigned:N0}"]
            });
        }
        if (children.Count == 0) return new Div();
        return new Div
        {
            Style = "display:flex;align-items:center;gap:6px;flex-shrink:0;padding:0 6px 6px;",
            Children = [.. children]
        };
    }

    private Node MultiSelectToggle() => multiSelectTables
        ? new Div { Style = "display:flex;align-items:center;gap:4px;", Children = [
            new Button { Size = ControlSize.Small, Variant = ButtonVariant.Secondary, Children = ["退出多选"],
                OnClick = _ => { multiSelectTables = false; ResetTableSelection(); Invalidate(); } },
            SelectedTableIds.Count > 0 ? new Badge { Children = [$"已选 {SelectedTableIds.Count} 行"] } : new Div()
        ] }
        : new Button { Size = ControlSize.Small, Variant = ButtonVariant.Ghost, Children = ["多选"],
            OnClick = _ => { multiSelectTables = true; ResetTableSelection(); Invalidate(); } };

    private TableRow[] UsageRows()
    {
        if (tables?.UsageCounts is not { } counts) return tables?.Rows(MemoryPage.Usage) ?? [];
        return [.. tables.Rows(MemoryPage.Usage).Select(row =>
        {
            int use = row.Id == "总计" ? -1 : Array.IndexOf(PhysicalPages.Uses, row.Id);
            if (use < 0 && row.Id != "总计") return row;
            var cells = new Dictionary<string, Node>();
            foreach (var column in MemoryPage.Usage.Columns.Skip(1))
            {
                int state = column.Key == "合计" ? -1 : Array.IndexOf(PhysicalPages.States, column.Key);
                if (state < 0 && column.Key != "合计") continue;
                int rowIndex = use < 0 ? counts.GetLength(0) - 1 : use;
                int pages = state < 0 ? Enumerable.Range(0, counts.GetLength(1)).Sum(i => counts[rowIndex, i]) : counts[rowIndex, state];
                if (pages == 0) continue;
                int filterUse = use;
                int filterState = state;
                string value = row.Cells.GetValueOrDefault(column.Key, "");
                cells[column.Key] = new Button
                {
                    Size = ControlSize.Small, Variant = ButtonVariant.Ghost, Class = "w-full justify-end px-1",
                    Children = [value], OnClick = e => { _ = FilterPagesAsync(filterUse, filterState); }
                };
            }
            return row with { CellNodes = cells };
        })];
    }
}
