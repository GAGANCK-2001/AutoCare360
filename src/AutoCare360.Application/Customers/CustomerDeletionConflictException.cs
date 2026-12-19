namespace AutoCare360.Application.Customers;

public sealed class CustomerDeletionConflictException(string message = "The customer cannot be deleted because vehicles are associated with the customer.")
    : Exception(message);
