using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace AwA.RamMap;

// FileInfo 是可选的 Windows 内部接口。只保留与当前 PFN 查询匹配的路径，不保留对象键或原始日志。
internal static class PageFileNames
{
    private const int MaxBytes = 32 * 1024 * 1024;
    private const uint Enumerate = 0x22000F;

    public static string?[]? Resolve(Dictionary<ulong, ushort> groups, out string? error)
    {
        error = null;
        if (groups.Count == 0) return null;
        using var device = CreateFileW(@"\\?\GLOBALROOT\Device\FileInfo", 0x80000000, 7, 0, 3, 0, 0);
        if (device.IsInvalid)
        {
            error = $"FileInfo 驱动不可用（Win32 {Marshal.GetLastWin32Error()}），物理页文件路径将显示为未知。";
            return null;
        }
        // 请求版本与返回的日志布局版本是两个独立字段。仅在版本不匹配时尝试另一版本。
        int[] request = [Environment.OSVersion.Version.Build >= 22000 ? 16 : 15, 3, 0];
        int size = 4 * 1024 * 1024;
        for (int attempt = 0; attempt < 5; attempt++)
        {
            var buffer = new byte[size];
            try
            {
                if (DeviceIoControl(device, Enumerate, request, 12, buffer, size, out int written, 0))
                {
                    if ((uint)written > size) return null;
                    return Parse(buffer.AsSpan(0, written), groups, FileWorkingSets.DriveNames());
                }
                int win32Error = Marshal.GetLastWin32Error();
                if (win32Error == 643 && attempt == 0)
                {
                    request[0] = request[0] == 15 ? 16 : 15;
                    continue;
                }
                if (win32Error is not (122 or 234) || size == MaxBytes || written > MaxBytes)
                {
                    error = $"FileInfo 枚举失败（Win32 {win32Error}），物理页文件路径将显示为未知。";
                    return null;
                }
                size = Math.Min(MaxBytes, Math.Max(size * 2, written + 1024 * 1024));
            }
            finally { Array.Clear(buffer); }
        }
        error = "FileInfo 驱动返回的数据不完整，物理页文件路径将显示为未知。";
        return null;
    }

    public static string?[]? Resolve(Dictionary<ulong, ushort> groups) => Resolve(groups, out _);

    private static ushort U16(ReadOnlySpan<byte> data, int offset) => BinaryPrimitives.ReadUInt16LittleEndian(data[offset..]);
    private static uint U32(ReadOnlySpan<byte> data, int offset) => BinaryPrimitives.ReadUInt32LittleEndian(data[offset..]);
    private static ulong U64(ReadOnlySpan<byte> data, int offset) => BinaryPrimitives.ReadUInt64LittleEndian(data[offset..]);

    // x64 PFNL：40 字节日志头，记录头低 3 位为类型，随后 28 位为含头的记录长度。
    internal static string?[]? Parse(ReadOnlySpan<byte> log, Dictionary<ulong, ushort> groups,
        Dictionary<string, string> drives)
    {
        if (log.Length < 40 || U16(log, 2) != 13 || U32(log, 4) != 0x43435341 || U32(log, 8) != log.Length)
            return null;
        uint count = U32(log, 32);
        var volumes = new Dictionary<(ulong Key, uint Sequence), string>();
        var paths = new string?[groups.Count];
        var seen = new HashSet<ushort>();
        log = log[40..];
        for (int i = 0; i < count; i++)
        {
            if (log.Length < 16) return null;
            uint header = U32(log, 0);
            int size = (int)((header >> 3) & 0x0FFFFFFF);
            if (size < 16 || size > log.Length) return null;
            var entry = log[..size];
            log = log[size..];
            switch (header & 7)
            {
                case 2 when size >= 56:
                    int bytes = U16(entry, 40);
                    if (bytes == 0 || (bytes & 1) != 0 || bytes > size - 56) return null;
                    string volume = Encoding.Unicode.GetString(entry.Slice(56, bytes));
                    if (!volume.StartsWith(@"\Device\", StringComparison.OrdinalIgnoreCase) || volume.Contains('\0')) continue;
                    volumes[(U64(entry, 24), U32(entry, 8))] = drives.GetValueOrDefault(volume, volume);
                    break;
                case 0 when size >= 44:
                    if (!groups.TryGetValue(U64(entry, 16), out ushort group)) continue;
                    if (!seen.Add(group)) { paths[group - 1] = null; continue; }
                    if (!volumes.TryGetValue((U64(entry, 24), U32(entry, 32)), out string? root)) continue;
                    int length = U16(entry, 42) * 2;
                    if (length == 0 || length > size - 44) return null;
                    string name = Encoding.Unicode.GetString(entry.Slice(44, length));
                    if (name[0] == '\\' && !name.Contains('\0') && root.Length + name.Length <= 32767)
                        paths[group - 1] = root + name;
                    break;
            }
        }
        return log.IsEmpty && paths.Any(p => p is not null) ? paths : null;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern SafeFileHandle CreateFileW(string name, uint access, uint share, nint security,
        uint creation, uint flags, nint template);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool DeviceIoControl(SafeFileHandle device, uint code, int[] request, int requestBytes,
        [Out] byte[] buffer, int capacity, out int written, nint overlapped);
}
