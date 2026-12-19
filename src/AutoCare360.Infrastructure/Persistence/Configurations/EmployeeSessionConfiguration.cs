
using AutoCare360.Domain.Users;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace AutoCare360.Infrastructure.Persistence.Configurations;

public sealed class EmployeeSessionConfiguration : IEntityTypeConfiguration<EmployeeSession>
{
    public void Configure(EntityTypeBuilder<EmployeeSession> builder)
    {
        builder.ToTable("EmployeeSessions");
        builder.HasKey(session => session.Id);
        builder.Property(session => session.Id).HasMaxLength(64).IsUnicode(false).UseCollation("Latin1_General_100_BIN2");
        builder.Property(session => session.RowVersion).IsRowVersion();
        builder.HasIndex(session => new { session.TenantId, session.EmployeeId, session.RevokedAtUtc });
        builder.HasIndex(session => session.AbsoluteExpiresAtUtc);
        builder.HasIndex(session => session.IdleExpiresAtUtc);
        builder.HasOne<UserAccount>().WithMany()
            .HasForeignKey(session => new { session.TenantId, Id = session.EmployeeId })
            .HasPrincipalKey(account => new { account.TenantId, account.Id })
            .OnDelete(DeleteBehavior.Restrict);
    }
}
