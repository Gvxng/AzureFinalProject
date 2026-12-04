using CampusResourceBooking.Api.Data;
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
    [InlineData("9999-12-31", "19:30", "20:00", "date")]
    public void RejectsInvalidWindows(string date, string startTime, string endTime, string errorField)
    {
        var result = BookingWindow.Validate(
            date, startTime, endTime, new DateTimeOffset(2026, 7, 15, 12, 1, 0, TimeSpan.Zero));

        Assert.Null(result.Window);
        Assert.Contains(errorField, result.Errors);
    }
    [Theory]
    [InlineData(30, 60, BookingStatus.Approved, false)]
    [InlineData(120, 150, BookingStatus.Approved, false)]
    [InlineData(45, 75, BookingStatus.Approved, true)]
    [InlineData(90, 150, BookingStatus.Approved, true)]
    [InlineData(30, 150, BookingStatus.Approved, true)]
    [InlineData(75, 105, BookingStatus.Approved, true)]
    [InlineData(60, 120, BookingStatus.Approved, true)]
    [InlineData(60, 120, BookingStatus.Pending, false)]
    public void OnlyApprovedIntervalsWithTimeInCommonConflict(
        int reservedStart, int reservedEnd, BookingStatus status, bool expected)
    {
        var day = new DateTimeOffset(2026, 7, 15, 12, 0, 0, TimeSpan.Zero);
        var request = new BookingWindow(day.AddMinutes(60), day.AddMinutes(120));
        var booking = new Booking
        {
            OwnerId = "member",
            StartUtc = day.AddMinutes(reservedStart),
            EndUtc = day.AddMinutes(reservedEnd),
            Status = status
        };

        var overlaps = request.ApprovedOverlap().Compile()(booking);

        Assert.Equal(expected, overlaps);
    }

    [Theory]
    [InlineData(1, BookingStatus.Pending, true)]
    [InlineData(0, BookingStatus.Pending, false)]
    [InlineData(-1, BookingStatus.Pending, false)]
    [InlineData(1, BookingStatus.Approved, false)]
    [InlineData(1, BookingStatus.Rejected, false)]
    [InlineData(1, BookingStatus.Cancelled, false)]
    public void ReviewEligibilityClosesAtTheRequestedStart(int secondsUntilStart, BookingStatus status, bool expected)
    {
        var now = new DateTimeOffset(2026, 7, 15, 12, 0, 0, TimeSpan.Zero);
        var booking = new Booking { OwnerId = "member", Status = status, StartUtc = now.AddSeconds(secondsUntilStart) };

        var isReviewable = Booking.ReviewableAt(now).Compile()(booking);

        Assert.Equal(expected, isReviewable);
    }
}
