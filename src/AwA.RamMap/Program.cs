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
            window.Styles.Add(MainView.TableStyles);
            window.Content = new MainView(window);
            desktop.MainWindow = window;
        }
    }
}
