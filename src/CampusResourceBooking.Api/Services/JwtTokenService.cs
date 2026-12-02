using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using CampusResourceBooking.Api.Models;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace CampusResourceBooking.Api.Services;

public sealed class JwtTokenService(IOptions<JwtOptions> options, TimeProvider clock)
{
    private const int LifetimeSeconds = 15 * 60;

    public TokenResponse Issue(string userId, string[] roles)
    {
        var settings = options.Value;
        var now = clock.GetUtcNow().UtcDateTime;
        var claims = new List<Claim> { new(ClaimTypes.NameIdentifier, userId) };
        claims.AddRange(roles.Select(role => new Claim(ClaimTypes.Role, role)));
        var token = new JwtSecurityToken(
            issuer: settings.Issuer,
            audience: settings.Audience,
            claims: claims,
            notBefore: now,
            expires: now.AddSeconds(LifetimeSeconds),
            signingCredentials: new SigningCredentials(SigningKey(settings), SecurityAlgorithms.HmacSha256));

        return new TokenResponse(new JwtSecurityTokenHandler().WriteToken(token), LifetimeSeconds, roles, userId);
    }

    internal static SymmetricSecurityKey SigningKey(JwtOptions settings) =>
        new(Encoding.UTF8.GetBytes(settings.SigningKey));
}
