using AutoCare360.Application.Tenancy;
using AutoCare360.Domain.Service;
using AutoCare360.Domain.Estimates;
using AutoCare360.Infrastructure.Persistence;
using AutoCare360.Infrastructure.Persistence.Repositories;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Xunit;

namespace AutoCare360.Domain.Tests;

public sealed class GarageActorFoundationTests
{
    private static readonly Guid North = Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb");
    private static readonly Guid South = Guid.Parse("cccccccc-cccc-cccc-cccc-cccccccccccc");

    [Fact]
    public void ModelScopesActorsAndAuditsAndUsesTypedTenantForeignKeys()
    {
        using var db = Context(North);
        var model = db.GetService<IDesignTimeModel>().Model;
        var actor = model.FindEntityType(typeof(GarageActorRecord))!;
        Assert.Equal(new[] { "TenantId", "Id" }, actor.FindPrimaryKey()!.Properties.Select(x => x.Name));
        Assert.NotEmpty(actor.GetDeclaredQueryFilters());
        Assert.Contains(actor.GetForeignKeys(), x => x.PrincipalEntityType.ClrType == typeof(PlatformAssignmentRecord));
        Assert.Contains(actor.GetForeignKeys(), x => x.PrincipalEntityType.ClrType.Name == "UserAccount" &&
            x.Properties.Select(p => p.Name).SequenceEqual(new[] { "TenantId", "EmployeeId" }));
        Assert.Contains(actor.GetIndexes(), x => x.IsUnique && x.Properties.Select(p => p.Name)
            .SequenceEqual(new[] { "TenantId", "PlatformAssignmentId" }));
        Assert.Contains(actor.GetCheckConstraints(), x => x.Name == "CK_GarageActors_Kind" && x.Sql.Contains("[EmployeeId] = [Id]"));

        var audit = model.FindEntityType(typeof(PlatformOperationAuditRecord))!;
        Assert.NotEmpty(audit.GetDeclaredQueryFilters());
        Assert.Contains(audit.GetForeignKeys(), x => x.PrincipalEntityType.ClrType == typeof(GarageActorRecord) &&
            x.Properties.Select(p => p.Name).SequenceEqual(new[] { "TenantId", "ActorId", "ActorKind" }));
        Assert.Contains(audit.GetCheckConstraints(), x => x.Sql.Contains("[ActorKind] = 2"));
        Assert.Contains(audit.GetCheckConstraints(), x => x.Name == "CK_PlatformOperationAudit_SelectionSession" && x.Sql.Contains("[SessionId] IS NOT NULL"));
        Assert.Contains(audit.GetCheckConstraints(), x => x.Name == "CK_PlatformOperationAudit_ServiceRequest" &&
            x.Sql.Contains("[TargetId] IS NOT NULL") && x.Sql.Contains("[SessionId] IS NOT NULL"));
        Assert.Contains(audit.GetForeignKeys(), x => x.PrincipalEntityType.ClrType == typeof(PlatformSessionRecord));
        Assert.DoesNotContain(audit.GetProperties(), x => x.Name is "Issuer" or "SubjectId" or "Token" or "Email");
    }

    [Fact]
    public void ServiceRequestActorAndReplayReferencesAreTenantScoped()
    {
        using var db = Context(North);
        var model = db.GetService<IDesignTimeModel>().Model;
        foreach (var (type, actor) in new[]
                 {
                     (typeof(ServiceRequest), "CreatedById"), (typeof(ServiceRequest), "UpdatedById"),
                     (typeof(RequestHistory), "ActorId"), (typeof(CreateReplay), "ActorId")
                 })
        {
            var entity = model.FindEntityType(type)!;
            Assert.Contains(entity.GetForeignKeys(), fk => fk.PrincipalEntityType.ClrType == typeof(GarageActorRecord) &&
                fk.Properties.Select(x => x.Name).SequenceEqual(new[] { "TenantId", actor }));
        }
        Assert.Equal(new[] { "TenantId", "ActorId", "Key" },
            model.FindEntityType(typeof(CreateReplay))!.FindPrimaryKey()!.Properties.Select(x => x.Name));
    }

    [Fact]
    public void RepairOrderActorAndReplayReferencesAreTenantScoped()
    {
        using var db = Context(North);
        var model = db.GetService<IDesignTimeModel>().Model;
        foreach (var (type, actor) in new[] { (typeof(RepairOrder), "CreatedById"), (typeof(ConversionReplay), "ActorId") })
        {
            var entity = model.FindEntityType(type)!;
            Assert.Contains(entity.GetForeignKeys(), fk => fk.PrincipalEntityType.ClrType == typeof(GarageActorRecord) &&
                fk.Properties.Select(x => x.Name).SequenceEqual(new[] { "TenantId", actor }));
        }
        Assert.Equal(new[] { "TenantId", "ActorId", "Key" },
            model.FindEntityType(typeof(ConversionReplay))!.FindPrimaryKey()!.Properties.Select(x => x.Name));
    }

    [Fact]
    public void EstimateActorAndReplayReferencesAreTenantScoped()
    {
        using var db = Context(North);
        var model = db.GetService<IDesignTimeModel>().Model;
        foreach (var (type, actor) in new[]
                 {
                     (typeof(Estimate), "CreatedById"), (typeof(EstimateRevision), "CreatedById"),
                     (typeof(EstimateEvent), "ActorId"), (typeof(EstimateReplay), "ActorId")
                 })
        {
            var entity = model.FindEntityType(type)!;
            Assert.Contains(entity.GetForeignKeys(), fk => fk.PrincipalEntityType.ClrType == typeof(GarageActorRecord) &&
                fk.Properties.Select(x => x.Name).SequenceEqual(new[] { "TenantId", actor }));
        }
        Assert.Equal(new[] { "TenantId", "ActorId", "Key" },
            model.FindEntityType(typeof(EstimateReplay))!.FindPrimaryKey()!.Properties.Select(x => x.Name));
    }

    [Fact]
    public async Task CrossGarageActorAndAuditWritesFailBeforeDatabaseAccess()
    {
        await using var actorDb = Context(North);
        actorDb.Add(new GarageActorRecord { TenantId = South, Id = Guid.NewGuid(), Kind = 2, PlatformAssignmentId = Guid.NewGuid() });
        await Assert.ThrowsAsync<TenantContextUnavailableException>(() => actorDb.SaveChangesAsync());

        await using var auditDb = Context(North);
        auditDb.Add(new PlatformOperationAuditRecord { TenantId = South, Id = Guid.NewGuid(), ActorId = Guid.NewGuid(),
            CorrelationId = Guid.NewGuid(), Operation = 1, Outcome = 1, OccurredAt = DateTimeOffset.UtcNow });
        await Assert.ThrowsAsync<TenantContextUnavailableException>(() => auditDb.SaveChangesAsync());
    }

    [Fact]
    public async Task ActorAttributionAndOperationAuditCannotBeChangedOrDeleted()
    {
        await using var actorDb = Context(North);
        var actor = new GarageActorRecord { TenantId = North, Id = Guid.NewGuid(), Kind = 2, PlatformAssignmentId = Guid.NewGuid() };
        actorDb.Attach(actor); actorDb.Entry(actor).State = EntityState.Modified;
        await Assert.ThrowsAsync<InvalidOperationException>(() => actorDb.SaveChangesAsync());

        await using var auditDb = Context(North);
        var audit = new PlatformOperationAuditRecord { TenantId = North, Id = Guid.NewGuid(), ActorId = Guid.NewGuid(),
            CorrelationId = Guid.NewGuid(), Operation = 1, Outcome = 1, OccurredAt = DateTimeOffset.UtcNow };
        auditDb.Attach(audit); auditDb.Remove(audit);
        await Assert.ThrowsAsync<InvalidOperationException>(() => auditDb.SaveChangesAsync());
    }

    [Fact]
    public async Task AttributionStoreRefusesWorkWithoutProtectedTransaction()
    {
        await using var db = Context(North);
        var store = new PlatformActorAttributionStore(db, new Scope(North));
        await Assert.ThrowsAsync<InvalidOperationException>(() => store.GetOrCreateAsync(Guid.NewGuid(), default));
        await Assert.ThrowsAsync<InvalidOperationException>(() => store.RecordAsync(Guid.NewGuid(), Guid.NewGuid(), 1, true, TimeProvider.System, default));
    }

    private static AutoCare360DbContext Context(Guid tenant) => new(new DbContextOptionsBuilder<AutoCare360DbContext>()
        .UseSqlServer("Server=localhost;Database=NeverConnect;Integrated Security=true;Encrypt=true").Options, new Scope(tenant));
    private sealed record Scope(Guid TenantId) : ICurrentTenant;
}
