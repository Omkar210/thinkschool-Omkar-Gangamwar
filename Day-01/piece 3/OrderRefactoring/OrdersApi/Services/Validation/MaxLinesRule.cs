namespace LegacyShop;

public sealed class MaxLinesRule : IOrderValidationRule
{
    public ValidationFailure? Validate(CreateOrderRequest request)
    {
        if (request.Items is not null && request.Items.Count > OrderRules.MaxLinesPerOrder)
        {
            return new ValidationFailure("items",
                $"An order can contain at most {OrderRules.MaxLinesPerOrder} lines.");
        }

        return null;
    }
}
