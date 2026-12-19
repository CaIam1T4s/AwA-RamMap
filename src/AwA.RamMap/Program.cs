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
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (Lifetime is DesktopApplicationLifetime desktop)
        {
            desktop.MainWindow = new Window(new WindowOptions
            {
                Title = "AwA-RamMap",
                Size = new Size(800, 520)
            })
            {
                Content = new MainView()
            };
        }
    }
}

internal sealed class MainView : Component
{
    protected override void OnMount() => ArcTheme.Attach(Root!);

    protected override Node Build() => new Card
    {
        Class = "m-6",
        Children = [
            new CardHeader
            {
                Children = [
                    new CardTitle { Children = ["内存概览"] },
                    new CardDescription { Children = ["尚未接入 Windows 内存数据。"] }
                ]
            },
            new CardContent { Children = [new Badge { Children = ["未采集"] }] }
        ]
    };
}
