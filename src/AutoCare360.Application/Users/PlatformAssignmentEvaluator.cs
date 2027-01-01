namespace AutoCare360.Application.Users;

// Assignment eligibility alone is never an authentication or authorization decision.
// Internal and not wired to any authentication scheme or production policy.
internal enum PlatformAssignmentEligibility { Ineligible = 0, Eligible = 1 }

internal sealed class PlatformAssignmentEvaluator(string trustedIssuer,
    IPlatformAssignmentReader assignments, IPlatformAuditSink audit, TimeProvider clock)
{
    public async Task<PlatformAssignmentEligibility> EvaluateDirectoryAssignmentAsync(PlatformIdentityKey? identity,
        Guid correlationId, CancellationToken ct) =>
        await EvaluateDirectoryAssignmentAsync(identity, PlatformPermission.GarageDirectoryRead, correlationId, ct);

    // The caller must separately authenticate the provider session. This
    // evaluates the explicit Super Administrator assignment for directory use.
    public async Task<PlatformAssignmentEligibility> EvaluateSuperAdministratorDirectoryAssignmentAsync(PlatformIdentityKey? identity,
        Guid correlationId, CancellationToken ct) =>
        await EvaluateDirectoryAssignmentAsync(identity, PlatformPermission.SuperAdministrator, correlationId, ct);

    private async Task<PlatformAssignmentEligibility> EvaluateDirectoryAssignmentAsync(PlatformIdentityKey? identity,
        PlatformPermission permission, Guid correlationId, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var allowed = false;
        Guid? assignmentId = null;
        if (correlationId != Guid.Empty && IsTrusted(identity))
        {
            try
            {
                var matches = await assignments.FindAsync(identity!, permission, ct);
                ct.ThrowIfCancellationRequested();
                if (matches is { Count: 1 } && matches[0] is { } assignment &&
                    assignment.Id != Guid.Empty && assignment.Identity == identity &&
                    assignment.Permission == permission && assignment.IsActive)
                {
                    allowed = true;
                    assignmentId = assignment.Id;
                }
            }
            catch (Exception) when (!ct.IsCancellationRequested)
            {
                // Store unavailability and malformed results fail closed without logging details.
            }
        }

        try
        {
            await audit.RecordAsync(new PlatformAuditEvent(PlatformAuditAction.DirectoryAssignmentEvaluation,
                allowed ? PlatformAuditOutcome.Eligible : PlatformAuditOutcome.Ineligible,
                correlationId, assignmentId, clock.GetUtcNow()), ct);
            ct.ThrowIfCancellationRequested();
            return allowed ? PlatformAssignmentEligibility.Eligible : PlatformAssignmentEligibility.Ineligible;
        }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            return PlatformAssignmentEligibility.Ineligible;
        }
    }

    private bool IsTrusted(PlatformIdentityKey? identity) =>
        identity is not null && !string.IsNullOrWhiteSpace(trustedIssuer) && trustedIssuer.Length <= 512 &&
        string.Equals(trustedIssuer, trustedIssuer.Trim(), StringComparison.Ordinal) &&
        !trustedIssuer.Any(char.IsControl) &&
        Uri.TryCreate(trustedIssuer, UriKind.Absolute, out var issuerUri) && issuerUri.Scheme == Uri.UriSchemeHttps &&
        issuerUri.UserInfo.Length == 0 && issuerUri.Query.Length == 0 && issuerUri.Fragment.Length == 0 &&
        string.Equals(identity.Issuer, trustedIssuer, StringComparison.Ordinal) &&
        !string.IsNullOrWhiteSpace(identity.SubjectId) && identity.SubjectId.Length <= 256 &&
        string.Equals(identity.SubjectId, identity.SubjectId.Trim(), StringComparison.Ordinal) &&
        !identity.SubjectId.Any(char.IsControl);
}
