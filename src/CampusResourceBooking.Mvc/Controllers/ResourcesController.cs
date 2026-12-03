using System.Net;
using CampusResourceBooking.Mvc.Models;
using CampusResourceBooking.Mvc.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CampusResourceBooking.Mvc.Controllers;

[Authorize(Roles = "Member,Admin")]
[ResponseCache(Location = ResponseCacheLocation.None, NoStore = true)]
public sealed class ResourcesController(BookingApiClient bookingApi) : Controller
{
    // GET /Resources?search=room&category=2
    [HttpGet]
    public async Task<IActionResult> Index(string? search, int? category, CancellationToken cancellationToken)
    {
        var (categoriesStatus, categories) = await bookingApi.GetCategoriesAsync(cancellationToken);
        if (categories is null)
        {
            return await ApiFailureAsync(categoriesStatus);
        }

        var (status, resources) = await bookingApi.GetResourcesAsync(search, category, cancellationToken);
        if (resources is null)
        {
            return await ApiFailureAsync(status);
        }

        return View(new ResourceCatalogViewModel
        {
            Search = search,
            Category = category,
            Categories = categories,
            Resources = resources
        });
    }

    // GET /Resources/Details/12
    [HttpGet]
    public async Task<IActionResult> Details(int id, CancellationToken cancellationToken)
    {
        var (status, resource) = await bookingApi.GetResourceAsync(id, cancellationToken);
        return resource is null ? await ApiFailureAsync(status) : View(resource);
    }

    private async Task<IActionResult> ApiFailureAsync(HttpStatusCode status)
    {
        if (status == HttpStatusCode.Unauthorized)
        {
            // The API token expired or is missing: end the MVC session and ask for sign-in again.
            await HttpContext.SignOutAsync();
            return Challenge();
        }

        return status switch
        {
            HttpStatusCode.BadRequest => BadRequest(),
            HttpStatusCode.NotFound => NotFound(),
            HttpStatusCode.Forbidden => RedirectToAction(nameof(AccountController.AccessDenied), "Account"),
            _ => StatusCode(StatusCodes.Status503ServiceUnavailable)
        };
    }
}
