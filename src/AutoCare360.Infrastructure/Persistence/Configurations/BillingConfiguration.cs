using AutoCare360.Domain.Billing;
using AutoCare360.Domain.Service;
using AutoCare360.Domain.Estimates;
using AutoCare360.Domain.WorkExecution;
using AutoCare360.Domain.Inventory;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace AutoCare360.Infrastructure.Persistence.Configurations;

public sealed class InvoiceConfiguration : IEntityTypeConfiguration<Invoice>
{
    public void Configure(EntityTypeBuilder<Invoice> b)
    {
        b.ToTable("BillingInvoices", t => t.HasCheckConstraint("CK_Billing_Balance", "[Allocated] >= 0 AND [Allocated] <= [Total]"));
        b.HasKey(x => x.Id); b.HasAlternateKey(x => new { x.TenantId, x.Id });
        b.Property(x => x.TenantId).IsRequired(); b.Property(x => x.RowVersion).IsRowVersion();
        b.Property(x => x.State).HasConversion<string>().HasMaxLength(16);
        b.Property(x => x.Currency).HasMaxLength(3); b.Property(x => x.Total).HasPrecision(19,4);
        b.Property(x => x.Allocated).HasPrecision(19,4); b.Ignore(x => x.Outstanding); b.Ignore(x => x.InvoiceNumber);
        b.HasIndex(x => new { x.TenantId, x.OrderId }).IsUnique();
        b.HasIndex(x => new { x.TenantId, x.Number }).IsUnique().HasFilter("[Number] IS NOT NULL");
        b.HasOne<RepairOrder>().WithMany().HasForeignKey(x => new { x.TenantId, x.OrderId }).HasPrincipalKey(x => new { x.TenantId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<EstimateRevision>().WithMany().HasForeignKey(x => new { x.TenantId, x.EstimateId, x.RevisionId }).HasPrincipalKey(x => new { x.TenantId, x.EstimateId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<WorkAuthorization>().WithMany().HasForeignKey(x => new { x.TenantId, x.ExecutionId, x.AuthorizationId }).HasPrincipalKey(x => new { x.TenantId, x.ExecutionId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<WorkExecution>().WithMany().HasForeignKey(x => new { x.TenantId, x.ExecutionId }).HasPrincipalKey(x => new { x.TenantId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<GarageActorRecord>().WithMany().HasForeignKey(x => new { x.TenantId, x.CreatedBy }).HasPrincipalKey(x => new { x.TenantId, x.Id }).OnDelete(DeleteBehavior.Restrict);
    }
}
public sealed class PaymentConfiguration : IEntityTypeConfiguration<Payment>
{
    public void Configure(EntityTypeBuilder<Payment> b)
    {
        b.ToTable("BillingPayments"); b.HasKey(x => x.Id); b.HasAlternateKey(x => new { x.TenantId, x.InvoiceId, x.Id });
        b.Property(x => x.TenantId).IsRequired(); b.Property(x => x.Amount).HasPrecision(19,4);
        b.Property(x => x.Currency).HasMaxLength(3); b.Property(x => x.Method).HasMaxLength(16);
        b.Property(x => x.Reference).HasMaxLength(100);
        b.HasIndex(x => new { x.TenantId, x.Reference }).IsUnique();
        b.HasOne<Invoice>().WithMany().HasForeignKey(x => new { x.TenantId, x.InvoiceId }).HasPrincipalKey(x => new { x.TenantId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<GarageActorRecord>().WithMany().HasForeignKey(x => new { x.TenantId, x.ActorId }).HasPrincipalKey(x => new { x.TenantId, x.Id }).OnDelete(DeleteBehavior.Restrict);
    }
}
public sealed class ReversalConfiguration : IEntityTypeConfiguration<PaymentReversal>
{
    public void Configure(EntityTypeBuilder<PaymentReversal> b)
    {
        b.ToTable("BillingPaymentReversals"); b.HasKey(x => x.Id); b.Property(x => x.TenantId).IsRequired();
        b.Property(x => x.Reason).HasMaxLength(500); b.HasIndex(x => new { x.TenantId, x.PaymentId }).IsUnique();
        b.HasOne<Payment>().WithMany().HasForeignKey(x => new { x.TenantId, x.InvoiceId, x.PaymentId }).HasPrincipalKey(x => new { x.TenantId, x.InvoiceId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<GarageActorRecord>().WithMany().HasForeignKey(x => new { x.TenantId, x.ActorId }).HasPrincipalKey(x => new { x.TenantId, x.Id }).OnDelete(DeleteBehavior.Restrict);
    }
}
public sealed class BillingEventConfiguration : IEntityTypeConfiguration<BillingEvent>
{
    public void Configure(EntityTypeBuilder<BillingEvent> b)
    {
        b.ToTable("BillingEvents"); b.HasKey(x => x.Id); b.Property(x => x.TenantId).IsRequired();
        b.Property(x => x.Action).HasMaxLength(32);
        b.HasOne<Invoice>().WithMany().HasForeignKey(x => new { x.TenantId, x.InvoiceId }).HasPrincipalKey(x => new { x.TenantId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<GarageActorRecord>().WithMany().HasForeignKey(x => new { x.TenantId, x.ActorId }).HasPrincipalKey(x => new { x.TenantId, x.Id }).OnDelete(DeleteBehavior.Restrict);
    }
}
public sealed class BillingReplayConfiguration : IEntityTypeConfiguration<BillingReplay>
{
    public void Configure(EntityTypeBuilder<BillingReplay> b)
    {
        b.ToTable("BillingReplays"); b.HasKey(x => new { x.TenantId, x.ActorId, x.Key });
        b.Property(x => x.Key).HasMaxLength(128).UseCollation("Latin1_General_100_BIN2");
        b.Property(x => x.Fingerprint).HasMaxLength(64);
        b.HasOne<GarageActorRecord>().WithMany().HasForeignKey(x => new { x.TenantId, x.ActorId }).HasPrincipalKey(x => new { x.TenantId, x.Id }).OnDelete(DeleteBehavior.Restrict);
    }
}
public sealed class InvoiceCounterConfiguration : IEntityTypeConfiguration<InvoiceCounter>
{
    public void Configure(EntityTypeBuilder<InvoiceCounter> b)
    { b.ToTable("BillingCounters"); b.HasKey(x => x.TenantId); b.HasOne<AutoCare360.Domain.Users.Tenant>().WithMany().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Restrict); }
}

public sealed class InvoiceSourceLinkConfiguration : IEntityTypeConfiguration<InvoiceSourceLink>
{
    public void Configure(EntityTypeBuilder<InvoiceSourceLink> b)
    {
        b.ToTable("BillingSourceLinks", t => t.HasCheckConstraint("CK_BillingSource_One", "(CASE WHEN [TaskId] IS NULL THEN 0 ELSE 1 END + CASE WHEN [LaborId] IS NULL THEN 0 ELSE 1 END + CASE WHEN [StockEntryId] IS NULL THEN 0 ELSE 1 END) = 1"));
        b.HasKey(x => x.Id); b.Property(x => x.TenantId).IsRequired();
        b.HasOne<Invoice>().WithMany().HasForeignKey(x => new { x.TenantId, x.InvoiceId }).HasPrincipalKey(x => new { x.TenantId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<WorkTask>().WithMany().HasForeignKey(x => new { x.TenantId, x.TaskId }).HasPrincipalKey(x => new { x.TenantId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<WorkRecord>().WithMany().HasForeignKey(x => new { x.TenantId, x.LaborId }).HasPrincipalKey(x => new { x.TenantId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<WorkStockEntry>().WithMany().HasForeignKey(x => new { x.TenantId, x.StockEntryId }).HasPrincipalKey(x => new { x.TenantId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(x => new { x.TenantId, x.InvoiceId, x.LineIndex });
    }
}
