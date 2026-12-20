using AutoCare360.Domain.Billing;
using AutoCare360.Domain.Estimates;
using Xunit;

namespace AutoCare360.Domain.Tests;

public sealed class BillingRegressionTests
{
    private static (PriceSnapshot Price, List<BillSource> Sources) Build(int units = 2)
    {
        var price = EstimatePricing.Calculate(
            [new(EstimateLineType.Labor, "Synthetic labor", 1.5m, 10.005m, .1m),
             new(EstimateLineType.Part, "Synthetic part", 3, 2.005m, 0)],
            new("USD", units, .08m, .2m, "synthetic-v1"));
        return (price, [new(0, Guid.NewGuid(), Guid.NewGuid(), [], [], 1.5m, price.Lines[0]),
            new(1, Guid.NewGuid(), null, [Guid.NewGuid()], [Guid.NewGuid()], 3, price.Lines[1])]);
    }
    private static InvoiceSnapshot Snapshot(PriceSnapshot p, List<BillSource> s) =>
        BillingRules.Snapshot(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 4, p, s);

    [Theory]
    [InlineData(0, "20")]
    [InlineData(2, "21.09")]
    [InlineData(3, "21.084")]
    public void PreservesApprovedPolicyAndRoundedLineAmounts(int units, string expected)
    {
        var (p, sources) = Build(units);
        var snapshot = Snapshot(p, sources);
        Assert.Equal(decimal.Parse(expected, System.Globalization.CultureInfo.InvariantCulture), snapshot.Total);
        Assert.Equal(p.Policy, snapshot.Policy);
        Assert.Equal(p.Lines.Sum(l => l.Discount), snapshot.Lines.Sum(l => l.Price.Discount));
        Assert.Equal(p.Lines.Sum(l => l.Tax), snapshot.Tax);
        Assert.Equal(sources[1].IssueIds, snapshot.Lines[1].IssueIds);
    }

    [Fact]
    public void RejectsDuplicateIndicesWrongQuantitiesAndAlteredTotals()
    {
        var (p, s) = Build();
        Assert.Throws<BillingConflictException>(() => Snapshot(p, [s[0], s[1] with { LineIndex = 0 }]));
        Assert.Throws<BillingConflictException>(() => Snapshot(p, [s[0], s[1] with { Quantity = 2 }]));
        Assert.Throws<BillingConflictException>(() => Snapshot(p with { Total = p.Total + 1 }, s));
        Assert.Throws<BillingConflictException>(() => Snapshot(p, [s[0], s[1] with { IssueIds = [] }]));
    }

    [Fact]
    public void IssuedSnapshotIsIndependentOfMutableSourceAndPaymentHistory()
    {
        var (p, s) = Build();
        var invoice = new Invoice(Guid.NewGuid(), Snapshot(p, s), Guid.NewGuid(), DateTime.UtcNow);
        invoice.Issue(1, DateTime.UtcNow);
        s.Clear();
        Assert.Equal(2, invoice.Snapshot().Lines.Count);
        invoice.Allocate(2); invoice.Allocate(3); invoice.Reverse(2);
        Assert.Equal(3, invoice.Allocated);
        Assert.Throws<BillingConflictException>(() => invoice.Allocate(invoice.Outstanding + .01m));
        Assert.Throws<BillingConflictException>(() => invoice.RefreshDraft(invoice.Snapshot()));
        Assert.Equal(p.Total, invoice.Snapshot().Total);
    }

    [Theory]
    [InlineData("1.001", false)]
    [InlineData("0", false)]
    [InlineData("-1", false)]
    [InlineData("1.25", true)]
    public void PaymentAmountsRespectCurrencyPrecision(string amount, bool valid)
    {
        var policy = Build().Price.Policy;
        var value = decimal.Parse(amount, System.Globalization.CultureInfo.InvariantCulture);
        if (valid) Assert.Equal(value, BillingRules.Amount(value, policy));
        else Assert.Throws<BillingValidationException>(() => BillingRules.Amount(value, policy));
    }

    [Fact]
    public void NumberSequenceIsMonotonicAndDoesNotWrap()
    {
        var counter = new InvoiceCounter(Guid.NewGuid());
        Assert.Equal(2, counter.Allocate());
        Assert.Equal(3, counter.Allocate());
        Assert.Equal(4, counter.Next);
    }
}
