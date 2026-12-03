namespace CampusResourceBooking.Mvc.Models;

public sealed record ResourceCategory(int Id, string Name);

public sealed record ResourceSummary(int Id, string Name, ResourceCategory Category);

public sealed record ResourceDetail(int Id, string Name, ResourceCategory Category, string Description);

public sealed class ResourceCatalogViewModel
{
    public string? Search { get; init; }
    public int? Category { get; init; }
    public List<ResourceCategory> Categories { get; init; } = [];
    public List<ResourceSummary> Resources { get; init; } = [];
}
