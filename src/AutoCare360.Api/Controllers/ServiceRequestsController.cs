using AutoCare360.Api.Security;
using AutoCare360.Application.ServiceRequests;
using AutoCare360.Domain.Service;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace AutoCare360.Api.Controllers;

public sealed record CreateRequestBody(Guid CustomerId, Guid VehicleId, RequestType? Type, RequestSource? Source,
    RequestPriority Priority, string? ReportedConcerns, IReadOnlyList<string>? Items, string? Notes, int? Odometer, OdometerUnit? OdometerUnit)
{
    public IntakeDetails ToDetails() => new(Type ?? (RequestType)(-1), Source ?? (RequestSource)(-1), Priority, ReportedConcerns, Items, Notes, Odometer, OdometerUnit);
}
public sealed record UpdateRequestBody(string Version, RequestType? Type, RequestSource? Source, RequestPriority Priority,
    string? ReportedConcerns, IReadOnlyList<string>? Items, string? Notes, int? Odometer, OdometerUnit? OdometerUnit)
{
    public IntakeDetails ToDetails() => new(Type ?? (RequestType)(-1), Source ?? (RequestSource)(-1), Priority, ReportedConcerns, Items, Notes, Odometer, OdometerUnit);
}
public sealed record ScheduleRequestBody(string Version, DateTime LocalAppointment);
public sealed record CheckInRequestBody(string Version);
public sealed record CancelRequestBody(string Version, string? Reason);

[ApiController]
[Route("api/v1/service-requests")]
[ProducesResponseType<ProblemDetails>(401)]
[ProducesResponseType<ProblemDetails>(403)]
[ProducesResponseType<ProblemDetails>(500)]
public sealed class ServiceRequestsController(ServiceRequestService service) : ControllerBase
{
    [OperationalWrite("service-requests.write")]
    [HttpPost]
    [ProducesResponseType<ServiceRequestDto>(201)]
    [ProducesResponseType<ValidationProblemDetails>(400)]
    [ProducesResponseType<ProblemDetails>(404)]
    [ProducesResponseType<ProblemDetails>(409)]
    public async Task<ActionResult<ServiceRequestDto>> Create(CreateRequestBody body, [FromHeader(Name = "Idempotency-Key")] string? key, CancellationToken ct)
    {
        var result = await service.CreateAsync(new(body.CustomerId, body.VehicleId, body.ToDetails()), key, ct);
        return CreatedAtAction(nameof(Get), new { id = result.Id }, result);
    }

    [Authorize(Policy = "service-requests.read")]
    [HttpGet]
    [ProducesResponseType<ServiceRequestPage>(200)]
    [ProducesResponseType<ValidationProblemDetails>(400)]
    public async Task<ActionResult<ServiceRequestPage>> List([FromQuery] ServiceRequestQuery query, CancellationToken ct) =>
        Ok(await service.ListAsync(query, ct));

    [Authorize(Policy = "service-requests.read")]
    [HttpGet("{id:guid}")]
    [ProducesResponseType<ServiceRequestDto>(200)]
    [ProducesResponseType<ProblemDetails>(404)]
    public async Task<ActionResult<ServiceRequestDto>> Get(Guid id, CancellationToken ct) => Ok(await service.GetAsync(id, ct));

    [OperationalWrite("service-requests.write")]
    [HttpPut("{id:guid}")]
    [ProducesResponseType<ServiceRequestDto>(200)]
    [ProducesResponseType<ValidationProblemDetails>(400)]
    [ProducesResponseType<ProblemDetails>(404)]
    [ProducesResponseType<ProblemDetails>(409)]
    public async Task<ActionResult<ServiceRequestDto>> Update(Guid id, UpdateRequestBody body, CancellationToken ct) =>
        Ok(await service.UpdateAsync(id, body.Version, body.ToDetails(), ct));

    [OperationalWrite("service-requests.schedule")]
    [HttpPost("{id:guid}/schedule")]
    [ProducesResponseType<ServiceRequestDto>(200)]
    [ProducesResponseType<ValidationProblemDetails>(400)]
    [ProducesResponseType<ProblemDetails>(404)]
    [ProducesResponseType<ProblemDetails>(409)]
    public async Task<ActionResult<ServiceRequestDto>> Schedule(Guid id, ScheduleRequestBody body, CancellationToken ct) =>
        Ok(await service.ScheduleAsync(id, body.Version, body.LocalAppointment, ct));

    [OperationalWrite("service-requests.check-in")]
    [HttpPost("{id:guid}/check-in")]
    [ProducesResponseType<ServiceRequestDto>(200)]
    [ProducesResponseType<ValidationProblemDetails>(400)]
    [ProducesResponseType<ProblemDetails>(404)]
    [ProducesResponseType<ProblemDetails>(409)]
    public async Task<ActionResult<ServiceRequestDto>> CheckIn(Guid id, CheckInRequestBody body, CancellationToken ct) =>
        Ok(await service.CheckInAsync(id, body.Version, ct));

    [OperationalWrite("service-requests.cancel")]
    [HttpPost("{id:guid}/cancel")]
    [ProducesResponseType<ServiceRequestDto>(200)]
    [ProducesResponseType<ValidationProblemDetails>(400)]
    [ProducesResponseType<ProblemDetails>(404)]
    [ProducesResponseType<ProblemDetails>(409)]
    public async Task<ActionResult<ServiceRequestDto>> Cancel(Guid id, CancelRequestBody body, CancellationToken ct) =>
        Ok(await service.CancelAsync(id, body.Version, body.Reason, ct));
}
