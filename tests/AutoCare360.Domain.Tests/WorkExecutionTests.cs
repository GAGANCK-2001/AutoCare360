using AutoCare360.Application.WorkExecution;
using AutoCare360.Domain.WorkExecution;
using AutoCare360.Domain.Users;
using AutoCare360.Domain.Inventory;
using AutoCare360.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace AutoCare360.Domain.Tests;

public sealed class WorkExecutionTests
{
    private static AutoCare360.Domain.WorkExecution.WorkExecution New() => new(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());

    [Fact]
    public void StartRequiresAssignmentAndExplicitAuthorization()
    {
        var w = New();
        Assert.Throws<WorkConflictException>(() => w.Transition("start"));
        w.Assign(Guid.NewGuid());
        Assert.Throws<WorkConflictException>(() => w.Transition("start"));
        w.Authorize(Guid.NewGuid()); w.Transition("start");
        Assert.Equal(ExecutionState.InProgress, w.State);
        Assert.Throws<WorkConflictException>(() => w.Assign(Guid.NewGuid()));
        Assert.Throws<WorkConflictException>(() => w.Authorize(Guid.NewGuid()));
    }

    [Fact]
    public void RevocationBlocksResumeUntilFreshAuthorization()
    {
        var w = New(); w.Assign(Guid.NewGuid()); w.Authorize(Guid.NewGuid()); w.Transition("start");
        w.Transition("pause"); w.Revoke();
        Assert.Null(w.AuthorizationId);
        Assert.Throws<WorkConflictException>(() => w.Transition("resume"));
        var next = Guid.NewGuid(); w.Authorize(next); w.Transition("resume");
        Assert.Equal(next, w.AuthorizationId);
    }

    [Fact]
    public void InspectionAndClosureHaveDistinctTransitions()
    {
        var w = New(); w.Assign(Guid.NewGuid()); w.Authorize(Guid.NewGuid()); w.Transition("start");
        Assert.Throws<WorkConflictException>(() => w.Transition("close"));
        w.Transition("request-completion"); w.Transition("inspection-rejected");
        Assert.Equal(ExecutionState.InProgress, w.State);
        w.Transition("request-completion"); w.Transition("inspection-approved"); w.Transition("close");
        Assert.Equal(ExecutionState.Closed, w.State);
        Assert.Throws<WorkConflictException>(() => w.Transition("resume"));
    }

    [Theory]
    [InlineData("https://example.test/file", "Phone")]
    [InlineData("../file", "Phone")]
    [InlineData("abc", "Unknown")]
    [InlineData("", "Written")]
    public void RejectsUncontrolledEvidence(string reference, string method) =>
        Assert.Throws<WorkValidationException>(() => WorkRules.Evidence(reference, method, DateTime.UtcNow, DateTime.UtcNow));

    [Fact]
    public void EvidenceRequiresPastUtcAndQuantityIsBounded()
    {
        var now = DateTime.UtcNow;
        WorkRules.Evidence("REF-12", "Phone", now, now);
        Assert.Throws<WorkValidationException>(() => WorkRules.Evidence("REF-12", "Phone", now.AddSeconds(1), now));
        Assert.Throws<WorkValidationException>(() => WorkRules.Evidence("REF-12", "Phone", DateTime.SpecifyKind(now, DateTimeKind.Unspecified), now));
        Assert.Throws<WorkValidationException>(() => WorkRules.Quantity(0));
        Assert.Throws<WorkValidationException>(() => WorkRules.Quantity(0.00001m));
        Assert.Equal(1.2345m, WorkRules.Quantity(1.2345m));
    }

    [Theory]
    [InlineData("technician", "work-execution.progress", true)]
    [InlineData("technician", "work-execution.inspect", false)]
    [InlineData("technician", "work-execution.issue", false)]
    [InlineData("workshop-manager", "work-execution.issue", true)]
    [InlineData("administrator", "work-execution.read", false)]
    [InlineData("claims-officer", "work-execution.authorize", false)]
    public void PermissionsAreExplicit(string role, string permission, bool expected) =>
        Assert.Equal(expected, RoleCatalog.Grants(role, permission));

    [Fact]
    public void PostedHistoryCannotBeChangedOrDeleted()
    {
        var options = new DbContextOptionsBuilder<AutoCare360DbContext>().UseSqlServer().Options;
        using var db = new AutoCare360DbContext(options);
        var record = new WorkRecord(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "note", "Synthetic", DateTime.UtcNow);
        db.Attach(record); db.Remove(record);
        Assert.Throws<InvalidOperationException>(() => db.SaveChanges());
    }

    [Fact]
    public void ModelRestrictsParentDeletionAndEnforcesUniqueExecution()
    {
        var options = new DbContextOptionsBuilder<AutoCare360DbContext>().UseSqlServer().Options;
        using var db = new AutoCare360DbContext(options);
        var entity = db.Model.FindEntityType(typeof(AutoCare360.Domain.WorkExecution.WorkExecution))!;
        Assert.Contains(entity.GetIndexes(), i => i.IsUnique && i.Properties.Select(p => p.Name).SequenceEqual(new[] { "TenantId", "OrderId" }));
        Assert.All(entity.GetForeignKeys(), fk => Assert.Equal(DeleteBehavior.Restrict, fk.DeleteBehavior));
        Assert.Contains(entity.GetForeignKeys(), fk => fk.PrincipalEntityType.ClrType == typeof(WorkAuthorization));
    }

    [Fact]
    public async Task ServiceRejectsInvalidCommandsBeforeRepositoryAccess()
    {
        var service = new WorkService(new NeverRepository(), new Actor());
        await Assert.ThrowsAsync<WorkValidationException>(async () => await service.ExecuteAsync(
            new("start", Guid.NewGuid(), "bad", Guid.NewGuid().ToString("N")), default));
        await Assert.ThrowsAsync<WorkValidationException>(async () => await service.ExecuteAsync(
            new("pause", Guid.NewGuid(), "AAAAAAAAAAA=", Guid.NewGuid().ToString("N"), Reason: " "), default));
    }

    [Theory]
    [InlineData("technician", "work-execution.assign", false)]
    [InlineData("workshop-manager", "work-execution.assign", true)]
    [InlineData("technician", "work-execution.read", true)]
    [InlineData("administrator", "work-execution.read", false)]
    public void LookupAndHistoryRequireExplicitGrants(string role, string permission, bool expected) =>
        Assert.Equal(expected, RoleCatalog.Grants(role, permission));

    [Fact]
    public async Task LookupRejectsInvalidBoundsAndHiddenHistoryIsNotFound()
    {
        var service = new WorkService(new HiddenRepository(), new Actor());
        await Assert.ThrowsAsync<WorkValidationException>(() => service.TechniciansAsync("", 0, 10, default));
        await Assert.ThrowsAsync<WorkValidationException>(() => service.TechniciansAsync("", 1, 101, default));
        await Assert.ThrowsAsync<WorkValidationException>(() => service.TechniciansAsync(new string('x', 101), 1, 10, default));
        var empty = await service.TechniciansAsync("  nobody  ", 1, 10, default);
        Assert.Empty(empty.Items);
        await Assert.ThrowsAsync<WorkNotFoundException>(() => service.AuthorizationHistoryAsync(Guid.NewGuid(), false, default));
    }
    private sealed class HiddenRepository : IWorkRepository
    {
        public Task<TechnicianPage> TechniciansAsync(string? search, int page, int size, CancellationToken ct)
        {
            Assert.Equal("nobody", search);
            return Task.FromResult(new TechnicianPage([], page, size, 0));
        }
        public Task<IReadOnlyList<WorkAuthorizationHistory>?> AuthorizationHistoryAsync(Guid id, Guid actor, bool manager, CancellationToken ct)
        {
            Assert.False(manager);
            return Task.FromResult<IReadOnlyList<WorkAuthorizationHistory>?>(null);
        }
        public Task<WorkDetail> ExecuteAsync(WorkCommand c, Guid actor, CancellationToken ct) => throw new NotSupportedException();
        public Task<WorkDetail?> GetAsync(Guid id, Guid actor, bool manager, CancellationToken ct) => throw new NotSupportedException();
        public Task<WorkPage> ListAsync(int page, int size, Guid actor, bool manager, CancellationToken ct) => throw new NotSupportedException();
    }
    private sealed class Actor : AutoCare360.Application.ServiceRequests.ICurrentActor
    {
        public Guid EmployeeId => Guid.NewGuid();
    }
    private sealed class NeverRepository : IWorkRepository
    {
        public Task<TechnicianPage> TechniciansAsync(string? search, int page, int size, CancellationToken ct) => throw new InvalidOperationException();
        public Task<IReadOnlyList<WorkAuthorizationHistory>?> AuthorizationHistoryAsync(Guid id, Guid actor, bool manager, CancellationToken ct) => throw new InvalidOperationException();
        public Task<WorkDetail> ExecuteAsync(WorkCommand c, Guid actor, CancellationToken ct) => throw new InvalidOperationException();
        public Task<WorkDetail?> GetAsync(Guid id, Guid actor, bool manager, CancellationToken ct) => throw new InvalidOperationException();
        public Task<WorkPage> ListAsync(int page, int size, Guid actor, bool manager, CancellationToken ct) => throw new InvalidOperationException();
    }
}
