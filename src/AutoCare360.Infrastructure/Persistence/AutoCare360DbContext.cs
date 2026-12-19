using AutoCare360.Domain.Claims;
using AutoCare360.Domain.Inventory;
using AutoCare360.Domain.Estimates;
using AutoCare360.Domain.Customers;
using AutoCare360.Domain.Service;
using AutoCare360.Domain.Vehicles;
using AutoCare360.Domain.Users;
using AutoCare360.Domain.Common;
using AutoCare360.Application.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace AutoCare360.Infrastructure.Persistence;

public sealed class AutoCare360DbContext : DbContext
{
    private readonly ICurrentTenant? _tenant;

    public AutoCare360DbContext(DbContextOptions<AutoCare360DbContext> options, ICurrentTenant? tenant = null)
        : base(options) => _tenant = tenant;

    private Guid? ScopedTenantId
    {
        get
        {
            try { return _tenant?.TenantId; }
            catch (TenantContextUnavailableException) { return null; }
        }
    }

    public DbSet<Customer> Customers => Set<Customer>();
    public DbSet<Vehicle> Vehicles => Set<Vehicle>();
    public DbSet<ServiceRequest> ServiceRequests => Set<ServiceRequest>();
    public DbSet<UserAccount> Users => Set<UserAccount>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(AutoCare360DbContext).Assembly);
        modelBuilder.Entity<Customer>().HasQueryFilter(row => ScopedTenantId != null && row.TenantId == ScopedTenantId);
        modelBuilder.Entity<Vehicle>().HasQueryFilter(row => ScopedTenantId != null && row.TenantId == ScopedTenantId);
        modelBuilder.Entity<ServiceRequest>().HasQueryFilter(row => ScopedTenantId != null && row.TenantId == ScopedTenantId);
        modelBuilder.Entity<RepairOrder>().HasQueryFilter(row => ScopedTenantId != null && row.TenantId == ScopedTenantId);
        modelBuilder.Entity<InsuranceClaim>().HasQueryFilter(row => ScopedTenantId != null && row.TenantId == ScopedTenantId);
        modelBuilder.Entity<Estimate>().HasQueryFilter(row => ScopedTenantId != null && row.TenantId == ScopedTenantId);
        modelBuilder.Entity<StockPart>().HasQueryFilter(row => ScopedTenantId != null && row.TenantId == ScopedTenantId);
        modelBuilder.Entity<StockLocation>().HasQueryFilter(row => ScopedTenantId != null && row.TenantId == ScopedTenantId);
        modelBuilder.Entity<StockBalance>().HasQueryFilter(row => ScopedTenantId != null && row.TenantId == ScopedTenantId);
        modelBuilder.Entity<StockReservation>().HasQueryFilter(row => ScopedTenantId != null && row.TenantId == ScopedTenantId);
        modelBuilder.Entity<StockAdjustment>().HasQueryFilter(row => ScopedTenantId != null && row.TenantId == ScopedTenantId);
        modelBuilder.Entity<StockMovement>().HasQueryFilter(row => ScopedTenantId != null && row.TenantId == ScopedTenantId);
        modelBuilder.Entity<StockReplay>().HasQueryFilter(row => ScopedTenantId != null && row.TenantId == ScopedTenantId);
        base.OnModelCreating(modelBuilder);
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        VerifyOperationalWrites();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        VerifyOperationalWrites();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    private void VerifyOperationalWrites()
    {
        if (ChangeTracker.Entries<StockMovement>().Any(e => e.State is EntityState.Modified or EntityState.Deleted))
            throw new InvalidOperationException("Posted stock movements are immutable.");
        foreach (var entry in ChangeTracker.Entries<ITenantOwned>()
                     .Where(entry => entry.State is EntityState.Added or EntityState.Modified or EntityState.Deleted))
        {
            var tenant = ScopedTenantId;
            var ownership = entry.Property<Guid?>(nameof(ITenantOwned.TenantId));
            if (tenant is null || tenant == Guid.Empty || ownership.CurrentValue != tenant ||
                (entry.State != EntityState.Added && (ownership.OriginalValue != tenant || ownership.IsModified)))
                throw new TenantContextUnavailableException();
        }
    }
}
