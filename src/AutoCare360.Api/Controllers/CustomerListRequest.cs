using System.ComponentModel;
using System.ComponentModel.DataAnnotations;

namespace AutoCare360.Api.Controllers;

public sealed class CustomerListRequest
{
    [DefaultValue(1)]
    [Range(1, int.MaxValue)]
    public int PageNumber { get; init; } = 1;

    [DefaultValue(10)]
    [Range(1, 100)]
    public int PageSize { get; init; } = 10;

    public string? Search { get; init; }
    public string? FirstName { get; init; }
    public string? LastName { get; init; }
    public string? Email { get; init; }

    [DefaultValue("createdAtUtc")]
    [DisplayFormat(ConvertEmptyStringToNull = false)]
    public string SortBy { get; init; } = "createdAtUtc";

    [DefaultValue("desc")]
    [DisplayFormat(ConvertEmptyStringToNull = false)]
    public string SortDirection { get; init; } = "desc";
}
