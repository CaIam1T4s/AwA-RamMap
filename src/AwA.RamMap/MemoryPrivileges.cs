using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;

namespace AwA.RamMap;

internal static class MemoryPrivileges
{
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

    public static void Run(Action action, string privilege = "SeProfileSingleProcessPrivilege", bool requireDebug = false)
    {
        // 只在本次调用的临时令牌上启用已有权限，不改变进程令牌，也不请求 UAC 提权。
        using var identity = WindowsIdentity.GetCurrent(TokenAccessLevels.Duplicate | TokenAccessLevels.Query);
        const TokenAccessLevels access = TokenAccessLevels.Query | TokenAccessLevels.Duplicate |
            TokenAccessLevels.Impersonate | TokenAccessLevels.AdjustPrivileges;
        if (!DuplicateTokenEx(identity.AccessToken, access, 0, SecurityImpersonation, TokenImpersonation, out var token))
            throw new Win32Exception(Marshal.GetLastWin32Error());

        using (token)
        {
            Enable(privilege);
            if (requireDebug) Enable("SeDebugPrivilege");
            WindowsIdentity.RunImpersonated(token, action);
        }

        void Enable(string name)
        {
            if (!LookupPrivilegeValueW(null, name, out var luid))
                throw new Win32Exception(Marshal.GetLastWin32Error());
            var privileges = new TokenPrivileges { Count = 1, Privilege = luid, Attributes = PrivilegeEnabled };
            bool enabled = AdjustTokenPrivileges(token, false, in privileges, 0, 0, 0);
            int error = Marshal.GetLastWin32Error();
            // 即使函数返回成功，也可能是 ERROR_NOT_ALL_ASSIGNED。
            if (error == 1300)
                throw new UnauthorizedAccessException($"请以管理员身份运行，缺少 {name}。");
            if (!enabled || error != 0) throw new Win32Exception(error);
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
}
