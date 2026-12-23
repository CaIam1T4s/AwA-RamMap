using System.Runtime.InteropServices;

namespace AwA.RamMap;

// 与 Ranges 顺序一致。不保留内核指针或页面内容。
internal static partial class PhysicalPages
{
    internal static readonly string[] States = ["已清零", "空闲", "备用", "已修改", "修改未写回", "损坏", "活动", "转换中"];
    internal static readonly string[] Uses = ["进程私有", "映射文件", "可共享", "页表", "分页池", "非分页池",
        "系统 PTE", "会话私有", "元文件", "AWE", "驱动锁定", "内核栈", "未使用", "大页", "保留 1", "保留 2"];
    internal static readonly int[] VisibleUseIndices = Enumerable.Range(0, 14).ToArray();

    public static int State(byte flags) => flags >> 4;
    // RAMMap 1.62 将 Zeroed 和 Free 均计入 Unused；旧版快照低四位可能仍为 0 或 1。
    public static int Use(byte flags) => State(flags) is 0 or 1 ? 12 : flags & 15;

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
            ulong pages = range.Length / 4096;
            if (pages > MaxPages - count) throw new InvalidDataException("逐页采集目前最多支持 1 TiB 内存。");
            count += pages;
        }
        if (count > MaxPages) throw new InvalidDataException("逐页采集目前最多支持 1 TiB 内存。");
        return (int)count;
    }

    // Windows x64：PF_PFN_PRIO_REQUEST 头部包括 176 字节 SYSTEM_MEMORY_LIST_INFORMATION。
    private const int HeaderWords = 24;
    private const int IdentityWords = 3;
    private const int BatchSize = 8192;
    private const ulong MaxPages = 256UL * 1024 * 1024;

    private const ulong KeyMask = (1UL << 48) - 1;

    private static SuperfetchInformation CreateQuery(int infoClass, ulong[] pinned) => new()
    {
        Version = 45, Magic = 0x6B756843, InfoClass = infoClass,
        Data = Marshal.UnsafeAddrOfPinnedArrayElement(pinned, 0), Length = pinned.Length * sizeof(ulong)
    };

    public static PhysicalPageMap Capture(MemorySnapshot snapshot)
    {
        int total = ValidateRanges(snapshot);
        if (total != snapshot.Memory.PhysicalTotal)
            throw new InvalidDataException("物理范围与系统总页数不一致，无法生成完整用途统计。");
        var pages = PhysicalPageMap.Create(total);
        var request = GC.AllocateArray<ulong>(HeaderWords + IdentityWords * BatchSize, pinned: true);
        var files = new Dictionary<ulong, ushort>();
        try
        {
            MemoryPrivileges.Run(Query, requireDebug: true);
        }
        finally
        {
            Array.Clear(request);
        }
        // 运行中的系统应至少有一个活动页；拒绝未填充或布局不兼容的响应。
        if (!pages.Flags.Any(flags => State(flags) == 6))
            throw new InvalidDataException("Windows 未返回有效的活动页信息。");
        try
        {
            pages.FilePaths = PageFileNames.Resolve(files, out string? fileError);
            pages.FilePathError = fileError;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            pages.FilePathError = $"FileInfo 查询失败：{ex.Message}，物理页文件路径将显示为未知。";
        }
        return pages;

        void Query()
        {
            var processes = ReadProcessOwners(snapshot.Processes);
            var pool = PoolTags.Query();
            if (pool is not null) pages.PoolInfo = pool.Raw;
            var query = CreateQuery(6, request); // SuperfetchPfnQuery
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
                        Decode(pages, offset++, request[slot], request[slot + 2], processes, files, pool);
                    }
                }
            }
        }
    }

    internal static void Decode(PhysicalPageMap pages, int index, ulong frame, ulong reference,
        Dictionary<ulong, ushort> processes, Dictionary<ulong, ushort> files, PoolTags? pool = null)
    {
        byte flags = (byte)(frame & 0x7f);
        byte attributes = State(flags) == 2 ? (byte)((frame >> 57) & 7) : (byte)0;
        ushort owner = 0;
        switch (Use(flags))
        {
            case 0 or 3:
                // Process Private 和 Page Table 都可携带 UniqueProcessKey，后者的引用不是用户地址。
                ulong processKey = (frame >> 9) & KeyMask;
                if (processKey != 0) owner = processes.GetValueOrDefault(processKey);
                if (Use(flags) == 3) break;
                // u2 也可能是内核引用或合并页标记，不能直接作为可显示的用户虚拟地址。
                if (reference < (1UL << 47) && reference % 4096 == 0) pages.SetLocation(index, reference >> 12);
                break;
            case 4 or 5:
                pages.SetLocation(index, pool?.Find(reference) ?? 0);
                break;
            case 1:
                // 同一文件对象在当前快照内编号，不等同于路径；不导出对象键。
                pages.SetLocation(index, (frame >> 9) & KeyMask);
                attributes |= (byte)((reference & 1) << 3);
                ulong key = reference & ~3UL;
                if (key != 0 && !files.TryGetValue(key, out owner) && files.Count < ushort.MaxValue)
                {
                    owner = (ushort)(files.Count + 1);
                    files.Add(key, owner);
                }
                break;
        }
        pages.Set(index, flags, attributes, owner);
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
