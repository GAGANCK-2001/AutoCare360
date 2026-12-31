using AutoCare360.Application.Users;

namespace AutoCare360.KeycloakSqlDemo;

internal enum RequestCleanupDecision { NoGrant, Revoke, VerifyInactive, Uncertain }

internal static class KeycloakRequestCleanup
{
    // A grant is recoverable only when exactly one assignment for the expected
    // identity matches exactly one audit record bearing this run's correlation.
    internal static RequestCleanupDecision Decide(PlatformIdentityKey expected, IReadOnlyList<PlatformAccessAssignment> matches,
        IReadOnlyList<Guid?> grants, bool allowMissing)
    {
        if (matches.Count == 0) return allowMissing && grants.Count == 0 ? RequestCleanupDecision.NoGrant : RequestCleanupDecision.Uncertain;
        if (matches.Count != 1 || grants.Count != 1 || matches[0].Id == Guid.Empty || grants[0] != matches[0].Id ||
            matches[0].Identity != expected || matches[0].Permission != PlatformPermission.SuperAdministrator ||
            string.IsNullOrEmpty(matches[0].Revision)) return RequestCleanupDecision.Uncertain;
        return matches[0].IsActive ? RequestCleanupDecision.Revoke : RequestCleanupDecision.VerifyInactive;
    }
}
