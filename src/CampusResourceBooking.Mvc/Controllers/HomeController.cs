using System.Reflection;
using CampusResourceBooking.Mvc.Services;
using Microsoft.AspNetCore.Mvc;

namespace CampusResourceBooking.Mvc.Controllers;

public sealed class HomeController(BookingApiClient bookingApi) : Controller
{
    private static readonly string BuildId = typeof(HomeController).Assembly
        .GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion;

    [HttpGet]
    [ResponseCache(Location = ResponseCacheLocation.None, NoStore = true)]
    public async Task<IActionResult> Index(CancellationToken cancellationToken)
    {
        Response.Headers["X-Booking-Build"] = BuildId;
        var (isReady, apiBuildId) = await bookingApi.GetReadinessAsync(cancellationToken);
        if (apiBuildId is not null)
        {
            Response.Headers["X-Booking-Api-Build"] = apiBuildId;
        }

        var view = View(isReady);
        view.StatusCode = isReady ? StatusCodes.Status200OK : StatusCodes.Status503ServiceUnavailable;
        return view;
    }
}
