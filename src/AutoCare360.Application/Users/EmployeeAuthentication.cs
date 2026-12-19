
using AutoCare360.Domain.Users;

namespace AutoCare360.Application.Users;

public sealed record CurrentEmployee(Guid UserId, string DisplayName, Guid TenantId, string TenantCode,
    IReadOnlyList<string> Roles, IReadOnlyList<string> Permissions);

public sealed record ActiveEmployeeSession(byte[] ProtectedTicket, long SecurityVersion, CurrentEmployee Employee);
public sealed record PendingEmployeeAuthentication(VerifiedEmployee Employee);

public interface IEmployeeSessionStore
{
    Task<CurrentEmployee?> CreateAsync(EmployeeSession session, string? replaces, CancellationToken ct);
    Task<ActiveEmployeeSession?> RetrieveAsync(string id, TimeSpan idleTimeout, CancellationToken ct);
    Task RevokeAsync(string id, CancellationToken ct);
}

public sealed class AuthenticationUnavailableException() : Exception("Authentication is temporarily unavailable.");
public sealed class AuthenticationRejectedException() : Exception("Authentication could not be completed.");
public sealed class PasswordPolicyException() : ArgumentException("Password does not meet the approved password policy.");

public sealed class EmployeeAuthentication(AccountManagement accounts)
{
    // This credential result carries no session or permission claims. A future MFA flow
    // must bind it to a short-lived, single-use factor challenge before issuing a ticket.
    public async Task<PendingEmployeeAuthentication?> VerifyAsync(string tenantCode, string login, string password, CancellationToken ct)
    {
        var employee = await accounts.VerifyCredentialsAsync(tenantCode, login, password, ct);
        return employee is null ? null : new(employee);
    }

    public Task<bool> ChangePasswordAsync(VerifiedEmployee employee, string current, string replacement, CancellationToken ct) =>
        accounts.ChangePasswordAsync(employee.TenantId, employee.Id, current, replacement, ct, employee.SecurityVersion);
}
