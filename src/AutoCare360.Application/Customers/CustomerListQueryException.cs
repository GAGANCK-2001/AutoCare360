namespace AutoCare360.Application.Customers;

public sealed class CustomerListQueryException(IReadOnlyDictionary<string, string[]> errors)
    : ArgumentException("One or more customer listing parameters are invalid.")
{
    public IReadOnlyDictionary<string, string[]> Errors { get; } = errors;
}
