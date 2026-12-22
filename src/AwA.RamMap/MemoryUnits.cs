using System.Globalization;

namespace AwA.RamMap;

internal enum MemoryUnit { MiB, GiB }

internal static class MemoryUnits
{
    public static string Label(MemoryUnit unit) => unit == MemoryUnit.GiB ? "GiB" : "MiB";
    public static double Divisor(MemoryUnit unit) => unit == MemoryUnit.GiB ? 1_073_741_824d : 1_048_576d;

    public static string Bytes(long bytes, MemoryUnit unit) =>
        (bytes / Divisor(unit)).ToString("N2", CultureInfo.CurrentCulture);

    public static string Pages(int? pages, MemoryUnit unit) => pages is int count
        ? (count / (unit == MemoryUnit.GiB ? 262_144d : 256d)).ToString("#,##0.00####", CultureInfo.CurrentCulture)
        : "—";
}
