using AutoCare360.Application.Estimates;
using AutoCare360.Application.ServiceRequests;
using AutoCare360.Domain.Estimates;
using AutoCare360.Infrastructure.Persistence;
using AutoCare360.Infrastructure.Persistence.Repositories;
using Microsoft.EntityFrameworkCore;

namespace AutoCare360.PlatformDemoValidation;

// Staged employee compatibility; it does not enable a platform estimate path.
internal static class EstimateMigrationChecks
{
    private const string ReplayKey = "synthetic-employee-estimate-key";
    internal sealed record Fixture(Guid Id, Guid OrderId, Guid ActorId, Guid RevisionId);
    private static EstimateDraft Draft => new([new EstimateLineInput(EstimateLineType.Labor, "Synthetic labor", 1, 100, 0)]);

    internal static async Task<Fixture> BeforeMigrationAsync(DbContextOptions<AutoCare360DbContext> options,
        SyntheticFixtures fixtures, RepairOrderMigrationChecks.Fixture repair)
    {
        await using var db = Scoped(options, fixtures.North.Id);
        var service = Service(db, fixtures.North.Id, repair.ActorId);
        await using var transaction = await db.Database.BeginTransactionAsync();
        var result = await service.ExecuteAsync(new EstimateCommand("create", repair.OrderId, null, Draft, Key: ReplayKey), default);
        await transaction.CommitAsync();
        Program.Check(result.RepairOrderId == repair.OrderId && result.History.Single().ActorId == repair.ActorId,
            "historical employee estimate actor");
        return new(result.Id, repair.OrderId, repair.ActorId, result.CurrentRevision.Id);
    }

    internal static async Task AfterMigrationAsync(DbContextOptions<AutoCare360DbContext> options,
        SyntheticFixtures fixtures, Fixture historical)
    {
        await using var db = Scoped(options, fixtures.North.Id);
        var service = Service(db, fixtures.North.Id, historical.ActorId);
        await using (var transaction = await db.Database.BeginTransactionAsync())
        {
            var replay = await service.ExecuteAsync(new EstimateCommand("create", historical.OrderId, null, Draft, Key: ReplayKey), default);
            Program.Check(replay.Id == historical.Id && replay.CurrentRevision.Id == historical.RevisionId &&
                replay.History.Single().ActorId == historical.ActorId, "historical estimate replay preserved");
            await transaction.CommitAsync();
        }
        var current = await service.GetAsync(historical.Id, default);
        await using (var transaction = await db.Database.BeginTransactionAsync())
        {
            var submitted = await service.ExecuteAsync(new EstimateCommand("submit", historical.Id, current.Version, null), default);
            Program.Check(submitted.Status == EstimateStatus.Submitted && submitted.History.Count == 2 &&
                submitted.History.All(x => x.ActorId == historical.ActorId), "employee estimate submission after migration");
            await transaction.CommitAsync();
        }
        await using var south = Scoped(options, fixtures.South.Id);
        Program.Check(!await south.Set<Estimate>().AnyAsync(x => x.Id == historical.Id), "estimate tenant isolation");
    }

    private static EstimateService Service(AutoCare360DbContext db, Guid tenant, Guid actor) =>
        new(new EstimateRepository(db, new TenantScope(tenant), TimeProvider.System, new Pricing()), new Actor(actor));
    private static AutoCare360DbContext Scoped(DbContextOptions<AutoCare360DbContext> options, Guid tenant) => new(options, new TenantScope(tenant));
    private sealed record Actor(Guid EmployeeId) : ICurrentActor;
    private sealed class Pricing : IEstimatePricingPolicies
    {
        public PricingPolicy Get(Guid tenant) => new("USD", 2, 0.08m, 0.2m, "synthetic");
    }
}
