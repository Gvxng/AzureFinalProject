namespace CampusResourceBooking.Api.Data;

public sealed class Resource
{
    public int Id { get; set; }
    public required string Name { get; set; }
    public string Description { get; set; } = "";
    public int CategoryId { get; set; }
    public ResourceCategory? Category { get; set; }

    // A retired resource leaves the active catalog but keeps its booking history.
    public bool IsRetired { get; set; }
}
