using System.ComponentModel.DataAnnotations;
using System.Globalization;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace CampusResourceBooking.Mvc.Models;

public sealed class AdminCalendarViewModel
{
    private const int DaysPerWeek = 7;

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
    public int DayCount => Math.Min(DaysPerWeek, DateOnly.MaxValue.DayNumber - WeekStart.DayNumber + 1);

    [BindNever]
    public DateOnly? PreviousWeek => WeekStart.DayNumber >= DaysPerWeek ? WeekStart.AddDays(-DaysPerWeek) : null;

    [BindNever]
    public DateOnly? NextWeek => DateOnly.MaxValue.DayNumber - WeekStart.DayNumber >= DaysPerWeek
        ? WeekStart.AddDays(DaysPerWeek) : null;

    [BindNever]
    public List<CalendarDay> Days { get; set; } = [];

    [BindNever]
    public int BookingCount => Days.Sum(day => day.Bookings.Count);

    public void ShowWeek(DateOnly selected)
    {
        var daysSinceMonday = ((int)selected.DayOfWeek + 6) % DaysPerWeek;
        WeekStart = selected.AddDays(-daysSinceMonday);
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
