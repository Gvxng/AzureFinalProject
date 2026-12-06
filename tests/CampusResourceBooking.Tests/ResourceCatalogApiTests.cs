using System.Net.Http.Json;
using CampusResourceBooking.Api.Models;
using Xunit;

namespace CampusResourceBooking.Tests;

public sealed class ResourceCatalogApiTests(AuthApiFactory api) : IClassFixture<AuthApiFactory>
{
    [Fact]
    public async Task SeedCreatesTwentyActiveResourcesInTheAgreedCategories()
    {
        using var client = await api.CreateSignedInClientAsync(0);

        var resources = await client.GetFromJsonAsync<List<ResourceSummary>>("/api/resources");

        Assert.NotNull(resources);
        Assert.Equal(20, resources.Count);
        var counts = resources.GroupBy(resource => resource.Category.Name)
            .ToDictionary(group => group.Key, group => group.Count());
        Assert.Equal(8, counts["Classroom"]);
        Assert.Equal(4, counts["Study room"]);
        Assert.Equal(2, counts["Lab"]);
        Assert.Equal(4, counts["Projector"]);
        Assert.Equal(2, counts["Audiovisual kit"]);
    }
}
