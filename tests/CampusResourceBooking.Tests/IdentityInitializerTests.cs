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
    public async Task StartupCreatesBothRolesAndAllConfiguredAccounts()
    {
        await using var scope = api.Services.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<IdentityUser>>();
        var roles = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();

        Assert.Equal(new[] { "Admin", "Member" }, await roles.Roles.OrderBy(role => role.Name).Select(role => role.Name).ToArrayAsync());
        Assert.Equal(4, await users.Users.CountAsync());
        foreach (var account in api.Accounts)
        {
            var user = await users.FindByEmailAsync(account.Email);
            Assert.NotNull(user);
            Assert.True(await users.CheckPasswordAsync(user, account.Password));
            Assert.Equal(account.Role, Assert.Single(await users.GetRolesAsync(user)));
        }
    }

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

    [Fact]
    public async Task InvalidSeedPasswordReportsIdentityFailure()
    {
        await using var scope = api.Services.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<IdentityUser>>();
        var roles = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();
        var badAccount = new SeedAccount { Email = "new-admin@example.test", Role = "Admin", Password = "weak" };
        var configuration = Options.Create(new IdentitySeedOptions { Users = [.. api.Accounts.Take(3), badAccount] });
        var initializer = new IdentityInitializer(roles, users, configuration,
            scope.ServiceProvider.GetRequiredService<BookingDbContext>());

        var error = await Assert.ThrowsAsync<InvalidOperationException>(initializer.InitializeAsync);

        Assert.Contains("IdentitySeed:Users:3", error.Message);
        Assert.Contains("PasswordTooShort", error.Message);
        Assert.Null(await users.FindByEmailAsync(badAccount.Email));
    }

    [Fact]
    public async Task ChangingSeededAdminToMemberRejectsMismatchAndPreservesAccount()
    {
        await using var scope = api.Services.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<IdentityUser>>();
        var roles = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();
        var adminAccount = api.Accounts[2];
        var admin = await users.FindByEmailAsync(adminAccount.Email);
        Assert.NotNull(admin);
        var before = (admin.Id, admin.PasswordHash);
        var configuration = Options.Create(new IdentitySeedOptions
        {
            Users =
            [
                AuthApiFactory.CreateAccount(adminAccount.Email, "Member"),
                api.Accounts[1],
                AuthApiFactory.CreateAccount(api.Accounts[0].Email, "Admin"),
                api.Accounts[3]
            ]
        });
        var initializer = new IdentityInitializer(roles, users, configuration,
            scope.ServiceProvider.GetRequiredService<BookingDbContext>());

        var error = await Assert.ThrowsAsync<InvalidOperationException>(initializer.InitializeAsync);

        Assert.Contains("IdentitySeed:Users:0 configures Member, but the existing account has role Admin", error.Message);
        var after = await users.Users.AsNoTracking().SingleAsync(user => user.Id == before.Id);
        Assert.Equal(before, (after.Id, after.PasswordHash));
        Assert.Equal("Admin", Assert.Single(await users.GetRolesAsync(after)));
        Assert.True(await users.CheckPasswordAsync(after, adminAccount.Password));
    }
}
