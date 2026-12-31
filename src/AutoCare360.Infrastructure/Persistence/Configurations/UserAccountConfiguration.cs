using AutoCare360.Domain.Users;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace AutoCare360.Infrastructure.Persistence.Configurations;

public sealed class UserAccountConfiguration : IEntityTypeConfiguration<UserAccount>
{
    public void Configure(EntityTypeBuilder<UserAccount> builder)
    {
        // Employee actor creation is enforced by an INSERT trigger. SQL Server
        // cannot use the direct OUTPUT form on a table with an enabled trigger.
        builder.ToTable("EmployeeAccounts", table => table.UseSqlOutputClause(false));
        builder.HasAlternateKey(account => new { account.TenantId, account.Id });
        builder.HasIndex(account => new { account.TenantId, account.NormalizedLogin }).IsUnique();
        builder.Property(account => account.UserLogin).HasMaxLength(100);
        builder.Property(account => account.NormalizedLogin).HasMaxLength(100).UseCollation("Latin1_General_100_BIN2");
        builder.Property(account => account.DisplayName).HasMaxLength(150);
        builder.Property(account => account.PasswordHash).HasMaxLength(512);
        builder.Property(account => account.RowVersion).IsRowVersion();
        builder.HasOne<Tenant>().WithMany().HasForeignKey(account => account.TenantId).OnDelete(DeleteBehavior.Restrict);
        builder.HasMany(account => account.Roles).WithOne()
            .HasForeignKey(role => new { role.TenantId, role.UserId })
            .HasPrincipalKey(account => new { account.TenantId, account.Id }).OnDelete(DeleteBehavior.ClientCascade);
        builder.Navigation(account => account.Roles).HasField("_roles").UsePropertyAccessMode(PropertyAccessMode.Field);
    }
}

public sealed class TenantConfiguration : IEntityTypeConfiguration<Tenant>
{
    public void Configure(EntityTypeBuilder<Tenant> builder)
    {
        builder.ToTable("Tenants");
        builder.Property(tenant => tenant.Code).HasMaxLength(64).UseCollation("Latin1_General_100_BIN2");
        builder.Property(tenant => tenant.Name).HasMaxLength(150);
        builder.HasIndex(tenant => tenant.Code).IsUnique();
    }
}

public sealed class WorkshopConfiguration : IEntityTypeConfiguration<Workshop>
{
    public void Configure(EntityTypeBuilder<Workshop> builder)
    {
        builder.ToTable("Workshops");
        builder.HasAlternateKey(workshop => new { workshop.TenantId, workshop.Id });
        builder.Property(workshop => workshop.Code).HasMaxLength(64).UseCollation("Latin1_General_100_BIN2");
        builder.Property(workshop => workshop.Name).HasMaxLength(150);
        builder.Property(workshop => workshop.TimeZoneId).HasMaxLength(100);
        builder.HasIndex(workshop => new { workshop.TenantId, workshop.Code }).IsUnique();
        builder.HasOne<Tenant>().WithMany().HasForeignKey(workshop => workshop.TenantId).OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class RoleConfiguration : IEntityTypeConfiguration<Role>
{
    public void Configure(EntityTypeBuilder<Role> builder)
    {
        builder.ToTable("EmployeeRoles");
        builder.HasKey(role => role.Code);
        builder.Property(role => role.Code).HasMaxLength(32).UseCollation("Latin1_General_100_BIN2");
        builder.Property(role => role.Name).HasMaxLength(50);
        builder.HasData(RoleCatalog.All);
    }
}

public sealed class UserRoleConfiguration : IEntityTypeConfiguration<UserRole>
{
    public void Configure(EntityTypeBuilder<UserRole> builder)
    {
        builder.ToTable("EmployeeRoleAssignments");
        builder.HasKey(role => new { role.TenantId, role.UserId, role.RoleCode });
        builder.Property(role => role.RoleCode).HasMaxLength(32).UseCollation("Latin1_General_100_BIN2");
        builder.HasOne<Role>().WithMany().HasForeignKey(role => role.RoleCode).OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class AccountChallengeConfiguration : IEntityTypeConfiguration<AccountChallenge>
{
    public void Configure(EntityTypeBuilder<AccountChallenge> builder)
    {
        builder.ToTable("EmployeeAccountChallenges");
        builder.Property(challenge => challenge.Verifier).HasColumnType("binary(32)");
        builder.Property(challenge => challenge.RowVersion).IsRowVersion();
        builder.HasIndex(challenge => challenge.ExpiresAtUtc);
        builder.HasOne<UserAccount>().WithMany().HasForeignKey(challenge => new { challenge.TenantId, challenge.UserId })
            .HasPrincipalKey(account => new { account.TenantId, account.Id }).OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class SecurityAuditEventConfiguration : IEntityTypeConfiguration<SecurityAuditEvent>
{
    public void Configure(EntityTypeBuilder<SecurityAuditEvent> builder)
    {
        builder.ToTable("SecurityAuditEvents");
        builder.Property(audit => audit.EventCode).HasMaxLength(64);
        builder.HasIndex(audit => new { audit.TenantId, audit.CreatedAtUtc });
        builder.HasIndex(audit => audit.CorrelationId).IsUnique()
            .HasFilter("[EventCode] = N'tenant.bootstrap.approved'");
    }
}

// Retain the original table in the EF model without making it available to account use cases.
public sealed class LegacyUserSchemaConfiguration : IEntityTypeConfiguration<LegacyUserSchema>
{
    public void Configure(EntityTypeBuilder<LegacyUserSchema> builder)
    {
        builder.ToTable("tblUser");
        builder.Property<Guid>("Id");
        builder.HasKey("Id");
        builder.Property<string>("UserLogin").HasMaxLength(100).IsRequired();
        builder.Property<string>("PasswordHash").HasMaxLength(512).IsRequired();
        builder.Property<string>("TenantId").HasMaxLength(64).IsRequired();
        builder.Property<string>("DisplayName").HasMaxLength(150).IsRequired();
        builder.Property<string>("Role").HasMaxLength(50).IsRequired();
        builder.Property<bool>("IsActive");
        builder.Property<DateTime>("CreatedAtUtc");
        builder.Property<DateTime?>("UpdatedAtUtc");
        builder.HasIndex("TenantId", "UserLogin").IsUnique();
    }
}

public sealed class LegacyUserSchema;
