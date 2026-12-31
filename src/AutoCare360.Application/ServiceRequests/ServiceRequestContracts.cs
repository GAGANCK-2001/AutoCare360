using AutoCare360.Domain.Service;

namespace AutoCare360.Application.ServiceRequests;

public interface ICurrentActor { Guid EmployeeId { get; } }

public sealed record CreateServiceRequest(Guid CustomerId, Guid VehicleId, IntakeDetails Details);
public sealed record RequestItemDto(int Position, string Description);
public sealed record RequestHistoryDto(ServiceRequestStatus? Previous, ServiceRequestStatus Current, Guid ActorId, DateTime AtUtc, string Action);
public sealed record ServiceRequestDto(Guid Id, string RequestNumber, Guid CustomerId, Guid VehicleId,
    IntakeDetails Details, ServiceRequestStatus Status, DateTime? AppointmentUtc, string? AppointmentTimeZone,
    DateTime? CheckedInAtUtc, string? CancellationReason, Guid CreatedById, Guid UpdatedById,
    DateTime CreatedAtUtc, DateTime? UpdatedAtUtc, string Version, IReadOnlyList<RequestHistoryDto> History);

public sealed record ServiceRequestQuery(int PageNumber = 1, int PageSize = 10, string? Search = null,
    ServiceRequestStatus? Status = null, RequestType? Type = null, RequestSource? Source = null,
    RequestPriority? Priority = null, Guid? CustomerId = null, Guid? VehicleId = null,
    DateTime? AppointmentFromUtc = null, DateTime? AppointmentToUtc = null,
    string SortBy = "createdAtUtc", string SortDirection = "desc")
{
    public ServiceRequestQuery Validate()
    {
        var errors = new Dictionary<string, string[]>();
        var sort = SortBy?.Trim().ToLowerInvariant();
        var direction = SortDirection?.Trim().ToLowerInvariant();
        if (PageNumber < 1) errors["pageNumber"] = ["Page number must be positive."];
        if (PageSize is < 1 or > 100) errors["pageSize"] = ["Page size must be between 1 and 100."];
        if (sort is not ("createdatutc" or "requestnumber" or "appointmentutc" or "priority" or "status")) errors["sortBy"] = ["Unsupported sort field."];
        if (direction is not ("asc" or "desc")) errors["sortDirection"] = ["Use asc or desc."];
        if (Search?.Length > 200) errors["search"] = ["Search is too long."];
        if (Status.HasValue && !Enum.IsDefined(Status.Value) || Type.HasValue && !Enum.IsDefined(Type.Value) ||
            Source.HasValue && !Enum.IsDefined(Source.Value) || Priority.HasValue && !Enum.IsDefined(Priority.Value))
            errors["filter"] = ["Invalid filter."];
        if (AppointmentFromUtc.HasValue && AppointmentToUtc.HasValue && AppointmentFromUtc > AppointmentToUtc)
            errors["appointmentToUtc"] = ["End must follow start."];
        if (errors.Count > 0) throw new ServiceRequestValidationException(errors);
        return this with { Search = string.IsNullOrWhiteSpace(Search) ? null : Search.Trim(), SortBy = sort!, SortDirection = direction! };
    }
}

public sealed record ServiceRequestPage(IReadOnlyList<ServiceRequestDto> Items, int PageNumber, int PageSize, int TotalCount)
{
    public int TotalPages => TotalCount / PageSize + (TotalCount % PageSize == 0 ? 0 : 1);
    public bool HasPreviousPage => PageNumber > 1 && TotalPages > 0;
    public bool HasNextPage => PageNumber < TotalPages;
}

public sealed class ServiceRequestNotFoundException() : Exception("Service request or reference was not found.");
public sealed class ServiceRequestConflictException(string message) : Exception(message);

public interface IServiceRequestRepository
{
    Task<ServiceRequestDto> CreateAsync(CreateServiceRequest request, string key, Guid actor, CancellationToken ct);
    Task<ServiceRequestDto?> GetAsync(Guid id, CancellationToken ct);
    Task<ServiceRequestPage> ListAsync(ServiceRequestQuery query, CancellationToken ct);
    Task<ServiceRequestDto> MutateAsync(Guid id, string version, Guid actor, Func<ServiceRequest, DateTime, Task> mutation, CancellationToken ct);
    Task<string?> GetWorkshopZoneAsync(CancellationToken ct);
}

public sealed class ServiceRequestService(IServiceRequestRepository repository, ICurrentActor actor)
{
    public Task<ServiceRequestDto> CreateAsync(CreateServiceRequest request, string? key, CancellationToken ct)
    {
        ValidateCreate(request, key);
        return repository.CreateAsync(request, key!, actor.EmployeeId, ct);
    }

    internal static void ValidateCreate(CreateServiceRequest request, string? key)
    {
        if (string.IsNullOrWhiteSpace(key) || key.Length is < 16 or > 128 || key.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('-' or '_')))
            throw new ServiceRequestValidationException(new Dictionary<string, string[]> { ["Idempotency-Key"] = ["A random key of 16 to 128 URL-safe characters is required."] });
        if (request.CustomerId == Guid.Empty || request.VehicleId == Guid.Empty)
            throw new ServiceRequestValidationException(new Dictionary<string, string[]> { ["references"] = ["Customer and vehicle are required."] });
    }

    public async Task<ServiceRequestDto> GetAsync(Guid id, CancellationToken ct) =>
        await repository.GetAsync(id, ct) ?? throw new ServiceRequestNotFoundException();
    public Task<ServiceRequestPage> ListAsync(ServiceRequestQuery query, CancellationToken ct) => repository.ListAsync(query.Validate(), ct);

    public Task<ServiceRequestDto> UpdateAsync(Guid id, string version, IntakeDetails details, CancellationToken ct) =>
        repository.MutateAsync(id, version, actor.EmployeeId, (r, now) => { r.Update(details, actor.EmployeeId, now); return Task.CompletedTask; }, ct);
    public Task<ServiceRequestDto> CheckInAsync(Guid id, string version, CancellationToken ct) =>
        repository.MutateAsync(id, version, actor.EmployeeId, (r, now) => { r.CheckIn(actor.EmployeeId, now); return Task.CompletedTask; }, ct);
    public Task<ServiceRequestDto> CancelAsync(Guid id, string version, string? reason, CancellationToken ct) =>
        repository.MutateAsync(id, version, actor.EmployeeId, (r, now) => { r.Cancel(reason, actor.EmployeeId, now); return Task.CompletedTask; }, ct);

    public async Task<ServiceRequestDto> ScheduleAsync(Guid id, string version, DateTime localTime, CancellationToken ct)
    {
        var zone = await repository.GetWorkshopZoneAsync(ct);
        var utc = AppointmentTime.ToUtc(localTime, zone);
        return await repository.MutateAsync(id, version, actor.EmployeeId,
            (r, now) => { r.Schedule(utc, zone!, actor.EmployeeId, now); return Task.CompletedTask; }, ct);
    }
}

public static class AppointmentTime
{
    public static DateTime ToUtc(DateTime local, string? zone)
    {
        try
        {
            if (local.Kind != DateTimeKind.Unspecified || string.IsNullOrWhiteSpace(zone) || !zone.Contains('/'))
                throw new ArgumentException();
            var info = TimeZoneInfo.FindSystemTimeZoneById(zone);
            if (info.IsInvalidTime(local) || info.IsAmbiguousTime(local)) throw new ArgumentException();
            return TimeZoneInfo.ConvertTimeToUtc(local, info);
        }
        catch (Exception e) when (e is ArgumentException or TimeZoneNotFoundException or InvalidTimeZoneException)
        {
            throw new ServiceRequestValidationException(new Dictionary<string, string[]> {
                ["localAppointment"] = ["A valid workshop IANA zone and unambiguous local time are required."] });
        }
    }
}
