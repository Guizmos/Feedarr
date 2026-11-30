using Feedarr.Api.Data.Repositories;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Feedarr.Api.Controllers;

[ApiController]
[Route("api/system/stats/server")]
public sealed class ServerStatisticsController(ServerMetricsRepository metrics) : ControllerBase
{
    // Additive API: all existing statistics endpoints and iOS contracts remain unchanged.
    [HttpGet]
    [EnableRateLimiting("stats-heavy")]
    public IActionResult Get([FromQuery] int days = 30) => Ok(metrics.Read(days, DateTimeOffset.UtcNow));
}
