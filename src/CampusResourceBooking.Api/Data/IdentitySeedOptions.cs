namespace CampusResourceBooking.Api.Data;

public sealed class IdentitySeedOptions
{
    public const string SectionName = "IdentitySeed";

    public bool RunAtStartup { get; set; } = true;

    public List<SeedAccount> Users { get; set; } = [];
}

public sealed class SeedAccount
{
    public string Email { get; set; } = "";
    public string Password { get; set; } = "";
    public string Role { get; set; } = "";
}
