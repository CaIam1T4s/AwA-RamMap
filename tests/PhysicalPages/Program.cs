using AwA.RamMap;
using System.Buffers.Binary;
using System.Text;

if (args is ["--ui-fixtures", var directory])
{
    UiFixtures.Write(directory);
    return;
}

if (args is ["--interop", var officialPath, var roundtripPath, var comparison])
{
    Environment.ExitCode = SystemChecks.Interop(officialPath, roundtripPath, comparison);
    return;
}

if (args is ["--live", var nativeExe, var report])
{
    Environment.ExitCode = SystemChecks.Live(nativeExe, report);
    return;
}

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

static string?[]? TestFileLog(Dictionary<ulong, ushort> groups)
{
    const string volume = @"\Device\HarddiskVolume3", name = @"\Windows\示例.dll";
    var drives = new Dictionary<string, string> { [volume] = "C:" };
    var log = new byte[40 + 104 + 80];
    BinaryPrimitives.WriteUInt16LittleEndian(log.AsSpan(2), 13);
    BinaryPrimitives.WriteUInt32LittleEndian(log.AsSpan(4), 0x43435341);
    BinaryPrimitives.WriteInt32LittleEndian(log.AsSpan(8), log.Length);
    log[32] = 2;
    var vol = log.AsSpan(40, 104);
    BinaryPrimitives.WriteInt32LittleEndian(vol, (104 << 3) | 2);
    vol[8] = 5;
    vol[24] = 9;
    vol[40] = (byte)Encoding.Unicode.GetBytes(volume, vol[56..]);
    var file = log.AsSpan(144);
    BinaryPrimitives.WriteInt32LittleEndian(file, 80 << 3);
    BinaryPrimitives.WriteUInt64LittleEndian(file[16..], 0x1000);
    file[24] = 9;
    file[32] = 5;
    file[42] = (byte)name.Length;
    Encoding.Unicode.GetBytes(name, file[44..]);
    var paths = PageFileNames.Parse(log, groups, drives);
    Check(paths is ["C:" + name], "卷和文件关联错误。");
    file[32]++;
    Check(PageFileNames.Parse(log, groups, drives) is null, "不应复用不同序号的卷。");
    file[32]--;
    file[42] = 255;
    Check(PageFileNames.Parse(log, groups, drives) is null, "文件名不能越过记录边界。");
    file[..4].Clear();
    Check(PageFileNames.Parse(log, groups, drives) is null, "不能接受零长度记录。");
    return paths;
}

const string samplePath = @"C:\快照目录\sample file.AWARAM";
var oversizedSnapshot = new MemorySnapshot(DateTime.UtcNow, new PerformanceInfo { PageSize = 4096, PhysicalTotal = 1 },
    null, [], [new(0, 256UL * 1024 * 1024 * 4096), new(256UL * 1024 * 1024 * 4096, 4096)], null);
Reject(() => PhysicalPages.ValidateRanges(oversizedSnapshot));
Check(new PhysicalRange(0x8000, 8192).Frames(4096) == (8UL, 9UL) &&
    new PhysicalRange(0x8001, 4096).Frames(4096) is null &&
    new PhysicalRange(ulong.MaxValue - 4095, 4096).EndInclusive == ulong.MaxValue, "物理范围页框边界错误。");
Check(MemoryUnits.PageCapacity(1, 4096, MemoryUnit.GiB) != "0.00" &&
    MemoryUnits.PageCapacity((decimal)long.MaxValue * 8, 4096, MemoryUnit.GiB) != "—" &&
    MemoryUnits.PageCapacity(null, 4096, MemoryUnit.MiB) == "—", "单页或累计重新分配容量精度错误。");
var holeRanges = new[] { new PhysicalRange(4096, 4096UL), new PhysicalRange(32768, 3 * 4096UL) };
var holeStarts = new[] { 0, 1 };
var holeCumulative = new ulong[] { 0, 1 };
Check(RamMapImport.ExpandCompressedIndex(holeRanges, holeStarts, holeCumulative, 0) == 0 &&
    RamMapImport.ExpandCompressedIndex(holeRanges, holeStarts, holeCumulative, 1) == 1 &&
    RamMapImport.ExpandCompressedIndex(holeRanges, holeStarts, holeCumulative, 3) == 3,
    "官方压缩 PFN 跨物理空洞展开错误。");
Check(RamMapCompatibility.Description == "RAMMap XML 1.0 · amd64", "RMP 兼容范围说明错误。");
Check(PhysicalPages.VisibleUseIndices.SequenceEqual(Enumerable.Range(0, 14)), "RAMMap 保留用途不应出现在筛选和分布控件。");
var validStates = new long[8];
var validUses = new long[16];
var validCross = new long[128];
validStates[6] = validUses[0] = validCross[6] = 1;
RamMapExport.ValidateCounts(1, validStates, validUses, validCross);
validCross[6] = 0;
Reject(() => RamMapExport.ValidateCounts(1, validStates, validUses, validCross));
Check(PageSort.Compare("—", "0") > 0 && PageSort.Compare("0", "—") < 0 &&
    PageSort.Compare("", "abc") > 0, "缺失值排序应置后。");
string[] cells = ["—", "2", "10", "—", "2"];
Check(cells.OrderByDescending(value => value, Comparer<string>.Create(PageSort.CompareForDescending))
    .SequenceEqual(["10", "2", "2", "—", "—"]), "Arc 降序反转比较结果后占位符仍应置后。");
Check(MemoryUnits.Label(MemoryUnit.MiB) == "MiB" && MemoryUnits.Label(MemoryUnit.GiB) == "GiB" &&
    MemoryUnits.Bytes(1L << 30, MemoryUnit.GiB) == "1.00" && MemoryUnits.Bytes(1L << 30, MemoryUnit.MiB) == "1,024.00" &&
    MemoryUnits.Pages(262144, MemoryUnit.GiB) == "1.00" && MemoryUnits.Pages(null, MemoryUnit.GiB) == "—",
    "MiB/GiB 单位转换错误。");
Check(Enumerable.Range(0, 605).Aggregate(-1, (current, _) => SearchCursor.Move(current, 605, 1)) == 604 &&
    SearchCursor.Move(255, 605, 1) == 256 && SearchCursor.Move(256, 605, -1) == 255 &&
    SearchCursor.Move(604, 605, 1) == 0 && SearchCursor.Move(0, 605, -1) == 604 && SearchCursor.Move(0, 0, 1) == -1,
    "查找跨页、首尾循环导航错误。");
Check(SnapshotCommand.TryParse(["-o", "sample.RMP"], out var rmpCommand) && rmpCommand.OpenPath == "sample.RMP" &&
    SnapshotCommand.TryParse(["--EXPORT-RMP", "sample.AWARAM", "output.RMP"], out _) == false,
    "RMP 选项名称或路径扩展名校验错误。");
Check(SnapshotCommand.TryParse(["-Ew"], out var emptyWorking) && emptyWorking.Cleanup == MemoryCommand.EmptyWorkingSets &&
    SnapshotCommand.TryParse(["-Es"], out var emptySystem) && emptySystem.Cleanup == MemoryCommand.EmptySystemWorkingSet &&
    SnapshotCommand.TryParse(["--export-rmp", "sample.awaram", "sample.rmp"], out var export) &&
    export.ExportSourcePath == "sample.awaram" && export.ExportPath == "sample.rmp" &&
    SnapshotCommand.TryParse(["sample.rmp"], out var positional) && positional.ExportPath == "sample.rmp",
    "RMP 导出和官方清理参数解析错误。");
Check(SnapshotCommand.TryParse([], out var live) && live == default, "无参数应启动实时视图。");
foreach (var option in new[] { "--open", "-o" })
    Check(SnapshotCommand.TryParse([option, samplePath], out var open) && open == new SnapshotCommand(OpenPath: samplePath),
        "打开参数解析错误。");
Check(SnapshotCommand.TryParse(["--save", samplePath], out var save) && save == new SnapshotCommand(SavePath: samplePath),
    "保存参数解析错误。");
Check(!SnapshotCommand.TryParse(["--save"], out _) && !SnapshotCommand.TryParse(["--save", "data.rmp"], out _) &&
    !SnapshotCommand.TryParse(["-Ew", "extra"], out _) && !SnapshotCommand.TryParse(["--export-rmp", "a.rmp", "b.rmp"], out _) &&
    !SnapshotCommand.TryParse(["--export-rmp", "same.awaram", "same.awaram"], out _) &&
    SnapshotCommand.TryParse(["--export-rmp", "source.AWARAM", "out.RMP"], out _) &&
    !SnapshotCommand.TryParse(["--open", samplePath, "--save", samplePath], out _) &&
    !SnapshotCommand.TryParse(["--unknown", samplePath], out _), "不应接受错误或冲突的参数。");

var flags = Enumerable.Range(0, 4099).Select(i => (byte)(i is >= 512 and < 3584 ? 0x10
    : i % 3 == 0 ? 0x21 : i % 3 == 1 ? 0x61 : 0x60)).ToArray();
var sparse = new PhysicalPageMap(flags, null);
PhysicalRange[] ranges = [new(0, 512 * 4096), new(8192 * 4096, 3587 * 4096)];
foreach (int use in new[] { -1, 0, 1, 12 })
foreach (int state in new[] { -1, 1, 2, 6 })
{
    var selection = new PageSelection(sparse, use, state);
    var expected = Enumerable.Range(0, flags.Length)
        .Where(i => (use < 0 || PhysicalPages.Use(flags[i]) == use) && (state < 0 || PhysicalPages.State(flags[i]) == state))
        .Select(i => (i, (ulong)(i < 512 ? i : i + 7680) * 4096)).ToArray();
    Check(selection.Count == expected.Length, "全局筛选数量错误。");
    for (int batch = 0; batch <= selection.BatchCount; batch++)
        Check(selection.ReadBatch(batch, ranges).SequenceEqual(expected.Skip(batch * 256).Take(256)),
            "跨空洞、零命中或分页边界筛选错误。");
}

// 将每个分页拼接后与独立的全量稳定排序比较，覆盖同名进程、未知归属、地址空洞和尾组。
var sortable = new PhysicalPageMap(new byte[flags.Length], new byte[flags.Length * PhysicalPageMap.DetailBytes]);
sortable.FilePaths = [.. Enumerable.Range(0, 16).Select(i => i % 5 == 0 ? null : $@"C:\file{i % 4}.dll")];
ProcessMemory[] samples = [new("alpha", 90, 0, 0, 0), new("ALPHA", 8, 0, 0, 0), new("beta", 30, 0, 0, 0)];
for (int i = 0; i < sortable.Count; i++)
{
    byte flag = (byte)(i % 3 == 0 ? 0x60 : i % 3 == 1 ? 0x21 : 0x31);
    sortable.Set(i, flag, (byte)(flag == 0x21 ? i % 16 : 0), (ushort)(flag == 0x60 ? i % 4 : i % 17));
}
var fileTotals = FilePageTotals.Build(sortable);
Check(fileTotals.Count == 4 && FilePageTotals.Build(sparse).Count == 0, "同路径对象没有合并或旧快照伪造了路径。");
foreach (var (filePath, total) in fileTotals)
{
    var indices = Enumerable.Range(0, sortable.Count).Where(i => sortable.FilePath(i) == filePath).ToArray();
    var byFile = new PageSelection(sortable, filePath: filePath.ToUpperInvariant());
    var byState = new PageSelection(sortable, state: 2, filePath: filePath);
    var reverse = new PageSelection(byFile, new PageSort(PageField.Address, true), samples);
    Check(byFile.Count == total.Total && byState.Count == total.States[2] &&
        Enumerable.Range(0, reverse.BatchCount).SelectMany(b => reverse.ReadBatch(b, ranges)).Select(p => p.Index)
            .SequenceEqual(indices.Reverse()), "按文件跳转、筛选或跨组排序错误。");
    foreach (var item in total.Objects)
    {
        var branch = new PageSelection(sortable, fileGroup: item.Group, state: 2);
        Check(branch.Count == item.States[2] && branch.ReadBatch(0, ranges).All(entry => sortable.FileGroup(entry.Index) == item.Group),
            "逐页分支不能混入同路径其他文件对象。");
    }
    Check(total.Total == indices.Length && total.Objects.Sum(item => item.States.Sum()) == total.Total &&
        total.States[2] == indices.Count(i => PhysicalPages.State(sortable.Flags[i]) == 2), "文件状态或对象分组合计错误。");
}
Check(new PageSelection(sortable, filePath: @"D:\file1.dll").Count == 0 &&
    new PageSelection(sparse, filePath: @"C:\file1.dll").Count == 0, "同名异路径或无路径的页不应匹配。");
foreach (var field in Enum.GetValues<PageField>())
foreach (bool descending in new[] { false, true })
foreach (var source in new[] { new PageSelection(sortable), new PageSelection(sortable, 1, 2), new PageSelection(sortable, processIndex: 1) })
{
    var ordered = new PageSelection(source, new PageSort(field, descending), samples);
    string key(int i) => field switch
    {
        PageField.Address or PageField.Frame => i.ToString(),
        PageField.Use => PhysicalPages.Uses[PhysicalPages.Use(sortable.Flags[i])],
        PageField.State => PhysicalPages.States[PhysicalPages.State(sortable.Flags[i])],
        PageField.Priority => sortable.Priority(i)?.ToString() ?? "—",
        PageField.Process => sortable.ProcessIndex(i) is int p ? samples[p].Name : "—",
        PageField.Pid => sortable.ProcessIndex(i) is int pid ? samples[pid].Id.ToString() : "—",
        PageField.Session => sortable.ProcessIndex(i) is int session && samples[session].SessionId is int id ? id.ToString() : "—",
        PageField.File => sortable.FileGroup(i)?.ToString() ?? "—",
        PageField.Path => sortable.FilePath(i) ?? "—",
        PageField.Offset or PageField.VirtualAddress or PageField.PoolTag => "—",
        PageField.Private => sortable.IsPrivate(i) switch { true => "是", false => "否", _ => "—" },
        _ => sortable.IsImage(i) switch { true => "是", false => "否", _ => "—" }
    };
    var original = Enumerable.Range(0, source.BatchCount).SelectMany(b => source.ReadBatch(b, ranges));
    var comparer = Comparer<string>.Create(PageSort.Compare);
    var expected = descending ? original.OrderByDescending(x => key(x.Index), comparer) : original.OrderBy(x => key(x.Index), comparer);
    var actual = Enumerable.Range(0, ordered.BatchCount).SelectMany(b => ordered.ReadBatch(b, ranges));
    Check(actual.SequenceEqual(expected), $"全局排序错误：{field}，降序={descending}。");
}

var poolBytes = new byte[32];
BinaryPrimitives.WriteInt32LittleEndian(poolBytes, 1);
BinaryPrimitives.WriteUInt64LittleEndian(poolBytes.AsSpan(8), 0x8001);
BinaryPrimitives.WriteUInt64LittleEndian(poolBytes.AsSpan(16), 8192);
"Test"u8.CopyTo(poolBytes.AsSpan(24));
var tags = PoolTags.Parse(poolBytes)!;
Check(tags.Find(0x9000) == 0x54657374 && tags.Find(0xa000) == 0 && PoolTags.Parse(poolBytes[..31]) is null, "大池边界错误。");
Check(tags.Allocations is [{ Start: 0x8000, Size: 8192, NonPaged: true, TagText: "Test" }] &&
    tags.RawRecordCount == 1 && tags.InvalidRecordCount == 0 && tags.OverlapCount == 0 && tags.IndexedRangeCount == 1,
    "非分页池标志、地址或 PoolInfo 摘要错误。");
byte[] overlapping = [.. poolBytes, .. poolBytes[8..]];
overlapping[0] = 2;
BinaryPrimitives.WriteUInt64LittleEndian(overlapping.AsSpan(32), 0x9000);
var conflict = PoolTags.Parse(overlapping)!;
Check(conflict.Allocations is [{ NonPaged: true }, { Start: 0x9000, NonPaged: false }] &&
    conflict.RawRecordCount == 2 && conflict.OverlapCount == 1 && conflict.IndexedRangeCount == 1 && conflict.Find(0x9000) == 0,
    "重叠分配须保留两条明细且不能推断物理页归属。");
var poolMap = PhysicalPageMap.Create(2);
PhysicalPages.Decode(poolMap, 0, 0x65, 0x9000, [], [], tags);
PhysicalPages.Decode(poolMap, 1, 0x64, 0xb000, [], [], tags);
Check(poolMap.PoolTag(0) == "Test" && poolMap.PoolTag(1) is null, "池标签归属错误。");
var map = PhysicalPageMap.Create(5);
var snapshot = new MemorySnapshot(DateTime.Now, new PerformanceInfo { PageSize = 4096, PhysicalTotal = 5 },
    null, [new ProcessMemory("sample", 900, 4096, 4096, 4096, SessionId: 0)], [new(0, 8192), new(65536, 12288)], null)
    { PageMap = map };
// 缺失物理范围在任何系统调用前被拒绝，验证自动采集的降级路径。
var partial = (snapshot with { Ranges = [] }).CapturePhysicalPages();
Check(partial.PageMap is null && partial.PageError is not null && partial.Processes == snapshot.Processes,
    "物理页不可用时应保留常规数据并丢弃旧页。");
var processes = new Dictionary<ulong, ushort> { [42] = 1 };
var files = new Dictionary<ulong, ushort>();
PhysicalPages.Decode(map, 0, 0x60 | (42UL << 9), 0x7fff00001000, processes, files);
PhysicalPages.Decode(map, 1, 0x21 | (5UL << 57) | (0x100000001UL << 9), 0x1001, processes, files);
PhysicalPages.Decode(map, 2, 0x21, 0x1002, processes, files);
PhysicalPages.Decode(map, 3, 0x60 | (43UL << 9), 0xffff800000001000, processes, files);
foreach (bool desc in new[] { true, false })
{
    var byOffset = new PageSelection(new PageSelection(map), new PageSort(PageField.Offset, desc), snapshot.Processes);
    Check(byOffset.ReadBatch(0, snapshot.Ranges).Select(x => x.Index).SequenceEqual(desc ? [1, 2, 0, 3, 4] : new[] { 2, 1, 0, 3, 4 }),
        "48 位偏移稳定排序错误。");
}
PhysicalPages.Decode(map, 4, 0x10 | (42UL << 9), 0, processes, files);
Check(map.ProcessIndex(0) == 0 && map.ProcessIndex(3) is null && map.ProcessIndex(4) is null, "进程归属错误。");
Check(map.IsPrivate(0) == true && map.IsPrivate(1) == false && map.IsPrivate(4) is null, "Private 页面类型错误。");
Check(map.Priority(0) is null && map.Priority(1) == 5 && map.Priority(2) == 0, "优先级错误。");
Check(map.IsImage(1) == true && map.IsImage(2) == false && map.IsImage(0) is null, "映像标记错误。");
Check(map.FileGroup(1) == 1 && map.FileGroup(2) == 1 && files.Count == 1, "文件对象分组错误。");

map.FilePaths = TestFileLog(files);
Check(map.FilePath(0) is null && map.FilePath(1) == map.FilePath(2), "进程编号和文件编号不能混用。");
int[] find(string query, int state = -1)
{
    var matches = new PageSelection(map, state: state, search: new PageSearch(snapshot, query));
    var sorted = new PageSelection(matches, new PageSort(PageField.Frame, true), snapshot.Processes);
    return [.. sorted.ReadBatch(0, snapshot.Ranges).Select(entry => entry.Index)];
}
Check(find("0x10FFF") is [2] && find("16") is [2] && find("0") is [0], "页内地址或页框定位错误。");
Check(find("0x2000").Length == 0 && find("0x13000").Length == 0 && find("16", 6).Length == 0,
    "地址空洞、越界地址或状态不匹配不应命中。");
Check(find("PID:900") is [0] && find("pid:90").Length == 0 && find("AMP") is [0], "进程查找错误。");
Check(find("示例.DLL") is [2, 1] && find(@"C:\windows") is [2, 1], "路径查找或降序错误。");
Check(find("0x1fff-0x10000") is [2, 1] && find("0x2000-0xffff").Length == 0 &&
    find("0x2000-0x10fff", 2) is [2] && find("0x12fff-0xffffffffffffffff") is [4],
    "物理地址范围应跳过空洞并包含与边界相交的页。");
Check(find("VA:0x7fff00001fff") is [0] && find("va:0x0-0x7fffffffffff") is [0] &&
    find("offset:0x0") is [2] && find("offset:0xfff-0x100000001000") is [2, 1], "用户地址或文件偏移范围匹配错误。");
Check(new PageSelection(poolMap, search: new PageSearch(snapshot, "tag:Test")).Count == 1 &&
    new PageSelection(poolMap, search: new PageSearch(snapshot, "tag:test")).Count == 0, "池标签应区分大小写。");
foreach (var invalid in new[] { "0x", "0xXYZ", "pid:0", "pid:abc", "18446744073709551615",
    "0x2-0x1", "0x1-", "va:12", "offset:0x1-0x2-0x3", "tag:", "tag:abcde", "tag:中文" })
{
    try { find(invalid); throw new InvalidOperationException("错误接受了非法查找条件。"); }
    catch (ArgumentException) { }
}
string path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.awaram");
try
{
    SnapshotFile.Save(path, snapshot);
    try
    {
        SnapshotFile.Save(path, snapshot with { PageMap = null }, overwrite: false);
        throw new InvalidOperationException("未获准时不能覆盖快照。");
    }
    catch (IOException) { }
    var restored = SnapshotFile.Open(path);
    Check(restored.Processes[0].SessionId == 0, "会话 0 不应被视作未知。");
    var loaded = restored.PageMap!;
    Check(loaded.Flags.SequenceEqual(map.Flags) && loaded.Details!.SequenceEqual(map.Details!), "快照往返错误。");
    Check(loaded.VirtualAddress(0) == 0x7fff00001000 && loaded.VirtualAddress(3) is null &&
        loaded.FileOffset(1) == 0x100000001000 && loaded.FileOffset(2) == 0 && loaded.FileOffset(0) is null,
        "用户地址或文件偏移往返错误。");
    Check(loaded.FilePath(1) == @"C:\Windows\示例.dll", "文件路径快照往返错误。");
    Reject(() => new PhysicalPageMap(map.Flags, map.Details) { FilePaths = ["relative"] }.Validate(snapshot));
    Reject(() => new PhysicalPageMap(map.Flags, map.Details) { FilePaths = [] }.Validate(snapshot));
    var (usage, owners, standby, tableCounts) = loaded.CountByState(2);
    Check(tableCounts is null, "未记录页表归属时不能补零。");
    Check(PageDistribution.PrivateCoverage(usage, owners) == (2, 1), "未归属的进程私有页不能分摊给进程。");
    Check(PageDistribution.ProcessModified([1, 2, 3, 4, 5, 6, 7, 8]) == 9 &&
        PageDistribution.ProcessTotal([1, 2, 3, 4, 5, 6, 7, 8], 10) == 29 &&
        PageDistribution.ProcessTotal(null, 10) is null, "进程 Modified 或 Total 口径错误。");
    Check(standby is [1, 0, 0, 0, 0, 1, 0, 0], "逐页优先级汇总错误。");
    for (int level = 0; level < 8; level++)
    {
        var priority = new PageSelection(loaded, priority: level);
        Check(priority.State == 2 && priority.Count == standby![level], "摘要与跳转后的备用页数不一致。");
    }
    var image = new PageSelection(loaded, priority: 5, image: true, search: new PageSearch(restored, "示例.dll"));
    var orderedImage = new PageSelection(image, new PageSort(PageField.Offset, true), restored.Processes);
    Check(orderedImage is { Use: 1, State: 2, Priority: 5, Image: true, Count: 1 } &&
        orderedImage.ReadBatch(0, restored.Ranges).Single().Index == 1, "优先级、映像、搜索和排序联动错误。");
    Check(new PageSelection(loaded, image: false, priority: 0).Count == 1 &&
        new PageSelection(loaded, image: false, priority: 5).Count == 0, "非映像筛选错误。");
    Check(usage[0, 6] == 2 && usage[1, 2] == 2 && usage[PhysicalPages.Uses.Length, 1] == 1, "用途或状态合计错误。");
    Check(PageDistribution.ByUse(usage, -1).Sum() == loaded.Count && PageDistribution.ByState(usage, -1).Sum() == loaded.Count,
        "全部分布不能重复计算合计行。");
    Check(PageDistribution.ByUse(usage, 2)[1] == 2 && PageDistribution.ByState(usage, 0)[6] == 2 &&
        PageDistribution.ByUse(usage, 5).Sum() == 0 && PageDistribution.ByState(usage, 12)[1] == 1,
        "按用途或状态切片结果错误。");
    Check(owners[0] is { } first && first[6] == 1 && first.Sum() == 1 && owners[1] is null,
        "文件页、空闲页和无归属页不能计入私有页。");
    foreach (int state in new[] { 2, 3, 4, 5, 7 })
    {
        loaded.Set(3, (byte)(state << 4), 0, 2);
        var groups = loaded.CountByState(2).PrivateByProcess;
        Check(groups[0]![6] == 1 && groups[1]![state] == 1 && groups[1]!.Sum() == 1, "私有页分组错误。");
    }
    var scoped = new PageSelection(loaded, processIndex: 0);
    Check(scoped.Count == 1 && scoped.ReadBatch(0, snapshot.Ranges).Single().Index == 0,
        "进程筛选不得包含同编号文件、未知归属或其他进程的页。");
    Check(new PageSelection(loaded, state: 7, processIndex: 1).ReadBatch(0, snapshot.Ranges).Single().Address == 69632 &&
        new PageSelection(loaded, state: 6, processIndex: 1).Count == 0, "进程与状态组合筛选错误。");
    Reject(() => SnapshotFile.Save(path, snapshot with { Processes = [snapshot.Processes[0] with { SessionId = -1 }] }));
    ulong[] blocks = [4, 0x5140, 0x2120, 0x10e0, 0x31e0];
    Check(FileWorkingSets.SelectMappedPages(blocks) == 3 && blocks[1] == 0x2120 &&
        !FileWorkingSets.IsSharedReference(blocks[1]) && FileWorkingSets.IsSharedReference(blocks[2]) &&
        FileWorkingSets.IsSharedReference(blocks[3]), "可共享页、私有副本与多进程共享引用混淆。");
    MemorySnapshot WithRefs(int? views, int? shared) => snapshot with
    {
        WorkingSets = new(1, [new(@"C:\same.dll", [new(snapshot.Processes[0].Id, 3, views, shared)])])
    };
    SnapshotFile.Save(path, WithRefs(2, 1));
    Check(SnapshotFile.Open(path).WorkingSets!.Files.Single() is { Views: 2, SharedPages: 1 }, "映射引用往返错误。");
    Check(WithRefs(null, null).WorkingSets!.Files.Single() is { Views: null, SharedPages: null }, "未知共享引用不能补零。");
    Reject(() => SnapshotFile.Save(path, WithRefs(4, 1)));
    Reject(() => SnapshotFile.Save(path, WithRefs(2, 4)));
    byte[] saved = File.ReadAllBytes(path);
    File.WriteAllBytes(path, saved[..^1]);
    Reject(() => SnapshotFile.Open(path));
    File.WriteAllBytes(path, [.. saved, 0]);
    Reject(() => SnapshotFile.Open(path));
    var old = new SnapshotFile.Document("AwA-RamMap", 1, snapshot);
    File.WriteAllText(path, System.Text.Json.JsonSerializer.Serialize(old, SnapshotJsonContext.Default.Document).Replace(",\"SessionId\":0", ""));
    Check(SnapshotFile.Open(path).Processes[0].SessionId is null, "旧快照会话不应补零。");
    SnapshotFile.Save(path, snapshot with { PageMap = new PhysicalPageMap(map.Flags, null) });
    var legacy = SnapshotFile.Open(path).PageMap!;
    Check(legacy.CountByState(1).PrivateByProcess[0] is null, "缺少归属信息不应补零。");
    Check(new PageSelection(legacy, processIndex: 0).Count == 0, "无归属数据不能匹配进程。");
    Check(legacy.CountByState(1).Standby is null && new PageSelection(legacy, priority: 0).Count == 0 &&
        new PageSelection(legacy, image: false).Count == 0, "旧快照未知属性不能作为零级或非映像匹配。");
    Check(!legacy.HasDetails && legacy.Priority(2) is null && legacy.IsImage(1) is null, "旧快照不应补造属性。");
    Reject(() => new PhysicalPageMap(map.Flags, new byte[2]).Validate(snapshot));
    var large = snapshot with { Ranges = [new(0, 1UL << 40)] };
    Check(PhysicalPages.ValidateRanges(large) == 268435456, "1 TiB 页数换算错误。");
    Reject(() => PhysicalPages.ValidateRanges(large with { Ranges = [new(0, (1UL << 40) + 4096)] }));
    var random = new byte[21 * 1024 * 1024 + 3];
    new Random(42).NextBytes(random);
    for (int i = 0; i < random.Length; i++) random[i] &= 127;
    SnapshotFile.Save(path, snapshot with { Ranges = [new(0, (ulong)random.Length * 4096)],
        Memory = new PerformanceInfo { PhysicalTotal = random.Length, PageSize = 4096 }, PageMap = new PhysicalPageMap(random, null) });
    Check(new FileInfo(path).Length > 16 * 1024 * 1024 && SnapshotFile.Open(path).PageMap!.Flags.SequenceEqual(random),
        "跨越旧快照限制的多块数据往返失败。");
    map.Set(0, 0x60, 0, 2);
    Reject(() => SnapshotFile.Save(path, snapshot));
    map.Set(0, 0x60, 8, 0);
    Reject(() => map.Validate(snapshot));
    Check(!SnapshotFile.Open(path).PageMap!.HasDetails, "验证失败不应覆盖原文件。");
}
finally { File.Delete(path); }
TestRamMap();
Console.WriteLine("物理页解码、归属与快照回归通过。");

static void TestRamMap()
{
    string path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.RMP");
    string converted = Path.ChangeExtension(path, "awaram");
    string exported = Path.Combine(Path.GetDirectoryName(path)!, $"{Guid.NewGuid():N}.rmp");
    static string hex(params ulong[] words) => Convert.ToHexString(System.Runtime.InteropServices.MemoryMarshal.AsBytes(words.AsSpan()));
    var header = new ulong[24];
    header[0] = 0x100000001;
    header[1] = 2;
    header[15] = 789;
    var uses = new ulong[16];
    uses[0] = uses[1] = 1;
    var matrix = new ulong[128];
    matrix[6] = matrix[10] = 1;
    var records = hex(0x60 | (42UL << 9), 1, 0x123000, 0x21 | (9UL << 9) | (4UL << 57), 8, 0x1001);
    string xml = $"""
        <root Application="RamMap" Version="1.0" Architecture="amd64">
        <PhysRanges>{hex(2, 2, 1, 1, 8, 1)}</PhysRanges>
        <ProcessList><Process Key="42" Name="示例" ProcessId="9" SessionId="4294967295"><PFNs>00000000</PFNs></Process></ProcessList>
        <FileList><File Key="4096" Path="C:\A&amp;B.dll"/></FileList>
        <ListCounts>{hex(0,0,1,0,0,0,1,0)}</ListCounts><UseCounts>{hex(uses)}</UseCounts>
        <PageUseCounts>{hex(matrix)}</PageUseCounts><PfnDatabase>{hex(header)}{records}</PfnDatabase></root>
        """;
    try
    {
        File.WriteAllText(path, xml);
        var data = SnapshotFile.Open(path);
        Check(data.ImportedFromRamMap && data.RmpFormatVersion == "1.0" && data.RmpArchitecture == "amd64" && data.RmpPageCount == 2 &&
            data.Memory.PhysicalTotal == 2 && data.Memory.PhysicalAvailable == 1 &&
            data.Lists!.Standby[4] == 1 && data.Lists.Repurposed[0] == 789 && data.Processes[0].SessionId is null &&
            data.PageMap!.ProcessIndex(0) == 0 && data.PageMap.VirtualAddress(0) == 0x123000 &&
            data.RmpUseCounts is [1, 1, 0, ..] && data.RmpPageUseCounts is { Length: 128 } && data.WorkingSets is null,
            "RMP 进程、状态或离线数据错误。");
        var usageRows = PageDistribution.Rows(data.PageMap!.CountByState(data.Processes.Length).Usage).ToArray();
        Check(usageRows is [{ Name: "进程私有", Total: 1 }, { Name: "映射文件", Total: 1 }, { Name: "总计", Total: 2 }]
            && usageRows[0].States[6] == 1 && usageRows[1].States[2] == 1, "RMP 用途与状态混淆或缺少总计。");
        foreach (var row in usageRows)
        {
            Check(new PageSelection(data.PageMap, row.Use, -1).Count == row.Total, "用途合计跳转错误。");
            for (int state = 0; state < row.States.Length; state++)
                Check(new PageSelection(data.PageMap, row.Use, state).Count == row.States[state], "用途单元格跳转错误。");
        }
        var unused = PageDistribution.Rows(new PhysicalPageMap([0x00, 0x11], null).CountByState(0).Usage).First();
        Check(unused.Name == "未使用" && unused.States is [1, 1, 0, ..], "Zero/Free 应为未分配行的独立状态。");
        Check(data.RmpStandby is null, "未写入列表头的旧 RMP 应回退到逐页计数。");
        var sampled = data with { RmpStandby = [1, 0, 0, 0, 0, 0, 0, 0] };
        SnapshotFile.Save(converted, sampled);
        RamMapExport.Save(exported, SnapshotFile.Open(converted));
        var sampledAgain = SnapshotFile.Open(exported);
        var checks = new Dictionary<string, object>();
        SystemChecks.Compare(sampled, sampledAgain, checks);
        Check(((Dictionary<string, int>)checks["differences"]).Count == 7, "缺少七页互操作检查。");
        Reject(() => SystemChecks.Compare(sampled, sampledAgain with { RmpStandby = new long[8] }, new()));
        Reject(() => SystemChecks.Compare(sampled, sampledAgain with { Processes = [sampled.Processes[0] with { Id = 99 }] }, new()));
        Check(sampledAgain.RmpStandby is [1, 0, 0, 0, 0, 0, 0, 0] && sampledAgain.Lists!.Standby[4] == 1,
            "RMP 头部优先级采样与逐页备用统计不可互相覆盖。");
        Reject(() => SnapshotFile.Save(converted, data with { RmpStandby = [0, 0, 0, 0, 0, 0, 0, 3] }));
        var poolInfo = new byte[32];
        BinaryPrimitives.WriteUInt32LittleEndian(poolInfo, 1);
        BinaryPrimitives.WriteUInt64LittleEndian(poolInfo.AsSpan(8), 0x8001);
        BinaryPrimitives.WriteUInt64LittleEndian(poolInfo.AsSpan(16), 8192);
        "Test"u8.CopyTo(poolInfo.AsSpan(24));
        data.PageMap!.PoolInfo = poolInfo;
        SnapshotFile.Save(converted, data);
        Check(SnapshotFile.Open(converted).PageMap!.PoolInfo!.SequenceEqual(poolInfo), "PoolInfo 快照往返错误。");
        RamMapExport.Save(exported, data);
        var rmp = SnapshotFile.Open(exported);
        Check(rmp.ImportedFromRamMap && rmp.PageMap!.Count == data.PageMap!.Count &&
            rmp.PageMap.Flags.SequenceEqual(data.PageMap.Flags) && rmp.PageMap.FilePath(1) == @"C:\A&B.dll" &&
            rmp.PageMap.IsImage(1) == true && rmp.PageMap.FileOffset(1) == 0x9000 && rmp.PageMap.Priority(1) == 4 &&
            rmp.PageMap.ProcessIndex(0) == 0 && rmp.PageMap.VirtualAddress(0) == 0x123000 &&
            rmp.Lists!.Repurposed.SequenceEqual(data.Lists!.Repurposed) && File.ReadAllText(exported).Contains("<PFNs>00000000</PFNs>", StringComparison.Ordinal) &&
            File.ReadAllText(exported).Contains("<PoolInfo>0100000000000000018000000000000000200000000000005465737400000000</PoolInfo>", StringComparison.Ordinal),
            "RMP 导出后导入页数据或进程 PFN 明细错误。");
        var again = SnapshotFile.Open(converted);
        Check(again.ImportedFromRamMap && again.PageMap!.FilePath(1) == @"C:\A&B.dll" && again.PageMap.FileOffset(1) == 0x9000,
            "RMP 转存丢失来源、路径或偏移。");
        var mixed = PhysicalPageMap.Create(5);
        byte[] classes = [0x60, 0x20, 0x63, 0x23, 0x33];
        for (int i = 0; i < classes.Length; i++)
            PhysicalPages.Decode(mixed, i, classes[i] | ((i == 4 ? 43UL : 42UL) << 9), 0x123000, new() { [42] = 1 }, []);
        var byOwner = mixed.CountByState(1);
        Check(byOwner.PageTables is [2] && byOwner.PrivateByProcess[0]?.Sum() == 2 && mixed.VirtualAddress(2) is null &&
            mixed.ProcessIndex(4) is null && new PageSelection(mixed, 3, processIndex: 0).Count == 2 &&
            new PageSelection(mixed, processIndex: 0).Count == 2, "页表和私有页归属应分开统计。");
        var mixedData = data with { PageMap = mixed, Ranges = [new(4096, 5 * 4096)],
            Memory = new PerformanceInfo { PageSize = 4096, PhysicalTotal = 5 } };
        SnapshotFile.Save(converted, mixedData);
        RamMapExport.Save(exported, SnapshotFile.Open(converted));
        var owned = SnapshotFile.Open(exported);
        Check(owned.PageMap!.CountByState(1).PageTables is [2] && owned.PageMap.ProcessIndex(1) == 0 &&
            new PageSelection(owned.PageMap, search: new PageSearch(owned, "pid:9")).Count == 4 &&
            File.ReadAllText(exported).Contains("<PFNs>00000000</PFNs>"), "进程 PFNs 只应列出活动私有页，页表归属通过进程键往返。");
        var objects = PhysicalPageMap.Create(5);
        objects.FilePaths = [@"C:\same.dll", @"C:\same.dll", null];
        objects.Set(0, 0x61, 0, 1);
        objects.Set(1, 0x21, 15, 2);
        objects.Set(2, 0x31, 0, 3);
        objects.Set(3, 0x61, 8, 0);
        objects.Set(4, 0x61, 0, 1);
        objects.SetLocation(4, 123);
        RamMapExport.Save(exported, data with { PageMap = objects, Ranges = [new(4096, 5 * 4096)],
            Memory = new PerformanceInfo { PageSize = 4096, PhysicalTotal = 5 } });
        var restored = SnapshotFile.Open(exported).PageMap!;
        for (int i = 0; i < objects.Count; i++)
            Check(restored.FileGroup(i) == objects.FileGroup(i) && restored.FilePath(i) == objects.FilePath(i) &&
                restored.FileOffset(i) == objects.FileOffset(i) && restored.IsImage(i) == objects.IsImage(i) &&
                restored.Priority(i) == objects.Priority(i), "文件对象键覆盖标志位，或无路径对象丢失。");
        Check(FilePageTotals.Build(restored)[@"C:\same.dll"] is { Total: 3, Objects.Count: 2 },
            "同路径不同文件对象往返后不应合并对象或重复计算物理页。");
        var zeroFree = data with { PageMap = PhysicalPageMap.Create(2) };
        zeroFree.PageMap.Set(0, 0x00, 0, 0);
        zeroFree.PageMap.Set(1, 0x10, 0, 0);
        RamMapExport.Save(exported, zeroFree);
        var normalized = SnapshotFile.Open(exported);
        Check(normalized.RmpUseCounts![12] == 2 && normalized.RmpPageUseCounts![96] == 1 &&
            normalized.RmpPageUseCounts[97] == 1 && normalized.PageMap!.Flags is [0x0c, 0x1c],
            "Zero/Free 应按 RAMMap 1.62 的 Unused 用途和两个独立状态导出。");
        foreach (string invalid in new[] { xml.Replace("amd64", "x86"), xml.Replace("1.0", "2.0"), xml.Replace("Application=\"RamMap\"", "Application=\"Other\""), xml[..^12],
            xml.Replace(records, records[..^4]), xml.Replace(records, records + "00"),
            xml.Replace(records, records[..16] + hex(2) + records[32..]), xml.Replace(hex(matrix), hex(new ulong[128])),
            "<!DOCTYPE root [<!ENTITY x 'x'>]>" + xml })
        {
            File.WriteAllText(path, invalid);
            Reject(() => SnapshotFile.Open(path));
        }
    }
    finally { File.Delete(path); File.Delete(converted); File.Delete(exported); }
}
if (args is ["--write-ui-sample", var output])
{
    const int count = 600;
    var uiMap = PhysicalPageMap.Create(count);
    for (int i = 0; i < count; i++)
    {
        uiMap.Set(i, 0x64, 0, 0);
        uiMap.SetLocation(i, 0x54657374);
    }
    var sample = new MemorySnapshot(DateTime.UtcNow, new PerformanceInfo { PageSize = 4096, PhysicalTotal = count },
        null, [], [new(0, 300 * 4096UL), new(0x200000, 300 * 4096UL)], null) { PageMap = uiMap };
    SnapshotFile.Save(output, sample);
    Console.WriteLine($"已写入 {count} 页的物理页查找测试样本：{output}");
    return;
}
foreach (string input in args)
{
    var data = SnapshotFile.Open(input);
    var pages = data.PageMap ?? throw new InvalidDataException("样本缺少物理页。");
    int va = 0, offset = 0, tagsFound = 0, ownersFound = 0, pathsFound = 0;
    for (int i = 0; i < pages.Count; i++)
    {
        if (pages.VirtualAddress(i).HasValue) va++;
        if (pages.FileOffset(i).HasValue) offset++;
        if (pages.TagValue(i).HasValue) tagsFound++;
        if (pages.ProcessIndex(i).HasValue) ownersFound++;
        if (pages.FilePath(i) is not null) pathsFound++;
    }
    var summary = pages.CountByState(data.Processes.Length);
    int pt = summary.PageTables?.Sum() ?? 0;
    Console.WriteLine($"备用：RMP 采样 {data.RmpStandby?.Sum()} 页，逐页 {summary.Standby?.Sum()} 页，累计重新分配 {data.Lists?.Repurposed.Sum(n => (decimal)n)} 页。");
    Check(summary.PrivateByProcess.Sum(states => states?.Sum() ?? 0) + pt == ownersFound, "样本进程归属合计错误。");
    var usageReport = pages.CountByState(data.Processes.Length).Usage;
    int useMismatches = data.RmpUseCounts is { Length: 16 } rawUses
        ? Enumerable.Range(0, 16).Count(use => rawUses[use] != Enumerable.Range(0, 8).Sum(state => usageReport[use, state])) : -1;
    int crossMismatches = data.RmpPageUseCounts is { Length: 128 } rawCross
        ? Enumerable.Range(0, 128).Count(i => rawCross[i] != usageReport[i / 8, i % 8]) : -1;
    Console.WriteLine($"RMP 差异：用途 {useMismatches} 项，交叉计数 {crossMismatches} 项；只比较可由逐页数据重建的字段。");
    Console.WriteLine($"样本：{pages.Count} 页，私有地址 {va}，私有归属 {ownersFound - pt}，页表归属 {pt}，偏移 {offset}，路径 {pathsFound}，池标签 {tagsFound}。");
}
