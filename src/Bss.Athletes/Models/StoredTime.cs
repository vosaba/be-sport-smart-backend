namespace Bss.Athletes.Models;

/// <summary>
/// Postgres keeps timestamps to the microsecond; .NET to 100 ns. Trimming before storing makes the answer to a
/// create equal what every later read returns.
/// </summary>
internal static class StoredTime
{
    public static DateTime Of(DateTime now) => new(now.Ticks - now.Ticks % 10, now.Kind);
}
