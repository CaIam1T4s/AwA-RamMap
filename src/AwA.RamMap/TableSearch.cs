using AwA.Arc;

namespace AwA.RamMap;

internal readonly record struct TableSearchHit(int SourceIndex, int DisplayIndex);

internal static class TableSearch
{
    public static TableSearchHit[] Find(IReadOnlyList<TableRow> rows, string query,
        (string Key, bool Descending)? sort)
    {
        string term = query.Trim();
        if (term.Length == 0) return [];
        IEnumerable<int> order = Enumerable.Range(0, rows.Count);
        if (sort is { } spec)
        {
            var comparer = Comparer<string>.Create(PageSort.Compare);
            var sorted = spec.Descending
                ? order.OrderByDescending(i => rows[i].Cells.GetValueOrDefault(spec.Key) ?? "", comparer)
                : order.OrderBy(i => rows[i].Cells.GetValueOrDefault(spec.Key) ?? "", comparer);
            order = sorted;
        }
        var hits = new List<TableSearchHit>();
        int display = 0;
        foreach (int index in order)
        {
            var row = rows[index];
            if (row.Id.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                row.Cells.Values.Any(value => value.Contains(term, StringComparison.OrdinalIgnoreCase)))
                hits.Add(new(index, display));
            display++;
        }
        return [.. hits];
    }
}
