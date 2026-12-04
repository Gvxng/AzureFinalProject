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

    public bool CanBeReviewedAt(DateTimeOffset now) => Status == BookingStatus.Pending && StartUtc > now;
}

public enum BookingStatus
{
    Pending,
    Approved,
    Rejected,
    Cancelled
}
