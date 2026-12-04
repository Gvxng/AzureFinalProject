using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace CampusResourceBooking.Api.Data;

public sealed class IdentityInitializer(
    RoleManager<IdentityRole> roles,
    UserManager<IdentityUser> users,
    IOptions<IdentitySeedOptions> options,
    BookingDbContext database)
{
    private static readonly string[] RequiredRoles = ["Member", "Admin"];

    public Task InitializeAsync() => InitializeAsync(CancellationToken.None);

    public async Task InitializeAsync(CancellationToken cancellationToken)
    {
        if (!database.Database.IsRelational())
        {
            await SeedAsync();
            return;
        }

        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        // Both startup and --initialize use the same database lock before checking Identity rows.
        if (!await SqlApplicationLock.TryAcquireAsync(
            transaction, "CampusResourceBooking:IdentitySeed", 15000, cancellationToken))
        {
            throw new TimeoutException("Another API instance is initializing the Identity store.");
        }

        await SeedAsync();
        await transaction.CommitAsync(cancellationToken);
    }

    private async Task SeedAsync()
    {
        var accounts = options.Value.Users;
        var emailValidator = new EmailAddressAttribute();
        if (accounts.Count != 4 ||
            RequiredRoles.Any(role => accounts.Count(account => account.Role == role) != 2) ||
            accounts.Any(account => string.IsNullOrWhiteSpace(account.Email) ||
                account.Email != account.Email.Trim() || account.Email.Length > 256 ||
                !emailValidator.IsValid(account.Email) || string.IsNullOrWhiteSpace(account.Password)) ||
            accounts.Select(account => users.NormalizeEmail(account.Email)).Distinct().Count() != 4)
        {
            throw new InvalidOperationException(
                "IdentitySeed:Users must provide two Member and two Admin accounts with distinct, valid emails and passwords.");
        }

        foreach (var role in RequiredRoles)
        {
            if (!await roles.RoleExistsAsync(role))
            {
                EnsureSucceeded(await roles.CreateAsync(new IdentityRole(role)), $"create the {role} role");
            }
        }

        for (var index = 0; index < accounts.Count; index++)
        {
            var account = accounts[index];
            var user = await users.FindByEmailAsync(account.Email);
            if (user is null)
            {
                user = new IdentityUser { UserName = account.Email, Email = account.Email };
                EnsureSucceeded(await users.CreateAsync(user, account.Password), $"create IdentitySeed:Users:{index}");
            }

            var assignedRoles = await users.GetRolesAsync(user);
            var conflictingRole = assignedRoles.FirstOrDefault(role =>
                RequiredRoles.Contains(role, StringComparer.OrdinalIgnoreCase) && role != account.Role);
            if (conflictingRole is not null)
            {
                throw new InvalidOperationException(
                    $"IdentitySeed:Users:{index} configures {account.Role}, but the existing account has role {conflictingRole}.");
            }

            if (!assignedRoles.Contains(account.Role))
            {
                EnsureSucceeded(await users.AddToRoleAsync(user, account.Role),
                    $"assign the {account.Role} role to IdentitySeed:Users:{index}");
            }
        }
    }

    private static void EnsureSucceeded(IdentityResult result, string operation)
    {
        if (!result.Succeeded)
        {
            var errors = string.Join(", ", result.Errors.Select(error => error.Code));
            throw new InvalidOperationException($"Could not {operation}. Identity errors: {errors}.");
        }
    }
}
