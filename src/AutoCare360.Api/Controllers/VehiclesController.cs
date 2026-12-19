using AutoCare360.Application.Vehicles;
using Microsoft.AspNetCore.Mvc;
using AutoCare360.Api.Security;
using Microsoft.AspNetCore.Authorization;

namespace AutoCare360.Api.Controllers;

[ApiController]
[ProducesResponseType<ProblemDetails>(401)]
[ProducesResponseType<ProblemDetails>(403)]
[Route("api/v1/vehicles")]
[ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
public sealed class VehiclesController(IVehicleService service) : ControllerBase
{
    [OperationalWrite("vehicles.write")]
    [HttpPost]
    [ProducesResponseType(typeof(VehicleDto), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<ActionResult<VehicleDto>> Create(CreateVehicleRequest request, CancellationToken cancellationToken)
    {
        var vehicle = await service.CreateAsync(request.CustomerId,
            new VehicleDetails(request.RegistrationNumber, request.Make, request.Model, request.Year), cancellationToken);
        return CreatedAtAction(nameof(GetById), new { id = vehicle.Id }, vehicle);
    }

    [Authorize(Policy = "vehicles.read")]
    [HttpGet]
    [ProducesResponseType(typeof(VehiclePage), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<VehiclePage>> List([FromQuery] VehicleListRequest request, CancellationToken cancellationToken) =>
        Ok(await service.ListAsync(new VehicleListQuery(request.PageNumber, request.PageSize,
            request.Search, request.CustomerId, request.Make, request.Model, request.Year,
            request.SortBy, request.SortDirection), cancellationToken));

    [Authorize(Policy = "vehicles.read")]
    [HttpGet("{id:guid}")]
    [ProducesResponseType(typeof(VehicleDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<VehicleDto>> GetById(Guid id, CancellationToken cancellationToken) =>
        Ok(await service.GetByIdAsync(id, cancellationToken));

    [OperationalWrite("vehicles.write")]
    [HttpPut("{id:guid}")]
    [ProducesResponseType(typeof(VehicleDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<ActionResult<VehicleDto>> Update(Guid id, UpdateVehicleRequest request, CancellationToken cancellationToken) =>
        Ok(await service.UpdateAsync(id,
            new VehicleDetails(request.RegistrationNumber, request.Make, request.Model, request.Year), cancellationToken));

    [OperationalWrite("vehicles.delete")]
    [HttpDelete("{id:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Delete(Guid id, CancellationToken cancellationToken)
    {
        await service.DeleteAsync(id, cancellationToken);
        return NoContent();
    }
}
