using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace CampusResourceBooking.Api.Models;

// Request body for POST /api/admin/resources and PUT /api/admin/resources/{id}.
public sealed class ResourceWriteRequest
{
    [Required(ErrorMessage = "Enter a resource name.")]
    [StringLength(100, ErrorMessage = "The name cannot be longer than 100 characters.")]
    public string? Name { get; init; }

    [JsonNumberHandling(JsonNumberHandling.Strict)]
    [Range(1, int.MaxValue, ErrorMessage = "Select a valid resource category.")]
    public int CategoryId { get; init; }

    [Required(AllowEmptyStrings = true, ErrorMessage = "Supply a description or an empty string.")]
    [StringLength(500, ErrorMessage = "The description cannot be longer than 500 characters.")]
    public string? Description { get; init; }
}

public sealed record CategoryResponse(int Id, string Name);

public sealed record ResourceSummary(int Id, string Name, CategoryResponse Category);

public sealed record ResourceDetail(int Id, string Name, CategoryResponse Category, string Description);

// GET /api/resources/{id}/availability: Toronto HH:mm intervals for one date.
public sealed record AvailabilityResponse(int ResourceId, string Date, List<TimeInterval> Free, List<TimeInterval> Busy);

public sealed record TimeInterval(string StartTime, string EndTime);
