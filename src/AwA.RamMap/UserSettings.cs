using Microsoft.Win32;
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
    public int WindowWidth { get; private set; } = 1120;
    public int WindowHeight { get; private set; } = 796;
    public Size WindowSize => new(WindowWidth, WindowHeight);
    public string? PageName { get; set; }
    public PageSort? PhysicalSort { get; set; }
    private readonly Dictionary<string, int> columnWidths = new(StringComparer.Ordinal);
    private readonly Dictionary<string, (string Key, bool Descending)> tableSorts = new(StringComparer.Ordinal);

    public static UserSettings Load()
    {
        var result = new UserSettings();
        try
        {
            result.WindowWidth = Clamp(Convert.ToInt32(Registry.GetValue(RegistryPath, "WindowWidth", result.WindowWidth)));
            result.WindowHeight = Clamp(Convert.ToInt32(Registry.GetValue(RegistryPath, "WindowHeight", result.WindowHeight)));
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
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException or FormatException or InvalidCastException or ArgumentException) { }
        return result;
    }

    public int? ColumnWidth(string page, string key) => columnWidths.TryGetValue(Key(page, key), out int width) ? width : null;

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

    public void Save(Window window, string pageName)
    {
        try
        {
            PageName = pageName;
            if (!window.IsMaximized && window.ClientSize.Width >= 560 && window.ClientSize.Height >= 520)
            {
                WindowWidth = Clamp((int)Math.Round(window.ClientSize.Width));
                WindowHeight = Clamp((int)Math.Round(window.ClientSize.Height));
                Registry.SetValue(RegistryPath, "WindowWidth", WindowWidth);
                Registry.SetValue(RegistryPath, "WindowHeight", WindowHeight);
            }
            Registry.SetValue(RegistryPath, "PageName", pageName);
            Registry.SetValue(RegistryPath, "PhysicalSort", PhysicalSort is { } sort ? $"{sort.Field}:{sort.Descending}" : "");
            Registry.SetValue(RegistryPath, ColumnsValue, columnWidths.Select(pair => $"{pair.Key}={pair.Value}").ToArray());
            Registry.SetValue(RegistryPath, SortsValue, tableSorts.Select(pair => $"{pair.Key}\u001f{pair.Value.Key}={pair.Value.Descending}").ToArray());
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException or ArgumentException) { }
    }

    private static string Key(string page, string key) => page + "\u001f" + key;
    private static int Clamp(int value) => Math.Clamp(value, 560, 4096);
    private static int ClampColumn(int value) => Math.Clamp(value, 40, 4096);
}
