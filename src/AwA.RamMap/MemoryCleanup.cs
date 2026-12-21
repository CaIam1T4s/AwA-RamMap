using System.ComponentModel;
using System.Runtime.InteropServices;

namespace AwA.RamMap;

internal enum MemoryCommand
{
    // 单独走文件系统缓存 API，不是 SYSTEM_MEMORY_LIST_COMMAND。
    EmptySystemWorkingSet = -1,
    // 以下值对应 SYSTEM_MEMORY_LIST_COMMAND。
    EmptyWorkingSets = 2,
    FlushModified = 3,
    PurgeStandby = 4,
    PurgeLowPriority = 5
}

internal static class MemoryCleanup
{
    private const int SystemMemoryListInformation = 80;

    public static void Execute(MemoryCommand command)
    {
        if (!Enum.IsDefined(command)) throw new ArgumentOutOfRangeException(nameof(command));
        if (command == MemoryCommand.EmptySystemWorkingSet)
        {
            MemoryPrivileges.Run(() =>
            {
                // 两个 SIZE_T 均为 -1 表示清空缓存工作集，flags=0 保留原有上下限策略。
                if (!SetSystemFileCacheSize(nuint.MaxValue, nuint.MaxValue, 0))
                    throw new Win32Exception(Marshal.GetLastWin32Error());
            }, privilege: "SeIncreaseQuotaPrivilege");
            return;
        }

        MemoryPrivileges.Run(() =>
        {
            int status = NtSetSystemInformation(SystemMemoryListInformation, in command, sizeof(int));
            if (status < 0) throw new Win32Exception(RtlNtStatusToDosError(status));
        });
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetSystemFileCacheSize(nuint minimum, nuint maximum, uint flags);

    [DllImport("ntdll.dll")]
    private static extern int NtSetSystemInformation(int infoClass, in MemoryCommand command, int length);

    [DllImport("ntdll.dll")]
    private static extern int RtlNtStatusToDosError(int status);
}
