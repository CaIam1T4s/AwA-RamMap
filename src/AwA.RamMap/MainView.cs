using AwA.Arc;
using AwAUI;
using AwAUI.Platform;
using AwAUI.UI;
using Button = AwA.Arc.Button;

namespace AwA.RamMap;

internal sealed class MainView(Window window) : Component
{
    private sealed record Page(string Name, string Description, params string[] Headers)
    {
        public TableColumn[] Columns { get; } = Headers.Select((name, index) =>
            new TableColumn(name, name, AlignRight: index > 0, Sortable: false)).ToArray();
    }

    private static readonly Page[] Pages = [
        new("使用统计", "按内存用途和页面状态汇总", "用途", "总计", "活动", "备用", "已修改", "修改未写回", "转换中", "已清零", "空闲", "损坏"),
        new("进程", "按进程查看工作集", "进程名称", "PID", "私有", "备用", "已修改", "页表", "总计"),
        new("优先级摘要", "按优先级查看备用列表", "优先级", "备用", "重新分配"),
        new("物理页", "查看每个物理页的用途和归属", "物理地址", "用途", "状态", "优先级", "进程", "虚拟地址", "文件名"),
        new("物理范围", "查看物理内存地址范围", "起始地址", "结束地址", "大小"),
        new("文件摘要", "按文件汇总驻留内存", "文件名", "总计", "活动", "备用", "已修改", "修改未写回", "转换中"),
        new("文件详细信息", "查看文件对应的物理页", "文件名", "文件偏移", "物理地址", "状态", "优先级")
    ];

    private static readonly (string Name, string Color)[] Uses = [
        ("进程私有", "#e9c64a"), ("映射文件", "#64acdf"), ("共享内存", "#89cfcb"),
        ("页表", "#95ab54"), ("分页池", "#b58b36"), ("非分页池", "#815534"),
        ("系统 PTE", "#c54848"), ("会话私有", "#705fc6"), ("元文件", "#db78ad"),
        ("AWE", "#364354"), ("驱动锁定", "#8996a4"), ("内核栈", "#ec9751"),
        ("未使用", "#c6cdd6"), ("总计", "transparent")
    ];

    // Arc 按集合引用比较表格属性；窗口状态变化不应重建未变化的单元格。
    private readonly TableRow[] usageRows = Uses.Select(UsageRow).ToArray();
    private Page current = Pages[0];
    private bool showAbout;

    private readonly Ref<Element> titleRegion = new();
    private readonly Ref<Element> themeButton = new();

    protected override void OnMount()
    {
        ArcTheme.Attach(Root!);
        window.NonClientHitTest = HitTest;
        window.StateChanged += UpdateCaption;
    }

    protected override void OnUnmount()
    {
        window.StateChanged -= UpdateCaption;
        window.NonClientHitTest = null;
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
                Style = "display:flex;align-items:center;padding:4px 12px;",
                Children = [
                    Menu("文件", Disabled("open", "打开快照…"), Disabled("save", "保存快照…"),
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
                    current = Pages.First(page => page.Name == name);
                    showAbout = false;
                    Invalidate();
                },
                Children = [new TabsList
                {
                    Children = [.. Pages.Select(page => new TabsTrigger { Value = page.Name, Children = [page.Name] })]
                }]
            },
            new Div
            {
                Class = "bg-surface border border-border",
                Style = "flex:1;min-height:0;overflow:auto;margin:8px 16px;border-radius:8px;",
                Children = [current == Pages[0] ? Overview() : Details()]
            },
            new Div
            {
                Class = "bg-surface border-t border-border",
                Style = "display:flex;align-items:center;gap:8px;padding:6px 16px;",
                Children = [
                    new Div { Class = "text-secondary", Style = "flex:1;", Children = [showAbout
                        ? "AwA-RamMap  ·  Windows 内存分析工具  ·  AwAUI + Arc / .NET 10"
                        : $"{current.Description}   ·   尚未采集数据"] },
                    new Button
                    {
                        Size = ControlSize.Small,
                        Variant = ButtonVariant.Secondary,
                        Disabled = true,
                        Children = [new Svg(ArcIcons.RefreshCw) { Width = 14, Height = 14 }, "刷新"]
                    },
                    new Button
                    {
                        Size = ControlSize.Small,
                        Variant = ButtonVariant.Secondary,
                        OnClick = _ => window.Close(),
                        Children = [new Svg(ArcIcons.X) { Width = 14, Height = 14 }, "关闭"]
                    }
                ]
            }
        ]
    };

    private static ArcMenuItem Disabled(string id, string label) => new(id, label, Shortcut: "未接入", IsEnabled: false);

    private static DropdownMenu Menu(string title, params ArcMenuItem[] items) => new()
    {
        Trigger = new Button { Size = ControlSize.Small, Variant = ButtonVariant.Ghost, Children = [title] },
        Items = items
    };

    private Node Overview() => new Div
    {
        Style = "padding:8px;",
        Children = [
            new Div
            {
                Class = "bg-surface-muted text-secondary",
                Style = "margin:0 0 8px 34px;border-radius:6px;padding:6px 12px;",
                Children = ["页面状态分布   ·   暂无数据"]
            },
            new Div
            {
                Style = "display:flex;gap:12px;",
                Children = [
                    new Div { Class = "bg-surface-muted", Style = "width:22px;border-radius:6px;", AriaLabel = "用途分布：暂无数据" },
                    new Div { Style = "flex:1;min-width:0;", Children = [Details()] }
                ]
            }
        ]
    };

    private static TableRow UsageRow((string Name, string Color) use)
    {
        var cells = Pages[0].Headers.ToDictionary(name => name, name => name == "用途" ? use.Name : "—");
        var label = new Div
        {
            Style = "display:flex;align-items:center;gap:6px;",
            Children = [
                new Div { Style = $"width:9px;height:12px;border-radius:2px;background:{use.Color};" },
                use.Name
            ]
        };
        return new TableRow(use.Name, cells, new Dictionary<string, Node> { ["用途"] = label });
    }

    private Table Details() => new()
    {
        Key = current.Name,
        Columns = current.Columns,
        Rows = current == Pages[0] ? usageRows : [],
        MotionLevelOverride = ArcMotionLevel.Off,
        EmptyText = "尚未采集数据",
        ShowFooter = false,
        Density = TableDensity.Compact,
        Striped = true,
        Bordered = true
    };
}
