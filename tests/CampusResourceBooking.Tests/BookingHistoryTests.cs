using CampusResourceBooking.Api.Data;
using CampusResourceBooking.Api.Services;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace CampusResourceBooking.Tests;

public sealed class BookingHistoryTests
{
    [Theory]
    [InlineData(-1L, "Pending")]
    [InlineData(0L, "Expired")]
    [InlineData(1L, "Expired")]
    public async Task PendingHistoryEntryExpiresAtTheRequestedStart(long ticksFromStart, string expectedStatus)
    {
        const string ownerId = "booking-owner";
        var start = new DateTimeOffset(2026, 7, 15, 13, 0, 0, TimeSpan.Zero);
        var options = new DbContextOptionsBuilder<BookingDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        await using var database = new BookingDbContext(options);
        database.Bookings.Add(new Booking
        {
            Resource = new Resource { Name = "Study Room 2" },
            OwnerId = ownerId,
            StartUtc = start,
            EndUtc = start.AddMinutes(30),
            Status = BookingStatus.Pending
        });
        await database.SaveChangesAsync();
        var service = new BookingService(database, new FrozenClock(start.AddTicks(ticksFromStart)));

        var history = await service.GetMineAsync(ownerId, CancellationToken.None);

        Assert.Equal(expectedStatus, Assert.Single(history).Status);
    }

    private sealed class FrozenClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
