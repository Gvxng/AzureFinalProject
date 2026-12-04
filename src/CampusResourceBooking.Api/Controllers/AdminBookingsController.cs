using CampusResourceBooking.Api.Models;
using CampusResourceBooking.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CampusResourceBooking.Api.Controllers;

[ApiController]
[Route("api/admin/bookings")]
[Authorize(Roles = "Admin")]
public sealed class AdminBookingsController(BookingReviewService bookings) : ControllerBase
{
    [HttpGet]
    public Task<List<AdminBookingResponse>> GetPending(CancellationToken cancellationToken) =>
        bookings.GetPendingAsync(cancellationToken);

    [HttpPost("{id:int:min(1)}/approve")]
    public Task<ActionResult<BookingResponse>> Approve(int id, CancellationToken cancellationToken) =>
        ReviewAsync(id, true, cancellationToken);

    [HttpPost("{id:int:min(1)}/reject")]
    public Task<ActionResult<BookingResponse>> Reject(int id, CancellationToken cancellationToken) =>
        ReviewAsync(id, false, cancellationToken);

    private async Task<ActionResult<BookingResponse>> ReviewAsync(int id, bool approve, CancellationToken cancellationToken)
    {
        var result = await bookings.ReviewAsync(id, approve, cancellationToken);
        return result.Status switch
        {
            BookingReviewStatus.Reviewed => Ok(result.Booking),
            BookingReviewStatus.NotFound => Problem(statusCode: 404, title: "Booking not found."),
            BookingReviewStatus.Ineligible => Problem(statusCode: 409, title: "This booking is no longer eligible for review."),
            BookingReviewStatus.Overlap => Problem(statusCode: 409, title: "This time overlaps an approved booking."),
            BookingReviewStatus.Retry => Problem(statusCode: 503, title: "Booking review is temporarily unavailable.",
                extensions: new Dictionary<string, object?> { ["retryable"] = true }),
            _ => throw new InvalidOperationException($"Unexpected booking review status: {result.Status}.")
        };
    }
}
