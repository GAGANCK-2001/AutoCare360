using AutoCare360.Domain.Customers;
using AutoCare360.Domain.Vehicles;
using AutoCare360.Domain.Users;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace AutoCare360.Infrastructure.Persistence.Configurations;

public sealed class VehicleConfiguration : IEntityTypeConfiguration<Vehicle>
{
    internal const string RegistrationIndexName = "IX_Vehicles_Tenant_NormalizedRegistration";
    internal const string TenantCustomerForeignKey = "FK_Vehicles_Customers_TenantId_CustomerId";

    public void Configure(EntityTypeBuilder<Vehicle> builder)
    {
        builder.ToTable("Vehicles");

        builder.HasKey(x => x.Id);
        builder.Property(x => x.TenantId).IsConcurrencyToken();
        builder.HasOne<Tenant>().WithMany().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(x => new { x.TenantId, x.CustomerId });

        builder.Property(x => x.RegistrationNumber)
            .HasMaxLength(20)
            .IsRequired();

        builder.Property(x => x.Make)
            .HasMaxLength(100)
            .IsRequired();

        builder.Property(x => x.Model)
            .HasMaxLength(100)
            .IsRequired();

        builder.Property(x => x.Year)
            .IsRequired();

        builder.Property(x => x.CreatedAtUtc)
            .IsRequired();

        builder.Property(x => x.UpdatedAtUtc);

        builder.Property<string>("NormalizedRegistration")
            .HasMaxLength(20)
            .HasComputedColumnSql("LTRIM(RTRIM([RegistrationNumber])) COLLATE Latin1_General_100_CI_AS", stored: true);
        builder.HasIndex(nameof(Vehicle.TenantId), "NormalizedRegistration").HasDatabaseName(RegistrationIndexName)
            .HasFilter("[TenantId] IS NOT NULL").IsUnique();
        builder.HasIndex(x => x.RegistrationNumber).HasDatabaseName("IX_Vehicles_LegacyRegistration")
            .HasFilter("[TenantId] IS NULL").IsUnique();

        // The additive tenant/customer FK is installed by the migration using the SQL
        // unique index. An EF alternate key would make legacy TenantId non-nullable.
        // Retain the original relationship until the approved legacy cutover.

        builder.HasOne<Customer>()
            .WithMany()
            .HasForeignKey(x => x.CustomerId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
