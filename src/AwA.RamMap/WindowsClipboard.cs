using System.ComponentModel;
using System.Runtime.InteropServices;

namespace AwA.RamMap;

internal static class WindowsClipboard
{
    private const uint GlobalMoveable = 0x0002;
    private const uint ClipboardUnicodeText = 13;

    public static void SetText(string text)
    {
        Exception? last = null;
        for (int attempt = 0; attempt < 4; attempt++)
        {
            try
            {
                SetTextOnce(text);
                return;
            }
            catch (Win32Exception ex) when (ex.NativeErrorCode is 5 or 170)
            {
                last = ex;
                Thread.Sleep(20 * (attempt + 1));
            }
        }
        throw last ?? new Win32Exception();
    }

    private static void SetTextOnce(string text)
    {
        if (!OpenClipboard(nint.Zero)) throw new Win32Exception(Marshal.GetLastWin32Error());
        nint memory = nint.Zero;
        try
        {
            if (!EmptyClipboard()) throw new Win32Exception(Marshal.GetLastWin32Error());
            byte[] bytes = System.Text.Encoding.Unicode.GetBytes(text + '\0');
            memory = GlobalAlloc(GlobalMoveable, (nuint)bytes.Length);
            if (memory == nint.Zero) throw new Win32Exception(Marshal.GetLastWin32Error());
            nint locked = GlobalLock(memory);
            if (locked == nint.Zero) throw new Win32Exception(Marshal.GetLastWin32Error());
            try { Marshal.Copy(bytes, 0, locked, bytes.Length); }
            finally { GlobalUnlock(memory); }
            if (SetClipboardData(ClipboardUnicodeText, memory) == nint.Zero)
                throw new Win32Exception(Marshal.GetLastWin32Error());
            memory = nint.Zero;
        }
        finally
        {
            if (memory != nint.Zero) GlobalFree(memory);
            CloseClipboard();
        }
    }

    [DllImport("user32.dll", SetLastError = true)] private static extern bool OpenClipboard(nint owner);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool CloseClipboard();
    [DllImport("user32.dll", SetLastError = true)] private static extern bool EmptyClipboard();
    [DllImport("user32.dll", SetLastError = true)] private static extern nint SetClipboardData(uint format, nint data);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern nint GlobalAlloc(uint flags, nuint bytes);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern nint GlobalLock(nint memory);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool GlobalUnlock(nint memory);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern nint GlobalFree(nint memory);
}
