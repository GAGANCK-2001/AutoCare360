using AutoCare360.Domain.Common;

namespace AutoCare360.Domain.Users;

public sealed class Tenant : Entity
{
    private Tenant() { }

    public Tenant(string code, string name)
    {
        Code = AccountText.Normalize(code, 64);
        Name = AccountText.Required(name, 150);
    }

    public string Code { get; private set; } = string.Empty;
    public string Name { get; private set; } = string.Empty;
    public bool IsActive { get; private set; } = true;
}

public sealed class Workshop : Entity
{
    private Workshop() { }

    public Workshop(Guid tenantId, string code, string name)
    {
        TenantId = tenantId != Guid.Empty ? tenantId : throw new ArgumentException("Tenant is required.");
        Code = AccountText.Normalize(code, 64);
        Name = AccountText.Required(name, 150);
    }

    public Guid TenantId { get; private set; }
    public string Code { get; private set; } = string.Empty;
    public string Name { get; private set; } = string.Empty;
    public string? TimeZoneId { get; private set; }
    public void SetTimeZone(string zone)
    {
        if (string.IsNullOrWhiteSpace(zone) || zone.Length > 100 || !zone.Contains('/') || !TimeZoneInfo.TryFindSystemTimeZoneById(zone, out _))
            throw new ArgumentException("A valid IANA time zone is required.");
        TimeZoneId = zone;
        Touch();
    }
}

public static class AccountText
{
    public static string Required(string? value, int maxLength)
    {
        var text = value?.Trim();
        return !string.IsNullOrWhiteSpace(text) && text.Length <= maxLength
            ? text : throw new ArgumentException("A required value is missing or exceeds its length limit.");
    }

    public static string Normalize(string? value, int maxLength) =>
        Required(Required(value, maxLength).ToUpperInvariant(), maxLength);
}
