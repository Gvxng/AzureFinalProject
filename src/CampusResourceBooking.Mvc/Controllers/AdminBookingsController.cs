using System.ComponentModel.DataAnnotations;
using System.Net;
using CampusResourceBooking.Mvc.Models;
using CampusResourceBooking.Mvc.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CampusResourceBooking.Mvc.Controllers;

[Authorize(Roles = "Admin")]
[ResponseCache(Location = ResponseCacheLocation.None, NoStore = true)]
public sealed class AdminBookingsController(BookingApiClient bookingApi) : Controller
{
    [HttpGet]
    public async Task<IActionResult> Index([FromQuery] int? checkBookingId, CancellationToken cancellationToken)
    {
        var (status, bookings) = await bookingApi.GetPendingBookingsAsync(cancellationToken);
        var queue = new AdminBookingQueue(bookings, checkBookingId is > 0 ? checkBookingId : null);
        if (status == HttpStatusCode.OK && bookings is not null)
        {
            return View(queue);
        }

        if (IsUnavailable(status))
        {
            Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
            return View(queue);
        }

        return await this.HandleApiFailureAsync(status);
    }

    [HttpGet]
    public async Task<IActionResult> Status([FromRoute, Range(1, int.MaxValue)] int id, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            return ShowMessage("Choose a valid booking from the review queue.");
        }

        var (status, booking) = await bookingApi.GetReviewBookingAsync(id, cancellationToken);
        if (IsUnavailable(status))
        {
            return ReviewUnavailable(id);
        }

        return status == HttpStatusCode.OK && booking is not null
            ? View(booking)
            : await this.HandleApiFailureAsync(status);
    }

    [HttpPost]
    public Task<IActionResult> Approve([FromRoute, Range(1, int.MaxValue)] int id, CancellationToken cancellationToken) =>
        DecideAsync(id, bookingApi.ApproveBookingAsync, "Booking approved.", cancellationToken);

    [HttpPost]
    public Task<IActionResult> Reject([FromRoute, Range(1, int.MaxValue)] int id, CancellationToken cancellationToken) =>
        DecideAsync(id, bookingApi.RejectBookingAsync, "Booking rejected.", cancellationToken);

    private async Task<IActionResult> DecideAsync(
        int id,
        Func<int, CancellationToken, Task<(HttpStatusCode Status, BookingProblem? Problem)>> review,
        string successMessage,
        CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            return ShowMessage("Choose a valid booking from the review queue.");
        }

        var (status, problem) = await review(id, cancellationToken);
        if (IsUnavailable(status))
        {
            return ReviewUnavailable(id);
        }

        return status switch
        {
            HttpStatusCode.OK => ShowMessage(successMessage),
            HttpStatusCode.Conflict => ShowMessage(
                (problem?.Title ?? "This booking could not be reviewed.") +
                (problem?.CurrentStatus is string currentStatus ? $" Current status is {currentStatus}." : "")),
            _ => await this.HandleApiFailureAsync(status)
        };
    }

    private static bool IsUnavailable(HttpStatusCode status) => (int)status >= 500;

    private IActionResult ReviewUnavailable(int id) =>
        RedirectToAction(nameof(Index), new { checkBookingId = id });

    private IActionResult ShowMessage(string message)
    {
        TempData["ReviewMessage"] = message;
        return RedirectToAction(nameof(Index));
    }
}
