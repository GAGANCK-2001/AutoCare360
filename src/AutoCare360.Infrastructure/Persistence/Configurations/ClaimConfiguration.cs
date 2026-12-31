using AutoCare360.Domain.Claims;
using AutoCare360.Domain.Estimates;
using AutoCare360.Domain.Service;
using AutoCare360.Domain.Users;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace AutoCare360.Infrastructure.Persistence.Configurations;

public sealed class ClaimConfiguration : IEntityTypeConfiguration<InsuranceClaim>
{
    public void Configure(EntityTypeBuilder<InsuranceClaim> b)
    {
        b.ToTable("InsuranceClaims"); b.HasKey(x => x.Id);
        b.HasAlternateKey(x => new { x.TenantId, x.Id, x.RepairOrderId });
        b.Ignore(x => x.ClaimNumber); b.Property(x => x.RowVersion).IsRowVersion();
        b.Property(x => x.Summary).HasMaxLength(500).IsRequired(); b.Property(x => x.Insurer).HasMaxLength(100).IsRequired();
        b.HasIndex(x => new { x.TenantId, x.Number }).IsUnique();
        b.HasIndex(x => new { x.TenantId, x.RepairOrderId }).IsUnique();
        b.HasOne<RepairOrder>().WithMany().HasForeignKey(x => new { x.TenantId, x.RepairOrderId })
            .HasPrincipalKey(x => new { x.TenantId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Estimate>().WithMany().HasForeignKey(x => new { x.TenantId, x.RepairOrderId, x.EstimateId })
            .HasPrincipalKey(x => new { x.TenantId, x.RepairOrderId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<EstimateRevision>().WithMany().HasForeignKey(x => new { x.TenantId, x.EstimateId, x.RevisionId })
            .HasPrincipalKey(x => new { x.TenantId, x.EstimateId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<GarageActorRecord>().WithMany().HasForeignKey(x => new { x.TenantId, x.SubmittedById })
            .HasPrincipalKey(x => new { x.TenantId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<GarageActorRecord>().WithMany().HasForeignKey(x => new { x.TenantId, x.ReviewedById })
            .HasPrincipalKey(x => new { x.TenantId, x.Id }).OnDelete(DeleteBehavior.Restrict);
    }
}
public sealed class ClaimSubmissionConfiguration : IEntityTypeConfiguration<ClaimSubmission>
{
    public void Configure(EntityTypeBuilder<ClaimSubmission> b)
    {
        b.ToTable("ClaimSubmissions"); b.HasKey(x => x.Id);
        b.HasAlternateKey(x => new { x.TenantId, x.Id });
        b.HasIndex(x => new { x.TenantId, x.ClaimId, x.Sequence }).IsUnique();
        b.Property(x => x.Amount).HasPrecision(19,4);
        b.Property(x => x.Currency).HasMaxLength(3).IsRequired();
        b.Property(x => x.Recipient).HasMaxLength(100).IsRequired();
        b.Property(x => x.Scope).HasMaxLength(16).IsRequired();
        b.Property(x => x.Method).HasMaxLength(16).IsRequired();
        b.Property(x => x.EvidenceReference).HasMaxLength(100).IsRequired();
        b.HasOne<InsuranceClaim>().WithMany().HasForeignKey(x => new { x.TenantId, x.ClaimId, x.RepairOrderId })
            .HasPrincipalKey(x => new { x.TenantId, x.Id, x.RepairOrderId }).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Estimate>().WithMany().HasForeignKey(x => new { x.TenantId, x.RepairOrderId, x.EstimateId })
            .HasPrincipalKey(x => new { x.TenantId, x.RepairOrderId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<EstimateRevision>().WithMany().HasForeignKey(x => new { x.TenantId, x.EstimateId, x.RevisionId })
            .HasPrincipalKey(x => new { x.TenantId, x.EstimateId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Estimate>().WithMany().HasForeignKey(x => new { x.TenantId, x.RepairOrderId, x.EstimateId })
            .HasPrincipalKey(x => new { x.TenantId, x.RepairOrderId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<EstimateRevision>().WithMany().HasForeignKey(x => new { x.TenantId, x.EstimateId, x.RevisionId })
            .HasPrincipalKey(x => new { x.TenantId, x.EstimateId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<GarageActorRecord>().WithMany().HasForeignKey(x => new { x.TenantId, x.SubmittedById })
            .HasPrincipalKey(x => new { x.TenantId, x.Id }).OnDelete(DeleteBehavior.Restrict);
    }
}
public sealed class ClaimDecisionConfiguration : IEntityTypeConfiguration<ClaimDecision>
{
    public void Configure(EntityTypeBuilder<ClaimDecision> b)
    {
        b.ToTable("ClaimDecisions"); b.HasKey(x => x.Id);
        b.Property(x => x.Amount).HasPrecision(19,4); b.Property(x => x.Currency).HasMaxLength(3).IsRequired();
        b.Property(x => x.EvidenceReference).HasMaxLength(100).IsRequired(); b.Property(x => x.Reason).HasMaxLength(500);
        b.HasIndex(x => new { x.TenantId, x.SubmissionId }).IsUnique();
        b.HasOne<ClaimSubmission>().WithMany().HasForeignKey(x => new { x.TenantId, x.SubmissionId })
            .HasPrincipalKey(x => new { x.TenantId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<GarageActorRecord>().WithMany().HasForeignKey(x => new { x.TenantId, x.ActorId })
            .HasPrincipalKey(x => new { x.TenantId, x.Id }).OnDelete(DeleteBehavior.Restrict);
    }
}
public sealed class ClaimEventConfiguration : IEntityTypeConfiguration<InsuranceClaimEvent>
{
    public void Configure(EntityTypeBuilder<InsuranceClaimEvent> b)
    {
        b.ToTable("ClaimEvents"); b.HasKey(x => x.Id);
        b.Property(x => x.Action).HasMaxLength(24).IsRequired(); b.Property(x => x.Reason).HasMaxLength(500);
        b.HasIndex(x => new { x.TenantId, x.ClaimId, x.Sequence }).IsUnique();
        b.HasOne<InsuranceClaim>().WithMany().HasForeignKey(x => new { x.TenantId, x.ClaimId })
            .HasPrincipalKey(x => new { x.TenantId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<GarageActorRecord>().WithMany().HasForeignKey(x => new { x.TenantId, x.ActorId })
            .HasPrincipalKey(x => new { x.TenantId, x.Id }).OnDelete(DeleteBehavior.Restrict);
    }
}
public sealed class ClaimCounterConfiguration : IEntityTypeConfiguration<ClaimCounter>
{
    public void Configure(EntityTypeBuilder<ClaimCounter> b)
    {
        b.ToTable("ClaimCounters"); b.HasKey(x => x.TenantId);
        b.HasOne<Tenant>().WithMany().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Restrict);
    }
}
public sealed class ClaimReplayConfiguration : IEntityTypeConfiguration<ClaimReplay>
{
    public void Configure(EntityTypeBuilder<ClaimReplay> b)
    {
        b.ToTable("ClaimReplays"); b.HasKey(x => new { x.TenantId, x.ActorId, x.Key });
        b.Property(x => x.Key).HasMaxLength(128).UseCollation("Latin1_General_100_BIN2");
        b.Property(x => x.Fingerprint).HasMaxLength(64).IsRequired(); b.Property(x => x.Response).IsRequired();
        b.HasIndex(x => x.ExpiresAtUtc);
        b.HasOne<GarageActorRecord>().WithMany().HasForeignKey(x => new { x.TenantId, x.ActorId })
            .HasPrincipalKey(x => new { x.TenantId, x.Id }).OnDelete(DeleteBehavior.Restrict);
    }
}
