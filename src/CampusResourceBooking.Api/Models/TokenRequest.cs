using System.ComponentModel.DataAnnotations;

namespace CampusResourceBooking.Api.Models;

public sealed class TokenRequest
{
    [Required, EmailAddress, StringLength(256)]
    public string Email { get; init; } = "";

    [Required]
    public string Password { get; init; } = "";
}
