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
            Func<string, string, int> compare = spec.Descending ? PageSort.CompareForDescending : PageSort.Compare;
            order = order.Order(Comparer<int>.Create((a, b) => TableValues.CompareForSort(
                rows[a].Cells.GetValueOrDefault(spec.Key), rows[b].Cells.GetValueOrDefault(spec.Key),
                a, b, spec.Descending, compare)));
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
