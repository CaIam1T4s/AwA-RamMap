using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;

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
    private const uint PrivilegeEnabled = 2;
    private const int SecurityImpersonation = 2;
    private const int TokenImpersonation = 2;

    [StructLayout(LayoutKind.Sequential)]
    private struct Luid
    {
        public uint Low;
        public int High;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct TokenPrivileges
    {
        public uint Count;
        public Luid Privilege;
        public uint Attributes;
    }

    public static void Execute(MemoryCommand command)
    {
        if (!Enum.IsDefined(command)) throw new ArgumentOutOfRangeException(nameof(command));

        // 只在本次调用的临时令牌上启用已有权限，不改变进程令牌，也不请求 UAC 提权。
        using var identity = WindowsIdentity.GetCurrent(TokenAccessLevels.Duplicate | TokenAccessLevels.Query);
        const TokenAccessLevels access = TokenAccessLevels.Query | TokenAccessLevels.Duplicate |
            TokenAccessLevels.Impersonate | TokenAccessLevels.AdjustPrivileges;
        if (!DuplicateTokenEx(identity.AccessToken, access, 0, SecurityImpersonation, TokenImpersonation, out var token))
            throw new Win32Exception(Marshal.GetLastWin32Error());

        using (token)
        {
            if (!LookupPrivilegeValueW(null, "SeProfileSingleProcessPrivilege", out var luid))
                throw new Win32Exception(Marshal.GetLastWin32Error());
            var privileges = new TokenPrivileges { Count = 1, Privilege = luid, Attributes = PrivilegeEnabled };
            bool enabled = AdjustTokenPrivileges(token, false, in privileges, 0, 0, 0);
            int error = Marshal.GetLastWin32Error();
            // 即使函数返回成功，也可能是 ERROR_NOT_ALL_ASSIGNED。
            if (error == 1300)
                throw new UnauthorizedAccessException("当前账户缺少分析单个进程的权限，请以管理员身份运行。");
            if (!enabled || error != 0) throw new Win32Exception(error);

            WindowsIdentity.RunImpersonated(token, () =>
            {
                int status = NtSetSystemInformation(SystemMemoryListInformation, in command, sizeof(int));
                if (status < 0) throw new Win32Exception(RtlNtStatusToDosError(status));
            });
        }
    }

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool DuplicateTokenEx(SafeAccessTokenHandle source, TokenAccessLevels access,
        nint attributes, int level, int type, out SafeAccessTokenHandle duplicate);

    [DllImport("advapi32.dll", ExactSpelling = true, CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool LookupPrivilegeValueW(string? system, string name, out Luid luid);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool AdjustTokenPrivileges(SafeAccessTokenHandle token, bool disableAll,
        in TokenPrivileges privileges, int length, nint previous, nint returned);

    [DllImport("ntdll.dll")]
    private static extern int NtSetSystemInformation(int infoClass, in MemoryCommand command, int length);

    [DllImport("ntdll.dll")]
    private static extern int RtlNtStatusToDosError(int status);
}
