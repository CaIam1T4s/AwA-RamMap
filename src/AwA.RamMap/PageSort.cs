namespace AwA.RamMap;

// 顺序与 MemoryPage.Pages 的列定义一致。物理范围按地址递增，地址和页框号直接使用原始索引。
internal enum PageField { Address, Frame, Use, State, Priority, Process, Pid, File, Image, Path }

internal readonly record struct PageSort(PageField Field, bool Descending)
{
    public bool ByAddress => Field is PageField.Address or PageField.Frame;

    // 与 Arc 表格共用比较规则，避免页内顺序和跨页顺序不一致。
    internal static int Compare(string a, string b)
    {
        if (a.StartsWith("0x", StringComparison.Ordinal) && b.StartsWith("0x", StringComparison.Ordinal))
            return string.CompareOrdinal(a, b);
        bool numericA = decimal.TryParse(a, out var first);
        bool numericB = decimal.TryParse(b, out var second);
        if (numericA != numericB) return numericA ? -1 : 1;
        if (numericA) return first.CompareTo(second);
        return StringComparer.CurrentCultureIgnoreCase.Compare(a, b);
    }

    // 各列只有有限种取值。只比较不同的键，再按原物理地址顺序稳定地填充索引。
    internal int[]? Build(PhysicalPageMap pages, ProcessMemory[] processes, PageSelection selection)
    {
        if (ByAddress || selection.Count < 2) return null;
        var field = Field;
        int key(int i) => field switch
        {
            PageField.Use => PhysicalPages.Use(pages.Flags[i]),
            PageField.State => PhysicalPages.State(pages.Flags[i]),
            PageField.Priority => pages.Priority(i) ?? 8,
            PageField.Process or PageField.Pid => pages.ProcessIndex(i) ?? processes.Length,
            PageField.File or PageField.Path => pages.FileGroup(i) ?? 0,
            PageField.Image => pages.IsImage(i) switch { false => 0, true => 1, null => 2 },
            _ => throw new ArgumentOutOfRangeException(nameof(field))
        };
        int capacity = field switch
        {
            PageField.Use => PhysicalPages.Uses.Length,
            PageField.State => PhysicalPages.States.Length,
            PageField.Priority => 9,
            PageField.Process or PageField.Pid => processes.Length + 1,
            PageField.File or PageField.Path => ushort.MaxValue + 1,
            _ => 3
        };
        var offsets = new int[capacity];
        for (int i = 0; i < pages.Count; i++)
            if (selection.Matches(i)) offsets[key(i)]++;

        var keys = Enumerable.Range(0, capacity).Where(k => offsets[k] != 0).ToArray();
        if (keys.Length < 2) return null;
        string label(int k) => field switch
        {
            PageField.Use => PhysicalPages.Uses[k],
            PageField.State => PhysicalPages.States[k],
            PageField.Priority => k == 8 ? "—" : k.ToString(),
            PageField.Process => k == processes.Length ? "—" : processes[k].Name,
            PageField.Pid => k == processes.Length ? "—" : processes[k].Id.ToString(),
            PageField.File => k == 0 ? "—" : k.ToString(),
            PageField.Path => k == 0 ? "—" : pages.FilePaths?[k - 1] ?? "—",
            _ => k switch { 0 => "否", 1 => "是", _ => "—" }
        };
        var labels = keys.Select(label).ToArray();
        Array.Sort(labels, keys, Comparer<string>.Create(Compare));
        if (Descending)
        {
            Array.Reverse(labels);
            Array.Reverse(keys);
        }
        // 同名进程或指向同一路径的多个文件对象需归并排序键，保持组内地址递增。
        int start = 0;
        var buckets = new int[capacity];
        for (int j = 0; j < keys.Length; j++)
        {
            int k = keys[j];
            int count = offsets[k];
            buckets[k] = j > 0 && Compare(labels[j - 1], labels[j]) == 0 ? buckets[keys[j - 1]] : k;
            offsets[k] = start;
            start += count;
        }
        var indices = new int[selection.Count];
        for (int i = 0; i < pages.Count; i++)
            if (selection.Matches(i)) indices[offsets[buckets[key(i)]]++] = i;
        return indices;
    }
}
