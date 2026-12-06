using System.ComponentModel.DataAnnotations;
using System.Net;
using CampusResourceBooking.Mvc.Models;
using CampusResourceBooking.Mvc.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CampusResourceBooking.Mvc.Controllers;

[Authorize(Roles = "Member,Admin")]
[ResponseCache(Location = ResponseCacheLocation.None, NoStore = true)]
public sealed class BookingsController(BookingApiClient bookingApi, ILogger<BookingsController> logger) : Controller
{
    [HttpGet]
    public async Task<IActionResult> Index(CancellationToken cancellationToken)
    {
        var (status, bookings) = await bookingApi.GetMyBookingsAsync(cancellationToken);
        if (bookings is null && (int)status >= 500)
        {
            var unavailable = View("Unavailable");
            unavailable.StatusCode = StatusCodes.Status503ServiceUnavailable;
            return unavailable;
        }

        return bookings is null ? await this.HandleApiFailureAsync(status) : View(bookings);
    }

    [HttpGet]
    public async Task<IActionResult> Create([FromRoute] int id, [FromQuery] string? date, CancellationToken cancellationToken)
    {
        if (id <= 0)
        {
            return NotFound();
        }

        var (status, resource) = await bookingApi.GetResourceAsync(id, cancellationToken);
        return resource is null
            ? await this.HandleApiFailureAsync(status)
            : View(new BookingForm
            {
                ResourceId = resource.Id,
                ResourceName = resource.Name,
                Date = TorontoDateAttribute.Parse(date) is not null ? date : null
            });
    }

    [HttpPost]
    public async Task<IActionResult> Create([FromRoute] int id, BookingForm form, CancellationToken cancellationToken)
    {
        if (id <= 0)
        {
            return NotFound();
        }

        form.ResourceId = id;
        if (ModelState.IsValid)
        {
            var (status, problem) = await bookingApi.RequestBookingAsync(form, cancellationToken);
            if (status == HttpStatusCode.Created)
            {
                return RedirectToAction(nameof(Index));
            }

            if (status is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            {
                return await this.HandleApiFailureAsync(status);
            }

            AddBookingError(status, problem, form);
        }
        else
        {
            logger.LogInformation("Booking operation {BookingOperation} returned {BookingOutcome} for resource {ResourceId}.",
                "Request", "ValidationFailed", id);
        }

        var (resourceStatus, resource) = await bookingApi.GetResourceAsync(id, cancellationToken);
        if (resourceStatus is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
        {
            return await this.HandleApiFailureAsync(resourceStatus);
        }

        form.ResourceName = resource?.Name;
        return View(form);
    }

    [HttpPost]
    public async Task<IActionResult> Cancel([FromRoute, Required, Range(1, int.MaxValue)] int? id, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid || id is not int bookingId)
        {
            return ShowMessage("Choose a valid booking from My Bookings.");
        }

        var (status, problem) = await bookingApi.CancelBookingAsync(bookingId, cancellationToken);
        if ((int)status >= 500)
        {
            return ShowMessage($"The booking service is temporarily unavailable. Check the status of booking #{bookingId} below before trying again.");
        }

        return status switch
        {
            HttpStatusCode.NoContent => ShowMessage($"Booking #{bookingId} is now Cancelled."),
            HttpStatusCode.NotFound => ShowMessage("This booking is no longer available. Check My Bookings for its current status."),
            HttpStatusCode.Conflict => ShowMessage(
                (problem?.Title ?? "This booking can no longer be withdrawn or cancelled.") +
                (problem?.CurrentStatus is string currentStatus ? $" Current status is {currentStatus}." : "")),
            _ => await this.HandleApiFailureAsync(status)
        };
    }

    private IActionResult ShowMessage(string message)
    {
        TempData["BookingMessage"] = message;
        return RedirectToAction(nameof(Index));
    }

    private void AddBookingError(HttpStatusCode status, BookingProblem? problem, BookingForm form)
    {
        if (status == HttpStatusCode.BadRequest && problem?.Errors is { Count: > 0 } errors)
        {
            foreach (var (field, messages) in errors)
            {
                var input = field switch
                {
                    "date" => nameof(BookingForm.Date),
                    "startTime" => nameof(BookingForm.StartTime),
                    "endTime" => nameof(BookingForm.EndTime),
                    _ => string.Empty
                };

                foreach (var message in messages)
                {
                    ModelState.AddModelError(input, message);
                }
            }

            return;
        }

        form.ExistingBookingId = status == HttpStatusCode.Conflict ? problem?.ExistingBookingId : null;
        var messageForForm = status switch
        {
            HttpStatusCode.BadRequest => "Check the date and times, then try again.",
            HttpStatusCode.NotFound => "This resource is unavailable. Choose another resource from the catalog.",
            HttpStatusCode.Conflict => problem?.Title ?? "This time is unavailable. Choose another time or resource.",
            _ => "The booking service is temporarily unavailable. Check My Bookings before trying again."
        };
        ModelState.AddModelError(string.Empty, messageForForm);
    }
}
