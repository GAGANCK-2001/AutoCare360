using AutoCare360.Application.RepairOrders;
using AutoCare360.Application.ServiceRequests;
using AutoCare360.Domain.Service;
using AutoCare360.Infrastructure.Persistence;
using AutoCare360.Infrastructure.Persistence.Repositories;
using Microsoft.EntityFrameworkCore;

namespace AutoCare360.PlatformDemoValidation;

// Staged employee compatibility only. This does not enable platform conversion.
internal static class RepairOrderMigrationChecks
{
    private const string ReplayKey = "synthetic-employee-conversion-key";
    internal sealed record Fixture(Guid OrderId, Guid RequestId, Guid ActorId, string SourceVersion);

    internal static async Task<Fixture> BeforeMigrationAsync(DbContextOptions<AutoCare360DbContext> options,
        SyntheticFixtures fixtures, ServiceRequestMigrationChecks.Fixture request)
    {
        await using var db = Scoped(options, fixtures.North.Id);
        var tenant = new TenantScope(fixtures.North.Id);
        var actor = new Actor(request.ActorId);
        var requests = new ServiceRequestService(new ServiceRequestRepository(db, tenant, TimeProvider.System), actor);
        var current = await requests.GetAsync(request.Id, default);
        ServiceRequestDto checkedIn;
        await using (var transaction = await db.Database.BeginTransactionAsync())
        {
            checkedIn = await requests.CheckInAsync(request.Id, current.Version, default);
            await transaction.CommitAsync();
        }
        var orders = new RepairOrderService(new RepairOrderRepository(db, tenant, TimeProvider.System), actor);
        await using var convert = await db.Database.BeginTransactionAsync();
        var order = await orders.ConvertAsync(request.Id, checkedIn.Version, ReplayKey, default);
        await convert.CommitAsync();
        Program.Check(order.CreatedById == request.ActorId && order.SourceRequestId == request.Id, "historical employee repair order");
        return new(order.Id, request.Id, request.ActorId, checkedIn.Version);
    }

    internal static async Task AfterMigrationAsync(DbContextOptions<AutoCare360DbContext> options,
        SyntheticFixtures fixtures, Fixture historical)
    {
        await using var db = Scoped(options, fixtures.North.Id);
        var tenant = new TenantScope(fixtures.North.Id);
        var orders = new RepairOrderService(new RepairOrderRepository(db, tenant, TimeProvider.System), new Actor(historical.ActorId));
        await using (var transaction = await db.Database.BeginTransactionAsync())
        {
            var replayed = await orders.ConvertAsync(historical.RequestId, historical.SourceVersion, ReplayKey, default);
            Program.Check(replayed.Id == historical.OrderId && replayed.CreatedById == historical.ActorId, "repair conversion replay preserved");
            await transaction.CommitAsync();
        }
        var stored = await orders.GetAsync(historical.OrderId, default);
        Program.Check(stored.CreatedById == historical.ActorId && stored.SourceRequestId == historical.RequestId, "repair actor retained");
        await using var south = Scoped(options, fixtures.South.Id);
        Program.Check(!await south.Set<RepairOrder>().AnyAsync(x => x.Id == historical.OrderId), "repair order tenant isolation");
    }

    private static AutoCare360DbContext Scoped(DbContextOptions<AutoCare360DbContext> options, Guid tenant) => new(options, new TenantScope(tenant));
    private sealed record Actor(Guid EmployeeId) : ICurrentActor;
}
