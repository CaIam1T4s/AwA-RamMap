using AwA.Arc;
using AwAUI.UI;
using Microsoft.Win32;
using Button = AwA.Arc.Button;
using Color = AwAUI.Color;

namespace AwA.RamMap;

internal sealed partial class MainView
{
    private const string ColorKey = @"HKEY_CURRENT_USER\Software\AwA-RamMap";
    private const string ColorValue = "DistributionColorsV1";
    private sealed record Palette(string[] States, string[] Uses, string[] Overview)
    {
        public Palette() : this([.. DefaultStateColors], [.. DefaultUseColors], ["#4784d4", "#65c3ac"]) { }
        public string[][] Groups => [States, Uses, Overview];
        public Palette Copy() => new([.. States], [.. Uses], [.. Overview]);

        public static Palette Load()
        {
            try
            {
                var result = new Palette();
                if (Registry.GetValue(ColorKey, ColorValue, null) is string[] values &&
                    (values.Length == result.Groups.Sum(group => group.Length) || values.Length == 27) &&
                    values.All(s => s.Length == 7 && s[0] == '#' && s.AsSpan(1).IndexOfAnyExcept("0123456789abcdefABCDEF") < 0))
                {
                    int start = 0;
                    foreach (var group in result.Groups)
                    {
                        // 旧配置在概览色之前额外保存了“未分配”色。
                        if (group == result.Overview) start = values.Length - group.Length;
                        Array.Copy(values, start, group, 0, group.Length);
                        start += group.Length;
                    }
                }
                return result;
            }
            catch (Exception e) when (IsSettingsError(e)) { return new Palette(); }
        }
    }

    private Palette palette = Palette.Load();
    private Palette? colorDraft;
    private int colorGroup;
    private int colorIndex = 6;
    private static readonly string[][] ColorNames = [PhysicalPages.States, PhysicalPages.Uses, ["已用", "可用（无列表）"]];
    private static readonly SelectOption[] ColorGroups = [new("0", "页面状态"), new("1", "页面用途"), new("2", "常规指标")];

    private static bool IsSettingsError(Exception e) => e is IOException or UnauthorizedAccessException or System.Security.SecurityException;

    private void EditColors()
    {
        colorDraft = palette.Copy();
        Invalidate();
    }

    private void CloseColors()
    {
        colorDraft = null;
        Invalidate();
    }

    private void SaveColors()
    {
        if (colorDraft is null) return;
        try
        {
            Registry.SetValue(ColorKey, ColorValue, colorDraft.Groups.SelectMany(group => group).ToArray());
            palette = colorDraft;
            notifications.Show("已保存分布图颜色", tone: ToastTone.Success);
        }
        catch (Exception e) when (IsSettingsError(e))
        {
            notifications.Show($"无法保存分布图颜色：{e.Message}", tone: ToastTone.Danger, durationMs: 0);
        }
        CloseColors();
    }

    private Node ColorDialog()
    {
        if (colorDraft is null) return new Dialog { Open = false };
        var colors = colorDraft.Groups[colorGroup];
        int index = colorIndex;
        int rgb = Convert.ToInt32(colors[index][1..], 16);
        static int channel(float value) => Math.Clamp((int)Math.Round(value * 255), 0, 255);
        return new Dialog
        {
            Open = true, OpenChanged = open => { if (!open) CloseColors(); },
            Children = [new DialogContent
            {
                CloseLabel = "关闭",
                Rest = new AttributeDictionary { ["style"] = "max-width:528px;" },
                Children = [new Div
                {
                    Style = "display:flex;align-items:center;gap:12px;",
                    Children = [
                        new ColorPicker
                        {
                            Key = $"{colorGroup}:{index}", ShowAlpha = false, ShowContrast = false,
                            ShowOklchInfo = false, ShowCopyButton = false, InvalidColorText = "请输入有效颜色",
                            Color = new Color((rgb >> 16) / 255f, ((rgb >> 8) & 255) / 255f, (rgb & 255) / 255f, 1f),
                            ColorChanged = c =>
                            {
                                colors[index] = $"#{channel(c.R):X2}{channel(c.G):X2}{channel(c.B):X2}";
                                Invalidate();
                            }
                        },
                        new Div
                        {
                            Style = "display:flex;flex:1;min-width:0;flex-direction:column;gap:10px;",
                            Children = [
                                new DialogTitle { Children = ["分布图颜色"] },
                                new Select
                                {
                                    Size = ControlSize.Small, Options = ColorGroups, Value = colorGroup.ToString(),
                                    ValueChanged = s => { colorGroup = int.Parse(s); colorIndex = 0; Invalidate(); }
                                },
                                new Select
                                {
                                    Size = ControlSize.Small, Value = index.ToString(),
                                    Options = [.. ColorNames[colorGroup].Select((name, i) => new SelectOption(i.ToString(), name))],
                                    ValueChanged = s => { colorIndex = int.Parse(s); Invalidate(); }
                                },
                                new Button { Variant = ButtonVariant.Secondary, Size = ControlSize.Small, Children = ["全部恢复默认"],
                                    OnClick = _ => { colorDraft = new Palette(); Invalidate(); } },
                                new Button { Size = ControlSize.Small, Children = ["保存"], OnClick = _ => SaveColors() },
                                new Button { Variant = ButtonVariant.Ghost, Size = ControlSize.Small, Children = ["取消"], OnClick = _ => CloseColors() }
                            ]
                        }
                    ]
                }]
            }]
        };
    }
}
