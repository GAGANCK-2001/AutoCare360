using AutoCare360.Domain.Customers;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace AutoCare360.Infrastructure.Persistence.Configurations;

public sealed class CustomerConfiguration : IEntityTypeConfiguration<Customer>
{
    internal const string EmailIndexName = "IX_Customers_Email";

    public void Configure(EntityTypeBuilder<Customer> builder)
    {
        builder.ToTable("Customers");

        builder.HasKey(x => x.Id);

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

        builder.HasIndex(x => x.Email)
            .HasDatabaseName(EmailIndexName)
            .IsUnique();
    }
}
