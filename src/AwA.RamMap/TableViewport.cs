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
    private int[] measuredWidths = [];
    private int minimumWidth;
    private string? minimumStyle;

    public TableColumn[] ColumnsFor(TableColumn[] columns, string page)
    {
        var visible = settings.VisibleColumns(page, columns);
        return source == visible && sourcePage == page ? sized! : WithSavedWidths(visible, page);
    }

    private TableColumn[] WithSavedWidths(TableColumn[] columns, string page)
    {
        // 旧设置还保存了自动撑开的末列宽度。以它为下限，仍允许末列填满更宽的窗口。
        return [.. columns.Select((column, i) => WithSavedWidth(column, settings.ColumnWidth(page, column.Key), i == columns.Length - 1))];
    }

    private static TableColumn WithSavedWidth(TableColumn column, int? saved, bool last) =>
        saved is not int width ? column : last
            ? column with { MinWidth = Math.Max(width, column.MinWidth ?? 0) }
            : column with { Width = $"{width}px" };

    public void CaptureWidths(string page)
    {
        if (Container.Current is not { } container || FindHeader(container) is not { } header) return;
        CaptureWidths(page, header, SelectionColumns(header));
    }

    private void CaptureWidths(string page, Element header, int offset)
    {
        var columns = source;
        if (columns is null || page != sourcePage || header.ElementChildren.Count != columns.Length + offset) return;
        for (int i = 0; i < columns.Length; i++)
        {
            var cell = header.ElementChildren[i + offset];
            if (cell.HasClass("flex-1") || cell.BoundingRect.Width <= 0) continue;
            int width = (int)Math.Round(cell.BoundingRect.Width);
            if (measuredWidths[i] == width) continue;
            measuredWidths[i] = width;
            settings.SetColumnWidth(page, columns[i].Key, width);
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
        if (measuredWidths.Length != columns.Length) measuredWidths = new int[columns.Length];
        sized = new TableColumn[columns.Length];
        int extra = width, flexible = 0;
        for (int i = 0; i < columns.Length; i++)
        {
            var column = columns[i];
            int? saved = settings.ColumnWidth(page, column.Key);
            extra -= saved ?? (int)(column.MinWidth ?? 0);
            measuredWidths[i] = saved ?? 0;
            sized[i] = WithSavedWidth(column, saved, i == columns.Length - 1);
            if (sized[i].Width is null) flexible++;
        }
        extra = Math.Max(0, extra);
        for (int i = 0; i < columns.Length - 1; i++)
        {
            if (measuredWidths[i] != 0) continue;
            int initial = (int)(columns[i].MinWidth ?? 0) + extra / flexible;
            measuredWidths[i] = initial;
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
        CaptureWidths(page, header, offset);
        if (header.ElementChildren.Count != columns.Length + offset) return false;

        var bounds = container.BoundingRect;
        if (bounds.Width <= Border || bounds.Height <= Border) return false;

        Element? body = null;
        for (int i = 0; i < strip.ElementChildren.Count; i++)
            if (strip.ElementChildren[i].GetAttribute("data-slot") == "arc-table-body") { body = strip.ElementChildren[i]; break; }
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
        int minimum = required > width ? (int)Math.Ceiling(required) : 0;
        if (minimum != minimumWidth)
        {
            minimumWidth = minimum;
            minimumStyle = minimum == 0 ? null : $"{minimum}px";
        }
        // 宽度不变时也要检查滚动后新增的虚拟行，但不重复构造样式字符串。
        for (int i = 0; i < body.ElementChildren.Count; i++) SetMinimum(body.ElementChildren[i], minimumStyle);
        if (boundHeader != header || boundBody != body) BindScroll(header, body);
        int height = Math.Max(1, (int)(bounds.Height - header.BoundingRect.Height) - Border);
        if (height == BodyHeight) return changed;
        BodyHeight = height;
        return true;
    }

    private void BindScroll(Element header, Element body)
    {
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
        for (int i = 0; i < parent.ElementChildren.Count; i++)
            if (FindHeader(parent.ElementChildren[i]) is { } header) return header;
        return null;
    }
}
