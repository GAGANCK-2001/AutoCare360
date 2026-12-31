using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Security.AccessControl;
using System.Security.Cryptography.X509Certificates;
using System.Security.Principal;
using AutoCare360.Api.Security;
using AutoCare360.Application.Users;
using AutoCare360.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace AutoCare360.KeycloakSqlDemo;

// Explicit test executable mode, fixed isolated target and real local Keycloak.
internal static class BoundSessionValidation
{
    internal static async Task<int> RunAsync()
    {
        var stage = "preflight";
        string? root = null;
        try
        {
            if (!OperatingSystem.IsWindows() || !string.Equals(Environment.MachineName, "MSI", StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException();
            var secret = Required("AC360_CLIENT_SECRET");
            using var certificate = X509CertificateLoader.LoadPkcs12FromFile(Required("AC360_CERTIFICATE"), Required("AC360_CERTIFICATE_PASSWORD"));
            _ = Required("AC360_DEMO_USER"); _ = Required("AC360_DEMO_PASSWORD"); _ = Required("AC360_BROWSER");
            await VerifyMaster();
            var before = await ReadSnapshot();
            if (before.Migrations != 17 || before.Garages != 2 || before.Customers != 2 || before.Employees != 1 ||
                before.Sessions.Count != 4 || before.Audits.Count != 36 || before.Assignments.Count != 7 ||
                before.Sessions.Values.Any(x => x.RevokedAt is null) || before.Assignments.Values.Any(x => x.Active) ||
                before.Sessions.Values.Any(x => x.Issuer != PlatformAuthentication.KeycloakIssuer ||
                    x.Subject is not ("synthetic-session-state" or "synthetic-oidc-ticket-subject"))) throw new InvalidOperationException();
            Console.WriteLine("ISOLATED_SESSION_PREFLIGHT=PASS");

            stage = "host startup";
            var sid = WindowsIdentity.GetCurrent().User ?? throw new InvalidOperationException();
            var security = new DirectorySecurity(); security.SetOwner(sid); security.SetAccessRuleProtection(true, false);
            security.AddAccessRule(new FileSystemAccessRule(sid, FileSystemRights.FullControl,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
            root = Path.Combine(Path.GetTempPath(), "ac360-bound-session-" + Guid.NewGuid().ToString("N"));
            FileSystemAclExtensions.Create(new DirectoryInfo(root), security);
            File.WriteAllText(Path.Combine(root, "blocklist.txt"), "synthetic-blocked-password\n");
            Environment.SetEnvironmentVariable("ASPNETCORE_TEST_CONTENTROOT_AUTOCARE360_API", Path.GetFullPath("src/AutoCare360.Api"));
            var options = new DbContextOptionsBuilder<AutoCare360DbContext>().UseSqlServer(BoundSessionTarget.Connection(BoundSessionTarget.Catalog))
                .AddInterceptors(new BoundSessionSqlGuard(), new BoundSessionCommandGuard()).Options;
            var capture = new BoundSessionCapture();
            using (var host = new BoundSessionHost(root, secret, certificate, new BoundSessionFactory(options), capture))
            {
                host.UseKestrel();
                using var ignored = host.CreateClient();
                var addresses = host.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()?.Addresses;
                if (addresses is null || addresses.Count == 0 || addresses.Any(a => !Uri.TryCreate(a, UriKind.Absolute, out var u) ||
                    u.Scheme != "https" || u.Port != 55643 || u.Host != "localhost")) throw new InvalidOperationException();
                var listeners = IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners().Where(x => x.Port == 55643).ToArray();
                if (listeners.Length == 0 || listeners.Any(x => !IPAddress.IsLoopback(x.Address))) throw new InvalidOperationException();
                Console.WriteLine("BOUND_SESSION_LOOPBACK_LISTENER=PASS");
                using (var scope = host.Services.CreateScope())
                {
                    try { _ = scope.ServiceProvider.GetRequiredService<IDbContextFactory<AutoCare360DbContext>>(); throw new InvalidOperationException(); }
                    catch (InvalidOperationException) when (host.BlockedAttempts == 1) { }
                    try { _ = scope.ServiceProvider.GetRequiredService<IAccountStore>().FindTenantAsync(Guid.Empty, default); throw new InvalidOperationException(); }
                    catch (InvalidOperationException) when (host.BlockedAttempts == 2) { }
                }
                if (host.BlockedAttempts != 2) throw new InvalidOperationException();
                host.ResetCounter();
                stage = "private browser validation";
                await RunBrowser();
                if (host.BlockedAttempts != 0 || capture.Snapshot() is null) throw new InvalidOperationException();
                Console.WriteLine("NORMAL_DATABASE_SERVICES_BLOCKED=PASS");
            }

            stage = "post-run state verification";
            var after = await ReadSnapshot();
            var bound = capture.Snapshot() ?? throw new InvalidOperationException();
            if (after.Migrations != 17 || after.Garages != 2 || after.Customers != 2 || after.Employees != 1 ||
                after.Sessions.Count != before.Sessions.Count + 1 || after.Audits.Count != before.Audits.Count + 2 ||
                !SameExisting(before.Sessions, after.Sessions) || !SameExisting(before.Audits, after.Audits) ||
                !SameExisting(before.Assignments, after.Assignments) || after.Assignments.Count != before.Assignments.Count ||
                after.Assignments.Values.Any(x => x.Active) || after.Sessions.Values.Any(x => x.RevokedAt is null) ||
                !after.Sessions.TryGetValue(bound.Id, out var newSession) || newSession.Issuer != bound.Identity.Issuer ||
                newSession.Subject != bound.Identity.SubjectId || newSession.RevokedAt is null ||
                after.Audits.Values.Count(x => x.SessionId == bound.Id && x.Action == (int)PlatformAuditAction.SessionCreated) != 1 ||
                after.Audits.Values.Count(x => x.SessionId == bound.Id && x.Action == (int)PlatformAuditAction.SessionRevoked) != 1)
                throw new InvalidOperationException();
            Console.WriteLine("BOUND_SQL_SESSION_REVOKED_AND_AUDITED=PASS");
            Console.WriteLine("PRIOR_RECORDS_UNCHANGED=PASS");
            Console.WriteLine("NO_PLATFORM_ASSIGNMENT_CREATED=PASS");
            return 0;
        }
        catch (Exception ex)
        {
            Console.WriteLine("BOUND_SESSION_STOP_STAGE=" + stage);
            Console.WriteLine("FAILURE_TYPE=" + ex.GetType().Name);
            if (ex is SqlException sql) Console.WriteLine("SQL_ERROR_NUMBER=" + sql.Number);
            Console.WriteLine("Check isolated session and audit state before any retry.");
            return 1;
        }
        finally
        {
            if (root is not null && Directory.Exists(root))
            {
                var temp = Path.GetFullPath(Path.GetTempPath()).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
                var full = Path.GetFullPath(root);
                if (full.StartsWith(temp, StringComparison.OrdinalIgnoreCase) && Path.GetFileName(full).StartsWith("ac360-bound-session-", StringComparison.Ordinal))
                    Directory.Delete(full, true);
            }
        }
    }

    private static string Required(string name) => Environment.GetEnvironmentVariable(name) is { Length: > 0 } value ? value : throw new InvalidOperationException();

    private static async Task VerifyMaster()
    {
        await using var connection = new SqlConnection(BoundSessionTarget.Connection("master"));
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT CONCAT(CONVERT(nvarchar(128),SERVERPROPERTY('MachineName')),'|',CONVERT(nvarchar(128),SERVERPROPERTY('InstanceName')),'|',DB_NAME()), CONVERT(int,HAS_PERMS_BY_NAME(NULL,NULL,'VIEW ANY DATABASE')), DB_ID(N'AutoCare360_PlatformTicket_Integration')";
        await using var reader = await command.ExecuteReaderAsync();
        if (!await reader.ReadAsync() || !string.Equals(reader.GetString(0), "MSI|SQLEXPRESS|master", StringComparison.OrdinalIgnoreCase) ||
            reader.IsDBNull(1) || reader.GetInt32(1) != 1 || reader.IsDBNull(2)) throw new InvalidOperationException();
    }

    private static async Task RunBrowser()
    {
        var start = new ProcessStartInfo("node") { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
        start.Environment.Remove("AC360_CLIENT_SECRET"); start.Environment.Remove("AC360_CERTIFICATE_PASSWORD");
        start.ArgumentList.Add(Path.GetFullPath("tests/Integration/LocalKeycloak/browser.cjs"));
        using var process = Process.Start(start) ?? throw new InvalidOperationException();
        var stdout = process.StandardOutput.ReadToEndAsync(); var stderr = process.StandardError.ReadToEndAsync();
        try { await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(75)); }
        catch (TimeoutException) { process.Kill(true); throw; }
        var lines = (await stdout).Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        _ = await stderr; // Diagnostics can contain URLs; never emit them.
        if (process.ExitCode != 0) throw new InvalidOperationException();
        foreach (var expected in new[] { "SIGN_IN_CALLBACK_VALIDATED_SESSION=PASS", "CALLBACK_REPLAY_DENIED=PASS",
            "PRODUCTION_PLATFORM_DIRECTORY_POLICY_DENIES=PASS", "LOGOUT_AND_SESSION_DENIAL=PASS" })
        {
            if (!lines.Contains(expected, StringComparer.Ordinal)) throw new InvalidOperationException();
            Console.WriteLine(expected);
        }
    }

    private static bool SameExisting<T>(IReadOnlyDictionary<Guid, T> before, IReadOnlyDictionary<Guid, T> after) where T : notnull =>
        before.All(x => after.TryGetValue(x.Key, out var value) && EqualityComparer<T>.Default.Equals(x.Value, value));
    private sealed record SessionRow(string Issuer, string Subject, DateTimeOffset CreatedAt, DateTimeOffset ExpiresAt, DateTimeOffset? RevokedAt, string Revision);
    private sealed record AuditRow(int Action, int Outcome, Guid CorrelationId, Guid? AssignmentId, Guid? SessionId, DateTimeOffset OccurredAt);
    private sealed record AssignmentRow(string Issuer, string Subject, int Permission, bool Active, string Revision);
    private sealed record Snapshot(int Migrations, int Garages, int Customers, int Employees,
        Dictionary<Guid, SessionRow> Sessions, Dictionary<Guid, AuditRow> Audits, Dictionary<Guid, AssignmentRow> Assignments);

    private static async Task<Snapshot> ReadSnapshot()
    {
        await using var connection = new SqlConnection(BoundSessionTarget.Connection(BoundSessionTarget.Catalog));
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT CONCAT(CONVERT(nvarchar(128),SERVERPROPERTY('MachineName')),'|',CONVERT(nvarchar(128),SERVERPROPERTY('InstanceName')),'|',DB_NAME()), IIF((SELECT COUNT(*) FROM dbo.__EFMigrationsHistory)=17 AND EXISTS(SELECT 1 FROM dbo.__EFMigrationsHistory WHERE MigrationId=N'20261230044721_AddPlatformSessionFoundation'),17,-1), IIF((SELECT COUNT(*) FROM dbo.Tenants)=2 AND (SELECT COUNT(*) FROM dbo.Tenants WHERE (Code=N'PDEMO-NORTH' AND Name=N'Synthetic North') OR (Code=N'PDEMO-SOUTH' AND Name=N'Synthetic South'))=2,2,-1), IIF((SELECT COUNT(*) FROM dbo.Customers)=2 AND (SELECT COUNT(*) FROM dbo.Customers WHERE Email IN (N'north@example.test',N'south@example.test'))=2,2,-1), IIF((SELECT COUNT(*) FROM dbo.EmployeeAccounts)=1 AND (SELECT COUNT(*) FROM dbo.EmployeeAccounts WHERE UserLogin=N'synthetic-staged-employee' AND State=0 AND PasswordHash IS NULL)=1,1,-1); SELECT Id,Issuer,SubjectId,CreatedAt,ExpiresAt,RevokedAt,RowVersion FROM dbo.PlatformSessions; SELECT Id,Action,Outcome,CorrelationId,AssignmentId,SessionId,OccurredAt FROM dbo.PlatformAccessAuditEvents; SELECT Id,Issuer,SubjectId,Permission,IsActive,RowVersion FROM dbo.PlatformAccessAssignments";
        await using var reader = await command.ExecuteReaderAsync();
        if (!await reader.ReadAsync() || !string.Equals(reader.GetString(0), "MSI|SQLEXPRESS|" + BoundSessionTarget.Catalog, StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException();
        var migrations = reader.GetInt32(1); var garages = reader.GetInt32(2); var customers = reader.GetInt32(3); var employees = reader.GetInt32(4);
        var sessions = new Dictionary<Guid, SessionRow>(); var audits = new Dictionary<Guid, AuditRow>(); var assignments = new Dictionary<Guid, AssignmentRow>();
        if (!await reader.NextResultAsync()) throw new InvalidOperationException();
        while (await reader.ReadAsync()) sessions.Add(reader.GetGuid(0), new(reader.GetString(1), reader.GetString(2), reader.GetFieldValue<DateTimeOffset>(3), reader.GetFieldValue<DateTimeOffset>(4), reader.IsDBNull(5) ? null : reader.GetFieldValue<DateTimeOffset>(5), Convert.ToBase64String((byte[])reader.GetValue(6))));
        if (!await reader.NextResultAsync()) throw new InvalidOperationException();
        while (await reader.ReadAsync()) audits.Add(reader.GetGuid(0), new(reader.GetInt32(1), reader.GetInt32(2), reader.GetGuid(3), reader.IsDBNull(4) ? null : reader.GetGuid(4), reader.IsDBNull(5) ? null : reader.GetGuid(5), reader.GetFieldValue<DateTimeOffset>(6)));
        if (!await reader.NextResultAsync()) throw new InvalidOperationException();
        while (await reader.ReadAsync()) assignments.Add(reader.GetGuid(0), new(reader.GetString(1), reader.GetString(2), reader.GetInt32(3), reader.GetBoolean(4), Convert.ToBase64String((byte[])reader.GetValue(5))));
        return new(migrations, garages, customers, employees, sessions, audits, assignments);
    }
}
