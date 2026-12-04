using System.Linq.Expressions;
using Microsoft.AspNetCore.Identity;

namespace CampusResourceBooking.Api.Data;

public sealed class Booking
{
    public int Id { get; set; }
    public int ResourceId { get; set; }
    public Resource Resource { get; set; } = null!;
    public required string OwnerId { get; set; }
    public IdentityUser Owner { get; set; } = null!;
    public DateTimeOffset StartUtc { get; set; }
    public DateTimeOffset EndUtc { get; set; }
    public BookingStatus Status { get; set; }

    public static Expression<Func<Booking, bool>> ReviewableAt(DateTimeOffset now) =>
        booking => booking.Status == BookingStatus.Pending && booking.StartUtc > now;

    public static string EffectiveStatusAt(BookingStatus status, DateTimeOffset startUtc, DateTimeOffset now) =>
        status == BookingStatus.Pending && startUtc <= now ? "Expired" : status.ToString();
}

public enum BookingStatus
{
    Pending,
    Approved,
    Rejected,
    Cancelled
}
