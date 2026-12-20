using AutoCare360.Domain.Billing;
using AutoCare360.Domain.Estimates;
using AutoCare360.Domain.Users;
using AutoCare360.Application.Billing;
using AutoCare360.Application.ServiceRequests;
using AutoCare360.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace AutoCare360.Domain.Tests;

public sealed class BillingTests
{
    private static PriceSnapshot Price() => EstimatePricing.Calculate(
        [new(EstimateLineType.Labor, "Synthetic labor", 2, 10.005m, 0.1m),
         new(EstimateLineType.Part, "Synthetic part", 1, 5m, 0m)],
        new PricingPolicy("USD", 2, 0.1m, 0.2m, "test-v1"));
    private static InvoiceSnapshot Snapshot()
    {
        var p = Price();
        return BillingRules.Snapshot(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(),
            Guid.NewGuid(), 5, p, [new(0, Guid.NewGuid(), Guid.NewGuid(), [], [], 2, p.Lines[0]),
            new(1, Guid.NewGuid(), null, [Guid.NewGuid()], [], 1, p.Lines[1])]);
    }
    [Fact]
    public void SnapshotPreservesApprovedRoundedAmountsAndSourceIds()
    {
        var s = Snapshot();
        Assert.Equal(25.31m, s.Total);
        Assert.Equal(s.Net + s.Tax, s.Total);
        var i = new Invoice(Guid.NewGuid(), s, Guid.NewGuid(), DateTime.UtcNow);
        i.Issue(1, DateTime.UtcNow);
        Assert.Equal("INV-00000001", i.InvoiceNumber);
        Assert.Equal(s.RevisionId, i.Snapshot().RevisionId);
        Assert.Throws<BillingConflictException>(() => i.RefreshDraft(s));
        Assert.Throws<BillingConflictException>(() => i.Issue(2, DateTime.UtcNow));
    }
    [Fact]
    public void MissingOrDuplicateSourcesCannotBeBilled()
    {
        var p = Price();
        Assert.Throws<BillingConflictException>(() => BillingRules.Snapshot(Guid.NewGuid(), Guid.NewGuid(),
            Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 1, p,
            [new(0, Guid.NewGuid(), null, [], [], 2, p.Lines[0]), new(1, Guid.NewGuid(), null, [], [], 1, p.Lines[1])]));
    }
    [Fact]
    public void PartialAllocationAndReversalPreserveBounds()
    {
        var s = Snapshot(); var i = new Invoice(Guid.NewGuid(), s, Guid.NewGuid(), DateTime.UtcNow);
        Assert.Throws<BillingConflictException>(() => i.Allocate(1));
        i.Issue(9, DateTime.UtcNow); i.Allocate(5); i.Allocate(3);
        Assert.Equal(s.Total - 8, i.Outstanding);
        Assert.Throws<BillingConflictException>(() => i.Allocate(s.Total));
        Assert.Throws<BillingConflictException>(() => i.Reverse(9));
        i.Reverse(5); Assert.Equal(3, i.Allocated);
        Assert.Equal(s.Total, i.Snapshot().Total);
    }
    [Theory]
    [InlineData("administrator", "billing.issue", false)]
    [InlineData("workshop-manager", "billing.issue", true)]
    [InlineData("technician", "billing.read", false)]
    [InlineData("claims-officer", "payments.read", false)]
    [InlineData("accountant", "payments.record", true)]
    [InlineData("workshop-manager", "payments.reverse", false)]
    public void GrantsAreExplicit(string role, string permission, bool expected) =>
        Assert.Equal(expected, RoleCatalog.Grants(role, permission));

    [Theory]
    [InlineData("../file")]
    [InlineData("https://example.test")]
    [InlineData(" ")]
    public void ReferencesAreControlled(string reference) =>
        Assert.Throws<BillingValidationException>(() => BillingRules.Reference(reference));

    [Fact]
    public async Task InvalidCommandsNeverReachStore()
    {
        var service = new BillingService(new NeverStore(), new Actor());
        await Assert.ThrowsAsync<BillingValidationException>(() => service.ExecuteAsync(
            new("issue", Guid.NewGuid(), "bad", new string('a', 16)), default));
        await Assert.ThrowsAsync<BillingValidationException>(() => service.ExecuteAsync(
            new("payment", Guid.NewGuid(), "AAAAAAAAAAA=", new string('a', 16), 1, "USD", "bad/path", "Cash", DateTime.UtcNow), default));
    }
    [Fact]
    public void ModelRestrictsSourceAndPaymentRelationships()
    {
        using var db = new AutoCare360DbContext(new DbContextOptionsBuilder<AutoCare360DbContext>().UseSqlServer().Options);
        foreach (var type in new[] { typeof(Invoice), typeof(InvoiceSourceLink), typeof(Payment), typeof(PaymentReversal) })
            Assert.All(db.Model.FindEntityType(type)!.GetForeignKeys(), fk => Assert.Equal(DeleteBehavior.Restrict, fk.DeleteBehavior));
        var payment = new Payment(Guid.NewGuid(), Guid.NewGuid(), 1, "USD", "REF", "Cash", DateTime.UtcNow, Guid.NewGuid(), DateTime.UtcNow);
        db.Attach(payment); db.Remove(payment);
        Assert.Throws<InvalidOperationException>(() => db.SaveChanges());
    }
    [Fact]
    public void ApiOperationsRequireDistinctNamedPermissions()
    {
        var type = typeof(AutoCare360.Api.Controllers.BillingController);
        foreach (var (name, permission) in new[] { ("Create", "billing.draft"), ("Draft", "billing.draft"),
            ("Issue", "billing.issue"), ("Record", "payments.record"), ("Reverse", "payments.reverse") })
        {
            var method = type.GetMethod(name)!;
            var policy = Assert.Single(method.GetCustomAttributes(typeof(Microsoft.AspNetCore.Authorization.AuthorizeAttribute), true)
                .Cast<Microsoft.AspNetCore.Authorization.AuthorizeAttribute>());
            Assert.Equal(permission, policy.Policy);
            Assert.Contains(method.GetCustomAttributes(true), a => a.GetType().Name == "OperationalWriteAttribute");
        }
    }

    private sealed class Actor : ICurrentActor { public Guid EmployeeId { get; } = Guid.NewGuid(); }
    private sealed class NeverStore : IBillingRepository
    {
        public Task<InvoiceDto> ExecuteAsync(BillingCommand c, Guid a, CancellationToken ct) => throw new InvalidOperationException();
        public Task<InvoiceDto?> GetAsync(Guid id, CancellationToken ct) => throw new NotSupportedException();
        public Task<IReadOnlyList<PaymentDto>> PaymentsAsync(Guid id, CancellationToken ct) => throw new NotSupportedException();
        public Task<InvoicePage> ListAsync(int p, int s, CancellationToken ct) => throw new NotSupportedException();
        public Task<EligiblePage> EligibleAsync(int p, int s, CancellationToken ct) => throw new NotSupportedException();
    }
}
