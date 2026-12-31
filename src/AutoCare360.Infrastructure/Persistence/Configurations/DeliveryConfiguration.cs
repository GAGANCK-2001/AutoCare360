using AutoCare360.Domain.Billing;
using AutoCare360.Domain.Estimates;
using AutoCare360.Domain.Delivery;
using AutoCare360.Domain.Service;
using AutoCare360.Domain.Users;
using AutoCare360.Domain.WorkExecution;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace AutoCare360.Infrastructure.Persistence.Configurations;

public sealed class DeliveryConfiguration : IEntityTypeConfiguration<VehicleDelivery>
{
    public void Configure(EntityTypeBuilder<VehicleDelivery> b)
    {
        b.ToTable("VehicleDeliveries"); b.HasKey(x => x.Id); b.HasAlternateKey(x => new { x.TenantId, x.Id });
        b.Property(x => x.TenantId).IsRequired(); b.Property(x => x.RowVersion).IsRowVersion();
        b.Property(x => x.State).HasConversion<string>().HasMaxLength(16);
        b.Property(x => x.SourceVersion).HasMaxLength(64).IsRequired();
        b.HasIndex(x => new { x.TenantId, x.OrderId }).IsUnique();
        b.HasOne<RepairOrder>().WithMany().HasForeignKey(x => new { x.TenantId, x.OrderId }).HasPrincipalKey(x => new { x.TenantId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<WorkExecution>().WithMany().HasForeignKey(x => new { x.TenantId, x.ExecutionId }).HasPrincipalKey(x => new { x.TenantId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Invoice>().WithMany().HasForeignKey(x => new { x.TenantId, x.InvoiceId }).HasPrincipalKey(x => new { x.TenantId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<WorkAuthorization>().WithMany().HasForeignKey(x => new { x.TenantId, x.ExecutionId, x.AuthorizationId }).HasPrincipalKey(x => new { x.TenantId, x.ExecutionId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<EstimateRevision>().WithMany().HasForeignKey(x => new { x.TenantId, x.EstimateId, x.RevisionId }).HasPrincipalKey(x => new { x.TenantId, x.EstimateId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<GarageActorRecord>().WithMany().HasForeignKey(x => new { x.TenantId, x.PreparedBy }).HasPrincipalKey(x => new { x.TenantId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<GarageActorRecord>().WithMany().HasForeignKey(x => new { x.TenantId, x.CompletedBy }).HasPrincipalKey(x => new { x.TenantId, x.Id }).OnDelete(DeleteBehavior.Restrict);
    }
}
public sealed class DeliveryEventConfiguration : IEntityTypeConfiguration<DeliveryEvent>
{
    public void Configure(EntityTypeBuilder<DeliveryEvent> b)
    {
        b.ToTable("VehicleDeliveryEvents"); b.HasKey(x => x.Id); b.Property(x => x.TenantId).IsRequired();
        b.Property(x => x.Action).HasMaxLength(16); b.Property(x => x.Reason).HasMaxLength(500);
        b.HasOne<VehicleDelivery>().WithMany().HasForeignKey(x => new { x.TenantId, x.DeliveryId }).HasPrincipalKey(x => new { x.TenantId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<GarageActorRecord>().WithMany().HasForeignKey(x => new { x.TenantId, x.ActorId }).HasPrincipalKey(x => new { x.TenantId, x.Id }).OnDelete(DeleteBehavior.Restrict);
    }
}
public sealed class DeliveryReplayConfiguration : IEntityTypeConfiguration<DeliveryReplay>
{
    public void Configure(EntityTypeBuilder<DeliveryReplay> b)
    {
        b.ToTable("VehicleDeliveryReplays"); b.HasKey(x => new { x.TenantId, x.ActorId, x.Key });
        b.Property(x => x.Key).HasMaxLength(128).UseCollation("Latin1_General_100_BIN2");
        b.Property(x => x.Fingerprint).HasMaxLength(64);
        b.HasOne<GarageActorRecord>().WithMany().HasForeignKey(x => new { x.TenantId, x.ActorId }).HasPrincipalKey(x => new { x.TenantId, x.Id }).OnDelete(DeleteBehavior.Restrict);
    }
}
