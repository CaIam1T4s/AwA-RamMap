namespace AwA.RamMap;

// 只为筛选结果保存每 512 页的累计命中数，256 GiB 物理内存最多需要 512 KiB 索引。
internal sealed class PageSelection
{
    public const int BatchSize = 256;
    private const int BlockSize = 512;
    private readonly PhysicalPageMap pages;
    private readonly int[]? ends;
    public int Use { get; }
    public int State { get; }
    public int? ProcessIndex { get; }
    public int Count => ends is null ? pages.Count : ends[^1];
    public int BatchCount => (Count + BatchSize - 1) / BatchSize;

    public PageSelection(PhysicalPageMap pages, int use = -1, int state = -1, int? processIndex = null)
    {
        this.pages = pages;
        ProcessIndex = processIndex;
        Use = processIndex is null ? use : 0;
        State = state;
        if ((Use < 0 && State < 0) || pages.Count == 0) return;
        ends = new int[(pages.Count + BlockSize - 1) / BlockSize];
        int count = 0;
        for (int block = 0; block < ends.Length; block++)
        {
            int end = Math.Min((block + 1) * BlockSize, pages.Count);
            for (int i = block * BlockSize; i < end; i++)
                if (Matches(i)) count++;
            ends[block] = count;
        }
    }

    private bool Matches(int index)
    {
        byte flags = pages.Flags[index];
        return (Use < 0 || PhysicalPages.Use(flags) == Use)
            && (State < 0 || PhysicalPages.State(flags) == State)
            && (ProcessIndex is null || pages.ProcessIndex(index) == ProcessIndex);
    }

    public IEnumerable<(int Index, ulong Address)> ReadBatch(int batch, PhysicalRange[] ranges)
    {
        if (batch < 0 || batch >= BatchCount) yield break;
        int range = 0, offset = 0;
        foreach (int index in Indices(batch * BatchSize))
        {
            while (index - offset >= (int)(ranges[range].Length / 4096))
            {
                offset += (int)(ranges[range].Length / 4096);
                range++;
            }
            yield return (index, ranges[range].Start + (ulong)(index - offset) * 4096);
        }
    }

    private IEnumerable<int> Indices(int start)
    {
        int end = Math.Min(start + BatchSize, Count);
        if (ends is null)
        {
            for (int i = start; i < end; i++) yield return i;
            yield break;
        }

        // 找到累计命中数首次大于目标序号的块，跳过连续空块。
        int block = 0;
        while (start < end)
        {
            int high = ends.Length;
            while (block < high)
            {
                int mid = (block + high) / 2;
                if (ends[mid] <= start) block = mid + 1;
                else high = mid;
            }
            int skip = start - (block == 0 ? 0 : ends[block - 1]);
            int limit = Math.Min((block + 1) * BlockSize, pages.Count);
            for (int i = block * BlockSize; i < limit && start < end; i++)
            {
                if (!Matches(i)) continue;
                if (skip > 0)
                {
                    skip--;
                    continue;
                }
                yield return i;
                start++;
            }
            block++;
        }
    }
}
