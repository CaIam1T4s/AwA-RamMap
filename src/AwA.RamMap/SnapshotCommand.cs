namespace AwA.RamMap;

internal readonly record struct SnapshotCommand(string? OpenPath = null, string? SavePath = null)
{
    public static bool TryParse(string[] args, out SnapshotCommand command)
    {
        command = default;
        if (args.Length == 0) return true;
        if (args is not [var option, var path] || string.IsNullOrWhiteSpace(path)) return false;
        string extension = Path.GetExtension(path);
        if (!extension.Equals("." + SnapshotFile.Extension, StringComparison.OrdinalIgnoreCase) &&
            !(option is "-o" or "--open" && extension.Equals(".rmp", StringComparison.OrdinalIgnoreCase))) return false;
        switch (option)
        {
            case "-o":
            case "--open":
                command = new(OpenPath: path);
                return true;
            case "--save":
                command = new(SavePath: path);
                return true;
            default:
                return false;
        }
    }

    // 不创建窗口，调用方可等待进程退出并检查结果。目标存在时即使发生并发写入也不覆盖。
    public static int Save(string path)
    {
        try
        {
            if (File.Exists(path)) throw new IOException("目标快照已存在。");
            var data = MemorySnapshot.Capture(includeFiles: true);
            SnapshotFile.Save(path, data, overwrite: false);
            if (data.PageError is null) return 0;
            Console.Error.WriteLine($"快照已保存，但未采集物理页：{data.PageError}");
            return 3;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"保存快照失败：{ex.Message}");
            return 1;
        }
    }
}
