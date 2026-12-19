namespace AutoCare360.Infrastructure.Persistence;

public sealed class RepairOrderCounter
{
    private RepairOrderCounter() { }
    public RepairOrderCounter(Guid tenant) { TenantId = tenant; NextNumber = 1; }
    public Guid TenantId { get; private set; }
    public long NextNumber { get; private set; }
    public long Allocate() => NextNumber = checked(NextNumber + 1);
}

public sealed class ConversionReplay
{
    private ConversionReplay() { }
    public ConversionReplay(Guid tenant, Guid actor, string key, string fingerprint, Guid order, string response, DateTime expiry)
        => (TenantId, ActorId, Key, Fingerprint, OrderId, Response, ExpiresAtUtc) = (tenant, actor, key, fingerprint, order, response, expiry);
    public Guid TenantId { get; private set; }
    public Guid ActorId { get; private set; }
    public string Key { get; private set; } = "";
    public string Fingerprint { get; private set; } = "";
    public Guid OrderId { get; private set; }
    public string Response { get; private set; } = "";
    public DateTime ExpiresAtUtc { get; private set; }
}
