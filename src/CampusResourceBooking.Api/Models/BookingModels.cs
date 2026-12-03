using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace CampusResourceBooking.Api.Models;

public sealed record BookingRequest(
    [property: JsonNumberHandling(JsonNumberHandling.Strict)]
    [Range(1, int.MaxValue, ErrorMessage = "Select a valid resource.")] int ResourceId,
    string? Date,
    string? StartTime,
    string? EndTime);

public sealed record BookingResponse(
    int Id,
    int ResourceId,
    string ResourceName,
    DateTime StartUtc,
    DateTime EndUtc,
    string Status);
