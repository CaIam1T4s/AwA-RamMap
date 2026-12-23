using System.Runtime.InteropServices;

namespace AwA.RamMap;

// 基础数据每页 4 字节：原始分类 1 字节、属性 1 字节、归属索引 2 字节。按列存储以便压缩。
// 旧快照只有分类列，缺失的属性不能按 0 级或非映像解释。
internal sealed class PhysicalPageMap(byte[] flags, byte[]? details)
{
    public byte[] Flags { get; } = flags;
    public byte[]? Details { get; } = details;
    public string?[]? FilePaths { get; set; }
    public string? FilePathError { get; set; }
    // 每页额外 48 位，按用途复用。文件偏移和进程用户虚拟地址以页为单位，池页只保留标签。
    public const int LocationBytes = 6;
    public byte[]? Locations { get; init; }
    public byte[]? PoolInfo { get; set; }
    public static PhysicalPageMap Create(int count) => new(new byte[count], new byte[checked(count * DetailBytes)])
        { Locations = new byte[checked(count * LocationBytes)] };

    internal void SetLocation(int index, ulong value)
    {
        if (Locations is null) return;
        var words = MemoryMarshal.Cast<byte, ushort>(Locations.AsSpan());
        words[index] = (ushort)value;
        words[Count + index] = (ushort)(value >> 16);
        words[2 * Count + index] = (ushort)(value >> 32);
    }

    private ulong Location(int index)
    {
        var words = MemoryMarshal.Cast<byte, ushort>(Locations.AsSpan());
        return words[index] | ((ulong)words[Count + index] << 16) | ((ulong)words[2 * Count + index] << 32);
    }
    public ulong? FileOffset(int index) => Locations is not null && PhysicalPages.Use(Flags[index]) == 1
        ? Location(index) << 12 : null;
    public ulong? VirtualAddress(int index) => Locations is not null && PhysicalPages.Use(Flags[index]) == 0 && Location(index) is > 0
        ? Location(index) << 12 : null;
    internal ulong? TagValue(int index) => Locations is not null && PhysicalPages.Use(Flags[index]) is 4 or 5 && Location(index) > 0
        ? Location(index) : null;
    public string? PoolTag(int index) => TagValue(index) is ulong tag
        ? new string([(char)(tag >> 24), (char)(tag >> 16 & 255), (char)(tag >> 8 & 255), (char)(tag & 255)]) : null;
    public string? FilePath(int index) => FileGroup(index) is int group ? FilePaths?[group - 1] : null;
    public int Count => Flags.Length;
    public bool HasDetails => Details is not null;
    public const int DetailBytes = 3;
    private Span<byte> Attributes => Details.AsSpan(0, Count);
    private Span<ushort> Owners => MemoryMarshal.Cast<byte, ushort>(Details.AsSpan(Count));

    public int? Priority(int index) => HasDetails && PhysicalPages.State(Flags[index]) == 2
        ? Attributes[index] & 7 : null;
    public bool? IsImage(int index) => HasDetails && PhysicalPages.Use(Flags[index]) == 1
        ? (Attributes[index] & 8) != 0 : null;
    public bool? IsPrivate(int index) => PhysicalPages.Use(Flags[index]) switch
    {
        0 => true,
        1 => false,
        _ => null
    };
    public int? ProcessIndex(int index) => HasDetails && PhysicalPages.Use(Flags[index]) is 0 or 3 && Owners[index] != 0
        ? Owners[index] - 1 : null;
    public int? FileGroup(int index) => HasDetails && PhysicalPages.Use(Flags[index]) == 1 && Owners[index] != 0
        ? Owners[index] : null;

    // 同一次遍历生成用途总表和进程私有页分布。未解析到任何私有页的进程保留 null。
    public (int[,] Usage, int[]?[] PrivateByProcess, long[]? Standby, int[]? PageTables) CountByState(int processCount)
    {
        int total = PhysicalPages.Uses.Length;
        int states = PhysicalPages.States.Length;
        var usage = new int[total + 1, states];
        var byProcess = new int[processCount][];
        var standby = HasDetails ? new long[8] : null;
        int[]? pageTables = null;
        for (int i = 0; i < Count; i++)
        {
            int state = PhysicalPages.State(Flags[i]);
            usage[PhysicalPages.Use(Flags[i]), state]++;
            usage[total, state]++;
            if (state == 2 && standby is not null) standby[Attributes[i] & 7]++;
            if (ProcessIndex(i) is int index)
            {
                if (PhysicalPages.Use(Flags[i]) == 3)
                {
                    (pageTables ??= new int[processCount])[index]++;
                    continue;
                }
                var counts = byProcess[index] ??= new int[states];
                counts[state]++;
            }
        }
        return (usage, byProcess, standby, pageTables);
    }

    public void Set(int index, byte classification, byte attributes, ushort owner)
    {
        Flags[index] = classification;
        Attributes[index] = attributes;
        Owners[index] = owner;
    }

    internal void SetProcessOwner(int index, ushort owner)
    {
        if (HasDetails && PhysicalPages.Use(Flags[index]) == 0) Owners[index] = owner;
    }

    public void Validate(MemorySnapshot snapshot)
    {
        if (PoolInfo is not null && PoolTags.Parse(PoolInfo) is null ||
            Count != PhysicalPages.ValidateRanges(snapshot) || Details is not null && Details.Length != Count * DetailBytes ||
            Locations is not null && (!HasDetails || Locations.Length != Count * LocationBytes))
            throw new InvalidDataException("物理页数据长度无效。");
        if (FilePaths is { } paths && (!HasDetails || paths.Length is 0 or > ushort.MaxValue ||
            paths.Any(path => path is not null && (path.Length is 0 or > 32767 || path.Contains('\0') ||
                (!Path.IsPathFullyQualified(path) && !path.StartsWith(@"\Device\", StringComparison.OrdinalIgnoreCase))))))
            throw new InvalidDataException("物理页文件路径无效。");
        for (int i = 0; i < Count; i++)
        {
            if (Flags[i] > 127) throw new InvalidDataException("物理页分类无效。");
            if (!HasDetails) continue;
            int use = PhysicalPages.Use(Flags[i]);
            ulong value = Locations is null ? 0 : Location(i);
            if (value != 0 && !(use switch
                {
                    0 => value < (1UL << 35),
                    1 => true,
                    4 or 5 => PoolTags.IsPrintable(value),
                    _ => false
                })) throw new InvalidDataException("物理页偏移、用户地址或池标签无效。");
            int owner = Owners[i];
            if (Attributes[i] > 15 || (PhysicalPages.State(Flags[i]) != 2 && (Attributes[i] & 7) != 0) ||
                (use != 1 && (Attributes[i] & 8) != 0) ||
                (use is 0 or 3 && owner > snapshot.Processes.Length) || (use == 1 && owner > FilePaths?.Length) ||
                (use is not (0 or 1 or 3) && owner != 0))
                throw new InvalidDataException("物理页属性或归属索引无效。");
        }
    }
}
