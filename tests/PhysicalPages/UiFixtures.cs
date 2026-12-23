using AwA.RamMap;
using System.Buffers.Binary;

internal static class UiFixtures
{
    internal static void Write(string directory)
    {
        Directory.CreateDirectory(directory);
        var pages = PhysicalPageMap.Create(800);
        pages.FilePaths = [@"C:\fixture\alpha.bin", @"C:\fixture\beta.bin"];
        for (int i = 0; i < 700; i++)
        {
            pages.Set(i, 0x61, 0, (ushort)(i < 600 ? 1 : 2));
            pages.SetLocation(i, (ulong)i);
        }
        for (int i = 0; i < 8; i++) pages.Set(700 + i, 0x20, (byte)i, 1);
        for (int i = 0; i < 80; i++) pages.Set(708 + i, 0x60, 0, (ushort)(i + 1));
        for (int i = 788; i < 800; i++)
        {
            pages.Set(i, 0x65, 0, 0);
            pages.SetLocation(i, 0x54657374);
        }
        var pool = new byte[32];
        BinaryPrimitives.WriteUInt32LittleEndian(pool, 1);
        BinaryPrimitives.WriteUInt64LittleEndian(pool.AsSpan(8), 0x8001);
        BinaryPrimitives.WriteUInt64LittleEndian(pool.AsSpan(16), 12 * 4096);
        "Test"u8.CopyTo(pool.AsSpan(24));
        pages.PoolInfo = pool;
        var processes = Enumerable.Range(1, 80).Select(id => new ProcessMemory($"worker{id:D2}", id, 4096, 4096, 4096)).ToArray();
        var first = new MemorySnapshot(DateTime.UtcNow, new PerformanceInfo { PageSize = 4096, PhysicalTotal = 800, PhysicalAvailable = 8 },
            new(0, 0, 0, 0, 0, [1, 1, 1, 1, 1, 1, 1, 1], new long[8]), processes,
            [new(0, 400 * 4096UL), new(0x200000, 400 * 4096UL)], null) { PageMap = pages };
        SnapshotFile.Save(Path.Combine(directory, "first.awaram"), first, overwrite: false);
        var second = PhysicalPageMap.Create(12);
        for (int i = 0; i < second.Count; i++) second.Set(i, 0x60, 0, 1);
        RamMapExport.Save(Path.Combine(directory, "second.rmp"), new(DateTime.UtcNow,
            new PerformanceInfo { PageSize = 4096, PhysicalTotal = 12 }, null,
            [new("replacement", 999, 0, 0, 0)], [new(0, 12 * 4096UL)], null) { PageMap = second }, overwrite: false);
    }
}
