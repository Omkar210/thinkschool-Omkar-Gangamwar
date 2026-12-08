namespace LegacyShop;

/// <summary>
/// Every business number for orders, defined once. Values are unchanged from the original code;
/// only the discount comparison was corrected to "at least" the threshold.
/// </summary>
public static class OrderRules
{
    public const int MaxLinesPerOrder = 50;
    public const int MaxQuantityPerLine = 999;
    public const int MaxUnitsPerOrder = 5000;

    /// <summary>A 10% discount applies when the subtotal is at least this amount.</summary>
    public const decimal DiscountThreshold = 5000m;
    public const decimal DiscountRate = 0.10m;
    public const decimal TaxRate = 0.18m;

    /// <summary>Orders whose final total is above this value are rejected.</summary>
    public const decimal MaxOrderTotal = 500000m;

    /// <summary>The first order gets ORD-1001, the second ORD-1002, and so on.</summary>
    public const int FirstOrderNumber = 1001;
    public const string OrderNumberPrefix = "ORD-";

    public const string InitialStatus = "PENDING";
}
