using AutoCare360.Domain.Common;

namespace AutoCare360.Domain.Vehicles;

public sealed class Vehicle : Entity, ITenantOwned
{
    private Vehicle() { }

    public Vehicle(Guid tenantId, Guid customerId, string? registrationNumber, string? make, string? model, int year)
    {
        TenantId = tenantId != Guid.Empty ? tenantId : throw new ArgumentException("Tenant is required.", nameof(tenantId));
        ApplyDetails(customerId, registrationNumber, make, model, year);
        CustomerId = customerId;
    }

    public Guid? TenantId { get; private set; }
    public Guid CustomerId { get; private set; }
    public string RegistrationNumber { get; private set; } = string.Empty;
    public string Make { get; private set; } = string.Empty;
    public string Model { get; private set; } = string.Empty;
    public int Year { get; private set; }

    public void UpdateDetails(string? registrationNumber, string? make, string? model, int year)
    {
        ApplyDetails(CustomerId, registrationNumber, make, model, year);
        Touch();
    }

    private void ApplyDetails(Guid customerId, string? registrationNumber, string? make, string? model, int year)
    {
        var errors = new Dictionary<string, string[]>();
        if (customerId == Guid.Empty)
            errors["customerId"] = ["Customer is required."];

        var registration = ValidateText(registrationNumber?.Trim().ToUpperInvariant(), "registrationNumber", "Registration number", 20, errors);
        var normalizedMake = ValidateText(make?.Trim(), "make", "Make", 100, errors);
        var normalizedModel = ValidateText(model?.Trim(), "model", "Model", 100, errors);
        var latestYear = DateTime.UtcNow.Year + 1;
        if (year < 1900 || year > latestYear)
            errors["year"] = [$"Year must be between 1900 and {latestYear}."];

        if (errors.Count > 0)
            throw new VehicleValidationException(errors);

        RegistrationNumber = registration;
        Make = normalizedMake;
        Model = normalizedModel;
        Year = year;
    }

    private static string ValidateText(
        string? value, string field, string label, int maxLength, Dictionary<string, string[]> errors)
    {
        if (string.IsNullOrWhiteSpace(value))
            errors[field] = [$"{label} is required."];
        else if (value.Length > maxLength)
            errors[field] = [$"{label} must not exceed {maxLength} characters."];

        return value ?? string.Empty;
    }
}
