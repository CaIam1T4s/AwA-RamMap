using AwA.RamMap;

static void Check(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
}

static void Reject(Action action)
{
    try { action(); }
    catch (InvalidDataException) { return; }
    throw new InvalidOperationException("错误接受了无效页数据。");
}

var map = new PhysicalPageMap(new byte[5], new byte[5 * PhysicalPageMap.DetailBytes]);
var snapshot = new MemorySnapshot(DateTime.Now, new PerformanceInfo { PageSize = 4096, PhysicalTotal = 5 },
    null, [new ProcessMemory("sample", 900, 4096, 4096, 4096)], [new(0, 8192), new(65536, 12288)], null)
    { PageMap = map };
var processes = new Dictionary<ulong, ushort> { [42] = 1 };
var files = new Dictionary<ulong, ushort>();
PhysicalPages.Decode(map, 0, 0x60 | (42UL << 9), 0, processes, files);
PhysicalPages.Decode(map, 1, 0x21 | (5UL << 57), 0x1001, processes, files);
PhysicalPages.Decode(map, 2, 0x21, 0x1002, processes, files);
PhysicalPages.Decode(map, 3, 0x60 | (43UL << 9), 0, processes, files);
PhysicalPages.Decode(map, 4, 0x10 | (42UL << 9), 0, processes, files);
Check(map.ProcessIndex(0) == 0 && map.ProcessIndex(3) is null && map.ProcessIndex(4) is null, "进程归属错误。");
Check(map.Priority(0) is null && map.Priority(1) == 5 && map.Priority(2) == 0, "优先级错误。");
Check(map.IsImage(1) == true && map.IsImage(2) == false && map.IsImage(0) is null, "映像标记错误。");
Check(map.FileGroup(1) == 1 && map.FileGroup(2) == 1 && files.Count == 1, "文件对象分组错误。");

string path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.awaram");
try
{
    SnapshotFile.Save(path, snapshot);
    var loaded = SnapshotFile.Open(path).PageMap!;
    Check(loaded.Flags.SequenceEqual(map.Flags) && loaded.Details!.SequenceEqual(map.Details!), "快照往返错误。");
    SnapshotFile.Save(path, snapshot with { PageMap = new PhysicalPageMap(map.Flags, null) });
    var legacy = SnapshotFile.Open(path).PageMap!;
    Check(!legacy.HasDetails && legacy.Priority(2) is null && legacy.IsImage(1) is null, "旧快照不应补造属性。");
    Reject(() => new PhysicalPageMap(map.Flags, new byte[2]).Validate(snapshot));
    map.Set(0, 0x60, 0, 2);
    Reject(() => SnapshotFile.Save(path, snapshot));
    map.Set(0, 0x60, 8, 0);
    Reject(() => map.Validate(snapshot));
    Check(!SnapshotFile.Open(path).PageMap!.HasDetails, "验证失败不应覆盖原文件。");
}
finally { File.Delete(path); }
Console.WriteLine("物理页解码、归属与快照回归通过。");
