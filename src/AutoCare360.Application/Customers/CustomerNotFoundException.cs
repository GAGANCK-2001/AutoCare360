namespace AutoCare360.Application.Customers;

public sealed class CustomerNotFoundException()
    : Exception("The requested customer was not found.");
