namespace AwA.RamMap;

// 只为筛选结果保存每 512 页的累计命中数，256 GiB 物理内存最多需要 512 KiB 索引。
internal sealed class PageSelection
{
    public const int BatchSize = 256;
    private const int BlockSize = 512;
    private readonly PhysicalPageMap pages;
    private readonly int[]? ends;
    private readonly int[]? sorted;
    public PageSort? Sort { get; }
    public int Use { get; }
    public int State { get; }
    public int? Priority { get; }
    public bool? Image { get; }
    public int? ProcessIndex { get; }
    public string? FilePath { get; }
    private readonly bool[]? fileGroups;
    private readonly int? fileGroup;
    public PageSearch? Search { get; }
    public int Count { get; }
    public int BatchCount => (Count + BatchSize - 1) / BatchSize;

    public PageSelection(PhysicalPageMap pages, int use = -1, int state = -1, int? processIndex = null,
        string? filePath = null, PageSearch? search = null, int? fileGroup = null, int? priority = null, bool? image = null)
    {
        this.pages = pages;
        Search = search;
        ProcessIndex = processIndex;
        FilePath = filePath;
        this.fileGroup = fileGroup;
        if (filePath is not null)
        {
            // 同一路径可能有多个文件对象。每个对象只比较一次路径，逐页扫描只查编号。
            var paths = pages.FilePaths ?? [];
            fileGroups = new bool[paths.Length + 1];
            for (int i = 0; i < paths.Length; i++)
                fileGroups[i + 1] = string.Equals(filePath, paths[i], StringComparison.OrdinalIgnoreCase);
        }
        Priority = priority;
        Image = image;
        Use = processIndex is not null ? (use == 3 ? 3 : 0) : filePath is not null || fileGroup is not null || image is not null ? 1 : use;
        State = priority is not null ? 2 : state;
        if (search?.Index is int index)
        {
            Count = (uint)index < (uint)pages.Count && Matches(index) ? 1 : 0;
            return;
        }
        Count = pages.Count;
        if ((Use < 0 && State < 0 && search is null) || pages.Count == 0) return;
        ends = new int[(pages.Count + BlockSize - 1) / BlockSize];
        int count = 0;
        for (int block = 0; block < ends.Length; block++)
        {
            int end = Math.Min((block + 1) * BlockSize, pages.Count);
            for (int i = block * BlockSize; i < end; i++)
                if (Matches(i)) count++;
            ends[block] = count;
        }
        Count = count;
    }

    public PageSelection(PageSelection source, PageSort? sort, ProcessMemory[] processes)
    {
        pages = source.pages;
        ends = source.ends;
        Search = source.Search;
        Count = source.Count;
        Use = source.Use;
        State = source.State;
        Priority = source.Priority;
        Image = source.Image;
        ProcessIndex = source.ProcessIndex;
        FilePath = source.FilePath;
        fileGroups = source.fileGroups;
        fileGroup = source.fileGroup;
        Sort = sort;
        sorted = sort?.Build(pages, processes, this);
    }

    internal bool Matches(int index)
    {
        byte flags = pages.Flags[index];
        return (Use < 0 || PhysicalPages.Use(flags) == Use)
            && (State < 0 || PhysicalPages.State(flags) == State)
            && (Priority is null || pages.Priority(index) == Priority)
            && (Image is null || pages.IsImage(index) == Image)
            && (Search is null || Search.Matches(pages, index))
            && (ProcessIndex is null || pages.ProcessIndex(index) == ProcessIndex)
            && (fileGroup is null || pages.FileGroup(index) == fileGroup)
            && (fileGroups is null || (pages.FileGroup(index) is int group && group < fileGroups.Length && fileGroups[group]));
    }

    public IEnumerable<(int Index, ulong Address)> ReadBatch(int batch, PhysicalRange[] ranges)
    {
        if (batch < 0 || batch >= BatchCount) yield break;
        // 按其他列排序后物理地址不再单调，按范围起始索引定位，跳过地址空洞。
        var starts = new int[ranges.Length];
        for (int i = 1; i < ranges.Length; i++)
            starts[i] = starts[i - 1] + (int)(ranges[i - 1].Length / 4096);
        int start = batch * BatchSize;
        int length = Math.Min(BatchSize, Count - start);
        IEnumerable<int> indices = sorted is not null ? sorted.Skip(start).Take(length)
            : Sort is { ByAddress: true, Descending: true } ? Indices(Count - start - length, length).Reverse()
            : Indices(start, length);
        foreach (int index in indices)
        {
            int range = Array.BinarySearch(starts, index);
            if (range < 0) range = ~range - 1;
            yield return (index, ranges[range].Start + (ulong)(index - starts[range]) * 4096);
        }
    }

    private IEnumerable<int> Indices(int start, int length)
    {
        int end = start + length;
        if (Search?.Index is int target)
        {
            yield return target;
            yield break;
        }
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
