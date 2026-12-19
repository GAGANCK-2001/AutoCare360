using AutoCare360.Domain.Customers;
using AutoCare360.Domain.Users;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace AutoCare360.Infrastructure.Persistence.Configurations;

public sealed class CustomerConfiguration : IEntityTypeConfiguration<Customer>
{
    internal const string EmailIndexName = "IX_Customers_Tenant_NormalizedEmail";

    public void Configure(EntityTypeBuilder<Customer> builder)
    {
        builder.ToTable("Customers");

        builder.HasKey(x => x.Id);
        builder.Property(x => x.TenantId).IsConcurrencyToken();
        builder.HasOne<Tenant>().WithMany().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(x => new { x.TenantId, x.Id }).HasFilter(null).IsUnique();

        builder.Property(x => x.FirstName)
            .HasMaxLength(Customer.FirstNameMaxLength)
            .IsRequired();

        builder.Property(x => x.LastName)
            .HasMaxLength(Customer.LastNameMaxLength)
            .IsRequired();

        builder.Property(x => x.Email)
            .HasMaxLength(Customer.EmailMaxLength)
            .IsRequired();

        builder.Property(x => x.PhoneNumber)
            .HasMaxLength(Customer.PhoneNumberMaxLength)
            .IsRequired();

        builder.Property(x => x.CreatedAtUtc)
            .IsRequired();

        builder.Property(x => x.UpdatedAtUtc);

        builder.Property<string>("NormalizedEmail")
            .HasMaxLength(Customer.EmailMaxLength)
            .HasComputedColumnSql("LTRIM(RTRIM([Email])) COLLATE Latin1_General_100_CI_AS", stored: true);
        builder.HasIndex(nameof(Customer.TenantId), "NormalizedEmail").HasDatabaseName(EmailIndexName)
            .HasFilter("[TenantId] IS NOT NULL").IsUnique();
        builder.HasIndex(x => x.Email).HasDatabaseName("IX_Customers_LegacyEmail")
            .HasFilter("[TenantId] IS NULL").IsUnique();
    }
}
