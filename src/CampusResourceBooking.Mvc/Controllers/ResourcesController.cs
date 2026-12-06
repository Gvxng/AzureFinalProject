using System.Globalization;
using System.Net;
using CampusResourceBooking.Mvc.Models;
using CampusResourceBooking.Mvc.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace CampusResourceBooking.Mvc.Controllers;

[Authorize(Roles = "Member,Admin")]
[ResponseCache(Location = ResponseCacheLocation.None, NoStore = true)]
public sealed class ResourcesController(BookingApiClient bookingApi, TimeProvider clock) : Controller
{
    private static readonly TimeZoneInfo Toronto = TimeZoneInfo.FindSystemTimeZoneById("America/Toronto");

    // GET /Resources?search=room&category=2
    [HttpGet]
    public async Task<IActionResult> Index(ResourceCatalogViewModel model, CancellationToken cancellationToken)
    {
        var (categoriesStatus, categories) = await bookingApi.GetCategoriesAsync(cancellationToken);
        if (categories is null)
        {
            return await this.HandleApiFailureAsync(categoriesStatus);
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

        var (status, resources) = await bookingApi.GetResourcesAsync(model.Search, model.Category, model.Date, cancellationToken);
        if (resources is null)
        {
            return await this.HandleApiFailureAsync(status);
        }

        model.Resources = resources;
        return View(model);
    }

    // GET /Resources/Details/12?date=2026-12-07 shows the free and busy times of that Toronto day (today by default).
    [HttpGet]
    public async Task<IActionResult> Details([FromRoute] int id, ResourceDetailsViewModel model, CancellationToken cancellationToken)
    {
        var (status, resource) = await bookingApi.GetResourceAsync(id, cancellationToken);
        if (resource is null)
        {
            return await this.HandleApiFailureAsync(status);
        }

        model.Resource = resource;
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(clock.GetUtcNow(), Toronto).DateTime);
        var date = (ModelState.IsValid ? TorontoDateAttribute.Parse(model.Date) : null) ?? today;
        if (ModelState.IsValid)
        {
            model.Date = date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        }

        var (availabilityStatus, availability) = await bookingApi.GetAvailabilityAsync(id, date, cancellationToken);
        if (availabilityStatus is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden or HttpStatusCode.NotFound)
        {
            return await this.HandleApiFailureAsync(availabilityStatus);
        }

        // On an API failure the details still appear, with a message instead of the times.
        model.Availability = availability;
        if (availability is null && (int)availabilityStatus >= 500)
        {
            Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
        }

        return View(model);
    }
}
