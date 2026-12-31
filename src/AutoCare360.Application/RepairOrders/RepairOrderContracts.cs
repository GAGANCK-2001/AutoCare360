using AutoCare360.Domain.Service;
using AutoCare360.Application.ServiceRequests;

namespace AutoCare360.Application.RepairOrders;

public sealed record RepairOrderDto(Guid Id, string OrderNumber, Guid SourceRequestId, string SourceRequestNumber,
    Guid CustomerId, Guid VehicleId, RepairOrderStatus Status, IntakeDetails Intake, Guid CreatedById,
    DateTime CreatedAtUtc, string Version);
public sealed record RepairOrderPage(IReadOnlyList<RepairOrderDto> Items, int PageNumber, int PageSize, int TotalCount)
{
    public int TotalPages => TotalCount / PageSize + (TotalCount % PageSize == 0 ? 0 : 1);
    public bool HasPreviousPage => PageNumber > 1 && TotalPages > 0;
    public bool HasNextPage => PageNumber < TotalPages;
}
public interface IRepairOrderRepository
{
    Task<RepairOrderDto> ConvertAsync(Guid sourceId, string version, string key, Guid actor, CancellationToken ct);
    Task<RepairOrderDto?> GetAsync(Guid id, CancellationToken ct);
    Task<RepairOrderPage> ListAsync(int pageNumber, int pageSize, CancellationToken ct);
}

public sealed class RepairOrderService(IRepairOrderRepository repository, ICurrentActor actor)
{
    public Task<RepairOrderDto> ConvertAsync(Guid id, string? version, string? key, CancellationToken ct)
    {
        var normalized = ValidateConversion(version, key);
        return repository.ConvertAsync(id, normalized, key!, actor.EmployeeId, ct);
    }

    internal static string ValidateConversion(string? version, string? key)
    {
        if (string.IsNullOrWhiteSpace(key) || key.Length is < 16 or > 128 || key.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('-' or '_')))
            throw Invalid("Idempotency-Key", "A random key of 16 to 128 URL-safe characters is required.");
        byte[] token;
        try { token = Convert.FromBase64String(version ?? ""); }
        catch (FormatException) { throw Invalid("version", "A valid version is required."); }
        if (token.Length != 8) throw Invalid("version", "A valid version is required.");
        return Convert.ToBase64String(token);
    }

    public async Task<RepairOrderDto> GetAsync(Guid id, CancellationToken ct) =>
        await repository.GetAsync(id, ct) ?? throw new ServiceRequestNotFoundException();

    public Task<RepairOrderPage> ListAsync(int pageNumber, int pageSize, CancellationToken ct)
    {
        if (pageNumber < 1) throw Invalid("pageNumber", "Page number must be positive.");
        if (pageSize is < 1 or > 100) throw Invalid("pageSize", "Page size must be between 1 and 100.");
        return repository.ListAsync(pageNumber, pageSize, ct);
    }

    private static ServiceRequestValidationException Invalid(string field, string message) =>
        new(new Dictionary<string, string[]> { [field] = [message] });
}
