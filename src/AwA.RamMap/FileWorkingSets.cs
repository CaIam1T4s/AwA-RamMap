using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace AwA.RamMap;

internal readonly record struct FileResidentPages(int ProcessId, int Pages, int? Views = null, int? SharedPages = null);
internal sealed record ResidentFile(string Path, FileResidentPages[] Processes)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public long? Views => Processes.All(p => p.Views.HasValue) ? Processes.Sum(p => (long)p.Views!.Value) : null;
    [System.Text.Json.Serialization.JsonIgnore]
    public long? SharedPages => Processes.All(p => p.SharedPages.HasValue) ? Processes.Sum(p => (long)p.SharedPages!.Value) : null;
}

internal sealed record FileWorkingSets(int ScannedProcesses, ResidentFile[] Files)
{
    // 仅查询工作集与映射元数据，不读取进程内存内容，不请求调试权限。
    public static FileWorkingSets Capture(ProcessMemory[] processes)
    {
        var files = new Dictionary<string, List<FileResidentPages>>(StringComparer.OrdinalIgnoreCase);
        var drives = DriveNames();
        var pages = new ulong[65536];
        var name = new char[32768];
        int scanned = 0;
        foreach (var process in processes)
        {
            using var handle = OpenProcess(0x0400 | 0x0010, false, process.Id); // QUERY_INFORMATION | VM_READ
            if (handle.IsInvalid || !ReadWorkingSet(handle, ref pages, out int count)) continue;
            scanned++;
            var byPath = new Dictionary<string, (int Pages, int Views, int Shared)>(StringComparer.OrdinalIgnoreCase);
            foreach (var mapping in CountMappings(handle, pages, count))
            {
                int length = K32GetMappedFileNameW(handle, mapping.Key, name, name.Length);
                if (length <= 0 || length >= name.Length) continue;
                string path = ToDisplayPath(new string(name, 0, length), drives);
                var previous = byPath.GetValueOrDefault(path);
                byPath[path] = (previous.Pages + mapping.Value.Pages, previous.Views + 1,
                    previous.Shared + mapping.Value.Shared);
            }
            foreach (var (path, resident) in byPath)
            {
                if (!files.TryGetValue(path, out var uses)) files[path] = uses = [];
                uses.Add(new(process.Id, resident.Pages, resident.Views, resident.Shared));
            }
        }

        return new(scanned, files.Select(pair => new ResidentFile(pair.Key,
            [.. pair.Value.OrderByDescending(p => p.Pages)]))
            .OrderByDescending(file => file.Processes.Sum(p => (long)p.Pages)).ToArray());
    }

    private static bool ReadWorkingSet(SafeProcessHandle handle, ref ulong[] buffer, out int count)
    {
        count = 0;
        // ERROR_BAD_LENGTH：工作集可能在两次调用之间增长。限制临时缓冲区至 32 MiB。
        while (!K32QueryWorkingSet(handle, buffer, buffer.Length * sizeof(ulong)))
        {
            if (Marshal.GetLastWin32Error() != 24 || buffer.Length >= 4 * 1024 * 1024) return false;
            buffer = new ulong[buffer.Length * 2];
        }
        if (buffer[0] >= (ulong)buffer.Length) return false;
        count = SelectMappedPages(buffer);
        return true;
    }

    internal static int SelectMappedPages(ulong[] buffer)
    {
        int count = 0;
        // x64 PSAPI_WORKING_SET_BLOCK：Shared 位为 8，ShareCount 位于 5–7 位。
        // 排除进程私有页（含写时复制产生的私有副本）。
        for (int i = 1; i <= (int)buffer[0]; i++)
        {
            ulong block = buffer[i];
            if ((block & 0x100) != 0) buffer[++count] = block;
        }
        Array.Sort(buffer, 1, count);
        return count;
    }

    internal static bool IsSharedReference(ulong block) => (block & 0x100) != 0 && ((block >> 5) & 7) > 1;

    private static Dictionary<nuint, (int Pages, int Shared)> CountMappings(SafeProcessHandle handle, ulong[] pages, int count)
    {
        var mappings = new Dictionary<nuint, (int Pages, int Shared)>();
        for (int i = 1; i <= count;)
        {
            nuint address = (nuint)(pages[i++] & ~0xfffUL);
            if (VirtualQueryEx(handle, address, out var region, (nuint)Marshal.SizeOf<MemoryRegion>()) == 0)
                break;
            nuint end = region.BaseAddress + region.RegionSize;
            int start = i - 1;
            while (i <= count && (pages[i] & ~0xfffUL) < end) i++;
            if (region.Type is not (0x40000 or 0x1000000)) continue; // MEM_MAPPED | MEM_IMAGE
            var previous = mappings.GetValueOrDefault(region.AllocationBase);
            int shared = previous.Shared;
            for (int j = start; j < i; j++) if (IsSharedReference(pages[j])) shared++;
            mappings[region.AllocationBase] = (previous.Pages + i - start, shared);
        }
        return mappings;
    }

    internal static Dictionary<string, string> DriveNames()
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var target = new char[4096];
        foreach (string root in Environment.GetLogicalDrives())
        {
            string drive = root[..2];
            int length = QueryDosDeviceW(drive, target, target.Length);
            if (length > 0) result[new string(target, 0, Array.IndexOf(target, '\0', 0, length))] = drive;
        }
        return result;
    }

    private static string ToDisplayPath(string path, Dictionary<string, string> drives)
    {
        int separator = path.IndexOf('\\', 1);
        if (separator >= 0) separator = path.IndexOf('\\', separator + 1);
        return separator > 0 && drives.TryGetValue(path[..separator], out string? drive)
            ? drive + path[separator..] : path;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryRegion
    {
        public nuint BaseAddress, AllocationBase;
        public uint AllocationProtect;
        public ushort PartitionId;
        public nuint RegionSize;
        public uint State, Protect, Type;
    }

    [DllImport("kernel32.dll")]
    private static extern SafeProcessHandle OpenProcess(uint access, bool inherit, int id);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool K32QueryWorkingSet(SafeProcessHandle process, [Out] ulong[] buffer, int bytes);

    [DllImport("kernel32.dll")]
    private static extern nuint VirtualQueryEx(SafeProcessHandle process, nuint address, out MemoryRegion region, nuint length);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int K32GetMappedFileNameW(SafeProcessHandle process, nuint address, [Out] char[] name, int length);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int QueryDosDeviceW(string drive, [Out] char[] target, int length);
}
