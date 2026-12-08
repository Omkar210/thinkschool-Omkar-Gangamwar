namespace LegacyShop;

public sealed class ItemsRequiredRule : IOrderValidationRule
{
    public ValidationFailure? Validate(CreateOrderRequest request)
    {
        if (request.Items is null || request.Items.Count == 0)
        {
            return new ValidationFailure("items", "At least one item is required.");
        }

        return null;
    }
}
