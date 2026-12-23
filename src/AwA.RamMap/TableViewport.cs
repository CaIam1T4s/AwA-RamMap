using AwA.Arc;
using AwAUI.UI;

namespace AwA.RamMap;

// 协调 Arc Table 的初始列宽和滚动视口，拖动、排序和行重排仍由控件处理。
internal sealed class TableViewport(UserSettings settings)
{
    private const int Border = 2;
    private IDisposable? scrollBinding;
    private Element? boundHeader;
    private Element? boundBody;

    public Ref<Element> Container { get; } = new();
    public int BodyHeight { get; private set; } = 300;

    private int availableWidth;
    private TableColumn[]? source;
    private TableColumn[]? sized;

    public TableColumn[] ColumnsFor(TableColumn[] columns, string page)
    {
        var visible = settings.VisibleColumns(page, columns);
        return source == visible && sourcePage == page ? sized! : WithSavedWidths(visible, page);
    }

    private TableColumn[] WithSavedWidths(TableColumn[] columns, string page)
    {
        // 旧设置还保存了自动撑开的末列宽度。以它为下限，仍允许末列填满更宽的窗口。
        return [.. columns.Select((column, i) => settings.ColumnWidth(page, column.Key) is not int width
            ? column : i == columns.Length - 1
                ? column with { MinWidth = Math.Max(width, column.MinWidth ?? 0) }
                : column with { Width = $"{width}px" })];
    }

    public void CaptureWidths(string page)
    {
        if (Container.Current is not { } container || FindHeader(container) is not { } header) return;
        var columns = source;
        if (columns is null || page != sourcePage || sized is null) return;
        int offset = SelectionColumns(header);
        if (header.ElementChildren.Count != columns.Length + offset) return;
        for (int i = 0; i < columns.Length; i++)
        {
            var cell = header.ElementChildren[i + offset];
            if (cell.HasClass("flex-1") || cell.BoundingRect.Width <= 0) continue;
            int width = (int)Math.Round(cell.BoundingRect.Width);
            if (sized[i].Width != $"{width}px") settings.SetColumnWidth(page, columns[i].Key, width);
        }
    }

    // 按窗口宽度分配各列，末列吸收余量。避免拖动中间列时前面的 flex 列一起伸缩，
    // 导致分隔线偏离指针。Arc 会优先使用用户拖过的宽度，不会被这里的初始值覆盖。
    private string sourcePage = "";
    private bool FitColumns(TableColumn[] columns, int width, string page)
    {
        if (source == columns && sourcePage == page && availableWidth == width) return false;
        source = columns;
        sourcePage = page;
        availableWidth = width;
        sized = WithSavedWidths(columns, page);
        int extra = Math.Max(0, width - (int)columns.Sum(c => settings.ColumnWidth(page, c.Key) ?? c.MinWidth ?? 0));
        int flexible = sized.Count(c => c.Width is null);
        for (int i = 0; i < columns.Length - 1; i++)
        {
            if (settings.ColumnWidth(sourcePage, columns[i].Key) is not null) continue;
            int initial = (int)(columns[i].MinWidth ?? 0) + extra / flexible;
            sized[i] = columns[i] with { Width = $"{initial}px" };
        }
        return true;
    }

    // Arc 多选时在数据列前插入一个固定宽度的全选框。
    private static int SelectionColumns(Element header) =>
        header.ElementChildren.FirstOrDefault()?.ElementChildren.FirstOrDefault()?.GetAttribute("data-slot") == "arc-table-select-all" ? 1 : 0;

    public bool Measure(TableColumn[] columns, string page)
    {
        if (Container.Current is not { } container || FindHeader(container) is not { } header ||
            header.Parent is not { } strip) return false;

        int offset = SelectionColumns(header);
        if (header.ElementChildren.Count != columns.Length + offset) return false;

        var bounds = container.BoundingRect;
        if (bounds.Width <= Border || bounds.Height <= Border) return false;

        var body = strip.ElementChildren.FirstOrDefault(e => e.GetAttribute("data-slot") == "arc-table-body");
        if (body is null) return false;
        int width = (int)bounds.Width - Border;
        double required = offset == 1 ? header.ElementChildren[0].BoundingRect.Width : 0;
        bool changed = FitColumns(columns, width - (int)required, page);
        for (int i = 0; i < columns.Length; i++)
        {
            var cell = header.ElementChildren[i + offset];
            bool flexible = cell.HasClass("flex-1") && cell.GetStyleOverride("width") is null;
            required += flexible ? sized![i].MinWidth ?? 0 : cell.BoundingRect.Width;
        }
        // 只让行超宽，让表体自身的纵向滚动条停在可见区域右侧。
        SetMinimum(strip, "0px");
        string? minimum = required > width ? $"{Math.Ceiling(required)}px" : null;
        foreach (var row in body.ElementChildren) SetMinimum(row, minimum);
        BindScroll(header, body);
        int height = Math.Max(1, (int)(bounds.Height - header.BoundingRect.Height) - Border);
        if (height == BodyHeight) return changed;
        BodyHeight = height;
        return true;
    }

    private void BindScroll(Element header, Element body)
    {
        if (boundHeader == header && boundBody == body) return;
        Detach();
        boundHeader = header;
        boundBody = body;
        // Scrolled 在帧末才派发，改用 AwAUI 的响应式偏移，在绘制前跟随同一帧的滚动。
        scrollBinding = Reactive.Effect(() =>
        {
            double x = body.ScrollController.ReactiveOffsetX;
            if (header.ScrollController.OffsetX != x) header.ScrollController.JumpTo(x, 0);
        });
    }

    public void Detach()
    {
        scrollBinding?.Dispose();
        scrollBinding = null;
        boundHeader = boundBody = null;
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
