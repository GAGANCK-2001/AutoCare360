using System.Data.Common;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace AutoCare360.PlatformDemoValidation;

// Synthetic-only SQL fault injection. Never registered in the application.
internal sealed class ServiceRequestWriteFault : DbCommandInterceptor
{
    internal string? FailTable { get; set; }
    internal bool Injected { get; private set; }
    internal TaskCompletionSource? AuditEntered { get; private set; }
    internal TaskCompletionSource? AuditRelease { get; private set; }
    internal void Arm(string table) { FailTable = table; Injected = false; }
    internal void Disarm() => FailTable = null;
    internal void PauseAudit()
    {
        AuditEntered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        AuditRelease = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }
    internal void ResumeAudit() { AuditRelease?.TrySetResult(); }
    private void Before(DbCommand command)
    {
        if (FailTable is { } table && command.CommandText.Contains("INSERT INTO [" + table + "]", StringComparison.Ordinal))
        { Injected = true; throw new InvalidOperationException("Synthetic write failure."); }
    }
    private async Task BeforeAsync(DbCommand command, CancellationToken ct)
    {
        Before(command);
        if (AuditEntered is { } entered && AuditRelease is { } release &&
            command.CommandText.Contains("INSERT INTO [PlatformOperationAuditEvents]", StringComparison.Ordinal))
        { AuditEntered = null; entered.TrySetResult(); await release.Task.WaitAsync(ct); }
    }
    public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken ct = default)
    { await BeforeAsync(command, ct); return result; }
    public override async ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken ct = default)
    { await BeforeAsync(command, ct); return result; }
}
