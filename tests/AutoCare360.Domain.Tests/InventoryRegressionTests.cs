using AutoCare360.Application.Inventory;
using AutoCare360.Application.ServiceRequests;
using AutoCare360.Application.Tenancy;
using AutoCare360.Domain.Inventory;
using AutoCare360.Domain.Service;
using AutoCare360.Domain.Users;
using AutoCare360.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Xunit;

namespace AutoCare360.Domain.Tests;

public sealed class InventoryRegressionTests
{
    [Theory]
    [InlineData("inventory.read", true, true)]
    [InlineData("inventory.history", true, true)]
    [InlineData("inventory.reserve", true, true)]
    [InlineData("inventory.catalog", true, false)]
    [InlineData("inventory.receive", true, false)]
    [InlineData("inventory.adjust", true, false)]
    [InlineData("inventory.adjust-approve", false, true)]
    public void InventoryGrantsAreExplicit(string permission, bool inventory, bool workshop)
    {
        Assert.Equal(inventory, RoleCatalog.Grants("inventory-manager", permission));
        Assert.Equal(workshop, RoleCatalog.Grants(RoleCatalog.WorkshopManager, permission));
        foreach (var role in new[] { RoleCatalog.Administrator, RoleCatalog.ServiceAdvisor, "technician", "claims-officer", "accountant" })
            Assert.False(RoleCatalog.Grants(role, permission));
    }

    [Theory]
    [InlineData("a/b")]
    [InlineData("a b")]
    [InlineData("a\nb")]
    [InlineData("é")]
    public void InvalidSkuAndReferencesAreRejected(string sku) =>
        Assert.Throws<StockValidationException>(() => StockRules.Sku(sku));

    [Fact]
    public void BoundariesAndNormalizedPartIdentity()
    {
        var tenant = Guid.NewGuid();
        var part = new StockPart(tenant, "  filter_a.1 ", " Filter ", " each ");
        Assert.Equal("FILTER_A.1", part.Sku); Assert.Equal("Filter", part.Description);
        Assert.Equal(tenant, part.TenantId);
        Assert.Throws<ArgumentException>(() => new StockLocation(tenant, Guid.Empty));
        Assert.Throws<ArgumentException>(() => new StockBalance(tenant, part.Id, Guid.Empty));
        Assert.Throws<StockValidationException>(() => StockRules.Text(new string('x', 101), "reference", 100));
        Assert.Throws<StockValidationException>(() => StockRules.Text("  ", "reason", 500));
    }

    [Theory]
    [InlineData(-11, 0, 0)]
    [InlineData(0, -3, 0)]
    [InlineData(0, 0, -2)]
    [InlineData(0, 9, 0)]
    [InlineData(0, 0, 9)]
    [InlineData(1000000000, 0, 0)]
    public void InvalidBalanceChangeIsAtomic(int hand, int reserved, int damaged)
    {
        var b = new StockBalance(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        b.Apply(10, 2, 1);
        Assert.Throws<StockConflictException>(() => b.Apply(hand, reserved, damaged));
        Assert.Equal((10m, 2m, 1m, 7m), (b.OnHand, b.Reserved, b.Damaged, b.Available));
    }

    [Fact]
    public void ReservationReleaseAndDamagedWriteOffPreserveAvailability()
    {
        var tenant = Guid.NewGuid(); var b = new StockBalance(tenant, Guid.NewGuid(), Guid.NewGuid());
        b.Apply(10, 0, 3); b.Apply(0, 5, 0);
        var r = new StockReservation(tenant, b.Id, Guid.NewGuid(), 5);
        Assert.Equal(2m, b.Available);
        r.Release(); b.Apply(0, -r.Quantity, 0);
        Assert.Equal(7m, b.Available);
        var a = new StockAdjustment(tenant, b.Id, -2, true, "Damaged", Guid.NewGuid(), DateTime.UnixEpoch, "v");
        a.Approve(Guid.NewGuid(), DateTime.UnixEpoch); b.Apply(a.Delta, 0, a.Delta);
        Assert.Equal((8m, 0m, 1m, 7m), (b.OnHand, b.Reserved, b.Damaged, b.Available));
        Assert.Throws<StockConflictException>(r.Release);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("short")]
    [InlineData("bad key with spaces")]
    public async Task InvalidReplayKeysNeverReachRepository(string? key)
    {
        var store = new RecordingStore(); var service = new StockService(store, new Actor());
        await Assert.ThrowsAsync<StockValidationException>(() => service.ExecuteAsync(new("part", Key: key), default));
        Assert.Empty(store.Calls);
    }

    [Theory]
    [InlineData("reserve")]
    [InlineData("release")]
    [InlineData("adjust")]
    [InlineData("approve")]
    public async Task VersionRequiredBeforePersistence(string action)
    {
        var store = new RecordingStore(); var service = new StockService(store, new Actor());
        await Assert.ThrowsAsync<StockValidationException>(() => service.ExecuteAsync(
            new(action, Quantity: 1, Reason: "count", Version: "AA==", Key: new string('a', 16)), default));
        Assert.Empty(store.Calls);
    }

    [Fact]
    public async Task CommandsPassActorAndCancellationAndDoNotSwallowConflicts()
    {
        var store = new RecordingStore(); var actor = new Actor(); var service = new StockService(store, actor);
        using var cts = new CancellationTokenSource();
        var command = new StockCommand("receipt", Quantity: 1, Reference: "DELIVERY", Key: new string('a', 16));
        await service.ExecuteAsync(command, cts.Token);
        Assert.Equal((command, actor.EmployeeId, cts.Token), Assert.Single(store.Calls));
        store.Fail = true;
        await Assert.ThrowsAsync<StockConflictException>(() => service.ExecuteAsync(command, cts.Token));
    }

    [Fact]
    public void EfModelEnforcesTenantKeysVersionsAndRestrictedRelationships()
    {
        using var db = new AutoCare360DbContext(new DbContextOptionsBuilder<AutoCare360DbContext>().UseSqlServer().Options, new Scope(Guid.NewGuid()));
        var part = db.Model.FindEntityType(typeof(StockPart))!;
        Assert.Contains(part.GetIndexes(), x => x.IsUnique && x.Properties.Select(p => p.Name).SequenceEqual(["TenantId", "Sku"]));
        var balance = db.Model.FindEntityType(typeof(StockBalance))!;
        Assert.True(balance.FindProperty(nameof(StockBalance.RowVersion))!.IsConcurrencyToken);
        Assert.Contains(balance.GetIndexes(), x => x.IsUnique && x.Properties.Select(p => p.Name).SequenceEqual(["TenantId", "PartId", "LocationId"]));
        var design = db.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(StockBalance))!;
        Assert.Contains(design.GetCheckConstraints(), x => x.Name == "CK_StockBalances_Quantities");
        foreach (var type in new[] { typeof(StockLocation), typeof(StockBalance), typeof(StockReservation), typeof(StockAdjustment), typeof(StockMovement) })
        {
            var entity = db.Model.FindEntityType(type)!;
            Assert.NotEmpty(entity.GetDeclaredQueryFilters());
            Assert.All(entity.GetForeignKeys(), fk => {
                Assert.Equal(DeleteBehavior.Restrict, fk.DeleteBehavior);
                Assert.Equal("TenantId", fk.Properties[0].Name);
            });
        }
        var reservation = db.Model.FindEntityType(typeof(StockReservation))!;
        Assert.Contains(reservation.GetForeignKeys(), fk => fk.PrincipalEntityType.ClrType == typeof(RepairOrder) &&
            fk.Properties.Select(p => p.Name).SequenceEqual(["TenantId", "OrderId"]));
    }

    [Fact]
    public void ForeignTrackedInventoryAndMovementEditsFailBeforeSql()
    {
        var tenant = Guid.NewGuid();
        using var db = new AutoCare360DbContext(new DbContextOptionsBuilder<AutoCare360DbContext>().UseSqlServer().Options, new Scope(tenant));
        db.Add(new StockPart(Guid.NewGuid(), "ABC", "Part", "each"));
        Assert.Throws<TenantContextUnavailableException>(() => db.SaveChanges());
        using var other = new AutoCare360DbContext(new DbContextOptionsBuilder<AutoCare360DbContext>().UseSqlServer().Options, new Scope(tenant));
        var movement = new StockMovement(tenant, Guid.NewGuid(), "receipt", 1, Guid.NewGuid(), DateTime.UnixEpoch, "REF");
        other.Attach(movement); other.Entry(movement).State = EntityState.Modified;
        Assert.Throws<InvalidOperationException>(() => other.SaveChanges());
    }

    [Fact]
    public void ScopedReadQueriesFailClosedWithoutTenant()
    {
        var id = Guid.NewGuid();
        using var db = new AutoCare360DbContext(new DbContextOptionsBuilder<AutoCare360DbContext>().UseSqlServer().Options, new Scope(id));
        foreach (var sql in new[] { db.Set<StockPart>().ToQueryString(), db.Set<StockReservation>().ToQueryString(), db.Set<StockMovement>().ToQueryString() })
            Assert.Contains(id.ToString(), sql, StringComparison.OrdinalIgnoreCase);
        using var unscoped = new AutoCare360DbContext(new DbContextOptionsBuilder<AutoCare360DbContext>().UseSqlServer().Options);
        Assert.Contains("WHERE", unscoped.Set<StockBalance>().ToQueryString());
    }

    [Theory]
    [InlineData("Parts", "inventory.read")]
    [InlineData("Location", "inventory.read")]
    [InlineData("Balances", "inventory.read")]
    [InlineData("Orders", "inventory.reserve")]
    [InlineData("Reservations", "inventory.reserve")]
    [InlineData("History", "inventory.history")]
    [InlineData("Adjustments", "inventory.history")]
    public void ReadEndpointsRequireNamedPermission(string method, string permission)
    {
        var action = typeof(AutoCare360.Api.Controllers.InventoryController).GetMethod(method)!;
        var authorization = Assert.Single(action.GetCustomAttributes(typeof(Microsoft.AspNetCore.Authorization.AuthorizeAttribute), true)
            .Cast<Microsoft.AspNetCore.Authorization.AuthorizeAttribute>());
        Assert.Equal(permission, authorization.Policy);
    }

    [Fact]
    public void ApprovalCannotPostWithoutASeparateActorAndMovementHasNoPublicSetters()
    {
        var actor = Guid.NewGuid();
        var adjustment = new StockAdjustment(Guid.NewGuid(), Guid.NewGuid(), -1, false, "Write-off", actor, DateTime.UnixEpoch, "v");
        Assert.Throws<StockConflictException>(() => adjustment.Approve(actor, DateTime.UnixEpoch));
        Assert.Null(adjustment.ApprovedBy);
        foreach (var property in typeof(StockMovement).GetProperties())
            Assert.False(property.SetMethod?.IsPublic ?? false);
    }

    private sealed record Scope(Guid TenantId) : ICurrentTenant;
    private sealed class Actor : ICurrentActor { public Guid EmployeeId { get; } = Guid.NewGuid(); }
    private sealed class RecordingStore : IStockRepository
    {
        public List<(StockCommand, Guid, CancellationToken)> Calls { get; } = [];
        public bool Fail { get; set; }
        public Task<StockResult> ExecuteAsync(StockCommand c, Guid actor, CancellationToken ct)
        {
            Calls.Add((c, actor, ct));
            return Fail ? Task.FromException<StockResult>(new StockConflictException("Conflict")) : Task.FromResult(new StockResult());
        }
        public Task<StockPage<StockPartDto>> PartsAsync(int p,int s,string? q,CancellationToken ct) => throw new NotSupportedException();
        public Task<StockPage<StockOrderDto>> OrdersAsync(int p,int s,CancellationToken ct) => throw new NotSupportedException();
        public Task<StockPage<StockReservationDto>> ReservationsAsync(int p,int s,CancellationToken ct) => throw new NotSupportedException();
        public Task<StockLocationDto?> LocationAsync(CancellationToken ct) => throw new NotSupportedException();
        public Task<StockPage<StockBalanceDto>> BalancesAsync(int p,int s,CancellationToken ct) => throw new NotSupportedException();
        public Task<StockPage<StockAdjustmentDto>> AdjustmentsAsync(int p,int s,CancellationToken ct) => throw new NotSupportedException();
        public Task<StockPage<StockMovementDto>> HistoryAsync(int p,int s,CancellationToken ct) => throw new NotSupportedException();
    }
}
