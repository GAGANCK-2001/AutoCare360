using AutoCare360.Domain.Users;

namespace AutoCare360.Application.Users;

// Trusted operator only. Approval references are drawn from the verified operational workflow.
public sealed class FirstAdministratorProvisioning(IAccountStore store, AccountManagement accounts)
{
    public Task<(Guid TenantId, Guid WorkshopId, Guid AccountId, AccountChallengeReceipt Activation)> ProvisionAsync(
        string tenantCode, string tenantName, string workshopCode, string workshopName,
        string login, string displayName, Guid approvedOperationId, CancellationToken ct, string? workshopTimeZone = null)
    {
        if (approvedOperationId == Guid.Empty) throw new ArgumentException("Tenant-owner approval reference is required.");
        return store.ExecuteAsync(async token =>
        {
            var tenant = new Tenant(tenantCode, tenantName);
            if (await store.FindTenantAsync(tenant.Code, token) is not null)
                throw new InvalidOperationException("Tenant already exists.");
            var workshop = new Workshop(tenant.Id, workshopCode, workshopName);
            if (workshopTimeZone is not null) workshop.SetTimeZone(workshopTimeZone);
            var employee = new UserAccount(tenant.Id, login, displayName);
            employee.AssignRole(tenant.Id, RoleCatalog.Administrator);
            store.Add(tenant, workshop);
            store.Add(employee);
            var receipt = accounts.Issue(employee, ChallengePurpose.Activation, null);
            store.Add(new SecurityAuditEvent(tenant.Id, employee.Id, null, "tenant.bootstrap.approved", approvedOperationId));
            return (tenant.Id, workshop.Id, employee.Id, receipt);
        }, ct);
    }

    // Used only by an independent operator after tenant-owner approval, including
    // when the first administrator's original activation challenge has expired.
    public Task<AccountChallengeReceipt> ReissueAdministratorChallengeAsync(
        Guid tenantId, Guid accountId, Guid approvedOperationId, CancellationToken ct)
    {
        if (approvedOperationId == Guid.Empty) throw new ArgumentException("Tenant-owner approval reference is required.");
        return store.ExecuteAsync(async token =>
        {
            await store.LockTenantAsync(tenantId, token);
            var tenant = await store.FindTenantAsync(tenantId, token);
            var account = await store.FindAccountAsync(tenantId, accountId, token);
            if (tenant?.IsActive != true || account is null || account.State == AccountState.Inactive ||
                !account.Roles.Any(role => role.RoleCode == RoleCatalog.Administrator))
                throw new InvalidOperationException("Account is not eligible for independent administrator recovery.");
            account.InvalidateSecurityState();
            var purpose = account.State == AccountState.PendingActivation ? ChallengePurpose.Activation : ChallengePurpose.Recovery;
            var receipt = accounts.Issue(account, purpose, null);
            store.Add(new SecurityAuditEvent(tenantId, accountId, null, "tenant.bootstrap.approved", approvedOperationId));
            return receipt;
        }, ct);
    }
}
