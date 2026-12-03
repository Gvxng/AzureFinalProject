using CampusResourceBooking.Api.Services;
using Xunit;

namespace CampusResourceBooking.Tests;

public class BookingWindowTests
{
    [Theory]
    [InlineData("2026-01-15", "08:00", "08:30", "2026-01-15T13:00:00Z")]
    [InlineData("2026-07-15", "19:30", "20:00", "2026-07-15T23:30:00Z")]
    public void AcceptsCampusBoundariesAndUsesTorontoOffset(
        string date, string startTime, string endTime, string expectedStart)
    {
        var result = BookingWindow.Validate(
            date, startTime, endTime, new DateTimeOffset(2025, 1, 1, 0, 0, 0, TimeSpan.Zero));

        Assert.Empty(result.Errors);
        Assert.Equal(DateTimeOffset.Parse(expectedStart), result.Window!.Value.StartUtc);
        Assert.Equal(TimeSpan.FromMinutes(30), result.Window.Value.EndUtc - result.Window.Value.StartUtc);
    }

    [Theory]
    [InlineData("2026-07-15", "07:59", "08:30", "startTime")]
    [InlineData("2026-07-15", "19:30", "20:01", "endTime")]
    [InlineData("2026-07-15", "09:00", "09:29", "endTime")]
    [InlineData("2026-07-15", "19:30", "08:30", "endTime")]
    [InlineData("2026-07-15", "08:00", "08:30", "startTime")]
    [InlineData("2026-07-15", "08:01", "08:31", "startTime")]
    [InlineData("2026-02-30", "10:00", "10:30", "date")]
    [InlineData("2026-07-15", "10:00", "10:30:00", "endTime")]
    public void RejectsInvalidWindows(string date, string startTime, string endTime, string errorField)
    {
        var result = BookingWindow.Validate(
            date, startTime, endTime, new DateTimeOffset(2026, 7, 15, 12, 1, 0, TimeSpan.Zero));

        Assert.Null(result.Window);
        Assert.Contains(errorField, result.Errors);
    }
}
