using AutoCare360.Api.Security;
using AutoCare360.Application.ServiceRequests;
using AutoCare360.Application.RepairOrders;
using AutoCare360.Application.Estimates;
using AutoCare360.Application.Customers;
using AutoCare360.Application.Vehicles;
using AutoCare360.Application.Users;
using AutoCare360.Application.Claims;
using AutoCare360.Application.WorkExecution;
using AutoCare360.Application.Inventory;
using AutoCare360.Application.Billing;
using AutoCare360.Application.Delivery;
using AutoCare360.Application.ServiceHistory;
using AutoCare360.Domain.Service;
using AutoCare360.Domain.Claims;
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
    [HttpGet("garage")]
    public async Task<IActionResult> SelectedGarage(CancellationToken ct)
    {
        var selection = services.GetService<PlatformGarageSelectionCoordinator>();
        if (selection is null) return Problem(statusCode: 503, title: "Platform workspace is unavailable.");
        var garage = await selection.SelectedGarageAsync(HttpContext, ct);
        return garage is null ? NotFound() : Ok(new { garageId = garage.Value });
    }

    [HttpGet("service-requests")]
    public async Task<IActionResult> ListRequests([FromQuery] ServiceRequestQuery query, CancellationToken ct)
    {
        var selection = services.GetService<PlatformGarageSelectionCoordinator>();
        var reads = services.GetService<PlatformGarageReadBoundary>();
        if (selection is null || reads is null)
            return Problem(statusCode: 503, title: "Platform workspace is unavailable.");
        ServiceRequestPage? result = null;
        var allowed = await selection.WithSelectedGarageAsync(HttpContext, async (bound, chosen, token) =>
        {
            var outcome = await reads.ListRequestsAsync(bound.Id, bound.Identity, chosen, query, Guid.NewGuid(), token);
            result = outcome.Value;
            return outcome.Allowed;
        }, ct);
        return allowed ? Ok(result) : Forbid(PlatformAuthentication.CookieScheme);
    }

    [HttpGet("customers")]
    public async Task<IActionResult> ListCustomers([FromQuery] CustomerListQuery query, CancellationToken ct)
    {
        var selection = services.GetService<PlatformGarageSelectionCoordinator>();
        var reads = services.GetService<PlatformGarageReadBoundary>();
        if (selection is null || reads is null)
            return Problem(statusCode: 503, title: "Platform workspace is unavailable.");
        CustomerPage? result = null;
        var allowed = await selection.WithSelectedGarageAsync(HttpContext, async (bound, chosen, token) =>
        {
            var outcome = await reads.ListCustomersAsync(bound.Id, bound.Identity, chosen, query, Guid.NewGuid(), token);
            result = outcome.Value;
            return outcome.Allowed;
        }, ct);
        return allowed ? Ok(result) : Forbid(PlatformAuthentication.CookieScheme);
    }

    [HttpGet("vehicles")]
    public async Task<IActionResult> ListVehicles([FromQuery] VehicleListQuery query, CancellationToken ct)
    {
        var selection = services.GetService<PlatformGarageSelectionCoordinator>();
        var reads = services.GetService<PlatformGarageReadBoundary>();
        if (selection is null || reads is null)
            return Problem(statusCode: 503, title: "Platform workspace is unavailable.");
        VehiclePage? result = null;
        var allowed = await selection.WithSelectedGarageAsync(HttpContext, async (bound, chosen, token) =>
        {
            var outcome = await reads.ListVehiclesAsync(bound.Id, bound.Identity, chosen, query, Guid.NewGuid(), token);
            result = outcome.Value;
            return outcome.Allowed;
        }, ct);
        return allowed ? Ok(result) : Forbid(PlatformAuthentication.CookieScheme);
    }

    [HttpPost("customers")]
    public Task<IActionResult> CreateCustomer(CreateCustomerRequest body, CancellationToken ct) =>
        WriteEntity<CustomerDto>((ops, bound, chosen, token) => ops.CreateCustomerAsync(bound.Id, bound.Identity, chosen,
            body.FirstName, body.LastName, body.Email, body.PhoneNumber, Guid.NewGuid(), token), true, ct);

    [HttpPut("customers/{id:guid}")]
    public Task<IActionResult> UpdateCustomer(Guid id, UpdateCustomerRequest body, CancellationToken ct) =>
        WriteEntity<CustomerDto>((ops, bound, chosen, token) => ops.UpdateCustomerAsync(bound.Id, bound.Identity, chosen,
            id, body.FirstName, body.LastName, body.Email, body.PhoneNumber, Guid.NewGuid(), token), false, ct);

    [HttpDelete("customers/{id:guid}")]
    public Task<IActionResult> DeleteCustomer(Guid id, CancellationToken ct) =>
        DeleteEntity((ops, bound, chosen, token) => ops.DeleteCustomerAsync(bound.Id, bound.Identity, chosen, id, Guid.NewGuid(), token), ct);

    [HttpPost("vehicles")]
    public Task<IActionResult> CreateVehicle(CreateVehicleRequest body, CancellationToken ct) =>
        WriteEntity<VehicleDto>((ops, bound, chosen, token) => ops.CreateVehicleAsync(bound.Id, bound.Identity, chosen, body.CustomerId,
            new VehicleDetails(body.RegistrationNumber, body.Make, body.Model, body.Year), Guid.NewGuid(), token), true, ct);

    [HttpPut("vehicles/{id:guid}")]
    public Task<IActionResult> UpdateVehicle(Guid id, UpdateVehicleRequest body, CancellationToken ct) =>
        WriteEntity<VehicleDto>((ops, bound, chosen, token) => ops.UpdateVehicleAsync(bound.Id, bound.Identity, chosen, id,
            new VehicleDetails(body.RegistrationNumber, body.Make, body.Model, body.Year), Guid.NewGuid(), token), false, ct);

    [HttpDelete("vehicles/{id:guid}")]
    public Task<IActionResult> DeleteVehicle(Guid id, CancellationToken ct) =>
        DeleteEntity((ops, bound, chosen, token) => ops.DeleteVehicleAsync(bound.Id, bound.Identity, chosen, id, Guid.NewGuid(), token), ct);

    private async Task<IActionResult> WriteEntity<T>(Func<PlatformCustomerVehicleOperations, DatabaseBoundPlatformTicketStore.BoundSession,
        PlatformGarageSelection, CancellationToken, Task<(bool Allowed, T? Value)>> write, bool created, CancellationToken ct) where T : class
    {
        if (!await PlatformAntiforgery.ValidateAsync(HttpContext, antiforgery))
            return Problem(statusCode: 400, title: "Antiforgery validation failed.");
        var selection = services.GetService<PlatformGarageSelectionCoordinator>();
        var operations = services.GetService<PlatformCustomerVehicleOperations>();
        if (selection is null || operations is null)
            return Problem(statusCode: 503, title: "Platform workspace is unavailable.");
        T? result = null;
        var allowed = await selection.WithSelectedGarageAsync(HttpContext, async (bound, chosen, token) =>
        {
            var outcome = await write(operations, bound, chosen, token);
            result = outcome.Value;
            return outcome.Allowed;
        }, ct);
        return allowed ? StatusCode(created ? 201 : 200, result) : Forbid(PlatformAuthentication.CookieScheme);
    }

    private async Task<IActionResult> DeleteEntity(Func<PlatformCustomerVehicleOperations, DatabaseBoundPlatformTicketStore.BoundSession,
        PlatformGarageSelection, CancellationToken, Task<(bool Allowed, bool Value)>> delete, CancellationToken ct)
    {
        if (!await PlatformAntiforgery.ValidateAsync(HttpContext, antiforgery))
            return Problem(statusCode: 400, title: "Antiforgery validation failed.");
        var selection = services.GetService<PlatformGarageSelectionCoordinator>();
        var operations = services.GetService<PlatformCustomerVehicleOperations>();
        if (selection is null || operations is null)
            return Problem(statusCode: 503, title: "Platform workspace is unavailable.");
        var allowed = await selection.WithSelectedGarageAsync(HttpContext, async (bound, chosen, token) =>
        {
            var outcome = await delete(operations, bound, chosen, token);
            return outcome.Allowed && outcome.Value;
        }, ct);
        return allowed ? NoContent() : Forbid(PlatformAuthentication.CookieScheme);
    }

    [HttpGet("repair-orders")]
    public Task<IActionResult> ListOrders([FromQuery] int pageNumber = 1, [FromQuery] int pageSize = 10, CancellationToken ct = default) =>
        ReadPage<RepairOrderPage>((reads, bound, chosen, token) => reads.ListOrdersAsync(bound.Id, bound.Identity, chosen, pageNumber, pageSize, Guid.NewGuid(), token), ct);

    [HttpGet("estimates")]
    public Task<IActionResult> ListEstimates([FromQuery] int pageNumber = 1, [FromQuery] int pageSize = 10, CancellationToken ct = default) =>
        ReadPage<EstimatePage>((reads, bound, chosen, token) => reads.ListEstimatesAsync(bound.Id, bound.Identity, chosen, pageNumber, pageSize, Guid.NewGuid(), token), ct);

    [HttpGet("claims")]
    public Task<IActionResult> ListClaims([FromQuery] int pageNumber = 1, [FromQuery] int pageSize = 10, CancellationToken ct = default) =>
        ReadPage<ClaimPage>((reads, bound, chosen, token) => reads.ListClaimsAsync(bound.Id, bound.Identity, chosen, pageNumber, pageSize, Guid.NewGuid(), token), ct);

    [HttpGet("work-executions")]
    public Task<IActionResult> ListWork([FromQuery] int pageNumber = 1, [FromQuery] int pageSize = 10, CancellationToken ct = default) =>
        ReadPage<WorkPage>((reads, bound, chosen, token) => reads.ListWorkAsync(bound.Id, bound.Identity, chosen, pageNumber, pageSize, Guid.NewGuid(), token), ct);

    [HttpGet("inventory")]
    public Task<IActionResult> ListInventory([FromQuery] int pageNumber = 1, [FromQuery] int pageSize = 10, CancellationToken ct = default) =>
        ReadPage<StockPage<StockBalanceDto>>((reads, bound, chosen, token) => reads.ListStockAsync(bound.Id, bound.Identity, chosen, pageNumber, pageSize, Guid.NewGuid(), token), ct);

    [HttpGet("inventory/parts")]
    public Task<IActionResult> ListParts([FromQuery] int pageNumber = 1, [FromQuery] int pageSize = 10, [FromQuery] string? search = null, CancellationToken ct = default) =>
        ReadPage<StockPage<StockPartDto>>((reads, bound, chosen, token) => reads.ListPartsAsync(bound.Id, bound.Identity, chosen, pageNumber, pageSize, search, Guid.NewGuid(), token), ct);

    [HttpGet("inventory/reservations")]
    public Task<IActionResult> ListReservations([FromQuery] int pageNumber = 1, [FromQuery] int pageSize = 10, CancellationToken ct = default) =>
        ReadPage<StockPage<StockReservationDto>>((reads, bound, chosen, token) => reads.ListReservationsAsync(bound.Id, bound.Identity, chosen, pageNumber, pageSize, Guid.NewGuid(), token), ct);

    [HttpGet("inventory/adjustments")]
    public Task<IActionResult> ListAdjustments([FromQuery] int pageNumber = 1, [FromQuery] int pageSize = 10, CancellationToken ct = default) =>
        ReadPage<StockPage<StockAdjustmentDto>>((reads, bound, chosen, token) => reads.ListAdjustmentsAsync(bound.Id, bound.Identity, chosen, pageNumber, pageSize, Guid.NewGuid(), token), ct);

    [HttpGet("inventory/history")]
    public Task<IActionResult> ListStockHistory([FromQuery] int pageNumber = 1, [FromQuery] int pageSize = 10, CancellationToken ct = default) =>
        ReadPage<StockPage<StockMovementDto>>((reads, bound, chosen, token) => reads.ListStockHistoryAsync(bound.Id, bound.Identity, chosen, pageNumber, pageSize, Guid.NewGuid(), token), ct);

    [HttpGet("technicians")]
    public Task<IActionResult> ListTechnicians([FromQuery] int pageNumber = 1, [FromQuery] int pageSize = 10, [FromQuery] string? search = null, CancellationToken ct = default) =>
        ReadPage<TechnicianPage>((reads, bound, chosen, token) => reads.ListTechniciansAsync(bound.Id, bound.Identity, chosen, pageNumber, pageSize, search, Guid.NewGuid(), token), ct);

    [HttpGet("inventory/location")]
    public Task<IActionResult> StockLocation(CancellationToken ct) =>
        ReadPage<StockLocationDto>((reads, bound, chosen, token) => reads.StockLocationAsync(bound.Id, bound.Identity, chosen, Guid.NewGuid(), token), ct);

    [HttpGet("inventory/orders")]
    public Task<IActionResult> StockOrders([FromQuery] int pageNumber = 1, [FromQuery] int pageSize = 10, CancellationToken ct = default) =>
        ReadPage<StockPage<StockOrderDto>>((reads, bound, chosen, token) => reads.StockOrdersAsync(bound.Id, bound.Identity, chosen, pageNumber, pageSize, Guid.NewGuid(), token), ct);

    [HttpGet("claims/eligible-orders")]
    public Task<IActionResult> ClaimOrders([FromQuery] int pageNumber = 1, [FromQuery] int pageSize = 10, CancellationToken ct = default) =>
        ReadPage<IReadOnlyList<EligibleClaimOrder>>((reads, bound, chosen, token) => reads.ClaimOrdersAsync(bound.Id, bound.Identity, chosen, pageNumber, pageSize, Guid.NewGuid(), token), ct);

    [HttpGet("billing/eligible-orders")]
    public Task<IActionResult> BillingOrders([FromQuery] int pageNumber = 1, [FromQuery] int pageSize = 10, CancellationToken ct = default) =>
        ReadPage<EligiblePage>((reads, bound, chosen, token) => reads.BillingOrdersAsync(bound.Id, bound.Identity, chosen, pageNumber, pageSize, Guid.NewGuid(), token), ct);

    [HttpGet("deliveries/eligible")]
    public Task<IActionResult> DeliverySources([FromQuery] int pageNumber = 1, [FromQuery] int pageSize = 10, CancellationToken ct = default) =>
        ReadPage<DeliverySourcePage>((reads, bound, chosen, token) => reads.DeliverySourcesAsync(bound.Id, bound.Identity, chosen, pageNumber, pageSize, Guid.NewGuid(), token), ct);

    [HttpGet("invoices")]
    public Task<IActionResult> ListInvoices([FromQuery] int pageNumber = 1, [FromQuery] int pageSize = 10, CancellationToken ct = default) =>
        ReadPage<InvoicePage>((reads, bound, chosen, token) => reads.ListInvoicesAsync(bound.Id, bound.Identity, chosen, pageNumber, pageSize, Guid.NewGuid(), token), ct);

    [HttpGet("deliveries")]
    public Task<IActionResult> ListDeliveries([FromQuery] int pageNumber = 1, [FromQuery] int pageSize = 10, CancellationToken ct = default) =>
        ReadPage<DeliveryPage>((reads, bound, chosen, token) => reads.ListDeliveriesAsync(bound.Id, bound.Identity, chosen, pageNumber, pageSize, Guid.NewGuid(), token), ct);

    [HttpGet("vehicles/{id:guid}/service-history")]
    public Task<IActionResult> ReadHistory(Guid id, [FromQuery] int pageNumber = 1, [FromQuery] int pageSize = 10, CancellationToken ct = default) =>
        ReadPage<ServiceHistoryPage>((reads, bound, chosen, token) => reads.ReadHistoryAsync(bound.Id, bound.Identity, chosen, id, pageNumber, pageSize, Guid.NewGuid(), token), ct);

    [HttpGet("customers/{id:guid}")]
    public Task<IActionResult> GetCustomer(Guid id, CancellationToken ct) =>
        ReadPage<CustomerDto>((reads, bound, chosen, token) => reads.GetCustomerAsync(bound.Id, bound.Identity, chosen, id, Guid.NewGuid(), token), ct);

    [HttpGet("vehicles/{id:guid}")]
    public Task<IActionResult> GetVehicle(Guid id, CancellationToken ct) =>
        ReadPage<VehicleDto>((reads, bound, chosen, token) => reads.GetVehicleAsync(bound.Id, bound.Identity, chosen, id, Guid.NewGuid(), token), ct);

    [HttpGet("service-requests/{id:guid}")]
    public Task<IActionResult> GetRequest(Guid id, CancellationToken ct) =>
        ReadPage<ServiceRequestDto>((reads, bound, chosen, token) => reads.GetRequestAsync(bound.Id, bound.Identity, chosen, id, Guid.NewGuid(), token), ct);

    [HttpGet("repair-orders/{id:guid}")]
    public Task<IActionResult> GetOrder(Guid id, CancellationToken ct) =>
        ReadPage<RepairOrderDto>((reads, bound, chosen, token) => reads.GetOrderAsync(bound.Id, bound.Identity, chosen, id, Guid.NewGuid(), token), ct);

    [HttpGet("estimates/{id:guid}")]
    public Task<IActionResult> GetEstimate(Guid id, CancellationToken ct) =>
        ReadPage<EstimateDto>((reads, bound, chosen, token) => reads.GetEstimateAsync(bound.Id, bound.Identity, chosen, id, Guid.NewGuid(), token), ct);

    [HttpGet("claims/{id:guid}")]
    public Task<IActionResult> GetClaim(Guid id, CancellationToken ct) =>
        ReadPage<ClaimDto>((reads, bound, chosen, token) => reads.GetClaimAsync(bound.Id, bound.Identity, chosen, id, Guid.NewGuid(), token), ct);

    [HttpGet("claims/{id:guid}/approved-revision")]
    public Task<IActionResult> ClaimApprovedRevision(Guid id, CancellationToken ct) =>
        ReadPage<EligibleClaimOrder>((reads, bound, chosen, token) => reads.ClaimApprovedRevisionAsync(bound.Id, bound.Identity, chosen, id, Guid.NewGuid(), token), ct);

    [HttpGet("work-executions/{id:guid}")]
    public Task<IActionResult> GetWork(Guid id, CancellationToken ct) =>
        ReadPage<WorkDetail>((reads, bound, chosen, token) => reads.GetWorkAsync(bound.Id, bound.Identity, chosen, id, Guid.NewGuid(), token), ct);

    [HttpGet("invoices/{id:guid}")]
    public Task<IActionResult> GetInvoice(Guid id, CancellationToken ct) =>
        ReadPage<InvoiceDto>((reads, bound, chosen, token) => reads.GetInvoiceAsync(bound.Id, bound.Identity, chosen, id, Guid.NewGuid(), token), ct);

    [HttpGet("invoices/{id:guid}/payments")]
    public Task<IActionResult> InvoicePayments(Guid id, CancellationToken ct) =>
        ReadPage<IReadOnlyList<PaymentDto>>((reads, bound, chosen, token) => reads.InvoicePaymentsAsync(bound.Id, bound.Identity, chosen, id, Guid.NewGuid(), token), ct);

    [HttpGet("deliveries/{id:guid}")]
    public Task<IActionResult> GetDelivery(Guid id, CancellationToken ct) =>
        ReadPage<DeliveryDto>((reads, bound, chosen, token) => reads.GetDeliveryAsync(bound.Id, bound.Identity, chosen, id, Guid.NewGuid(), token), ct);

    private async Task<IActionResult> ReadPage<T>(Func<PlatformGarageReadBoundary, DatabaseBoundPlatformTicketStore.BoundSession,
        PlatformGarageSelection, CancellationToken, Task<(bool Allowed, T? Value)>> read, CancellationToken ct) where T : class
    {
        var selection = services.GetService<PlatformGarageSelectionCoordinator>();
        var reads = services.GetService<PlatformGarageReadBoundary>();
        if (selection is null || reads is null)
            return Problem(statusCode: 503, title: "Platform workspace is unavailable.");
        T? result = null;
        var allowed = await selection.WithSelectedGarageAsync(HttpContext, async (bound, chosen, token) =>
        {
            var outcome = await read(reads, bound, chosen, token);
            result = outcome.Value;
            return outcome.Allowed;
        }, ct);
        return allowed ? result is null ? NotFound() : Ok(result) : Forbid(PlatformAuthentication.CookieScheme);
    }

    [HttpPost("garage/{garageId:guid}")]
    public async Task<IActionResult> SelectGarage(Guid garageId, CancellationToken ct)
    {
        if (!await PlatformAntiforgery.ValidateAsync(HttpContext, antiforgery))
            return Problem(statusCode: 400, title: "Antiforgery validation failed.");
        var selection = services.GetService<PlatformGarageSelectionCoordinator>();
        if (selection is null) return Problem(statusCode: 503, title: "Platform workspace is unavailable.");
        return await selection.SelectAsync(HttpContext, garageId, ct) ? NoContent() : Forbid(PlatformAuthentication.CookieScheme);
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
        return allowed ? StatusCode(201, result) : Forbid(PlatformAuthentication.CookieScheme);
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
        return allowed ? Ok(result) : Forbid(PlatformAuthentication.CookieScheme);
    }

    [HttpPost("service-requests/{id:guid}/convert")]
    public async Task<IActionResult> ConvertToRepairOrder(Guid id, ConvertRequestBody body,
        [FromHeader(Name = "Idempotency-Key")] string? key, CancellationToken ct)
    {
        if (!await PlatformAntiforgery.ValidateAsync(HttpContext, antiforgery))
            return Problem(statusCode: 400, title: "Antiforgery validation failed.");
        var selection = services.GetService<PlatformGarageSelectionCoordinator>();
        var converter = services.GetService<PlatformRepairOrderConverter>();
        if (selection is null || converter is null)
            return Problem(statusCode: 503, title: "Platform workspace is unavailable.");
        RepairOrderDto? result = null;
        var allowed = await selection.WithSelectedGarageAsync(HttpContext, async (bound, chosen, token) =>
        {
            result = await converter.ConvertAsync(bound.Id, bound.Identity, chosen, id, body.Version, key, Guid.NewGuid(), token);
            return result is not null;
        }, ct);
        return allowed ? StatusCode(201, result) : Forbid(PlatformAuthentication.CookieScheme);
    }

    [HttpPost("repair-orders/{id:guid}/estimates")]
    public Task<IActionResult> CreateEstimate(Guid id, EstimateDraft body,
        [FromHeader(Name = "Idempotency-Key")] string? key, CancellationToken ct) =>
        Estimate(new("create", id, null, body, Key: key), true, ct);

    [HttpPut("estimates/{id:guid}/draft")]
    public Task<IActionResult> UpdateEstimate(Guid id, EstimateChangeBody body, CancellationToken ct) =>
        Estimate(new("draft", id, body.Version, body.Draft), false, ct);

    [HttpPost("estimates/{id:guid}/revise")]
    public Task<IActionResult> ReviseEstimate(Guid id, EstimateChangeBody body,
        [FromHeader(Name = "Idempotency-Key")] string? key, CancellationToken ct) =>
        Estimate(new("revise", id, body.Version, body.Draft, Key: key), true, ct);

    [HttpPost("estimates/{id:guid}/submit")]
    public Task<IActionResult> SubmitEstimate(Guid id, ConvertRequestBody body, CancellationToken ct) =>
        Estimate(new("submit", id, body.Version, null), false, ct);

    [HttpPost("estimates/{id:guid}/approve")]
    public Task<IActionResult> ApproveEstimate(Guid id, EstimateDecisionBody body, CancellationToken ct) =>
        Estimate(new("approve", id, body.Version, null, body.RevisionId, Evidence: body.Evidence), false, ct);

    [HttpPost("estimates/{id:guid}/decline")]
    public Task<IActionResult> DeclineEstimate(Guid id, EstimateDecisionBody body, CancellationToken ct) =>
        Estimate(new("decline", id, body.Version, null, body.RevisionId, Reason: body.Reason, Evidence: body.Evidence), false, ct);

    [HttpPost("estimates/{id:guid}/cancel")]
    public Task<IActionResult> CancelEstimate(Guid id, EstimateDecisionBody body, CancellationToken ct) =>
        Estimate(new("cancel", id, body.Version, null, Reason: body.Reason), false, ct);

    private async Task<IActionResult> Estimate(EstimateCommand command, bool created, CancellationToken ct)
    {
        if (!await PlatformAntiforgery.ValidateAsync(HttpContext, antiforgery))
            return Problem(statusCode: 400, title: "Antiforgery validation failed.");
        var selection = services.GetService<PlatformGarageSelectionCoordinator>();
        var operations = services.GetService<PlatformEstimateOperations>();
        if (selection is null || operations is null)
            return Problem(statusCode: 503, title: "Platform workspace is unavailable.");
        EstimateDto? result = null;
        var allowed = await selection.WithSelectedGarageAsync(HttpContext, async (bound, chosen, token) =>
        {
            result = await operations.ExecuteAsync(bound.Id, bound.Identity, chosen, command, Guid.NewGuid(), token);
            return result is not null;
        }, ct);
        return allowed ? StatusCode(created ? 201 : 200, result) : Forbid(PlatformAuthentication.CookieScheme);
    }

    [HttpPost("repair-orders/{id:guid}/claims")]
    public Task<IActionResult> CreateClaim(Guid id, ClaimIntake body,
        [FromHeader(Name = "Idempotency-Key")] string? key, CancellationToken ct) =>
        Claim(new("create", id, Intake: body, Key: key), true, ct);

    [HttpPut("claims/{id:guid}/draft")]
    public Task<IActionResult> DraftClaim(Guid id, ClaimChange body, CancellationToken ct) =>
        Claim(new("draft", id, body.Version, body.Intake), false, ct);

    [HttpPost("claims/{id:guid}/submit")]
    public Task<IActionResult> SubmitClaim(Guid id, ClaimSubmissionBody body, CancellationToken ct) =>
        Claim(new("submit", id, body.Version, Consent: body.Consent, RevisionId: body.RevisionId), false, ct);

    [HttpPost("claims/{id:guid}/submissions")]
    public Task<IActionResult> AmendClaim(Guid id, ClaimSubmissionBody body,
        [FromHeader(Name = "Idempotency-Key")] string? key, CancellationToken ct) =>
        Claim(new("amend", id, body.Version, Consent: body.Consent, RevisionId: body.RevisionId, Key: key), true, ct);

    [HttpPost("claims/{id:guid}/review")]
    public Task<IActionResult> ReviewClaim(Guid id, ClaimVersionBody body, CancellationToken ct) =>
        Claim(new("review", id, body.Version), false, ct);

    [HttpPost("claims/{id:guid}/decisions")]
    public Task<IActionResult> DecideClaim(Guid id, ClaimDecisionBody body, CancellationToken ct) =>
        Claim(new("decide", id, body.Version, SubmissionId: body.SubmissionId,
            Outcome: body.Outcome, EvidenceReference: body.EvidenceReference, Reason: body.Reason), false, ct);

    [HttpPost("claims/{id:guid}/close")]
    public Task<IActionResult> CloseClaim(Guid id, ClaimVersionBody body, CancellationToken ct) =>
        Claim(new("close", id, body.Version, Reason: body.Reason), false, ct);

    private async Task<IActionResult> Claim(ClaimCommand command, bool created, CancellationToken ct)
    {
        if (!await PlatformAntiforgery.ValidateAsync(HttpContext, antiforgery))
            return Problem(statusCode: 400, title: "Antiforgery validation failed.");
        var selection = services.GetService<PlatformGarageSelectionCoordinator>();
        var operations = services.GetService<PlatformClaimOperations>();
        if (selection is null || operations is null)
            return Problem(statusCode: 503, title: "Platform workspace is unavailable.");
        ClaimDto? result = null;
        var allowed = await selection.WithSelectedGarageAsync(HttpContext, async (bound, chosen, token) =>
        {
            result = await operations.ExecuteAsync(bound.Id, bound.Identity, chosen, command, Guid.NewGuid(), token);
            return result is not null;
        }, ct);
        return allowed ? StatusCode(created ? 201 : 200, result) : Forbid(PlatformAuthentication.CookieScheme);
    }

    [HttpPost("inventory/parts")]
    public Task<IActionResult> CreatePart(StockPartBody body, [FromHeader(Name = "Idempotency-Key")] string? key, CancellationToken ct) =>
        Stock(new("part", Sku: body.Sku, Description: body.Description, Unit: body.Unit, Key: key), ct);

    [HttpPost("inventory/receipts")]
    public Task<IActionResult> ReceiveStock(StockReceiptBody body, [FromHeader(Name = "Idempotency-Key")] string? key, CancellationToken ct) =>
        Stock(new("receipt", PartId: body.PartId, LocationId: body.LocationId, Quantity: body.Quantity, Reference: body.Reference, Key: key), ct);

    [HttpPost("inventory/balances/{id:guid}/reservations")]
    public Task<IActionResult> ReserveStock(Guid id, StockReserveBody body, [FromHeader(Name = "Idempotency-Key")] string? key, CancellationToken ct) =>
        Stock(new("reserve", Id: id, LocationId: body.LocationId, OrderId: body.OrderId, Quantity: body.Quantity, Version: body.Version, Key: key), ct);

    [HttpPost("inventory/reservations/{id:guid}/release")]
    public Task<IActionResult> ReleaseStock(Guid id, StockVersionBody body, [FromHeader(Name = "Idempotency-Key")] string? key, CancellationToken ct) =>
        Stock(new("release", Id: id, LocationId: body.LocationId, Version: body.Version, Key: key), ct);

    [HttpPost("inventory/balances/{id:guid}/adjustments")]
    public Task<IActionResult> AdjustStock(Guid id, StockAdjustBody body, [FromHeader(Name = "Idempotency-Key")] string? key, CancellationToken ct) =>
        Stock(new("adjust", Id: id, LocationId: body.LocationId, Quantity: body.Quantity, Damaged: body.Damaged, Reason: body.Reason, Version: body.Version, Key: key), ct);

    [HttpPost("inventory/adjustments/{id:guid}/approve")]
    public Task<IActionResult> ApproveStockAdjustment(Guid id, StockVersionBody body, [FromHeader(Name = "Idempotency-Key")] string? key, CancellationToken ct) =>
        Stock(new("approve", Id: id, LocationId: body.LocationId, Version: body.Version, Key: key), ct);

    private async Task<IActionResult> Stock(StockCommand command, CancellationToken ct)
    {
        if (!await PlatformAntiforgery.ValidateAsync(HttpContext, antiforgery))
            return Problem(statusCode: 400, title: "Antiforgery validation failed.");
        var selection = services.GetService<PlatformGarageSelectionCoordinator>();
        var operations = services.GetService<PlatformStockOperations>();
        if (selection is null || operations is null)
            return Problem(statusCode: 503, title: "Platform workspace is unavailable.");
        StockResult? result = null;
        var allowed = await selection.WithSelectedGarageAsync(HttpContext, async (bound, chosen, token) =>
        {
            result = await operations.ExecuteAsync(bound.Id, bound.Identity, chosen, command, Guid.NewGuid(), token);
            return result is not null;
        }, ct);
        return allowed ? Ok(result) : Forbid(PlatformAuthentication.CookieScheme);
    }

    [HttpPost("repair-orders/{id:guid}/work-execution")]
    public Task<IActionResult> CreateWork(Guid id, [FromHeader(Name = "Idempotency-Key")] string? key, CancellationToken ct) =>
        Work(new("create", id, null, key), ct);

    [HttpPost("work-executions/{id:guid}/{operation}")]
    public Task<IActionResult> UpdateWork(Guid id, string operation, WorkBody body,
        [FromHeader(Name = "Idempotency-Key")] string? key, CancellationToken ct)
    {
        if (operation is not ("assign" or "authorize" or "revoke" or "start" or "pause" or "resume" or "task" or
            "complete-task" or "record" or "request-correction" or "correct" or "request-completion" or
            "inspect-approve" or "inspect-reject" or "close" or "cancel" or "issue" or "return" or "release"))
            return Task.FromResult<IActionResult>(NotFound());
        return Work(body.Command(operation, id, key), ct);
    }

    private async Task<IActionResult> Work(WorkCommand command, CancellationToken ct)
    {
        if (!await PlatformAntiforgery.ValidateAsync(HttpContext, antiforgery))
            return Problem(statusCode: 400, title: "Antiforgery validation failed.");
        var selection = services.GetService<PlatformGarageSelectionCoordinator>();
        var operations = services.GetService<PlatformWorkOperations>();
        if (selection is null || operations is null)
            return Problem(statusCode: 503, title: "Platform workspace is unavailable.");
        WorkDetail? result = null;
        var allowed = await selection.WithSelectedGarageAsync(HttpContext, async (bound, chosen, token) =>
        {
            result = await operations.ExecuteAsync(bound.Id, bound.Identity, chosen, command, Guid.NewGuid(), token);
            return result is not null;
        }, ct);
        return allowed ? Ok(result) : Forbid(PlatformAuthentication.CookieScheme);
    }

    [HttpPost("repair-orders/{id:guid}/invoices")]
    public Task<IActionResult> CreateInvoice(Guid id, BillingCreate body, [FromHeader(Name = "Idempotency-Key")] string? key, CancellationToken ct) =>
        Billing(new("create", id, null, key, RevisionId: body.RevisionId, ExecutionVersion: body.ExecutionVersion), ct);

    [HttpPut("invoices/{id:guid}/draft")]
    public Task<IActionResult> DraftInvoice(Guid id, BillingVersion body, [FromHeader(Name = "Idempotency-Key")] string? key, CancellationToken ct) =>
        Billing(new("draft", id, body.Version, key), ct);

    [HttpPost("invoices/{id:guid}/issue")]
    public Task<IActionResult> IssueInvoice(Guid id, BillingVersion body, [FromHeader(Name = "Idempotency-Key")] string? key, CancellationToken ct) =>
        Billing(new("issue", id, body.Version, key), ct);

    [HttpPost("invoices/{id:guid}/payments")]
    public Task<IActionResult> RecordPayment(Guid id, PaymentBody body, [FromHeader(Name = "Idempotency-Key")] string? key, CancellationToken ct) =>
        Billing(new("payment", id, body.Version, key, body.Amount, body.Currency, body.Reference, body.Method, body.ReceivedAtUtc), ct);

    [HttpPost("invoices/{id:guid}/payments/reverse")]
    public Task<IActionResult> ReversePayment(Guid id, ReversalBody body, [FromHeader(Name = "Idempotency-Key")] string? key, CancellationToken ct) =>
        Billing(new("reverse", id, body.Version, key, PaymentId: body.PaymentId, Reason: body.Reason), ct);

    private async Task<IActionResult> Billing(BillingCommand command, CancellationToken ct)
    {
        if (!await PlatformAntiforgery.ValidateAsync(HttpContext, antiforgery))
            return Problem(statusCode: 400, title: "Antiforgery validation failed.");
        var selection = services.GetService<PlatformGarageSelectionCoordinator>();
        var operations = services.GetService<PlatformBillingOperations>();
        if (selection is null || operations is null)
            return Problem(statusCode: 503, title: "Platform workspace is unavailable.");
        InvoiceDto? result = null;
        var allowed = await selection.WithSelectedGarageAsync(HttpContext, async (bound, chosen, token) =>
        {
            result = await operations.ExecuteAsync(bound.Id, bound.Identity, chosen, command, Guid.NewGuid(), token);
            return result is not null;
        }, ct);
        return allowed ? Ok(result) : Forbid(PlatformAuthentication.CookieScheme);
    }

    [HttpPost("deliveries")]
    public Task<IActionResult> PrepareDelivery(PrepareDeliveryBody body, [FromHeader(Name = "Idempotency-Key")] string? key, CancellationToken ct) =>
        Delivery(new("prepare", body.OrderId, null, key, body.SourceVersion, body.PlannedPickupUtc), ct);

    [HttpPost("deliveries/{id:guid}/complete")]
    public Task<IActionResult> CompleteDelivery(Guid id, CompleteDeliveryBody body, [FromHeader(Name = "Idempotency-Key")] string? key, CancellationToken ct) =>
        Delivery(new("complete", id, body.Version, key, Handover: body.Handover), ct);

    [HttpPost("deliveries/{id:guid}/cancel")]
    public Task<IActionResult> CancelDelivery(Guid id, CancelDeliveryBody body, [FromHeader(Name = "Idempotency-Key")] string? key, CancellationToken ct) =>
        Delivery(new("cancel", id, body.Version, key, Reason: body.Reason), ct);

    private async Task<IActionResult> Delivery(DeliveryCommand command, CancellationToken ct)
    {
        if (!await PlatformAntiforgery.ValidateAsync(HttpContext, antiforgery))
            return Problem(statusCode: 400, title: "Antiforgery validation failed.");
        var selection = services.GetService<PlatformGarageSelectionCoordinator>();
        var operations = services.GetService<PlatformDeliveryOperations>();
        if (selection is null || operations is null)
            return Problem(statusCode: 503, title: "Platform workspace is unavailable.");
        DeliveryDto? result = null;
        var allowed = await selection.WithSelectedGarageAsync(HttpContext, async (bound, chosen, token) =>
        {
            result = await operations.ExecuteAsync(bound.Id, bound.Identity, chosen, command, Guid.NewGuid(), token);
            return result is not null;
        }, ct);
        return allowed ? Ok(result) : Forbid(PlatformAuthentication.CookieScheme);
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
        return allowed ? Ok(result) : Forbid(PlatformAuthentication.CookieScheme);
    }
}
