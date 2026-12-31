using AutoCare360.Application.ServiceRequests;
using AutoCare360.Domain.Service;
using AutoCare360.Domain.Users;
using AutoCare360.Domain.Vehicles;
using AutoCare360.Infrastructure.Persistence;
using AutoCare360.Infrastructure.Persistence.Repositories;
using Microsoft.EntityFrameworkCore;

namespace AutoCare360.PlatformDemoValidation;

// This fixture tests existing employee behavior across the FK migration. It
// does not authorize or test a platform operation.
internal static class ServiceRequestMigrationChecks
{
    private const string ReplayKey = "synthetic-employee-replay-key";
    internal sealed record Fixture(CreateServiceRequest Request, Guid Id, Guid ActorId);

    internal static async Task<Fixture> BeforeMigrationAsync(DbContextOptions<AutoCare360DbContext> options,
        SyntheticFixtures fixtures, UserAccount employee)
    {
        await using var db = Scoped(options, fixtures.North.Id);
        var vehicle = new Vehicle(fixtures.North.Id, fixtures.NorthCustomer.Id, "SYNTH-001", "Synthetic", "Vehicle", 2020);
        db.Vehicles.Add(vehicle);
        await db.SaveChangesAsync();
        var request = new CreateServiceRequest(fixtures.NorthCustomer.Id, vehicle.Id,
            new IntakeDetails(RequestType.Diagnostic, RequestSource.WalkIn, RequestPriority.Normal,
                "Synthetic concern", [], null, null, null));
        var service = new ServiceRequestService(new ServiceRequestRepository(db, new TenantScope(fixtures.North.Id), TimeProvider.System), new Actor(employee.Id));
        await using var transaction = await db.Database.BeginTransactionAsync();
        var result = await service.CreateAsync(request, ReplayKey, default);
        await transaction.CommitAsync();
        Program.Check(result.CreatedById == employee.Id && result.UpdatedById == employee.Id && result.History.Single().ActorId == employee.Id,
            "historical employee service request actor");
        return new(request, result.Id, employee.Id);
    }

    internal static async Task AfterMigrationAsync(DbContextOptions<AutoCare360DbContext> options,
        SyntheticFixtures fixtures, Fixture fixture)
    {
        await using var db = Scoped(options, fixtures.North.Id);
        var service = new ServiceRequestService(new ServiceRequestRepository(db, new TenantScope(fixtures.North.Id), TimeProvider.System), new Actor(fixture.ActorId));
        await using (var transaction = await db.Database.BeginTransactionAsync())
        {
            var replayed = await service.CreateAsync(fixture.Request, ReplayKey, default);
            Program.Check(replayed.Id == fixture.Id && replayed.CreatedById == fixture.ActorId && replayed.History.Single().ActorId == fixture.ActorId,
                "historical employee replay and attribution preserved");
            await transaction.CommitAsync();
        }
        var current = await service.GetAsync(fixture.Id, default);
        await using (var transaction = await db.Database.BeginTransactionAsync())
        {
            var updated = await service.UpdateAsync(fixture.Id, current.Version, fixture.Request.Details with { Notes = "Synthetic update" }, default);
            Program.Check(updated.UpdatedById == fixture.ActorId && updated.History.Count == 2 && updated.History.All(x => x.ActorId == fixture.ActorId),
                "employee service request update after migration");
            await transaction.CommitAsync();
        }
        await using var other = Scoped(options, fixtures.South.Id);
        Program.Check(!await other.ServiceRequests.AnyAsync(x => x.Id == fixture.Id), "historical request remains tenant scoped");
    }

    private static AutoCare360DbContext Scoped(DbContextOptions<AutoCare360DbContext> options, Guid tenant) => new(options, new TenantScope(tenant));
    private sealed record Actor(Guid EmployeeId) : ICurrentActor;
}
