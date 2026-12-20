using AwA.Arc;
using AwAUI.UI;

namespace AwA.RamMap;

// 协调 Arc Table 的初始列宽和滚动视口，拖动、排序和行重排仍由控件处理。
internal sealed class TableViewport
{
    private const int Border = 2;
    private const int ThinGutter = 8; // AwAUI 0.2.26 的 scrollbar-width: thin
    private ScrollController? bodyScroll;
    private ScrollController? headerScroll;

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

        var body = strip.ElementChildren.FirstOrDefault(e => e.GetAttribute("data-slot") == "arc-table-body");
        if (body is null) return false;
        // 表体保持视口宽度，只有行内容可以超宽，纵向滑块始终在可见区域右侧。
        SetMinimum(strip, "0px");
        // 表头和表体共用稳定的细滚动槽，按实际视口分配宽度，避免出现滚动条时重新分列。
        int width = (int)bounds.Width - Border - ThinGutter;
        if (width <= 0) return false;
        bool changed = FitColumns(columns, width);
        double required = 0;
        for (int i = 0; i < columns.Length; i++)
        {
            var cell = header.ElementChildren[i];
            bool flexible = cell.HasClass("flex-1") && cell.GetStyleOverride("width") is null;
            required += flexible ? columns[i].MinWidth ?? 0 : cell.BoundingRect.Width;
        }
        // 收窄列后及时去掉横向滚动槽，避免两个方向的 auto 溢出相互触发。
        string overflow = required > width ? "auto" : "hidden";
        if (body.GetStyleOverride("overflow-x") != overflow) body.SetStyleOverride("overflow-x", overflow);
        string? minimum = required > width ? $"{Math.Ceiling(required)}px" : null;
        foreach (var row in body.ElementChildren)
            SetMinimum(row, minimum);

        if (bodyScroll != body.ScrollController || headerScroll != header.ScrollController)
        {
            Detach();
            bodyScroll = body.ScrollController;
            headerScroll = header.ScrollController;
            bodyScroll.Scrolled += SyncHeader;
        }
        SyncHeader();
        int height = Math.Max(100, (int)(bounds.Height - header.BoundingRect.Height) - Border);
        if (height == BodyHeight) return changed;
        BodyHeight = height;
        return true;
    }

    public void Detach()
    {
        if (bodyScroll is not null) bodyScroll.Scrolled -= SyncHeader;
        bodyScroll = headerScroll = null;
    }

    private void SyncHeader(ScrollEvent? _ = null)
    {
        if (bodyScroll is not null && headerScroll is not null && headerScroll.OffsetX != bodyScroll.OffsetX)
            headerScroll.JumpTo(bodyScroll.OffsetX, 0);
    }

    private static void SetMinimum(Element element, string? value)
    {
        if (element.GetStyleOverride("min-width") != value)
            element.SetStyleOverride("min-width", value);
    }

    private static Element? FindHeader(Element parent)
    {
        if (parent.GetAttribute("data-slot") == "arc-table-header") return parent;
        foreach (var child in parent.ElementChildren)
            if (FindHeader(child) is { } header) return header;
        return null;
    }
}
