using AwA.Arc;
using AwAUI.UI;
using Button = AwA.Arc.Button;

namespace AwA.RamMap;

internal sealed class MainView(Action close) : Component
{
    private sealed record Page(string Name, string Description, params string[] Columns);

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

    private Page current = Pages[0];
    private bool showAbout;

    protected override void OnMount()
    {
        ArcTheme.Attach(Root!);
        ArcTheme.Apply(theme => theme.Light().Compact().Accent("#2166b1"));
    }

    protected override Node Build() => new Div
    {
        Style = "display:flex;flex-direction:column;height:100%;background:#f5f7fa;color:#182535;font-size:14px;",
        Children = [
            new Div
            {
                Style = "display:flex;align-items:center;padding:4px 12px;background:white;",
                Children = [
                    Menu("文件", Disabled("open", "打开快照…"), Disabled("save", "保存快照…"),
                        new ArcMenuItem("exit", "退出", OnClick: close)),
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
                Style = "flex:1;min-height:0;overflow:auto;margin:8px 16px;background:white;border:1px solid #dce3ec;border-radius:8px;",
                Children = [current == Pages[0] ? Overview() : Details()]
            },
            new Div
            {
                Style = "display:flex;align-items:center;gap:16px;padding:0 16px 12px;",
                Children = [
                    new Button { Disabled = true, Children = ["刷新"] },
                    new Div { Style = "flex:1;color:#52647a;", Children = [showAbout
                        ? "AwA-RamMap  ·  Windows 内存分析工具  ·  AwAUI + Arc / .NET 10"
                        : $"{current.Description}   ·   尚未采集数据"] },
                    new Button { Variant = ButtonVariant.Secondary, OnClick = _ => close(), Children = ["关闭"] }
                ]
            }
        ]
    };

    private static ArcMenuItem Disabled(string id, string label) => new(id, label, Shortcut: "未接入", IsEnabled: false);

    private static DropdownMenu Menu(string title, params ArcMenuItem[] items) => new()
    {
        Trigger = new Button { Variant = ButtonVariant.Ghost, Children = [title] },
        Items = items
    };

    private Node Overview() => new Div
    {
        Style = "padding:8px;",
        Children = [
            new Div
            {
                Style = "margin:0 0 8px 34px;background:#e9eef5;border-radius:4px;padding:6px 12px;color:#52647a;",
                Children = ["页面状态分布   ·   暂无数据"]
            },
            new Div
            {
                Style = "display:flex;gap:12px;",
                Children = [
                    new Div { Style = "width:22px;background:#e9eef5;border-radius:4px;", AriaLabel = "用途分布：暂无数据" },
                    new Div { Style = "flex:1;min-width:0;", Children = [Details()] }
                ]
            }
        ]
    };

    private static TableRow UsageRow((string Name, string Color) use)
    {
        var cells = Pages[0].Columns.ToDictionary(name => name, name => name == "用途" ? use.Name : "—");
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
        Columns = current.Columns.Select((name, index) => new TableColumn(name, name, AlignRight: index > 0, Sortable: false)).ToArray(),
        Rows = current == Pages[0] ? Uses.Select(UsageRow).ToArray() : [],
        EmptyText = "尚未采集数据",
        ShowFooter = false,
        Density = TableDensity.Compact,
        Striped = true,
        Bordered = true
    };
}
