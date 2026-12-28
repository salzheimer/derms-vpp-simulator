using System.Globalization;

namespace Rva.Modules.GridTopology.Features.ChangeAssetLifecycle;

/// <summary>
/// The field dates of a lifecycle change (in service, decommissioned): calendar dates in the utility's time zone
/// (D18), written <c>yyyy-MM-dd</c>.
/// </summary>
internal static class FieldDate
{
    public const string Format = "yyyy-MM-dd";

    /// <summary>Parses exactly <c>yyyy-MM-dd</c>; anything else, including a date that does not exist, fails.</summary>
    public static bool TryParse(string? value, out DateOnly date) =>
        DateOnly.TryParseExact(value, Format, CultureInfo.InvariantCulture, DateTimeStyles.None, out date);

    public static string Text(DateOnly date) => date.ToString(Format, CultureInfo.InvariantCulture);

    /// <summary>
    /// Today in <paramref name="utilityTimeZone"/> by the app clock: the latest field date a change may carry. Just
    /// after local midnight it is already the new day, whatever the UTC date (D18).
    /// </summary>
    public static DateOnly Today(TimeProvider time, TimeZoneInfo utilityTimeZone) =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(time.GetUtcNow(), utilityTimeZone).DateTime);
}
