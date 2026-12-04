using CampusResourceBooking.Api.Data;
using CampusResourceBooking.Api.Models;
using CampusResourceBooking.Api.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Storage;
using Xunit;

namespace CampusResourceBooking.Tests;

public sealed class ResourceEditConcurrencyTests
{
    [Fact]
    public async Task EditDoesNotOverwriteResourceRetiredAfterItsInitialRead()
    {
        var options = new DbContextOptionsBuilder<BookingDbContext>()
            .UseInMemoryDatabase("ResourceEdits", new InMemoryDatabaseRoot()).Options;
        await using var retirement = new BookingDbContext(options);
        await retirement.Database.EnsureCreatedAsync();
        var original = await retirement.Resources.FirstAsync(resource => resource.Id == 1);

        var editOptions = new DbContextOptionsBuilder<BookingDbContext>(options)
            .AddInterceptors(new RetireBeforeSave(async cancellationToken =>
            {
                original.IsRetired = true;
                await retirement.SaveChangesAsync(cancellationToken);
            })).Options;
        await using var editor = new BookingDbContext(editOptions);
        var service = new ResourceWriteService(editor, TimeProvider.System);

        var result = await service.UpdateAsync(1, new ResourceWriteRequest
        {
            Name = "Edited classroom", CategoryId = 2, Description = "Edited description."
        }, CancellationToken.None);

        Assert.Equal(ResourceWriteStatus.EditBlockedByRetirement, result.Status);
        Assert.Null(result.Resource);
        var saved = await retirement.Resources.AsNoTracking().FirstAsync(resource => resource.Id == 1);
        Assert.True(saved.IsRetired);
        Assert.Equal(original.Name, saved.Name);
        Assert.Equal(original.CategoryId, saved.CategoryId);
        Assert.Equal(original.Description, saved.Description);
    }

    private sealed class RetireBeforeSave(Func<CancellationToken, Task> retire) : SaveChangesInterceptor
    {
        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData,
            InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            await retire(cancellationToken);
            return result;
        }
    }
}
