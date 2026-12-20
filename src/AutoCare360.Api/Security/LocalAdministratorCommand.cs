using System.Text;
using AutoCare360.Application.Users;
using AutoCare360.Domain.Users;
using AutoCare360.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AutoCare360.Api.Security;

// Interactive operator tool. Credentials never travel through arguments or configuration.
internal static class LocalAdministratorCommand
{
    internal static async Task RunAsync(WebApplication app)
    {
        if (!app.Environment.IsDevelopment() || !app.Configuration.GetValue<bool>("LocalDevelopment:Enabled"))
            throw new InvalidOperationException("Provisioning is available only in explicitly enabled local Development mode.");
        if (Console.IsInputRedirected || Console.IsOutputRedirected)
            throw new InvalidOperationException("Provisioning requires an interactive console for hidden password input.");

        static string ReadRequired(string label)
        {
            Console.Write(label + ": ");
            return Console.ReadLine() ?? throw new InvalidOperationException("Input was cancelled.");
        }
        var tenantCode = AccountText.Normalize(ReadRequired("Tenant code"), 64);
        var login = AccountText.Required(ReadRequired("Administrator login"), 100);
        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AutoCare360DbContext>();
        var tenant = await db.Set<Tenant>().AsNoTracking().SingleOrDefaultAsync(x => x.Code == tenantCode);
        if (tenant is not null)
        {
            Console.WriteLine("Tenant already exists. No account or password was changed; use the existing account recovery procedure if needed.");
            return;
        }
        var tenantName = ReadRequired("Tenant name");
        var workshopCode = ReadRequired("Workshop code");
        var workshopName = ReadRequired("Workshop name");
        var displayName = ReadRequired("Administrator display name");
        var password = ReadPassword("New password (at least 15 characters): ");
        var confirmation = ReadPassword("Confirm password: ");
        if (password != confirmation) throw new InvalidOperationException("Passwords do not match.");
        var blocklist = scope.ServiceProvider.GetRequiredService<IPasswordBlocklist>();
        var count = password.EnumerateRunes().Count();
        if (password.Length > 256 || count is < 15 or > 128 || await blocklist.ContainsAsync(password, default))
            throw new InvalidOperationException("Password does not satisfy the configured password policy.");
        var accounts = scope.ServiceProvider.GetRequiredService<AccountManagement>();
        var store = scope.ServiceProvider.GetRequiredService<IAccountStore>();
        if (!await ProvisionAsync(store, accounts, tenantCode, tenantName, workshopCode, workshopName, login, displayName, password))
        {
            Console.WriteLine("Tenant already exists. No account or password was changed.");
            return;
        }
        Console.WriteLine("Tenant and administrator provisioned. Sign in using the tenant code and administrator login.");
    }

    internal static async Task<bool> ProvisionAsync(IAccountStore store, AccountManagement accounts,
        string tenantCode, string tenantName, string workshopCode, string workshopName, string login, string displayName, string password)
    {
        var normalizedCode = AccountText.Normalize(tenantCode, 64);
        if (await store.ExecuteAsync(token => store.FindTenantAsync(normalizedCode, token), default) is not null) return false;
        var result = await new FirstAdministratorProvisioning(store, accounts).ProvisionAsync(normalizedCode, tenantName,
            workshopCode, workshopName, login, displayName, Guid.NewGuid(), default);
        if (!await accounts.ConsumeChallengeAsync(result.Activation.Id, result.Activation.Secret, ChallengePurpose.Activation, password, default))
            throw new InvalidOperationException("Activation failed; the pending account requires the approved recovery procedure.");
        return true;
    }

    private static string ReadPassword(string prompt)
    {
        Console.Write(prompt);
        var value = new StringBuilder();
        while (true)
        {
            var key = Console.ReadKey(intercept: true);
            if (key.Key == ConsoleKey.Enter) break;
            if (key.Key == ConsoleKey.Backspace) { if (value.Length > 0) value.Length--; }
            else if (!char.IsControl(key.KeyChar) && value.Length < 256) value.Append(key.KeyChar);
        }
        Console.WriteLine();
        return value.ToString();
    }
}
