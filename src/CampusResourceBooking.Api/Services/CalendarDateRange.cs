using System.Globalization;

namespace CampusResourceBooking.Api.Services;

public sealed class CalendarDateRange
{
    private const int MaximumDays = 31;
    private const string AfterLastDate = "10000-01-01";
    private static readonly TimeZoneInfo Toronto = TimeZoneInfo.FindSystemTimeZoneById("America/Toronto");

    private CalendarDateRange(DateTimeOffset startUtc, DateTimeOffset exclusiveEndUtc)
    {
        StartUtc = startUtc;
        ExclusiveEndUtc = exclusiveEndUtc;
    }

    public DateTimeOffset StartUtc { get; }
    public DateTimeOffset ExclusiveEndUtc { get; }

    public static (CalendarDateRange? Range, Dictionary<string, string[]> Errors) Parse(string? from, string? to)
    {
        var errors = new Dictionary<string, string[]>();
        var fromDate = ParseDate(from, "from", errors);
        var toDate = to == AfterLastDate ? null : ParseDate(to, "to", errors);
        if (errors.Count > 0)
        {
            return (null, errors);
        }

        var start = fromDate!.Value;
        var endDay = toDate?.DayNumber ?? DateOnly.MaxValue.DayNumber + 1;
        var rangeDays = endDay - start.DayNumber;
        if (rangeDays <= 0)
        {
            errors["to"] = ["Choose a to date after the from date."];
            return (null, errors);
        }

        if (rangeDays > MaximumDays)
        {
            errors["to"] = [$"Choose a range of at most {MaximumDays} days."];
            return (null, errors);
        }

        var endUtc = toDate is { } end ? StartOfTorontoDayUtc(end) : DateTimeOffset.MaxValue;
        return (new CalendarDateRange(StartOfTorontoDayUtc(start), endUtc), errors);
    }

    private static DateOnly? ParseDate(string? value, string field, Dictionary<string, string[]> errors)
    {
        if (DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
        {
            return date;
        }

        errors[field] = [$"Enter the {field} date as YYYY-MM-DD."];
        return null;
    }

    private static DateTimeOffset StartOfTorontoDayUtc(DateOnly date)
    {
        var local = date.ToDateTime(TimeOnly.MinValue);
        // Some historical Toronto clock changes skipped midnight.
        while (Toronto.IsInvalidTime(local))
        {
            local = local.AddMinutes(1);
        }

        if (Toronto.IsAmbiguousTime(local))
        {
            return new DateTimeOffset(local, Toronto.GetAmbiguousTimeOffsets(local).Max()).ToUniversalTime();
        }

        return TimeZoneInfo.ConvertTimeToUtc(local, Toronto);
    }
}
