using System.Runtime.InteropServices;

namespace AwA.RamMap;

// 每页 4 字节：原始分类 1 字节、属性 1 字节、归属索引 2 字节。按列存储以便压缩。
// 旧快照只有分类列，缺失的属性不能按 0 级或非映像解释。
internal sealed class PhysicalPageMap(byte[] flags, byte[]? details)
{
    public byte[] Flags { get; } = flags;
    public byte[]? Details { get; } = details;
    public string?[]? FilePaths { get; set; }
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
    public int? ProcessIndex(int index) => HasDetails && PhysicalPages.Use(Flags[index]) == 0 && Owners[index] != 0
        ? Owners[index] - 1 : null;
    public int? FileGroup(int index) => HasDetails && PhysicalPages.Use(Flags[index]) == 1 && Owners[index] != 0
        ? Owners[index] : null;

    // 同一次遍历生成用途总表和进程私有页分布。未解析到任何私有页的进程保留 null。
    public (int[,] Usage, int[]?[] PrivateByProcess) CountByState(int processCount)
    {
        int total = PhysicalPages.Uses.Length;
        int states = PhysicalPages.States.Length;
        var usage = new int[total + 1, states];
        var byProcess = new int[processCount][];
        for (int i = 0; i < Count; i++)
        {
            int state = PhysicalPages.State(Flags[i]);
            usage[PhysicalPages.Use(Flags[i]), state]++;
            usage[total, state]++;
            if (ProcessIndex(i) is int index)
            {
                var counts = byProcess[index] ??= new int[states];
                counts[state]++;
            }
        }
        return (usage, byProcess);
    }

    public void Set(int index, byte classification, byte attributes, ushort owner)
    {
        Flags[index] = classification;
        Attributes[index] = attributes;
        Owners[index] = owner;
    }

    public void Validate(MemorySnapshot snapshot)
    {
        if (Count != PhysicalPages.ValidateRanges(snapshot) || Details is not null && Details.Length != Count * DetailBytes)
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
            int owner = Owners[i];
            if (Attributes[i] > 15 || (PhysicalPages.State(Flags[i]) != 2 && (Attributes[i] & 7) != 0) ||
                (use != 1 && (Attributes[i] & 8) != 0) ||
                (use == 0 && owner > snapshot.Processes.Length) || (use == 1 && owner > FilePaths?.Length) ||
                (use > 1 && owner != 0))
                throw new InvalidDataException("物理页属性或归属索引无效。");
        }
    }
}
