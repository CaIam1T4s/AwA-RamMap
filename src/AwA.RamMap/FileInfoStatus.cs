using System.Runtime.InteropServices;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace AwA.RamMap;

internal readonly record struct FileInfoStatus(bool Available, int ErrorCode, string Message,
    bool ServiceInstalled, bool ServiceDisabled)
{
    public static FileInfoStatus Query()
    {
        bool installed = false, disabled = false;
        try
        {
            using var service = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\FileInfo");
            if (service is not null)
            {
                installed = true;
                disabled = Convert.ToInt32(service.GetValue("Start", -1)) == 4;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException) { }

        using var handle = CreateFileW(@"\\?\GLOBALROOT\Device\FileInfo", 0x80000000, 7, 0, 3, 0, 0);
        if (!handle.IsInvalid) return new(true, 0, "FileInfo 设备已连接，可以解析物理页文件路径。", installed, disabled);
        int error = Marshal.GetLastWin32Error();
        string message = disabled
            ? "FileInfo 服务已安装但被禁用。请在服务管理器中检查启动类型。"
            : !installed && error is 2 or 3
                ? "未找到 FileInfo 服务或设备。RAMMap 通常需要 FileInfo 驱动才能解析物理页文件路径。"
                : installed && error is 2 or 3
                    ? "FileInfo 服务已安装但未运行。请在服务管理器中启动服务，必要时按驱动文档重启系统。"
                    : error == 5
                        ? "访问 FileInfo 设备被拒绝。请确认程序以管理员身份运行。"
                        : $"无法打开 FileInfo 设备（Win32 {error}）。";
        return new(false, error, message, installed, disabled);
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern SafeFileHandle CreateFileW(string name, uint access, uint share, nint security,
        uint creation, uint flags, nint template);
}
