using System.Security.Claims;
using AutoCare360.Application.Users;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;

namespace AutoCare360.Api.Security;

// Deliberately not registered or attached to the production deny-all policy.
// A future activation must supply a trusted server-side issuer and review the
// complete bootstrap, MFA, auditing and provider-session lifecycle first.
internal sealed class PlatformDirectoryAssignmentRequirement : IAuthorizationRequirement;

internal sealed class PlatformDirectoryAssignmentAuthorization(
    string trustedIssuer, IPlatformAssignmentReader assignments, IPlatformAuditSink audit, TimeProvider clock,
    bool requireSuperAdministrator = false)
    : AuthorizationHandler<PlatformDirectoryAssignmentRequirement>
{
    protected override async Task HandleRequirementAsync(AuthorizationHandlerContext context, PlatformDirectoryAssignmentRequirement requirement)
    {
        if (context.Resource is not HttpContext http) return;
        PlatformIdentityKey? identity = null;
        try
        {
            // Authenticate the named server-side cookie itself; context.User and any
            // caller-supplied identity/claim are not proof of provider authentication.
            var result = await http.AuthenticateAsync(PlatformAuthentication.CookieScheme);
            if (result.Succeeded && result.Ticket?.AuthenticationScheme == PlatformAuthentication.CookieScheme && result.Principal is not null)
                identity = FromPlatformSession(result.Principal, trustedIssuer);
        }
        catch (Exception) when (!http.RequestAborted.IsCancellationRequested) { }

        var evaluator = new PlatformAssignmentEvaluator(trustedIssuer, assignments, audit, clock);
        var eligibility = requireSuperAdministrator
            ? await evaluator.EvaluateSuperAdministratorDirectoryAssignmentAsync(identity, Guid.NewGuid(), http.RequestAborted)
            : await evaluator.EvaluateDirectoryAssignmentAsync(identity, Guid.NewGuid(), http.RequestAborted);
        if (eligibility == PlatformAssignmentEligibility.Eligible)
            context.Succeed(requirement);
    }

    internal static PlatformIdentityKey? FromPlatformSession(ClaimsPrincipal principal, string issuer)
    {
        var identities = principal.Identities.Where(i => i.IsAuthenticated && i.AuthenticationType == PlatformAuthentication.CookieScheme).ToArray();
        if (identities.Length != 1) return null;
        var identity = identities[0];
        if (issuer == PlatformAuthentication.KeycloakIssuer)
        {
            var issuers = identity.FindAll("platform-provider-issuer").Select(c => c.Value).Take(2).ToArray();
            var subjects = identity.FindAll("sub").Select(c => c.Value).Take(2).ToArray();
            return issuers is [var actual] && actual == issuer && subjects is [var subject] ? new(issuer, subject) : null;
        }

        var tenants = identity.FindAll("tid").Select(c => c.Value).Take(2).ToArray();
        var subjectsEntra = identity.FindAll("oid").Select(c => c.Value).Take(2).ToArray();
        if (tenants is not [var tenantText] || subjectsEntra is not [var subjectText] ||
            !Guid.TryParse(tenantText, out var tenant) || tenant == Guid.Empty ||
            !Guid.TryParse(subjectText, out var subjectId) || subjectId == Guid.Empty ||
            issuer != $"https://login.microsoftonline.com/{tenant:D}/v2.0") return null;
        return new(issuer, subjectId.ToString("D"));
    }
}
