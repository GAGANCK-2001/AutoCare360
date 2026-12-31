using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;

namespace AutoCare360.KeycloakSqlDemo;

// Preserve the application's normal sanitized 500 response while showing a
// fixed category in the private console. No message, URL, claims or token is
// included. This diagnostic is registered only by the isolated test host.
internal sealed class DemoCallbackDiagnostics(Action<string> report) : IExceptionHandler
{
    public ValueTask<bool> TryHandleAsync(HttpContext context, Exception exception, CancellationToken cancellationToken)
    {
        if (context.Request.Path == "/api/v1/auth/platform/callback")
            report("DEMO_CALLBACK_FAILURE=" + Classify(exception));
        return ValueTask.FromResult(false);
    }

    internal static string Classify(Exception exception)
    {
        for (Exception? current = exception; current is not null; current = current.InnerException)
        {
            var stack = current.StackTrace ?? "";
            if (stack.Contains("DeniedDatabaseProxy", StringComparison.Ordinal)) return "blocked-database-service";
            if (stack.Contains("LocalPlatformTicketStore", StringComparison.Ordinal)) return "platform-session-store";
            if (stack.Contains("LocalKeycloakBackchannel", StringComparison.Ordinal)) return "provider-backchannel";
            if (current is System.Security.Cryptography.CryptographicException) return "cryptography";
            if (current is HttpRequestException) return "provider-network";
        }
        return exception is InvalidOperationException ? "invalid-operation" : "other";
    }
}
