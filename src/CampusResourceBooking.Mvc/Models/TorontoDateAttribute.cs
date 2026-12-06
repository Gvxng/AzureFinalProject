using System.ComponentModel.DataAnnotations;
using System.Globalization;

namespace CampusResourceBooking.Mvc.Models;

internal sealed class TorontoDateAttribute : ValidationAttribute
{
    public const string Message = "Enter a valid date as YYYY-MM-DD.";

    internal static DateOnly? Parse(string? value) =>
        DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
            ? date : null;

    public override bool IsValid(object? value) => value is null || Parse(value as string).HasValue;
}
