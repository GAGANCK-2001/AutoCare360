using AutoCare360.Application.WorkExecution;
using AutoCare360.Application.ServiceRequests;
using AutoCare360.Domain.WorkExecution;
using AutoCare360.Domain.Users;
using AutoCare360.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace AutoCare360.Domain.Tests;

public sealed class WorkExecutionRegressionTests
{
    private static AutoCare360.Domain.WorkExecution.WorkExecution New() => new(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());

    [Theory]
    [InlineData("resume")]
    [InlineData("close")]
    [InlineData("request-completion")]
    [InlineData("inspection-approved")]
    [InlineData("inspection-rejected")]
    public void ReadyRejectsOutOfSequenceTransitions(string action)
    {
        var w = New();
        Assert.Throws<WorkConflictException>(() => w.Transition(action));
        Assert.Equal(ExecutionState.Ready, w.State);
        Assert.Equal(0, w.ChangeNumber);
    }

    [Fact]
    public void ReassignmentAndRevocationPreserveStateAndAdvanceVersion()
    {
        var w = New(); var first = Guid.NewGuid(); var second = Guid.NewGuid();
        w.Assign(first); w.Authorize(Guid.NewGuid()); w.Transition("start");
        Assert.Throws<WorkConflictException>(() => w.Assign(second));
        w.Transition("pause"); var version = w.ChangeNumber;
        w.Assign(second); w.Revoke();
        Assert.Equal(second, w.TechnicianId); Assert.Null(w.AuthorizationId);
        Assert.Equal(version + 2, w.ChangeNumber);
        Assert.Throws<WorkConflictException>(() => w.Transition("resume"));
        Assert.Throws<WorkConflictException>(() => w.Assign(second));
    }

    [Fact]
    public void InspectionRejectionAllowsWorkButClosureIsTerminal()
    {
        var w = New(); w.Assign(Guid.NewGuid()); w.Authorize(Guid.NewGuid());
        w.Transition("start"); w.Record(); w.Transition("request-completion");
        Assert.Throws<WorkConflictException>(w.Record);
        w.Transition("inspection-rejected"); w.Record();
        w.Transition("request-completion"); w.Transition("inspection-approved"); w.Transition("close");
        Assert.Throws<WorkConflictException>(w.Record);
        Assert.Throws<WorkConflictException>(() => w.Transition("cancel"));
    }

    [Theory]
    [InlineData("technician", "work-execution.record", true)]
    [InlineData("technician", "work-execution.assign", false)]
    [InlineData("technician", "work-execution.inspect", false)]
    [InlineData("workshop-manager", "work-execution.inspect", true)]
    [InlineData("workshop-manager", "work-execution.progress", true)]
    [InlineData("administrator", "work-execution.authorize", false)]
    [InlineData("inventory-manager", "work-execution.issue", false)]
    public void WorkGrantsAreExplicit(string role, string permission, bool expected) =>
        Assert.Equal(expected, RoleCatalog.Grants(role, permission));

    [Fact]
    public void AuthorizationKeepsExactRevisionAndServerActor()
    {
        var revision = Guid.NewGuid(); var actor = Guid.NewGuid();
        var now = DateTime.UtcNow; var verified = now.AddMinutes(-1);
        var a = new WorkAuthorization(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), revision, actor, "REF-1", "Phone", verified, now);
        Assert.Equal(revision, a.RevisionId); Assert.Equal(actor, a.ActorId);
        Assert.Equal(verified, a.VerifiedAtUtc); Assert.Equal(now, a.RecordedAtUtc);
        Assert.False(typeof(WorkAuthorization).GetProperty(nameof(a.RevisionId))!.SetMethod!.IsPublic);
    }

    [Theory]
    [InlineData("issue", 0)]
    [InlineData("return", -1)]
    [InlineData("release", 1000000001)]
    public async Task InvalidStockCommandsNeverReachRepository(string action, int quantity)
    {
        var repo = new Spy(); var service = new WorkService(repo, new Actor());
        await Assert.ThrowsAsync<WorkValidationException>(() => service.ExecuteAsync(
            new(action, Guid.NewGuid(), "AAAAAAAAAAA=", new string('a', 16), Quantity: quantity), default));
        Assert.Equal(0, repo.Writes);
    }

    [Fact]
    public async Task CommandsRequireVersionKeyAndExactRevision()
    {
        var repo = new Spy(); var service = new WorkService(repo, new Actor());
        var c = new WorkCommand("authorize", Guid.NewGuid(), "AAAAAAAAAAA=", new string('a', 16));
        await Assert.ThrowsAsync<WorkValidationException>(() => service.ExecuteAsync(c, default));
        await Assert.ThrowsAsync<WorkValidationException>(() => service.ExecuteAsync(c with { RevisionId = Guid.NewGuid(), Version = "AA==" }, default));
        await Assert.ThrowsAsync<WorkValidationException>(() => service.ExecuteAsync(c with { RevisionId = Guid.NewGuid(), Key = "short" }, default));
        Assert.Equal(0, repo.Writes);
        await service.ExecuteAsync(c with { RevisionId = Guid.NewGuid() }, default);
        Assert.Equal(1, repo.Writes);
    }

    [Fact]
    public async Task ReadPassesActorScopeAndCancellationAndHidesMissingHistory()
    {
        var actor = new Actor(); var repo = new Spy(); var service = new WorkService(repo, actor);
        using var cancel = new CancellationTokenSource();
        var id = Guid.NewGuid();
        await Assert.ThrowsAsync<WorkNotFoundException>(() => service.AuthorizationHistoryAsync(id, false, cancel.Token));
        Assert.Equal((id, actor.EmployeeId, false, cancel.Token), repo.ReadScope);
        await service.TechniciansAsync("  Alex  ", 2, 10, cancel.Token);
        Assert.Equal(("Alex", 2, 10, cancel.Token), repo.Lookup);
        await Assert.ThrowsAsync<WorkValidationException>(() => service.ListAsync(0, 10, false, default));
    }

    [Fact]
    public void ModelRestrictsAuthorizationAndStockHistoryRelationships()
    {
        var options = new DbContextOptionsBuilder<AutoCare360DbContext>().UseSqlServer().Options;
        using var db = new AutoCare360DbContext(options);
        foreach (var type in new[] { typeof(WorkAuthorization), typeof(WorkAssignment), typeof(WorkRecord), typeof(WorkStockEntry) })
        {
            var e = db.Model.FindEntityType(type)!;
            Assert.All(e.GetForeignKeys(), fk => Assert.Equal(DeleteBehavior.Restrict, fk.DeleteBehavior));
            Assert.Contains(e.GetForeignKeys(), fk => fk.Properties.Any(p => p.Name == "TenantId"));
        }
        var auth = db.Model.FindEntityType(typeof(WorkAuthorization))!;
        Assert.Contains(auth.GetForeignKeys(), fk => fk.Properties.Select(p => p.Name).SequenceEqual(new[] { "TenantId", "EstimateId", "RevisionId" }));
    }

    [Fact]
    public void TaskCompletionIsOneTimeAndBoundToAuthorization()
    {
        var authorization = Guid.NewGuid(); var part = Guid.NewGuid();
        var task = new WorkTask(Guid.NewGuid(), Guid.NewGuid(), authorization, "Synthetic part task",
            Guid.NewGuid(), DateTime.UtcNow, 2, part);
        Assert.Equal(authorization, task.AuthorizationId); Assert.Equal(part, task.PartId);
        Assert.Equal(2, task.EstimateLineIndex);
        task.Complete(); Assert.True(task.Completed);
        Assert.Throws<WorkConflictException>(task.Complete);
    }

    [Fact]
    public void StockEntriesRetainIssueLinkAndRejectInvalidQuantity()
    {
        var tenant = Guid.NewGuid(); var execution = Guid.NewGuid(); var auth = Guid.NewGuid();
        var reservation = Guid.NewGuid(); var issue = Guid.NewGuid(); var actor = Guid.NewGuid();
        var entry = new WorkStockEntry(tenant, execution, auth, reservation, Guid.NewGuid(), actor,
            "return", 1.2345m, DateTime.UtcNow, issue);
        Assert.Equal(issue, entry.IssueId); Assert.Equal(auth, entry.AuthorizationId);
        Assert.Equal(reservation, entry.ReservationId); Assert.Equal(1.2345m, entry.Quantity);
        Assert.Throws<WorkValidationException>(() => new WorkStockEntry(tenant, execution, auth, reservation,
            Guid.NewGuid(), actor, "issue", 0.00001m, DateTime.UtcNow));
        Assert.False(typeof(WorkStockEntry).GetProperty(nameof(WorkStockEntry.Quantity))!.SetMethod!.IsPublic);
    }

    [Fact]
    public void AuthorizationHistoryAndPostedStockCannotBeDeleted()
    {
        var options = new DbContextOptionsBuilder<AutoCare360DbContext>().UseSqlServer().Options;
        using var db = new AutoCare360DbContext(options);
        var entry = new WorkStockEntry(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(),
            Guid.NewGuid(), Guid.NewGuid(), "issue", 1, DateTime.UtcNow);
        db.Attach(entry); db.Remove(entry);
        Assert.Throws<InvalidOperationException>(() => db.SaveChanges());
    }
    private sealed class Actor : ICurrentActor { public Guid EmployeeId { get; } = Guid.NewGuid(); }
    private sealed class Spy : IWorkRepository
    {
        public int Writes;
        public (Guid, Guid, bool, CancellationToken) ReadScope;
        public (string?, int, int, CancellationToken) Lookup;
        public Task<TechnicianPage> TechniciansAsync(string? search, int page, int size, CancellationToken ct)
        { Lookup = (search, page, size, ct); return Task.FromResult(new TechnicianPage([], page, size, 0)); }
        public Task<IReadOnlyList<WorkAuthorizationHistory>?> AuthorizationHistoryAsync(Guid id, Guid actor, bool manager, CancellationToken ct)
        { ReadScope = (id, actor, manager, ct); return Task.FromResult<IReadOnlyList<WorkAuthorizationHistory>?>(null); }
        public Task<WorkDetail> ExecuteAsync(WorkCommand c, Guid actor, CancellationToken ct)
        { Writes++; return Task.FromResult<WorkDetail>(null!); }
        public Task<WorkDetail?> GetAsync(Guid id, Guid actor, bool manager, CancellationToken ct) => throw new NotSupportedException();
        public Task<WorkPage> ListAsync(int page, int size, Guid actor, bool manager, CancellationToken ct) => throw new NotSupportedException();
    }
}
