using AwA.Arc;
using AwAUI;
using AwAUI.Desktop;
using AwAUI.Platform;
using AwAUI.UI;

namespace AwA.RamMap;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args) => AwAppBuilder.Create()
        .UsePlatformDetect()
        .UseGpuRenderer(false)
        .UseDefaultTextEngine()
        .Run<RamMapApplication>(args);
}

public sealed class RamMapApplication : Application
{
    public override void Initialize()
    {
        ArcControls.Register();
        ArcTheme.Register();
        ArcTheme.Apply(theme => theme.Light().Compact().Accent("#2166b1"));
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (Lifetime is DesktopApplicationLifetime desktop)
        {
            var window = new Window(new WindowOptions
            {
                Title = "AwA-RamMap",
                Size = new Size(1120, 760)
            })
            {
                MinWidth = 960,
                MinHeight = 540
            };
            window.Content = new MainView(window.Close);
            desktop.MainWindow = window;
        }
    }
}
