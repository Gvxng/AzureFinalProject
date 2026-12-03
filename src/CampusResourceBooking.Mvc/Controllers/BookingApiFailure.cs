using System.Net;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Mvc;

namespace CampusResourceBooking.Mvc.Controllers;

internal static class BookingApiFailure
{
    public static async Task<IActionResult> HandleApiFailureAsync(this Controller controller, HttpStatusCode status)
    {
        if (status == HttpStatusCode.Unauthorized)
        {
            await controller.HttpContext.SignOutAsync();
            return controller.Challenge();
        }

        return status switch
        {
            HttpStatusCode.BadRequest => controller.BadRequest(),
            HttpStatusCode.NotFound => controller.NotFound(),
            HttpStatusCode.Forbidden => controller.RedirectToAction(nameof(AccountController.AccessDenied), "Account"),
            _ => controller.StatusCode(StatusCodes.Status503ServiceUnavailable)
        };
    }
}
