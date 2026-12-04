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
    public async Task<IActionResult> Index(CancellationToken cancellationToken)
    {
        var (status, bookings) = await bookingApi.GetPendingBookingsAsync(cancellationToken);
        return status == HttpStatusCode.OK && bookings is not null
            ? View(bookings)
            : await this.HandleApiFailureAsync(status);
    }

    [HttpGet]
    public async Task<IActionResult> Status([FromRoute, Range(1, int.MaxValue)] int id, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            return ShowMessage("Choose a valid booking from the review queue.");
        }

        var (status, booking) = await bookingApi.GetReviewBookingAsync(id, cancellationToken);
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
        if ((int)status >= 500)
        {
            TempData["ReviewBookingId"] = id;
            return ShowMessage("Booking review is temporarily unavailable. Check the current status before trying again.");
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

    private IActionResult ShowMessage(string message)
    {
        TempData["ReviewMessage"] = message;
        return RedirectToAction(nameof(Index));
    }
}
