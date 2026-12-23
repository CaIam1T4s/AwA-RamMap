namespace AwA.RamMap;

// 复用用途 × 状态表，最后一行为全部用途的合计，按用途求和时不可重复计入。
internal static class PageDistribution
{
    public static IEnumerable<(string Name, int Use, int Total, int[] States)> Rows(int[,] usage)
    {
        // RMP 原始用途号不包含状态语义。与实时视图一样，只从逐页解码后的矩阵生成行。
        for (int i = 0; i <= PhysicalPages.Uses.Length; i++)
        {
            int use = i == PhysicalPages.Uses.Length ? -1 : i;
            var states = ByState(usage, use);
            int total = states.Sum();
            if (total != 0) yield return (use < 0 ? "总计" : PhysicalPages.Uses[use], use, total, states);
        }
    }

    public static (int Total, int Assigned) PrivateCoverage(int[,] usage, int[]?[] byProcess) =>
        (ByState(usage, 0).Sum(), byProcess.Sum(states => states?.Sum() ?? 0));

    public static int? ProcessModified(int[]? states) => states is { Length: > 4 } ? states[3] + states[4] : null;

    public static int? ProcessTotal(int[]? states, int? pageTables) =>
        states is { Length: > 6 } && pageTables is int tables
            ? states[6] + states[2] + states[3] + states[4] + tables : null;

    public static int[] ByState(int[,] usage, int use)
    {
        int row = use < 0 ? usage.GetLength(0) - 1 : use;
        var counts = new int[usage.GetLength(1)];
        for (int state = 0; state < counts.Length; state++) counts[state] = usage[row, state];
        return counts;
    }

    public static int[] ByUse(int[,] usage, int state)
    {
        var counts = new int[usage.GetLength(0) - 1];
        for (int use = 0; use < counts.Length; use++)
        {
            if (state >= 0) counts[use] = usage[use, state];
            else for (int s = 0; s < usage.GetLength(1); s++) counts[use] += usage[use, s];
        }
        return counts;
    }
}
