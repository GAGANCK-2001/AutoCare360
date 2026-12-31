using AutoCare360.Application.Users;
using Microsoft.EntityFrameworkCore;

namespace AutoCare360.Infrastructure.Persistence.Repositories;

// Not registered with runtime authentication. These methods persist and check
// state only: neither an identity object nor a session ID authenticates a caller.
internal sealed class PlatformSessionStateStore(IDbContextFactory<AutoCare360DbContext> factory) : IPlatformTicketSessionState
{
    internal Task<(Guid Id, string Revision)> CreateAsync(PlatformIdentityKey identity, string trustedIssuer,
        Guid correlationId, TimeProvider clock, CancellationToken ct) =>
        CreateForTicketAsync(identity, trustedIssuer, clock.GetUtcNow().AddMinutes(30), correlationId, clock, ct);

    public async Task<(Guid Id, string Revision)> CreateForTicketAsync(PlatformIdentityKey identity, string trustedIssuer,
        DateTimeOffset ticketExpiresAt, Guid correlationId, TimeProvider clock, CancellationToken ct)
    {
        if (identity is null || identity.Issuer != trustedIssuer || string.IsNullOrWhiteSpace(trustedIssuer) ||
            trustedIssuer.Length > 512 || trustedIssuer != trustedIssuer.Trim() || trustedIssuer.Any(char.IsControl) ||
            !Uri.TryCreate(trustedIssuer, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps ||
            uri.UserInfo.Length != 0 || uri.Query.Length != 0 || uri.Fragment.Length != 0 ||
            string.IsNullOrWhiteSpace(identity.SubjectId) || identity.SubjectId.Length > 256 ||
            identity.SubjectId != identity.SubjectId.Trim() || identity.SubjectId.Any(char.IsControl) || correlationId == Guid.Empty)
            throw new ArgumentException("Invalid platform session.");
        var now = clock.GetUtcNow();
        if (ticketExpiresAt <= now) throw new ArgumentException("Invalid platform session.");
        var expiresAt = ticketExpiresAt < now.AddMinutes(30) ? ticketExpiresAt : now.AddMinutes(30);
        var row = new PlatformSessionRecord { Id = Guid.NewGuid(), Issuer = identity.Issuer, SubjectId = identity.SubjectId,
            CreatedAt = now, ExpiresAt = expiresAt };
        await using var db = await factory.CreateDbContextAsync(ct);
        db.Add(row);
        db.Add(Audit(PlatformAuditAction.SessionCreated, row.Id, correlationId, now));
        await db.SaveChangesAsync(ct);
        return (row.Id, Convert.ToBase64String(row.RowVersion));
    }

    public async Task<(string Revision, DateTimeOffset ExpiresAt)?> FindLiveAsync(Guid id, PlatformIdentityKey identity,
        TimeProvider clock, CancellationToken ct)
    {
        if (id == Guid.Empty || identity is null) return null;
        await using var db = await factory.CreateDbContextAsync(ct);
        var row = await db.Set<PlatformSessionRecord>().AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, ct);
        var now = clock.GetUtcNow();
        return row is null || row.Issuer != identity.Issuer || row.SubjectId != identity.SubjectId || row.RevokedAt is not null ||
            row.CreatedAt > now || row.ExpiresAt <= now ? null : (Convert.ToBase64String(row.RowVersion), row.ExpiresAt);
    }

    public async Task<bool> RevokeAsync(Guid sessionId, string expectedRevision, Guid correlationId, TimeProvider clock, CancellationToken ct)
    {
        var version = new byte[8];
        if (sessionId == Guid.Empty || correlationId == Guid.Empty || expectedRevision is not { Length: 12 } ||
            !Convert.TryFromBase64String(expectedRevision, version, out var length) || length != 8 ||
            Convert.ToBase64String(version) != expectedRevision) throw new ArgumentException("Invalid platform session.");
        await using var db = await factory.CreateDbContextAsync(ct);
        var row = await db.Set<PlatformSessionRecord>().SingleOrDefaultAsync(x => x.Id == sessionId, ct);
        if (row is null || row.RevokedAt is not null || Convert.ToBase64String(row.RowVersion) != expectedRevision) return false;
        var now = clock.GetUtcNow();
        if (now < row.CreatedAt) throw new InvalidOperationException("Platform session state is unavailable.");
        row.RevokedAt = now;
        db.Add(Audit(PlatformAuditAction.SessionRevoked, row.Id, correlationId, now));
        await db.SaveChangesAsync(ct);
        return true;
    }

    private static PlatformAuditRecord Audit(PlatformAuditAction action, Guid sessionId, Guid correlationId, DateTimeOffset now) =>
        new() { Id = Guid.NewGuid(), Action = (int)action, Outcome = (int)PlatformAuditOutcome.Succeeded,
            SessionId = sessionId, CorrelationId = correlationId, OccurredAt = now };
}

// State revalidation only. A live session ID and matching database identity do
// not prove the caller authenticated. No runtime policy calls this component.
internal sealed class PlatformSessionStateGuard(AutoCare360DbContext db, TimeProvider clock)
{
    internal async Task<DateTimeOffset?> LockAndCheckAsync(Guid sessionId, PlatformIdentityKey identity, Guid assignmentId, CancellationToken ct)
    {
        if (db.Database.CurrentTransaction is null) throw new InvalidOperationException("A protected transaction is required.");
        if (sessionId == Guid.Empty || identity is null || assignmentId == Guid.Empty) return null;
        var session = await db.Set<PlatformSessionRecord>()
            .FromSqlInterpolated($"SELECT * FROM [PlatformSessions] WITH (UPDLOCK, HOLDLOCK) WHERE [Id] = {sessionId}")
            .AsNoTracking().SingleOrDefaultAsync(ct);
        var now = clock.GetUtcNow();
        if (session is null || session.Issuer != identity.Issuer || session.SubjectId != identity.SubjectId ||
            session.RevokedAt is not null || session.CreatedAt > now || session.ExpiresAt <= now) return null;
        var assignment = await db.Set<PlatformAssignmentRecord>()
            .FromSqlInterpolated($"SELECT * FROM [PlatformAccessAssignments] WITH (UPDLOCK, HOLDLOCK) WHERE [Id] = {assignmentId}")
            .AsNoTracking().SingleOrDefaultAsync(ct);
        if (assignment is null || assignment.Issuer != identity.Issuer || assignment.SubjectId != identity.SubjectId ||
            !assignment.IsActive || assignment.Permission != (int)PlatformPermission.SuperAdministrator) return null;
        return session.ExpiresAt;
    }
}
