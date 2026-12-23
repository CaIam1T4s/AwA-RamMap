namespace AwA.RamMap;

// 顺序与 MemoryPage.Pages 的列定义一致。物理范围按地址递增，地址和页框号直接使用原始索引。
internal enum PageField { Address, Frame, Use, State, Priority, Process, Pid, Session, File, Image, Private, Offset, VirtualAddress, PoolTag, Path }

internal readonly record struct PageSort(PageField Field, bool Descending)
{
    public bool ByAddress => Field is PageField.Address or PageField.Frame;

    // Arc 会反转降序比较结果，且只对空字符串内置置后规则；预先反转占位符的次序。
    internal static int CompareForDescending(string a, string b) =>
        a == "—" || b == "—" ? Compare(b, a) : Compare(a, b);

    // 与 Arc 表格共用比较规则，避免页内顺序和跨页顺序不一致。
    internal static int Compare(string a, string b)
    {
        bool missingA = string.IsNullOrEmpty(a) || a == "—";
        bool missingB = string.IsNullOrEmpty(b) || b == "—";
        if (missingA != missingB) return missingA ? 1 : -1;
        if (a.StartsWith("0x", StringComparison.Ordinal) && b.StartsWith("0x", StringComparison.Ordinal))
            return string.CompareOrdinal(a, b);
        bool numericA = decimal.TryParse(a, out var first);
        bool numericB = decimal.TryParse(b, out var second);
        if (numericA != numericB) return numericA ? -1 : 1;
        if (numericA) return first.CompareTo(second);
        return StringComparer.CurrentCultureIgnoreCase.Compare(a, b);
    }

    // 地址和偏移可能有数百万个不同值。只为有值的页分配基数排序临时区，缺失值始终置后。
    private int[]? SortLocations(PhysicalPageMap pages, PageSelection selection)
    {
        if (pages.Locations is null) return null;
        var field = Field;
        ulong? key(int i) => field switch
        {
            PageField.Offset => pages.FileOffset(i) >> 12,
            PageField.VirtualAddress => pages.VirtualAddress(i) >> 12,
            _ => pages.TagValue(i)
        };
        var indices = new int[selection.Count];
        int known = 0, unknown = indices.Length;
        for (int i = 0; i < pages.Count; i++)
            if (selection.Matches(i))
            {
                if (key(i).HasValue) indices[known++] = i;
                else indices[--unknown] = i;
            }
        if (known == 0) return null;
        Array.Reverse(indices, known, indices.Length - known);
        var temp = new int[known];
        var counts = new int[65536];
        int mask = Descending ? 65535 : 0;
        int digit(int i, int shift) => (int)((key(i).GetValueOrDefault() >> shift) & 65535) ^ mask;
        for (int shift = 0; shift < 48; shift += 16)
        {
            Array.Clear(counts);
            for (int j = 0; j < known; j++) counts[digit(indices[j], shift)]++;
            int start = 0;
            for (int j = 0; j < counts.Length; j++)
            {
                int n = counts[j];
                counts[j] = start;
                start += n;
            }
            for (int j = 0; j < known; j++) temp[counts[digit(indices[j], shift)]++] = indices[j];
            temp.CopyTo(indices, 0);
        }
        return indices;
    }

    // 其余列只有有限种取值。只比较不同的键，再按原物理地址顺序稳定地填充索引。
    internal int[]? Build(PhysicalPageMap pages, ProcessMemory[] processes, PageSelection selection)
    {
        if (ByAddress || selection.Count < 2) return null;
        if (Field is PageField.Offset or PageField.VirtualAddress or PageField.PoolTag) return SortLocations(pages, selection);
        var field = Field;
        int key(int i) => field switch
        {
            PageField.Use => PhysicalPages.Use(pages.Flags[i]),
            PageField.State => PhysicalPages.State(pages.Flags[i]),
            PageField.Priority => pages.Priority(i) ?? 8,
            PageField.Process or PageField.Pid => pages.ProcessIndex(i) ?? processes.Length,
            PageField.Session => pages.ProcessIndex(i) is int owner && processes[owner].SessionId is int session ? session : 65536,
            PageField.File or PageField.Path => pages.FileGroup(i) ?? 0,
            PageField.Image => pages.IsImage(i) switch { false => 0, true => 1, null => 2 },
            PageField.Private => pages.IsPrivate(i) switch { false => 0, true => 1, null => 2 },
            _ => throw new ArgumentOutOfRangeException(nameof(field))
        };
        int capacity = field switch
        {
            PageField.Use => PhysicalPages.Uses.Length,
            PageField.State => PhysicalPages.States.Length,
            PageField.Priority => 9,
            PageField.Process or PageField.Pid => processes.Length + 1,
            PageField.Session => 65537,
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
            PageField.Session => k == 65536 ? "—" : k.ToString(),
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
