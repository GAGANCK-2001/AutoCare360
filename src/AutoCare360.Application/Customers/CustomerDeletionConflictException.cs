namespace AutoCare360.Application.Customers;

public sealed class CustomerDeletionConflictException()
    : Exception("The customer cannot be deleted because vehicles are associated with the customer.");
