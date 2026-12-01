using CampusResourceBooking.Mvc.Services;
using Microsoft.AspNetCore.Mvc;

namespace CampusResourceBooking.Mvc.Controllers;

public sealed class HomeController(BookingApiClient bookingApi) : Controller
{
    [HttpGet]
    public async Task<IActionResult> Index(CancellationToken cancellationToken)
    {
        var isReady = await bookingApi.IsReadyAsync(cancellationToken);
        var view = View(isReady);
        view.StatusCode = isReady ? StatusCodes.Status200OK : StatusCodes.Status503ServiceUnavailable;
        return view;
    }
}
