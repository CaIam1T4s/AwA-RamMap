using System.Runtime.InteropServices;

namespace AwA.RamMap;

// 与 Ranges 顺序一致，每页仅保留用途和列表，不保留内核指针或页面内容。
internal static class PhysicalPages
{
    internal static readonly string[] States = ["已清零", "空闲", "备用", "已修改", "修改未写回", "损坏", "活动", "转换中"];
    internal static readonly string[] Uses = ["进程私有", "映射文件", "页文件映射", "页表", "分页池", "非分页池",
        "系统 PTE", "会话私有", "元文件", "AWE", "驱动锁定", "内核栈", "用途 12", "用途 13", "用途 14", "用途 15", "未分配"];

    public static int State(byte flags) => flags >> 4;
    public static int Use(byte flags) => State(flags) is 0 or 1 ? 16 : flags & 15;

    public static int ValidateRanges(MemorySnapshot snapshot)
    {
        if (snapshot.Memory.PageSize != 4096 || snapshot.Ranges.Length == 0)
            throw new InvalidDataException("缺少物理范围或页大小不受支持。");
        ulong end = 0;
        ulong count = 0;
        foreach (var range in snapshot.Ranges)
        {
            if (range.Start < end || range.Length == 0 || range.Start % 4096 != 0 || range.Length % 4096 != 0 ||
                range.Length > ulong.MaxValue - range.Start)
                throw new InvalidDataException("物理范围重叠或未按页对齐。");
            end = range.Start + range.Length;
            count += range.Length / 4096;
        }
        if (count > 64 * 1024 * 1024) throw new InvalidDataException("逐页采集目前最多支持 256 GiB 内存。");
        return (int)count;
    }

    // Windows x64：PF_PFN_PRIO_REQUEST 头部包括 176 字节 SYSTEM_MEMORY_LIST_INFORMATION。
    private const int HeaderWords = 24;
    private const int IdentityWords = 3;
    private const int BatchSize = 8192;

    public static byte[] Capture(MemorySnapshot snapshot)
    {
        int total = ValidateRanges(snapshot);
        if (total != snapshot.Memory.PhysicalTotal)
            throw new InvalidDataException("物理范围与系统总页数不一致，无法生成完整用途统计。");
        byte[] pages = new byte[total];
        var request = GC.AllocateArray<ulong>(HeaderWords + IdentityWords * BatchSize, pinned: true);
        MemoryPrivileges.Run(() =>
        {
            var query = new SuperfetchInformation
            {
                Version = 45, Magic = 0x6B756843, InfoClass = 6, // SuperfetchPfnQuery
                Data = Marshal.UnsafeAddrOfPinnedArrayElement(request, 0)
            };
            int offset = 0;
            foreach (var range in snapshot.Ranges)
            {
                ulong first = range.Start / 4096;
                int length = (int)(range.Length / 4096);
                for (int i = 0; i < length; i += BatchSize)
                {
                    int count = Math.Min(length - i, BatchSize);
                    Array.Clear(request);
                    request[0] = 1; // Version = 1, RequestFlags = 0
                    request[1] = (ulong)count;
                    for (int j = 0; j < count; j++)
                        request[HeaderWords + j * IdentityWords + 1] = first + (ulong)(i + j);
                    query.Length = (HeaderWords + count * IdentityWords) * sizeof(ulong);
                    int status = NtQuerySystemInformation(79, ref query, Marshal.SizeOf<SuperfetchInformation>(), 0);
                    if (status != 0) throw new InvalidOperationException($"Windows 拒绝物理页查询 (0x{status:X8})。");
                    if (request[1] != (ulong)count) throw new InvalidDataException("物理页查询返回的数量不完整。");
                    for (int j = 0; j < count; j++)
                    {
                        int slot = HeaderWords + j * IdentityWords;
                        if (request[slot + 1] != first + (ulong)(i + j))
                            throw new InvalidDataException("Windows 返回了不匹配的物理页号。");
                        pages[offset++] = (byte)(request[slot] & 0x7f);
                    }
                }
            }
        }, requireDebug: true);
        GC.KeepAlive(request);
        // 运行中的系统应至少有一个活动页；拒绝未填充或布局不兼容的响应。
        if (!pages.Any(flags => State(flags) == 6))
            throw new InvalidDataException("Windows 未返回有效的活动页信息。");
        return pages;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SuperfetchInformation
    {
        public int Version, Magic, InfoClass;
        public nint Data;
        public int Length;
    }

    [DllImport("ntdll.dll")]
    private static extern int NtQuerySystemInformation(int infoClass, ref SuperfetchInformation query, int length, nint returned);
}
