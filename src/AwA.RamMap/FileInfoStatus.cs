using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace AwA.RamMap;

internal readonly record struct FileInfoStatus(bool Available, int ErrorCode, string Message)
{
    public static FileInfoStatus Query()
    {
        using var handle = CreateFileW(@"\\?\GLOBALROOT\Device\FileInfo", 0x80000000, 7, 0, 3, 0, 0);
        if (!handle.IsInvalid) return new(true, 0, "FileInfo 设备已连接，可以解析物理页文件路径。");
        int error = Marshal.GetLastWin32Error();
        string message = error switch
        {
            2 or 3 => "未找到 FileInfo 设备。RAMMap 通常需要 FileInfo 驱动才能解析物理页文件路径。",
            5 => "访问 FileInfo 设备被拒绝。请确认程序以管理员身份运行。",
            1060 => "FileInfo 服务未安装。",
            1058 => "FileInfo 服务已安装但被禁用。",
            _ => $"无法打开 FileInfo 设备（Win32 {error}）。"
        };
        return new(false, error, message);
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern SafeFileHandle CreateFileW(string name, uint access, uint share, nint security,
        uint creation, uint flags, nint template);
}
