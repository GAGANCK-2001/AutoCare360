using Xunit;
using AutoCare360.Domain.Customers;

namespace AutoCare360.Domain.Tests;

public sealed class CustomerTests
{
    [Fact]
    public void Constructor_ShouldCreateValidCustomer()
    {
        var customer = new Customer(TestTenant.Id, "Gagan", "K", "gagan@example.com", "9999999999");

        Assert.NotEqual(Guid.Empty, customer.Id);
        Assert.Equal("Gagan", customer.FirstName);
        Assert.Equal("K", customer.LastName);
    }

    [Theory]
    [InlineData("not-an-email")]
    [InlineData("Name <person@example.test>")]
    [InlineData("person@example.test,other@example.test")]
    public void ConstructorRejectsInvalidEmail(string email)
    {
        var error = Assert.Throws<CustomerValidationException>(() =>
            new Customer(TestTenant.Id, "Asha", "Test", email, "555-0100"));

        Assert.Contains(nameof(Customer.Email), error.Errors.Keys);
    }

    [Theory]
    [InlineData("FirstName", Customer.FirstNameMaxLength)]
    [InlineData("LastName", Customer.LastNameMaxLength)]
    [InlineData("Email", Customer.EmailMaxLength)]
    [InlineData("PhoneNumber", Customer.PhoneNumberMaxLength)]
    public void ConstructorRejectsOverlengthFields(string field, int maxLength)
    {
        var names = new Dictionary<string, string>
        {
            [nameof(Customer.FirstName)] = "Asha",
            [nameof(Customer.LastName)] = "Test",
            [nameof(Customer.Email)] = "asha@example.test",
            [nameof(Customer.PhoneNumber)] = "555-0100"
        };
        names[field] = new string('x', maxLength + 1);

        var error = Assert.Throws<CustomerValidationException>(() => new Customer(TestTenant.Id,
            names[nameof(Customer.FirstName)],
            names[nameof(Customer.LastName)],
            names[nameof(Customer.Email)],
            names[nameof(Customer.PhoneNumber)]));

        Assert.Contains("at most", Assert.Single(error.Errors[field]));
    }

    [Fact]
    public void ContactDetailsGatherBlankErrorsAndNormalizeValidInput()
    {
        var error = Assert.Throws<CustomerValidationException>(() => new Customer(TestTenant.Id, " ", "", " ", ""));
        Assert.Equal(4, error.Errors.Count);

        var customer = new Customer(TestTenant.Id, $" {new string('A', Customer.FirstNameMaxLength)} ", " Test ", " asha@example.test ", " 555-0100 ");

        Assert.Equal(Customer.FirstNameMaxLength, customer.FirstName.Length);
        Assert.Equal("Test", customer.LastName);
        Assert.Equal("asha@example.test", customer.Email);
        Assert.Equal("555-0100", customer.PhoneNumber);
    }

    [Fact]
    public void Constructor_ShouldRejectMissingEmail()
    {
        Assert.Throws<CustomerValidationException>(() =>
            new Customer(TestTenant.Id, "Gagan", "K", "", "9999999999"));
    }
}
