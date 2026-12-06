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
    int Id, int ResourceId, string ResourceName, DateTimeOffset StartUtc, DateTimeOffset EndUtc, string Status,
    string? OwnerAction = null);

public sealed record AdminBookingQueue(IReadOnlyList<BookingSummary>? Bookings, int? CheckBookingId);

public sealed record BookingProblem(
    string? Title, Dictionary<string, string[]>? Errors, int? ExistingBookingId, string? CurrentStatus = null);
