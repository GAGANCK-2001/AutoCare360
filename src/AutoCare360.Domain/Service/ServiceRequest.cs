using AutoCare360.Domain.Common;

namespace AutoCare360.Domain.Service;

[System.Text.Json.Serialization.JsonConverter(typeof(System.Text.Json.Serialization.JsonStringEnumConverter<ServiceRequestStatus>))]
public enum ServiceRequestStatus { New, Scheduled, CheckedIn, Cancelled, Converted }
[System.Text.Json.Serialization.JsonConverter(typeof(System.Text.Json.Serialization.JsonStringEnumConverter<RequestType>))]
public enum RequestType { Maintenance, MechanicalRepair, AccidentRepair, Diagnostic }
[System.Text.Json.Serialization.JsonConverter(typeof(System.Text.Json.Serialization.JsonStringEnumConverter<RequestSource>))]
public enum RequestSource { WalkIn, Telephone, Appointment }
[System.Text.Json.Serialization.JsonConverter(typeof(System.Text.Json.Serialization.JsonStringEnumConverter<RequestPriority>))]
public enum RequestPriority { Normal, High, Urgent }
[System.Text.Json.Serialization.JsonConverter(typeof(System.Text.Json.Serialization.JsonStringEnumConverter<OdometerUnit>))]
public enum OdometerUnit { Km, Mi }

public sealed class ServiceRequestValidationException(IReadOnlyDictionary<string, string[]> errors) : Exception("Invalid service request.")
{
    public IReadOnlyDictionary<string, string[]> Errors { get; } = errors;
}
public sealed class ServiceRequestStateException() : Exception("The operation is not permitted in the current request state.");

public sealed record IntakeDetails(RequestType Type, RequestSource Source, RequestPriority Priority,
    string? ReportedConcerns, IReadOnlyList<string>? Items, string? Notes, int? Odometer, OdometerUnit? OdometerUnit);

public sealed class ServiceRequest : Entity, ITenantOwned
{
    private readonly List<RequestItem> _items = [];
    private readonly List<RequestHistory> _history = [];
    private ServiceRequest() { }

    public ServiceRequest(Guid tenantId, Guid customerId, Guid vehicleId, Guid actorId, long number, IntakeDetails details, DateTime now)
    {
        if (tenantId == Guid.Empty || customerId == Guid.Empty || vehicleId == Guid.Empty || actorId == Guid.Empty || number < 1)
            throw new ArgumentException("Valid ownership and number are required.");
        TenantId = tenantId; CustomerId = customerId; VehicleId = vehicleId; CreatedById = actorId;
        Number = number; CreatedAtUtc = now;
        Apply(details);
        Status = ServiceRequestStatus.New;
        Record(null, actorId, now, "Created");
    }

    public Guid? TenantId { get; private set; }
    public Guid CustomerId { get; private set; }
    public Guid VehicleId { get; private set; }
    public Guid CreatedById { get; private set; }
    public Guid UpdatedById { get; private set; }
    public long Number { get; private set; }
    public string RequestNumber => "SR-" + Number.ToString("D8", System.Globalization.CultureInfo.InvariantCulture);
    public RequestType Type { get; private set; }
    public RequestSource Source { get; private set; }
    public RequestPriority Priority { get; private set; }
    public string ReportedConcerns { get; private set; } = "";
    public string? Notes { get; private set; }
    public int? Odometer { get; private set; }
    public OdometerUnit? OdometerUnit { get; private set; }
    public DateTime? AppointmentUtc { get; private set; }
    public string? AppointmentTimeZone { get; private set; }
    public DateTime? CheckedInAtUtc { get; private set; }
    public string? CancellationReason { get; private set; }
    public ServiceRequestStatus Status { get; private set; }
    public byte[] RowVersion { get; private set; } = [];
    public IReadOnlyList<RequestItem> Items => _items.AsReadOnly();
    public IReadOnlyList<RequestHistory> History => _history.AsReadOnly();

    public void Update(IntakeDetails details, Guid actor, DateTime now)
    {
        if (Status is ServiceRequestStatus.Cancelled or ServiceRequestStatus.Converted) throw new ServiceRequestStateException();
        if (Status == ServiceRequestStatus.CheckedIn && (details.Type != Type || details.Source != Source ||
            details.Priority != Priority || details.ReportedConcerns?.Trim() != ReportedConcerns ||
            !(details.Items ?? []).Select(x => x?.Trim()).SequenceEqual(_items.OrderBy(x => x.Position).Select(x => x.Description))))
            throw new ServiceRequestStateException();
        Apply(details);
        Record(Status, actor, now, "Updated");
    }

    public void Schedule(DateTime appointmentUtc, string zone, Guid actor, DateTime now)
    {
        if (Status is not (ServiceRequestStatus.New or ServiceRequestStatus.Scheduled)) throw new ServiceRequestStateException();
        if (appointmentUtc.Kind != DateTimeKind.Utc || appointmentUtc <= now || string.IsNullOrWhiteSpace(zone) || zone.Length > 100)
            throw new ServiceRequestValidationException(new Dictionary<string, string[]> { ["appointment"] = ["A future UTC appointment and workshop time zone are required."] });
        var previous = Status;
        AppointmentUtc = appointmentUtc; AppointmentTimeZone = zone; Status = ServiceRequestStatus.Scheduled;
        Record(previous, actor, now, "Scheduled");
    }

    public void CheckIn(Guid actor, DateTime now)
    {
        if (Status is not (ServiceRequestStatus.New or ServiceRequestStatus.Scheduled)) throw new ServiceRequestStateException();
        var previous = Status; Status = ServiceRequestStatus.CheckedIn; CheckedInAtUtc = now;
        Record(previous, actor, now, "CheckedIn");
    }

    public void MarkConverted(Guid actor, DateTime now)
    {
        if (Status != ServiceRequestStatus.CheckedIn || actor == Guid.Empty) throw new ServiceRequestStateException();
        var previous = Status;
        Status = ServiceRequestStatus.Converted;
        Record(previous, actor, now, "Converted");
    }

    public void Cancel(string? reason, Guid actor, DateTime now)
    {
        if (Status is ServiceRequestStatus.Cancelled or ServiceRequestStatus.Converted) throw new ServiceRequestStateException();
        var text = reason?.Trim();
        if (string.IsNullOrEmpty(text) || text.Length > 500)
            throw new ServiceRequestValidationException(new Dictionary<string, string[]> { ["reason"] = ["A reason of at most 500 characters is required."] });
        var previous = Status; CancellationReason = text; Status = ServiceRequestStatus.Cancelled;
        Record(previous, actor, now, "Cancelled");
    }

    private void Apply(IntakeDetails d)
    {
        ArgumentNullException.ThrowIfNull(d);
        var errors = new Dictionary<string, string[]>();
        var concerns = d.ReportedConcerns?.Trim() ?? "";
        var notes = d.Notes?.Trim();
        var items = (d.Items ?? []).Select(x => x?.Trim() ?? "").ToArray();
        if (!Enum.IsDefined(d.Type)) errors["type"] = ["Invalid request type."];
        if (!Enum.IsDefined(d.Source)) errors["source"] = ["Invalid request source."];
        if (!Enum.IsDefined(d.Priority)) errors["priority"] = ["Invalid priority."];
        if (concerns.Length is 0 or > 2000) errors["reportedConcerns"] = ["Concerns are required and must be at most 2000 characters."];
        if (notes?.Length > 2000) errors["notes"] = ["Notes must be at most 2000 characters."];
        if (items.Length > 20 || items.Any(x => x.Length is 0 or > 200)) errors["items"] = ["At most 20 nonblank items of 200 characters are allowed."];
        if (d.Odometer < 0 || d.Odometer.HasValue != d.OdometerUnit.HasValue || (d.OdometerUnit.HasValue && !Enum.IsDefined(d.OdometerUnit.Value)))
            errors["odometer"] = ["A nonnegative reading and valid unit must be provided together."];
        if (errors.Count > 0) throw new ServiceRequestValidationException(errors);
        Type = d.Type; Source = d.Source; Priority = d.Priority; ReportedConcerns = concerns;
        Notes = notes; Odometer = d.Odometer; OdometerUnit = d.OdometerUnit;
        foreach (var item in _items.Where(i => i.Position >= items.Length).ToArray()) _items.Remove(item);
        for (var i = 0; i < items.Length; i++)
        {
            var existing = _items.SingleOrDefault(item => item.Position == i);
            if (existing is not null) existing.SetDescription(items[i]);
            else _items.Add(new RequestItem(TenantId!.Value, Id, i, items[i]));
        }
    }

    private void Record(ServiceRequestStatus? previous, Guid actor, DateTime now, string action)
    {
        UpdatedById = actor; UpdatedAtUtc = now;
        _history.Add(new RequestHistory(TenantId!.Value, Id, previous, Status, actor, now, action));
    }
}

public sealed class RequestItem : Entity
{
    private RequestItem() { }
    internal RequestItem(Guid tenant, Guid request, int position, string description) =>
        (TenantId, RequestId, Position, Description) = (tenant, request, position, description);
    public Guid TenantId { get; private set; }
    public Guid RequestId { get; private set; }
    public int Position { get; private set; }
    public string Description { get; private set; } = "";
    internal void SetDescription(string description) => Description = description;
}

public sealed class RequestHistory : Entity
{
    private RequestHistory() { }
    internal RequestHistory(Guid tenant, Guid request, ServiceRequestStatus? previous, ServiceRequestStatus current,
        Guid actor, DateTime time, string action)
    {
        TenantId = tenant; RequestId = request; Previous = previous; Current = current; ActorId = actor;
        CreatedAtUtc = time; Action = action;
    }
    public Guid TenantId { get; private set; }
    public Guid RequestId { get; private set; }
    public ServiceRequestStatus? Previous { get; private set; }
    public ServiceRequestStatus Current { get; private set; }
    public Guid ActorId { get; private set; }
    public string Action { get; private set; } = "";
}
