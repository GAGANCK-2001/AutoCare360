using AutoCare360.Domain.Service;

namespace AutoCare360.Infrastructure.Persistence;

public sealed class RequestCounter
{
    private RequestCounter() { }
    public RequestCounter(Guid tenant) { TenantId = tenant; NextNumber = 1; }
    public Guid TenantId { get; private set; }
    public long NextNumber { get; private set; }
    public long Allocate() => NextNumber = checked(NextNumber + 1);
}

public sealed class CreateReplay
{
    private CreateReplay() { }
    public CreateReplay(Guid tenant, Guid actor, string key, string fingerprint, Guid request, string response, DateTime expiry)
        => (TenantId, ActorId, Key, Fingerprint, RequestId, Response, ExpiresAtUtc) = (tenant, actor, key, fingerprint, request, response, expiry);
    public Guid TenantId { get; private set; }
    public Guid ActorId { get; private set; }
    public string Key { get; private set; } = "";
    public string Fingerprint { get; private set; } = "";
    public Guid RequestId { get; private set; }
    public string Response { get; private set; } = "";
    public DateTime ExpiresAtUtc { get; private set; }
}
