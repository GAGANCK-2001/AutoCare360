using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace AutoCare360.Infrastructure.Persistence.Configurations;

public sealed class PlatformAssignmentConfiguration : IEntityTypeConfiguration<PlatformAssignmentRecord>
{
    public void Configure(EntityTypeBuilder<PlatformAssignmentRecord> builder)
    {
        builder.ToTable("PlatformAccessAssignments");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Issuer).HasMaxLength(512).IsRequired().UseCollation("Latin1_General_100_BIN2");
        builder.Property(x => x.SubjectId).HasMaxLength(256).IsRequired().UseCollation("Latin1_General_100_BIN2");
        builder.Property(x => x.IsActive).IsConcurrencyToken();
        builder.Property(x => x.RowVersion).IsRowVersion();
        builder.HasIndex(x => new { x.Issuer, x.SubjectId, x.Permission }).IsUnique();
    }
}

public sealed class PlatformAuditConfiguration : IEntityTypeConfiguration<PlatformAuditRecord>
{
    public void Configure(EntityTypeBuilder<PlatformAuditRecord> builder)
    {
        builder.ToTable("PlatformAccessAuditEvents");
        builder.HasKey(x => x.Id);
        builder.HasIndex(x => x.CorrelationId);
        builder.HasIndex(x => x.OccurredAt);
        builder.HasOne<PlatformSessionRecord>().WithMany().HasForeignKey(x => x.SessionId).OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class PlatformSessionConfiguration : IEntityTypeConfiguration<PlatformSessionRecord>
{
    public void Configure(EntityTypeBuilder<PlatformSessionRecord> builder)
    {
        builder.ToTable("PlatformSessions", t => t.HasCheckConstraint("CK_PlatformSessions_Lifetime",
            "[Id] <> '00000000-0000-0000-0000-000000000000' AND [ExpiresAt] > [CreatedAt] AND ([RevokedAt] IS NULL OR [RevokedAt] >= [CreatedAt])"));
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Issuer).HasMaxLength(512).IsRequired().UseCollation("Latin1_General_100_BIN2");
        builder.Property(x => x.SubjectId).HasMaxLength(256).IsRequired().UseCollation("Latin1_General_100_BIN2");
        builder.Property(x => x.RowVersion).IsRowVersion();
        builder.HasIndex(x => x.ExpiresAt);
    }
}
