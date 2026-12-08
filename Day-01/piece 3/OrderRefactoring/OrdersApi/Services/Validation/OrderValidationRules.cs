namespace LegacyShop;

/// <summary>
/// The single list of order validation rules, used by Program.cs (dependency injection) and by
/// the unit tests, so the two can never drift apart.
/// </summary>
public static class OrderValidationRules
{
    /// <summary>
    /// Rules run in this order and validation stops at the first failure, so the order decides
    /// which error a client sees when several things are wrong. Rules that need Items to exist
    /// come after <see cref="ItemsRequiredRule"/>.
    /// </summary>
    public static IReadOnlyList<IOrderValidationRule> CreateDefault()
    {
        return new IOrderValidationRule[]
        {
            new CustomerIdRule(),
            new ItemsRequiredRule(),
            new MaxLinesRule(),
            new ItemLinesRule(),
            new MaxTotalUnitsRule()
        };
    }
}
