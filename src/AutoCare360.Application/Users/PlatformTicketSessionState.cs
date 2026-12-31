namespace AutoCare360.Application.Users;

// Persistence contract only. Neither the identity nor session ID authenticates
// a caller; the platform cookie handler must establish the ticket separately.
public interface IPlatformTicketSessionState
{
    Task<(Guid Id, string Revision)> CreateForTicketAsync(PlatformIdentityKey identity, string trustedIssuer,
        DateTimeOffset ticketExpiresAt, Guid correlationId, TimeProvider clock, CancellationToken ct);
    Task<(string Revision, DateTimeOffset ExpiresAt)?> FindLiveAsync(Guid id, PlatformIdentityKey identity,
        TimeProvider clock, CancellationToken ct);
    Task<bool> RevokeAsync(Guid id, string expectedRevision, Guid correlationId, TimeProvider clock, CancellationToken ct);
}
