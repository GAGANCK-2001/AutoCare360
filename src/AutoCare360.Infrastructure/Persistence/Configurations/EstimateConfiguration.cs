using AutoCare360.Domain.Estimates;
using AutoCare360.Domain.Service;
using AutoCare360.Domain.Users;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace AutoCare360.Infrastructure.Persistence.Configurations;

public sealed class EstimateConfiguration : IEntityTypeConfiguration<Estimate>
{
    public void Configure(EntityTypeBuilder<Estimate> b)
    {
        b.ToTable("Estimates"); b.HasKey(x => x.Id);
        b.HasAlternateKey(x => new { x.TenantId, x.Id });
        b.Ignore(x => x.EstimateNumber); b.Property(x => x.RowVersion).IsRowVersion();
        b.HasIndex(x => new { x.TenantId, x.Number }).IsUnique();
        b.HasIndex(x => new { x.TenantId, x.RepairOrderId }).IsUnique();
        b.HasOne<RepairOrder>().WithMany().HasForeignKey(x => new { x.TenantId, x.RepairOrderId })
            .HasPrincipalKey(x => new { x.TenantId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<GarageActorRecord>().WithMany().HasForeignKey(x => new { x.TenantId, x.CreatedById })
            .HasPrincipalKey(x => new { x.TenantId, x.Id }).OnDelete(DeleteBehavior.Restrict);
    }
}
public sealed class EstimateRevisionConfiguration : IEntityTypeConfiguration<EstimateRevision>
{
    public void Configure(EntityTypeBuilder<EstimateRevision> b)
    {
        b.ToTable("EstimateRevisions"); b.HasKey(x => x.Id);
        b.HasAlternateKey(x => new { x.TenantId, x.EstimateId, x.Id });
        b.HasIndex(x => new { x.TenantId, x.EstimateId, x.Sequence }).IsUnique();
        b.Property(x => x.SnapshotJson).IsRequired();
        b.Property(x => x.Net).HasPrecision(19, 4); b.Property(x => x.Tax).HasPrecision(19, 4);
        b.Property(x => x.Total).HasPrecision(19, 4);
        b.HasOne<Estimate>().WithMany().HasForeignKey(x => new { x.TenantId, x.EstimateId })
            .HasPrincipalKey(x => new { x.TenantId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<GarageActorRecord>().WithMany().HasForeignKey(x => new { x.TenantId, x.CreatedById })
            .HasPrincipalKey(x => new { x.TenantId, x.Id }).OnDelete(DeleteBehavior.Restrict);
    }
}
public sealed class EstimateEventConfiguration : IEntityTypeConfiguration<EstimateEvent>
{
    public void Configure(EntityTypeBuilder<EstimateEvent> b)
    {
        b.ToTable("EstimateEvents"); b.HasKey(x => x.Id);
        b.Property(x => x.Action).HasMaxLength(32).IsRequired();
        b.Property(x => x.Reason).HasMaxLength(500);
        b.Property(x => x.EvidenceReference).HasMaxLength(100);
        b.Property(x => x.EvidenceMethod).HasMaxLength(16);
        b.HasOne<EstimateRevision>().WithMany().HasForeignKey(x => new { x.TenantId, x.EstimateId, x.RevisionId })
            .HasPrincipalKey(x => new { x.TenantId, x.EstimateId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<GarageActorRecord>().WithMany().HasForeignKey(x => new { x.TenantId, x.ActorId })
            .HasPrincipalKey(x => new { x.TenantId, x.Id }).OnDelete(DeleteBehavior.Restrict);
    }
}
public sealed class EstimateCounterConfiguration : IEntityTypeConfiguration<EstimateCounter>
{
    public void Configure(EntityTypeBuilder<EstimateCounter> b)
    {
        b.ToTable("EstimateCounters"); b.HasKey(x => x.TenantId);
        b.HasOne<Tenant>().WithMany().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Restrict);
    }
}
public sealed class EstimateReplayConfiguration : IEntityTypeConfiguration<EstimateReplay>
{
    public void Configure(EntityTypeBuilder<EstimateReplay> b)
    {
        b.ToTable("EstimateReplays"); b.HasKey(x => new { x.TenantId, x.ActorId, x.Key });
        b.Property(x => x.Key).HasMaxLength(128).UseCollation("Latin1_General_100_BIN2");
        b.Property(x => x.Fingerprint).HasMaxLength(64).IsRequired();
        b.Property(x => x.Response).IsRequired();
        b.HasIndex(x => x.ExpiresAtUtc);
        b.HasOne<GarageActorRecord>().WithMany().HasForeignKey(x => new { x.TenantId, x.ActorId })
            .HasPrincipalKey(x => new { x.TenantId, x.Id }).OnDelete(DeleteBehavior.Restrict);
    }
}
