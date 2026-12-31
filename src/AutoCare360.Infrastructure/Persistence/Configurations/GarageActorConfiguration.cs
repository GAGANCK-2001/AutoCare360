using AutoCare360.Domain.Users;
using AutoCare360.Domain.WorkExecution;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace AutoCare360.Infrastructure.Persistence.Configurations;

public sealed class GarageActorConfiguration : IEntityTypeConfiguration<GarageActorRecord>
{
    public void Configure(EntityTypeBuilder<GarageActorRecord> b)
    {
        b.ToTable("GarageActors", t => t.HasCheckConstraint("CK_GarageActors_Kind",
            "[Id] <> '00000000-0000-0000-0000-000000000000' AND (([Kind] = 1 AND [EmployeeId] IS NOT NULL AND [EmployeeId] = [Id] AND [PlatformAssignmentId] IS NULL) OR " +
            "([Kind] = 2 AND [EmployeeId] IS NULL AND [PlatformAssignmentId] IS NOT NULL))"));
        b.HasKey(x => new { x.TenantId, x.Id });
        b.HasAlternateKey(x => new { x.TenantId, x.Id, x.Kind });
        b.Property(x => x.TenantId).IsRequired();
        b.HasIndex(x => new { x.TenantId, x.EmployeeId }).IsUnique().HasFilter("[EmployeeId] IS NOT NULL");
        b.HasIndex(x => new { x.TenantId, x.PlatformAssignmentId }).IsUnique().HasFilter("[PlatformAssignmentId] IS NOT NULL");
        b.HasOne<Tenant>().WithMany().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<UserAccount>().WithMany().HasForeignKey(x => new { x.TenantId, x.EmployeeId })
            .HasPrincipalKey(x => new { x.TenantId, EmployeeId = (Guid?)x.Id }).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<PlatformAssignmentRecord>().WithMany().HasForeignKey(x => x.PlatformAssignmentId).OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class PlatformOperationAuditConfiguration : IEntityTypeConfiguration<PlatformOperationAuditRecord>
{
    public void Configure(EntityTypeBuilder<PlatformOperationAuditRecord> b)
    {
        b.ToTable("PlatformOperationAuditEvents", t =>
        {
            t.HasCheckConstraint("CK_PlatformOperationAudit_Fields",
                "[ActorKind] = 2 AND [Operation] > 0 AND [Outcome] IN (1, 2) AND [CorrelationId] <> '00000000-0000-0000-0000-000000000000'");
            t.HasCheckConstraint("CK_PlatformOperationAudit_SelectionSession", "[Operation] <> 100 OR [SessionId] IS NOT NULL");
            t.HasCheckConstraint("CK_PlatformOperationAudit_InspectionSequence", "[Operation] NOT IN (155, 156) OR [RelatedWorkSequence] IS NOT NULL");
            t.HasCheckConstraint("CK_PlatformOperationAudit_ServiceRequest", "([Operation] NOT IN (101, 102, 103, 104, 105, 110, 111, 112, 113, 114, 115, 116, 117, 118, 120, 121, 122, 123, 124, 125, 126, 127, 128, 129) AND [Operation] NOT BETWEEN 140 AND 178 AND [Operation] NOT BETWEEN 180 AND 196 AND [Operation] NOT BETWEEN 210 AND 212 AND [Operation] NOT BETWEEN 230 AND 232 AND [Operation] NOT BETWEEN 250 AND 265 AND [Operation] NOT BETWEEN 280 AND 292 AND [Operation] NOT BETWEEN 300 AND 302 AND [Operation] NOT BETWEEN 310 AND 315 AND [Operation] NOT BETWEEN 400 AND 499) OR ([SessionId] IS NOT NULL AND [TargetId] IS NOT NULL AND [TargetId] <> '00000000-0000-0000-0000-000000000000')");
        });
        b.HasKey(x => x.Id);
        b.Property(x => x.TenantId).IsRequired();
        b.HasIndex(x => new { x.TenantId, x.OccurredAt });
        b.HasIndex(x => x.CorrelationId);
        b.HasOne<GarageActorRecord>().WithMany().HasForeignKey(x => new { x.TenantId, x.ActorId, x.ActorKind })
            .HasPrincipalKey(x => new { x.TenantId, x.Id, x.Kind }).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<PlatformSessionRecord>().WithMany().HasForeignKey(x => x.SessionId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<WorkEvent>().WithMany().HasForeignKey(x => new { x.TenantId, x.TargetId, x.RelatedWorkSequence })
            .HasPrincipalKey(x => new { x.TenantId, ExecutionId = (Guid?)x.ExecutionId, Sequence = (long?)x.Sequence }).OnDelete(DeleteBehavior.Restrict);
    }
}
