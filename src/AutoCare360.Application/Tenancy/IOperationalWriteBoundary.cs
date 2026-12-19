using AutoCare360.Application.Users;

namespace AutoCare360.Application.Tenancy;

public interface IOperationalWriteBoundary
{
    Task ExecuteAsync(VerifiedEmployee employee, string sessionId, string permission,
        Func<Task<bool>> operation, CancellationToken ct);
}

public sealed class OperationalPermissionDeniedException() : Exception("Permission is required for this operation.");
