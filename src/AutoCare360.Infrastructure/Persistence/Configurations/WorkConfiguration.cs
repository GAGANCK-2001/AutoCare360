using AutoCare360.Domain.WorkExecution;
using AutoCare360.Domain.Service;
using AutoCare360.Domain.Estimates;
using AutoCare360.Domain.Inventory;
using AutoCare360.Domain.Users;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace AutoCare360.Infrastructure.Persistence.Configurations;

public sealed class WorkConfiguration : IEntityTypeConfiguration<WorkExecution>
{
    public void Configure(EntityTypeBuilder<WorkExecution> b)
    {
        b.ToTable("WorkExecutions"); b.HasKey(x => x.Id); b.HasAlternateKey(x => new { x.TenantId, x.Id });
        b.HasIndex(x => new { x.TenantId, x.OrderId }).IsUnique(); b.Property(x => x.RowVersion).IsRowVersion();
        b.HasOne<RepairOrder>().WithMany().HasForeignKey(x => new { x.TenantId, x.OrderId })
            .HasPrincipalKey(x => new { x.TenantId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Workshop>().WithMany().HasForeignKey(x => new { x.TenantId, x.WorkshopId })
            .HasPrincipalKey(x => new { x.TenantId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<WorkAuthorization>().WithMany().HasForeignKey(x => new { x.TenantId, x.Id, x.AuthorizationId })
            .HasPrincipalKey(x => new { x.TenantId, x.ExecutionId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<UserAccount>().WithMany().HasForeignKey(x => new { x.TenantId, x.TechnicianId })
            .HasPrincipalKey(x => new { x.TenantId, x.Id }).OnDelete(DeleteBehavior.Restrict);
    }
}
public sealed class WorkAuthorizationConfiguration : IEntityTypeConfiguration<WorkAuthorization>
{
    public void Configure(EntityTypeBuilder<WorkAuthorization> b)
    {
        b.ToTable("WorkAuthorizations"); b.HasKey(x => x.Id); b.HasAlternateKey(x => new { x.TenantId, x.Id }); b.HasAlternateKey(x => new { x.TenantId, x.ExecutionId, x.Id });
        b.Property(x => x.Reference).HasMaxLength(100).IsRequired(); b.Property(x => x.Method).HasMaxLength(16).IsRequired();
        b.HasOne<WorkExecution>().WithMany().HasForeignKey(x => new { x.TenantId, x.ExecutionId })
            .HasPrincipalKey(x => new { x.TenantId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<EstimateRevision>().WithMany().HasForeignKey(x => new { x.TenantId, x.EstimateId, x.RevisionId })
            .HasPrincipalKey(x => new { x.TenantId, x.EstimateId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<GarageActorRecord>().WithMany().HasForeignKey(x => new { x.TenantId, x.ActorId })
            .HasPrincipalKey(x => new { x.TenantId, x.Id }).OnDelete(DeleteBehavior.Restrict);
    }
}
public sealed class WorkAssignmentConfiguration : IEntityTypeConfiguration<WorkAssignment>
{
    public void Configure(EntityTypeBuilder<WorkAssignment> b)
    {
        b.ToTable("WorkAssignments"); b.HasKey(x => x.Id); b.Property(x => x.Reason).HasMaxLength(500).IsRequired();
        b.HasOne<WorkExecution>().WithMany().HasForeignKey(x => new { x.TenantId, x.ExecutionId })
            .HasPrincipalKey(x => new { x.TenantId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<UserAccount>().WithMany().HasForeignKey(x => new { x.TenantId, x.TechnicianId })
            .HasPrincipalKey(x => new { x.TenantId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<GarageActorRecord>().WithMany().HasForeignKey(x => new { x.TenantId, x.ActorId })
            .HasPrincipalKey(x => new { x.TenantId, x.Id }).OnDelete(DeleteBehavior.Restrict);
    }
}
public sealed class WorkTaskConfiguration : IEntityTypeConfiguration<WorkTask>
{
    public void Configure(EntityTypeBuilder<WorkTask> b)
    {
        b.ToTable("WorkTasks"); b.HasKey(x => x.Id); b.HasAlternateKey(x => new { x.TenantId, x.Id });
        b.Property(x => x.Description).HasMaxLength(200).IsRequired();
        b.HasOne<StockPart>().WithMany().HasForeignKey(x => new { x.TenantId, x.PartId })
            .HasPrincipalKey(x => new { x.TenantId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<WorkExecution>().WithMany().HasForeignKey(x => new { x.TenantId, x.ExecutionId })
            .HasPrincipalKey(x => new { x.TenantId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<WorkAuthorization>().WithMany().HasForeignKey(x => new { x.TenantId, x.ExecutionId, x.AuthorizationId })
            .HasPrincipalKey(x => new { x.TenantId, x.ExecutionId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<GarageActorRecord>().WithMany().HasForeignKey(x => new { x.TenantId, x.CreatedBy })
            .HasPrincipalKey(x => new { x.TenantId, x.Id }).OnDelete(DeleteBehavior.Restrict);
    }
}
public sealed class WorkRecordConfiguration : IEntityTypeConfiguration<WorkRecord>
{
    public void Configure(EntityTypeBuilder<WorkRecord> b)
    {
        b.ToTable("WorkRecords"); b.HasKey(x => x.Id); b.HasAlternateKey(x => new { x.TenantId, x.Id });
        b.Property(x => x.Kind).HasMaxLength(32); b.Property(x => x.Text).HasMaxLength(500); b.Property(x => x.Quantity).HasPrecision(19,4);
        b.HasOne<WorkExecution>().WithMany().HasForeignKey(x => new { x.TenantId, x.ExecutionId })
            .HasPrincipalKey(x => new { x.TenantId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<WorkAuthorization>().WithMany().HasForeignKey(x => new { x.TenantId, x.ExecutionId, x.AuthorizationId })
            .HasPrincipalKey(x => new { x.TenantId, x.ExecutionId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<GarageActorRecord>().WithMany().HasForeignKey(x => new { x.TenantId, x.ActorId })
            .HasPrincipalKey(x => new { x.TenantId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<WorkRecord>().WithMany().HasForeignKey(x => new { x.TenantId, x.OriginalId })
            .HasPrincipalKey(x => new { x.TenantId, x.Id }).OnDelete(DeleteBehavior.Restrict);
    }
}
public sealed class WorkEventConfiguration : IEntityTypeConfiguration<WorkEvent>
{
    public void Configure(EntityTypeBuilder<WorkEvent> b)
    {
        b.ToTable("WorkEvents"); b.HasKey(x => x.Id); b.HasAlternateKey(x => new { x.TenantId, x.ExecutionId, x.Sequence });
        b.Property(x => x.Action).HasMaxLength(32); b.Property(x => x.Reason).HasMaxLength(500);
        b.HasOne<WorkExecution>().WithMany().HasForeignKey(x => new { x.TenantId, x.ExecutionId })
            .HasPrincipalKey(x => new { x.TenantId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<GarageActorRecord>().WithMany().HasForeignKey(x => new { x.TenantId, x.ActorId })
            .HasPrincipalKey(x => new { x.TenantId, x.Id }).OnDelete(DeleteBehavior.Restrict);
    }
}
public sealed class WorkStockConfiguration : IEntityTypeConfiguration<WorkStockEntry>
{
    public void Configure(EntityTypeBuilder<WorkStockEntry> b)
    {
        b.ToTable("WorkStockEntries", t => t.HasCheckConstraint("CK_WorkStock_Quantity", "[Quantity] > 0"));
        b.HasKey(x => x.Id); b.HasAlternateKey(x => new { x.TenantId, x.Id });
        b.Property(x => x.Kind).HasMaxLength(16); b.Property(x => x.Quantity).HasPrecision(19,4);
        b.HasIndex(x => new { x.TenantId, x.MovementId }).IsUnique();
        b.HasOne<WorkExecution>().WithMany().HasForeignKey(x => new { x.TenantId, x.ExecutionId })
            .HasPrincipalKey(x => new { x.TenantId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<WorkAuthorization>().WithMany().HasForeignKey(x => new { x.TenantId, x.ExecutionId, x.AuthorizationId })
            .HasPrincipalKey(x => new { x.TenantId, x.ExecutionId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<StockReservation>().WithMany().HasForeignKey(x => new { x.TenantId, x.ReservationId })
            .HasPrincipalKey(x => new { x.TenantId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<StockMovement>().WithMany().HasForeignKey(x => x.MovementId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<WorkTask>().WithMany().HasForeignKey(x => new { x.TenantId, x.TaskId })
            .HasPrincipalKey(x => new { x.TenantId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<WorkStockEntry>().WithMany().HasForeignKey(x => new { x.TenantId, x.IssueId })
            .HasPrincipalKey(x => new { x.TenantId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<GarageActorRecord>().WithMany().HasForeignKey(x => new { x.TenantId, x.ActorId })
            .HasPrincipalKey(x => new { x.TenantId, x.Id }).OnDelete(DeleteBehavior.Restrict);
    }
}
public sealed class WorkReplayConfiguration : IEntityTypeConfiguration<WorkReplay>
{
    public void Configure(EntityTypeBuilder<WorkReplay> b)
    {
        b.ToTable("WorkReplays"); b.HasKey(x => new { x.TenantId, x.ActorId, x.Key });
        b.Property(x => x.Key).HasMaxLength(128).UseCollation("Latin1_General_100_BIN2");
        b.Property(x => x.Fingerprint).HasMaxLength(64);
        b.HasOne<WorkExecution>().WithMany().HasForeignKey(x => new { x.TenantId, x.ExecutionId })
            .HasPrincipalKey(x => new { x.TenantId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<GarageActorRecord>().WithMany().HasForeignKey(x => new { x.TenantId, x.ActorId })
            .HasPrincipalKey(x => new { x.TenantId, x.Id }).OnDelete(DeleteBehavior.Restrict);
    }
}
