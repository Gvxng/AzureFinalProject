using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace CampusResourceBooking.Api.Models;

public sealed class BookingRequest
{
    [JsonNumberHandling(JsonNumberHandling.Strict)]
    [Range(1, int.MaxValue, ErrorMessage = "Select a valid resource.")]
    public int ResourceId { get; init; }

    public string? Date { get; init; }
    public string? StartTime { get; init; }
    public string? EndTime { get; init; }
}

public sealed record BookingResponse(
    int Id,
    int ResourceId,
    string ResourceName,
    DateTime StartUtc,
    DateTime EndUtc,
    string Status)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? OwnerAction { get; init; }
}

public sealed record AdminBookingResponse(
    int Id, int ResourceId, string ResourceName, DateTime StartUtc, DateTime EndUtc, string Status, string OwnerId);
