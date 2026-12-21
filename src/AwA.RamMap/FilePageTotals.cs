namespace AwA.RamMap;

// 文件对象编号是快照局部的。同一路径可对应多个对象，每个 PFN 只能计入一次。
internal sealed class FilePageTotals
{
    public int[] States { get; } = new int[PhysicalPages.States.Length];
    public List<(int Group, int[] States)> Objects { get; } = [];
    public int Total => States.Sum();

    public static Dictionary<string, FilePageTotals> Build(PhysicalPageMap? pages)
    {
        var result = new Dictionary<string, FilePageTotals>(StringComparer.OrdinalIgnoreCase);
        if (pages?.FilePaths is not { } paths) return result;
        var counts = new int[paths.Length][];
        for (int i = 0; i < pages.Count; i++)
        {
            if (pages.FileGroup(i) is not int group || paths[group - 1] is null) continue;
            var states = counts[group - 1] ??= new int[PhysicalPages.States.Length];
            states[PhysicalPages.State(pages.Flags[i])]++;
        }
        for (int i = 0; i < counts.Length; i++)
        {
            if (counts[i] is not { } states || paths[i] is not { } path) continue;
            if (!result.TryGetValue(path, out var file)) result[path] = file = new();
            file.Objects.Add((i + 1, states));
            for (int state = 0; state < states.Length; state++) file.States[state] += states[state];
        }
        return result;
    }
}
