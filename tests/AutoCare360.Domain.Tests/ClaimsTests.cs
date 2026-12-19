using AutoCare360.Domain.Claims;
using AutoCare360.Domain.Users;
using AutoCare360.Application.Claims;
using AutoCare360.Application.ServiceRequests;
using Xunit;

namespace AutoCare360.Domain.Tests;

public sealed class ClaimsTests
{
    private static readonly DateTime Now = new(2026, 12, 19, 12, 0, 0, DateTimeKind.Utc);
    private static InsuranceClaim Draft() => new(Guid.NewGuid(), Guid.NewGuid(), 1, "Synthetic incident",
        DateOnly.FromDateTime(Now), "SYNTH-INS", Now);

    [Fact] public void LifecycleRequiresIndependentReviewAndPreservesTerminalClosure()
    {
        var c = Draft(); var submitter = Guid.NewGuid(); var manager = Guid.NewGuid();
        Assert.Equal("CL-00000001", c.ClaimNumber);
        Assert.Throws<ClaimConflictException>(() => c.Decide(ClaimOutcome.Approved, null, Now));
        c.Submit(submitter, false, Now);
        Assert.Throws<ClaimConflictException>(() => c.Review(submitter, Now));
        Assert.Equal(InsuranceClaimStatus.Submitted, c.Status);
        c.Review(manager, Now);
        Assert.Throws<ClaimValidationException>(() => c.Decide(ClaimOutcome.Rejected, " ", Now));
        c.Decide(ClaimOutcome.Rejected, "Synthetic reason", Now);
        c.Submit(submitter, true, Now);
        Assert.Equal(2, c.CurrentSequence); Assert.Null(c.ReviewedById);
        c.Review(manager, Now); c.Decide(ClaimOutcome.Approved, null, Now);
        Assert.Throws<ClaimValidationException>(() => c.Close(null, Now));
        c.Close("Complete", Now);
        Assert.Throws<ClaimConflictException>(() => c.Submit(submitter, true, Now));
        Assert.Throws<ClaimConflictException>(() => c.Edit("Changed", DateOnly.FromDateTime(Now), "INS", Now));
    }

    [Theory]
    [InlineData("https://example.test/a")]
    [InlineData("C:\\file")]
    [InlineData("../file")]
    [InlineData("..")]
    [InlineData("some text")]
    [InlineData("")]
    public void RejectsUncontrolledEvidence(string reference) =>
        Assert.Throws<ClaimValidationException>(() => ClaimRules.Reference(reference, "evidence"));

    [Fact] public void ConsentBindsRecipientRevisionAndVerifiedUtcWindow()
    {
        var revision = Guid.NewGuid();
        var consent = new DisclosureConsent("INS-1", "Estimate", revision, "Phone", Now, "REF_1");
        consent.Validate(revision, "INS-1", Now.AddDays(-1), Now);
        Assert.Throws<ClaimValidationException>(() => consent.Validate(Guid.NewGuid(), "INS-1", Now.AddDays(-1), Now));
        Assert.Throws<ClaimValidationException>(() => consent.Validate(revision, "INS-2", Now.AddDays(-1), Now));
        Assert.Throws<ClaimValidationException>(() => (consent with { VerifiedAtUtc = Now.AddMinutes(1) }).Validate(revision, "INS-1", Now, Now));
        Assert.Throws<ClaimValidationException>(() => (consent with { VerifiedAtUtc = DateTime.SpecifyKind(Now, DateTimeKind.Unspecified) }).Validate(revision, "INS-1", Now, Now));
    }

    [Theory]
    [InlineData(RoleCatalog.WorkshopManager, "claims.review", true)]
    [InlineData("claims-officer", "claims.review", false)]
    [InlineData("claims-officer", "claims.decide", true)]
    [InlineData("claims-officer", "claims.close", false)]
    [InlineData(RoleCatalog.Administrator, "claims.read", false)]
    [InlineData(RoleCatalog.ServiceAdvisor, "claims.create", false)]
    [InlineData(RoleCatalog.WorkshopManager, "claims.reopen", false)]
    public void GrantsFollowApprovedMatrix(string role, string permission, bool expected) =>
        Assert.Equal(expected, RoleCatalog.Grants(role, permission));

    [Fact] public void InvalidIntakeDoesNotChangeDraft()
    {
        var c = Draft();
        Assert.Throws<ClaimValidationException>(() => c.Edit(" ", DateOnly.FromDateTime(Now), "INS", Now));
        Assert.Equal("Synthetic incident", c.Summary);
        Assert.Throws<ClaimValidationException>(() => c.Edit("Valid", DateOnly.FromDateTime(Now.AddDays(1)), "INS", Now));
    }

    [Fact] public void CounterAllocatesWithoutReuse()
    {
        var counter = new ClaimCounter(Guid.NewGuid());
        Assert.Equal(2, counter.NextNumber); Assert.Equal(2, counter.Allocate()); Assert.Equal(3, counter.Allocate());
    }

    [Fact] public async Task ServiceRejectsMissingVersionAndInvalidKeyBeforeRepository()
    {
        var service = new ClaimService(new NeverRepository(), new Actor());
        await Assert.ThrowsAsync<ClaimValidationException>(() => service.ExecuteAsync(new("review", Guid.NewGuid()), default));
        await Assert.ThrowsAsync<ClaimValidationException>(() => service.ExecuteAsync(new("create", Guid.NewGuid(), Key: "short"), default));
        await Assert.ThrowsAsync<ClaimValidationException>(() => service.ExecuteAsync(new("decide", Guid.NewGuid(), "AAAAAAAAAAA=",
            SubmissionId: Guid.NewGuid(), Outcome: "Partial", EvidenceReference: "ref"), default));
    }
    private sealed class Actor : ICurrentActor { public Guid EmployeeId => Guid.NewGuid(); }
    private sealed class NeverRepository : IClaimRepository
    {
        public Task<ClaimDto> ExecuteAsync(ClaimCommand c, Guid actor, CancellationToken ct) => throw new InvalidOperationException();
        public Task<EligibleClaimOrder?> ApprovedRevisionAsync(Guid id, CancellationToken ct) => throw new InvalidOperationException();
        public Task<ClaimDto?> GetAsync(Guid id, CancellationToken ct) => throw new InvalidOperationException();
        public Task<ClaimPage> ListAsync(int page, int size, CancellationToken ct) => throw new InvalidOperationException();
        public Task<IReadOnlyList<EligibleClaimOrder>> EligibleAsync(int page, int size, CancellationToken ct) => throw new InvalidOperationException();
    }
}
