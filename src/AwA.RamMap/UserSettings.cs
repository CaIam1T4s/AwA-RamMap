using Microsoft.Win32;
using AwA.Arc;
using AwAUI;
using AwAUI.Platform;
using AwAUI.Desktop;
using AwAUI.UI;

namespace AwA.RamMap;

internal sealed class UserSettings
{
    private const string RegistryPath = @"HKEY_CURRENT_USER\Software\AwA-RamMap";
    private const string ColumnsValue = "ColumnWidthsV1";
    private const string SortsValue = "TableSortsV1";
    private const string HiddenColumnsValue = "HiddenColumnsV1";
    public int WindowWidth { get; private set; } = 1120;
    public int WindowHeight { get; private set; } = 796;
    public Size WindowSize => new(WindowWidth, WindowHeight);
    public Point? WindowPosition { get; private set; }
    public MemoryUnit Unit { get; set; } = MemoryUnit.MiB;
    public string? PageName { get; set; }
    public PageSort? PhysicalSort { get; set; }
    private readonly Dictionary<string, int> columnWidths = new(StringComparer.Ordinal);
    private readonly Dictionary<string, (string Key, bool Descending)> tableSorts = new(StringComparer.Ordinal);
    private readonly Dictionary<string, HashSet<string>> hiddenColumns = new(StringComparer.Ordinal);
    private readonly Dictionary<string, TableColumn[]> visibleColumnCache = new(StringComparer.Ordinal);

    public static UserSettings Load()
    {
        var result = new UserSettings();
#if !UI_REGRESSION
        try
        {
            result.WindowWidth = Clamp(Convert.ToInt32(Registry.GetValue(RegistryPath, "WindowWidth", result.WindowWidth)));
            result.WindowHeight = Clamp(Convert.ToInt32(Registry.GetValue(RegistryPath, "WindowHeight", result.WindowHeight)));
            if (Registry.GetValue(RegistryPath, "WindowX", null) is int x &&
                Registry.GetValue(RegistryPath, "WindowY", null) is int y && x is >= -32768 and <= 32767 && y is >= -32768 and <= 32767)
                result.WindowPosition = new Point(x, y);
            result.Unit = Registry.GetValue(RegistryPath, "MemoryUnit", 0) is int unit && unit == 1 ? MemoryUnit.GiB : MemoryUnit.MiB;
            result.PageName = Registry.GetValue(RegistryPath, "PageName", null) as string;
            if (Registry.GetValue(RegistryPath, "PhysicalSort", null) is string sort)
            {
                var parts = sort.Split(':');
                if (parts.Length == 2 && Enum.TryParse(parts[0], out PageField field) && bool.TryParse(parts[1], out bool descending))
                    result.PhysicalSort = new(field, descending);
            }
            if (Registry.GetValue(RegistryPath, ColumnsValue, null) is string[] values)
                foreach (string value in values)
                {
                    var parts = value.Split('=', 2);
                    if (parts.Length == 2 && int.TryParse(parts[1], out int width)) result.columnWidths[parts[0]] = ClampColumn(width);
                }
            if (Registry.GetValue(RegistryPath, SortsValue, null) is string[] sorts)
                foreach (string entry in sorts)
                {
                    var parts = entry.Split('=', 2);
                    var key = parts[0].Split('\u001f', 2);
                    if (parts.Length == 2 && key.Length == 2 && bool.TryParse(parts[1], out bool descending))
                        result.tableSorts[key[0]] = (key[1], descending);
                }
            if (Registry.GetValue(RegistryPath, HiddenColumnsValue, null) is string[] hidden)
                foreach (string entry in hidden)
                {
                    var key = entry.Split('\u001f', 2);
                    if (key.Length == 2)
                    {
                        if (!result.hiddenColumns.TryGetValue(key[0], out var columns)) result.hiddenColumns[key[0]] = columns = new(StringComparer.Ordinal);
                        columns.Add(key[1]);
                    }
                }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException or FormatException or InvalidCastException or ArgumentException) { }
#endif
        return result;
    }

    public int? ColumnWidth(string page, string key) => columnWidths.TryGetValue(Key(page, key), out int width) ? width : null;

    public TableColumn[] VisibleColumns(string page, TableColumn[] columns)
    {
        if (!hiddenColumns.TryGetValue(page, out var hidden) || hidden.Count == 0) return columns;
        if (visibleColumnCache.TryGetValue(page, out var cached)) return cached;
        var visible = FilterColumns(columns, hidden);
        if (visible.Length == 0) return columns;
        return visibleColumnCache[page] = visible;
    }

    // 捕获隐藏列集合的闭包只在缓存未命中时创建，不进入每次布局测量。
    private static TableColumn[] FilterColumns(TableColumn[] columns, HashSet<string> hidden) =>
        Array.FindAll(columns, column => !hidden.Contains(column.Key));

    public bool IsColumnVisible(string page, string key) =>
        !hiddenColumns.TryGetValue(page, out var hidden) || !hidden.Contains(key);

    public int VisibleColumnCount(string page, TableColumn[] columns) => VisibleColumns(page, columns).Length;

    public void SetColumnVisible(string page, string key, bool visible)
    {
        if (visible)
        {
            if (hiddenColumns.TryGetValue(page, out var hidden))
            {
                hidden.Remove(key);
                if (hidden.Count == 0) hiddenColumns.Remove(page);
            }
        }
        else
        {
            if (!hiddenColumns.TryGetValue(page, out var hidden)) hiddenColumns[page] = hidden = new(StringComparer.Ordinal);
            hidden.Add(key);
        }
        visibleColumnCache.Remove(page);
    }

    public (string Key, bool Descending)? TableSort(string page) =>
        tableSorts.TryGetValue(page, out var sort) ? sort : null;

    public void SetTableSort(string page, string? key, bool? descending)
    {
        if (key is null || descending is null) tableSorts.Remove(page);
        else tableSorts[page] = (key, descending.Value);
    }

    public void SetColumnWidth(string page, string key, double width)
    {
        int rounded = ClampColumn((int)Math.Round(width));
        columnWidths[Key(page, key)] = rounded;
    }

    public void RestorePosition(Window window)
    {
        if (WindowPosition is not { } position || window.Screens is not { } screens || screens.All.Count == 0) return;
        double width = window.ClientSize.Width, height = window.ClientSize.Height;
        bool visible = screens.All.Any(screen =>
        {
            var area = screen.WorkingArea;
            return Math.Min(area.Right, position.X + width) - Math.Max(area.Left, position.X) >= 64 &&
                Math.Min(area.Bottom, position.Y + height) - Math.Max(area.Top, position.Y) >= 48;
        });
        if (visible) return;
        var work = screens.Primary.WorkingArea;
        double xMin = work.Left - Math.Max(0, width - 64), xMax = work.Right - 64;
        double yMin = work.Top - Math.Max(0, height - 48), yMax = work.Bottom - 48;
        if (xMin <= xMax && yMin <= yMax)
            window.Position = new Point((float)Math.Clamp(position.X, xMin, xMax), (float)Math.Clamp(position.Y, yMin, yMax));
        else
            window.Position = new Point(work.Left, work.Top);
    }

    public void Save(Window window, string pageName)
    {
#if !UI_REGRESSION
        try
        {
            PageName = pageName;
            if (!window.IsMaximized && window.ClientSize.Width >= 560 && window.ClientSize.Height >= 520)
            {
                WindowWidth = Clamp((int)Math.Round(window.ClientSize.Width));
                WindowHeight = Clamp((int)Math.Round(window.ClientSize.Height));
                Registry.SetValue(RegistryPath, "WindowWidth", WindowWidth);
                Registry.SetValue(RegistryPath, "WindowHeight", WindowHeight);
                WindowPosition = window.Position;
                Registry.SetValue(RegistryPath, "WindowX", Math.Clamp((int)Math.Round(WindowPosition.Value.X), -32768, 32767));
                Registry.SetValue(RegistryPath, "WindowY", Math.Clamp((int)Math.Round(WindowPosition.Value.Y), -32768, 32767));
            }
            Registry.SetValue(RegistryPath, "PageName", pageName);
            Registry.SetValue(RegistryPath, "MemoryUnit", Unit == MemoryUnit.GiB ? 1 : 0);
            Registry.SetValue(RegistryPath, "PhysicalSort", PhysicalSort is { } sort ? $"{sort.Field}:{sort.Descending}" : "");
            Registry.SetValue(RegistryPath, ColumnsValue, columnWidths.Select(pair => $"{pair.Key}={pair.Value}").ToArray());
            Registry.SetValue(RegistryPath, SortsValue, tableSorts.Select(pair => $"{pair.Key}\u001f{pair.Value.Key}={pair.Value.Descending}").ToArray());
            Registry.SetValue(RegistryPath, HiddenColumnsValue, hiddenColumns.SelectMany(pair => pair.Value.Select(key => $"{pair.Key}\u001f{key}" )).ToArray());
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException or ArgumentException) { }
#endif
    }

    private static string Key(string page, string key) => page + "\u001f" + key;
    private static int Clamp(int value) => Math.Clamp(value, 560, 4096);
    private static int ClampColumn(int value) => Math.Clamp(value, 40, 4096);
}
