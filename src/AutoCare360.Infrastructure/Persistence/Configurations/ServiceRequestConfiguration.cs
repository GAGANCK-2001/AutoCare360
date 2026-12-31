using AutoCare360.Domain.Service;
using AutoCare360.Domain.Customers;
using AutoCare360.Domain.Users;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace AutoCare360.Infrastructure.Persistence.Configurations;

public sealed class ServiceRequestConfiguration : IEntityTypeConfiguration<ServiceRequest>
{
    public void Configure(EntityTypeBuilder<ServiceRequest> b)
    {
        b.ToTable("ServiceRequests");
        b.Ignore(x => x.RequestNumber);
        b.HasKey(x => x.Id);
        b.HasAlternateKey(x => new { x.TenantId, x.Id });
        b.Property(x => x.RowVersion).IsRowVersion();
        b.Property(x => x.ReportedConcerns).HasMaxLength(2000).IsRequired();
        b.Property(x => x.Notes).HasMaxLength(2000);
        b.Property(x => x.CancellationReason).HasMaxLength(500);
        b.Property(x => x.AppointmentTimeZone).HasMaxLength(100);
        b.HasIndex(x => new { x.TenantId, x.Number }).IsUnique().HasDatabaseName("UX_ServiceRequests_Tenant_Number");
        b.HasIndex(x => new { x.TenantId, x.Status, x.CreatedAtUtc, x.Id });
        b.HasIndex(x => new { x.TenantId, x.AppointmentUtc });
        b.HasIndex(x => new { x.TenantId, x.CustomerId });
        b.HasIndex(x => new { x.TenantId, x.VehicleId });
        b.HasOne<Tenant>().WithMany().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<GarageActorRecord>().WithMany().HasForeignKey(x => new { x.TenantId, x.CreatedById })
            .HasPrincipalKey(x => new { x.TenantId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<GarageActorRecord>().WithMany().HasForeignKey(x => new { x.TenantId, x.UpdatedById })
            .HasPrincipalKey(x => new { x.TenantId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        b.HasMany(x => x.Items).WithOne().HasForeignKey(x => new { x.TenantId, x.RequestId })
            .HasPrincipalKey(x => new { x.TenantId, x.Id }).OnDelete(DeleteBehavior.Cascade);
        b.Navigation(x => x.Items).HasField("_items").UsePropertyAccessMode(PropertyAccessMode.Field);
        b.HasMany(x => x.History).WithOne().HasForeignKey(x => new { x.TenantId, x.RequestId })
            .HasPrincipalKey(x => new { x.TenantId, x.Id }).OnDelete(DeleteBehavior.Cascade);
        b.Navigation(x => x.History).HasField("_history").UsePropertyAccessMode(PropertyAccessMode.Field);
    }
}
public sealed class RequestItemConfiguration : IEntityTypeConfiguration<RequestItem>
{
    public void Configure(EntityTypeBuilder<RequestItem> b)
    {
        b.ToTable("ServiceRequestItems");
        b.HasKey(x => x.Id);
        b.HasIndex(x => new { x.TenantId, x.RequestId, x.Position }).IsUnique();
        b.Property(x => x.Description).HasMaxLength(200).IsRequired();
    }
}
public sealed class RequestHistoryConfiguration : IEntityTypeConfiguration<RequestHistory>
{
    public void Configure(EntityTypeBuilder<RequestHistory> b)
    {
        b.ToTable("ServiceRequestHistory");
        b.Property(x => x.Action).HasMaxLength(32).IsRequired();
        b.HasOne<GarageActorRecord>().WithMany().HasForeignKey(x => new { x.TenantId, x.ActorId })
            .HasPrincipalKey(x => new { x.TenantId, x.Id }).OnDelete(DeleteBehavior.Restrict);
    }
}
public sealed class RequestCounterConfiguration : IEntityTypeConfiguration<RequestCounter>
{
    public void Configure(EntityTypeBuilder<RequestCounter> b)
    {
        b.ToTable("ServiceRequestCounters");
        b.HasKey(x => x.TenantId);
        b.HasOne<Tenant>().WithMany().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Restrict);
    }
}
public sealed class CreateReplayConfiguration : IEntityTypeConfiguration<CreateReplay>
{
    public void Configure(EntityTypeBuilder<CreateReplay> b)
    {
        b.ToTable("ServiceRequestReplays");
        b.HasKey(x => new { x.TenantId, x.ActorId, x.Key });
        b.Property(x => x.Key).HasMaxLength(128).UseCollation("Latin1_General_100_BIN2");
        b.Property(x => x.Fingerprint).HasMaxLength(64);
        b.HasIndex(x => x.ExpiresAtUtc);
        b.HasOne<ServiceRequest>().WithMany().HasForeignKey(x => new { x.TenantId, x.RequestId })
            .HasPrincipalKey(x => new { x.TenantId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<GarageActorRecord>().WithMany().HasForeignKey(x => new { x.TenantId, x.ActorId })
            .HasPrincipalKey(x => new { x.TenantId, x.Id }).OnDelete(DeleteBehavior.Restrict);
    }
}
