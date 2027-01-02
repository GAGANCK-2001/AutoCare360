using System.Data;
using AutoCare360.Application.Customers;
using AutoCare360.Application.Vehicles;
using AutoCare360.Application.ServiceRequests;
using AutoCare360.Application.RepairOrders;
using AutoCare360.Application.Estimates;
using AutoCare360.Application.Claims;
using AutoCare360.Application.Inventory;
using AutoCare360.Application.WorkExecution;
using AutoCare360.Application.Billing;
using AutoCare360.Application.Delivery;
using AutoCare360.Application.ServiceHistory;
using AutoCare360.Domain.Service;
using AutoCare360.Domain.Claims;
using AutoCare360.Domain.WorkExecution;
using AutoCare360.Domain.Billing;
using AutoCare360.Domain.Delivery;
using AutoCare360.Application.Tenancy;
using AutoCare360.Application.Users;
using Microsoft.EntityFrameworkCore;

namespace AutoCare360.Infrastructure.Persistence.Repositories;

// Unregistered. Callers must authenticate the named platform cookie, pin its
// server-held garage selection. Each method selects a specific scoped read.
// Neither session IDs nor identity objects are authentication credentials.
internal sealed class PlatformGarageReadBoundary(DbContextOptions<AutoCare360DbContext> options, TimeProvider clock, IEstimatePricingPolicies policies)
{
    internal Task<(bool Allowed, CustomerPage? Value)> ListCustomersAsync(Guid sessionId, PlatformIdentityKey identity,
        PlatformGarageSelection selection, CustomerListQuery query, Guid correlationId, CancellationToken ct) =>
        ReadCoreAsync(sessionId, identity, selection, 400, correlationId,
            (db, scope, _, token) => new CustomerService(new CustomerRepository(db), scope).ListAsync(query, token), ct);

    internal Task<(bool Allowed, VehiclePage? Value)> ListVehiclesAsync(Guid sessionId, PlatformIdentityKey identity,
        PlatformGarageSelection selection, VehicleListQuery query, Guid correlationId, CancellationToken ct) =>
        ReadCoreAsync(sessionId, identity, selection, 401, correlationId,
            (db, scope, _, token) => new VehicleService(new VehicleRepository(db), scope).ListAsync(query, token), ct);

    internal Task<(bool Allowed, ServiceRequestPage? Value)> ListRequestsAsync(Guid sessionId, PlatformIdentityKey identity,
        PlatformGarageSelection selection, ServiceRequestQuery query, Guid correlationId, CancellationToken ct) =>
        ReadCoreAsync(sessionId, identity, selection, 402, correlationId,
            (db, scope, _, token) => new ServiceRequestRepository(db, scope, clock).ListAsync(query.Validate(), token), ct);

    internal Task<(bool Allowed, RepairOrderPage? Value)> ListOrdersAsync(Guid sessionId, PlatformIdentityKey identity,
        PlatformGarageSelection selection, int page, int size, Guid correlationId, CancellationToken ct) =>
        ReadCoreAsync(sessionId, identity, selection, 403, correlationId,
            (db, scope, _, token) => { ValidatePage(page, size); return new RepairOrderRepository(db, scope, clock).ListAsync(page, size, token); }, ct);

    internal Task<(bool Allowed, EstimatePage? Value)> ListEstimatesAsync(Guid sessionId, PlatformIdentityKey identity,
        PlatformGarageSelection selection, int page, int size, Guid correlationId, CancellationToken ct) =>
        ReadCoreAsync(sessionId, identity, selection, 404, correlationId,
            (db, scope, _, token) => { ValidatePage(page, size); return new EstimateRepository(db, scope, clock, policies).ListAsync(page, size, token); }, ct);

    internal Task<(bool Allowed, ClaimPage? Value)> ListClaimsAsync(Guid sessionId, PlatformIdentityKey identity,
        PlatformGarageSelection selection, int page, int size, Guid correlationId, CancellationToken ct) =>
        ReadCoreAsync(sessionId, identity, selection, 405, correlationId,
            (db, scope, _, token) => { ValidatePage(page, size); return new ClaimRepository(db, scope, clock).ListAsync(page, size, token); }, ct);

    internal Task<(bool Allowed, StockPage<StockBalanceDto>? Value)> ListStockAsync(Guid sessionId, PlatformIdentityKey identity,
        PlatformGarageSelection selection, int page, int size, Guid correlationId, CancellationToken ct) =>
        ReadCoreAsync(sessionId, identity, selection, 406, correlationId,
            (db, scope, _, token) => { StockService.Page(page, size); return new StockRepository(db, scope, clock).BalancesAsync(page, size, token); }, ct);

    internal Task<(bool Allowed, WorkPage? Value)> ListWorkAsync(Guid sessionId, PlatformIdentityKey identity,
        PlatformGarageSelection selection, int page, int size, Guid correlationId, CancellationToken ct) =>
        ReadCoreAsync(sessionId, identity, selection, 407, correlationId,
            (db, scope, actor, token) => { ValidatePage(page, size); return new WorkRepository(db, scope, clock).ListAsync(page, size, actor, true, token); }, ct);

    internal Task<(bool Allowed, InvoicePage? Value)> ListInvoicesAsync(Guid sessionId, PlatformIdentityKey identity,
        PlatformGarageSelection selection, int page, int size, Guid correlationId, CancellationToken ct) =>
        ReadCoreAsync(sessionId, identity, selection, 408, correlationId,
            (db, scope, _, token) => { BillingService.Page(page, size); return new BillingRepository(db, scope, clock, policies).ListAsync(page, size, token); }, ct);

    internal Task<(bool Allowed, DeliveryPage? Value)> ListDeliveriesAsync(Guid sessionId, PlatformIdentityKey identity,
        PlatformGarageSelection selection, int page, int size, Guid correlationId, CancellationToken ct) =>
        ReadCoreAsync(sessionId, identity, selection, 409, correlationId,
            (db, scope, _, token) => { DeliveryService.Page(page, size); return new DeliveryRepository(db, scope, clock).ListAsync(page, size, token); }, ct);

    internal Task<(bool Allowed, ServiceHistoryPage? Value)> ReadHistoryAsync(Guid sessionId, PlatformIdentityKey identity,
        PlatformGarageSelection selection, Guid vehicleId, int page, int size, Guid correlationId, CancellationToken ct) =>
        ReadCoreAsync(sessionId, identity, selection, 410, correlationId,
            (db, scope, _, token) => new ServiceHistoryReader(db, scope).ReadWithinSerializableTransactionAsync(vehicleId, page, size, token), ct,
            vehicleId);

    internal Task<(bool Allowed, CustomerDto? Value)> GetCustomerAsync(Guid sessionId, PlatformIdentityKey identity,
        PlatformGarageSelection selection, Guid id, Guid correlationId, CancellationToken ct) =>
        ReadCoreAsync(sessionId, identity, selection, 411, correlationId,
            (db, scope, _, token) => new CustomerService(new CustomerRepository(db), scope).GetByIdAsync(id, token), ct, id);

    internal Task<(bool Allowed, VehicleDto? Value)> GetVehicleAsync(Guid sessionId, PlatformIdentityKey identity,
        PlatformGarageSelection selection, Guid id, Guid correlationId, CancellationToken ct) =>
        ReadCoreAsync(sessionId, identity, selection, 412, correlationId,
            (db, scope, _, token) => new VehicleService(new VehicleRepository(db), scope).GetByIdAsync(id, token), ct, id);

    internal Task<(bool Allowed, ServiceRequestDto? Value)> GetRequestAsync(Guid sessionId, PlatformIdentityKey identity,
        PlatformGarageSelection selection, Guid id, Guid correlationId, CancellationToken ct) =>
        ReadCoreAsync(sessionId, identity, selection, 413, correlationId,
            async (db, scope, _, token) => await new ServiceRequestRepository(db, scope, clock).GetAsync(id, token) ?? throw new ServiceRequestNotFoundException(), ct, id);

    internal Task<(bool Allowed, RepairOrderDto? Value)> GetOrderAsync(Guid sessionId, PlatformIdentityKey identity,
        PlatformGarageSelection selection, Guid id, Guid correlationId, CancellationToken ct) =>
        ReadCoreAsync(sessionId, identity, selection, 414, correlationId,
            async (db, scope, _, token) => await new RepairOrderRepository(db, scope, clock).GetAsync(id, token) ?? throw new ServiceRequestNotFoundException(), ct, id);

    internal Task<(bool Allowed, EstimateDto? Value)> GetEstimateAsync(Guid sessionId, PlatformIdentityKey identity,
        PlatformGarageSelection selection, Guid id, Guid correlationId, CancellationToken ct) =>
        ReadCoreAsync(sessionId, identity, selection, 415, correlationId,
            async (db, scope, _, token) => await new EstimateRepository(db, scope, clock, policies).GetAsync(id, token) ?? throw new EstimateNotFoundException(), ct, id);

    internal Task<(bool Allowed, ClaimDto? Value)> GetClaimAsync(Guid sessionId, PlatformIdentityKey identity,
        PlatformGarageSelection selection, Guid id, Guid correlationId, CancellationToken ct) =>
        ReadCoreAsync(sessionId, identity, selection, 416, correlationId,
            async (db, scope, _, token) => await new ClaimRepository(db, scope, clock).GetAsync(id, token) ?? throw new ClaimNotFoundException(), ct, id);

    internal Task<(bool Allowed, WorkDetail? Value)> GetWorkAsync(Guid sessionId, PlatformIdentityKey identity,
        PlatformGarageSelection selection, Guid id, Guid correlationId, CancellationToken ct) =>
        ReadCoreAsync(sessionId, identity, selection, 417, correlationId,
            async (db, scope, actor, token) => await new WorkRepository(db, scope, clock).GetAsync(id, actor, true, token) ?? throw new WorkNotFoundException(), ct, id);

    internal Task<(bool Allowed, InvoiceDto? Value)> GetInvoiceAsync(Guid sessionId, PlatformIdentityKey identity,
        PlatformGarageSelection selection, Guid id, Guid correlationId, CancellationToken ct) =>
        ReadCoreAsync(sessionId, identity, selection, 418, correlationId,
            async (db, scope, _, token) => await new BillingRepository(db, scope, clock, policies).GetAsync(id, token) ?? throw new BillingNotFoundException(), ct, id);

    internal Task<(bool Allowed, DeliveryDto? Value)> GetDeliveryAsync(Guid sessionId, PlatformIdentityKey identity,
        PlatformGarageSelection selection, Guid id, Guid correlationId, CancellationToken ct) =>
        ReadCoreAsync(sessionId, identity, selection, 419, correlationId,
            async (db, scope, _, token) => await new DeliveryRepository(db, scope, clock).GetAsync(id, token) ?? throw new DeliveryNotFoundException(), ct, id);

    internal Task<(bool Allowed, StockPage<StockPartDto>? Value)> ListPartsAsync(Guid sessionId, PlatformIdentityKey identity,
        PlatformGarageSelection selection, int page, int size, string? search, Guid correlationId, CancellationToken ct) =>
        ReadCoreAsync(sessionId, identity, selection, 420, correlationId,
            (db, scope, _, token) => { StockService.Page(page, size); return new StockRepository(db, scope, clock).PartsAsync(page, size, search, token); }, ct);

    internal Task<(bool Allowed, StockPage<StockReservationDto>? Value)> ListReservationsAsync(Guid sessionId, PlatformIdentityKey identity,
        PlatformGarageSelection selection, int page, int size, Guid correlationId, CancellationToken ct) =>
        ReadCoreAsync(sessionId, identity, selection, 421, correlationId,
            (db, scope, _, token) => { StockService.Page(page, size); return new StockRepository(db, scope, clock).ReservationsAsync(page, size, token); }, ct);

    internal Task<(bool Allowed, StockPage<StockAdjustmentDto>? Value)> ListAdjustmentsAsync(Guid sessionId, PlatformIdentityKey identity,
        PlatformGarageSelection selection, int page, int size, Guid correlationId, CancellationToken ct) =>
        ReadCoreAsync(sessionId, identity, selection, 422, correlationId,
            (db, scope, _, token) => { StockService.Page(page, size); return new StockRepository(db, scope, clock).AdjustmentsAsync(page, size, token); }, ct);

    internal Task<(bool Allowed, StockPage<StockMovementDto>? Value)> ListStockHistoryAsync(Guid sessionId, PlatformIdentityKey identity,
        PlatformGarageSelection selection, int page, int size, Guid correlationId, CancellationToken ct) =>
        ReadCoreAsync(sessionId, identity, selection, 423, correlationId,
            (db, scope, _, token) => { StockService.Page(page, size); return new StockRepository(db, scope, clock).HistoryAsync(page, size, token); }, ct);

    internal Task<(bool Allowed, TechnicianPage? Value)> ListTechniciansAsync(Guid sessionId, PlatformIdentityKey identity,
        PlatformGarageSelection selection, int page, int size, string? search, Guid correlationId, CancellationToken ct) =>
        ReadCoreAsync(sessionId, identity, selection, 424, correlationId,
            (db, scope, _, token) =>
            {
                if (page < 1 || size is < 1 or > 100 || (search?.Trim().Length ?? 0) > 100)
                    throw new WorkValidationException("query", "Use a positive page, size 1–100 and search up to 100 characters.");
                return new WorkRepository(db, scope, clock).TechniciansAsync(search?.Trim(), page, size, token);
            }, ct);

    internal Task<(bool Allowed, StockLocationDto? Value)> StockLocationAsync(Guid sessionId, PlatformIdentityKey identity,
        PlatformGarageSelection selection, Guid correlationId, CancellationToken ct) =>
        ReadCoreAsync(sessionId, identity, selection, 425, correlationId,
            (db, scope, _, token) => new StockRepository(db, scope, clock).LocationAsync(token), ct);

    internal Task<(bool Allowed, StockPage<StockOrderDto>? Value)> StockOrdersAsync(Guid sessionId, PlatformIdentityKey identity,
        PlatformGarageSelection selection, int page, int size, Guid correlationId, CancellationToken ct) =>
        ReadCoreAsync(sessionId, identity, selection, 426, correlationId,
            (db, scope, _, token) => { StockService.Page(page, size); return new StockRepository(db, scope, clock).OrdersAsync(page, size, token); }, ct);

    internal Task<(bool Allowed, IReadOnlyList<EligibleClaimOrder>? Value)> ClaimOrdersAsync(Guid sessionId, PlatformIdentityKey identity,
        PlatformGarageSelection selection, int page, int size, Guid correlationId, CancellationToken ct) =>
        ReadCoreAsync(sessionId, identity, selection, 427, correlationId,
            (db, scope, _, token) => { if (page < 1 || size is < 1 or > 100) throw new ClaimValidationException("pagination", "Use a positive page and size from 1 to 100."); return new ClaimRepository(db, scope, clock).EligibleAsync(page, size, token); }, ct);

    internal Task<(bool Allowed, EligiblePage? Value)> BillingOrdersAsync(Guid sessionId, PlatformIdentityKey identity,
        PlatformGarageSelection selection, int page, int size, Guid correlationId, CancellationToken ct) =>
        ReadCoreAsync(sessionId, identity, selection, 428, correlationId,
            (db, scope, _, token) => { BillingService.Page(page, size); return new BillingRepository(db, scope, clock, policies).EligibleAsync(page, size, token); }, ct);

    internal Task<(bool Allowed, DeliverySourcePage? Value)> DeliverySourcesAsync(Guid sessionId, PlatformIdentityKey identity,
        PlatformGarageSelection selection, int page, int size, Guid correlationId, CancellationToken ct) =>
        ReadCoreAsync(sessionId, identity, selection, 429, correlationId,
            (db, scope, _, token) => { DeliveryService.Page(page, size); return new DeliveryRepository(db, scope, clock).EligibleAsync(page, size, token); }, ct);

    internal Task<(bool Allowed, EligibleClaimOrder? Value)> ClaimApprovedRevisionAsync(Guid sessionId, PlatformIdentityKey identity,
        PlatformGarageSelection selection, Guid id, Guid correlationId, CancellationToken ct) =>
        ReadCoreAsync(sessionId, identity, selection, 430, correlationId,
            async (db, scope, _, token) => await new ClaimRepository(db, scope, clock).ApprovedRevisionAsync(id, token) ?? throw new ClaimNotFoundException(), ct, id);

    internal Task<(bool Allowed, IReadOnlyList<PaymentDto>? Value)> InvoicePaymentsAsync(Guid sessionId, PlatformIdentityKey identity,
        PlatformGarageSelection selection, Guid id, Guid correlationId, CancellationToken ct) =>
        ReadCoreAsync(sessionId, identity, selection, 431, correlationId, async (db, scope, _, token) =>
        {
            var repository = new BillingRepository(db, scope, clock, policies);
            if (await repository.GetAsync(id, token) is null) throw new BillingNotFoundException();
            return await repository.PaymentsAsync(id, token);
        }, ct, id);

    // Private callbacks are selected only by the typed methods above; callers
    // cannot inject an arbitrary database operation into a read boundary.
    private async Task<(bool Allowed, T? Value)> ReadCoreAsync<T>(Guid sessionId, PlatformIdentityKey identity,
        PlatformGarageSelection selection, int operation, Guid correlationId,
        Func<AutoCare360DbContext, ICurrentTenant, Guid, CancellationToken, Task<T>> read, CancellationToken ct, Guid? targetId = null)
    {
        if (sessionId == Guid.Empty || identity is null || selection is null || selection.GarageId == Guid.Empty ||
            selection.ActorId == Guid.Empty || correlationId == Guid.Empty || operation is < 400 or > 431 || targetId == Guid.Empty)
            return (false, default);
        var scope = new Scope(selection.GarageId);
        await using var db = new AutoCare360DbContext(options, scope);
        var before = await FindAssignments(db, identity, ct);
        if (before.Length != 1 || !before[0].Active) return (false, default);
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var expiry = await new PlatformSessionStateGuard(db, clock).LockAndCheckAsync(sessionId, identity, before[0].Id, ct);
        if (expiry is null || expiry.Value != selection.SessionExpiresAt) return (false, default);
        var after = await FindAssignments(db, identity, ct);
        if (after.Length != 1 || after[0] != before[0] || !after[0].Active) return (false, default);
        var attribution = new PlatformActorAttributionStore(db, scope);
        var actor = await attribution.GetOrCreateAsync(before[0].Id, ct);
        if (actor != selection.ActorId) return (false, default);
        var value = await read(db, scope, actor, ct);
        await attribution.RecordReadAsync(actor, sessionId, targetId ?? selection.GarageId, correlationId, operation, clock, ct);
        if (clock.GetUtcNow() >= expiry.Value) return (false, default);
        await transaction.CommitAsync(ct);
        return (true, value);
    }

    private sealed record Candidate(Guid Id, bool Active);
    private static void ValidatePage(int page, int size)
    {
        if (page < 1 || size is < 1 or > 100)
            throw new ServiceRequestValidationException(new Dictionary<string, string[]> { ["pagination"] = ["Use a positive page and size from 1 to 100."] });
    }
    private static Task<Candidate[]> FindAssignments(AutoCare360DbContext db, PlatformIdentityKey identity, CancellationToken ct) =>
        db.Set<PlatformAssignmentRecord>().AsNoTracking().Where(x => x.Issuer == identity.Issuer && x.SubjectId == identity.SubjectId &&
            x.Permission == (int)PlatformPermission.SuperAdministrator).Select(x => new Candidate(x.Id, x.IsActive)).Take(2).ToArrayAsync(ct);
    private sealed record Scope(Guid TenantId) : ICurrentTenant;
}
