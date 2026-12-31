using AutoCare360.Domain.Inventory;
using AutoCare360.Domain.Users;
using AutoCare360.Domain.Service;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace AutoCare360.Infrastructure.Persistence.Configurations;

public sealed class StockConfiguration : IEntityTypeConfiguration<StockPart>
{
    public void Configure(EntityTypeBuilder<StockPart> b)
    {
        b.ToTable("StockParts"); b.HasKey(x => x.Id); b.HasAlternateKey(x => new { x.TenantId, x.Id });
        b.Property(x => x.Sku).HasMaxLength(64).UseCollation("Latin1_General_100_BIN2").IsRequired();
        b.Property(x => x.Description).HasMaxLength(200).IsRequired(); b.Property(x => x.Unit).HasMaxLength(32).IsRequired();
        b.HasIndex(x => new { x.TenantId, x.Sku }).IsUnique();
        b.HasOne<Tenant>().WithMany().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Restrict);
    }
}
public sealed class StockLocationConfiguration : IEntityTypeConfiguration<StockLocation>
{
    public void Configure(EntityTypeBuilder<StockLocation> b)
    {
        b.ToTable("StockLocations"); b.HasKey(x => x.Id); b.HasAlternateKey(x => new { x.TenantId, x.Id });
        b.HasIndex(x => new { x.TenantId, x.WorkshopId }).IsUnique();

        b.HasOne<Workshop>().WithMany().HasForeignKey(x => new { x.TenantId, x.WorkshopId })
            .HasPrincipalKey(x => new { x.TenantId, x.Id }).OnDelete(DeleteBehavior.Restrict);
    }
}
public sealed class StockBalanceConfiguration : IEntityTypeConfiguration<StockBalance>
{
    public void Configure(EntityTypeBuilder<StockBalance> b)
    {
        b.ToTable("StockBalances", t => t.HasCheckConstraint("CK_StockBalances_Quantities",
            "[OnHand] >= 0 AND [OnHand] <= 1000000000 AND [Reserved] >= 0 AND [Damaged] >= 0 AND [Reserved] + [Damaged] <= [OnHand]"));
        b.HasKey(x => x.Id); b.HasAlternateKey(x => new { x.TenantId, x.Id }); b.Ignore(x => x.Available);
        b.Property(x => x.OnHand).HasPrecision(19,4); b.Property(x => x.Reserved).HasPrecision(19,4);
        b.Property(x => x.Damaged).HasPrecision(19,4); b.Property(x => x.RowVersion).IsRowVersion();
        b.HasIndex(x => new { x.TenantId, x.PartId, x.LocationId }).IsUnique();
        b.HasOne<StockPart>().WithMany().HasForeignKey(x => new { x.TenantId, x.PartId })
            .HasPrincipalKey(x => new { x.TenantId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<StockLocation>().WithMany().HasForeignKey(x => new { x.TenantId, x.LocationId })
            .HasPrincipalKey(x => new { x.TenantId, x.Id }).OnDelete(DeleteBehavior.Restrict);
    }
}
public sealed class StockReservationConfiguration : IEntityTypeConfiguration<StockReservation>
{
    public void Configure(EntityTypeBuilder<StockReservation> b)
    {
        b.ToTable("StockReservations", t => t.HasCheckConstraint("CK_StockReservations_Quantity", "[Quantity] > 0"));
        b.HasKey(x => x.Id); b.HasAlternateKey(x => new { x.TenantId, x.Id });
        b.Property(x => x.Quantity).HasPrecision(19,4); b.Property(x => x.RowVersion).IsRowVersion();
        b.HasOne<StockBalance>().WithMany().HasForeignKey(x => new { x.TenantId, x.BalanceId })
            .HasPrincipalKey(x => new { x.TenantId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<RepairOrder>().WithMany().HasForeignKey(x => new { x.TenantId, x.OrderId })
            .HasPrincipalKey(x => new { x.TenantId, x.Id }).OnDelete(DeleteBehavior.Restrict);
    }
}
public sealed class StockAdjustmentConfiguration : IEntityTypeConfiguration<StockAdjustment>
{
    public void Configure(EntityTypeBuilder<StockAdjustment> b)
    {
        b.ToTable("StockAdjustments", t => t.HasCheckConstraint("CK_StockAdjustments_Independent",
            "[RequestedActorKind] IN (1, 2) AND (([ApprovedBy] IS NULL AND [ApprovedActorKind] IS NULL) OR " +
            "([ApprovedBy] IS NOT NULL AND [ApprovedActorKind] IS NOT NULL AND [ApprovedActorKind] IN (1, 2) AND " +
            "([ApprovedBy] <> [RequestedBy] OR ([RequestedActorKind] = 2 AND [ApprovedActorKind] = 2))))"));
        b.HasKey(x => x.Id); b.HasAlternateKey(x => new { x.TenantId, x.Id });
        b.Property(x => x.BalanceVersion).HasMaxLength(12).IsRequired();
        b.Property(x => x.Delta).HasPrecision(19,4); b.Property(x => x.Reason).HasMaxLength(500).IsRequired();
        b.Property(x => x.RowVersion).IsRowVersion();
        b.Property(x => x.RequestedActorKind).HasDefaultValue(1);
        b.HasOne<StockBalance>().WithMany().HasForeignKey(x => new { x.TenantId, x.BalanceId })
            .HasPrincipalKey(x => new { x.TenantId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<GarageActorRecord>().WithMany().HasForeignKey(x => new { x.TenantId, x.RequestedBy, x.RequestedActorKind })
            .HasPrincipalKey(x => new { x.TenantId, x.Id, x.Kind }).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<GarageActorRecord>().WithMany().HasForeignKey(x => new { x.TenantId, x.ApprovedBy, x.ApprovedActorKind })
            .HasPrincipalKey(x => new { x.TenantId, Id = (Guid?)x.Id, Kind = (int?)x.Kind }).OnDelete(DeleteBehavior.Restrict);
    }
}
public sealed class StockMovementConfiguration : IEntityTypeConfiguration<StockMovement>
{
    public void Configure(EntityTypeBuilder<StockMovement> b)
    {
        b.ToTable("StockMovements"); b.HasKey(x => x.Id); b.HasIndex(x => new { x.TenantId, x.Id }).IsUnique().HasFilter(null);
        b.Property(x => x.Kind).HasMaxLength(24).IsRequired(); b.Property(x => x.Quantity).HasPrecision(19,4);
        b.Property(x => x.Reference).HasMaxLength(100); b.HasIndex(x => new { x.TenantId, x.BalanceId, x.AtUtc });
        b.HasIndex(x => new { x.TenantId, x.AdjustmentId }).IsUnique().HasFilter("[AdjustmentId] IS NOT NULL");
        b.HasOne<StockBalance>().WithMany().HasForeignKey(x => new { x.TenantId, x.BalanceId })
            .HasPrincipalKey(x => new { x.TenantId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<StockReservation>().WithMany().HasForeignKey(x => new { x.TenantId, x.ReservationId })
            .HasPrincipalKey(x => new { x.TenantId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<StockAdjustment>().WithMany().HasForeignKey(x => new { x.TenantId, x.AdjustmentId })
            .HasPrincipalKey(x => new { x.TenantId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<GarageActorRecord>().WithMany().HasForeignKey(x => new { x.TenantId, x.ActorId })
            .HasPrincipalKey(x => new { x.TenantId, x.Id }).OnDelete(DeleteBehavior.Restrict);
    }
}
public sealed class StockReplayConfiguration : IEntityTypeConfiguration<StockReplay>
{
    public void Configure(EntityTypeBuilder<StockReplay> b)
    {
        b.ToTable("StockReplays"); b.HasKey(x => new { x.TenantId, x.ActorId, x.Key }); b.Ignore(x => x.Id);
        b.Property(x => x.Key).HasMaxLength(128).UseCollation("Latin1_General_100_BIN2");
        b.Property(x => x.Fingerprint).HasMaxLength(64).IsRequired(); b.Property(x => x.Response).IsRequired();
        b.HasOne<GarageActorRecord>().WithMany().HasForeignKey(x => new { x.TenantId, x.ActorId })
            .HasPrincipalKey(x => new { x.TenantId, x.Id }).OnDelete(DeleteBehavior.Restrict);
    }
}
