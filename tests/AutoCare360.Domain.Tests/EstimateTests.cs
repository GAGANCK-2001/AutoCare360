using AutoCare360.Domain.Estimates;
using AutoCare360.Domain.Users;
using AutoCare360.Application.Estimates;
using AutoCare360.Application.ServiceRequests;
using Xunit;

namespace AutoCare360.Domain.Tests;

public sealed class EstimateTests
{
    private static PricingPolicy Policy => new("USD", 2, 0.08m, 0.25m, "test-v1");
    private static EstimateLineInput Line => new(EstimateLineType.Labor, "Synthetic labor", 1.5m, 80m, 0.1m);
    private static PriceSnapshot Price() => EstimatePricing.Calculate([Line], Policy);

    [Fact] public void CalculatesDiscountBeforeTaxAndSnapshotsInputs()
    {
        var p = Price(); var line = Assert.Single(p.Lines);
        Assert.Equal(120m, line.Gross); Assert.Equal(12m, line.Discount);
        Assert.Equal(108m, p.Net); Assert.Equal(8.64m, p.Tax); Assert.Equal(116.64m, p.Total);
        Assert.Equal(Policy, p.Policy); Assert.Equal(0.08m, line.TaxRate);
    }
    [Fact] public void RoundsEachLineAwayFromZeroBeforeSumming()
    {
        var line = Line with { Quantity = 1, UnitRate = 0.005m, DiscountRate = 0 };
        var p = EstimatePricing.Calculate([line, line], Policy with { TaxRate = 0 });
        Assert.Equal(0.02m, p.Total);
    }
    [Theory]
    [InlineData(0, 1, 0)]
    [InlineData(-1, 1, 0)]
    [InlineData(1, -1, 0)]
    [InlineData(1, 1, 0.26)]
    public void RejectsInvalidLineBounds(decimal quantity, decimal rate, decimal discount) =>
        Assert.Throws<EstimateValidationException>(() => EstimatePricing.Calculate([Line with { Quantity = quantity, UnitRate = rate, DiscountRate = discount }], Policy));

    [Fact] public void RejectsMissingOrInvalidPolicyAndPrecision()
    {
        Assert.Throws<EstimatePolicyUnavailableException>(() => EstimatePricing.Calculate([Line], Policy with { Currency = "" }));
        Assert.Throws<EstimatePolicyUnavailableException>(() => EstimatePricing.Calculate([Line], Policy with { TaxRate = 1.1m }));
        Assert.Throws<EstimateValidationException>(() => EstimatePricing.Calculate([Line with { Quantity = 1.00001m }], Policy));
        Assert.Throws<EstimateValidationException>(() => EstimatePricing.Calculate([], Policy));
    }
    [Fact] public void SubmittedSnapshotCannotBeEditedAndExpiresAfterFourteenDays()
    {
        var now = DateTime.UtcNow; var e = new Estimate(Guid.NewGuid(), Guid.NewGuid(), 1, Guid.NewGuid(), now);
        var revision = new EstimateRevision(e.TenantId!.Value, e.Id, 1, Price(), e.CreatedById, now);
        e.Submit(now); revision.Submit(now);
        Assert.Equal(now.AddDays(14), revision.ExpiresAtUtc);
        Assert.Throws<EstimateConflictException>(() => revision.Replace(Price()));
        Assert.Throws<EstimateConflictException>(() => e.Decide(true, revision.ExpiresAtUtc, now.AddDays(14)));
        e.Decide(true, revision.ExpiresAtUtc, now.AddDays(13)); Assert.Equal(EstimateStatus.Approved, e.Status);
        Assert.Throws<EstimateConflictException>(() => e.Cancel(now));
        e.Revise(now); Assert.Equal(2, e.CurrentSequence); Assert.Equal(EstimateStatus.Draft, e.Status);
        Assert.Equal(Price().Total, revision.Snapshot().Total);
    }
    [Fact] public void EvidenceRequiresControlledReferenceAndVerifiedUtcTime()
    {
        var now = DateTime.UtcNow;
        new ConsentEvidence("synthetic-ref", "Phone", now).Validate(now);
        Assert.Throws<EstimateValidationException>(() => new ConsentEvidence("secret/document", "Phone", now).Validate(now));
        Assert.Throws<EstimateValidationException>(() => new ConsentEvidence("ref", "Phone", now.AddSeconds(1)).Validate(now));
        Assert.Throws<EstimateValidationException>(() => new ConsentEvidence("ref", "Unknown", now).Validate(now));
    }
    [Fact] public void PermissionsMatchApprovedRoles()
    {
        foreach (var role in RoleCatalog.All)
        {
            var staff = role.Code is RoleCatalog.Administrator or RoleCatalog.WorkshopManager or RoleCatalog.ServiceAdvisor;
            var reviewer = role.Code is RoleCatalog.Administrator or RoleCatalog.WorkshopManager;
            Assert.Equal(staff, RoleCatalog.Grants(role.Code, "estimates.read"));
            Assert.Equal(staff, RoleCatalog.Grants(role.Code, "estimates.draft"));
            Assert.Equal(staff, RoleCatalog.Grants(role.Code, "estimates.submit"));
            Assert.Equal(reviewer, RoleCatalog.Grants(role.Code, "estimates.decide"));
            Assert.Equal(reviewer, RoleCatalog.Grants(role.Code, "estimates.cancel"));
        }
    }
    [Fact] public async Task ServiceRejectsInvalidRequestsBeforeCallingStore()
    {
        var repo = new Stub(); var service = new EstimateService(repo, new Actor());
        await Assert.ThrowsAsync<EstimateNotFoundException>(() => service.GetAsync(Guid.NewGuid(), default));
        Assert.Throws<EstimateValidationException>(() => { _ = service.ExecuteAsync(new("create", Guid.NewGuid(), null, new([Line]), Key: "short"), default); });
        Assert.Throws<EstimateValidationException>(() => { _ = service.ExecuteAsync(new("approve", Guid.NewGuid(), "AAAAAAAAAAA=", null, Guid.NewGuid()), default); });
        Assert.Equal(0, repo.Writes);
    }
    private sealed class Actor : ICurrentActor { public Guid EmployeeId => Guid.Empty; }
    private sealed class Stub : IEstimateRepository
    {
        public int Writes;
        public Task<EstimateDto> ExecuteAsync(EstimateCommand c, Guid actor, CancellationToken ct) { Writes++; throw new NotSupportedException(); }
        public Task<EstimateDto?> GetAsync(Guid id, CancellationToken ct) => Task.FromResult<EstimateDto?>(null);
        public Task<EstimatePage> ListAsync(int p, int s, CancellationToken ct) => throw new NotSupportedException();
    }
}
