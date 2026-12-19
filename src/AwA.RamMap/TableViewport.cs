using AwA.Arc;
using AwAUI.UI;

namespace AwA.RamMap;

// 只同步 Arc Table 的布局。拖动、指针捕获、排序和双向滚动均由 Arc 处理。
internal sealed class TableViewport
{
    private const int Border = 2;
    private const int Scrollbar = 14;
    private int width;
    private MemoryPage? page;
    private TableColumn[] columns = [];

    public Ref<Element> Container { get; } = new();
    public int BodyHeight { get; private set; } = 300;

    public TableColumn[] ColumnsFor(MemoryPage current)
    {
        if (page != current)
        {
            page = current;
            columns = current.CreateColumns(width);
        }
        return columns;
    }

    public bool Measure(MemoryPage current, bool dense)
    {
        if (Container.Current is not { } container || page != current) return false;
        var bounds = container.BoundingRect;
        int innerWidth = (int)bounds.Width - Border;
        if (innerWidth <= 0 || bounds.Height <= 0) return false;

        int gutter = current == MemoryPage.Processes ? Scrollbar : 0;
        bool changed = width != innerWidth - gutter;
        if (changed)
        {
            width = innerWidth - gutter;
            columns = current.CreateColumns(width);
        }

        // Arc 只更新被拖动的单元格宽度。将实际列宽总和传给共同的横向滚动层，
        // 否则超出原表宽的表体会被纵向视口裁掉，而表头仍能继续拖动。
        var header = FindHeader(container);
        int headerHeight = dense ? 26 : 34;
        int horizontal = 0;
        if (header?.Parent is { } strip)
        {
            headerHeight = (int)Math.Ceiling(header.BoundingRect.Height);
            double sum = 0;
            foreach (var cell in header.ElementChildren) sum += cell.BoundingRect.Width;
            int required = (int)Math.Ceiling(sum) + gutter;
            string minimum = $"{required}px";
            if (strip.GetStyleOverride("min-width") != minimum)
                strip.SetStyleOverride("min-width", minimum);
            if (required > innerWidth) horizontal = Scrollbar;
        }

        int height = Math.Max(100, (int)bounds.Height - Border - headerHeight - horizontal);
        if (BodyHeight == height) return changed;
        BodyHeight = height;
        return true;
    }

    private static Element? FindHeader(Element parent)
    {
        if (parent.GetAttribute("data-slot") == "arc-table-header") return parent;
        foreach (var child in parent.ElementChildren)
            if (FindHeader(child) is { } header) return header;
        return null;
    }
}
