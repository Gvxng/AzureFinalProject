using System.ComponentModel.DataAnnotations;
using System.Net;
using CampusResourceBooking.Mvc.Models;
using CampusResourceBooking.Mvc.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CampusResourceBooking.Mvc.Controllers;

// Admin screens to add, edit, and retire resources. Antiforgery is validated globally for every POST.
[Authorize(Roles = "Admin")]
[ResponseCache(Location = ResponseCacheLocation.None, NoStore = true)]
public sealed class AdminResourcesController(BookingApiClient bookingApi) : Controller
{
    [HttpGet]
    public async Task<IActionResult> Retire(
        [FromRoute, Range(1, int.MaxValue)] int id, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid || id == 0)
        {
            return InvalidRetirementId();
        }

        var (status, resource) = await bookingApi.GetResourceAsync(id, cancellationToken);
        return resource is not null ? View(resource) : await this.HandleApiFailureAsync(status);
    }

    [HttpPost, ActionName(nameof(Retire))]
    public async Task<IActionResult> ConfirmRetirement(
        [FromRoute, Range(1, int.MaxValue)] int id, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid || id == 0)
        {
            return InvalidRetirementId();
        }

        var (status, problem) = await bookingApi.RetireResourceAsync(id, cancellationToken);
        if (status == HttpStatusCode.NoContent)
        {
            TempData["ResourceMessage"] = "Resource retired.";
            return RedirectToAction(nameof(ResourcesController.Index), "Resources");
        }

        if (status == HttpStatusCode.Conflict || (int)status >= 500)
        {
            return ShowRetirementFailure(status == HttpStatusCode.Conflict ? HttpStatusCode.Conflict : HttpStatusCode.ServiceUnavailable,
                problem?.Title ?? "Retirement could not be confirmed. Check the catalog before trying again.", id);
        }

        return await this.HandleApiFailureAsync(status);
    }

    private IActionResult InvalidRetirementId() =>
        ShowRetirementFailure(HttpStatusCode.BadRequest, "Choose a valid resource from the catalog to retire.");

    private IActionResult ShowRetirementFailure(HttpStatusCode status, string message, int? id = null)
    {
        var result = View("RetirementUnavailable", new ResourceRetirementFailure(id, message));
        result.StatusCode = (int)status;
        return result;
    }

    // GET /AdminResources/Create
    [HttpGet]
    public Task<IActionResult> Create(CancellationToken cancellationToken) =>
        ShowFormAsync(new ResourceForm(), cancellationToken);

    // POST /AdminResources/Create
    [HttpPost]
    public async Task<IActionResult> Create(ResourceForm form, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            return await ShowFormAsync(form, cancellationToken);
        }

        var (status, resource, problem) = await bookingApi.CreateResourceAsync(form, cancellationToken);
        return status == HttpStatusCode.Created && resource is not null
            ? ShowSaved(resource, "Resource created.")
            : await HandleWriteFailureAsync(status, problem, form, cancellationToken);
    }

    // GET /AdminResources/Edit/10
    [HttpGet]
    public async Task<IActionResult> Edit([FromRoute] int id, CancellationToken cancellationToken)
    {
        if (id <= 0)
        {
            return NotFound();
        }

        var (status, resource) = await bookingApi.GetResourceAsync(id, cancellationToken);
        if (resource is null)
        {
            if ((int)status >= 500)
            {
                Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
                return View("EditUnavailable", id);
            }

            return await this.HandleApiFailureAsync(status);
        }

        return await ShowFormAsync(new ResourceForm
        {
            Id = resource.Id,
            Name = resource.Name,
            CategoryId = resource.Category.Id,
            Description = resource.Description
        }, cancellationToken);
    }

    // POST /AdminResources/Edit/10
    [HttpPost]
    public async Task<IActionResult> Edit([FromRoute] int id, ResourceForm form, CancellationToken cancellationToken)
    {
        if (id <= 0)
        {
            return NotFound();
        }

        form.Id = id;
        if (!ModelState.IsValid)
        {
            return await ShowFormAsync(form, cancellationToken);
        }

        var (status, resource, problem) = await bookingApi.UpdateResourceAsync(id, form, cancellationToken);
        return status == HttpStatusCode.OK && resource is not null
            ? ShowSaved(resource, "Resource updated.")
            : await HandleWriteFailureAsync(status, problem, form, cancellationToken);
    }

    // After a successful save, show the result on the catalog details page.
    private IActionResult ShowSaved(ResourceDetail resource, string message)
    {
        TempData["ResourceMessage"] = message;
        return RedirectToAction(nameof(ResourcesController.Details), "Resources", new { id = resource.Id });
    }

    private async Task<IActionResult> HandleWriteFailureAsync(
        HttpStatusCode status, ApiProblem? problem, ResourceForm form, CancellationToken cancellationToken)
    {
        if (status is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
        {
            return await this.HandleApiFailureAsync(status);
        }

        if (status == HttpStatusCode.BadRequest && problem?.Errors is { Count: > 0 } errors)
        {
            // Show each API validation message beside its form field.
            foreach (var (field, messages) in errors)
            {
                var input = field switch
                {
                    "name" => nameof(ResourceForm.Name),
                    "categoryId" => nameof(ResourceForm.CategoryId),
                    "description" => nameof(ResourceForm.Description),
                    _ => string.Empty
                };

                foreach (var message in messages)
                {
                    ModelState.AddModelError(input, message);
                }
            }
        }
        else
        {
            ModelState.AddModelError(string.Empty, status switch
            {
                HttpStatusCode.NotFound => "This resource no longer exists. Return to the catalog.",
                HttpStatusCode.Conflict => problem?.Title ?? "This resource can no longer be edited.",
                HttpStatusCode.BadRequest => "Check the form, then try again.",
                _ => "The catalog service is temporarily unavailable. Try again later."
            });
        }

        return await ShowFormAsync(form, cancellationToken);
    }

    // Load the category choices from the API and render Create or Edit with the user's input.
    private async Task<IActionResult> ShowFormAsync(ResourceForm form, CancellationToken cancellationToken)
    {
        var (status, categories) = await bookingApi.GetCategoriesAsync(cancellationToken);
        if (categories is null && status is (HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden))
        {
            return await this.HandleApiFailureAsync(status);
        }

        if (categories is null)
        {
            Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
            ModelState.AddModelError(string.Empty,
                "Category choices are temporarily unavailable. You can retry with your selected category or reload for the full list.");
            form.Categories = form.CategoryId is > 0
                ? [new ResourceCategory(form.CategoryId.Value, $"Selected category #{form.CategoryId}")]
                : [];
        }
        else
        {
            form.Categories = categories;
        }

        return View(form.Id is null ? nameof(Create) : nameof(Edit), form);
    }
}
