using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using CampusResourceBooking.Mvc.Models;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.WebUtilities;

namespace CampusResourceBooking.Mvc.Services;

public sealed class BookingApiClient(HttpClient httpClient, IHttpContextAccessor httpContext, ILogger<BookingApiClient> logger)
{
    public const string AccessTokenName = "access_token";

    public async Task<(bool IsReady, string? BuildId)> GetReadinessAsync(CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/health/ready");
        using var response = await SendAsync(request, cancellationToken);
        if (response?.IsSuccessStatusCode != true)
        {
            return (false, null);
        }

        var buildId = response.Headers.TryGetValues("X-Booking-Build", out var values)
            ? values.FirstOrDefault()
            : null;
        return (true, buildId);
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

    // Admin: POST /api/admin/resources returns 201 with the created resource detail.
    public Task<(HttpStatusCode Status, ResourceDetail? Resource, ApiProblem? Problem)> CreateResourceAsync(
        ResourceForm form, CancellationToken cancellationToken) =>
        WriteResourceAsync(HttpMethod.Post, "Create", null, form, cancellationToken);

    // Admin: PUT /api/admin/resources/{id} returns 200 with the updated resource detail.
    public Task<(HttpStatusCode Status, ResourceDetail? Resource, ApiProblem? Problem)> UpdateResourceAsync(
        int id, ResourceForm form, CancellationToken cancellationToken) =>
        WriteResourceAsync(HttpMethod.Put, "Edit", id, form, cancellationToken);

    public async Task<(HttpStatusCode Status, ApiProblem? Problem)> RetireResourceAsync(
        int id, CancellationToken cancellationToken)
    {
        var (status, _, problem) = await WriteResourceAsync(HttpMethod.Delete, "Retire", id, null, cancellationToken);
        return (status, problem);
    }

    private async Task<(HttpStatusCode Status, ResourceDetail? Resource, ApiProblem? Problem)> WriteResourceAsync(
        HttpMethod method, string operation, int? id, ResourceForm? form, CancellationToken cancellationToken)
    {
        var path = id is int resourceId ? $"/api/admin/resources/{resourceId}" : "/api/admin/resources";
        using var request = new HttpRequestMessage(method, path);
        if (form is not null)
        {
            request.Content = JsonContent.Create(new { form.Name, form.CategoryId, Description = form.Description ?? "" });
        }

        using var response = await SendWithTokenAsync(request, cancellationToken);
        var status = response?.StatusCode ?? HttpStatusCode.ServiceUnavailable;
        try
        {
            (HttpStatusCode Status, ResourceDetail? Resource, ApiProblem? Problem) outcome = status switch
            {
                HttpStatusCode.OK or HttpStatusCode.Created =>
                    (status, await response!.Content.ReadFromJsonAsync<ResourceDetail>(cancellationToken), null),
                HttpStatusCode.BadRequest or HttpStatusCode.Conflict or HttpStatusCode.ServiceUnavailable when response is not null =>
                    (status, null, await response.Content.ReadFromJsonAsync<ApiProblem>(cancellationToken)),
                _ => (status, null, null)
            };
            LogResourceOutcome(operation, UpstreamOutcome(response), outcome.Resource?.Id ?? id, status);
            return outcome;
        }
        catch (JsonException)
        {
            LogResourceOutcome(operation, "InvalidResponse", id, HttpStatusCode.ServiceUnavailable);
            return (HttpStatusCode.ServiceUnavailable, null, null);
        }
    }

    private void LogResourceOutcome(string operation, string outcome, int? id, HttpStatusCode status) =>
        logger.Log((int)status >= 500 ? LogLevel.Warning : LogLevel.Information,
            "Resource operation {ResourceOperation} returned {ResourceOutcome} for resource {ResourceId}.",
            operation, outcome, id);

    public Task<(HttpStatusCode Status, List<ResourceSummary>? Resources)> GetResourcesAsync(
        string? search, int? category, string? date, CancellationToken cancellationToken)
    {
        var query = new Dictionary<string, string?>();
        if (!string.IsNullOrWhiteSpace(date))
        {
            query["date"] = date;
        }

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

    public Task<(HttpStatusCode Status, ResourceAvailability? Availability)> GetAvailabilityAsync(
        int id, DateOnly date, CancellationToken cancellationToken) =>
        GetJsonAsync<ResourceAvailability>(
            $"/api/resources/{id}/availability?date={date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}",
            cancellationToken);

    public Task<(HttpStatusCode Status, List<ResourceCategory>? Categories)> GetCategoriesAsync(CancellationToken cancellationToken) =>
        GetJsonAsync<List<ResourceCategory>>("/api/categories", cancellationToken);

    public Task<(HttpStatusCode Status, List<BookingSummary>? Bookings)> GetMyBookingsAsync(
        CancellationToken cancellationToken) =>
        GetJsonAsync<List<BookingSummary>>("/api/bookings/mine", cancellationToken);

    public Task<(HttpStatusCode Status, List<BookingSummary>? Bookings)> GetPendingBookingsAsync(
        CancellationToken cancellationToken) =>
        GetJsonAsync<List<BookingSummary>>("/api/admin/bookings", cancellationToken);

    public Task<(HttpStatusCode Status, BookingSummary? Booking)> GetReviewBookingAsync(
        int id, CancellationToken cancellationToken) =>
        GetJsonAsync<BookingSummary>($"/api/admin/bookings/{id}", cancellationToken);

    public Task<(HttpStatusCode Status, List<BookingSummary>? Bookings)> GetCalendarAsync(
        DateOnly from, DateOnly? to, CancellationToken cancellationToken)
    {
        // The final week ends after DateOnly.MaxValue.
        var exclusiveEnd = to is { } date ? FormattableString.Invariant($"{date:yyyy-MM-dd}") : "10000-01-01";
        return GetJsonAsync<List<BookingSummary>>(
            FormattableString.Invariant($"/api/admin/calendar?from={from:yyyy-MM-dd}&to={exclusiveEnd}"),
            cancellationToken);
    }

    public Task<(HttpStatusCode Status, BookingProblem? Problem)> ApproveBookingAsync(
        int id, CancellationToken cancellationToken) =>
        SendBookingDecisionAsync(HttpMethod.Post, $"/api/admin/bookings/{id}/approve", "Approve", id, cancellationToken);

    public Task<(HttpStatusCode Status, BookingProblem? Problem)> RejectBookingAsync(
        int id, CancellationToken cancellationToken) =>
        SendBookingDecisionAsync(HttpMethod.Post, $"/api/admin/bookings/{id}/reject", "Reject", id, cancellationToken);

    // Owner: DELETE /api/bookings/{id} returns 204 when the booking is now Cancelled.
    public Task<(HttpStatusCode Status, BookingProblem? Problem)> CancelBookingAsync(
        int id, CancellationToken cancellationToken) =>
        SendBookingDecisionAsync(HttpMethod.Delete, $"/api/bookings/{id}", "Cancel", id, cancellationToken);

    private async Task<(HttpStatusCode Status, BookingProblem? Problem)> SendBookingDecisionAsync(
        HttpMethod method, string path, string operation, int id, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(method, path);
        using var response = await SendWithTokenAsync(request, cancellationToken);
        var result = await ReadBookingProblemAsync(response, cancellationToken);
        logger.Log((int)result.Status >= 500 ? LogLevel.Warning : LogLevel.Information,
            "Booking operation {BookingOperation} returned {BookingOutcome} for booking {BookingId}.",
            operation, UpstreamOutcome(response), id);
        return result;
    }

    public async Task<(HttpStatusCode Status, BookingProblem? Problem)> RequestBookingAsync(
        BookingForm form, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/bookings")
        {
            Content = JsonContent.Create(new { form.ResourceId, form.Date, form.StartTime, form.EndTime })
        };
        using var response = await SendWithTokenAsync(request, cancellationToken);
        var result = await ReadBookingProblemAsync(response, cancellationToken);
        logger.Log((int)result.Status >= 500 ? LogLevel.Warning : LogLevel.Information,
            "Booking operation {BookingOperation} returned {BookingOutcome} for resource {ResourceId}.",
            "Request", UpstreamOutcome(response), form.ResourceId);
        return result;
    }

    private static string UpstreamOutcome(HttpResponseMessage? response) => response is null
        ? "UpstreamUnavailable"
        : ((int)response.StatusCode).ToString(CultureInfo.InvariantCulture);

    private static async Task<(HttpStatusCode Status, BookingProblem? Problem)> ReadBookingProblemAsync(
        HttpResponseMessage? response, CancellationToken cancellationToken)
    {
        var status = response?.StatusCode ?? HttpStatusCode.ServiceUnavailable;
        if (response is null || status is not (HttpStatusCode.BadRequest or HttpStatusCode.Conflict))
        {
            return (status, null);
        }

        try
        {
            return (status, await response.Content.ReadFromJsonAsync<BookingProblem>(cancellationToken));
        }
        catch (JsonException)
        {
            return (status, null);
        }
    }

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
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        return await SendWithTokenAsync(request, cancellationToken);
    }

    private async Task<HttpResponseMessage?> SendWithTokenAsync(
        HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var token = await httpContext.HttpContext!.GetTokenAsync(AccessTokenName);
        if (string.IsNullOrEmpty(token))
        {
            return new HttpResponseMessage(HttpStatusCode.Unauthorized);
        }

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
