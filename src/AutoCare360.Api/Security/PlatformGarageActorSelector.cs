using AutoCare360.Application.Users;
using Microsoft.AspNetCore.Authentication;

namespace AutoCare360.Api.Security;

// This is a request-scoped selection result, not a durable credential. It is not
// registered in the application and must not be used to bypass a write boundary.
internal sealed record PlatformGarageActor(Guid AssignmentId, Guid GarageId);
// Eligibility is not proof an operation was authorized or completed.
internal sealed record PlatformGarageSelectionAudit(Guid CorrelationId, Guid? AssignmentId, Guid? GarageId, bool Eligible);
internal interface IPlatformGarageSelectionAudit
{
    Task RecordAsync(PlatformGarageSelectionAudit selection, CancellationToken ct);
}
internal interface IPlatformGarageSelectionReader
{
    Task<bool> IsActiveGarageAsync(Guid garageId, CancellationToken ct);
}

// Not registered with runtime policies. Later operation authorization must recheck
// the assignment and session in its transaction, and audit the actual operation.
internal sealed class PlatformGarageActorSelector(string trustedIssuer, IPlatformAssignmentReader assignments,
    IPlatformGarageSelectionReader garages, IPlatformGarageSelectionAudit audit)
{
    internal async Task<PlatformGarageActor?> SelectAsync(HttpContext http, Guid garageId, Guid correlationId, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        Guid? assignmentId = null;
        var allowed = false;
        try
        {
            if (garageId != Guid.Empty && correlationId != Guid.Empty &&
                Uri.TryCreate(trustedIssuer, UriKind.Absolute, out var issuer) && issuer.Scheme == Uri.UriSchemeHttps &&
                issuer.UserInfo.Length == 0 && issuer.Query.Length == 0 && issuer.Fragment.Length == 0 &&
                trustedIssuer.Length <= 512 && trustedIssuer == trustedIssuer.Trim() && !trustedIssuer.Any(char.IsControl))
            {
                var result = await http.AuthenticateAsync(PlatformAuthentication.CookieScheme);
                var identity = result.Succeeded && result.Ticket?.AuthenticationScheme == PlatformAuthentication.CookieScheme && result.Principal is not null
                    ? PlatformDirectoryAssignmentAuthorization.FromPlatformSession(result.Principal, trustedIssuer) : null;
                if (identity is not null && identity.Issuer == trustedIssuer &&
                    !string.IsNullOrWhiteSpace(identity.SubjectId) && identity.SubjectId.Length <= 256 &&
                    identity.SubjectId == identity.SubjectId.Trim() && !identity.SubjectId.Any(char.IsControl))
                {
                    var found = await assignments.FindAsync(identity, PlatformPermission.SuperAdministrator, ct);
                    if (found is { Count: 1 } && found[0] is { } assignment && assignment.Id != Guid.Empty &&
                        assignment.Identity == identity && assignment.Permission == PlatformPermission.SuperAdministrator && assignment.IsActive)
                    {
                        assignmentId = assignment.Id;
                        allowed = await garages.IsActiveGarageAsync(garageId, ct);
                    }
                }
            }
        }
        catch (Exception) when (!ct.IsCancellationRequested) { allowed = false; }

        try
        {
            ct.ThrowIfCancellationRequested();
            await audit.RecordAsync(new(correlationId, assignmentId, garageId == Guid.Empty ? null : garageId, allowed), ct);
            ct.ThrowIfCancellationRequested();
            return allowed && assignmentId is { } id ? new(id, garageId) : null;
        }
        catch (Exception) when (!ct.IsCancellationRequested) { return null; }
    }
}
