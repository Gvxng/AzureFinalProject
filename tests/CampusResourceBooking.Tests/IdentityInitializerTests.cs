using CampusResourceBooking.Api.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Xunit;

namespace CampusResourceBooking.Tests;

public sealed class IdentityInitializerTests(AuthApiFactory api) : IClassFixture<AuthApiFactory>
{
    [Fact]
    public async Task RerunKeepsExistingIdsAndPasswordsAndRestoresMissingRole()
    {
        await using var scope = api.Services.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<IdentityUser>>();
        var roles = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();
        var before = await users.Users.ToDictionaryAsync(user => user.Email!, user => new { user.Id, user.PasswordHash });
        var changedConfiguration = new IdentitySeedOptions
        {
            Users = api.Accounts.Select(account => AuthApiFactory.CreateAccount(account.Email, account.Role)).ToList()
        };
        var userWithoutRole = await users.FindByEmailAsync(api.Accounts[0].Email);
        Assert.NotNull(userWithoutRole);
        Assert.True((await users.RemoveFromRoleAsync(userWithoutRole, "Member")).Succeeded);
        var initializer = new IdentityInitializer(roles, users, Options.Create(changedConfiguration),
            scope.ServiceProvider.GetRequiredService<BookingDbContext>());

        await initializer.InitializeAsync();
        await initializer.InitializeAsync();

        var after = await users.Users.AsNoTracking().ToListAsync();
        Assert.Equal(4, after.Count);
        Assert.Equal(2, await roles.Roles.CountAsync());
        foreach (var user in after)
        {
            Assert.Equal(before[user.Email!], new { user.Id, user.PasswordHash });
            var account = Assert.Single(api.Accounts, account => account.Email == user.Email);
            Assert.Equal(account.Role, Assert.Single(await users.GetRolesAsync(user)));
        }
    }
}
