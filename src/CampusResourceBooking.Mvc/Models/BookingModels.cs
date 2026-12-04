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
    int Id, int ResourceId, string ResourceName, DateTimeOffset StartUtc, DateTimeOffset EndUtc, string Status)
{
    // These only choose which button My Bookings shows. The API checks the rules again with its own clock.
    public bool CanWithdrawAt(DateTimeOffset now) => Status == "Pending" && StartUtc > now;

    public bool CanCancelAt(DateTimeOffset now) => Status == "Approved" && StartUtc - now >= TimeSpan.FromMinutes(60);

    public bool CancellationClosedAt(DateTimeOffset now) => Status == "Approved" && StartUtc > now && !CanCancelAt(now);
}

public sealed record AdminBookingQueue(IReadOnlyList<BookingSummary>? Bookings, int? CheckBookingId);

public sealed record BookingProblem(
    string? Title, Dictionary<string, string[]>? Errors, int? ExistingBookingId, string? CurrentStatus = null);
