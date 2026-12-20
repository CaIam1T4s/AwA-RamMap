using System.Runtime.InteropServices;

namespace AwA.RamMap;

// 每页 4 字节：原始分类 1 字节、属性 1 字节、归属索引 2 字节。按列存储以便压缩。
// 旧快照只有分类列，缺失的属性不能按 0 级或非映像解释。
internal sealed class PhysicalPageMap(byte[] flags, byte[]? details)
{
    public byte[] Flags { get; } = flags;
    public byte[]? Details { get; } = details;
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
        for (int i = 0; i < Count; i++)
        {
            if (Flags[i] > 127) throw new InvalidDataException("物理页分类无效。");
            if (!HasDetails) continue;
            int use = PhysicalPages.Use(Flags[i]);
            int owner = Owners[i];
            if (Attributes[i] > 15 || (PhysicalPages.State(Flags[i]) != 2 && (Attributes[i] & 7) != 0) ||
                (use != 1 && (Attributes[i] & 8) != 0) ||
                (use == 0 && owner > snapshot.Processes.Length) || (use > 1 && owner != 0))
                throw new InvalidDataException("物理页属性或归属索引无效。");
        }
    }
}
