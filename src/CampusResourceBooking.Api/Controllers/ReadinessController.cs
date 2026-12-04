using System.Reflection;
using CampusResourceBooking.Api.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace CampusResourceBooking.Api.Controllers;

[ApiController]
[Route("health/ready")]
public sealed class ReadinessController(HealthCheckService healthChecks) : ControllerBase
{
    private static readonly string BuildId = typeof(ReadinessController).Assembly
        .GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion;

    [HttpGet]
    [ResponseCache(Location = ResponseCacheLocation.None, NoStore = true)]
    public async Task<ActionResult<ReadinessResponse>> Get(CancellationToken cancellationToken)
    {
        Response.Headers["X-Booking-Build"] = BuildId;
        var report = await healthChecks.CheckHealthAsync(cancellationToken);
        if (report.Status == HealthStatus.Healthy)
        {
            return Ok(new ReadinessResponse("ready"));
        }

        return StatusCode(StatusCodes.Status503ServiceUnavailable, new ReadinessResponse("unavailable"));
    }
}
