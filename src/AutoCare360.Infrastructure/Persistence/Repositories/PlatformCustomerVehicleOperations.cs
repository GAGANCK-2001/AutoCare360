using System.Data;
using AutoCare360.Application.Customers;
using AutoCare360.Application.Tenancy;
using AutoCare360.Application.Users;
using AutoCare360.Application.Vehicles;
using Microsoft.EntityFrameworkCore;

namespace AutoCare360.Infrastructure.Persistence.Repositories;

// Unregistered. The caller must authenticate the named platform cookie and pin
// its selected garage. Session IDs and identity objects are not credentials.
internal sealed class PlatformCustomerVehicleOperations(DbContextOptions<AutoCare360DbContext> options, TimeProvider clock)
{
    internal Task<(bool Allowed, CustomerDto? Value)> CreateCustomerAsync(Guid session, PlatformIdentityKey identity,
        PlatformGarageSelection selection, string first, string last, string email, string phone, Guid correlation, CancellationToken ct) =>
        WriteCoreAsync(session, identity, selection, PlatformOperationAuditCodes.CustomerCreated, correlation,
            async (db, scope, token) => { var value = await new CustomerService(new CustomerRepository(db), scope).CreateAsync(first, last, email, phone, token); return (value, value.Id); }, ct);

    internal Task<(bool Allowed, CustomerDto? Value)> UpdateCustomerAsync(Guid session, PlatformIdentityKey identity,
        PlatformGarageSelection selection, Guid id, string first, string last, string email, string phone, Guid correlation, CancellationToken ct) =>
        WriteCoreAsync(session, identity, selection, PlatformOperationAuditCodes.CustomerUpdated, correlation,
            async (db, scope, token) => { var value = await new CustomerService(new CustomerRepository(db), scope).UpdateAsync(id, first, last, email, phone, token); return (value, value.Id); }, ct);

    internal Task<(bool Allowed, bool Value)> DeleteCustomerAsync(Guid session, PlatformIdentityKey identity,
        PlatformGarageSelection selection, Guid id, Guid correlation, CancellationToken ct) =>
        WriteCoreAsync(session, identity, selection, PlatformOperationAuditCodes.CustomerDeleted, correlation,
            async (db, scope, token) => { await new CustomerService(new CustomerRepository(db), scope).DeleteAsync(id, token); return (true, id); }, ct);

    internal Task<(bool Allowed, VehicleDto? Value)> CreateVehicleAsync(Guid session, PlatformIdentityKey identity,
        PlatformGarageSelection selection, Guid customerId, VehicleDetails details, Guid correlation, CancellationToken ct) =>
        WriteCoreAsync(session, identity, selection, PlatformOperationAuditCodes.VehicleCreated, correlation,
            async (db, scope, token) => { var value = await new VehicleService(new VehicleRepository(db), scope).CreateAsync(customerId, details, token); return (value, value.Id); }, ct);

    internal Task<(bool Allowed, VehicleDto? Value)> UpdateVehicleAsync(Guid session, PlatformIdentityKey identity,
        PlatformGarageSelection selection, Guid id, VehicleDetails details, Guid correlation, CancellationToken ct) =>
        WriteCoreAsync(session, identity, selection, PlatformOperationAuditCodes.VehicleUpdated, correlation,
            async (db, scope, token) => { var value = await new VehicleService(new VehicleRepository(db), scope).UpdateAsync(id, details, token); return (value, value.Id); }, ct);

    internal Task<(bool Allowed, bool Value)> DeleteVehicleAsync(Guid session, PlatformIdentityKey identity,
        PlatformGarageSelection selection, Guid id, Guid correlation, CancellationToken ct) =>
        WriteCoreAsync(session, identity, selection, PlatformOperationAuditCodes.VehicleDeleted, correlation,
            async (db, scope, token) => { await new VehicleService(new VehicleRepository(db), scope).DeleteAsync(id, token); return (true, id); }, ct);

    // Only the typed methods above supply callbacks; callers cannot inject SQL.
    private async Task<(bool Allowed, T? Value)> WriteCoreAsync<T>(Guid sessionId, PlatformIdentityKey identity,
        PlatformGarageSelection selection, int operation, Guid correlationId,
        Func<AutoCare360DbContext, ICurrentTenant, CancellationToken, Task<(T Value, Guid Target)>> write, CancellationToken ct)
    {
        if (sessionId == Guid.Empty || identity is null || selection is null || selection.GarageId == Guid.Empty ||
            selection.ActorId == Guid.Empty || correlationId == Guid.Empty) return (false, default);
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
        var (value, target) = await write(db, scope, ct);
        if (target == Guid.Empty) throw new InvalidOperationException();
        await attribution.RecordCustomerVehicleAsync(actor, sessionId, target, correlationId, operation, clock, ct);
        if (clock.GetUtcNow() >= expiry.Value) return (false, default);
        await transaction.CommitAsync(ct);
        return (true, value);
    }

    private sealed record Candidate(Guid Id, bool Active);
    private static Task<Candidate[]> FindAssignments(AutoCare360DbContext db, PlatformIdentityKey identity, CancellationToken ct) =>
        db.Set<PlatformAssignmentRecord>().AsNoTracking().Where(x => x.Issuer == identity.Issuer && x.SubjectId == identity.SubjectId &&
            x.Permission == (int)PlatformPermission.SuperAdministrator).Select(x => new Candidate(x.Id, x.IsActive)).Take(2).ToArrayAsync(ct);
    private sealed record Scope(Guid TenantId) : ICurrentTenant;
}
