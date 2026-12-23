namespace AwA.RamMap;

internal readonly record struct SnapshotCommand(string? OpenPath = null, string? SavePath = null,
    string? ExportSourcePath = null, string? ExportPath = null, MemoryCommand? Cleanup = null)
{
    public static bool TryParse(string[] args, out SnapshotCommand command)
    {
        command = default;
        if (args.Length == 0) return true;
        if (args is [var cleanup] && CleanupCommand(cleanup) is { } memory)
        {
            command = new(Cleanup: memory);
            return true;
        }
        if (args is [var destination] && IsPath(destination, ".rmp"))
        {
            // RAMMap accepts an output filename as the first positional argument.
            command = new(ExportPath: destination);
            return true;
        }
        if (args is ["--export-rmp", var input, var output] &&
            IsPath(input, "." + SnapshotFile.Extension) && IsPath(output, ".rmp") &&
            !SamePath(input, output))
        {
            command = new(ExportSourcePath: input, ExportPath: output);
            return true;
        }
        if (args is not [var option, var path] || string.IsNullOrWhiteSpace(path)) return false;
        string extension;
        try { extension = Path.GetExtension(path); }
        catch (Exception ex) when (ex is ArgumentException or IOException or NotSupportedException or System.Security.SecurityException) { return false; }
        if (!IsPath(path, extension)) return false;
        switch (option)
        {
            case "-o":
            case "--open":
                if (extension.Equals("." + SnapshotFile.Extension, StringComparison.OrdinalIgnoreCase) ||
                    extension.Equals(".rmp", StringComparison.OrdinalIgnoreCase))
                {
                    command = new(OpenPath: path);
                    return true;
                }
                return false;
            case "--save" when extension.Equals("." + SnapshotFile.Extension, StringComparison.OrdinalIgnoreCase):
                command = new(SavePath: path);
                return true;
            case "--save-rmp" when extension.Equals(".rmp", StringComparison.OrdinalIgnoreCase):
                command = new(ExportPath: path);
                return true;
            default:
                return false;
        }
    }

    private static bool IsPath(string? path, string extension)
    {
        if (string.IsNullOrWhiteSpace(path) || string.IsNullOrEmpty(extension)) return false;
        try { return Path.GetFullPath(path).Length <= 32767 && Path.GetExtension(path).Equals(extension, StringComparison.OrdinalIgnoreCase); }
        catch (Exception ex) when (ex is ArgumentException or IOException or NotSupportedException or System.Security.SecurityException) { return false; }
    }

    private static bool SamePath(string first, string second)
    {
        try { return string.Equals(Path.GetFullPath(first).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
            Path.GetFullPath(second).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar), StringComparison.OrdinalIgnoreCase); }
        catch (Exception ex) when (ex is ArgumentException or IOException or NotSupportedException or System.Security.SecurityException) { return true; }
    }

    private static MemoryCommand? CleanupCommand(string option) => option switch
    {
        "-Ew" => MemoryCommand.EmptyWorkingSets,
        "-Es" => MemoryCommand.EmptySystemWorkingSet,
        "-Em" => MemoryCommand.FlushModified,
        "-Et" => MemoryCommand.PurgeStandby,
        "-E0" => MemoryCommand.PurgeLowPriority,
        _ => null
    };

    // 不创建窗口，调用方可等待进程退出并检查结果。目标存在时不覆盖。
    public static int Save(string path)
    {
        try
        {
            if (File.Exists(path)) throw new IOException("目标快照已存在。");
            var data = MemorySnapshot.Capture(includeFiles: true);
            if (Path.GetExtension(path).Equals(".rmp", StringComparison.OrdinalIgnoreCase))
            {
                RamMapExport.Save(path, data, overwrite: false);
                Console.WriteLine($"已保存 RMP 快照：{path}");
                return data.PageError is null ? 0 : 3;
            }
            SnapshotFile.Save(path, data, overwrite: false);
            if (data.PageError is null)
            {
                Console.WriteLine($"已保存快照：{path}");
                return 0;
            }
            Console.Error.WriteLine($"快照已保存，但未采集物理页：{data.PageError}");
            return 3;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"保存快照失败：{ex.Message}");
            return 1;
        }
    }

    public static int RunCleanup(MemoryCommand command)
    {
        Console.Error.Write($"将执行 {command}，这会改变整台计算机的内存状态。输入 YES 确认：");
        if (!string.Equals(Console.ReadLine(), "YES", StringComparison.Ordinal)) return 4;
        try { MemoryCleanup.Execute(command); Console.WriteLine($"已执行清理：{command}"); return 0; }
        catch (Exception ex) { Console.Error.WriteLine($"清理失败：{ex.Message}"); return 1; }
    }

    public static int Export(string sourcePath, string destination)
    {
        try
        {
            if (!IsPath(sourcePath, "." + SnapshotFile.Extension) || !IsPath(destination, ".rmp") || SamePath(sourcePath, destination))
                throw new ArgumentException("输入必须是 .awaram，输出必须是不同路径的 .rmp 文件。");
            if (File.Exists(destination)) throw new IOException("目标快照已存在。");
            RamMapExport.Save(destination, SnapshotFile.Open(sourcePath), overwrite: false);
            Console.WriteLine($"已导出 RMP：{destination}");
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"导出 RMP 失败：{ex.Message}");
            return 1;
        }
    }
}
