using System.Net;
using CampusResourceBooking.Mvc.Models;
using CampusResourceBooking.Mvc.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace CampusResourceBooking.Mvc.Controllers;

[Authorize(Roles = "Member,Admin")]
[ResponseCache(Location = ResponseCacheLocation.None, NoStore = true)]
public sealed class ResourcesController(BookingApiClient bookingApi) : Controller
{
    // GET /Resources?search=room&category=2
    [HttpGet]
    public async Task<IActionResult> Index(ResourceCatalogViewModel model, CancellationToken cancellationToken)
    {
        var (categoriesStatus, categories) = await bookingApi.GetCategoriesAsync(cancellationToken);
        if (categories is null)
        {
            return await ApiFailureAsync(categoriesStatus);
        }

        model.Categories = categories;

        // A positive ID that is not one of the loaded categories (for example category=999) is also invalid.
        if (model.Category is int categoryId && ModelState.GetFieldValidationState(nameof(model.Category)) != ModelValidationState.Invalid
            && !categories.Any(category => category.Id == categoryId))
        {
            ModelState.AddModelError(nameof(model.Category), "Select a valid category.");
        }

        // Invalid filters (for example category=abc, 0, or 999): stay on the page and show the message.
        if (!ModelState.IsValid)
        {
            return View(model);
        }

        var (status, resources) = await bookingApi.GetResourcesAsync(model.Search, model.Category, cancellationToken);
        if (resources is null)
        {
            return await ApiFailureAsync(status);
        }

        model.Resources = resources;
        return View(model);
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
