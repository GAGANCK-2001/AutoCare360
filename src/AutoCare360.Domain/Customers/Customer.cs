using AutoCare360.Domain.Common;
using System.Net.Mail;

namespace AutoCare360.Domain.Customers;

public sealed class Customer : Entity, ITenantOwned
{
    public const int FirstNameMaxLength = 100;
    public const int LastNameMaxLength = 100;
    public const int EmailMaxLength = 320;
    public const int PhoneNumberMaxLength = 30;

    private Customer() { }

    public Customer(Guid tenantId, string firstName, string lastName, string email, string phoneNumber)
    {
        TenantId = tenantId != Guid.Empty ? tenantId : throw new ArgumentException("Tenant is required.", nameof(tenantId));
        SetContactDetails(firstName, lastName, email, phoneNumber);
    }

    public Guid? TenantId { get; private set; }
    public string FirstName { get; private set; } = string.Empty;
    public string LastName { get; private set; } = string.Empty;
    public string Email { get; private set; } = string.Empty;
    public string PhoneNumber { get; private set; } = string.Empty;

    public void SetContactDetails(string firstName, string lastName, string email, string phoneNumber)
    {
        var errors = new Dictionary<string, string[]>();
        var normalizedFirstName = ValidateField(firstName, nameof(FirstName), FirstNameMaxLength, errors);
        var normalizedLastName = ValidateField(lastName, nameof(LastName), LastNameMaxLength, errors);
        var normalizedEmail = ValidateField(email, nameof(Email), EmailMaxLength, errors);
        var normalizedPhoneNumber = ValidateField(phoneNumber, nameof(PhoneNumber), PhoneNumberMaxLength, errors);

        if (!errors.ContainsKey(nameof(Email)) &&
            (normalizedEmail.Any(char.IsWhiteSpace) ||
             !MailAddress.TryCreate(normalizedEmail, out var address) ||
             !string.Equals(address.Address, normalizedEmail, StringComparison.Ordinal)))
        {
            errors[nameof(Email)] = ["Email must be a valid email address."];
        }

        if (errors.Count > 0)
            throw new CustomerValidationException(errors);

        FirstName = normalizedFirstName;
        LastName = normalizedLastName;
        Email = normalizedEmail;
        PhoneNumber = normalizedPhoneNumber;
    }

    public void UpdateContactDetails(string firstName, string lastName, string email, string phoneNumber)
    {
        SetContactDetails(firstName, lastName, email, phoneNumber);
        Touch();
    }

    private static string ValidateField(
        string? value,
        string field,
        int maxLength,
        Dictionary<string, string[]> errors)
    {
        var normalized = value?.Trim() ?? string.Empty;

        if (normalized.Length == 0)
            errors[field] = [$"{field} is required."];
        else if (normalized.Length > maxLength)
            errors[field] = [$"{field} must be at most {maxLength} characters."];

        return normalized;
    }
}
