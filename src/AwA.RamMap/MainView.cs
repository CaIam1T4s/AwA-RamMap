using AwA.Arc;
using AwAUI;
using AwAUI.Platform;
using AwAUI.UI;
using Button = AwA.Arc.Button;

namespace AwA.RamMap;

internal sealed class MainView(Window window) : Component
{
    // Arc 默认给三列以上表格设置 560px 的内部最小宽度。概览可更窄，宽表由表格自身横向滚动。
    internal static readonly AwAUI.Css.StyleSheet TableStyles = AwAUI.Css.StyleSheet.Parse("""
        .overview-table [data-slot="arc-table-scroller"] > div { min-width: 0 !important; }
        .wide-table [data-slot="arc-table-scroller"] > div { min-width: 800px !important; }
        .priority-table [data-slot="arc-table-scroller"] > div { min-width: 660px !important; }
        [data-slot="arc-table-resize-handle"] {
            width: 8px; height: 18px; align-self: center; margin-right: 2px;
            border-right: 2px solid #98a7ba; border-radius: 0 !important;
        }
        [data-slot="arc-table-resize-handle"]:hover { background-color: #6399d9; }
        .dense-table [data-slot="arc-table-row"] [data-col-key] {
            padding: 1px 8px !important; font-size: 12px !important; line-height: 16px !important;
        }
        .dense-table [data-slot="arc-table-header"] { min-height: 26px !important; }
        .dense-table [data-slot="arc-table-header"] button {
            padding: 2px 6px !important; font-size: 12px !important;
        }
        """);

    private bool compact;
    private int processHeight = 560;
    private readonly Ref<Element> contentArea = new();
    private MemoryPage current = MemoryPage.Overview;
    private SnapshotTables? tables;
    private bool refreshing;
    private string? error;
    private bool showAbout;

    private readonly Ref<Element> titleRegion = new();
    private readonly Ref<Element> themeButton = new();

    protected override void OnMount()
    {
        ArcTheme.Attach(Root!);
        window.NonClientHitTest = HitTest;
        window.StateChanged += UpdateCaption;
        Root!.LayoutCompleted += UpdateSize;
        Refresh();
    }

    protected override void OnUnmount()
    {
        Root!.LayoutCompleted -= UpdateSize;
        window.StateChanged -= UpdateCaption;
        window.NonClientHitTest = null;
    }

    private void UpdateSize(UIRoot root)
    {
        bool dense = root.ViewportSize.Width < 760 || root.ViewportSize.Height < 796;
        int height = Math.Max(120, (int)(contentArea.Current?.BoundingRect.Height ?? 0) - (dense ? 46 : 54));
        if (compact == dense && (current != MemoryPage.Processes || height == processHeight)) return;
        compact = dense;
        processHeight = height;
        InvalidateFromLayout();
    }

    private void Refresh()
    {
        if (refreshing || Root?.Host?.Dispatcher is not { } dispatcher) return;
        refreshing = true;
        showAbout = false;
        error = null;
        Invalidate();
        _ = Task.Run(() =>
        {
            SnapshotTables? next = null;
            string? failure = null;
            try { next = SnapshotTables.Load(); }
            catch (Exception ex) { failure = ex.Message; }

            dispatcher.Post(() =>
            {
                if (!IsMounted) return;
                tables = next ?? tables;
                error = failure;
                refreshing = false;
                Invalidate();
            });
        });
    }

    private string Status()
    {
        if (refreshing) return "正在采集内存数据…";
        if (error is not null) return $"刷新失败：{error}" + (tables is null ? "" : "（保留上次数据）");
        if (showAbout) return "AwA-RamMap  ·  Windows 内存分析工具  ·  AwAUI + Arc / .NET 10";
        if (tables is null) return string.Empty;
        var snapshot = tables.Snapshot;
        if (compact) return $"{snapshot.CapturedAt:HH:mm:ss}   ·   {snapshot.Processes.Length} 个进程   ·   {snapshot.Memory.ThreadCount:N0} 个线程";
        return $"{snapshot.CapturedAt:HH:mm:ss}   ·   {snapshot.Processes.Length} 个进程   ·   {snapshot.Memory.ThreadCount:N0} 个线程   ·   页大小 {snapshot.Memory.PageSize:N0} 字节";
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
        Children = [new TitleBar
        {
            Title = window.Title,
            Icon = ArcIcons.Activity,
            Compact = true,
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
                Style = compact ? "display:flex;align-items:center;padding:0 4px;" : "display:flex;align-items:center;padding:4px 12px;",
                Children = [
                    Menu("文件", new ArcMenuItem("refresh", "刷新", IsEnabled: !refreshing, OnClick: Refresh),
                        Disabled("open", "打开快照…"), Disabled("save", "保存快照…"),
                        new ArcMenuItem("exit", "退出", OnClick: window.Close)),
                    Menu("清空", Disabled("sets", "工作集"), Disabled("modified", "已修改页面列表"),
                        Disabled("standby", "备用列表"), Disabled("low", "优先级 0 备用列表")),
                    Menu("帮助", new ArcMenuItem("about", "关于 AwA-RamMap", OnClick: () =>
                    {
                        showAbout = true;
                        Invalidate();
                    }))
                ]
            },
            new Tabs
            {
                Variant = TabsVariant.Line,
                Value = current.Name,
                ValueChanged = name =>
                {
                    current = MemoryPage.All.First(page => page.Name == name);
                    showAbout = false;
                    Invalidate();
                },
                Children = [new TabsList
                {
                    Children = [.. MemoryPage.All.Select(page => new TabsTrigger
                    {
                        Class = compact ? "px-2 py-1 text-xs" : null,
                        Value = page.Name, Disabled = !page.Enabled, Children = [page.Name]
                    })]
                }]
            },
            new Div
            {
                Ref = contentArea,
                Class = "bg-surface border border-border",
                Style = $"flex:1;min-width:0;min-height:0;overflow:auto;margin:{(compact ? "4px 6px" : "8px 16px")};border-radius:8px;",
                Children = [Content()]
            },
            new Div
            {
                Class = "bg-surface border-t border-border",
                Style = $"display:flex;align-items:center;gap:8px;padding:{(compact ? "2px 6px" : "6px 16px")};",
                Children = [
                    new Div { Class = "text-secondary", Style = "flex:1;", Children = [Status()] },
                    new Button
                    {
                        Size = ControlSize.Small,
                        Variant = ButtonVariant.Secondary,
                        Disabled = refreshing,
                        OnClick = _ => Refresh(),
                        Children = [new Svg(ArcIcons.RefreshCw) { Width = 14, Height = 14 }, "刷新"]
                    }
                ]
            }
        ]
    };

    private static ArcMenuItem Disabled(string id, string label) => new(id, label, IsEnabled: false);

    private static DropdownMenu Menu(string title, params ArcMenuItem[] items) => new()
    {
        Trigger = new Button { Size = ControlSize.Small, Variant = ButtonVariant.Ghost, Children = [title] },
        Items = items
    };

    private Node Content()
    {
        if (tables is null) return new Div();
        var snapshot = tables.Snapshot;
        var table = new Table
        {
            Key = current.Name,
            Columns = current.Columns,
            Rows = tables.Rows(current),
            MotionLevelOverride = ArcMotionLevel.Off,
            Class = (compact ? "dense-table " : "") + current.LayoutClass,
            ResizableColumns = true,
            EstimatedRowHeight = compact ? 20 : null,
            MaxHeight = current == MemoryPage.Processes ? processHeight : null,
            EmptyText = current == MemoryPage.Priority ? "Windows 未提供页面优先级计数。"
                : current == MemoryPage.Ranges && snapshot.RangeError is { } message ? message : "未找到记录。",
            ShowFooter = false,
            Density = TableDensity.Compact,
            Striped = true,
            Bordered = true
        };
        if (current != MemoryPage.Overview) return table;

        var m = snapshot.Memory;
        long used = m.PhysicalTotal - m.PhysicalAvailable;
        double ratio = (double)used / m.PhysicalTotal;
        return new Div
        {
            Style = compact ? "padding:4px;font-size:12px;" : "padding:10px;",
            Children = [
                new Div
                {
                    Style = "display:flex;justify-content:space-between;",
                    Children = [
                        new Div { Children = [$"已用 {SnapshotTables.MiB(used * m.PageSize)} MiB  ({ratio:P1})"] },
                        new Div { Children = [$"可用 {SnapshotTables.MiB(m.PhysicalAvailable * m.PageSize)} MiB"] }
                    ]
                },
                Distribution(snapshot.Lists, ratio),
                table
            ]
        };
    }

    private static Node Distribution(PageLists? lists, double used)
    {
        var parts = new List<(string Name, string Color, double Fraction)> { ("已用", "#4784d4", used) };
        double standby = lists?.Standby.Sum() ?? 0;
        double available = standby + (lists?.Zeroed ?? 0) + (lists?.Free ?? 0);
        if (lists is not null && available > 0)
        {
            // 两次系统查询并非原子操作。保持总可用量不变，按列表内部比例拆分可用区。
            double scale = (1 - used) / available;
            parts.Add(("备用", "#179884", standby * scale));
            parts.Add(("已清零", "#91cbbc", lists.Zeroed * scale));
            parts.Add(("空闲", "#e4ae49", lists.Free * scale));
        }
        else
        {
            parts.Add(("可用", "#65c3ac", 1 - used));
        }

        return new Div
        {
            Style = "margin:4px 0;",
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
