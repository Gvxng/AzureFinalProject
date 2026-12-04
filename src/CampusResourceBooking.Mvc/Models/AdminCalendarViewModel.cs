using System.ComponentModel.DataAnnotations;
using System.Globalization;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace CampusResourceBooking.Mvc.Models;

public sealed class AdminCalendarViewModel
{
    private const int DaysPerWeek = 7;
    private static readonly TimeZoneInfo Toronto = TimeZoneInfo.FindSystemTimeZoneById("America/Toronto");

    [Display(Name = "Show the week of")]
    [CalendarDate(ErrorMessage = "Enter a valid date as YYYY-MM-DD.")]
    public string? Week { get; set; }

    [BindNever]
    public DateOnly? SelectedDate => CalendarDateAttribute.Parse(Week);

    [BindNever]
    public DateOnly WeekStart { get; private set; }

    [BindNever]
    public DateOnly WeekEnd => WeekStart.AddDays(DayCount - 1);

    [BindNever]
    public DateOnly? PreviousWeek => WeekStart.DayNumber >= DaysPerWeek ? WeekStart.AddDays(-DaysPerWeek) : null;

    [BindNever]
    public DateOnly? NextWeek => DateOnly.MaxValue.DayNumber - WeekStart.DayNumber >= DaysPerWeek
        ? WeekStart.AddDays(DaysPerWeek) : null;

    [BindNever]
    public List<CalendarDay> Days { get; private set; } = [];

    [BindNever]
    public int BookingCount => Days.Sum(day => day.Bookings.Count);

    private int DayCount => Math.Min(DaysPerWeek, DateOnly.MaxValue.DayNumber - WeekStart.DayNumber + 1);

    public void ShowWeek(DateOnly? selectedDate, DateTimeOffset now)
    {
        var selected = selectedDate ?? DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, Toronto).DateTime);
        var daysSinceMonday = ((int)selected.DayOfWeek + 6) % DaysPerWeek;
        WeekStart = selected.AddDays(-daysSinceMonday);
    }

    public void SetBookings(IEnumerable<BookingSummary> bookings)
    {
        // Calendar results already arrive in start-time and ID order.
        var byDay = bookings.Select(booking =>
        {
            var start = TimeZoneInfo.ConvertTime(booking.StartUtc, Toronto).DateTime;
            var end = TimeZoneInfo.ConvertTime(booking.EndUtc, Toronto).DateTime;
            var row = new CalendarBooking(booking.Id, booking.ResourceName,
                TimeOnly.FromDateTime(start), TimeOnly.FromDateTime(end), booking.Status);
            return (Date: DateOnly.FromDateTime(start), Row: row);
        }).ToLookup(item => item.Date, item => item.Row);

        Days = Enumerable.Range(0, DayCount)
            .Select(WeekStart.AddDays)
            .Select(date => new CalendarDay(date, byDay[date].ToList()))
            .ToList();
    }
}

internal sealed class CalendarDateAttribute : ValidationAttribute
{
    internal static DateOnly? Parse(string? value) =>
        DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
            ? date : null;

    public override bool IsValid(object? value) => value is null || Parse(value as string).HasValue;
}

public sealed record CalendarDay(DateOnly Date, List<CalendarBooking> Bookings);

public sealed record CalendarBooking(int Id, string ResourceName, TimeOnly Start, TimeOnly End, string Status)
{
    public bool IsReserved => Status == "Approved";
}
