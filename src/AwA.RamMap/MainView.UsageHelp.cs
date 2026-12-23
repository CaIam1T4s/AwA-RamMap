using AwA.Arc;
using AwAUI.UI;

namespace AwA.RamMap;

internal sealed partial class MainView
{
    private Dialog UsageHelpDialog() => new()
    {
        Open = showUsageHelp,
        OpenChanged = open => { showUsageHelp = open; Invalidate(); },
        Children = [new DialogContent
        {
            CloseLabel = "关闭",
            Children = [
                new DialogTitle { Children = ["AwA-RamMap 使用说明"] },
                new DialogDescription { Children = ["本工具以后台快照分析 Windows 物理内存。常规指标可能互相重叠，不能简单相加。"] },
                new Div { Children = ["使用统计：查看物理内存、提交、系统缓存、页面用途和页面状态。点击用途统计单元格可进入对应物理页。"] },
                new Div { Children = ["进程：按名称或 PID 筛选。采集归属信息后，点击进程行可查看其私有物理页。"] },
                new Div { Children = ["物理页：支持用途、状态、备用优先级、映像类型筛选，以及地址、页框号、PID、虚拟地址、文件偏移和 Pool Tag 查找。"] },
                new Div { Children = ["文件摘要：物理页统计与进程映射统计分开显示。文件详细信息可展开文件对象、状态和逐页记录。"] },
                new Div { Children = ["快捷键：F5 刷新实时数据；Ctrl+F 聚焦当前查找框；F3/Shift+F3 定位下一项/上一项。"] },
                new Div { Children = ["快照：.awaram 是本项目格式；可导入已验证的 RAMMap amd64 .RMP 快照。离线视图不会补采本机数据。文件菜单的「快照信息」会说明来源和缺失字段。"] },
                new Div { Children = ["表格：左键选中行后右键可复制当前行、当前可见表格或完整路径；文件树会恢复当前文件的展开状态。打开、刷新和 RMP 解析可以在右下角进度提示中请求取消。"] },
                new Div { Children = ["清理：清理操作影响整台计算机，必须通过确认对话框明确触发。"] }
            ]
        }]
    };
}
