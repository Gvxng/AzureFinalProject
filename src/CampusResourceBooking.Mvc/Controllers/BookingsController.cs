using System.Net;
using CampusResourceBooking.Mvc.Models;
using CampusResourceBooking.Mvc.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CampusResourceBooking.Mvc.Controllers;

[Authorize(Roles = "Member,Admin")]
[ResponseCache(Location = ResponseCacheLocation.None, NoStore = true)]
public sealed class BookingsController(BookingApiClient bookingApi) : Controller
{
    [HttpGet]
    public async Task<IActionResult> Index(CancellationToken cancellationToken)
    {
        var (status, bookings) = await bookingApi.GetMyBookingsAsync(cancellationToken);
        return bookings is null ? await ApiFailureAsync(status) : View(bookings);
    }

    [HttpGet]
    public async Task<IActionResult> Create([FromRoute] int id, CancellationToken cancellationToken)
    {
        if (id <= 0)
        {
            return NotFound();
        }

        var (status, resource) = await bookingApi.GetResourceAsync(id, cancellationToken);
        return resource is null
            ? await ApiFailureAsync(status)
            : View(new BookingForm { ResourceId = resource.Id, ResourceName = resource.Name });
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
                return await ApiFailureAsync(status);
            }

            AddBookingError(status, problem, form);
        }

        var (resourceStatus, resource) = await bookingApi.GetResourceAsync(id, cancellationToken);
        if (resourceStatus is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
        {
            return await ApiFailureAsync(resourceStatus);
        }

        form.ResourceName = resource?.Name;
        return View(form);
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

    private async Task<IActionResult> ApiFailureAsync(HttpStatusCode status)
    {
        if (status == HttpStatusCode.Unauthorized)
        {
            await HttpContext.SignOutAsync();
            return Challenge();
        }

        return status switch
        {
            HttpStatusCode.Forbidden => RedirectToAction(nameof(AccountController.AccessDenied), "Account"),
            HttpStatusCode.NotFound => NotFound(),
            _ => StatusCode(StatusCodes.Status503ServiceUnavailable)
        };
    }
}
