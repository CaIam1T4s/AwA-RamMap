using System.Globalization;

namespace AwA.RamMap;

internal enum MemoryUnit { MiB, GiB }

internal static class MemoryUnits
{
    public static string Label(MemoryUnit unit) => unit == MemoryUnit.GiB ? "GiB" : "MiB";
    public static double Divisor(MemoryUnit unit) => unit == MemoryUnit.GiB ? 1_073_741_824d : 1_048_576d;

    public static string Bytes(long bytes, MemoryUnit unit) =>
        (bytes / Divisor(unit)).ToString("N2", CultureInfo.CurrentCulture);

    public static string Pages(int? pages, MemoryUnit unit) => PageCapacity(pages, 4096, unit);

    // 累计重新分配页数可能超过实际页数，不能先在 long 中乘页大小。
    public static string PageCapacity(decimal? pages, long pageSize, MemoryUnit unit) => pages is decimal count
        ? PreciseBytes(count * pageSize, unit) : "—";

    public static string PreciseBytes(decimal bytes, MemoryUnit unit) =>
        (bytes / (decimal)Divisor(unit)).ToString("#,##0.00####", CultureInfo.CurrentCulture);
}
