namespace LegacyShop;

public sealed class MaxTotalUnitsRule : IOrderValidationRule
{
    public ValidationFailure? Validate(CreateOrderRequest request)
    {
        if (request.Items is null)
        {
            return null; // ItemsRequiredRule reports this case.
        }

        // long, not int: this rule may run on its own, before the per-line limit has capped
        // each quantity, and int.MaxValue + 1 would silently wrap to a negative number.
        long totalUnits = 0;
        foreach (CreateOrderItemRequest? item in request.Items)
        {
            if (item is not null && item.Quantity > 0)
            {
                totalUnits += item.Quantity;
            }
        }

        if (totalUnits > OrderRules.MaxUnitsPerOrder)
        {
            return new ValidationFailure("items",
                $"An order can contain at most {OrderRules.MaxUnitsPerOrder} units in total.");
        }

        return null;
    }
}
