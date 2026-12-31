using AutoCare360.Domain.Common;

namespace AutoCare360.Domain.Inventory;

public sealed class StockValidationException(string field, string message) : Exception(message)
{
    public string Field { get; } = field;
}
public sealed class StockConflictException(string message) : Exception(message);
public sealed class StockNotFoundException() : Exception("Inventory resource not found.");

public static class StockRules
{
    public const decimal Maximum = 1000000000m;
    public static string Text(string? value, string field, int max)
    {
        var s = value?.Trim();
        if (string.IsNullOrWhiteSpace(s) || s.Length > max || s.Any(char.IsControl))
            throw new StockValidationException(field, $"Provide a nonblank value up to {max} characters.");
        return s;
    }
    public static string Sku(string? value)
    {
        var s = Text(value, "sku", 64).ToUpperInvariant();
        if (s.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('-' or '_' or '.')))
            throw new StockValidationException("sku", "Use ASCII letters, digits, dots, hyphens or underscores.");
        return s;
    }
    public static decimal Quantity(decimal value, bool signed = false)
    {
        if (value == 0 || (!signed && value < 0) || value < -Maximum || value > Maximum || decimal.Round(value, 4) != value)
            throw new StockValidationException("quantity", "Quantity must be within bounds with at most four decimal places.");
        return value;
    }
}

public sealed class StockPart : Entity, ITenantOwned
{
    private StockPart() { }
    public StockPart(Guid tenant, string sku, string description, string unit)
    {
        if (tenant == Guid.Empty) throw new ArgumentException();
        TenantId = tenant; Sku = StockRules.Sku(sku); Description = StockRules.Text(description, "description", 200);
        Unit = StockRules.Text(unit, "unit", 32);
    }
    public Guid? TenantId { get; private set; }
    public string Sku { get; private set; } = "";
    public string Description { get; private set; } = "";
    public string Unit { get; private set; } = "";
}
public sealed class StockLocation : Entity, ITenantOwned
{
    private StockLocation() { }
    public StockLocation(Guid tenant, Guid workshop)
    {
        if (tenant == Guid.Empty || workshop == Guid.Empty) throw new ArgumentException();
        TenantId = tenant; WorkshopId = workshop;
    }
    public Guid? TenantId { get; private set; }
    public Guid WorkshopId { get; private set; }
}
public sealed class StockBalance : Entity, ITenantOwned
{
    private StockBalance() { }
    public StockBalance(Guid tenant, Guid part, Guid location)
    {
        if (tenant == Guid.Empty || part == Guid.Empty || location == Guid.Empty) throw new ArgumentException();
        TenantId = tenant; PartId = part; LocationId = location;
    }
    public Guid? TenantId { get; private set; }
    public Guid PartId { get; private set; }
    public Guid LocationId { get; private set; }
    public decimal OnHand { get; private set; }
    public decimal Reserved { get; private set; }
    public decimal Damaged { get; private set; }
    public decimal Available => OnHand - Reserved - Damaged;
    public byte[] RowVersion { get; private set; } = [];
    public void Apply(decimal onHand, decimal reserved, decimal damaged)
    {
        if (decimal.Round(onHand, 4) != onHand || decimal.Round(reserved, 4) != reserved || decimal.Round(damaged, 4) != damaged)
            throw new StockConflictException("Invalid stock precision.");
        var h = OnHand + onHand; var r = Reserved + reserved; var d = Damaged + damaged;
        if (h < 0 || r < 0 || d < 0 || h > StockRules.Maximum || r + d > h)
            throw new StockConflictException("The movement would leave an invalid stock balance.");
        OnHand = h; Reserved = r; Damaged = d;
    }
}
public sealed class StockReservation : Entity, ITenantOwned
{
    private StockReservation() { }
    public StockReservation(Guid tenant, Guid balance, Guid order, decimal quantity)
    {
        if (tenant == Guid.Empty || balance == Guid.Empty || order == Guid.Empty) throw new ArgumentException();
        TenantId = tenant; BalanceId = balance; OrderId = order; Quantity = StockRules.Quantity(quantity);
    }
    public Guid? TenantId { get; private set; }
    public Guid BalanceId { get; private set; }
    public Guid OrderId { get; private set; }
    public decimal Quantity { get; private set; }
    public bool Released { get; private set; }
    public byte[] RowVersion { get; private set; } = [];
    public void Release()
    {
        if (Released) throw new StockConflictException("The reservation has already been released.");
        Released = true;
    }
}
public sealed class StockAdjustment : Entity, ITenantOwned
{
    private StockAdjustment() { }
    public StockAdjustment(Guid tenant, Guid balance, decimal delta, bool damaged, string reason, Guid actor, DateTime now, string balanceVersion)
    {
        if (tenant == Guid.Empty || balance == Guid.Empty || actor == Guid.Empty) throw new ArgumentException();
        TenantId = tenant; BalanceId = balance; Delta = StockRules.Quantity(delta, true); Damaged = damaged;
        Reason = StockRules.Text(reason, "reason", 500); RequestedBy = actor; RequestedAtUtc = now; BalanceVersion = balanceVersion;
    }
    public Guid? TenantId { get; private set; }
    public Guid BalanceId { get; private set; }
    public decimal Delta { get; private set; }
    public string BalanceVersion { get; private set; } = "";
    public bool Damaged { get; private set; }
    public string Reason { get; private set; } = "";
    public Guid RequestedBy { get; private set; }
    public int RequestedActorKind { get; private set; } = 1;
    public DateTime RequestedAtUtc { get; private set; }
    public Guid? ApprovedBy { get; private set; }
    public int? ApprovedActorKind { get; private set; }
    public DateTime? ApprovedAtUtc { get; private set; }
    public byte[] RowVersion { get; private set; } = [];
    public void Approve(Guid actor, DateTime now)
    {
        if (actor == Guid.Empty || actor == RequestedBy || ApprovedBy is not null)
            throw new StockConflictException("A different manager must approve a pending adjustment.");
        ApprovedBy = actor; ApprovedActorKind = 1; ApprovedAtUtc = now;
    }
    // The caller must authenticate and revalidate the platform actor within the
    // same protected transaction. Actor kind by itself is not authorization.
    internal void MarkPlatformRequester() => RequestedActorKind = 2;
    internal void ApproveByPlatform(Guid actor, DateTime now)
    {
        if (actor == Guid.Empty || ApprovedBy is not null || (actor == RequestedBy && RequestedActorKind != 2))
            throw new StockConflictException("Platform approval attribution is unavailable.");
        ApprovedBy = actor; ApprovedActorKind = 2; ApprovedAtUtc = now;
    }
}
public sealed class StockMovement : Entity, ITenantOwned
{
    private StockMovement() { }
    public StockMovement(Guid tenant, Guid balance, string kind, decimal quantity, Guid actor, DateTime now,
        string? reference, Guid? reservation = null, Guid? adjustment = null)
    {
        if (tenant == Guid.Empty || balance == Guid.Empty || actor == Guid.Empty) throw new ArgumentException();
        TenantId = tenant; BalanceId = balance; Kind = kind; Quantity = quantity; ActorId = actor;
        AtUtc = now; Reference = reference; ReservationId = reservation; AdjustmentId = adjustment;
    }
    public Guid? TenantId { get; private set; }
    public Guid BalanceId { get; private set; }
    public string Kind { get; private set; } = "";
    public decimal Quantity { get; private set; }
    public Guid ActorId { get; private set; }
    public DateTime AtUtc { get; private set; }
    public string? Reference { get; private set; }
    public Guid? ReservationId { get; private set; }
    public Guid? AdjustmentId { get; private set; }
}
public sealed class StockReplay : Entity, ITenantOwned
{
    private StockReplay() { }
    public StockReplay(Guid tenant, Guid actor, string key, string fingerprint, string response)
        => (TenantId, ActorId, Key, Fingerprint, Response) = (tenant, actor, key, fingerprint, response);
    public Guid? TenantId { get; private set; }
    public Guid ActorId { get; private set; }
    public string Key { get; private set; } = "";
    public string Fingerprint { get; private set; } = "";
    public string Response { get; private set; } = "";
}
