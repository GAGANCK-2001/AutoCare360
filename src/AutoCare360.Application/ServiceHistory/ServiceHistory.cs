namespace AutoCare360.Application.ServiceHistory;

public sealed record ServiceHistoryItem(Guid DeliveryId, DateTime CompletedAtUtc, Guid OrderId,
    Guid ExecutionId, Guid EstimateId, Guid RevisionId, Guid InvoiceId);
public sealed record ServiceHistoryPage(IReadOnlyList<ServiceHistoryItem> Items, int PageNumber, int PageSize, long TotalCount);

public sealed class HistoryPagingException() : Exception("Use a positive page and a size from 1 to 100.");
public sealed class HistoryNotFoundException() : Exception("Vehicle not found.");
public sealed class HistoryConflictException() : Exception("Service history changed during the read.");
public sealed class HistoryUnavailableException() : Exception("Service history is temporarily unavailable.");

public interface IServiceHistoryReader
{
    Task<ServiceHistoryPage> ReadAsync(Guid vehicleId, int page, int size, CancellationToken ct);
}

public sealed class ServiceHistoryService(IServiceHistoryReader reader)
{
    public Task<ServiceHistoryPage> ReadAsync(Guid vehicleId, int page, int size, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (page < 1 || size is < 1 or > 100) throw new HistoryPagingException();
        return reader.ReadAsync(vehicleId, page, size, ct);
    }
}