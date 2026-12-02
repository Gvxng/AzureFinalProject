using System.Net;
using System.Net.Http.Headers;
using CampusResourceBooking.Mvc.Models;
using Microsoft.AspNetCore.Authentication;

namespace CampusResourceBooking.Mvc.Services;

public sealed class BookingApiClient(HttpClient httpClient, IHttpContextAccessor httpContext)
{
    public const string AccessTokenName = "access_token";

    public async Task<bool> IsReadyAsync(CancellationToken cancellationToken)
    {
        try
        {
            using var response = await httpClient.GetAsync("/health/ready", HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            return response.IsSuccessStatusCode;
        }
        catch (HttpRequestException)
        {
            return false;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return false;
        }
    }

    public async Task<TokenResponse?> SignInAsync(string email, string password, CancellationToken cancellationToken)
    {
        using var response = await httpClient.PostAsJsonAsync("/api/auth/token", new { email, password }, cancellationToken);
        if (response.StatusCode == HttpStatusCode.Unauthorized)
        {
            return null;
        }

        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<TokenResponse>(cancellationToken)
            ?? throw new HttpRequestException("The booking API returned an empty sign-in response.");
    }

    public async Task<HttpStatusCode> CheckAccessAsync(bool admin, CancellationToken cancellationToken)
    {
        var token = await httpContext.HttpContext!.GetTokenAsync(AccessTokenName);
        if (string.IsNullOrEmpty(token))
        {
            return HttpStatusCode.Unauthorized;
        }

        using var request = new HttpRequestMessage(HttpMethod.Get, admin ? "/api/auth/admin" : "/api/auth/member");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var response = await httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        return response.StatusCode;
    }
}
