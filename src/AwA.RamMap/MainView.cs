using AwA.Arc;
using AwAUI;
using AwAUI.Platform;
using AwAUI.UI;
using Button = AwA.Arc.Button;

namespace AwA.RamMap;

internal sealed partial class MainView(Window window, string? startupSnapshot) : Component
{
    private readonly UserSettings settings = UserSettings.Load();
    private TableViewport viewport = null!;
    private MemoryPage current = MemoryPage.Overview;
    private SnapshotTables? tables;
    private enum Operation { Refresh, Open, Save, ExportRmp }
    private bool busy;
    private CancellationTokenSource? operationCancellation;
    private readonly ToastStore notifications = new();
    private string? snapshotName = Path.GetFileName(startupSnapshot);
    private bool showAbout;
    private bool showSearchHelp;
    private bool showUsageHelp;
    private bool showFileInfo;
    private bool showSnapshotInfo;
    private bool showColumns;
    private string columnsPageName = MemoryPage.Overview.Name;
    private Table? pageTable;
    private Table? currentTable;
    private int selectedPageOrdinal = -1;
    private int findOrdinal = -1;
    private string tableFindQuery = string.Empty;
    private int tableFindOrdinal = -1;
    private int? tableFindSelected;
    private string? tableFindSelectedId;
    private bool multiSelectTables;
    private readonly Dictionary<string, HashSet<string>> selectedTableIdsByPage = new(StringComparer.Ordinal);
    private HashSet<string> SelectedTableIds => selectedTableIdsByPage.GetValueOrDefault(GridPage.Name) ??
        (selectedTableIdsByPage[GridPage.Name] = new(StringComparer.Ordinal));
    private string processQuery = string.Empty;
    private TableRow[]? filteredProcesses;

    private readonly Ref<Element> searchHost = new();
    private readonly Ref<Element> titleRegion = new();
    private readonly Ref<Element> themeButton = new();

    protected override void OnMount()
    {
        current = MemoryPage.Find(settings.PageName) ?? MemoryPage.Overview;
        viewport = new TableViewport(settings);
        ArcTheme.Attach(Root!);
        if (Root!.Host is { } host) host.Pipeline.ScrollbarStyle = ScrollbarStyle.Overlay;
        window.NonClientHitTest = HitTest;
        window.StateChanged += UpdateCaption;
        Root!.LayoutCompleted += UpdateSize;
        Root.Input.PreviewKeyDown += HandleShortcut;
        if (startupSnapshot is null) Refresh();
        else _ = RunAsync(Operation.Open, openPath: startupSnapshot);
#if UI_REGRESSION
        _ = RunUiChecksAsync();
#endif
    }

    protected override void OnUnmount()
    {
        Root!.LayoutCompleted -= UpdateSize;
        Root.Input.PreviewKeyDown -= HandleShortcut;
        viewport.CaptureWidths(GridPage.Name);
        settings.Save(window, current.Name);
        viewport.Detach();
        window.StateChanged -= UpdateCaption;
        window.NonClientHitTest = null;
    }

    private void UpdateSize(UIRoot _)
    {
        if (ShowingFileTree && fileTreeHost.Current is { } host)
        {
            viewport.Detach();
            int height = Math.Max(100, (int)host.BoundingRect.Height - 40);
            if (height == fileTreeHeight) return;
            fileTreeHeight = height;
            InvalidateFromLayout();
        }
        else
        {
            if (viewport.Measure(settings.VisibleColumns(GridPage.Name, GridPage.ColumnsFor(settings.Unit)), GridPage.Name)) InvalidateFromLayout();
        }
    }

    private void HandleShortcut(KeyEvent e)
    {
        if (e.DefaultPrevented || e.IsRepeat || showAbout || showSearchHelp || showUsageHelp || showFileInfo || showSnapshotInfo || showColumns || allocationTag is not null || colorDraft is not null || pendingCleanup is not null) return;
        if (e.PhysicalKey == PhysicalKey.KeyC && e.Modifiers == KeyModifiers.Control &&
            (tableFindSelected is not null || SelectedTableIds.Count > 0))
        {
            CopySelectedRow();
            e.PreventDefault();
            e.StopPropagation();
            return;
        }
        if (e.PhysicalKey == PhysicalKey.F3 && e.Modifiers == KeyModifiers.None && current == MemoryPage.Pages)
            NavigateFind(1);
        else if (e.PhysicalKey == PhysicalKey.F3 && e.Modifiers == KeyModifiers.Shift && current == MemoryPage.Pages)
            NavigateFind(-1);
        else if (e.PhysicalKey == PhysicalKey.F3 && e.Modifiers == KeyModifiers.None && current != MemoryPage.Pages && CurrentFindQuery().Length > 0)
            NavigateTableFind(1);
        else if (e.PhysicalKey == PhysicalKey.F3 && e.Modifiers == KeyModifiers.Shift && current != MemoryPage.Pages && CurrentFindQuery().Length > 0)
            NavigateTableFind(-1);
        else if (e.PhysicalKey == PhysicalKey.F5 && e.Modifiers == KeyModifiers.None && !busy && snapshotName is null)
            Refresh();
        else if (e.PhysicalKey == PhysicalKey.KeyF && e.Modifiers == KeyModifiers.Control &&
            (current == MemoryPage.Processes || current == MemoryPage.Files || current == MemoryPage.Pages ||
             current == MemoryPage.Overview || current == MemoryPage.Priority || current == MemoryPage.Ranges || current == MemoryPage.Pool ||
             current == MemoryPage.FileDetails && (showFileProcesses || fileTree.Length == 0)) &&
            searchHost.Current is { } host &&
            FindInput(host) is { } input && input.Focus())
            input.SelectAll();
        else if (e.PhysicalKey != PhysicalKey.F3 || current != MemoryPage.Pages) return;
        e.PreventDefault();
        e.StopPropagation();
    }

    // Arc 0.1.17 的 SearchField 未公开内部输入框引用，只在搜索容器内定位原生输入框。
    private static InputElement? FindInput(Element root)
    {
        if (root is InputElement input) return input;
        foreach (var child in root.ElementChildren)
            if (FindInput(child) is { } nested) return nested;
        return null;
    }

    private void Refresh() => _ = RunAsync(Operation.Refresh);

    private async Task RunAsync(Operation action, CleanupOption? cleanup = null, string? openPath = null)
    {
        if (busy || pendingCleanup is not null || Root?.Host?.Dispatcher is not { } dispatcher) return;
        if (cleanup is not null && (action != Operation.Refresh || !CanClean)) return;
        var previous = tables?.Snapshot;
        bool includeFiles = current.IsFilePage || previous?.WorkingSets is not null;
        if (action == Operation.Save && previous is null) return;
        busy = true;
        CancellationTokenSource? cancellation = action is Operation.Refresh or Operation.Open ? new() : null;
        operationCancellation = cancellation;
        CancellationToken token = cancellation?.Token ?? CancellationToken.None;
        string label = cleanup is null ? action switch
        {
            Operation.Open => "打开快照", Operation.Save => "保存快照", Operation.ExportRmp => "导出 RMP",
            _ => "刷新"
        } : $"清空{cleanup.Name}";
        var progress = notifications.Show(new ToastOptions
        {
            Title = $"正在{label}…", DurationMs = 0, Dismissible = false,
            ActionLabel = cancellation is null ? null : "取消",
            OnAction = cancellation is null ? null : CancelOperation
        });
        Invalidate();
        // 同一次读写串行报告多个块；在创建 UI 回调前去掉连续相同的提示。
        (string Stage, int Percent)? lastProgress = null;
        void ReportProgress(string stage, int percent)
        {
            if (lastProgress == (stage, percent)) return;
            lastProgress = (stage, percent);
            PostProgress(stage, percent);
        }
        void PostProgress(string stage, int percent) => dispatcher.Post(() =>
        {
            if (!IsMounted) return;
            notifications.Show(new ToastOptions
            {
                Id = progress, Title = $"正在{label} · {stage} {percent}%", DurationMs = 0, Dismissible = false,
                ActionLabel = cancellation is null ? null : "取消", OnAction = cancellation is null ? null : CancelOperation
            });
        });

        SnapshotTables? next = null;
        string? source = null;
        string? success = null;
        string? failure = null;
        bool cancelled = false;
        try
        {
            if (action == Operation.Refresh)
            {
                if (cleanup is not null)
                {
                    await Task.Run(() => { token.ThrowIfCancellationRequested(); MemoryCleanup.Execute(cleanup.Command); }, token);
                    success = $"已执行：{label}";
                    label = "清空后重新采集";
                }
                next = await RunCancellable(() => SnapshotTables.FromSnapshot(MemorySnapshot.Capture(includeFiles), includeFiles, settings.Unit), token);
                if (next.Snapshot.PageError is { } error)
                    failure = $"物理页采集失败，已更新常规数据：{error}";
            }
            else
            {
                var storage = window.StorageProvider;
                if (storage is null && openPath is null) throw new InvalidOperationException("当前窗口无法使用文件选择器。");
                var options = new FilePickerOptions
                {
                    Title = label,
                    DefaultExtension = SnapshotFile.Extension,
                    FileTypes = { new FilePickerFileType("AwA-RamMap 快照") { Patterns = { $"*.{SnapshotFile.Extension}" } } }
                };
                if (action is Operation.Save or Operation.ExportRmp)
                {
                    bool rmp = action == Operation.ExportRmp;
                    options.DefaultExtension = rmp ? "rmp" : SnapshotFile.Extension;
                    options.FileTypes.Clear();
                    options.FileTypes.Add(new FilePickerFileType(rmp ? "Sysinternals RAMMap 快照" : "AwA-RamMap 快照")
                    { Patterns = { rmp ? "*.rmp" : $"*.{SnapshotFile.Extension}" } });
                    options.SuggestedFileName = $"RamMap-{previous!.CapturedAt:yyyyMMdd-HHmmss}.{(rmp ? "rmp" : SnapshotFile.Extension)}";
                    var file = await storage!.SaveFileAsync(options);
                    if (file is not null)
                    {
                        if (rmp) await Task.Run(() => RamMapExport.Save(file.Path, previous, progress: ReportProgress));
                        else await Task.Run(() => SnapshotFile.Save(file.Path, previous, progress: ReportProgress));
                        success = $"已{(rmp ? "导出" : "保存")}：{file.Name}";
                    }
                }
                else
                {
                    options.FileTypes.Add(new FilePickerFileType("Sysinternals RAMMap 快照") { Patterns = { "*.rmp" } });
                    var path = openPath ?? (await storage!.OpenFileAsync(options))?.Path;
                    if (path is not null)
                    {
                        next = await RunCancellable(() => SnapshotTables.FromSnapshot(SnapshotFile.Open(path, ReportProgress), unit: settings.Unit), token);
                        source = Path.GetFileName(path);
                    }
                }
            }
        }
        catch (OperationCanceledException)
        {
            cancelled = true;
        }
        catch (Exception ex)
        {
            failure = $"{label}失败：{ex.Message}";
        }

        dispatcher.Post(() =>
        {
            if (!IsMounted) { cancellation?.Dispose(); return; }
            if (next is not null && !cancelled)
            {
                if (!string.Equals(source, snapshotName, StringComparison.OrdinalIgnoreCase)) expandedFileStates.Clear();
                selectedTableIdsByPage.Clear();
                tables = next;
                filteredProcesses = next.FilterProcesses(processQuery);
                snapshotName = source;
                UpdateFileRows();
                showUsage = next.Snapshot.PageMap is not null && (previous?.PageMap is null || showUsage);
                pageQuery = string.Empty;
                findOrdinal = -1;
                tableFindOrdinal = -1;
                ResetTableSelection();
                lastSearch = null;
                prunedRows = null;
                selectedPageOrdinal = -1;
                selection = next.Snapshot.PageMap is { } pages ? new PageSelection(pages) : null;
                if (selection is { } initial && settings.PhysicalSort is { } sort)
                    selection = new PageSelection(initial, sort, next.Snapshot.Processes);
                SetBatch(0);
            }
            busy = false;
            if (ReferenceEquals(operationCancellation, cancellation)) operationCancellation = null;
            cancellation?.Dispose();
            notifications.Dismiss(progress);
            if (success is not null) notifications.Show(success, tone: ToastTone.Success);
            if (cancelled) notifications.Show("已取消当前操作", tone: ToastTone.Info);
            if (failure is not null) notifications.Show(failure, tone: ToastTone.Danger, durationMs: 0);
            if (next?.Snapshot.PageMap?.FilePathError is { } fileError)
                notifications.Show(fileError, tone: ToastTone.Danger, durationMs: 0);
            Invalidate();
        });
    }

    private void CancelOperation() => operationCancellation?.Cancel();

    private static async Task<T> RunCancellable<T>(Func<T> operation, CancellationToken token)
    {
        return await Task.Run(() =>
        {
            token.ThrowIfCancellationRequested();
            T result = operation();
            token.ThrowIfCancellationRequested();
            return result;
        }, token);
    }

    private string Status()
    {
        if (tables is null) return string.Empty;
        var snapshot = tables.Snapshot;
        if (snapshotName is not null && snapshot.ImportedFromRamMap)
            return $"RAMMap 导入  ·  原文件修改时间 {snapshot.CapturedAt:yyyy-MM-dd HH:mm:ss}  ·  {snapshotName}";
        if (snapshotName is not null) return $"快照  ·  来源 {snapshot.Source}  ·  {snapshot.CapturedAt:yyyy-MM-dd HH:mm:ss}  ·  {snapshotName}";
        return $"{snapshot.CapturedAt:HH:mm:ss}   ·   来源 {snapshot.Source}   ·   {snapshot.Processes.Length} 个进程   ·   {snapshot.Memory.ThreadCount:N0} 个线程   ·   页大小 {snapshot.Memory.PageSize:N0} 字节";
    }

    private void UpdateCaption(Window _) => Invalidate();

    private WindowHitTestKind HitTest(Point point)
    {
        // 无框窗口没有系统缩放边框，使用逻辑像素，避免在最大化时拦截按钮。
        if (!window.IsMaximized && window.Resizable)
        {
            const int edge = 5;
            var size = window.ClientSize;
            bool left = point.X < edge, right = point.X >= size.Width - edge;
            if (point.Y < edge)
                return left ? WindowHitTestKind.ResizeNorthWest : right ? WindowHitTestKind.ResizeNorthEast : WindowHitTestKind.ResizeNorth;
            if (point.Y >= size.Height - edge)
                return left ? WindowHitTestKind.ResizeSouthWest : right ? WindowHitTestKind.ResizeSouthEast : WindowHitTestKind.ResizeSouth;
            if (left) return WindowHitTestKind.ResizeWest;
            if (right) return WindowHitTestKind.ResizeEast;
        }

        // 仅标题和留白参与系统拖动，右侧主题及窗口按钮保留客户端点击。
        if (titleRegion.Current?.GetBoundingClientRect().Contains(point) == true &&
            themeButton.Current is { } button && point.X < button.GetBoundingClientRect().Left)
            return WindowHitTestKind.Caption;

        return WindowHitTestKind.Client;
    }

    private Node Caption() => new Div
    {
        Ref = titleRegion,
        Class = "shrink-0",
        Children = [new TitleBar
        {
            Title = window.Title,
            Icon = ArcIcons.Activity,
            Compact = true,
            Class = "pr-1",
            IsMaximized = window.IsMaximized,
            OnMinimize = () => window.Minimize(),
            OnMaximizeRestore = () => window.ToggleMaximize(),
            OnClose = window.Close,
            Actions = [new ThemeSwitcher
            {
                Ref = themeButton,
                Size = ControlSize.Small,
                Variant = ButtonVariant.Ghost,
                IsIconOnly = true,
                ShowLabel = false
            }]
        }]
    };

    protected override Node Build() => new Div
    {
        Class = "bg-background text-foreground border border-border",
        Style = "display:flex;flex-direction:column;height:100%;font-size:14px;",
        Children = [
            Caption(),
            new Div
            {
                Class = "bg-surface",
                Style = "display:flex;align-items:center;flex-shrink:0;padding:4px 12px;",
                Children = [
                    Menu("文件", new ArcMenuItem("refresh", snapshotName is null ? "刷新" : "返回实时",
                            Shortcut: snapshotName is null ? "F5" : null, IsEnabled: !busy, OnClick: Refresh),
                        new ArcMenuItem("open", "打开快照…", IsEnabled: !busy, OnClick: () => _ = RunAsync(Operation.Open)),
                        new ArcMenuItem("save", "保存快照…", IsEnabled: !busy && tables is not null, OnClick: () => _ = RunAsync(Operation.Save)),
                        new ArcMenuItem("export-rmp", "导出 RAMMap RMP…", IsEnabled: !busy && tables is not null, OnClick: () => _ = RunAsync(Operation.ExportRmp)),
                        new ArcMenuItem("snapshot-info", "快照信息…", IsEnabled: tables is not null, OnClick: () => { showSnapshotInfo = true; Invalidate(); }),
                        new ArcMenuItem("exit", "退出", OnClick: window.Close)),
                    CleanupMenu(),
                    Menu("设置",
                        new ArcMenuItem("columns", "显示列…", OnClick: EditColumns),
                        new ArcMenuItem("colors", "分布图颜色…", OnClick: EditColors),
                        new ArcMenuItem("file-info", "FileInfo 路径驱动状态…", OnClick: ShowFileInfo),
                        new ArcMenuItem("unit", $"切换到 {MemoryUnits.Label(settings.Unit == MemoryUnit.MiB ? MemoryUnit.GiB : MemoryUnit.MiB)}", IsEnabled: !busy, OnClick: () => { _ = ToggleUnitAsync(); })),
                    Menu("帮助",
                        new ArcMenuItem("usage", "使用说明", OnClick: () => { showUsageHelp = true; Invalidate(); }),
                        new ArcMenuItem("search", "物理页查找说明", OnClick: () => { showSearchHelp = true; Invalidate(); }),
                        new ArcMenuItem("about", "关于 AwA-RamMap", OnClick: () => { showAbout = true; Invalidate(); })),
                    current == MemoryPage.Pages && selection is not null ? PageFilters(selection)
                        : current == MemoryPage.Overview && tables?.Snapshot.PageMap is not null ? UsageToggle()
                        : current == MemoryPage.Processes ? SearchFilter(processQuery, SetProcessQuery, "进程名称或 PID",
                        filteredProcesses?.Length ?? 0, tables?.Snapshot.Processes.Length ?? 0)
                        : current == MemoryPage.Files ? SearchFilter(fileQuery, SetFileQuery, "文件名或路径",
                            filteredFiles.Length, tables?.Rows(MemoryPage.Files).Length ?? 0)
                        : (current == MemoryPage.Priority || current == MemoryPage.Ranges) ? SearchFilter(tableFindQuery,
                            SetTableFindQuery, "查找当前表格", FindTableRows(CurrentFindRows()).Length, tables?.Rows(current).Length ?? 0)
                        : current == MemoryPage.FileDetails && fileTree.Length > 0 && fileDetails.Length > 0
                            ? FileViewToggle() : new Div()
                ]
            },
            new Tabs
            {
                Variant = TabsVariant.Line,
                Value = current.Name,
                ValueChanged = name => SwitchPage(MemoryPage.All.First(page => page.Name == name)),
                Children = [new TabsList
                {
                    Children = [.. MemoryPage.All.Select(page => new TabsTrigger
                    {
                        Class = "px-2 shrink-0",
                        Value = page.Name, Disabled = !page.Enabled || (busy && page.IsFilePage && tables?.Snapshot.WorkingSets is null),
                        Children = [page.Name]
                    })]
                }]
            },
            new Div
            {
                Style = "display:flex;flex-direction:column;flex:1;min-width:0;min-height:0;margin:8px 16px;",
                Children = [new Card { Class = "flex-1 min-w-0 min-h-0 overflow-hidden", Children = [Content()] }]
            },
            new Div
            {
                Class = "bg-surface border-t border-border",
                Style = "display:flex;align-items:center;flex-shrink:0;gap:8px;padding:6px;",
                Children = [
                    new Div { Class = "text-secondary truncate", Style = "flex:1;min-width:0;", Children = [Status()] },
                    new Button
                    {
                        Size = ControlSize.Small,
                        Variant = ButtonVariant.Secondary,
                        Disabled = busy,
                        IsLoading = busy,
                        OnClick = _ => Refresh(),
                        Children = [new Svg(ArcIcons.RefreshCw) { Width = 14, Height = 14 }, snapshotName is null ? "刷新" : "返回实时"]
                    }
                ]
            },
            new ToastStack { Store = notifications, Position = ToastPosition.BottomRight },
            ColumnDialog(),
            ColorDialog(),
            SearchHelpDialog(),
            UsageHelpDialog(),
            FileInfoDialog(),
            SnapshotInfoDialog(),
            PoolDialog(),
            AboutDialog(),
            CleanupDialog()
        ]
    };

    private Dialog AboutDialog() => new()
    {
        Open = showAbout,
        OpenChanged = open => { showAbout = open; Invalidate(); },
        Children = [new DialogContent
        {
            CloseLabel = "关闭",
            Children = [new DialogHeader
            {
                Children = [
                    new DialogTitle { Children = ["关于 AwA-RamMap"] },
                    new DialogDescription { Children = ["Windows 内存分析工具 · AwAUI + Arc / .NET 10"] }
                ]
            }]
        }]
    };

    private static DropdownMenu Menu(string title, params ArcMenuItem[] items) => new()
    {
        Trigger = new Button { Size = ControlSize.Small, Variant = ButtonVariant.Ghost, Children = [title] },
        Items = items
    };

    private void SetProcessQuery(string query)
    {
        if (processQuery == query) return;
        tableFindOrdinal = -1;
        ResetTableSelection();
        processQuery = query;
        filteredProcesses = tables?.FilterProcesses(query);
        Invalidate();
    }

    private Node SearchFilter(string query, Action<string> setQuery, string hint, int matches, int total) => new Div
    {
        Style = "flex:1;display:flex;align-items:center;justify-content:flex-end;gap:8px;",
        Children = [
            new Badge { Children = [$"{matches} / {total}"] },
            new Div
            {
                Ref = searchHost,
                Style = "width:190px;flex-shrink:0;",
                Children = [new SearchField
                {
                    Key = hint,
                    Size = ControlSize.Small,
                    Value = query,
                    ValueChanged = setQuery,
                    Placeholder = hint
                }]
            }
        ]
    };

    private Node Content()
    {
        if (tables is null) return new Div();
        var snapshot = tables.Snapshot;
        if (current != MemoryPage.Pages && !ShowingFileTree) PruneSelectedTableIds(CurrentFindRows());
        TableColumn[] pageColumns = GridPage.ColumnsFor(settings.Unit);
        TableRow[] gridRows = current == MemoryPage.Processes && filteredProcesses is not null ? ProcessRows(filteredProcesses)
            : current == MemoryPage.Files ? filteredFiles
            : current == MemoryPage.FileDetails ? fileDetails
            : current == MemoryPage.Pool ? PoolSummary(tables)
            : current == MemoryPage.Pages ? pageRows
            : current == MemoryPage.Overview && showUsage ? UsageRows() : tables.Rows(GridPage);
        var grid = new Table
        {
            Key = GridPage.Name,
            Columns = viewport.ColumnsFor(pageColumns, GridPage.Name),
            Rows = gridRows,
            SelectedIndex = SelectedTableIndex(gridRows),
            MotionLevelOverride = ArcMotionLevel.Full,
            ResizableColumns = true,
            MaxHeight = viewport.BodyHeight,
            StickyHeader = true,
            EmptyText = current == MemoryPage.Pages ? PageHint()
                : current.IsFilePage ? FileEmptyText()
                : current == MemoryPage.Processes ? "没有匹配的进程。"
                : current == MemoryPage.Pool ? "当前快照没有可用的大池分配记录。"
                : current == MemoryPage.Priority ? "Windows 未提供页面优先级计数。"
                : current == MemoryPage.Ranges && snapshot.RangeError is { } message ? message : "未找到记录。",
            ShowFooter = false,
            Density = TableDensity.Compact,
            Striped = true,
            Bordered = true
        };
        grid.OnReady = ready => currentTable = ready;
        if (current != MemoryPage.Pages)
        {
            if (multiSelectTables)
            {
                grid.SelectionMode = TableSelectionMode.Multiple;
                grid.SelectedIds = [.. SelectedTableIds];
                grid.SelectedIdsChanged = ids =>
                {
                    var selected = SelectedTableIds;
                    selected.Clear();
                    foreach (string id in ids) selected.Add(id);
                    prunedRows = null;
                    Invalidate();
                };
            }
            else
            {
                grid.SelectionMode = TableSelectionMode.Single;
                grid.SelectedIndexChanged = index => SelectTableRow(index, gridRows);
            }
            var page = GridPage;
            grid.SortDirection = TableSortDirection.None;
            if (EffectiveTableSort() is { } sort)
            {
                grid.SortKey = sort.Key;
                grid.SortDirection = sort.Descending ? TableSortDirection.Descending : TableSortDirection.Ascending;
                if (sort.Descending)
                    grid.Columns = [.. grid.Columns.Select(column => column.Key == sort.Key
                        ? column with { Comparer = PageSort.CompareForDescending } : column)];
            }
            grid.SortChanged = (key, direction) =>
            {
                settings.SetTableSort(page.Name, direction == TableSortDirection.None ? "" : key,
                    direction == TableSortDirection.Descending);
                tableFindOrdinal = -1;
                ResetTableSelection();
                settings.Save(window, current.Name);
                Invalidate();
            };
        }
        if (current == MemoryPage.Pages)
        {
            grid.SelectionMode = TableSelectionMode.Single;
            grid.SelectedIndexChanged = index => SelectTableRow(index, pageRows);
        }
        if (current == MemoryPage.Pages && selection is not null) BindPageSort(grid, selection);
        if (current == MemoryPage.Pool)
        {
            if (!multiSelectTables)
            {
                grid.SelectionMode = TableSelectionMode.Single;
                grid.SelectedIndexChanged = index => { SelectTableRow(index, tables.PoolRows); OpenPoolPages(index); };
            }
        }
        if (current == MemoryPage.Processes && snapshot.PageMap is { HasDetails: true })
        {
            if (!multiSelectTables)
            {
                grid.SelectionMode = TableSelectionMode.Single;
                grid.SelectedIndexChanged = index => { SelectTableRow(index, filteredProcesses ?? []); OpenProcessPages(index); };
                grid.OnRowActivated = (_, index) => OpenProcessPages(index);
            }
        }
        // 由页面直接分配剩余高度，不能用随内容自适应的菜单触发层测量表格自身。
        var table = new Div
        {
            Ref = viewport.Container,
            Style = "flex:1;min-width:0;min-height:0;overflow:hidden;",
            Children = [TableContext(grid)]
        };
        if (current == MemoryPage.Pages) return PageContent(table);
        if (current == MemoryPage.Ranges && snapshot.PageMap is not null)
        {
            if (!multiSelectTables)
            {
                grid.SelectionMode = TableSelectionMode.Single;
                grid.SelectedIndexChanged = index => { SelectTableRow(index, tables.Rows(MemoryPage.Ranges)); OpenRangePages(index); };
            }
        }
        if (current == MemoryPage.Priority && tables.StandbyTotal is long total) return PriorityContent(grid, table, total);
        if (current == MemoryPage.Pool) return PoolContent(table);
        if (current.IsFilePage) return FileContent(grid, table);
        if (current != MemoryPage.Overview) return TableFindContent(table);

        var m = snapshot.Memory;
        long used = m.PhysicalTotal - m.PhysicalAvailable;
        double ratio = (double)used / m.PhysicalTotal;
        return new Div
        {
            Style = "display:flex;flex-direction:column;flex:1;min-height:0;min-width:0;padding:10px;",
            Children = [
                new Div
                {
                    Style = "display:flex;justify-content:space-between;flex-shrink:0;",
                    Children = [
                        new Div { Children = [$"已用 {tables.Size(used * m.PageSize)} {tables.UnitLabel}  ({ratio:P1})"] },
                        new Div { Children = [$"可用 {tables.Size(m.PhysicalAvailable * m.PageSize)} {tables.UnitLabel}"] }
                    ]
                },
                snapshot.ImportedFromRamMap ? new Div
                {
                    Class = "text-secondary text-xs", Style = "padding:2px 0 4px;",
                    Children = [snapshot.PageDataMessage ?? "用途统计来自官方 RAMMap 文件；缺失的系统性能字段显示为未知。"]
                } : new Div(),
                showUsage && tables.UsageCounts is { } usage ? UsageDistribution(usage) : Distribution(snapshot.Lists, ratio),
                TableFindToolbar(true),
                table
            ]
        };
    }

    private Node Distribution(PageLists? lists, double used)
    {
        var parts = new List<(string Name, string Color, double Fraction)> { ("已用", palette.Overview[0], used) };
        double standby = lists?.Standby.Sum() ?? 0;
        double available = standby + (lists?.Zeroed ?? 0) + (lists?.Free ?? 0);
        if (lists is not null && available > 0)
        {
            // 两次系统查询并非原子操作。保持总可用量不变，按列表内部比例拆分可用区。
            double scale = (1 - used) / available;
            parts.Add(("备用", palette.States[2], standby * scale));
            parts.Add(("已清零", palette.States[0], lists.Zeroed * scale));
            parts.Add(("空闲", palette.States[1], lists.Free * scale));
        }
        else
        {
            parts.Add(("可用", palette.Overview[1], 1 - used));
        }

        return new Div
        {
            Style = "margin:4px 0;flex-shrink:0;",
            Children = [
                new Div
                {
                    Style = "display:flex;height:14px;overflow:hidden;border-radius:6px;",
                    Children = [.. parts.Select(part => new Div
                    {
                        Style = FormattableString.Invariant($"width:{part.Fraction * 100:F4}%;background:{part.Color};"),
                        AriaLabel = $"{part.Name} {part.Fraction:P1}"
                    })]
                },
                new Div
                {
                    Class = "text-secondary",
                    Style = "display:flex;gap:16px;margin-top:2px;font-size:12px;",
                    Children = [.. parts.Select(part => new Div
                    {
                        Style = "display:flex;align-items:center;gap:4px;",
                        Children = [new Div { Style = $"width:9px;height:9px;border-radius:2px;background:{part.Color};" }, part.Name]
                    })]
                }
            ]
        };
    }
}
