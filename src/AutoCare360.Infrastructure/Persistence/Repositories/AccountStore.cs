using AutoCare360.Application.Users;
using AutoCare360.Domain.Users;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace AutoCare360.Infrastructure.Persistence.Repositories;

public sealed class AccountStore(IDbContextFactory<AutoCare360DbContext> factory) : IAccountStore
{
    private AutoCare360DbContext? current;
    private AutoCare360DbContext Db => current ?? throw new InvalidOperationException("Account transaction required.");

    public async Task<T> ExecuteAsync<T>(Func<CancellationToken, Task<T>> work, CancellationToken cancellationToken)
    {
        if (current is not null) throw new InvalidOperationException("Nested account transactions are unsupported.");
        await using var db = await factory.CreateDbContextAsync(cancellationToken);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        current = db;
        try
        {
            var result = await work(cancellationToken);
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return result;
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new AccountWriteConflictException();
        }
        catch (DbUpdateException ex) when (ex.InnerException is SqlException sql &&
            sql.Errors.Cast<SqlError>().Any(error => error.Number is 2601 or 2627))
        {
            throw new AccountWriteConflictException();
        }
        finally { current = null; }
    }

    public Task LockTenantAsync(Guid tenantId, CancellationToken ct) =>
        // The same tenant row is locked before every administrator membership or state change.
        Db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT [Id] FROM [Tenants] WITH (UPDLOCK, HOLDLOCK) WHERE [Id] = {tenantId}", ct);

    public Task<Tenant?> FindTenantAsync(string code, CancellationToken ct) =>
        Db.Set<Tenant>().SingleOrDefaultAsync(tenant => tenant.Code == code, ct);

    public Task<Tenant?> FindTenantAsync(Guid id, CancellationToken ct) =>
        Db.Set<Tenant>().SingleOrDefaultAsync(tenant => tenant.Id == id, ct);

    public Task<UserAccount?> FindAccountAsync(Guid tenantId, Guid id, CancellationToken ct) =>
        Db.Users.Include(account => account.Roles).SingleOrDefaultAsync(account => account.TenantId == tenantId && account.Id == id, ct);

    public Task<UserAccount?> FindAccountAsync(Guid tenantId, string login, CancellationToken ct) =>
        Db.Users.Include(account => account.Roles)
            .SingleOrDefaultAsync(account => account.TenantId == tenantId && account.NormalizedLogin == login, ct);

    public Task<int> CountActiveAdministratorsAsync(Guid tenantId, CancellationToken ct) =>
        Db.Users.CountAsync(account => account.TenantId == tenantId && account.State == AccountState.Active &&
            account.Roles.Any(role => role.RoleCode == RoleCatalog.Administrator), ct);

    public Task<AccountChallenge?> FindChallengeAsync(Guid id, CancellationToken ct) =>
        Db.Set<AccountChallenge>().SingleOrDefaultAsync(challenge => challenge.Id == id, ct);

    public void Add(Tenant tenant, Workshop workshop)
    {
        Db.Add(tenant);
        Db.Add(workshop);
    }

    public void Add(UserAccount account) => Db.Add(account);
    public void Add(AccountChallenge challenge) => Db.Add(challenge);
    public void Add(SecurityAuditEvent audit) => Db.Add(audit);
}
