namespace LegacyShop;

/// <summary>
/// Checks each line in turn. All checks for line 0 run before line 1, so the first broken line
/// is the one reported (this is why these checks are one rule, not four).
/// </summary>
public sealed class ItemLinesRule : IOrderValidationRule
{
    public ValidationFailure? Validate(CreateOrderRequest request)
    {
        if (request.Items is null)
        {
            return null; // ItemsRequiredRule reports this case.
        }

        for (int index = 0; index < request.Items.Count; index++)
        {
            CreateOrderItemRequest? item = request.Items[index];
            string field = $"items[{index}]";

            if (item is null)
            {
                return new ValidationFailure(field, "Item cannot be null.");
            }

            if (item.ProductId <= 0)
            {
                return new ValidationFailure($"{field}.productId", "ProductId must be a positive number.");
            }

            if (item.Quantity <= 0)
            {
                return new ValidationFailure($"{field}.quantity", "Quantity must be greater than zero.");
            }

            if (item.Quantity > OrderRules.MaxQuantityPerLine)
            {
                return new ValidationFailure($"{field}.quantity",
                    $"Quantity cannot exceed {OrderRules.MaxQuantityPerLine} per line.");
            }
        }

        return null;
    }
}
