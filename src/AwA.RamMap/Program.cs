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
            // Arc 0.1.17 在当前布局下把空的拖动手柄测量为 8×0，仅补齐命中高度。
            window.Styles.Add(AwAUI.Css.StyleSheet.Parse("""
                [data-slot="arc-table-resize-handle"] { min-height: 28px; }
                [data-slot="arc-table-scroller"], [data-slot="arc-table-body"] {
                    scrollbar-color: var(--arc-text-muted) var(--arc-surface-muted);
                }
                [data-slot="arc-title-bar"] { height: 37px; }
                [data-caption-style="windows"] > button { height: var(--arc-control-sm); }
                """));
            window.Content = new MainView(window);
            desktop.MainWindow = window;
        }
    }
}
