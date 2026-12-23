using System;
using System.Globalization;
using System.Numerics;

namespace GnuCashUtils.Prices;

/// <summary>
/// Conversions between decimals / dates and the representations GnuCash uses in the prices table.
/// </summary>
public static class PriceFraction
{
    private const long MaxDenominator = 1_000_000_000;

    /// <summary>
    /// Converts a decimal to a reduced num/denom pair, e.g. 4.96 → (124, 25).
    /// </summary>
    public static (long Num, long Denom) FromDecimal(decimal value)
    {
        long denom = 1;
        while (decimal.Truncate(value * denom) != value * denom && denom < MaxDenominator)
            denom *= 10;

        var num = (long)decimal.Round(value * denom);
        var gcd = (long)BigInteger.GreatestCommonDivisor(num, denom);
        return gcd > 1 ? (num / gcd, denom / gcd) : (num, denom);
    }

    public static decimal ToDecimal(long num, long denom) => denom == 0 ? 0 : num / (decimal)denom;

    /// <summary>
    /// GnuCash stores date-only values at 10:59:00 UTC ("neutral time") so they land on the same
    /// calendar day in nearly every timezone.
    /// </summary>
    public static string ToGnuCashDate(DateOnly date) =>
        date.ToDateTime(new TimeOnly(10, 59, 0)).ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);

    /// <summary>
    /// Parses a GnuCash UTC timestamp into the local calendar date.
    /// </summary>
    public static DateOnly FromGnuCashDate(string value)
    {
        var utc = DateTime.SpecifyKind(
            DateTime.ParseExact(value, "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture), DateTimeKind.Utc);
        return DateOnly.FromDateTime(utc.ToLocalTime());
    }

    /// <summary>
    /// The UTC timestamp range [start, end) covering a local calendar day, formatted for comparison
    /// against GnuCash's text date column.
    /// </summary>
    public static (string Start, string End) LocalDayRange(DateOnly date)
    {
        var start = date.ToDateTime(TimeOnly.MinValue, DateTimeKind.Local).ToUniversalTime();
        var end = date.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Local).ToUniversalTime();
        return (start.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
            end.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture));
    }
}
