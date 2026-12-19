using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Authorization;

namespace AutoCare360.Api.Controllers;

[ApiController]
[Route("api/v1/health")]
public sealed class HealthController : ControllerBase
{
    [Authorize(Policy = "workspace.read")]
    [HttpGet]
    public IActionResult Get()
        => Ok(new
        {
            status = "healthy",
            service = "AutoCare360.Api",
            timestampUtc = DateTime.UtcNow
        });
}
