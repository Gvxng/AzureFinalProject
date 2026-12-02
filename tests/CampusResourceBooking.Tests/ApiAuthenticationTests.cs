using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using CampusResourceBooking.Api.Data;
using CampusResourceBooking.Api.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;
using Xunit;

namespace CampusResourceBooking.Tests;

public sealed class ApiAuthenticationTests(AuthApiFactory api) : IClassFixture<AuthApiFactory>
{
    [Theory]
    [InlineData(0, "Member")]
    [InlineData(2, "Admin")]
    public async Task ValidLoginIssuesFifteenMinuteTokenWithIdentityIdAndRole(int accountIndex, string role)
    {
        var account = api.Accounts[accountIndex];
        using var client = api.CreateClient();
        await using var scope = api.Services.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<IdentityUser>>();
        var user = await users.FindByEmailAsync(account.Email);
        Assert.NotNull(user);
        var beforeLogin = DateTime.UtcNow.AddSeconds(-1);

        var result = await SignInAsync(client, account);

        var token = new JwtSecurityTokenHandler().ReadJwtToken(result.AccessToken);
        Assert.Equal(user.Id, result.UserId);
        Assert.Equal(user.Id, Assert.Single(token.Claims, claim => claim.Type == ClaimTypes.NameIdentifier).Value);
        Assert.Equal(role, Assert.Single(token.Claims, claim => claim.Type == ClaimTypes.Role).Value);
        Assert.Equal(role, Assert.Single(result.Roles));
        Assert.Equal(AuthApiFactory.Issuer, token.Issuer);
        Assert.Equal(AuthApiFactory.Audience, Assert.Single(token.Audiences));
        Assert.Equal(900, result.ExpiresInSeconds);
        Assert.Equal(TimeSpan.FromMinutes(15), token.ValidTo - token.ValidFrom);
        Assert.InRange(token.ValidFrom, beforeLogin, DateTime.UtcNow);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task InvalidCredentialsReturnGenericUnauthorizedProblem(bool unknownEmail)
    {
        using var client = api.CreateClient();
        var email = unknownEmail ? "missing@example.test" : api.Accounts[1].Email;

        using var response = await client.PostAsJsonAsync("/api/auth/token",
            new TokenRequest { Email = email, Password = "incorrect-password" });

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.Contains("Invalid email or password.", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task InvalidTokenRequestReturnsCamelCaseValidationKeys()
    {
        using var client = api.CreateClient();

        using var response = await client.PostAsJsonAsync("/api/auth/token", new TokenRequest { Email = "invalid-email" });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var problem = await response.Content.ReadFromJsonAsync<ValidationProblemDetails>();
        Assert.NotNull(problem);
        Assert.Equal(new[] { "email", "password" }, problem.Errors.Keys.Order());
    }

    [Theory]
    [InlineData("""{"email":123,"password":"example"}""", "email")]
    [InlineData("""{"Email":123,"password":"example"}""", "email")]
    [InlineData("""{"eMail":123,"password":"example"}""", "email")]
    [InlineData("""{"email":"member@example.test","password":123}""", "password")]
    [InlineData("""{"email":"member@example.test","pAssWoRd":123}""", "password")]
    [InlineData("""[]""", "")]
    [InlineData("", "")]
    [InlineData("null", "")]
    public async Task InvalidJsonBodiesReturnContractValidationKeys(string json, string expectedKey)
    {
        using var client = api.CreateClient();
        using var content = new StringContent(json, Encoding.UTF8, "application/json");

        using var response = await client.PostAsync("/api/auth/token", content);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var problem = await response.Content.ReadFromJsonAsync<ValidationProblemDetails>();
        Assert.NotNull(problem);
        var error = Assert.Single(problem.Errors);
        Assert.Equal(expectedKey, error.Key);
        Assert.NotEmpty(error.Value);
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("malformed")]
    [InlineData("signature")]
    [InlineData("issuer")]
    [InlineData("audience")]
    [InlineData("expired")]
    public async Task InvalidBearerAuthenticationReturnsUnauthorized(string defect)
    {
        using var client = api.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/auth/admin");
        if (defect != "missing")
        {
            var token = defect == "malformed" ? "not-a-jwt" : MakeToken(defect);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("Bearer", Assert.Single(response.Headers.WwwAuthenticate).Scheme);
    }

    [Theory]
    [InlineData(0, HttpStatusCode.Forbidden)]
    [InlineData(2, HttpStatusCode.NoContent)]
    public async Task AdminOperationDistinguishesMemberAndAdmin(int accountIndex, HttpStatusCode expected)
    {
        using var client = api.CreateClient();
        var token = await SignInAsync(client, api.Accounts[accountIndex]);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token.AccessToken);

        using var admin = await client.GetAsync("/api/auth/admin");
        using var member = await client.GetAsync("/api/auth/member");

        Assert.Equal(expected, admin.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, member.StatusCode);
    }

    private static async Task<TokenResponse> SignInAsync(HttpClient client, SeedAccount account)
    {
        using var response = await client.PostAsJsonAsync("/api/auth/token",
            new TokenRequest { Email = account.Email, Password = account.Password });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var result = await response.Content.ReadFromJsonAsync<TokenResponse>();
        return Assert.IsType<TokenResponse>(result);
    }

    private string MakeToken(string defect)
    {
        var key = defect == "signature" ? System.Security.Cryptography.RandomNumberGenerator.GetHexString(64) : api.SigningKey;
        var now = DateTime.UtcNow;
        var token = new JwtSecurityToken(
            issuer: defect == "issuer" ? "wrong-issuer" : AuthApiFactory.Issuer,
            audience: defect == "audience" ? "wrong-audience" : AuthApiFactory.Audience,
            claims: [new Claim(ClaimTypes.NameIdentifier, "account-id"), new Claim(ClaimTypes.Role, "Admin")],
            notBefore: now.AddMinutes(-10),
            expires: defect == "expired" ? now.AddMinutes(-1) : now.AddMinutes(10),
            signingCredentials: new SigningCredentials(new SymmetricSecurityKey(Encoding.UTF8.GetBytes(key)), SecurityAlgorithms.HmacSha256));
        return new JwtSecurityTokenHandler().WriteToken(token);
    }
}
