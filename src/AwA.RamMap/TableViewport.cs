using AwA.Arc;
using AwAUI.UI;

namespace AwA.RamMap;

// 协调 Arc Table 的初始列宽和滚动视口，拖动、排序和行重排仍由控件处理。
internal sealed class TableViewport
{
    private const int Border = 2;
    private const int Scrollbar = 14;

    public Ref<Element> Container { get; } = new();
    public int BodyHeight { get; private set; } = 300;

    private int availableWidth;
    private TableColumn[]? source;
    private TableColumn[]? sized;

    public TableColumn[] ColumnsFor(TableColumn[] columns) => source == columns ? sized! : columns;

    // 按窗口宽度分配各列，末列吸收余量。避免拖动中间列时前面的 flex 列一起伸缩，
    // 导致分隔线偏离指针。Arc 会优先使用用户拖过的宽度，不会被这里的初始值覆盖。
    private bool FitColumns(TableColumn[] columns, int width)
    {
        if (source == columns && availableWidth == width) return false;
        source = columns;
        availableWidth = width;
        sized = (TableColumn[])columns.Clone();
        int extra = Math.Max(0, width - (int)columns.Sum(c => c.MinWidth ?? 0));
        for (int i = 0; i < columns.Length - 1; i++)
        {
            int initial = (int)(columns[i].MinWidth ?? 0) + extra / columns.Length;
            sized[i] = columns[i] with { Width = $"{initial}px" };
        }
        return true;
    }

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

        bool changed = FitColumns(columns, (int)bounds.Width - Border - gutter);

        // 使用实际列宽计算滚动范围，不让窄窗口压缩到低于列下限。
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
        if (height == BodyHeight) return changed;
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
