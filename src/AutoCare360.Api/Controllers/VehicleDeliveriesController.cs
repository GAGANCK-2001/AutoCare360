using AutoCare360.Api.Security;
using AutoCare360.Application.Delivery;
using AutoCare360.Domain.Delivery;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace AutoCare360.Api.Controllers;

public sealed record PrepareDeliveryBody(Guid OrderId, string? SourceVersion, DateTime? PlannedPickupUtc);
public sealed record CompleteDeliveryBody(string? Version, Handover? Handover);
public sealed record CancelDeliveryBody(string? Version, string? Reason);

[ApiController]
[Route("api/v1/vehicle-deliveries")]
[ProducesResponseType<ProblemDetails>(401)]
[ProducesResponseType<ProblemDetails>(403)]
[ProducesResponseType<ProblemDetails>(404)]
[ProducesResponseType<ProblemDetails>(409)]
[ProducesResponseType<ValidationProblemDetails>(400)]
[ProducesResponseType<ProblemDetails>(500)]
public sealed class VehicleDeliveriesController(DeliveryService service, IDeliveryRepository repository) : ControllerBase
{
    [Authorize(Policy="vehicle-delivery.read")]
    [HttpGet("eligible")]
    public Task<DeliverySourcePage> Eligible(int pageNumber=1, int pageSize=10, CancellationToken ct=default)
        => repository.EligibleAsync(pageNumber, pageSize, ct);

    [Authorize(Policy="vehicle-delivery.read")]
    [HttpGet]
    public Task<DeliveryPage> List(int pageNumber=1, int pageSize=10, CancellationToken ct=default)
        => repository.ListAsync(pageNumber, pageSize, ct);

    [Authorize(Policy="vehicle-delivery.read")]
    [HttpGet("{id:guid}")]
    public Task<DeliveryDto> Get(Guid id, CancellationToken ct) => service.GetAsync(id, ct);

    [OperationalWrite("vehicle-delivery.prepare")]
    [HttpPost]
    public Task<DeliveryDto> Prepare(PrepareDeliveryBody body, [FromHeader(Name="Idempotency-Key")] string? key, CancellationToken ct)
        => service.ExecuteAsync(new("prepare", body.OrderId, null, key, body.SourceVersion, body.PlannedPickupUtc), ct);

    [OperationalWrite("vehicle-delivery.complete")]
    [HttpPost("{id:guid}/complete")]
    public Task<DeliveryDto> Complete(Guid id, CompleteDeliveryBody body, [FromHeader(Name="Idempotency-Key")] string? key, CancellationToken ct)
        => service.ExecuteAsync(new("complete", id, body.Version, key, Handover:body.Handover), ct);

    [OperationalWrite("vehicle-delivery.cancel")]
    [HttpPost("{id:guid}/cancel")]
    public Task<DeliveryDto> Cancel(Guid id, CancelDeliveryBody body, [FromHeader(Name="Idempotency-Key")] string? key, CancellationToken ct)
        => service.ExecuteAsync(new("cancel", id, body.Version, key, Reason:body.Reason), ct);
}