using AutoCare360.Application.Users;
using AutoCare360.Domain.Users;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace AutoCare360.Api.Controllers;

[ApiController]
[Route("api/v1/garage-administration")]
[Authorize(Policy = "users.read")]
public sealed class GarageAdministrationController(IGarageAdministrationReader reader) : ControllerBase
{
    [HttpGet("garage")]
    public async Task<ActionResult<GarageOverview>> Garage(CancellationToken ct,
        [FromQuery] int pageNumber = 1, [FromQuery] int pageSize = 10)
    {
        var query = new WorkshopDirectoryQuery(pageNumber, pageSize);
        if (!query.IsValid)
            return Problem(statusCode: 400, title: "Invalid workshop directory query.");
        var garage = await reader.ReadGarageAsync(query, ct);
        return garage is null ? NotFound() : Ok(garage);
    }

    [HttpGet("employees")]
    public async Task<ActionResult<EmployeeDirectoryPage>> Employees(CancellationToken ct,
        [FromQuery] int pageNumber = 1, [FromQuery] int pageSize = 10,
        [FromQuery] string? search = null, [FromQuery] AccountState? state = null,
        [FromQuery] string sortBy = "login", [FromQuery] bool descending = false)
    {
        var query = new EmployeeDirectoryQuery(pageNumber, pageSize, search, state, sortBy, descending);
        if (!query.IsValid)
            return Problem(statusCode: 400, title: "Invalid employee directory query.");
        return Ok(await reader.ListEmployeesAsync(query, ct));
    }
}
