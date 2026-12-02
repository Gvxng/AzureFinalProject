using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using CampusResourceBooking.Mvc.Models;
using Microsoft.AspNetCore.Authentication;

namespace CampusResourceBooking.Mvc.Services;

public sealed class BookingApiClient(HttpClient httpClient, IHttpContextAccessor httpContext)
{
    public const string AccessTokenName = "access_token";

    public async Task<bool> IsReadyAsync(CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/health/ready");
        using var response = await SendAsync(request, cancellationToken);
        return response?.IsSuccessStatusCode == true;
    }

    public async Task<(HttpStatusCode Status, TokenResponse? Token)> SignInAsync(
        string email, string password, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/token")
        {
            Content = JsonContent.Create(new { email, password })
        };
        using var response = await SendAsync(request, cancellationToken);
        if (response?.StatusCode != HttpStatusCode.OK)
        {
            return (response?.StatusCode ?? HttpStatusCode.ServiceUnavailable, null);
        }

        try
        {
            return (HttpStatusCode.OK, await response.Content.ReadFromJsonAsync<TokenResponse>(cancellationToken));
        }
        catch (JsonException)
        {
            return (HttpStatusCode.ServiceUnavailable, null);
        }
    }

    public Task<HttpStatusCode> CheckMemberAccessAsync(CancellationToken cancellationToken) =>
        CheckAccessAsync("/api/auth/member", cancellationToken);

    public Task<HttpStatusCode> CheckAdminAccessAsync(CancellationToken cancellationToken) =>
        CheckAccessAsync("/api/auth/admin", cancellationToken);

    private async Task<HttpStatusCode> CheckAccessAsync(string path, CancellationToken cancellationToken)
    {
        var token = await httpContext.HttpContext!.GetTokenAsync(AccessTokenName);
        if (string.IsNullOrEmpty(token))
        {
            return HttpStatusCode.Unauthorized;
        }

        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var response = await SendAsync(request, cancellationToken);
        return response?.StatusCode ?? HttpStatusCode.ServiceUnavailable;
    }

    private async Task<HttpResponseMessage?> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        try
        {
            return await httpClient.SendAsync(request, cancellationToken);
        }
        catch (HttpRequestException)
        {
            return null;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return null;
        }
    }
}
