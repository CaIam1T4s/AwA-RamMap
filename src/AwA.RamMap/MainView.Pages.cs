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
    private PageSelection? selection;
    private string pageQuery = string.Empty;
    private MemoryPage GridPage => current == MemoryPage.Overview && showUsage ? MemoryPage.Usage : current;

    private string PageHint() => selection is not null ? "没有匹配的物理页。"
        : snapshotName is not null ? "此快照不含物理页数据。"
        : busy ? "正在采集…" : "未获取物理页，请刷新重试。";

    private void SetBatch(int index)
    {
        batch = index;
        targetBatch = index + 1;
        pageRows = selection is null ? [] : tables!.PageRows(selection, index);
        int local = selectedPageOrdinal - index * PageSelection.BatchSize;
        if (pageTable is not null) pageTable.SelectedIndex = local >= 0 && local < pageRows.Length ? local : null;
    }

    private void NavigateFind(int direction)
    {
        if (busy || selection is not { Search: not null } source || source.Count == 0 ||
            Root?.Host?.Dispatcher is not { } dispatcher) return;
        findOrdinal = SearchCursor.Move(findOrdinal, source.Count, direction);
        int ordinal = findOrdinal;
        busy = true;
        Invalidate();
        _ = Task.Run(() =>
        {
            int index = source.ReadBatch(ordinal / PageSelection.BatchSize, tables!.Snapshot.Ranges)
                .ElementAt(ordinal % PageSelection.BatchSize).Index;
            dispatcher.Post(() =>
            {
                if (!IsMounted || selection != source) return;
                batch = ordinal / PageSelection.BatchSize;
                targetBatch = batch + 1;
                selectedPageOrdinal = ordinal;
                pageRows = tables!.PageRows(source, batch);
                busy = false;
                Invalidate();
                if (Root is { Clock: { } clock })
                    clock.Schedule(TimeSpan.FromMilliseconds(80), () =>
                    {
                        if (!IsMounted || selection != source) return;
                        pageTable?.ScrollToRow(ordinal % PageSelection.BatchSize);
                        Invalidate();
                    });
            });
        });
    }

    private static SelectOption[] FilterOptions(string all, string[] labels) =>
        [new("-1", all), .. labels.Select((label, i) => new SelectOption(i.ToString(), label))];

    private static readonly SelectOption[] UseOptions =
        [new("-1", "全部用途"), .. PhysicalPages.VisibleUseIndices.Select(i => new SelectOption(i.ToString(), PhysicalPages.Uses[i]))];
    private static readonly SelectOption[] StateOptions = FilterOptions("全部状态", PhysicalPages.States);

    private static readonly SelectOption[] PriorityOptions = FilterOptions("全部优先级",
        [.. Enumerable.Range(0, 8).Select(i => $"备用 {i} 级")]);
    private static readonly SelectOption[] ImageOptions = FilterOptions("全部类型", ["非映像", "映像"]);

    private Div PageFilter(SelectOption[] options, int selected, Action<int> change, int width = 144) => new()
    {
        Style = $"width:{width}px;flex-shrink:0;",
        Children = [new Select
        {
            Size = ControlSize.Small, Options = options, Disabled = busy,
            Value = selected.ToString(), ValueChanged = value => change(int.Parse(value))
        }]
    };

    private Div PageFilters(PageSelection source) => new()
    {
        Style = "display:flex;gap:8px;margin-left:auto;",
        Children = [
            PageFilter(UseOptions, source.Use, use => _ = FilterPagesAsync(use, source.State, priority: source.Priority,
                processIndex: use is 0 or 3 ? source.ProcessIndex : null, image: use == 1 ? source.Image : null)),
            PageFilter(StateOptions, source.State, state => _ = FilterPagesAsync(source.Use, state,
                source.ProcessIndex, source.FilePath, state == 2 ? source.Priority : null, source.Image))
        ]
    };

    private Node PriorityContent(Table grid, Div table, long total)
    {
        bool canOpen = tables!.Snapshot.PageMap is { HasDetails: true };
        string actual = tables.StandbyPageTotal is long count && count != total ? $" · 逐页 {count:N0} 页" : "";
        if (canOpen && !multiSelectTables)
        {
            grid.SelectionMode = TableSelectionMode.Single;
            grid.SelectedIndexChanged = index =>
            {
                // Arc 返回排序前的原始行号，恰好是 0–7 的优先级。
                SelectTableRow(index, tables.Rows(MemoryPage.Priority));
                if ((uint)index < 8) _ = FilterPagesAsync(-1, 2, priority: index);
            };
        }
        return new Div
        {
            Style = "display:flex;flex-direction:column;flex:1;min-height:0;min-width:0;",
            Children = [new Div
            {
                Style = "display:flex;align-items:center;flex-shrink:0;gap:8px;padding:6px 10px;",
                Children = [new Div
                {
                    Style = "flex:1;min-width:0;",
                    Children = [
                        new Div { Children = [$"备用合计 {total:N0} 页 · {MemoryUnits.PageCapacity(total, tables.Snapshot.Memory.PageSize, tables.Unit)} {tables.UnitLabel}{actual}"] },
                        new Div { Class = "text-secondary", Children = [$"累计重新分配 {tables.RepurposedTotal?.ToString("N0") ?? "—"} 页 · {MemoryUnits.PageCapacity(tables.RepurposedTotal, tables.Snapshot.Memory.PageSize, tables.Unit)} {tables.UnitLabel}"] }
                    ]
                }, new Button
                {
                    Size = ControlSize.Small, Variant = ButtonVariant.Secondary, Disabled = !canOpen || busy,
                    Children = ["全部备用页"], OnClick = e => _ = FilterPagesAsync(-1, 2)
                }]
            }, TableFindToolbar(false), table]
        };
    }

    private TableRow[] ProcessRows(TableRow[] rows) => [.. rows.Select((row, index) =>
    {
        const string key = "页表 (MiB)";
        if (!decimal.TryParse(row.Cells[key], out var size) || size <= 0) return row;
        return row with { CellNodes = new Dictionary<string, Node>
        {
            [key] = new Button
            {
                Size = ControlSize.Small, Variant = ButtonVariant.Ghost, Class = "w-full justify-end px-1",
                Children = [row.Cells[key]], OnClick = e => { e.StopPropagation(); OpenProcessPages(index, 3); }
            }
        } };
    })];

    private void OpenProcessPages(int rowIndex) => OpenProcessPages(rowIndex, 0);

    private void OpenProcessPages(int rowIndex, int use)
    {
        if (busy || tables?.Snapshot.PageMap is not { HasDetails: true } || filteredProcesses is null ||
            (uint)rowIndex >= (uint)filteredProcesses.Length) return;
        // Arc 返回的是当前筛选结果的原始行号，页归属则引用快照中未筛选的进程数组。
        var row = filteredProcesses[rowIndex];
        int owner = Array.IndexOf(tables.Rows(MemoryPage.Processes), row);
        if (owner >= 0) _ = FilterPagesAsync(use, -1, owner);
    }

    private void OpenPoolPages(int index)
    {
        if (busy || tables?.Snapshot is not { PageMap: { } pages } snapshot || (uint)index >= (uint)tables.PoolRows.Length) return;
        string tag = tables.PoolRows[index].Id;
        if (tag == "—") return;
        _ = UpdatePagesAsync(() => new PageSelection(pages, search: new PageSearch(snapshot, $"tag:{tag}")), selection?.Sort);
    }

    private void OpenRangePages(int index)
    {
        if (busy || tables?.Snapshot is not { PageMap: { } pages } snapshot || (uint)index >= (uint)snapshot.Ranges.Length) return;
        var range = snapshot.Ranges[index];
        string query = $"0x{range.Start:X}-0x{range.EndInclusive:X}";
        _ = UpdatePagesAsync(() => new PageSelection(pages, search: new PageSearch(snapshot, query)), selection?.Sort);
    }

    private void BindPageSort(Table grid, PageSelection source)
    {
        var columns = MemoryPage.Pages.Columns;
        var visible = settings.VisibleColumns(MemoryPage.Pages.Name, columns);
        if (tables?.Snapshot is { PageMap.HasDetails: true } snapshot)
        {
            grid.SelectionMode = TableSelectionMode.Single;
            grid.SelectedIndexChanged = index =>
            {
                if (busy || index < 0 || index >= pageRows.Length) return;
                SelectTableRow(index, pageRows);
                var entry = source.ReadBatch(batch, snapshot.Ranges).ElementAt(index);
                if (snapshot.PageMap.FilePath(entry.Index) is string path) _ = ShowPageFileAsync(path);
                else if (snapshot.PageMap.ProcessIndex(entry.Index) is int owner)
                {
                    SetProcessQuery(snapshot.Processes[owner].Id.ToString());
                    SwitchPage(MemoryPage.Processes);
                }
            };
        }
        int local = selectedPageOrdinal - batch * PageSelection.BatchSize;
        grid.SelectedIndex = local >= 0 && local < pageRows.Length ? local : null;
        grid.OnReady = ready => { pageTable = ready; currentTable = ready; };
        grid.SortDirection = TableSortDirection.None;
        if (source.Sort is { } sort && visible.Any(column => column.Key == columns[(int)sort.Field].Key))
        {
            grid.SortKey = columns[(int)sort.Field].Key;
            grid.SortDirection = sort.Descending ? TableSortDirection.Descending : TableSortDirection.Ascending;
        }
        grid.SortChanged = (key, direction) =>
        {
            int column = Array.FindIndex(columns, c => c.Key == key);
            PageSort? order = column < 0 || direction == TableSortDirection.None ? null
                : new PageSort((PageField)column, direction == TableSortDirection.Descending);
            settings.PhysicalSort = order;
            settings.Save(window, current.Name);
            _ = UpdatePagesAsync(() => source, order);
        };
    }

    private Task FilterPagesAsync(int use, int state, int? processIndex = null, string? filePath = null,
        int? priority = null, bool? image = null)
    {
        if (tables?.Snapshot.PageMap is not { } pages) return Task.CompletedTask;
        var search = current == MemoryPage.Pages ? selection?.Search : null;
        return UpdatePagesAsync(() => new PageSelection(pages, use, state, processIndex, filePath, search,
            priority: priority, image: image), selection?.Sort);
    }

    private void FindPages(string query)
    {
        if (busy || selection is not { } source || tables?.Snapshot is not { PageMap: { } pages } snapshot) return;
        query = query.Trim();
        if (query == (source.Search?.Query ?? string.Empty))
        {
            if (query.Length > 0) { findOrdinal = -1; NavigateFind(1); }
            return;
        }
        findOrdinal = -1;
        _ = UpdatePagesAsync(() => new PageSelection(pages, source.Use, source.State, source.ProcessIndex,
            source.FilePath, query.Length == 0 ? null : new PageSearch(snapshot, query),
            priority: source.Priority, image: source.Image), source.Sort, navigateFirst: query.Length > 0);
    }

    private Dialog SearchHelpDialog() => new()
    {
        Open = showSearchHelp,
        OpenChanged = open => { showSearchHelp = open; Invalidate(); },
        Children = [new DialogContent
        {
            CloseLabel = "关闭",
            Children = [
                new DialogTitle { Children = ["物理页查找"] },
                new DialogDescription { Children = ["在物理页按 Ctrl+F，输入一项条件并按回车。查找会保留当前筛选，清空输入框可解除查找。"] },
                new Div { Children = ["0x1000-0x2FFF　物理地址范围（含两端）"] },
                new Div { Children = ["12345　十进制页框号"] },
                new Div { Children = ["pid:900　进程 ID；普通文本匹配进程名或路径"] },
                new Div { Children = ["va:0x12000　用户虚拟地址"] },
                new Div { Children = ["offset:0x0-0xFFF　文件偏移（字节）"] },
                new Div { Children = ["tag:Test　精确匹配 Pool Tag，区分大小写"] },
                new DialogDescription { Children = ["地址和偏移均支持单值或范围，匹配与其相交的页。虚拟地址可在不同进程中重复。"] }
            ]
        }]
    };

    private Div PageSearchBar(PageSelection source) => new()
    {
        Style = "display:flex;align-items:center;padding:0 6px 6px;gap:6px;flex-shrink:0;",
        Children = [
            tables!.Snapshot.PageMap is { HasDetails: true } ? new Div
            {
                Style = "display:flex;gap:6px;flex-shrink:0;",
                Children = [
                    PageFilter(PriorityOptions, source.Priority ?? -1, p => _ = FilterPagesAsync(source.Use, source.State,
                        source.ProcessIndex, source.FilePath, p < 0 ? null : p, source.Image), 120),
                    PageFilter(ImageOptions, source.Image switch { true => 1, false => 0, null => -1 }, i =>
                        _ = FilterPagesAsync(source.Use, source.State, i < 0 ? source.ProcessIndex : null,
                            source.FilePath, source.Priority, i < 0 ? null : i == 1), 106)
                ]
            } : new Div(),
            new Div
            {
                Ref = searchHost, Style = "flex:1;min-width:0;",
                Children = [new SearchField
                {
                    Size = ControlSize.Small, Value = pageQuery, Disabled = busy,
                    Placeholder = "地址、页框、进程或路径",
                    ValueChanged = value =>
                    {
                        pageQuery = value;
                        if (value.Length == 0) FindPages(value);
                        Invalidate();
                    },
                    OnSubmit = FindPages
                }]
            },
            new Button
            {
                Size = ControlSize.Small, Variant = ButtonVariant.Secondary,
                Disabled = busy || pageQuery.Trim() == (source.Search?.Query ?? string.Empty),
                Children = ["查找"], OnClick = _ => FindPages(pageQuery)
            }
        ]
    };

    private async Task UpdatePagesAsync(Func<PageSelection> select, PageSort? sort, bool navigateFirst = false)
    {
        if (busy || tables is null || Root?.Host?.Dispatcher is not { } dispatcher) return;
        var processes = tables.Snapshot.Processes;
        var origin = current;
        busy = true;
        Invalidate();
        PageSelection filtered;
        try
        {
            filtered = await Task.Run(() => new PageSelection(select(), sort, processes));
        }
        catch (Exception ex)
        {
            dispatcher.Post(() =>
            {
                if (!IsMounted) return;
                busy = false;
                notifications.Show($"更新物理页视图失败：{ex.Message}", tone: ToastTone.Danger, durationMs: 0);
                Invalidate();
            });
            return;
        }
        dispatcher.Post(() =>
        {
            if (!IsMounted) return;
            selection = filtered;
            findOrdinal = -1;
            selectedPageOrdinal = -1;
            ResetTableSelection();
            pageQuery = filtered.Search?.Query ?? string.Empty;
            SetBatch(0);
            busy = false;
            if (current == origin && origin != MemoryPage.Pages) SwitchPage(MemoryPage.Pages);
            else Invalidate();
            if (navigateFirst && filtered.Count > 0 && Root is { } root && root.Clock is { } clock)
                clock.Schedule(TimeSpan.FromMilliseconds(100), () => NavigateFind(1));
        });
    }

    private static readonly SegmentedOption[] UsageOptions = [new("overview", "常规指标"), new("usage", "用途统计")];

    private SegmentedControl UsageToggle() => new()
    {
        Size = ControlSize.Small,
        Options = UsageOptions,
        Value = showUsage ? "usage" : "overview",
        ValueChanged = value =>
        {
            viewport.CaptureWidths(GridPage.Name);
            showUsage = value == "usage";
            tableFindOrdinal = -1;
            ResetTableSelection();
            settings.Save(window, current.Name);
            Invalidate();
        }
    };

    // Arc 导航使用从 1 开始的组号，采集层使用从 0 开始的索引。
    private void GoToBatch(int number)
    {
        if (selection is null || number < 1 || number > selection.BatchCount) return;
        SetBatch(number - 1);
        Invalidate();
    }

    private Node PageContent(Div table)
    {
        int count = selection?.BatchCount ?? 0;
        string? scope = selection?.ProcessIndex is int owner ? $"PID {tables!.Snapshot.Processes[owner].Id}"
            : Path.GetFileName(selection?.FilePath);
        bool valid = double.IsInteger(targetBatch) && targetBatch >= 1 && targetBatch <= count;
        return new Div
        {
            Style = "display:flex;flex-direction:column;flex:1;min-height:0;",
            Children = [
                new Div
                {
                    Style = "display:flex;align-items:center;flex-shrink:0;padding:6px;gap:6px;",
                    Children = [
                        selection is null ? new Div() : new Button
                        {
                            Size = ControlSize.Small, Variant = ButtonVariant.Secondary,
                            Children = ["用途统计"],
                            OnClick = _ => { showUsage = true; SwitchPage(MemoryPage.Overview); }
                        },
                        scope is not null ? new Button
                        {
                            Size = ControlSize.Small, Variant = ButtonVariant.Secondary, Disabled = busy,
                            Children = [new Div { Class = "truncate", Style = "max-width:126px;", Children = [scope] },
                                new Svg(ArcIcons.X) { Width = 14, Height = 14 }],
                            OnClick = e => _ = FilterPagesAsync(-1, selection!.State, priority: selection.Priority, image: selection.Image)
                        } : new Div(),
                        new Div
                        {
                            Class = "text-secondary truncate", Style = "flex:1;min-width:0;",
                            Children = [selection is null ? PageHint()
                                : $"{selection.Count:N0} / {tables!.Snapshot.PageMap!.Count:N0} 页 · 全局排序"]
                        }
                    ]
                },
                selection is null ? new Div() : PageSearchBar(selection),
                selection?.Search is null ? new Div() : new Div
                {
                    Style = "display:flex;align-items:center;justify-content:flex-end;gap:6px;padding:0 6px 4px;",
                    Children = [
                        new Div { Class = "text-secondary", Children = ["F3 查找下一个 · Shift+F3 上一个"] },
                        new Button { Size = ControlSize.Small, Variant = ButtonVariant.Secondary, Disabled = busy,
                            Children = ["上一个"], OnClick = _ => NavigateFind(-1) },
                        new Button { Size = ControlSize.Small, Variant = ButtonVariant.Secondary, Disabled = busy,
                            Children = ["下一个"], OnClick = _ => NavigateFind(1) }
                    ]
                },
                TableContext(table),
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
