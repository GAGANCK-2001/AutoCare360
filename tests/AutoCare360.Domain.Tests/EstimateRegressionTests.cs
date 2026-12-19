using AutoCare360.Application.Estimates;
using AutoCare360.Application.ServiceRequests;
using AutoCare360.Domain.Estimates;
using AutoCare360.Infrastructure.Security;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace AutoCare360.Domain.Tests;

public sealed class EstimateRegressionTests
{
    private static readonly DateTime Now = new(2030, 1, 2, 12, 0, 0, DateTimeKind.Utc);
    private static PricingPolicy Policy => new("USD", 2, 0.08m, 0.25m, "synthetic-v1");
    private static EstimateLineInput Line => new(EstimateLineType.Part, " Synthetic part ", 1, 1.005m, 0.25m);

    [Theory]
    [InlineData(0, "1", "0", "1")]
    [InlineData(2, "1.01", "0.02", "1.03")]
    [InlineData(3, "1.005", "0.017", "1.022")]
    public void RoundsGrossDiscountAndTaxPerLine(int units, string net, string tax, string total)
    {
        var result = EstimatePricing.Calculate([Line with { DiscountRate = 0 }], Policy with { MinorUnits = units, TaxRate = 0.017m });
        var row = Assert.Single(result.Lines);
        Assert.Equal(decimal.Parse(net, System.Globalization.CultureInfo.InvariantCulture), row.Net);
        Assert.Equal(decimal.Parse(tax, System.Globalization.CultureInfo.InvariantCulture), row.Tax);
        Assert.Equal(decimal.Parse(total, System.Globalization.CultureInfo.InvariantCulture), result.Total);
        Assert.Equal("Synthetic part", row.Description);
    }

    [Fact]
    public void DiscountIsRoundedBeforeTaxAndTotalsSumRoundedLines()
    {
        var p = EstimatePricing.Calculate([Line, Line], Policy);
        var l = p.Lines[0];
        Assert.Equal(1.01m, l.Gross); Assert.Equal(0.25m, l.Discount);
        Assert.Equal(0.76m, l.Net); Assert.Equal(0.06m, l.Tax);
        Assert.Equal(1.64m, p.Total);
    }

    [Fact]
    public void BoundsPreventExcessTotalsAndRejectInvalidInputs()
    {
        var huge = Line with { Quantity = 100000, UnitRate = 1000000, DiscountRate = 0 };
        Assert.Equal(10800000000000m, EstimatePricing.Calculate(Enumerable.Repeat(huge, 100).ToArray(), Policy).Total);
        foreach (var invalid in new[] { Line with { Type = (EstimateLineType)999 }, Line with { Description = "  " },
            Line with { UnitRate = 1.00001m }, Line with { DiscountRate = 0.0000001m }, Line with { Quantity = -1 } })
            Assert.Throws<EstimateValidationException>(() => EstimatePricing.Calculate([invalid], Policy));
        Assert.Throws<EstimateValidationException>(() => EstimatePricing.Calculate(null, Policy));
    }

    [Theory]
    [InlineData("Currency", "usd")]
    [InlineData("MinorUnits", "5")]
    [InlineData("TaxRate", "1.1")]
    [InlineData("TaxRate", "invalid")]
    [InlineData("MaxDiscountRate", "0.1234567")]
    [InlineData("Version", "")]
    public void InvalidTenantConfigurationFailsClosed(string field, string value)
    {
        var tenant = Guid.NewGuid();
        var values = Settings(tenant); values["EstimatePricing:Tenants:" + tenant + ":" + field] = value;
        var policies = new ConfigurationEstimatePricingPolicies(new ConfigurationBuilder().AddInMemoryCollection(values).Build());
        Assert.Throws<EstimatePolicyUnavailableException>(() => policies.Get(tenant));
        Assert.Throws<EstimatePolicyUnavailableException>(() => policies.Get(Guid.NewGuid()));
    }

    [Fact] public void PolicyIsScopedToExactTenant()
    {
        var tenant = Guid.NewGuid();
        var policies = new ConfigurationEstimatePricingPolicies(new ConfigurationBuilder().AddInMemoryCollection(Settings(tenant)).Build());
        Assert.Equal(Policy, policies.Get(tenant));
        Assert.Throws<EstimatePolicyUnavailableException>(() => policies.Get(Guid.NewGuid()));
    }

    [Theory]
    [InlineData(-1, true)]
    [InlineData(0, false)]
    [InlineData(1, false)]
    public void DecisionsUseExclusiveExpiryBoundary(int seconds, bool allowed)
    {
        var e = new Estimate(Guid.NewGuid(), Guid.NewGuid(), 1, Guid.NewGuid(), Now);
        var revision = new EstimateRevision(e.TenantId!.Value, e.Id, 1, EstimatePricing.Calculate([Line], Policy), e.CreatedById, Now);
        e.Submit(Now); revision.Submit(Now);
        var deadline = Now.AddDays(14);
        Assert.Equal(deadline, revision.ExpiresAtUtc);
        if (allowed) { e.Decide(false, deadline, deadline.AddSeconds(seconds)); Assert.Equal(EstimateStatus.Declined, e.Status); }
        else Assert.Throws<EstimateConflictException>(() => e.Decide(true, deadline, deadline.AddSeconds(seconds)));
        Assert.Throws<EstimateConflictException>(() => revision.Replace(EstimatePricing.Calculate([Line], Policy)));
    }

    [Fact] public void EvidenceRejectsNonUtcAndInvalidReferences()
    {
        foreach (var evidence in new[] { new ConsentEvidence("", "Phone", Now), new("ref/secret", "Phone", Now),
            new("ref", "Phone", DateTime.SpecifyKind(Now, DateTimeKind.Unspecified)), new("ref", "Phone", Now.AddTicks(1)) })
            Assert.Throws<EstimateValidationException>(() => evidence.Validate(Now));
        new ConsentEvidence("synthetic-1", "Written", Now).Validate(Now);
    }

    [Theory]
    [InlineData("decline")]
    [InlineData("cancel")]
    public void RequiredReasonIsValidatedBeforePersistence(string action)
    {
        var service = new EstimateService(new NoWrites(), new Actor());
        var command = new EstimateCommand(action, Guid.NewGuid(), "AAAAAAAAAAA=", null, Guid.NewGuid(), "  ", new("ref", "Phone", Now));
        Assert.Throws<EstimateValidationException>(() => { _ = service.ExecuteAsync(command, default); });
    }

    [Fact] public async Task PaginationAndReadsDelegateWithCancellationAndHideMissing()
    {
        var store = new ReadStore(); var service = new EstimateService(store, new Actor());
        using var cancellation = new CancellationTokenSource();
        var page = await service.ListAsync(2, 3, cancellation.Token);
        Assert.Equal(2, page.TotalPages); Assert.Equal(cancellation.Token, store.Token);
        await Assert.ThrowsAsync<EstimateNotFoundException>(() => service.GetAsync(Guid.NewGuid(), cancellation.Token));
        Assert.Throws<EstimateValidationException>(() => { _ = service.ListAsync(0, 10, default); });
        Assert.Throws<EstimateValidationException>(() => { _ = service.ListAsync(1, 101, default); });
    }

    private static Dictionary<string, string?> Settings(Guid tenant)
    {
        var prefix = "EstimatePricing:Tenants:" + tenant + ":";
        return new() { [prefix + "Currency"] = "USD", [prefix + "MinorUnits"] = "2", [prefix + "TaxRate"] = "0.08",
            [prefix + "MaxDiscountRate"] = "0.25", [prefix + "Version"] = "synthetic-v1" };
    }
    private sealed class Actor : ICurrentActor { public Guid EmployeeId => Guid.NewGuid(); }
    private class NoWrites : IEstimateRepository
    {
        public Task<EstimateDto> ExecuteAsync(EstimateCommand c, Guid actor, CancellationToken ct) => throw new InvalidOperationException("Unexpected write");
        public Task<EstimateDto?> GetAsync(Guid id, CancellationToken ct) => Task.FromResult<EstimateDto?>(null);
        public virtual Task<EstimatePage> ListAsync(int p, int s, CancellationToken ct) => throw new NotSupportedException();
    }
    private sealed class ReadStore : NoWrites
    {
        public CancellationToken Token;
        public override Task<EstimatePage> ListAsync(int p, int s, CancellationToken ct)
        { Token = ct; return Task.FromResult(new EstimatePage([], p, s, 4)); }
    }
}
