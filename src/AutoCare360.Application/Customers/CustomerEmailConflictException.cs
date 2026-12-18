namespace AutoCare360.Application.Customers;

public sealed class CustomerEmailConflictException()
    : Exception("A customer with this email address already exists.");
