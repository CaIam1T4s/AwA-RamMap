using System.Buffers.Binary;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace AwA.RamMap;

internal sealed record ProcessMemory(string Name, int Id, long WorkingSet, long PrivateBytes, long PeakWorkingSet, int? SessionId = null);
internal readonly record struct PhysicalRange(ulong Start, ulong Length)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public ulong EndInclusive => Start + (Length - 1);

    public (ulong First, ulong Last)? Frames(ulong pageSize) =>
        pageSize != 0 && Length != 0 && Start % pageSize == 0 && Length % pageSize == 0 && Length - 1 <= ulong.MaxValue - Start
            ? (Start / pageSize, EndInclusive / pageSize) : null;
}
internal sealed record PageLists(long Zeroed, long Free, long Modified, long ModifiedNoWrite, long Bad,
    long[] Standby, long[] Repurposed);

internal sealed record MemorySnapshot(DateTime CapturedAt, PerformanceInfo Memory, PageLists? Lists,
    ProcessMemory[] Processes, PhysicalRange[] Ranges, string? RangeError)
{
    public string Source { get; init; } = "live";
    public string? PageDataMessage { get; init; }
    public string? FileDataMessage { get; init; }
    public FileWorkingSets? WorkingSets { get; init; }
    public bool ImportedFromRamMap { get; init; }
    public string? RmpFormatVersion { get; init; }
    public string? RmpArchitecture { get; init; }
    public int? RmpPageCount { get; init; }
    public long[]? RmpUseCounts { get; init; }
    public long[]? RmpStandby { get; init; }
    public long[]? RmpPageUseCounts { get; init; }
    [System.Text.Json.Serialization.JsonIgnore]
    public PhysicalPageMap? PageMap { get; init; }
    [System.Text.Json.Serialization.JsonIgnore]
    public string? PageError { get; init; }
    [System.Text.Json.Serialization.JsonIgnore]
    public string? FilePathError { get; init; }

    public static MemorySnapshot Capture(bool includeFiles = false)
    {
        if (!GetPerformanceInfo(out var memory, Marshal.SizeOf<PerformanceInfo>()))
            throw new Win32Exception(Marshal.GetLastWin32Error());
        if (memory.PageSize <= 0 || memory.PhysicalTotal <= 0 || memory.PhysicalAvailable > memory.PhysicalTotal)
            throw new InvalidDataException("Windows 返回的物理内存计数无效。");

        var time = DateTime.Now;
        var lists = ReadPageLists();
        var processes = ReadProcesses();
        var files = includeFiles ? FileWorkingSets.Capture(processes) : null;
        PhysicalRange[] ranges;
        try
        {
            ranges = ReadPhysicalRanges();
        }
        catch (Exception ex) when (ex is Win32Exception or IOException or UnauthorizedAccessException or InvalidDataException)
        {
            // 固件资源映射不可读时仍可查看其他统计。
            return new(time, memory, lists, processes, [], ex.Message) { WorkingSets = files, PageError = ex.Message, PageDataMessage = ex.Message };
        }
        var snapshot = new MemorySnapshot(time, memory, lists, processes, ranges, null) { WorkingSets = files,
            FileDataMessage = includeFiles && files is null ? "未采集文件工作集。" : null };
        return snapshot.CapturePhysicalPages();
    }

    internal MemorySnapshot CapturePhysicalPages()
    {
        try
        {
            return this with { PageMap = PhysicalPages.Capture(this), PageError = null };
        }
        catch (Exception ex) when (ex is Win32Exception or UnauthorizedAccessException or InvalidDataException
            or InvalidOperationException or NotSupportedException or System.Security.SecurityException)
        {
            // 逐页接口不可用时仍发布本次常规数据，绝不混入上一次的物理页。
            return this with { PageMap = null, PageError = ex.Message, PageDataMessage = ex.Message };
        }
    }

    private static ProcessMemory[] ReadProcesses()
    {
        var result = new List<ProcessMemory>();
        foreach (var process in Process.GetProcesses())
        {
            using (process)
            {
                try
                {
                    if (process.Id != 0)
                        result.Add(new(process.ProcessName, process.Id, process.WorkingSet64,
                            process.PrivateMemorySize64, process.PeakWorkingSet64, process.SessionId));
                }
                catch (Exception ex) when (ex is InvalidOperationException or Win32Exception)
                {
                    // 枚举期间进程可能已退出或变为不可访问。
                }
            }
        }
        return result.OrderByDescending(p => p.WorkingSet).ToArray();
    }

    private static PageLists? ReadPageLists()
    {
        // SYSTEM_MEMORY_LIST_INFORMATION (x64)：5 个页计数、两组 8 级计数、待写入页数。
        const int systemMemoryListInformation = 80;
        var pages = new long[22];
        int size = pages.Length * sizeof(long);
        if (NtQuerySystemInformation(systemMemoryListInformation, pages, size, out int written) != 0 ||
            written != size || pages.Any(value => value < 0))
            return null;

        return new(pages[0], pages[1], pages[2], pages[3], pages[4], pages[5..13], pages[13..21]);
    }

    private static PhysicalRange[] ReadPhysicalRanges()
    {
        using var key = Registry.LocalMachine.OpenSubKey(@"HARDWARE\RESOURCEMAP\System Resources\Physical Memory")
            ?? throw new IOException("未找到物理内存资源映射。");
        // RegistryKey.GetValue 不支持 REG_RESOURCE_LIST，直接读取 Windows 的已转换资源描述符。
        int size = 0;
        int error = RegQueryValueExW(key.Handle, ".Translated", 0, out _, null, ref size);
        if (error != 0) throw new Win32Exception(error);
        var bytes = new byte[size];
        error = RegQueryValueExW(key.Handle, ".Translated", 0, out int type, bytes, ref size);
        if (error != 0) throw new Win32Exception(error);
        if (type != 8) throw new InvalidDataException("物理内存资源类型无效。");
        return ParseRanges(bytes.AsSpan(0, size));
    }

    internal static PhysicalRange[] ParseRanges(ReadOnlySpan<byte> data)
    {
        // x64 CM_RESOURCE_LIST：每组头部 16 字节，CM_PARTIAL_RESOURCE_DESCRIPTOR 按 4 字节对齐。
        if (data.Length < 4) throw new InvalidDataException("资源映射缺少组数。");
        uint groups = BinaryPrimitives.ReadUInt32LittleEndian(data);
        data = data[4..];
        var ranges = new List<PhysicalRange>();
        for (int i = 0; i < groups; i++)
        {
            if (data.Length < 16) throw new InvalidDataException("资源组头部不完整。");
            uint count = BinaryPrimitives.ReadUInt32LittleEndian(data[12..]);
            data = data[16..];
            for (int j = 0; j < count; j++)
            {
                if (data.Length < 20) throw new InvalidDataException("内存描述符不完整。");
                var item = data[..20];
                data = data[20..];
                int shift = item[0] switch
                {
                    3 => 0, // CmResourceTypeMemory
                    7 => (BinaryPrimitives.ReadUInt16LittleEndian(item[2..]) & 0x0e00) switch
                    {
                        0x0200 => 8, 0x0400 => 16, 0x0800 => 32,
                        _ => throw new InvalidDataException("未知的大内存范围标志。")
                    },
                    _ => throw new InvalidDataException("不支持的物理内存描述符。")
                };
                ulong start = BinaryPrimitives.ReadUInt64LittleEndian(item[4..]);
                ulong length = (ulong)BinaryPrimitives.ReadUInt32LittleEndian(item[12..]) << shift;
                if (length == 0 || length - 1 > ulong.MaxValue - start)
                    throw new InvalidDataException("物理地址范围无效。");
                ranges.Add(new(start, length));
            }
        }
        return ranges.OrderBy(r => r.Start).ToArray();
    }

    [DllImport("psapi.dll", SetLastError = true)]
    private static extern bool GetPerformanceInfo(out PerformanceInfo info, int size);

    [DllImport("ntdll.dll")]
    private static extern int NtQuerySystemInformation(int infoClass, [Out] long[] info, int size, out int written);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int RegQueryValueExW(SafeRegistryHandle key, string name, nint reserved,
        out int type, [Out] byte[]? data, ref int size);
}

// PERFORMANCE_INFORMATION 的 SIZE_T 字段以页为单位（PageSize 本身为字节）。
[StructLayout(LayoutKind.Sequential)]
internal struct PerformanceInfo
{
    public uint Size;
    public long CommitTotal, CommitLimit, CommitPeak, PhysicalTotal, PhysicalAvailable;
    public long SystemCache, KernelTotal, KernelPaged, KernelNonpaged, PageSize;
    public uint HandleCount, ProcessCount, ThreadCount;
}
