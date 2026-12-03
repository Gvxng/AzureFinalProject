using System.Globalization;
using System.Linq.Expressions;
using CampusResourceBooking.Api.Data;

namespace CampusResourceBooking.Api.Services;

public readonly record struct BookingWindow(DateTimeOffset StartUtc, DateTimeOffset EndUtc)
{
    private static readonly TimeZoneInfo Toronto = TimeZoneInfo.FindSystemTimeZoneById("America/Toronto");
    private static readonly TimeOnly Opening = new(8, 0);
    private static readonly TimeOnly Closing = new(20, 0);
    private static readonly TimeSpan MinimumDuration = TimeSpan.FromMinutes(30);

    public Expression<Func<Booking, bool>> ApprovedOverlap()
    {
        var startUtc = StartUtc;
        var endUtc = EndUtc;
        return booking => booking.Status == BookingStatus.Approved
            && booking.StartUtc < endUtc && startUtc < booking.EndUtc;
    }

    public static (BookingWindow? Window, Dictionary<string, string[]> Errors) Validate(
        string? date, string? startTime, string? endTime, DateTimeOffset now)
    {
        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);
        if (!DateOnly.TryParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day))
        {
            errors["date"] = ["Enter a valid Toronto date."];
        }

        if (!TimeOnly.TryParseExact(startTime, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var start)
            || start < Opening || start >= Closing)
        {
            errors["startTime"] = ["Enter a start time from 08:00 to before 20:00 Toronto time."];
        }

        if (!TimeOnly.TryParseExact(endTime, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var end)
            || end <= Opening || end > Closing)
        {
            errors["endTime"] = ["Enter an end time after 08:00 and no later than 20:00 Toronto time."];
        }

        if (errors.Count > 0)
        {
            return (null, errors);
        }

        if (end <= start || end - start < MinimumDuration)
        {
            errors["endTime"] = ["Choose an end time at least 30 minutes after the start on the same day."];
        }

        var startUtc = TimeZoneInfo.ConvertTimeToUtc(day.ToDateTime(start), Toronto);
        if (startUtc <= now)
        {
            errors["startTime"] = ["Choose a start time in the future."];
        }

        var endUtc = TimeZoneInfo.ConvertTimeToUtc(day.ToDateTime(end), Toronto);
        if (endUtc == DateTime.MaxValue)
        {
            errors["date"] = ["Choose a date whose end time can be stored in UTC."];
        }

        return errors.Count == 0
            ? (new BookingWindow(startUtc, endUtc), errors)
            : (null, errors);
    }
}
