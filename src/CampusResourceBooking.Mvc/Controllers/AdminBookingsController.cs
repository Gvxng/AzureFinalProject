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

    [HttpPost]
    public async Task<IActionResult> Approve(int id, CancellationToken cancellationToken) =>
        await ShowDecisionAsync(await bookingApi.ApproveBookingAsync(id, cancellationToken), "Booking approved.");

    [HttpPost]
    public async Task<IActionResult> Reject(int id, CancellationToken cancellationToken) =>
        await ShowDecisionAsync(await bookingApi.RejectBookingAsync(id, cancellationToken), "Booking rejected.");

    private async Task<IActionResult> ShowDecisionAsync(
        (HttpStatusCode Status, BookingProblem? Problem) decision, string successMessage)
    {
        var message = decision.Status switch
        {
            HttpStatusCode.OK => successMessage,
            HttpStatusCode.Conflict => decision.Problem?.Title ?? "This booking could not be reviewed.",
            HttpStatusCode.ServiceUnavailable => "Booking review is temporarily unavailable. Check the current status before trying again.",
            _ => null
        };
        if (message is null)
        {
            return await this.HandleApiFailureAsync(decision.Status);
        }

        TempData["ReviewMessage"] = message;
        return RedirectToAction(nameof(Index));
    }
}
