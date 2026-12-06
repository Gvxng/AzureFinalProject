using System.ComponentModel.DataAnnotations;
using System.Globalization;
using CampusResourceBooking.Api.Data;
using CampusResourceBooking.Api.Models;
using CampusResourceBooking.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace CampusResourceBooking.Api.Controllers;

[ApiController]
[Route("api")]
[Authorize(Roles = "Member,Admin")]
public sealed class ResourcesController(BookingDbContext context, ResourceAvailabilityService availability) : ControllerBase
{
    private const string InvalidDateMessage = "Enter a date in YYYY-MM-DD format between 2000-01-01 and 2100-12-31.";

    // GET /api/resources?search=room&category=2&date=2026-12-07
    [HttpGet("resources")]
    public async Task<ActionResult<List<ResourceSummary>>> GetResources(
        [StringLength(100, ErrorMessage = "Search text cannot be longer than 100 characters.")] string? search,
        [Range(1, int.MaxValue, ErrorMessage = "Select a valid resource category.")] int? category,
        string? date,
        CancellationToken cancellationToken)
    {
        DateOnly? day = null;
        if (date is not null)
        {
            if (!TryParseDate(date, out var parsed))
            {
                ModelState.AddModelError("date", InvalidDateMessage);
                return ValidationProblem(ModelState);
            }

            day = parsed;
        }

        // Build the query first; it runs in the database at ToListAsync().
        IQueryable<Resource> query = context.Resources.Where(resource => !resource.IsRetired);

        if (!string.IsNullOrWhiteSpace(search))
        {
            var text = search.Trim().ToLower();
            query = query.Where(resource => resource.Name.ToLower().Contains(text));
        }

        if (category is not null)
        {
            query = query.Where(resource => resource.CategoryId == category);
        }

        var resources = await query
            .OrderBy(resource => resource.Name)
            .Select(resource => new ResourceSummary(resource.Id, resource.Name,
                new CategoryResponse(resource.Category!.Id, resource.Category.Name)))
            .ToListAsync(cancellationToken);

        // The date filter keeps resources with a future free window of at least 30 minutes that day.
        return day is null ? resources : await availability.FilterAvailableAsync(resources, day.Value, cancellationToken);
    }

    // GET /api/resources/12/availability?date=2026-12-07
    [HttpGet("resources/{id}/availability")]
    public async Task<ActionResult<AvailabilityResponse>> GetAvailability(
        [Range(1, int.MaxValue, ErrorMessage = "The resource ID must be a positive integer.")] int id,
        string? date,
        CancellationToken cancellationToken)
    {
        if (!TryParseDate(date, out var day))
        {
            ModelState.AddModelError("date", InvalidDateMessage);
            return ValidationProblem(ModelState);
        }

        var result = await availability.GetAsync(id, day, cancellationToken);
        return result is null
            ? Problem(statusCode: StatusCodes.Status404NotFound, title: "Resource not found.")
            : Ok(result);
    }

    private static bool TryParseDate(string? text, out DateOnly date) =>
        DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out date)
        && date >= new DateOnly(2000, 1, 1) && date <= new DateOnly(2100, 12, 31);

    // GET /api/resources/12
    // No :int route constraint: a nonnumeric or too-large ID must reach model binding,
    // so [ApiController] can return 400 with Problem Details instead of an empty 404.
    [HttpGet("resources/{id}")]
    public async Task<ActionResult<ResourceDetail>> GetResource(
        [Range(1, int.MaxValue, ErrorMessage = "The resource ID must be a positive integer.")] int id)
    {
        // [ApiController] returns 400 with Problem Details before this runs when the ID is invalid.
        var resource = await context.Resources
            .Where(resource => resource.Id == id && !resource.IsRetired)
            .Select(resource => new ResourceDetail(resource.Id, resource.Name,
                new CategoryResponse(resource.Category!.Id, resource.Category.Name), resource.Description))
            .FirstOrDefaultAsync();

        return resource is null
            ? Problem(statusCode: StatusCodes.Status404NotFound, title: "Resource not found.")
            : Ok(resource);
    }

    // GET /api/categories lists every seeded category, including those with no active resources.
    [HttpGet("categories")]
    public async Task<ActionResult<List<CategoryResponse>>> GetCategories() =>
        await context.ResourceCategories
            .OrderBy(category => category.Id)
            .Select(category => new CategoryResponse(category.Id, category.Name))
            .ToListAsync();
}
