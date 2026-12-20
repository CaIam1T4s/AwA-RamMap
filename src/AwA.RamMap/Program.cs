using AwA.Arc;
using AwA.Arc.Themes.Corners;
using AwAUI;
using AwAUI.Desktop;
using AwAUI.Platform;
using AwAUI.UI;
#if DEBUG
using AwAUI.DevTools;
#endif

namespace AwA.RamMap;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args) => AwAppBuilder.Create()
        .UsePlatformDetect()
        .UseSoftwareRenderer()
        .UseDefaultTextEngine()
#if DEBUG
        .ConfigureHost((host, context) =>
        {
            var panel = DevToolsPanel.Attach(host, context.Platform, context.Renderer, context.TextEngine);
            if (args.Contains("--devtools"))
                panel.Open();
        })
#endif
        .Run<RamMapApplication>(args);
}

public sealed class RamMapApplication : Application
{
    public override void Initialize()
    {
        ArcControls.Register();
        ArcTheme.Register();
        ArcTheme.Apply(theme => theme.Light().Compact().Accent("#2166b1")
            .HalfCorners()
            .Motion(ArcMotionLevel.Reduced));
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (Lifetime is DesktopApplicationLifetime desktop)
        {
            var window = new Window(new WindowOptions
            {
                Title = "AwA-RamMap",
                Decorations = WindowDecorations.None,
                Size = new Size(1120, 796)
            })
            {
                MinWidth = 560,
                MinHeight = 520
            };
            // Arc 0.1.17 的空手柄需要显式命中高度和可辨识的悬停色。
            window.Styles.Add(AwAUI.Css.StyleSheet.Parse("""
                [data-slot="arc-table-resize-handle"] {
                    min-height: 32px; width: 8px; margin-left: 0; margin-right: -1px;
                }
                [data-slot="arc-table-header"] [data-slot="arc-table-resize-handle"]:hover {
                    background-color: var(--arc-accent) !important;
                }
                [data-slot="arc-table-scroller"] { overflow: hidden; }
                [data-slot="arc-table-header"], [data-slot="arc-table-body"] {
                    scrollbar-width: thin;
                    scrollbar-gutter: stable;
                    scrollbar-color: var(--arc-text-muted) transparent;
                }
                [data-slot="arc-table-header"] { overflow: hidden; }
                [data-slot="arc-table-body"] { overflow-x: auto; }
                [data-slot="arc-title-bar"] { height: 37px; }
                [data-caption-style="windows"] > button { height: var(--arc-control-sm); }
                """));
            window.Content = new MainView(window);
            desktop.MainWindow = window;
        }
    }
}
