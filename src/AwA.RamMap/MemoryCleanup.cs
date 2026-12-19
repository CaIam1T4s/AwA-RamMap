using System.ComponentModel;
using System.Runtime.InteropServices;

namespace AwA.RamMap;

// SYSTEM_MEMORY_LIST_COMMAND，和只读采集入口分离。
internal enum MemoryCommand
{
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
        MemoryPrivileges.Run(() =>
        {
            int status = NtSetSystemInformation(SystemMemoryListInformation, in command, sizeof(int));
            if (status < 0) throw new Win32Exception(RtlNtStatusToDosError(status));
        });
    }

    [DllImport("ntdll.dll")]
    private static extern int NtSetSystemInformation(int infoClass, in MemoryCommand command, int length);

    [DllImport("ntdll.dll")]
    private static extern int RtlNtStatusToDosError(int status);
}
