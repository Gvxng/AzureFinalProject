using System.ComponentModel.DataAnnotations;
using System.Globalization;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.ModelBinding.Validation;

namespace CampusResourceBooking.Mvc.Models;

// GET /api/resources/{id}/availability: free and busy Toronto times for one date.
public sealed record ResourceAvailability(int ResourceId, string Date, List<TimeInterval> Free, List<TimeInterval> Busy);

public sealed record TimeInterval(string StartTime, string EndTime);

// Accepts an empty value or a YYYY-MM-DD date in the range the API accepts.
internal sealed class AvailabilityDateAttribute : ValidationAttribute
{
    public const string Message = "Enter a valid date between 2000-01-01 and 2100-12-31.";

    internal static DateOnly? Parse(string? value) =>
        DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
        && date >= new DateOnly(2000, 1, 1) && date <= new DateOnly(2100, 12, 31) ? date : null;

    public override bool IsValid(object? value) => value is null || Parse(value as string).HasValue;
}

public sealed class ResourceDetailsViewModel
{
    [Display(Name = "Date")]
    [AvailabilityDate(ErrorMessage = AvailabilityDateAttribute.Message)]
    public string? Date { get; set; }

    // Filled by the controller. ValidateNever: a non-nullable property would otherwise count as required.
    [BindNever, ValidateNever]
    public ResourceDetail Resource { get; set; } = null!;

    // Null when the availability could not be loaded.
    [BindNever]
    public ResourceAvailability? Availability { get; set; }
}

public sealed record ResourceRetirementFailure(int? Id, string Message);

public sealed record ResourceCategory(int Id, string Name);

public sealed record ResourceSummary(int Id, string Name, ResourceCategory Category);

public sealed record ResourceDetail(int Id, string Name, ResourceCategory Category, string Description);

// Admin form for creating and editing a resource (Views/AdminResources).
public sealed class ResourceForm
{
    // Null when creating, set when editing.
    [BindNever]
    public int? Id { get; set; }

    [Required(ErrorMessage = "Enter a resource name.")]
    [StringLength(100, ErrorMessage = "The name cannot be longer than 100 characters.")]
    public string? Name { get; set; }

    [Display(Name = "Category")]
    [Required(ErrorMessage = "Select a category.")]
    [Range(1, int.MaxValue, ErrorMessage = "Select a valid category.")]
    public int? CategoryId { get; set; }

    [StringLength(500, ErrorMessage = "The description cannot be longer than 500 characters.")]
    public string? Description { get; set; }

    [BindNever]
    public List<ResourceCategory> Categories { get; set; } = [];
}

// Problem Details body returned by resource writes.
public sealed record ApiProblem(string? Title, Dictionary<string, string[]>? Errors);

public sealed class ResourceCatalogViewModel
{
    // Filters come from the query string and are validated server-side.
    [Display(Name = "Name")]
    [StringLength(100, ErrorMessage = "Search text cannot be longer than 100 characters.")]
    public string? Search { get; set; }

    [Display(Name = "Category")]
    [Range(1, int.MaxValue, ErrorMessage = "Select a valid category.")]
    public int? Category { get; set; }

    [Display(Name = "Available on")]
    [AvailabilityDate(ErrorMessage = AvailabilityDateAttribute.Message)]
    public string? Date { get; set; }

    // Filled by the controller from the API, never from the request.
    [BindNever]
    public List<ResourceCategory> Categories { get; set; } = [];

    [BindNever]
    public List<ResourceSummary> Resources { get; set; } = [];
}
