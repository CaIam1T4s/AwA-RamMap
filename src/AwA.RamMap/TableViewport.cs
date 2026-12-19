using AwA.Arc;
using AwAUI.UI;

namespace AwA.RamMap;

// 只协调 Arc Table 的滚动视口，拖动、排序和行重排均交给控件。
internal sealed class TableViewport
{
    private const int Border = 2;
    private const int Scrollbar = 14;

    public Ref<Element> Container { get; } = new();
    public int BodyHeight { get; private set; } = 300;

    public bool Measure(TableColumn[] columns)
    {
        if (Container.Current is not { } container || FindHeader(container) is not { } header ||
            header.Parent is not { } strip || header.ElementChildren.Count != columns.Length)
            return false;

        var bounds = container.BoundingRect;
        if (bounds.Width <= Border || bounds.Height <= Border) return false;

        // 表体滚动条会占用横向空间，让表头的弹性布局使用同样的可用宽度。
        var body = strip.ElementChildren.FirstOrDefault(e => e.GetAttribute("data-slot") == "arc-table-body");
        var row = body?.ElementChildren.FirstOrDefault(e => e.GetAttribute("data-slot") == "arc-table-row");
        int gutter = row is null ? 0 : (int)Math.Max(0, Math.Round(strip.BoundingRect.Width - row.BoundingRect.Width));
        SetPixels(header, "padding-right", gutter);

        // 未拖动的列分摊剩余空间，只有已经调整的列需要保留实际宽度。
        double required = gutter;
        for (int i = 0; i < columns.Length; i++)
        {
            var cell = header.ElementChildren[i];
            bool flexible = cell.HasClass("flex-1") && cell.GetStyleOverride("width") is null;
            required += flexible ? columns[i].MinWidth ?? 0 : cell.BoundingRect.Width;
        }
        int minimum = (int)Math.Ceiling(required);
        SetPixels(strip, "min-width", minimum);

        int horizontal = minimum > bounds.Width - Border ? Scrollbar : 0;
        int height = Math.Max(100, (int)(bounds.Height - header.BoundingRect.Height) - Border - horizontal);
        if (height == BodyHeight) return false;
        BodyHeight = height;
        return true;
    }

    private static void SetPixels(Element element, string property, int pixels)
    {
        string value = $"{pixels}px";
        if (element.GetStyleOverride(property) != value)
            element.SetStyleOverride(property, value);
    }

    private static Element? FindHeader(Element parent)
    {
        if (parent.GetAttribute("data-slot") == "arc-table-header") return parent;
        foreach (var child in parent.ElementChildren)
            if (FindHeader(child) is { } header) return header;
        return null;
    }
}
