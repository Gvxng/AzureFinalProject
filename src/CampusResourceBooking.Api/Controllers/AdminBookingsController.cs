using System.ComponentModel.DataAnnotations;
using CampusResourceBooking.Api.Models;
using CampusResourceBooking.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CampusResourceBooking.Api.Controllers;

[ApiController]
[Route("api/admin/bookings")]
[Authorize(Roles = "Admin")]
public sealed class AdminBookingsController(BookingReviewService bookings, ILogger<AdminBookingsController> logger) : ControllerBase
{
    private const string InvalidIdMessage = "The booking ID must be a positive integer.";

    [HttpGet]
    public Task<List<AdminBookingResponse>> GetPending(CancellationToken cancellationToken) =>
        bookings.GetPendingAsync(cancellationToken);

    [HttpGet("{id}")]
    public async Task<ActionResult<AdminBookingResponse>> Get(
        [FromRoute, Range(1, int.MaxValue, ErrorMessage = InvalidIdMessage)] int id, CancellationToken cancellationToken)
    {
        var booking = await bookings.GetAsync(id, cancellationToken);
        return booking is null
            ? Problem(statusCode: StatusCodes.Status404NotFound, title: "Booking not found.")
            : Ok(booking);
    }

    [HttpPost("{id}/approve")]
    public Task<ActionResult<BookingResponse>> Approve(
        [FromRoute, Range(1, int.MaxValue, ErrorMessage = InvalidIdMessage)] int id, CancellationToken cancellationToken) =>
        ReviewAsync(id, BookingDecision.Approve, cancellationToken);

    [HttpPost("{id}/reject")]
    public Task<ActionResult<BookingResponse>> Reject(
        [FromRoute, Range(1, int.MaxValue, ErrorMessage = InvalidIdMessage)] int id, CancellationToken cancellationToken) =>
        ReviewAsync(id, BookingDecision.Reject, cancellationToken);

    private async Task<ActionResult<BookingResponse>> ReviewAsync(
        int id, BookingDecision decision, CancellationToken cancellationToken)
    {
        var result = await bookings.ReviewAsync(id, decision, cancellationToken);
        logger.Log(result.Status == BookingReviewStatus.Retry ? LogLevel.Warning : LogLevel.Information,
            "Booking operation {BookingOperation} returned {BookingOutcome} for booking {BookingId} with status {BookingStatus}.",
            decision.ToString(), result.Status.ToString(), id, result.Booking?.Status ?? result.CurrentStatus);
        return result.Status switch
        {
            BookingReviewStatus.Reviewed => Ok(result.Booking),
            BookingReviewStatus.NotFound => Problem(statusCode: StatusCodes.Status404NotFound, title: "Booking not found."),
            BookingReviewStatus.Ineligible => ReviewConflict("This booking is no longer eligible for review.", result.CurrentStatus),
            BookingReviewStatus.Overlap => ReviewConflict("This time overlaps an approved booking.", result.CurrentStatus),
            BookingReviewStatus.Retry => Problem(statusCode: StatusCodes.Status503ServiceUnavailable,
                title: "Booking review is temporarily unavailable.",
                extensions: new Dictionary<string, object?> { ["retryable"] = true }),
            _ => throw new InvalidOperationException($"Unexpected booking review status: {result.Status}.")
        };
    }

    private ObjectResult ReviewConflict(string title, string? currentStatus) =>
        Problem(statusCode: StatusCodes.Status409Conflict, title: title,
            extensions: new Dictionary<string, object?> { ["currentStatus"] = currentStatus });
}
