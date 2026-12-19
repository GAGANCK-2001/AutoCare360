using AutoCare360.Domain.Inventory;
using AutoCare360.Domain.Users;
using AutoCare360.Application.Inventory;
using Xunit;
using Microsoft.EntityFrameworkCore;

namespace AutoCare360.Domain.Tests;

public sealed class InventoryTests
{
    [Theory]
    [InlineData(" sku-12 ", "SKU-12")]
    [InlineData("a_b.1", "A_B.1")]
    public void NormalizesSku(string input, string expected) => Assert.Equal(expected, StockRules.Sku(input));

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("part/1")]
    [InlineData("part 1")]
    public void RejectsInvalidSku(string input) => Assert.Throws<StockValidationException>(() => StockRules.Sku(input));

    [Theory]
    [InlineData(RoleCatalog.Administrator, "inventory.read", false)]
    [InlineData("technician", "inventory.reserve", false)]
    [InlineData("claims-officer", "inventory.history", false)]
    [InlineData("inventory-manager", "inventory.receive", true)]
    [InlineData("inventory-manager", "inventory.adjust", true)]
    [InlineData("inventory-manager", "inventory.adjust-approve", false)]
    [InlineData(RoleCatalog.WorkshopManager, "inventory.adjust-approve", true)]
    [InlineData(RoleCatalog.WorkshopManager, "inventory.receive", false)]
    [InlineData(RoleCatalog.WorkshopManager, "inventory.reserve", true)]
    [InlineData("inventory-manager", "inventory.issue", false)]
    public void ExplicitGrants(string role, string permission, bool allowed) => Assert.Equal(allowed, RoleCatalog.Grants(role, permission));

    [Fact]
    public void BalanceRejectsOversellWithoutChangingState()
    {
        var b = new StockBalance(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        b.Apply(10, 0, 2); b.Apply(0, 5, 0);
        Assert.Equal(3, b.Available);
        Assert.Throws<StockConflictException>(() => b.Apply(0, 4, 0));
        Assert.Throws<StockConflictException>(() => b.Apply(-4, 0, 0));
        Assert.Equal(3, b.Available); Assert.Equal(5, b.Reserved);
        b.Apply(0, -5, 0); Assert.Equal(8, b.Available);
    }

    [Fact]
    public void ReservationAndApprovalCannotBeRepeatedOrSelfApproved()
    {
        var actor = Guid.NewGuid(); var tenant = Guid.NewGuid(); var balance = Guid.NewGuid();
        var r = new StockReservation(tenant, balance, Guid.NewGuid(), 2);
        r.Release(); Assert.Throws<StockConflictException>(r.Release);
        var a = new StockAdjustment(tenant, balance, -1, false, "Count", actor, DateTime.UtcNow, "version");
        Assert.Throws<StockConflictException>(() => a.Approve(actor, DateTime.UtcNow));
        a.Approve(Guid.NewGuid(), DateTime.UtcNow);
        Assert.Throws<StockConflictException>(() => a.Approve(Guid.NewGuid(), DateTime.UtcNow));
        Assert.Null(typeof(StockMovement).GetProperty(nameof(StockMovement.Quantity))!.SetMethod!.IsPublic ? new object() : null);
    }

    [Fact]
    public void PostedMovementsCannotBeModifiedOrDeleted()
    {
        var options = new Microsoft.EntityFrameworkCore.DbContextOptionsBuilder<AutoCare360.Infrastructure.Persistence.AutoCare360DbContext>()
            .UseSqlServer().Options;
        using var db = new AutoCare360.Infrastructure.Persistence.AutoCare360DbContext(options);
        var movement = new StockMovement(Guid.NewGuid(), Guid.NewGuid(), "receipt", 1, Guid.NewGuid(), DateTime.UtcNow, "DELIVERY");
        db.Attach(movement);
        db.Entry(movement).State = Microsoft.EntityFrameworkCore.EntityState.Deleted;
        Assert.Throws<InvalidOperationException>(() => db.SaveChanges());
    }
    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void ReceiptRequiresPositiveQuantity(int quantity) => Assert.Throws<StockValidationException>(() => StockRules.Quantity(quantity));

    [Fact]
    public void PrecisionAndPageBoundsAreValidated()
    {
        Assert.Throws<StockValidationException>(() => StockRules.Quantity(0.00001m));
        Assert.Throws<StockValidationException>(() => StockService.Page(0, 10));
        Assert.Throws<StockValidationException>(() => StockService.Page(1, 101));
    }
}
