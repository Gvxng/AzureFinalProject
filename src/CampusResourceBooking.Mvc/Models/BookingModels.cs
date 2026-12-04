using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace CampusResourceBooking.Mvc.Models;

public sealed class BookingForm
{
    [BindNever]
    public int ResourceId { get; set; }

    [BindNever]
    public string? ResourceName { get; set; }

    [BindNever]
    public int? ExistingBookingId { get; set; }

    [Required(ErrorMessage = "Enter the booking date.")]
    public string? Date { get; set; }

    [Display(Name = "Start time")]
    [Required(ErrorMessage = "Enter the start time.")]
    public string? StartTime { get; set; }

    [Display(Name = "End time")]
    [Required(ErrorMessage = "Enter the end time.")]
    public string? EndTime { get; set; }
}

public sealed record BookingSummary(
    int Id, int ResourceId, string ResourceName, DateTimeOffset StartUtc, DateTimeOffset EndUtc, string Status);

// Admin weekly calendar (Views/AdminCalendar). Weeks run Monday to Sunday in Toronto time.
public sealed class AdminCalendarViewModel
{
    // Any date in the wanted week, from the query string (?week=2026-12-09).
    [Display(Name = "Show the week of")]
    public string? Week { get; set; }

    [BindNever]
    public DateOnly WeekStart { get; set; }

    [BindNever]
    public List<CalendarDay> Days { get; set; } = [];

    [BindNever]
    public int BookingCount => Days.Sum(day => day.Bookings.Count);
}

public sealed record CalendarDay(DateOnly Date, List<CalendarBooking> Bookings);

public sealed record CalendarBooking(int Id, string ResourceName, TimeOnly Start, TimeOnly End, string Status)
{
    // Only Approved bookings reserve time.
    public bool IsReserved => Status == "Approved";
}

public sealed record AdminBookingQueue(IReadOnlyList<BookingSummary>? Bookings, int? CheckBookingId);

public sealed record BookingProblem(
    string? Title, Dictionary<string, string[]>? Errors, int? ExistingBookingId, string? CurrentStatus = null);
