using AutoCare360.Domain.Common;
using System.Text.Json.Serialization;

namespace AutoCare360.Domain.Service;

[JsonConverter(typeof(JsonStringEnumConverter<RepairOrderStatus>))]
public enum RepairOrderStatus { Open }

public sealed class RepairOrder : Entity, ITenantOwned
{
    private readonly List<RepairOrderItem> _items = [];
    private RepairOrder() { }

    public RepairOrder(ServiceRequest request, long number, Guid actor, DateTime now)
    {
        if (request.Status != ServiceRequestStatus.CheckedIn) throw new ServiceRequestStateException();
        if (request.TenantId is null || request.TenantId == Guid.Empty || number < 1 || actor == Guid.Empty)
            throw new ArgumentException("Valid ownership, number and actor are required.");
        TenantId = request.TenantId; SourceRequestId = request.Id; SourceRequestNumber = request.Number;
        CustomerId = request.CustomerId; VehicleId = request.VehicleId; Number = number;
        Type = request.Type; Source = request.Source; Priority = request.Priority;
        ReportedConcerns = request.ReportedConcerns; Notes = request.Notes;
        Odometer = request.Odometer; OdometerUnit = request.OdometerUnit;
        CreatedById = actor; CreatedAtUtc = now; Status = RepairOrderStatus.Open;
        foreach (var item in request.Items.OrderBy(x => x.Position))
            _items.Add(new RepairOrderItem(TenantId.Value, Id, item.Position, item.Description));
    }

    public Guid? TenantId { get; private set; }
    public Guid SourceRequestId { get; private set; }
    public long SourceRequestNumber { get; private set; }
    public Guid CustomerId { get; private set; }
    public Guid VehicleId { get; private set; }
    public Guid CreatedById { get; private set; }
    public long Number { get; private set; }
    public string OrderNumber => "RO-" + Number.ToString("D8", System.Globalization.CultureInfo.InvariantCulture);
    public string SourceRequestNumberText => "SR-" + SourceRequestNumber.ToString("D8", System.Globalization.CultureInfo.InvariantCulture);
    public RepairOrderStatus Status { get; private set; }
    public RequestType Type { get; private set; }
    public RequestSource Source { get; private set; }
    public RequestPriority Priority { get; private set; }
    public string ReportedConcerns { get; private set; } = "";
    public string? Notes { get; private set; }
    public int? Odometer { get; private set; }
    public OdometerUnit? OdometerUnit { get; private set; }
    public byte[] RowVersion { get; private set; } = [];
    public IReadOnlyList<RepairOrderItem> Items => _items.AsReadOnly();
}

public sealed class RepairOrderItem : Entity
{
    private RepairOrderItem() { }
    internal RepairOrderItem(Guid tenant, Guid order, int position, string description) =>
        (TenantId, OrderId, Position, Description) = (tenant, order, position, description);
    public Guid TenantId { get; private set; }
    public Guid OrderId { get; private set; }
    public int Position { get; private set; }
    public string Description { get; private set; } = "";
}
