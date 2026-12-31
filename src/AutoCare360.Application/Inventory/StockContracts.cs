using AutoCare360.Domain.Inventory;
using AutoCare360.Application.ServiceRequests;

namespace AutoCare360.Application.Inventory;

public sealed record StockCommand(string Action, Guid Id = default, Guid PartId = default, Guid LocationId = default,
    Guid OrderId = default, decimal Quantity = 0, bool Damaged = false, string? Sku = null,
    string? Description = null, string? Unit = null, string? Reference = null, string? Reason = null,
    string? Version = null, string? Key = null);
public sealed record StockPartDto(Guid Id, string Sku, string Description, string Unit);
public sealed record StockOrderDto(Guid Id, string OrderNumber);
public sealed record StockLocationDto(Guid Id, Guid WorkshopId);
public sealed record StockBalanceDto(Guid Id, Guid PartId, Guid LocationId, decimal OnHand, decimal Reserved,
    decimal Damaged, decimal Available, string Version);
public sealed record StockReservationDto(Guid Id, Guid BalanceId, Guid OrderId, decimal Quantity, bool Released, string Version);
public sealed record StockAdjustmentDto(Guid Id, Guid BalanceId, decimal Delta, bool Damaged, string Reason,
    Guid RequestedBy, DateTime RequestedAtUtc, Guid? ApprovedBy, DateTime? ApprovedAtUtc, string Version);
public sealed record StockMovementDto(Guid Id, Guid BalanceId, string Kind, decimal Quantity, Guid ActorId,
    DateTime AtUtc, string? Reference, Guid? ReservationId, Guid? AdjustmentId);
public sealed record StockResult(StockPartDto? Part = null, StockLocationDto? Location = null,
    StockBalanceDto? Balance = null, StockReservationDto? Reservation = null,
    StockAdjustmentDto? Adjustment = null, StockMovementDto? Movement = null);
public sealed record StockPage<T>(IReadOnlyList<T> Items, int PageNumber, int PageSize, int TotalCount);
public interface IStockRepository
{
    Task<StockResult> ExecuteAsync(StockCommand command, Guid actor, CancellationToken ct);
    Task<StockPage<StockPartDto>> PartsAsync(int page, int size, string? search, CancellationToken ct);
    Task<StockPage<StockOrderDto>> OrdersAsync(int page, int size, CancellationToken ct);
    Task<StockPage<StockReservationDto>> ReservationsAsync(int page, int size, CancellationToken ct);
    Task<StockLocationDto?> LocationAsync(CancellationToken ct);
    Task<StockPage<StockBalanceDto>> BalancesAsync(int page, int size, CancellationToken ct);
    Task<StockPage<StockAdjustmentDto>> AdjustmentsAsync(int page, int size, CancellationToken ct);
    Task<StockPage<StockMovementDto>> HistoryAsync(int page, int size, CancellationToken ct);
}
public sealed class StockService(IStockRepository repository, ICurrentActor actor)
{
    public Task<StockResult> ExecuteAsync(StockCommand c, CancellationToken ct)
    {
        ValidateCommand(c);
        return repository.ExecuteAsync(c, actor.EmployeeId, ct);
    }
    public static void ValidateCommand(StockCommand c)
    {
        ArgumentNullException.ThrowIfNull(c);
        if (c.Action is not ("part" or "receipt" or "reserve" or "release" or "adjust" or "approve"))
            throw new StockValidationException("action", "Unsupported stock operation.");
        if (c.Key is null || c.Key.Length is < 16 or > 128 ||
            c.Key.Any(x => !char.IsAsciiLetterOrDigit(x) && x is not ('-' or '_')))
            throw new StockValidationException("idempotencyKey", "Provide a URL-safe key of 16 to 128 characters.");
        if (c.Action is "receipt" or "reserve" or "adjust") StockRules.Quantity(c.Quantity, c.Action == "adjust");
        if (c.Action == "receipt") StockRules.Text(c.Reference, "reference", 100);
        if (c.Action == "adjust") StockRules.Text(c.Reason, "reason", 500);
        if (c.Action is "reserve" or "release" or "adjust" or "approve")
        {
            byte[] version;
            try { version = Convert.FromBase64String(c.Version ?? ""); }
            catch (FormatException) { throw new StockValidationException("version", "A valid version is required."); }
            if (version.Length != 8) throw new StockValidationException("version", "A valid version is required.");
        }
    }
    public static void Page(int page, int size)
    {
        if (page < 1 || size is < 1 or > 100) throw new StockValidationException("pagination", "Use a positive page and size from 1 to 100.");
    }
}
