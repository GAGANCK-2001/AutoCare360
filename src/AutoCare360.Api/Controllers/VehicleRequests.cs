using System.ComponentModel;
using System.ComponentModel.DataAnnotations;

namespace AutoCare360.Api.Controllers;

public sealed record CreateVehicleRequest(
    [Required] Guid CustomerId, [Required] string RegistrationNumber, [Required] string Make,
    [Required] string Model, [Range(1900, int.MaxValue)] int Year);

public sealed record UpdateVehicleRequest(
    [Required] string RegistrationNumber, [Required] string Make, [Required] string Model,
    [Range(1900, int.MaxValue)] int Year);

public sealed class VehicleListRequest
{
    [DefaultValue(1)]
    [Range(1, int.MaxValue)]
    public int PageNumber { get; init; } = 1;

    [DefaultValue(10)]
    [Range(1, 100)]
    public int PageSize { get; init; } = 10;

    public string? Search { get; init; }
    public Guid? CustomerId { get; init; }
    public string? Make { get; init; }
    public string? Model { get; init; }
    public int? Year { get; init; }

    [DefaultValue("createdAtUtc")]
    [DisplayFormat(ConvertEmptyStringToNull = false)]
    public string SortBy { get; init; } = "createdAtUtc";

    [DefaultValue("desc")]
    [DisplayFormat(ConvertEmptyStringToNull = false)]
    public string SortDirection { get; init; } = "desc";
}
