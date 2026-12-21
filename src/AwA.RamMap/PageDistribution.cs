namespace AwA.RamMap;

// 复用用途 × 状态表，最后一行为全部用途的合计，按用途求和时不可重复计入。
internal static class PageDistribution
{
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
