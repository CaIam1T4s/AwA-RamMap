using AwA.RamMap;

internal static partial class SystemChecks
{
    internal static int Interop(string source, string output, string report) => Run(report, (result, _) =>
    {
        result["stage"] = "official-import";
        var before = SnapshotFile.Open(source);
        Require(before.ImportedFromRamMap);
        result["format"] = new { before.RmpFormatVersion, before.RmpArchitecture, before.RmpPageCount };
        result["stage"] = "export";
        RamMapExport.Save(output, before, overwrite: false);
        result["stage"] = "reimport";
        var after = SnapshotFile.Open(output);
        Compare(before, after, result);
    });

    // 比较同一份快照，不能用两次实时采集的差异判断格式兼容性。
    internal static void Compare(MemorySnapshot before, MemorySnapshot after, Dictionary<string, object> result)
    {
        var a = before.PageMap!;
        var b = after.PageMap!;
        result["stage"] = "ranges";
        Require(a.Count == b.Count && a.HasDetails && b.HasDetails);
        var left = a.CountByState(before.Processes.Length);
        var right = b.CountByState(after.Processes.Length);
        var differences = new Dictionary<string, int>();
        result["differences"] = differences;
        result["stage"] = "seven-pages";
        differences["physicalRanges"] = Diff(before.Ranges, after.Ranges);
        differences["useCounts"] = Diff(before.RmpUseCounts, after.RmpUseCounts) +
            Diff(before.RmpPageUseCounts, after.RmpPageUseCounts) + Diff(left.Usage, right.Usage);
        differences["processes"] = Diff(before.Processes, after.Processes) + Diff(left.PageTables, right.PageTables);
        for (int i = 0; i < Math.Min(left.PrivateByProcess.Length, right.PrivateByProcess.Length); i++)
            differences["processes"] += Diff(left.PrivateByProcess[i], right.PrivateByProcess[i]);
        differences["prioritySummary"] = Diff(before.RmpStandby, after.RmpStandby) + Diff(left.Standby, right.Standby) +
            Diff(before.Lists!.Repurposed, after.Lists!.Repurposed);

        // 范围一致时，相同数组下标即相同物理地址。文件对象按首次出现顺序编号，不比较临时内核键。
        int pages = 0, files = 0, tags = 0;
        for (int i = 0; i < a.Count; i++)
        {
            if (a.Flags[i] != b.Flags[i] || a.Priority(i) != b.Priority(i) ||
                a.ProcessIndex(i) != b.ProcessIndex(i) || a.VirtualAddress(i) != b.VirtualAddress(i)) pages++;
            if (a.FileGroup(i) != b.FileGroup(i) || a.FileOffset(i) != b.FileOffset(i) ||
                a.IsImage(i) != b.IsImage(i) || a.FilePath(i) != b.FilePath(i)) files++;
            if (a.TagValue(i) != b.TagValue(i)) tags++;
        }
        differences["physicalPages"] = pages;
        differences["fileDetails"] = files;
        var summaries = FilePageTotals.Build(a);
        var reopened = FilePageTotals.Build(b);
        differences["fileSummary"] = summaries.Keys.Union(reopened.Keys, StringComparer.OrdinalIgnoreCase).Count(path =>
            !summaries.TryGetValue(path, out var x) || !reopened.TryGetValue(path, out var y) ||
            !x.States.SequenceEqual(y.States) || x.Objects.Count != y.Objects.Count);
        result["coverage"] = new { processes = before.Processes.Length, ranges = before.Ranges.Length,
            paths = summaries.Count, fileObjects = a.FilePaths?.Length ?? 0, pages = a.Count };
        // 导出器不伪造用于反查 Pool Tag 的内核地址，单独报告关联损失。
        result["poolTagDifferences"] = tags;
        bool poolPreserved = a.PoolInfo is null || a.PoolInfo.AsSpan().SequenceEqual(b.PoolInfo);
        result["poolInfoPreserved"] = poolPreserved;
        Require(poolPreserved && differences.Values.All(n => n == 0));
    }

    private static int Diff<T>(T[]? a, T[]? b) => a is null || b is null
        ? (a == b ? 0 : 1)
        : Math.Abs(a.Length - b.Length) + a.Zip(b).Count(pair => !EqualityComparer<T>.Default.Equals(pair.First, pair.Second));

    private static int Diff(int[,] a, int[,] b) => Diff(a.Cast<int>().ToArray(), b.Cast<int>().ToArray());
}
