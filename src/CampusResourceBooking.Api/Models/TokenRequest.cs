using System.ComponentModel.DataAnnotations;

namespace CampusResourceBooking.Api.Models;

public sealed record TokenRequest(
    [Required, EmailAddress, StringLength(256)] string Email,
    [Required] string Password);
