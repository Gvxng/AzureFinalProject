using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using CampusResourceBooking.Mvc.Models;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.WebUtilities;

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
        return await ReadJsonAsync<TokenResponse>(response, cancellationToken);
    }

    public Task<HttpStatusCode> CheckMemberAccessAsync(CancellationToken cancellationToken) =>
        CheckAccessAsync("/api/auth/member", cancellationToken);

    public Task<HttpStatusCode> CheckAdminAccessAsync(CancellationToken cancellationToken) =>
        CheckAccessAsync("/api/auth/admin", cancellationToken);

    public Task<(HttpStatusCode Status, List<ResourceSummary>? Resources)> GetResourcesAsync(
        string? search, int? category, CancellationToken cancellationToken)
    {
        var query = new Dictionary<string, string?>();
        if (!string.IsNullOrWhiteSpace(search))
        {
            query["search"] = search.Trim();
        }

        if (category is not null)
        {
            query["category"] = category.ToString();
        }

        return GetJsonAsync<List<ResourceSummary>>(QueryHelpers.AddQueryString("/api/resources", query), cancellationToken);
    }

    public Task<(HttpStatusCode Status, ResourceDetail? Resource)> GetResourceAsync(int id, CancellationToken cancellationToken) =>
        GetJsonAsync<ResourceDetail>($"/api/resources/{id}", cancellationToken);

    public Task<(HttpStatusCode Status, List<ResourceCategory>? Categories)> GetCategoriesAsync(CancellationToken cancellationToken) =>
        GetJsonAsync<List<ResourceCategory>>("/api/categories", cancellationToken);

    private async Task<HttpStatusCode> CheckAccessAsync(string path, CancellationToken cancellationToken)
    {
        using var response = await SendWithTokenAsync(path, cancellationToken);
        return response?.StatusCode ?? HttpStatusCode.ServiceUnavailable;
    }

    // Sends an authorized GET and reads the JSON body when the API answers 200 OK.
    private async Task<(HttpStatusCode Status, T? Value)> GetJsonAsync<T>(string path, CancellationToken cancellationToken)
    {
        using var response = await SendWithTokenAsync(path, cancellationToken);
        return await ReadJsonAsync<T>(response, cancellationToken);
    }

    // Shared response reader: a missing response or an unreadable body counts as 503 Service Unavailable.
    private static async Task<(HttpStatusCode Status, T? Value)> ReadJsonAsync<T>(
        HttpResponseMessage? response, CancellationToken cancellationToken)
    {
        if (response?.StatusCode != HttpStatusCode.OK)
        {
            return (response?.StatusCode ?? HttpStatusCode.ServiceUnavailable, default);
        }

        try
        {
            var value = await response.Content.ReadFromJsonAsync<T>(cancellationToken);
            return value is null ? (HttpStatusCode.ServiceUnavailable, default) : (HttpStatusCode.OK, value);
        }
        catch (JsonException)
        {
            return (HttpStatusCode.ServiceUnavailable, default);
        }
    }

    private async Task<HttpResponseMessage?> SendWithTokenAsync(string path, CancellationToken cancellationToken)
    {
        var token = await httpContext.HttpContext!.GetTokenAsync(AccessTokenName);
        if (string.IsNullOrEmpty(token))
        {
            return new HttpResponseMessage(HttpStatusCode.Unauthorized);
        }

        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return await SendAsync(request, cancellationToken);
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
