using AwA.Arc;
using AwAUI.UI;
using Button = AwA.Arc.Button;

namespace AwA.RamMap;

internal sealed partial class MainView
{
    private sealed record CleanupOption(MemoryCommand Command, string Name, string Impact);

    private static readonly CleanupOption[] CleanupOptions = [
        new(MemoryCommand.EmptyWorkingSets, "进程工作集", "将尝试缩减所有进程的工作集。应用再次访问这些页面时可能出现卡顿。"),
        new(MemoryCommand.EmptySystemWorkingSet, "系统工作集", "将缩减文件系统缓存的工作集。后续文件访问可能变慢，并增加磁盘读取。"),
        new(MemoryCommand.FlushModified, "已修改页面列表", "将请求系统写回已修改的页面，可能在短时间内产生大量磁盘写入。"),
        new(MemoryCommand.PurgeStandby, "备用列表", "将丢弃所有优先级的备用缓存，后续访问可能需要重新读取磁盘。"),
        new(MemoryCommand.PurgeLowPriority, "优先级 0 备用列表", "将丢弃最低优先级的备用缓存，后续访问可能需要重新读取磁盘。")
    ];

    private CleanupOption? pendingCleanup;
    private bool CanClean => !busy && tables is not null && snapshotName is null;

    private DropdownMenu CleanupMenu() => Menu("清空", [.. CleanupOptions.Select(option =>
        new ArcMenuItem(option.Command.ToString(), option.Name, IsEnabled: CanClean, OnClick: () =>
        {
            if (!CanClean) return;
            pendingCleanup = option;
            Invalidate();
        }))]);

    private void DismissCleanup()
    {
        pendingCleanup = null;
        Invalidate();
    }

    private Dialog CleanupDialog() => new()
    {
        Open = pendingCleanup is not null,
        OpenChanged = open => { if (!open) DismissCleanup(); },
        Children = [new DialogContent
        {
            CloseLabel = "取消",
            Children = [
                new DialogHeader
                {
                    Children = [
                        new DialogTitle { Children = [$"清空{pendingCleanup?.Name}？"] },
                        new DialogDescription { Children = [$"此操作影响整台计算机。{pendingCleanup?.Impact}"] }
                    ]
                },
                new DialogFooter
                {
                    Children = [
                        new Button
                        {
                            Size = ControlSize.Small, Variant = ButtonVariant.Secondary,
                            Children = ["取消"], OnClick = _ => DismissCleanup()
                        },
                        new Button
                        {
                            Size = ControlSize.Small, Variant = ButtonVariant.Danger,
                            Children = ["确认清空"], Disabled = !CanClean,
                            OnClick = e =>
                            {
                                if (!CanClean || pendingCleanup is not { } option) return;
                                DismissCleanup();
                                _ = RunAsync(Operation.Refresh, option);
                            }
                        }
                    ]
                }
            ]
        }]
    };
}
