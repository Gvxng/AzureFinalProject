using System.ComponentModel.DataAnnotations;
using CampusResourceBooking.Api.Data;
using CampusResourceBooking.Api.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace CampusResourceBooking.Api.Controllers;

[ApiController]
[Route("api/admin/resources")]
[Authorize(Roles = "Admin")]
public sealed class AdminResourcesController(BookingDbContext context) : ControllerBase
{
    // POST /api/admin/resources
    [HttpPost]
    public async Task<ActionResult<ResourceDetail>> Create(ResourceWriteRequest request, CancellationToken cancellationToken)
    {
        var category = await FindCategoryAsync(request.CategoryId, cancellationToken);
        if (category is null)
        {
            return InvalidCategory();
        }

        var resource = new Resource
        {
            Name = request.Name!.Trim(),
            CategoryId = category.Id,
            Description = request.Description?.Trim() ?? ""
        };
        context.Resources.Add(resource);
        await context.SaveChangesAsync(cancellationToken);

        return Created($"/api/resources/{resource.Id}", ToDetail(resource, category));
    }

    // PUT /api/admin/resources/10
    [HttpPut("{id}")]
    public async Task<ActionResult<ResourceDetail>> Update(
        [FromRoute, Range(1, int.MaxValue, ErrorMessage = "The resource ID must be a positive integer.")] int id,
        ResourceWriteRequest request, CancellationToken cancellationToken)
    {
        var resource = await context.Resources.FindAsync([id], cancellationToken);
        if (resource is null)
        {
            return Problem(statusCode: StatusCodes.Status404NotFound, title: "Resource not found.");
        }

        if (resource.IsRetired)
        {
            return Problem(statusCode: StatusCodes.Status409Conflict,
                title: "This resource has been retired and can no longer be edited.");
        }

        var category = await FindCategoryAsync(request.CategoryId, cancellationToken);
        if (category is null)
        {
            return InvalidCategory();
        }

        resource.Name = request.Name!.Trim();
        resource.CategoryId = category.Id;
        resource.Description = request.Description?.Trim() ?? "";
        await context.SaveChangesAsync(cancellationToken);

        return Ok(ToDetail(resource, category));
    }

    private Task<ResourceCategory?> FindCategoryAsync(int categoryId, CancellationToken cancellationToken) =>
        context.ResourceCategories.AsNoTracking()
            .FirstOrDefaultAsync(category => category.Id == categoryId, cancellationToken);

    // A positive category ID that is not in the seed gets the same field error as an invalid one.
    private ActionResult InvalidCategory() =>
        ValidationProblem(new ValidationProblemDetails(new Dictionary<string, string[]>
        {
            ["categoryId"] = ["Select a valid resource category."]
        }));

    private static ResourceDetail ToDetail(Resource resource, ResourceCategory category) =>
        new(resource.Id, resource.Name, new CategoryResponse(category.Id, category.Name), resource.Description);
}
