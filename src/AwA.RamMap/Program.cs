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
    internal static string? StartupSnapshot { get; private set; }

    [STAThread]
    private static int Main(string[] args)
    {
        var options = args;
#if DEBUG
        options = [.. args.Where(arg => arg != "--devtools")];
#endif
        if (!SnapshotCommand.TryParse(options, out var command))
        {
            Console.Error.WriteLine("用法：AwA.RamMap.exe [--open|-o <文件.awaram 或 文件.rmp> | --save [--save-rmp] <文件> | --export-rmp <文件.awaram> <文件.rmp> | -Ew|-Es|-Em|-Et|-E0]");
            return 2;
        }
        if (command.Cleanup is { } cleanup)
            return SnapshotCommand.RunCleanup(cleanup);
        if (command.ExportSourcePath is { } source && command.ExportPath is { } destination)
            return SnapshotCommand.Export(source, destination);
        if (command.ExportPath is { } exportPath) return SnapshotCommand.Save(exportPath);
        if (command.SavePath is { } path) return SnapshotCommand.Save(path);
        StartupSnapshot = command.OpenPath;
        return RunDesktop(args);
    }

    private static int RunDesktop(string[] args) => AwAppBuilder.Create()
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
            var settings = UserSettings.Load();
            var window = new Window(new WindowOptions
            {
                Title = "AwA-RamMap",
                Decorations = WindowDecorations.None,
                Size = settings.WindowSize,
                Position = settings.WindowPosition
            })
            {
                MinWidth = 560,
                MinHeight = 520
            };
            settings.RestorePosition(window);
            // Arc 0.1.17 的空手柄在当前布局下没有固有高度，保留原生宽度、圆角和交互。
            window.Styles.Add(AwAUI.Css.StyleSheet.Parse("""
                [data-slot="arc-table-resize-handle"] { min-height: var(--arc-control-sm); }
                [data-slot="arc-table-scroller"], [data-slot="arc-table-header"] { overflow: hidden; }
                [data-slot="arc-table-body"] { overflow-x: auto; }
                [data-slot="arc-title-bar"] { height: 37px; }
                [data-caption-style="windows"] > button { height: var(--arc-control-sm); }
                """));
            window.Content = new MainView(window, Program.StartupSnapshot);
            desktop.MainWindow = window;
        }
    }
}
