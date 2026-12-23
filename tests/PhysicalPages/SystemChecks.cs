using AwA.RamMap;
using System.Diagnostics;
using System.Security.Principal;
using System.Text.Json;

// 仅显式调用。报告只含环境、计数和失败阶段；不输出进程名、文件路径或内核地址。
internal static partial class SystemChecks
{
    private static int Run(string report, Action<Dictionary<string, object>, string> check)
    {
        using var identity = WindowsIdentity.GetCurrent();
        bool admin = new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
        var result = new Dictionary<string, object>
        {
            ["os"] = Environment.OSVersion.VersionString, ["administrator"] = admin,
            ["stage"] = "administrator", ["passed"] = false
        };
        var temp = Directory.CreateTempSubdirectory("awa-test-");
        try
        {
            Require(admin);
            check(result, temp.FullName);
            result["stage"] = "cleanup";
            result["passed"] = true;
        }
        catch (Exception ex)
        {
            result["error"] = ex.GetType().Name;
        }
        finally
        {
            try { temp.Delete(true); }
            catch (Exception ex) { result["cleanupError"] = ex.GetType().Name; result["passed"] = false; }
            string json = JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(report, json);
            Console.WriteLine(json);
        }
        return (bool)result["passed"] ? 0 : 1;
    }

    private static void Require(bool valid)
    {
        if (!valid) throw new InvalidDataException();
    }

    private static int Execute(string executable, params string[] args)
    {
        var info = new ProcessStartInfo(executable) { UseShellExecute = false };
        foreach (var arg in args) info.ArgumentList.Add(arg);
        using var process = Process.Start(info) ?? throw new InvalidOperationException();
        if (!process.WaitForExit(180_000))
        {
            process.Kill(true);
            process.WaitForExit();
            throw new TimeoutException();
        }
        return process.ExitCode;
    }

    internal static int Live(string exe, string report) => Run(report, (result, temp) =>
    {
        result["stage"] = "FileInfo";
        var driver = FileInfoStatus.Query();
        result["fileInfo"] = new { driver.Available, driver.ErrorCode, driver.ServiceInstalled, driver.ServiceDisabled };
        result["stage"] = "native-save";
        string path = Path.Combine(temp, "live.awaram");
        int code = Execute(exe, "--save", path);
        result["exitCode"] = code;
        Require(code is 0 or 3);
        result["stage"] = "snapshot";
        var snapshot = SnapshotFile.Open(path);
        result["processes"] = snapshot.Processes.Length;
        result["ranges"] = snapshot.Ranges.Length;
        result["physicalPages"] = snapshot.Memory.PhysicalTotal;
        result["workingSets"] = snapshot.WorkingSets?.ScannedProcesses ?? 0;
        result["residentFiles"] = snapshot.WorkingSets?.Files.Length ?? 0;
        result["listCounters"] = snapshot.Lists is not null;
        Require(snapshot.Processes.Length > 0 && snapshot.Memory.PhysicalTotal > 0 && snapshot.Memory.PageSize == 4096);
        result["stage"] = "physical-pages";
        Require(code == 0 && snapshot.PageMap is { HasDetails: true });
        var map = snapshot.PageMap!;
        map.Validate(snapshot);
        result["pool"] = new { records = map.PoolInfo is { } pool ? PoolTags.Parse(pool)?.RawRecordCount : null };
        result["namedFiles"] = map.FilePaths?.Count(p => p is not null) ?? 0;
        result["stage"] = "distribution";
        var (usage, _, standby, _) = map.CountByState(snapshot.Processes.Length);
        long[] states = Enumerable.Range(0, 8).Select(s => (long)usage[16, s]).ToArray();
        long[] cross = Enumerable.Range(0, 128).Select(i => (long)usage[i / 8, i % 8]).ToArray();
        long[] uses = cross.Chunk(8).Select(row => row.Sum()).ToArray();
        result["pages"] = map.Count;
        result["states"] = states;
        result["uses"] = uses;
        result["cross"] = cross;
        Require(map.Count > 0 && standby?.Sum() == states[2]);
        RamMapExport.ValidateCounts(map.Count, states, uses, cross);
        result["stage"] = "working-sets";
        Require(snapshot.WorkingSets is { ScannedProcesses: > 0 });
        result["stage"] = "native-export";
        string rmp = Path.Combine(temp, "live.rmp");
        Require(Execute(exe, "--export-rmp", path, rmp) == 0);
        var imported = SnapshotFile.Open(rmp);
        Require(imported.RmpPageUseCounts!.SequenceEqual(cross) && imported.PageMap!.Count == map.Count);
    });
}
