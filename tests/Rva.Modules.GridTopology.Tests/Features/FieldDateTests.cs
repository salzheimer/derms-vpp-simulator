using Rva.Modules.GridTopology.Features.ChangeAssetLifecycle;

namespace Rva.Modules.GridTopology.Tests.Features;

/// <summary>D18 and E-19: field dates are yyyy-MM-dd, and "today" is the date in the utility time zone.</summary>
public class FieldDateTests
{
    [Theory]
    [InlineData("2025-03-01", true)]
    [InlineData("2025-02-30", false)]
    [InlineData("01/03/2025", false)]
    [InlineData("2025-3-1", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void Only_yyyy_MM_dd_parses(string? value, bool parses) =>
        Assert.Equal(parses, FieldDate.TryParse(value, out _));

    [Theory]
    [InlineData("America/Los_Angeles", "2026-11-08T07:30:00Z", "2026-11-07")]   // 23:30 local; UTC is already the 8th
    [InlineData("America/Los_Angeles", "2026-11-07T08:05:00Z", "2026-11-07")]   // 00:05 local
    [InlineData("Pacific/Auckland", "2026-11-07T11:05:00Z", "2026-11-08")]      // 00:05 local; UTC is still the 7th
    public void Today_is_the_local_date_in_the_utility_time_zone(string zone, string utcNow, string today) =>
        Assert.Equal(DateOnly.Parse(today, System.Globalization.CultureInfo.InvariantCulture),
            FieldDate.Today(new Clock(DateTimeOffset.Parse(utcNow, System.Globalization.CultureInfo.InvariantCulture)),
                TimeZoneInfo.FindSystemTimeZoneById(zone)));

    private sealed class Clock(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }
}
