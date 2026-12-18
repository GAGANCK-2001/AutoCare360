namespace AutoCare360.Domain.Vehicles;

public sealed class VehicleValidationException(IReadOnlyDictionary<string, string[]> errors)
    : ArgumentException("One or more vehicle fields are invalid.")
{
    public IReadOnlyDictionary<string, string[]> Errors { get; } = errors;
}
