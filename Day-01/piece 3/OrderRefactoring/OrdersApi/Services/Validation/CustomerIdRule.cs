namespace LegacyShop;

public sealed class CustomerIdRule : IOrderValidationRule
{
    public ValidationFailure? Validate(CreateOrderRequest request)
    {
        if (request.CustomerId <= 0)
        {
            return new ValidationFailure("customerId", "CustomerId must be a positive number.");
        }

        return null;
    }
}
