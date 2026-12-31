using AutoCare360.Domain.Service;
using AutoCare360.Domain.Users;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace AutoCare360.Infrastructure.Persistence.Configurations;

public sealed class RepairOrderConfiguration : IEntityTypeConfiguration<RepairOrder>
{
    public void Configure(EntityTypeBuilder<RepairOrder> b)
    {
        b.ToTable("RepairOrders");
        b.HasKey(x => x.Id);
        b.HasAlternateKey(x => new { x.TenantId, x.Id });
        b.Ignore(x => x.OrderNumber);
        b.Ignore(x => x.SourceRequestNumberText);
        b.Property(x => x.RowVersion).IsRowVersion();
        b.Property(x => x.ReportedConcerns).HasMaxLength(2000).IsRequired();
        b.Property(x => x.Notes).HasMaxLength(2000);
        b.HasIndex(x => new { x.TenantId, x.Number }).IsUnique();
        b.HasIndex(x => new { x.TenantId, x.SourceRequestId }).IsUnique();
        b.HasOne<ServiceRequest>().WithMany()
            .HasForeignKey(x => new { x.TenantId, x.SourceRequestId, x.CustomerId, x.VehicleId })
            .HasPrincipalKey(x => new { x.TenantId, x.Id, x.CustomerId, x.VehicleId }).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<GarageActorRecord>().WithMany().HasForeignKey(x => new { x.TenantId, x.CreatedById })
            .HasPrincipalKey(x => new { x.TenantId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        b.HasMany(x => x.Items).WithOne().HasForeignKey(x => new { x.TenantId, x.OrderId })
            .HasPrincipalKey(x => new { x.TenantId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        b.Navigation(x => x.Items).HasField("_items").UsePropertyAccessMode(PropertyAccessMode.Field);
    }
}
public sealed class RepairOrderItemConfiguration : IEntityTypeConfiguration<RepairOrderItem>
{
    public void Configure(EntityTypeBuilder<RepairOrderItem> b)
    {
        b.ToTable("RepairOrderItems");
        b.HasKey(x => x.Id);
        b.Property(x => x.Description).HasMaxLength(200).IsRequired();
        b.HasIndex(x => new { x.TenantId, x.OrderId, x.Position }).IsUnique();
    }
}
public sealed class RepairOrderCounterConfiguration : IEntityTypeConfiguration<RepairOrderCounter>
{
    public void Configure(EntityTypeBuilder<RepairOrderCounter> b)
    {
        b.ToTable("RepairOrderCounters");
        b.HasKey(x => x.TenantId);
        b.HasOne<Tenant>().WithMany().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Restrict);
    }
}
public sealed class ConversionReplayConfiguration : IEntityTypeConfiguration<ConversionReplay>
{
    public void Configure(EntityTypeBuilder<ConversionReplay> b)
    {
        b.ToTable("RepairOrderConversionReplays");
        b.HasKey(x => new { x.TenantId, x.ActorId, x.Key });
        b.Property(x => x.Key).HasMaxLength(128).UseCollation("Latin1_General_100_BIN2");
        b.Property(x => x.Fingerprint).HasMaxLength(64);
        b.HasIndex(x => x.ExpiresAtUtc);
        b.HasOne<RepairOrder>().WithMany().HasForeignKey(x => new { x.TenantId, x.OrderId })
            .HasPrincipalKey(x => new { x.TenantId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<GarageActorRecord>().WithMany().HasForeignKey(x => new { x.TenantId, x.ActorId })
            .HasPrincipalKey(x => new { x.TenantId, x.Id }).OnDelete(DeleteBehavior.Restrict);
    }
}
