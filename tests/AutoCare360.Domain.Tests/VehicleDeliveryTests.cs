using Xunit;
using AutoCare360.Application.Delivery;
using AutoCare360.Domain.Delivery;
using AutoCare360.Domain.Service;
using AutoCare360.Domain.Users;
using AutoCare360.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Authorization;

namespace AutoCare360.Domain.Tests;

public sealed class VehicleDeliveryTests
{
    private static readonly DateTime Now = new(2026, 12, 20, 10, 0, 0, DateTimeKind.Utc);
    private static Handover Valid() => new("Customer", "InPerson", "SYNTH-VERIFY", Now, 42, OdometerUnit.Km, "Good", ["Keys"]);
    private static VehicleDelivery New() => new(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(),
        Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 3, new string('A', 64), null, Guid.NewGuid(), Now);
    [Fact]
    public void CompletionAndCancellationAreTerminal()
    {
        var d = New(); d.Complete(Valid(), 40, OdometerUnit.Km, Guid.NewGuid(), Now);
        Assert.Equal(DeliveryState.Completed, d.State); Assert.Equal(42, d.Handover()!.Odometer);
        Assert.Throws<DeliveryConflictException>(() => d.Cancel("reason"));
        Assert.Throws<DeliveryConflictException>(() => d.Complete(Valid(), 40, OdometerUnit.Km, Guid.NewGuid(), Now));
        var cancelled = New(); cancelled.Cancel("reason");
        Assert.Equal(DeliveryState.Cancelled, cancelled.State);
        Assert.Throws<DeliveryConflictException>(() => cancelled.Complete(Valid(), 40, OdometerUnit.Km, Guid.NewGuid(), Now));
    }
    [Theory]
    [InlineData("reference")]
    [InlineData("future")]
    [InlineData("odometer")]
    [InlineData("unit")]
    [InlineData("items")]
    [InlineData("condition")]
    public void InvalidHandoverLeavesReadyRecordUntouched(string issue)
    {
        var h = Valid();
        h = issue switch
        {
            "reference" => h with { Reference = "https://example.test" },
            "future" => h with { VerifiedAtUtc = Now.AddSeconds(1) },
            "odometer" => h with { Odometer = 39 },
            "unit" => h with { Unit = OdometerUnit.Mi },
            "items" => h with { Items = Enumerable.Repeat("key", 21).ToArray() },
            _ => h with { Condition = " " }
        };
        var d = New();
        Assert.Throws<DeliveryValidationException>(() => d.Complete(h, 40, OdometerUnit.Km, Guid.NewGuid(), Now));
        Assert.Equal(DeliveryState.Ready, d.State); Assert.Null(d.Handover());
    }
    [Fact]
    public void CancellationRequiresReason()
    {
        var d = New(); Assert.Throws<DeliveryValidationException>(() => d.Cancel(" "));
        Assert.Equal(DeliveryState.Ready, d.State);
    }
    [Theory]
    [InlineData("workshop-manager", "vehicle-delivery.complete", true)]
    [InlineData("accountant", "vehicle-delivery.read", false)]
    [InlineData("administrator", "vehicle-delivery.prepare", false)]
    [InlineData("technician", "vehicle-delivery.read", false)]
    public void PermissionsAreExplicit(string role, string permission, bool expected) =>
        Assert.Equal(expected, RoleCatalog.Grants(role, permission));

    [Fact]
    public void WritesRequireNamedPermissionsAndAntiforgeryBoundary()
    {
        var controller = typeof(AutoCare360.Api.Controllers.VehicleDeliveriesController);
        foreach (var (method, permission) in new[] { ("Prepare", "vehicle-delivery.prepare"),
            ("Complete", "vehicle-delivery.complete"), ("Cancel", "vehicle-delivery.cancel") })
        {
            var attrs = controller.GetMethod(method)!.GetCustomAttributes(true);
            Assert.Equal(permission, Assert.Single(attrs.OfType<AuthorizeAttribute>()).Policy);
            Assert.Contains(attrs, a => a.GetType().Name == "OperationalWriteAttribute");
        }
    }
    [Fact]
    public void ModelRestrictsParentsAndUniqueOrder()
    {
        using var db = new AutoCare360DbContext(new DbContextOptionsBuilder<AutoCare360DbContext>().UseSqlServer().Options);
        var entity = db.Model.FindEntityType(typeof(VehicleDelivery))!;
        Assert.All(entity.GetForeignKeys(), fk => Assert.Equal(DeleteBehavior.Restrict, fk.DeleteBehavior));
        Assert.Contains(entity.GetIndexes(), i => i.IsUnique && i.Properties.Select(p => p.Name).SequenceEqual(new[] { "TenantId", "OrderId" }));
        Assert.True(entity.FindProperty("RowVersion")!.IsConcurrencyToken);
    }
    [Fact]
    public async Task InvalidCommandsNeverReachRepository()
    {
        var service = new DeliveryService(new NeverStore(), new Actor());
        await Assert.ThrowsAsync<DeliveryValidationException>(() => service.ExecuteAsync(new("prepare", Guid.NewGuid(), null,
            new string('a', 16), "bad"), default));
        await Assert.ThrowsAsync<DeliveryValidationException>(() => service.ExecuteAsync(new("cancel", Guid.NewGuid(),
            "AAAAAAAAAAA=", new string('a', 16), Reason: " "), default));
    }
    private sealed class Actor : AutoCare360.Application.ServiceRequests.ICurrentActor { public Guid EmployeeId { get; } = Guid.NewGuid(); }
    private sealed class NeverStore : IDeliveryRepository
    {
        public Task<DeliveryDto> ExecuteAsync(DeliveryCommand c, Guid actor, CancellationToken ct) => throw new InvalidOperationException();
        public Task<DeliveryDto?> GetAsync(Guid id, CancellationToken ct) => throw new NotSupportedException();
        public Task<DeliveryPage> ListAsync(int p, int s, CancellationToken ct) => throw new NotSupportedException();
        public Task<DeliverySourcePage> EligibleAsync(int p, int s, CancellationToken ct) => throw new NotSupportedException();
    }
}