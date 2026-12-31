using AutoCare360.Domain.Delivery;

namespace AutoCare360.Application.Delivery;

public sealed record DeliveryCommand(string Action, Guid Id, string? Version, string? Key, string? SourceVersion = null,
    DateTime? PlannedPickupUtc = null, Handover? Handover = null, string? Reason = null);
public sealed record DeliverySource(Guid OrderId, Guid ExecutionId, Guid InvoiceId, Guid EstimateId, Guid RevisionId, string Version);
public sealed record DeliveryEventDto(string Action, Guid ActorId, DateTime AtUtc, string? Reason);
public sealed record DeliveryDto(Guid Id, Guid OrderId, Guid ExecutionId, Guid InvoiceId, Guid EstimateId, Guid RevisionId,
    DeliveryState State, string Version, string SourceVersion, DateTime? PlannedPickupUtc, Handover? Handover,
    Guid? CompletedBy, DateTime? CompletedAtUtc, IReadOnlyList<DeliveryEventDto> History);
public sealed record DeliveryPage(IReadOnlyList<DeliveryDto> Items, int PageNumber, int PageSize, int TotalCount);
public sealed record DeliverySourcePage(IReadOnlyList<DeliverySource> Items, int PageNumber, int PageSize, int TotalCount);
public interface IDeliveryRepository
{
    Task<DeliveryDto> ExecuteAsync(DeliveryCommand command, Guid actor, CancellationToken ct);
    Task<DeliveryDto?> GetAsync(Guid id, CancellationToken ct);
    Task<DeliveryPage> ListAsync(int page, int size, CancellationToken ct);
    Task<DeliverySourcePage> EligibleAsync(int page, int size, CancellationToken ct);
}
public sealed class DeliveryService(IDeliveryRepository repository, AutoCare360.Application.ServiceRequests.ICurrentActor actor)
{
    public Task<DeliveryDto> ExecuteAsync(DeliveryCommand c, CancellationToken ct)
    {
        ValidateCommand(c);
        return repository.ExecuteAsync(c, actor.EmployeeId, ct);
    }
    public static void ValidateCommand(DeliveryCommand c)
    {
        ArgumentNullException.ThrowIfNull(c);
        if (c.Id == Guid.Empty || c.Action is not ("prepare" or "complete" or "cancel"))
            throw new DeliveryValidationException("command", "A valid resource and action are required.");
        if (c.Key is null || c.Key.Length is < 16 or > 128 || c.Key.Any(x => !char.IsAsciiLetterOrDigit(x) && x is not ('-' or '_')))
            throw new DeliveryValidationException("idempotencyKey", "Use a URL-safe key of 16 to 128 characters.");
        if (c.Action == "prepare")
        {
            if (c.SourceVersion is null || c.SourceVersion.Length != 64 || c.SourceVersion.Any(x => !char.IsAsciiHexDigitUpper(x)) ||
                (c.PlannedPickupUtc.HasValue && c.PlannedPickupUtc.Value.Kind != DateTimeKind.Utc))
                throw new DeliveryValidationException("source", "Provide the current source version and an optional UTC pickup time.");
        }
        else
        {
            byte[] v;
            try { v = Convert.FromBase64String(c.Version ?? ""); } catch (FormatException) { v = []; }
            if (v.Length != 8) throw new DeliveryValidationException("version", "A current delivery version is required.");
            if (c.Action == "complete" && c.Handover is null)
                throw new DeliveryValidationException("handover", "Handover details are required.");
            if (c.Action == "cancel") DeliveryRules.Reason(c.Reason);
        }
    }
    public async Task<DeliveryDto> GetAsync(Guid id, CancellationToken ct) =>
        await repository.GetAsync(id, ct) ?? throw new DeliveryNotFoundException();
    public static void Page(int page, int size)
    {
        if (page < 1 || size is < 1 or > 100)
            throw new DeliveryValidationException("pagination", "Use a positive page and size from 1 to 100.");
    }
}
