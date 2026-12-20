using AutoCare360.Domain.Common;
using System.Text.Json;
using System.Text.Json.Serialization;
using AutoCare360.Domain.Service;

namespace AutoCare360.Domain.Delivery;

[JsonConverter(typeof(JsonStringEnumConverter<DeliveryState>))]
public enum DeliveryState { Ready, Completed, Cancelled }
public sealed class DeliveryValidationException(string field, string message) : Exception(message)
{ public string Field { get; } = field; }
public sealed class DeliveryConflictException(string message) : Exception(message);
public sealed class DeliveryNotFoundException() : Exception("Delivery or source not found.");

public sealed record Handover(
    [property: JsonRequired] string Category, [property: JsonRequired] string Method,
    [property: JsonRequired] string Reference, [property: JsonRequired] DateTime VerifiedAtUtc,
    [property: JsonRequired] int Odometer, [property: JsonRequired] OdometerUnit Unit,
    [property: JsonRequired] string Condition, [property: JsonRequired] IReadOnlyList<string> Items);
public static class DeliveryRules
{
    public static string Reason(string? value, string field = "reason", int max = 500)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Trim().Length > max || value.Any(char.IsControl))
            throw new DeliveryValidationException(field, $"Provide a nonblank value up to {max} characters.");
        return value.Trim();
    }
    public static void Validate(Handover h, int? intake, OdometerUnit? unit, DateTime now)
    {
        if (h.Category is not ("Customer" or "Representative") || h.Method is not ("InPerson" or "Phone" or "Written") ||
            string.IsNullOrEmpty(h.Reference) || h.Reference is "." or ".." || h.Reference.Length > 100 ||
            h.Reference.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('-' or '_' or '.')) ||
            h.VerifiedAtUtc.Kind != DateTimeKind.Utc || h.VerifiedAtUtc > now)
            throw new DeliveryValidationException("verification", "Provide a recipient category, method, controlled reference and verified UTC time.");
        if (h.Odometer < 0 || !Enum.IsDefined(h.Unit) || (unit.HasValue && unit != h.Unit) || (intake.HasValue && h.Odometer < intake))
            throw new DeliveryValidationException("odometer", "Use the intake unit and an odometer at least as high as intake.");
        Reason(h.Condition, "condition");
        if (h.Items is null || h.Items.Count > 20) throw new DeliveryValidationException("items", "Provide at most 20 handover items.");
        foreach (var item in h.Items) Reason(item, "items", 100);
    }
}
public sealed class VehicleDelivery : Entity, ITenantOwned
{
    private VehicleDelivery() { }
    public VehicleDelivery(Guid tenant, Guid order, Guid execution, Guid invoice, Guid estimate, Guid revision, Guid authorization,
        long inspection, string sourceVersion, DateTime? pickup, Guid actor, DateTime now)
    {
        TenantId = tenant; OrderId = order; ExecutionId = execution; InvoiceId = invoice; RevisionId = revision;
        EstimateId = estimate; AuthorizationId = authorization; InspectionSequence = inspection; SourceVersion = sourceVersion;
        PlannedPickupUtc = pickup; PreparedBy = actor; PreparedAtUtc = now;
    }
    public Guid? TenantId { get; private set; }
    public Guid OrderId { get; private set; }
    public Guid ExecutionId { get; private set; }
    public Guid InvoiceId { get; private set; }
    public Guid EstimateId { get; private set; }
    public Guid RevisionId { get; private set; }
    public Guid AuthorizationId { get; private set; }
    public long InspectionSequence { get; private set; }
    public string SourceVersion { get; private set; } = "";
    public DateTime? PlannedPickupUtc { get; private set; }
    public Guid PreparedBy { get; private set; }
    public DateTime PreparedAtUtc { get; private set; }
    public DeliveryState State { get; private set; }
    public string? HandoverJson { get; private set; }
    public Guid? CompletedBy { get; private set; }
    public DateTime? CompletedAtUtc { get; private set; }
    public byte[] RowVersion { get; private set; } = [];
    public void Complete(Handover handover, int? intake, OdometerUnit? unit, Guid actor, DateTime now)
    {
        if (State != DeliveryState.Ready) throw new DeliveryConflictException("Delivery is terminal.");
        DeliveryRules.Validate(handover, intake, unit, now);
        HandoverJson = JsonSerializer.Serialize(handover); CompletedBy = actor; CompletedAtUtc = now;
        State = DeliveryState.Completed; Touch();
    }
    public void Cancel(string? reason)
    {
        if (State != DeliveryState.Ready) throw new DeliveryConflictException("Delivery is terminal.");
        DeliveryRules.Reason(reason); State = DeliveryState.Cancelled; Touch();
    }
    public Handover? Handover() => HandoverJson is null ? null : JsonSerializer.Deserialize<Handover>(HandoverJson);
}
public sealed class DeliveryEvent : Entity, ITenantOwned
{
    private DeliveryEvent() { }
    public DeliveryEvent(Guid tenant, Guid delivery, Guid actor, string action, DateTime now, string? reason = null)
    { TenantId = tenant; DeliveryId = delivery; ActorId = actor; Action = action; AtUtc = now; Reason = reason; }
    public Guid? TenantId { get; private set; }
    public Guid DeliveryId { get; private set; }
    public Guid ActorId { get; private set; }
    public string Action { get; private set; } = "";
    public DateTime AtUtc { get; private set; }
    public string? Reason { get; private set; }
}
public sealed class DeliveryReplay : ITenantOwned
{
    private DeliveryReplay() { }
    public DeliveryReplay(Guid tenant, Guid actor, string key, string fingerprint, string response)
    { TenantId = tenant; ActorId = actor; Key = key; Fingerprint = fingerprint; Response = response; }
    public Guid? TenantId { get; private set; }
    public Guid ActorId { get; private set; }
    public string Key { get; private set; } = "";
    public string Fingerprint { get; private set; } = "";
    public string Response { get; private set; } = "";
}
