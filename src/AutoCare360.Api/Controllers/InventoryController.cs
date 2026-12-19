using AutoCare360.Api.Security;
using AutoCare360.Application.Inventory;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace AutoCare360.Api.Controllers;

public sealed record StockPartBody(string? Sku, string? Description, string? Unit);
public sealed record StockReceiptBody(Guid PartId, Guid LocationId, decimal Quantity, string? Reference);
public sealed record StockReserveBody(Guid OrderId, Guid LocationId, decimal Quantity, string? Version);
public sealed record StockVersionBody(Guid LocationId, string? Version);
public sealed record StockAdjustBody(Guid LocationId, decimal Quantity, bool Damaged, string? Reason, string? Version);

[ApiController]
[Route("api/v1/inventory")]
[ProducesResponseType<ProblemDetails>(401)]
[ProducesResponseType<ProblemDetails>(403)]
[ProducesResponseType<ProblemDetails>(500)]
public sealed class InventoryController(StockService service, IStockRepository repository) : ControllerBase
{
    [Authorize(Policy="inventory.read")]
    [HttpGet("parts")]
    public async Task<ActionResult<StockPage<StockPartDto>>> Parts(int pageNumber=1, int pageSize=10, string? search=null, CancellationToken ct=default)
    { StockService.Page(pageNumber,pageSize); return Ok(await repository.PartsAsync(pageNumber,pageSize,search,ct)); }
    [Authorize(Policy="inventory.read")]
    [HttpGet("location")]
    public async Task<ActionResult<StockLocationDto>> Location(CancellationToken ct) =>
        await repository.LocationAsync(ct) is { } location ? Ok(location) : NotFound();
    [Authorize(Policy="inventory.read")]
    [HttpGet("balances")]
    public async Task<ActionResult<StockPage<StockBalanceDto>>> Balances(int pageNumber=1, int pageSize=10, CancellationToken ct=default)
    { StockService.Page(pageNumber,pageSize); return Ok(await repository.BalancesAsync(pageNumber,pageSize,ct)); }
    [Authorize(Policy="inventory.history")]
    [HttpGet("movements")]
    public async Task<ActionResult<StockPage<StockMovementDto>>> History(int pageNumber=1, int pageSize=10, CancellationToken ct=default)
    { StockService.Page(pageNumber,pageSize); return Ok(await repository.HistoryAsync(pageNumber,pageSize,ct)); }

    [Authorize(Policy="inventory.history")]
    [HttpGet("adjustments")]
    public async Task<ActionResult<StockPage<StockAdjustmentDto>>> Adjustments(int pageNumber=1, int pageSize=10, CancellationToken ct=default)
    { StockService.Page(pageNumber,pageSize); return Ok(await repository.AdjustmentsAsync(pageNumber,pageSize,ct)); }

    [Authorize(Policy="inventory.reserve")]
    [HttpGet("orders")]
    public async Task<ActionResult<StockPage<StockOrderDto>>> Orders(int pageNumber=1, int pageSize=10, CancellationToken ct=default)
    { StockService.Page(pageNumber,pageSize); return Ok(await repository.OrdersAsync(pageNumber,pageSize,ct)); }
    [Authorize(Policy="inventory.reserve")]
    [HttpGet("reservations")]
    public async Task<ActionResult<StockPage<StockReservationDto>>> Reservations(int pageNumber=1, int pageSize=10, CancellationToken ct=default)
    { StockService.Page(pageNumber,pageSize); return Ok(await repository.ReservationsAsync(pageNumber,pageSize,ct)); }
    private async Task<ActionResult<StockResult>> Execute(StockCommand command, CancellationToken ct) =>
        Ok(await service.ExecuteAsync(command,ct));
    [OperationalWrite("inventory.catalog")]
    [HttpPost("parts")]
    public Task<ActionResult<StockResult>> Part(StockPartBody body, [FromHeader(Name="Idempotency-Key")] string? key, CancellationToken ct) =>
        Execute(new("part",Sku:body.Sku,Description:body.Description,Unit:body.Unit,Key:key),ct);
    [OperationalWrite("inventory.receive")]
    [HttpPost("receipts")]
    public Task<ActionResult<StockResult>> Receipt(StockReceiptBody body, [FromHeader(Name="Idempotency-Key")] string? key, CancellationToken ct) =>
        Execute(new("receipt",PartId:body.PartId,LocationId:body.LocationId,Quantity:body.Quantity,Reference:body.Reference,Key:key),ct);
    [OperationalWrite("inventory.reserve")]
    [HttpPost("balances/{id:guid}/reservations")]
    public Task<ActionResult<StockResult>> Reserve(Guid id, StockReserveBody body, [FromHeader(Name="Idempotency-Key")] string? key, CancellationToken ct) =>
        Execute(new("reserve",Id:id,LocationId:body.LocationId,OrderId:body.OrderId,Quantity:body.Quantity,Version:body.Version,Key:key),ct);
    [OperationalWrite("inventory.reserve")]
    [HttpPost("reservations/{id:guid}/release")]
    public Task<ActionResult<StockResult>> Release(Guid id, StockVersionBody body, [FromHeader(Name="Idempotency-Key")] string? key, CancellationToken ct) =>
        Execute(new("release",Id:id,LocationId:body.LocationId,Version:body.Version,Key:key),ct);
    [OperationalWrite("inventory.adjust")]
    [HttpPost("balances/{id:guid}/adjustments")]
    public Task<ActionResult<StockResult>> Adjust(Guid id, StockAdjustBody body, [FromHeader(Name="Idempotency-Key")] string? key, CancellationToken ct) =>
        Execute(new("adjust",Id:id,LocationId:body.LocationId,Quantity:body.Quantity,Damaged:body.Damaged,Reason:body.Reason,Version:body.Version,Key:key),ct);
    [OperationalWrite("inventory.adjust-approve")]
    [HttpPost("adjustments/{id:guid}/approve")]
    public Task<ActionResult<StockResult>> Approve(Guid id, StockVersionBody body, [FromHeader(Name="Idempotency-Key")] string? key, CancellationToken ct) =>
        Execute(new("approve",Id:id,LocationId:body.LocationId,Version:body.Version,Key:key),ct);
}
