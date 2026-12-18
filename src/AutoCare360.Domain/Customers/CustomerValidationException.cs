namespace AutoCare360.Domain.Customers;

public sealed class CustomerValidationException(IReadOnlyDictionary<string, string[]> errors)
    : ArgumentException("One or more customer fields are invalid.")
{
    public IReadOnlyDictionary<string, string[]> Errors { get; } = errors;
}
