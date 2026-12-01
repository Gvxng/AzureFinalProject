using CampusResourceBooking.Api.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace CampusResourceBooking.Api.Controllers;

[ApiController]
[Route("health/ready")]
public sealed class ReadinessController(HealthCheckService healthChecks) : ControllerBase
{
    [HttpGet]
    [ResponseCache(Location = ResponseCacheLocation.None, NoStore = true)]
    public async Task<ActionResult<ReadinessResponse>> Get(CancellationToken cancellationToken)
    {
        var report = await healthChecks.CheckHealthAsync(cancellationToken);
        if (report.Status == HealthStatus.Healthy)
        {
            return Ok(new ReadinessResponse("ready"));
        }

        return StatusCode(StatusCodes.Status503ServiceUnavailable, new ReadinessResponse("unavailable"));
    }
}
