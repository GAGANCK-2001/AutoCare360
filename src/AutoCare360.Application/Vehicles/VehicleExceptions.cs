namespace AutoCare360.Application.Vehicles;

public sealed class VehicleNotFoundException() : Exception("The vehicle was not found.");

public sealed class VehicleRegistrationConflictException()
    : Exception("A vehicle with this registration number already exists.");

public sealed class VehicleListQueryException(IReadOnlyDictionary<string, string[]> errors)
    : ArgumentException("One or more vehicle list parameters are invalid.")
{
    public IReadOnlyDictionary<string, string[]> Errors { get; } = errors;
}
