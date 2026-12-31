using AutoCare360.Api.Security;
using AutoCare360.Application.ServiceRequests;
using AutoCare360.Domain.Service;
using AutoCare360.Infrastructure.Persistence.Repositories;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace AutoCare360.Api.Controllers;

// The existing policy deliberately denies every principal. These endpoints
// are transport scaffolding only until the complete platform workspace and
// its authorization, registration, and migration reviews are ready.
[ApiController]
[Route("api/v1/platform/workspace")]
[Authorize(Policy = "platform.garages.read")]
public sealed class PlatformWorkspaceController(IServiceProvider services, IAntiforgery antiforgery) : ControllerBase
{
    [HttpPost("garage/{garageId:guid}")]
    public async Task<IActionResult> SelectGarage(Guid garageId, CancellationToken ct)
    {
        if (!await PlatformAntiforgery.ValidateAsync(HttpContext, antiforgery))
            return Problem(statusCode: 400, title: "Antiforgery validation failed.");
        var selection = services.GetService<PlatformGarageSelectionCoordinator>();
        if (selection is null) return Problem(statusCode: 503, title: "Platform workspace is unavailable.");
        return await selection.SelectAsync(HttpContext, garageId, ct) ? NoContent() : Forbid();
    }

    [HttpPost("service-requests")]
    public async Task<IActionResult> CreateRequest(CreateRequestBody body,
        [FromHeader(Name = "Idempotency-Key")] string? key, CancellationToken ct)
    {
        if (!await PlatformAntiforgery.ValidateAsync(HttpContext, antiforgery))
            return Problem(statusCode: 400, title: "Antiforgery validation failed.");
        var selection = services.GetService<PlatformGarageSelectionCoordinator>();
        var creator = services.GetService<PlatformServiceRequestCreator>();
        if (selection is null || creator is null)
            return Problem(statusCode: 503, title: "Platform workspace is unavailable.");
        ServiceRequestDto? result = null;
        var allowed = await selection.WithSelectedGarageAsync(HttpContext, async (bound, chosen, token) =>
        {
            result = await creator.CreateAsync(bound.Id, bound.Identity, chosen,
                new(body.CustomerId, body.VehicleId, body.ToDetails()), key, Guid.NewGuid(), token);
            return result is not null;
        }, ct);
        return allowed ? StatusCode(201, result) : Forbid();
    }

    [HttpPut("service-requests/{id:guid}")]
    public Task<IActionResult> UpdateRequest(Guid id, UpdateRequestBody body, CancellationToken ct) =>
        MutateRequest(id, "update", body.Version, body.ToDetails(), null, null, ct);

    [HttpPost("service-requests/{id:guid}/schedule")]
    public Task<IActionResult> ScheduleRequest(Guid id, ScheduleRequestBody body, CancellationToken ct) =>
        MutateRequest(id, "schedule", body.Version, null, body.LocalAppointment, null, ct);

    [HttpPost("service-requests/{id:guid}/cancel")]
    public Task<IActionResult> CancelRequest(Guid id, CancelRequestBody body, CancellationToken ct) =>
        MutateRequest(id, "cancel", body.Version, null, null, body.Reason, ct);

    [HttpPost("service-requests/{id:guid}/check-in")]
    public async Task<IActionResult> CheckIn(Guid id, CheckInRequestBody body, CancellationToken ct)
    {
        if (!await PlatformAntiforgery.ValidateAsync(HttpContext, antiforgery))
            return Problem(statusCode: 400, title: "Antiforgery validation failed.");
        var selection = services.GetService<PlatformGarageSelectionCoordinator>();
        var checkIn = services.GetService<PlatformServiceRequestCheckIn>();
        if (selection is null || checkIn is null)
            return Problem(statusCode: 503, title: "Platform workspace is unavailable.");
        ServiceRequestDto? result = null;
        var allowed = await selection.WithSelectedGarageAsync(HttpContext, async (bound, chosen, token) =>
        {
            result = await checkIn.CheckInAsync(bound.Id, bound.Identity, chosen, id, body.Version, Guid.NewGuid(), token);
            return result is not null;
        }, ct);
        return allowed ? Ok(result) : Forbid();
    }

    private async Task<IActionResult> MutateRequest(Guid id, string action, string version, IntakeDetails? details,
        DateTime? localTime, string? reason, CancellationToken ct)
    {
        if (!await PlatformAntiforgery.ValidateAsync(HttpContext, antiforgery))
            return Problem(statusCode: 400, title: "Antiforgery validation failed.");
        var selection = services.GetService<PlatformGarageSelectionCoordinator>();
        var mutations = services.GetService<PlatformServiceRequestMutation>();
        if (selection is null || mutations is null)
            return Problem(statusCode: 503, title: "Platform workspace is unavailable.");
        ServiceRequestDto? result = null;
        var allowed = await selection.WithSelectedGarageAsync(HttpContext, async (bound, chosen, token) =>
        {
            result = await mutations.ExecuteAsync(bound.Id, bound.Identity, chosen, action, id, version,
                details, localTime, reason, Guid.NewGuid(), token);
            return result is not null;
        }, ct);
        return allowed ? Ok(result) : Forbid();
    }
}
