namespace CampusResourceBooking.Api.Models;

public sealed record CategoryResponse(int Id, string Name);

public sealed record ResourceSummary(int Id, string Name, CategoryResponse Category);

public sealed record ResourceDetail(int Id, string Name, CategoryResponse Category, string Description);
