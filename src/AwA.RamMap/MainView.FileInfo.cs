using AwA.Arc;
using AwAUI.UI;
using Button = AwA.Arc.Button;

namespace AwA.RamMap;

internal sealed partial class MainView
{
    private void ShowFileInfo()
    {
        showFileInfo = true;
        Invalidate();
    }

    private void CloseFileInfo()
    {
        showFileInfo = false;
        Invalidate();
    }

    private Dialog FileInfoDialog()
    {
        var status = FileInfoStatus.Query();
        return new Dialog
        {
            Open = showFileInfo,
            OpenChanged = open => { if (!open) CloseFileInfo(); },
            Children = [new DialogContent
            {
                CloseLabel = "关闭",
                Children = [
                    new DialogTitle { Children = ["FileInfo 路径驱动"] },
                    new Badge { Children = [status.Available ? "设备已连接" : status.ServiceDisabled ? "服务已禁用" : status.ServiceInstalled ? "服务未运行" : "未安装"] },
                    new DialogDescription { Children = [status.Message] },
                    new Div { Class = "text-secondary", Children = [$"Win32 错误码：{status.ErrorCode}"] },
                    new Div { Children = ["FileInfo 是 Windows 内部接口。本项目不会自动下载、安装、启用驱动或修改系统服务；驱动不可用时，物理页仍可分析，但文件完整路径显示为未知。"] },
                    new Div { Children = ["若你已从可信来源安装驱动，请在服务管理器中确认 FileInfo 服务已启动，必要时按驱动文档重启系统。当前不会自动修改服务配置。"] },
                    new Button
                    {
                        Size = ControlSize.Small, Variant = ButtonVariant.Secondary,
                        Children = ["打开服务管理器"], OnClick = _ =>
                        {
                            try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("services.msc") { UseShellExecute = true }); }
                            catch (Exception ex) { notifications.Show($"无法打开服务管理器：{ex.Message}", tone: ToastTone.Danger, durationMs: 0); }
                        }
                    },
                    new Button { Size = ControlSize.Small, Variant = ButtonVariant.Ghost, Children = ["重新检测"], OnClick = _ => Invalidate() }
                ]
            }]
        };
    }
}
