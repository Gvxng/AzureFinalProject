using System.ComponentModel.DataAnnotations;
using CampusResourceBooking.Api.Models;
using CampusResourceBooking.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CampusResourceBooking.Api.Controllers;

[ApiController]
[Route("api/admin/resources")]
[Authorize(Roles = "Admin")]
public sealed class AdminResourcesController(ResourceWriteService resources, ILogger<AdminResourcesController> logger) : ControllerBase
{
    [HttpPost]
    public async Task<ActionResult<ResourceDetail>> Create(ResourceWriteRequest request, CancellationToken cancellationToken)
    {
        var result = await resources.CreateAsync(request, cancellationToken);
        LogOutcome("Create", result.Status, result.Resource?.Id);
        return result.Resource is { } resource
            ? Created($"/api/resources/{resource.Id}", resource)
            : WriteFailure(result.Status);
    }

    [HttpPut("{id}")]
    public async Task<ActionResult<ResourceDetail>> Update(
        [FromRoute, Range(1, int.MaxValue, ErrorMessage = "The resource ID must be a positive integer.")] int id,
        ResourceWriteRequest request, CancellationToken cancellationToken)
    {
        var result = await resources.UpdateAsync(id, request, cancellationToken);
        LogOutcome("Edit", result.Status, id);
        return result.Resource is { } resource ? Ok(resource) : WriteFailure(result.Status);
    }

    private void LogOutcome(string operation, ResourceWriteStatus status, int? id) =>
        logger.LogInformation("Resource operation {ResourceOperation} returned {ResourceOutcome} for resource {ResourceId}.",
            operation, status.ToString(), id);

    private ActionResult WriteFailure(ResourceWriteStatus status) => status switch
    {
        ResourceWriteStatus.InvalidCategory =>
            ValidationProblem(new ValidationProblemDetails(new Dictionary<string, string[]>
            {
                ["categoryId"] = ["Select a valid resource category."]
            })),
        ResourceWriteStatus.NotFound =>
            Problem(statusCode: StatusCodes.Status404NotFound, title: "Resource not found."),
        ResourceWriteStatus.Retired =>
            Problem(statusCode: StatusCodes.Status409Conflict,
                title: "This resource has been retired and can no longer be edited."),
        _ => throw new InvalidOperationException($"Unexpected resource write status: {status}.")
    };
}
