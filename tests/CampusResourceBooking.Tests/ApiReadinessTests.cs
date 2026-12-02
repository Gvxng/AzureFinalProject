using System.Net;
using System.Net.Http.Json;
using CampusResourceBooking.Api.Data;
using CampusResourceBooking.Api.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;

namespace CampusResourceBooking.Tests;

public sealed class ApiReadinessTests
{
    private const string UnavailableSql =
        "Server=tcp:127.0.0.1,1;Database=Test;Integrated Security=True;Connect Timeout=1";

    [Fact]
    public async Task ApiServesReadinessAndSignInWhileSqlIsUnavailableAtStartup()
    {
        await using var configuration = new AuthApiFactory();
        await using var factory = configuration.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IDbContextOptionsConfiguration<BookingDbContext>>();
            services.AddDbContext<BookingDbContext>(options => options.UseSqlServer(UnavailableSql));
        }));
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/health/ready");
        var readiness = await response.Content.ReadFromJsonAsync<ReadinessResponse>();
        var account = configuration.Accounts[0];
        using var signIn = await client.PostAsJsonAsync("/api/auth/token",
            new TokenRequest { Email = account.Email, Password = account.Password });

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal("unavailable", readiness?.Status);
        await AssertSignInUnavailableAsync(signIn);
    }

    [Fact]
    public async Task SignInReturnsProblemDetailsWhenSqlFailsAfterIdentityInitialization()
    {
        var databaseName = Guid.NewGuid().ToString();
        var sqlUnavailable = false;
        await using var configuration = new AuthApiFactory();
        await using var factory = configuration.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IDbContextOptionsConfiguration<BookingDbContext>>();
            services.AddDbContext<BookingDbContext>(options =>
            {
                if (sqlUnavailable)
                {
                    options.UseSqlServer(UnavailableSql);
                }
                else
                {
                    options.UseInMemoryDatabase(databaseName);
                }
            });
        }));
        using var client = factory.CreateClient();
        var initialization = factory.Services.GetRequiredService<IdentityInitializationService>();
        await initialization.ExecuteTask!.WaitAsync(TimeSpan.FromSeconds(15));
        Assert.False(initialization.IsStartupProvisioningPending);
        var account = configuration.Accounts[0];
        var request = new TokenRequest { Email = account.Email, Password = account.Password };
        using var initialSignIn = await client.PostAsJsonAsync("/api/auth/token", request);
        Assert.Equal(HttpStatusCode.OK, initialSignIn.StatusCode);

        sqlUnavailable = true;
        using var unavailableSignIn = await client.PostAsJsonAsync("/api/auth/token", request);

        await AssertSignInUnavailableAsync(unavailableSignIn);
    }

    private static async Task AssertSignInUnavailableAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>();
        Assert.NotNull(problem);
        Assert.Equal(503, problem.Status);
        Assert.Equal("Sign-in is temporarily unavailable.", problem.Title);
    }
}
