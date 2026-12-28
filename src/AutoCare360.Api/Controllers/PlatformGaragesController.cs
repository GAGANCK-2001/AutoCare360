using AutoCare360.Application.Users;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace AutoCare360.Api.Controllers;

[ApiController]
[Route("api/v1/platform/garages")]
[Authorize(Policy = "platform.garages.read")]
public sealed class PlatformGaragesController(IPlatformGarageDirectory directory) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<PlatformGaragePage>> List(CancellationToken ct, [FromQuery] int pageNumber = 1, [FromQuery] int pageSize = 20)
    {
        if (pageNumber is < 1 or > 1000000 || pageSize is < 1 or > 100)
            return Problem(statusCode: 400, title: "Invalid garage directory query.");
        return Ok(await directory.ListAsync(pageNumber, pageSize, ct));
    }

    [HttpGet("{garageId:guid}")]
    public async Task<ActionResult<PlatformGarageDetail>> Detail(Guid garageId, CancellationToken ct, [FromQuery] int pageNumber = 1, [FromQuery] int pageSize = 20)
    {
        if (pageNumber is < 1 or > 1000000 || pageSize is < 1 or > 100)
            return Problem(statusCode: 400, title: "Invalid garage directory query.");
        var garage = await directory.FindAsync(garageId, pageNumber, pageSize, ct);
        return garage is null ? NotFound() : Ok(garage);
    }
}
