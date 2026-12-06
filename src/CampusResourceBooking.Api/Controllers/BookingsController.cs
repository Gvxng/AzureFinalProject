using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using CampusResourceBooking.Api.Models;
using CampusResourceBooking.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CampusResourceBooking.Api.Controllers;

[ApiController]
[Route("api/bookings")]
[Authorize(Roles = "Member,Admin")]
public sealed class BookingsController(BookingService bookings, TimeProvider clock, ILogger<BookingsController> logger) : ControllerBase
{
    [HttpPost]
    public async Task<ActionResult<BookingResponse>> Create(BookingRequest request, CancellationToken cancellationToken)
    {
        var ownerId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrWhiteSpace(ownerId))
        {
            return Forbid();
        }

        var (window, errors) = BookingWindow.Validate(request.Date, request.StartTime, request.EndTime, clock.GetUtcNow());
        if (window is null)
        {
            logger.LogInformation("Booking operation {BookingOperation} returned {BookingOutcome} for resource {ResourceId}.",
                "Request", "ValidationFailed", request.ResourceId);
            return ValidationProblem(new ValidationProblemDetails(errors));
        }

        var result = await bookings.CreateAsync(ownerId, request.ResourceId, window.Value, cancellationToken);
        logger.Log(result.Status == BookingCreationStatus.Retry ? LogLevel.Warning : LogLevel.Information,
            "Booking operation {BookingOperation} returned {BookingOutcome} for booking {BookingId} and resource {ResourceId}.",
            "Request", result.Status.ToString(), result.Booking?.Id ?? result.ExistingBookingId, request.ResourceId);
        return result.Status switch
        {
            BookingCreationStatus.Created => StatusCode(StatusCodes.Status201Created, result.Booking),
            BookingCreationStatus.ResourceNotFound => Problem(statusCode: StatusCodes.Status404NotFound, title: "Resource not found."),
            BookingCreationStatus.ResourceRetired => Problem(statusCode: StatusCodes.Status409Conflict, title: "This resource has been retired. Choose another resource."),
            BookingCreationStatus.PastStart => ValidationProblem(new ValidationProblemDetails(new Dictionary<string, string[]>
            {
                ["startTime"] = ["Choose a start time in the future."]
            })),
            BookingCreationStatus.Duplicate => Problem(statusCode: StatusCodes.Status409Conflict, title: "A matching request is already pending.",
                extensions: new Dictionary<string, object?> { ["existingBookingId"] = result.ExistingBookingId }),
            BookingCreationStatus.Overlap => Problem(statusCode: StatusCodes.Status409Conflict, title: "This time overlaps an approved booking. Choose a different time."),
            BookingCreationStatus.Retry => Problem(statusCode: StatusCodes.Status503ServiceUnavailable, title: "Booking is temporarily unavailable.",
                extensions: new Dictionary<string, object?> { ["retryable"] = true }),
            _ => throw new InvalidOperationException($"Unexpected booking creation status: {result.Status}.")
        };
    }

    [HttpGet("mine")]
    public async Task<ActionResult<List<BookingResponse>>> GetMine(CancellationToken cancellationToken)
    {
        var ownerId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrWhiteSpace(ownerId))
        {
            return Forbid();
        }

        return await bookings.GetMineAsync(ownerId, cancellationToken);
    }

    // The owner withdraws a Pending booking or cancels an Approved booking. Both end as Cancelled.
    [HttpDelete("{id}")]
    public async Task<IActionResult> Cancel(
        [FromRoute, Range(1, int.MaxValue, ErrorMessage = "The booking ID must be a positive integer.")] int id,
        CancellationToken cancellationToken)
    {
        var ownerId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrWhiteSpace(ownerId))
        {
            return Forbid();
        }

        var result = await bookings.CancelAsync(id, ownerId, cancellationToken);
        logger.Log(result.Status == BookingCancellationStatus.Retry ? LogLevel.Warning : LogLevel.Information,
            "Booking operation {BookingOperation} returned {BookingOutcome} for booking {BookingId} with status {BookingStatus}.",
            "Cancel", result.Status.ToString(), id, result.CurrentStatus);
        return result.Status switch
        {
            BookingCancellationStatus.Cancelled => NoContent(),
            BookingCancellationStatus.NotFound => Problem(statusCode: StatusCodes.Status404NotFound, title: "Booking not found."),
            BookingCancellationStatus.Forbidden => Problem(statusCode: StatusCodes.Status403Forbidden,
                title: "Only the owner can withdraw or cancel this booking."),
            BookingCancellationStatus.Ineligible => Problem(statusCode: StatusCodes.Status409Conflict,
                title: IneligibleTitle(result.CurrentStatus),
                extensions: new Dictionary<string, object?> { ["currentStatus"] = result.CurrentStatus }),
            BookingCancellationStatus.Retry => Problem(statusCode: StatusCodes.Status503ServiceUnavailable,
                title: "Booking is temporarily unavailable.",
                extensions: new Dictionary<string, object?> { ["retryable"] = true }),
            _ => throw new InvalidOperationException($"Unexpected booking cancellation status: {result.Status}.")
        };
    }

    // Explain why the action was refused, using the status the booking has now.
    private static string IneligibleTitle(string? currentStatus) => currentStatus switch
    {
        "Expired" => "This request can no longer be withdrawn because its start time has passed.",
        "Approved" => "Approved bookings can be cancelled only until 60 minutes before the start.",
        _ => "This booking is no longer active."
    };
}
