using AutoCare360.Application.Tenancy;
using AutoCare360.Domain.Customers;
using AutoCare360.Domain.Users;
using AutoCare360.Domain.Vehicles;
using AutoCare360.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace AutoCare360.Domain.Tests;

public sealed class TenantAuthorizationTests
{
    [Theory]
    [InlineData("administrator", "workspace.read,account.self,customers.read,customers.write,customers.delete,vehicles.read,vehicles.write,vehicles.delete,users.read,users.manage,users.assign_role,users.recover,service-requests.read,service-requests.write,service-requests.schedule,service-requests.check-in,service-requests.cancel,repair-orders.read,repair-orders.convert,estimates.read,estimates.draft,estimates.submit,estimates.decide,estimates.cancel")]
    [InlineData("workshop-manager", "workspace.read,account.self,customers.read,customers.write,vehicles.read,vehicles.write,service-requests.read,service-requests.write,service-requests.schedule,service-requests.check-in,service-requests.cancel,repair-orders.read,repair-orders.convert,estimates.read,estimates.draft,estimates.submit,estimates.decide,estimates.cancel,claims.read,claims.create,claims.write,claims.submit,claims.amend,claims.review,claims.decide,claims.close,inventory.read,inventory.history,inventory.reserve,inventory.adjust-approve,work-execution.read,work-execution.assign,work-execution.authorize,work-execution.progress,work-execution.record,work-execution.correct,work-execution.inspect,work-execution.close,work-execution.cancel,work-execution.issue,work-execution.return,billing.read,billing.draft,billing.issue,vehicle-delivery.read,vehicle-delivery.prepare,vehicle-delivery.complete,vehicle-delivery.cancel,service-history.read")]
    [InlineData("service-advisor", "workspace.read,account.self,customers.read,customers.write,vehicles.read,vehicles.write,service-requests.read,service-requests.write,service-requests.schedule,service-requests.check-in,service-requests.cancel,repair-orders.read,repair-orders.convert,estimates.read,estimates.draft,estimates.submit")]
    [InlineData("technician", "workspace.read,account.self,work-execution.read,work-execution.progress,work-execution.record")]
    [InlineData("claims-officer", "workspace.read,account.self,claims.read,claims.create,claims.write,claims.submit,claims.amend,claims.decide")]
    [InlineData("inventory-manager", "workspace.read,account.self,inventory.read,inventory.history,inventory.catalog,inventory.receive,inventory.reserve,inventory.adjust")]
    [InlineData("accountant", "workspace.read,account.self,billing.read,payments.read,payments.record,payments.reverse")]
    [InlineData("unknown", "")]
    public void ApprovedMatrixDeniesAllUnlistedGrants(string role, string expected)
    {
        var grants = expected.Split(',', StringSplitOptions.RemoveEmptyEntries);
        foreach (var permission in RoleCatalog.KnownPermissions.Concat(new[] { "audit.read", "unknown" }))
            Assert.Equal(grants.Contains(permission), RoleCatalog.Grants(role, permission));
    }

    [Fact]
    public void MultipleRolesGrantTheUnionWithoutGrantingUnknownPermissions()
    {
        var grants = RoleCatalog.PermissionsFor(["technician", "service-advisor", "unknown"]);
        Assert.Equal(RoleCatalog.PermissionsFor(["service-advisor"]).Concat(RoleCatalog.PermissionsFor(["technician"]).Where(p => !RoleCatalog.PermissionsFor(["service-advisor"]).Contains(p))), grants);
        Assert.DoesNotContain("users.manage", grants);
        Assert.DoesNotContain("vehicles.delete", grants);
        Assert.Empty(RoleCatalog.PermissionsFor([]));
    }

    [Fact]
    public void MissingTenantAndForeignTrackedEntitiesFailBeforeOpeningSql()
    {
        using var unscoped = new AutoCare360DbContext(Options());
        unscoped.Customers.Add(new Customer(TestTenant.Id, "Test", "User", "test@example.test", "555-0101"));
        Assert.Throws<TenantContextUnavailableException>(() => unscoped.SaveChanges());

        using var scoped = new AutoCare360DbContext(Options(), TestTenant.Instance);
        scoped.Vehicles.Add(new Vehicle(Guid.NewGuid(), Guid.NewGuid(), "TEST", "Test", "Car", 2024));
        Assert.Throws<TenantContextUnavailableException>(() => scoped.SaveChanges());
    }

    [Fact]
    public void TrackedTenantChangesFailAndUpdatesUseTenantConcurrencyToken()
    {
        using var scoped = new AutoCare360DbContext(Options(), TestTenant.Instance);
        var customer = new Customer(TestTenant.Id, "Test", "User", "test@example.test", "555-0101");
        scoped.Attach(customer);
        var ownership = scoped.Entry(customer).Property(x => x.TenantId);
        Assert.True(ownership.Metadata.IsConcurrencyToken);
        ownership.CurrentValue = Guid.NewGuid();
        Assert.Throws<TenantContextUnavailableException>(() => scoped.SaveChanges());
    }

    [Fact]
    public void CustomerAndVehicleQueriesUseAContextScopedTenant()
    {
        using var db = new AutoCare360DbContext(Options(), TestTenant.Instance);
        Assert.Contains("TenantId", db.Customers.ToQueryString());
        Assert.Contains(TestTenant.Id.ToString(), db.Customers.ToQueryString(), StringComparison.OrdinalIgnoreCase);
        Assert.Contains(TestTenant.Id.ToString(), db.Vehicles.ToQueryString(), StringComparison.OrdinalIgnoreCase);
        using var other = new AutoCare360DbContext(Options(), new OtherTenant(Guid.NewGuid()));
        Assert.DoesNotContain(TestTenant.Id.ToString(), other.Customers.ToQueryString(), StringComparison.OrdinalIgnoreCase);
    }

    private static DbContextOptions<AutoCare360DbContext> Options() =>
        new DbContextOptionsBuilder<AutoCare360DbContext>().UseSqlServer().Options;

    private sealed record OtherTenant(Guid TenantId) : ICurrentTenant;
}
