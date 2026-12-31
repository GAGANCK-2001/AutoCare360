using AutoCare360.Domain.Billing;
using AutoCare360.Domain.Delivery;
using AutoCare360.Domain.WorkExecution;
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
        modelBuilder.Entity<GarageActorRecord>().HasQueryFilter(row => ScopedTenantId != null && row.TenantId == ScopedTenantId);
        modelBuilder.Entity<PlatformOperationAuditRecord>().HasQueryFilter(row => ScopedTenantId != null && row.TenantId == ScopedTenantId);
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
        modelBuilder.Entity<WorkExecution>().HasQueryFilter(row => ScopedTenantId != null && row.TenantId == ScopedTenantId);
        modelBuilder.Entity<WorkAuthorization>().HasQueryFilter(row => ScopedTenantId != null && row.TenantId == ScopedTenantId);
        modelBuilder.Entity<WorkAssignment>().HasQueryFilter(row => ScopedTenantId != null && row.TenantId == ScopedTenantId);
        modelBuilder.Entity<WorkTask>().HasQueryFilter(row => ScopedTenantId != null && row.TenantId == ScopedTenantId);
        modelBuilder.Entity<WorkRecord>().HasQueryFilter(row => ScopedTenantId != null && row.TenantId == ScopedTenantId);
        modelBuilder.Entity<WorkEvent>().HasQueryFilter(row => ScopedTenantId != null && row.TenantId == ScopedTenantId);
        modelBuilder.Entity<WorkStockEntry>().HasQueryFilter(row => ScopedTenantId != null && row.TenantId == ScopedTenantId);
        modelBuilder.Entity<WorkReplay>().HasQueryFilter(row => ScopedTenantId != null && row.TenantId == ScopedTenantId);
        foreach (var type in new[] { typeof(WorkExecution), typeof(WorkAuthorization), typeof(WorkAssignment),
            typeof(WorkTask), typeof(WorkRecord), typeof(WorkEvent), typeof(WorkStockEntry), typeof(WorkReplay) })
            modelBuilder.Entity(type).Property<Guid?>("TenantId").IsRequired();
        modelBuilder.Entity<Invoice>().HasQueryFilter(x => ScopedTenantId != null && x.TenantId == ScopedTenantId);
        modelBuilder.Entity<Payment>().HasQueryFilter(x => ScopedTenantId != null && x.TenantId == ScopedTenantId);
        modelBuilder.Entity<PaymentReversal>().HasQueryFilter(x => ScopedTenantId != null && x.TenantId == ScopedTenantId);
        modelBuilder.Entity<BillingEvent>().HasQueryFilter(x => ScopedTenantId != null && x.TenantId == ScopedTenantId);
        modelBuilder.Entity<InvoiceSourceLink>().HasQueryFilter(x => ScopedTenantId != null && x.TenantId == ScopedTenantId);
        modelBuilder.Entity<BillingReplay>().HasQueryFilter(x => ScopedTenantId != null && x.TenantId == ScopedTenantId);
        modelBuilder.Entity<VehicleDelivery>().HasQueryFilter(x => ScopedTenantId != null && x.TenantId == ScopedTenantId);
        modelBuilder.Entity<DeliveryEvent>().HasQueryFilter(x => ScopedTenantId != null && x.TenantId == ScopedTenantId);
        modelBuilder.Entity<DeliveryReplay>().HasQueryFilter(x => ScopedTenantId != null && x.TenantId == ScopedTenantId);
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
        if (ChangeTracker.Entries<PlatformAuditRecord>().Any(e => e.State is EntityState.Modified or EntityState.Deleted))
            throw new InvalidOperationException("Platform access audit history is immutable.");
        foreach (var session in ChangeTracker.Entries<PlatformSessionRecord>())
        {
            if (session.State == EntityState.Deleted || session.State == EntityState.Modified &&
                (session.Property(x => x.RevokedAt).OriginalValue is not null || session.Property(x => x.RevokedAt).CurrentValue is null ||
                 session.Properties.Any(p => p.IsModified && p.Metadata.Name != nameof(PlatformSessionRecord.RevokedAt))))
                throw new InvalidOperationException("Platform session identity and revocation history are immutable.");
        }
        if (ChangeTracker.Entries<GarageActorRecord>().Any(e => e.State is EntityState.Modified or EntityState.Deleted))
            throw new InvalidOperationException("Garage actor attribution is immutable.");
        if (ChangeTracker.Entries<PlatformOperationAuditRecord>().Any(e => e.State is EntityState.Modified or EntityState.Deleted))
            throw new InvalidOperationException("Platform operation audit history is immutable.");
        if (ChangeTracker.Entries().Any(e => e.State is EntityState.Modified or EntityState.Deleted && e.Entity is DeliveryEvent or DeliveryReplay))
            throw new InvalidOperationException("Delivery history is immutable.");
        if (ChangeTracker.Entries<StockMovement>().Any(e => e.State is EntityState.Modified or EntityState.Deleted))
            throw new InvalidOperationException("Posted stock movements are immutable.");
        if (ChangeTracker.Entries().Any(e => e.State is EntityState.Modified or EntityState.Deleted && e.Entity is WorkAuthorization or WorkAssignment or WorkRecord or WorkEvent or WorkStockEntry or WorkReplay))
            throw new InvalidOperationException("Work history is immutable.");
        if (ChangeTracker.Entries().Any(e => e.State is EntityState.Modified or EntityState.Deleted && e.Entity is Payment or PaymentReversal or BillingEvent or BillingReplay or InvoiceSourceLink)) throw new InvalidOperationException("Financial history is immutable.");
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
