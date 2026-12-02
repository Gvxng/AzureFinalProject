namespace CampusResourceBooking.Api.Models;

public sealed record TokenResponse(string AccessToken, int ExpiresInSeconds, string[] Roles, string UserId);
