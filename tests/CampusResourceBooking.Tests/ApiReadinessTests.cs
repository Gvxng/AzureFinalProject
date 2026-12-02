using System.Net;
using System.Net.Http.Json;
using CampusResourceBooking.Api.Data;
using CampusResourceBooking.Api.Models;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;

namespace CampusResourceBooking.Tests;

public sealed class ApiReadinessTests
{
    [Fact]
    public async Task ApiServesReadinessAndSignInWhileSqlIsUnavailableAtStartup()
    {
        await using var configuration = new AuthApiFactory();
        await using var factory = configuration.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IDbContextOptionsConfiguration<BookingDbContext>>();
            services.AddDbContext<BookingDbContext>(options => options.UseSqlServer(
                "Server=tcp:127.0.0.1,1;Database=Test;Integrated Security=True;Connect Timeout=1"));
        }));
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/health/ready");
        var readiness = await response.Content.ReadFromJsonAsync<ReadinessResponse>();
        var account = configuration.Accounts[0];
        using var signIn = await client.PostAsJsonAsync("/api/auth/token",
            new TokenRequest { Email = account.Email, Password = account.Password });

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal("unavailable", readiness?.Status);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, signIn.StatusCode);
    }
}
