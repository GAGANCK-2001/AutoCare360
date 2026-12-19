using AutoCare360.Api.Security;
using AutoCare360.Application.RepairOrders;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace AutoCare360.Api.Controllers;

public sealed record ConvertRequestBody(string? Version);

[ApiController]
[Route("api/v1")]
[ProducesResponseType<ProblemDetails>(401)]
[ProducesResponseType<ProblemDetails>(403)]
[ProducesResponseType<ProblemDetails>(500)]
public sealed class RepairOrdersController(RepairOrderService service) : ControllerBase
{
    [OperationalWrite("repair-orders.convert")]
    [HttpPost("service-requests/{id:guid}/convert")]
    [ProducesResponseType<RepairOrderDto>(201)]
    [ProducesResponseType<ValidationProblemDetails>(400)]
    [ProducesResponseType<ProblemDetails>(404)]
    [ProducesResponseType<ProblemDetails>(409)]
    public async Task<ActionResult<RepairOrderDto>> Convert(Guid id, ConvertRequestBody body,
        [FromHeader(Name = "Idempotency-Key")] string? key, CancellationToken ct)
    {
        var order = await service.ConvertAsync(id, body.Version, key, ct);
        return CreatedAtAction(nameof(Get), new { id = order.Id }, order);
    }

    [Authorize(Policy = "repair-orders.read")]
    [HttpGet("repair-orders/{id:guid}")]
    [ProducesResponseType<RepairOrderDto>(200)]
    [ProducesResponseType<ProblemDetails>(404)]
    public async Task<ActionResult<RepairOrderDto>> Get(Guid id, CancellationToken ct) => Ok(await service.GetAsync(id, ct));

    [Authorize(Policy = "repair-orders.read")]
    [HttpGet("repair-orders")]
    [ProducesResponseType<RepairOrderPage>(200)]
    [ProducesResponseType<ValidationProblemDetails>(400)]
    public async Task<ActionResult<RepairOrderPage>> List([FromQuery] int pageNumber = 1, [FromQuery] int pageSize = 10, CancellationToken ct = default) =>
        Ok(await service.ListAsync(pageNumber, pageSize, ct));
}
