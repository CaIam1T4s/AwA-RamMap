using System.Buffers.Binary;
using System.Runtime.InteropServices;

namespace AwA.RamMap;

// 原始分配记录用于展示；重叠区域只在查找索引中合并，不推断其物理页归属。
internal readonly record struct PoolAllocation(ulong Start, ulong Size, uint Tag, bool NonPaged)
{
    public string TagText => Tag == 0 ? "—" : new string([(char)(Tag >> 24), (char)(Tag >> 16 & 255), (char)(Tag >> 8 & 255), (char)(Tag & 255)]);
}

internal sealed class PoolTags
{
    private readonly record struct Allocation(ulong Start, ulong Size, uint Tag);
    private readonly Allocation[] entries;
    public byte[] Raw { get; }
    public IReadOnlyList<PoolAllocation> Allocations { get; }
    public int RawRecordCount { get; }
    public int InvalidRecordCount { get; }
    public int IndexedRangeCount => entries.Length;
    public int OverlapCount => Math.Max(0, Allocations.Count - entries.Length);
    private PoolTags(Allocation[] entries, byte[] raw, IReadOnlyList<PoolAllocation> allocations, int rawRecordCount, int invalidRecordCount)
    {
        this.entries = entries; Raw = raw; Allocations = allocations;
        RawRecordCount = rawRecordCount; InvalidRecordCount = invalidRecordCount;
    }

    public static PoolTags? Query()
    {
        const int systemBigPoolInformation = 66;
        int size = 1024 * 1024;
        for (int retry = 0; retry < 4 && size <= 32 * 1024 * 1024; retry++)
        {
            var buffer = GC.AllocateArray<byte>(size, pinned: true);
            try
            {
                int result = NtQuerySystemInformation(systemBigPoolInformation,
                    Marshal.UnsafeAddrOfPinnedArrayElement(buffer, 0), size, out int written);
                if (result == 0) return written > 0 && written <= size ? Parse(buffer.AsSpan(0, written)) : null;
                if (result != unchecked((int)0xc0000004) || written < 0 || written > 32 * 1024 * 1024) break;
                size = Math.Max(size * 2, written + 65536);
            }
            finally { Array.Clear(buffer); }
        }
        return null;
    }

    public static PoolTags? Parse(ReadOnlySpan<byte> data)
    {
        if (data.Length < 8 || (data.Length - 8) % 24 != 0 || BinaryPrimitives.ReadUInt32LittleEndian(data) != (data.Length - 8) / 24)
            return null;
        var records = new List<Allocation>();
        var original = new List<PoolAllocation>();
        for (int i = 8; i < data.Length; i += 24)
        {
            ulong start = BinaryPrimitives.ReadUInt64LittleEndian(data[i..]) & ~1UL;
            ulong size = BinaryPrimitives.ReadUInt64LittleEndian(data[(i + 8)..]);
            uint tag = BinaryPrimitives.ReadUInt32BigEndian(data[(i + 16)..]);
            if (start == 0 || start % 4096 != 0 || size == 0 || size > ulong.MaxValue - start) continue;
            if (!IsPrintable(tag)) tag = 0;
            original.Add(new(start, size, tag, (data[i] & 1) != 0));
            records.Add(new(start, size, tag));
        }
        records.Sort((a, b) => a.Start.CompareTo(b.Start));
        // 对有重叠的记录不作归属判断，保留其并集以屏蔽后续冲突。
        int count = 0;
        for (int i = 0; i < records.Count; i++)
        {
            var item = records[i];
            if (count > 0 && records[count - 1] is var last && item.Start - last.Start < last.Size)
                records[count - 1] = new(last.Start, Math.Max(last.Size, item.Start - last.Start + item.Size), 0);
            else records[count++] = item;
        }
        int rawRecordCount = checked((int)BinaryPrimitives.ReadUInt32LittleEndian(data));
        return new PoolTags(records.GetRange(0, count).ToArray(), data.ToArray(), original,
            rawRecordCount, rawRecordCount - original.Count);
    }

    public static bool IsPrintable(ulong tag)
    {
        for (int i = 0; i < 4; i++, tag >>= 8)
            if ((tag & 255) is < 32 or > 126) return false;
        return tag == 0;
    }

    public uint Find(ulong address)
    {
        if (address % 4096 != 0) return 0;
        int low = 0, high = entries.Length;
        while (low < high)
        {
            int mid = (low + high) / 2;
            var entry = entries[mid];
            if (address < entry.Start) high = mid;
            else if (address - entry.Start < entry.Size) return entry.Tag;
            else low = mid + 1;
        }
        return 0;
    }

    [DllImport("ntdll.dll")]
    private static extern int NtQuerySystemInformation(int infoClass, nint info, int size, out int written);
}
