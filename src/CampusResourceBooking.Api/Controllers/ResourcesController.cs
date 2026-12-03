using System.ComponentModel.DataAnnotations;
using CampusResourceBooking.Api.Data;
using CampusResourceBooking.Api.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace CampusResourceBooking.Api.Controllers;

[ApiController]
[Route("api")]
[Authorize(Roles = "Member,Admin")]
public sealed class ResourcesController(BookingDbContext context) : ControllerBase
{
    // GET /api/resources?search=room&category=2
    [HttpGet("resources")]
    public async Task<ActionResult<List<ResourceSummary>>> GetResources(
        [StringLength(100, ErrorMessage = "Search text cannot be longer than 100 characters.")] string? search,
        [Range(1, int.MaxValue, ErrorMessage = "Select a valid resource category.")] int? category)
    {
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

        return await query
            .OrderBy(resource => resource.Name)
            .Select(resource => new ResourceSummary(resource.Id, resource.Name,
                new CategoryResponse(resource.Category!.Id, resource.Category.Name)))
            .ToListAsync();
    }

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
