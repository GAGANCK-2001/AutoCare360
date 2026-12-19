using AutoCare360.Application.Claims;
using AutoCare360.Application.ServiceRequests;
using AutoCare360.Application.Tenancy;
using AutoCare360.Domain.Claims;
using AutoCare360.Domain.Users;
using AutoCare360.Infrastructure.Persistence;
using AutoCare360.Infrastructure.Persistence.Repositories;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace AutoCare360.Domain.Tests;

public sealed class ClaimsRegressionTests
{
    private static readonly DateTime Now = new(2026, 12, 19, 12, 0, 0, DateTimeKind.Utc);
    private static InsuranceClaim Draft() => new(Guid.NewGuid(), Guid.NewGuid(), 42, "Synthetic", DateOnly.FromDateTime(Now), "INS", Now);

    [Theory]
    [InlineData("claims.read", false, true, true)]
    [InlineData("claims.create", false, true, true)]
    [InlineData("claims.amend", false, true, true)]
    [InlineData("claims.review", false, true, false)]
    [InlineData("claims.decide", false, true, true)]
    [InlineData("claims.close", false, true, false)]
    [InlineData("claims.reopen", false, false, false)]
    public void ClaimsGrantsAreExplicit(string permission, bool admin, bool manager, bool officer)
    {
        Assert.Equal(admin, RoleCatalog.Grants(RoleCatalog.Administrator, permission));
        Assert.Equal(manager, RoleCatalog.Grants(RoleCatalog.WorkshopManager, permission));
        Assert.Equal(officer, RoleCatalog.Grants("claims-officer", permission));
        Assert.False(RoleCatalog.Grants(RoleCatalog.ServiceAdvisor, permission));
        Assert.False(RoleCatalog.Grants("unknown", permission));
    }

    [Fact]
    public void ReplacementRequiresNewReviewAndClosedClaimsAreTerminal()
    {
        var c = Draft(); var submitter = Guid.NewGuid(); var reviewer = Guid.NewGuid();
        c.Submit(submitter, false, Now);
        Assert.Throws<ClaimConflictException>(() => c.Review(submitter, Now));
        c.Review(reviewer, Now); c.Decide(ClaimOutcome.Approved, null, Now);
        c.Submit(submitter, true, Now.AddMinutes(1));
        Assert.Equal(2, c.CurrentSequence); Assert.Null(c.ReviewedById);
        Assert.Throws<ClaimConflictException>(() => c.Decide(ClaimOutcome.Approved, null, Now));
        c.Review(reviewer, Now); c.Decide(ClaimOutcome.Rejected, "Synthetic reason", Now);
        c.Close("Complete", Now);
        Assert.Throws<ClaimConflictException>(() => c.Submit(submitter, true, Now));
        Assert.Throws<ClaimConflictException>(() => c.Close("Again", Now));
    }

    [Theory]
    [InlineData("https://example.test/file")]
    [InlineData("C:\\secret")]
    [InlineData("../file")]
    [InlineData(".")]
    [InlineData("..")]
    [InlineData(" ")]
    [InlineData("arbitrary text")]
    public void EvidenceMustBeControlled(string value) =>
        Assert.Throws<ClaimValidationException>(() => ClaimRules.Reference(value, "reference"));

    [Fact]
    public void ConsentRequiresExactRevisionRecipientAndFreshUtcTime()
    {
        var revision = Guid.NewGuid();
        var consent = new DisclosureConsent("INS", "Estimate", revision, "Phone", Now, "REF-1");
        consent.Validate(revision, "INS", Now.AddMinutes(-1), Now);
        Assert.Throws<ClaimValidationException>(() => consent.Validate(Guid.NewGuid(), "INS", Now, Now));
        Assert.Throws<ClaimValidationException>(() => consent.Validate(revision, "OTHER", Now, Now));
        Assert.Throws<ClaimValidationException>(() => consent.Validate(revision, "INS", Now.AddSeconds(1), Now.AddSeconds(2)));
        Assert.Throws<ClaimValidationException>(() => (consent with { VerifiedAtUtc = DateTime.SpecifyKind(Now, DateTimeKind.Unspecified) }).Validate(revision, "INS", Now, Now));
    }

    [Fact]
    public void InvalidDecisionAndClosureLeaveStateUnchanged()
    {
        var c = Draft(); c.Submit(Guid.NewGuid(), false, Now); c.Review(Guid.NewGuid(), Now);
        Assert.Throws<ClaimValidationException>(() => c.Decide(ClaimOutcome.Rejected, " ", Now));
        Assert.Equal(InsuranceClaimStatus.UnderReview, c.Status);
        c.Decide(ClaimOutcome.Rejected, "Reason", Now);
        Assert.Throws<ClaimValidationException>(() => c.Close(null, Now));
        Assert.Equal(InsuranceClaimStatus.Rejected, c.Status);
    }

    [Fact]
    public async Task MissingClaimAndMissingApprovedRevisionHaveSameFailure()
    {
        var store = new EmptyStore(); var service = new ClaimService(store, new Actor());
        await Assert.ThrowsAsync<ClaimNotFoundException>(() => service.GetAsync(Guid.NewGuid(), default));
        await Assert.ThrowsAsync<ClaimNotFoundException>(() => service.ApprovedRevisionAsync(Guid.NewGuid(), default));
        await Assert.ThrowsAsync<ClaimValidationException>(async () => await service.ListAsync(0, 10, default));
        await Assert.ThrowsAsync<ClaimValidationException>(async () => await service.EligibleAsync(1, 101, default));
    }

    [Fact]
    public void PersistenceRestrictsParentsAndUsesTenantUniqueKeysWithoutConnecting()
    {
        var options = new DbContextOptionsBuilder<AutoCare360DbContext>().UseSqlServer().Options;
        using var db = new AutoCare360DbContext(options);
        var claim = db.Model.FindEntityType(typeof(InsuranceClaim))!;
        Assert.True(claim.FindProperty(nameof(InsuranceClaim.RowVersion))!.IsConcurrencyToken);
        Assert.Contains(claim.GetIndexes(), x => x.IsUnique && x.Properties.Select(p => p.Name).SequenceEqual(["TenantId", "RepairOrderId"]));
        Assert.Contains(claim.GetIndexes(), x => x.IsUnique && x.Properties.Select(p => p.Name).SequenceEqual(["TenantId", "Number"]));
        Assert.All(claim.GetForeignKeys(), fk => Assert.Equal(DeleteBehavior.Restrict, fk.DeleteBehavior));
        var submission = db.Model.FindEntityType(typeof(ClaimSubmission))!;
        Assert.All(submission.GetForeignKeys(), fk => Assert.Equal(DeleteBehavior.Restrict, fk.DeleteBehavior));
        Assert.Contains(submission.GetForeignKeys(), fk => fk.PrincipalEntityType.ClrType == typeof(AutoCare360.Domain.Estimates.EstimateRevision) &&
            fk.Properties.Select(p => p.Name).SequenceEqual(["TenantId", "EstimateId", "RevisionId"]));
    }

    private sealed class Actor : ICurrentActor { public Guid EmployeeId => Guid.NewGuid(); }
    private sealed class EmptyStore : IClaimRepository
    {
        public Task<ClaimDto?> GetAsync(Guid id, CancellationToken ct) => Task.FromResult<ClaimDto?>(null);
        public Task<EligibleClaimOrder?> ApprovedRevisionAsync(Guid id, CancellationToken ct) => Task.FromResult<EligibleClaimOrder?>(null);
        public Task<ClaimDto> ExecuteAsync(ClaimCommand c, Guid actor, CancellationToken ct) => throw new InvalidOperationException();
        public Task<ClaimPage> ListAsync(int page, int size, CancellationToken ct) => throw new InvalidOperationException();
        public Task<IReadOnlyList<EligibleClaimOrder>> EligibleAsync(int page, int size, CancellationToken ct) => throw new InvalidOperationException();
    }
}
