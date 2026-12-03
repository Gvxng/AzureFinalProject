using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using CampusResourceBooking.Api.Controllers;
using CampusResourceBooking.Api.Data;
using CampusResourceBooking.Api.Models;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;

namespace CampusResourceBooking.Tests;

public sealed class AuthApiFactory : WebApplicationFactory<AuthController>, IAsyncLifetime
{
    private readonly string databaseName = Guid.NewGuid().ToString();

    public const string Issuer = "BookingApiTests";
    public const string Audience = "BookingMvcTests";

    public string SigningKey { get; } = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));

    public IReadOnlyList<SeedAccount> Accounts { get; } =
    [
        CreateAccount("member-one@example.test", "Member"),
        CreateAccount("member-two@example.test", "Member"),
        CreateAccount("admin-one@example.test", "Admin"),
        CreateAccount("admin-two@example.test", "Admin")
    ];

    async Task IAsyncLifetime.InitializeAsync()
    {
        var initialization = Services.GetRequiredService<IdentityInitializationService>();
        await initialization.ExecuteTask!.WaitAsync(TimeSpan.FromSeconds(15));
        Assert.False(initialization.IsStartupProvisioningPending, "The test Identity store must be seeded before use.");

        // The in-memory provider applies HasData rows (categories and resources) only when it creates the store,
        // so recreate it with the catalog seed and provision the same Identity accounts again.
        await using var scope = Services.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<BookingDbContext>().Database;
        await database.EnsureDeletedAsync();
        await database.EnsureCreatedAsync();
        await scope.ServiceProvider.GetRequiredService<IdentityInitializer>().InitializeAsync();
    }

    Task IAsyncLifetime.DisposeAsync() => DisposeAsync().AsTask();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.ConfigureAppConfiguration((_, configuration) =>
        {
            var settings = new Dictionary<string, string?>
            {
                ["Jwt:Issuer"] = Issuer,
                ["Jwt:Audience"] = Audience,
                ["Jwt:SigningKey"] = SigningKey
            };

            for (var index = 0; index < Accounts.Count; index++)
            {
                var account = Accounts[index];
                settings[$"IdentitySeed:Users:{index}:Email"] = account.Email;
                settings[$"IdentitySeed:Users:{index}:Password"] = account.Password;
                settings[$"IdentitySeed:Users:{index}:Role"] = account.Role;
            }

            configuration.AddInMemoryCollection(settings);
        });
        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IDbContextOptionsConfiguration<BookingDbContext>>();
            services.AddDbContext<BookingDbContext>(options => options.UseInMemoryDatabase(databaseName));
        });
    }

    public async Task<HttpClient> CreateSignedInClientAsync(int accountIndex)
    {
        var client = CreateClient();
        var account = Accounts[accountIndex];
        using var response = await client.PostAsJsonAsync("/api/auth/token",
            new TokenRequest { Email = account.Email, Password = account.Password });
        response.EnsureSuccessStatusCode();
        var token = await response.Content.ReadFromJsonAsync<TokenResponse>();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token!.AccessToken);
        return client;
    }

    public static SeedAccount CreateAccount(string email, string role) =>
        new() { Email = email, Role = role, Password = $"Aa1!{Convert.ToHexString(RandomNumberGenerator.GetBytes(16))}" };
}
