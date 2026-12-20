using AutoCare360.Application.Delivery;
using AutoCare360.Domain.Delivery;
using AutoCare360.Domain.Service;
using AutoCare360.Domain.Users;
using AutoCare360.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace AutoCare360.Domain.Tests;

public sealed class VehicleDeliveryRegressionTests
{
    private static readonly DateTime Now = new(2026, 12, 20, 12, 0, 0, DateTimeKind.Utc);
    private static Handover Valid() => new("Representative", "Written", "SYNTH-01", Now, 42, OdometerUnit.Km, "Good", ["Keys"]);
    private static VehicleDelivery New() => new(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(),
        Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 4, new string('A', 64), null, Guid.NewGuid(), Now);

    [Theory]
    [InlineData("category")]
    [InlineData("method")]
    [InlineData("reference-empty")]
    [InlineData("reference-long")]
    [InlineData("reference-path")]
    [InlineData("time-local")]
    [InlineData("time-unspecified")]
    [InlineData("time-future")]
    [InlineData("negative")]
    [InlineData("unit-undefined")]
    [InlineData("unit-mismatch")]
    [InlineData("below-intake")]
    [InlineData("condition-long")]
    [InlineData("condition-control")]
    [InlineData("items-null")]
    [InlineData("items-long")]
    [InlineData("item-long")]
    [InlineData("item-blank")]
    public void InvalidHandoverDoesNotChangeTheDelivery(string issue)
    {
        var h = Valid();
        h = issue switch
        {
            "category" => h with { Category = "Other" },
            "method" => h with { Method = "Other" },
            "reference-empty" => h with { Reference = "" },
            "reference-long" => h with { Reference = new string('A', 101) },
            "reference-path" => h with { Reference = "C:/secret" },
            "time-local" => h with { VerifiedAtUtc = DateTime.SpecifyKind(Now, DateTimeKind.Local) },
            "time-unspecified" => h with { VerifiedAtUtc = DateTime.SpecifyKind(Now, DateTimeKind.Unspecified) },
            "time-future" => h with { VerifiedAtUtc = Now.AddTicks(1) },
            "negative" => h with { Odometer = -1 },
            "unit-undefined" => h with { Unit = (OdometerUnit)99 },
            "unit-mismatch" => h with { Unit = OdometerUnit.Mi },
            "below-intake" => h with { Odometer = 41 },
            "condition-long" => h with { Condition = new string('x', 501) },
            "condition-control" => h with { Condition = "bad\ncondition" },
            "items-null" => h with { Items = null! },
            "items-long" => h with { Items = Enumerable.Repeat("Key", 21).ToArray() },
            "item-long" => h with { Items = [new string('x', 101)] },
            _ => h with { Items = [" "] }
        };
        var delivery = New();
        Assert.Throws<DeliveryValidationException>(() => delivery.Complete(h, 42, OdometerUnit.Km, Guid.NewGuid(), Now));
        Assert.Equal(DeliveryState.Ready, delivery.State);
        Assert.Null(delivery.Handover());
        Assert.Null(delivery.CompletedAtUtc);
    }

    [Theory]
    [InlineData("Customer", "InPerson")]
    [InlineData("Representative", "Phone")]
    [InlineData("Customer", "Written")]
    public void BoundaryValuesAreAccepted(string category, string method)
    {
        var actor = Guid.NewGuid(); var delivery = New();
        delivery.Complete(Valid() with { Category = category, Method = method, Reference = new string('A', 100),
            Condition = new string('x', 500), Items = Enumerable.Repeat(new string('k', 100), 20).ToArray() }, 42, OdometerUnit.Km, actor, Now);
        Assert.Equal(DeliveryState.Completed, delivery.State);
        Assert.Equal(actor, delivery.CompletedBy); Assert.Equal(Now, delivery.CompletedAtUtc);
        Assert.Equal(20, delivery.Handover()!.Items.Count);
        Assert.Throws<DeliveryConflictException>(() => delivery.Complete(Valid(), 42, OdometerUnit.Km, actor, Now));
    }

    [Theory]
    [InlineData(0, 10)]
    [InlineData(1, 0)]
    [InlineData(1, 101)]
    public void RejectsInvalidPage(int page, int size) =>
        Assert.Throws<DeliveryValidationException>(() => DeliveryService.Page(page, size));

    [Theory]
    [InlineData("prepare", "bad", "AAAAAAAAAAAAAAAA", "bad")]
    [InlineData("cancel", "bad", "AAAAAAAAAAAAAAAA", null)]
    [InlineData("complete", "AAAAAAAAAAA=", "short", null)]
    public async Task InvalidCommandsDoNotReachStorage(string action, string version, string key, string? source)
    {
        var store = new Store(); var service = new DeliveryService(store, new Actor());
        await Assert.ThrowsAsync<DeliveryValidationException>(() => service.ExecuteAsync(
            new(action, Guid.NewGuid(), version, key, source, Reason: "reason"), default));
        Assert.Equal(0, store.Calls);
    }

    [Fact]
    public async Task MissingDetailIsNotFoundAndCancellationTokenIsForwarded()
    {
        var store = new Store(); var actor = new Actor(); var service = new DeliveryService(store, actor);
        using var cts = new CancellationTokenSource();
        await Assert.ThrowsAsync<DeliveryNotFoundException>(() => service.GetAsync(Guid.NewGuid(), cts.Token));
        var cmd = new DeliveryCommand("prepare", Guid.NewGuid(), null, new string('a', 16), new string('A', 64));
        await service.ExecuteAsync(cmd, cts.Token);
        Assert.Equal(actor.EmployeeId, store.Actor); Assert.Equal(cts.Token, store.Token);
    }

    [Fact]
    public void AllRelationshipsAreTenantConsistentAndRestricted()
    {
        using var db = new AutoCare360DbContext(new DbContextOptionsBuilder<AutoCare360DbContext>().UseSqlServer().Options);
        foreach (var type in new[] { typeof(VehicleDelivery), typeof(DeliveryEvent), typeof(DeliveryReplay) })
        {
            var model = db.Model.FindEntityType(type)!;
            foreach (var fk in model.GetForeignKeys())
            {
                Assert.Equal(DeleteBehavior.Restrict, fk.DeleteBehavior);
                Assert.Contains(fk.Properties, p => p.Name == "TenantId");
                Assert.Contains(fk.PrincipalKey.Properties, p => p.Name == "TenantId");
            }
        }
    }

    [Theory]
    [InlineData("Eligible", "vehicle-delivery.read")]
    [InlineData("List", "vehicle-delivery.read")]
    [InlineData("Get", "vehicle-delivery.read")]
    [InlineData("Prepare", "vehicle-delivery.prepare")]
    [InlineData("Complete", "vehicle-delivery.complete")]
    [InlineData("Cancel", "vehicle-delivery.cancel")]
    public void EveryEndpointHasItsOwnPermission(string method, string permission)
    {
        var attrs = typeof(AutoCare360.Api.Controllers.VehicleDeliveriesController).GetMethod(method)!.GetCustomAttributes(true);
        Assert.Equal(permission, Assert.Single(attrs.OfType<AuthorizeAttribute>()).Policy);
        Assert.Equal(permission.StartsWith("vehicle-delivery.") && permission != "vehicle-delivery.read",
            attrs.Any(a => a.GetType().Name == "OperationalWriteAttribute"));
    }

    [Theory]
    [InlineData("workshop-manager", true)]
    [InlineData("administrator", false)]
    [InlineData("technician", false)]
    [InlineData("claims-officer", false)]
    [InlineData("accountant", false)]
    public void DeliveryGrantsAreNotInherited(string role, bool allowed)
    {
        foreach (var action in new[] { "read", "prepare", "complete", "cancel" })
            Assert.Equal(allowed, RoleCatalog.Grants(role, "vehicle-delivery." + action));
    }

    [Fact]
    public void ReadinessProjectionContainsOnlySourceIdentifiersAndVersion()
    {
        var source = new DeliverySource(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), new string('A', 64));
        var json = System.Text.Json.JsonSerializer.SerializeToElement(source, new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web));
        Assert.Equal(new[] { "estimateId", "executionId", "invoiceId", "orderId", "revisionId", "version" },
            json.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void CancellationIsTerminalAndDoesNotRecordHandover()
    {
        var delivery = New();
        Assert.Throws<DeliveryValidationException>(() => delivery.Cancel(new string('x', 501)));
        delivery.Cancel("Synthetic cancellation");
        Assert.Null(delivery.Handover()); Assert.Null(delivery.CompletedBy);
        Assert.Throws<DeliveryConflictException>(() => delivery.Cancel("Repeat"));
        Assert.Throws<DeliveryConflictException>(() => delivery.Complete(Valid(), 42, OdometerUnit.Km, Guid.NewGuid(), Now));
    }

    private sealed class Actor : AutoCare360.Application.ServiceRequests.ICurrentActor { public Guid EmployeeId { get; } = Guid.NewGuid(); }
    private sealed class Store : IDeliveryRepository
    {
        public int Calls; public Guid Actor; public CancellationToken Token;
        public Task<DeliveryDto> ExecuteAsync(DeliveryCommand c, Guid actor, CancellationToken ct)
        {
            Calls++; Actor = actor; Token = ct;
            return Task.FromResult(new DeliveryDto(Guid.NewGuid(), c.Id, Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(),
                Guid.NewGuid(), DeliveryState.Ready, "AAAAAAAAAAA=", c.SourceVersion!, null, null, null, null, []));
        }
        public Task<DeliveryDto?> GetAsync(Guid id, CancellationToken ct) => Task.FromResult<DeliveryDto?>(null);
        public Task<DeliveryPage> ListAsync(int p, int s, CancellationToken ct) => throw new NotSupportedException();
        public Task<DeliverySourcePage> EligibleAsync(int p, int s, CancellationToken ct) => throw new NotSupportedException();
    }
}