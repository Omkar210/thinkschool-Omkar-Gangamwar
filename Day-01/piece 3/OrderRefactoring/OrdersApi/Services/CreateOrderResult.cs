namespace LegacyShop;

public enum CreateOrderStatus
{
    Created,
    Invalid,
    CustomerNotFound,
    CustomerInactive,
    ProductNotFound,

    /// <summary>Not enough stock, or stock changed concurrently while the order was being saved.</summary>
    StockConflict
}

/// <summary>
/// What the service tells the controller. Expected business outcomes ("customer not found",
/// "not enough stock") are normal return values, not exceptions; exceptions are kept for
/// things that are genuinely broken (database down, bug).
/// </summary>
public sealed class CreateOrderResult
{
    private CreateOrderResult(CreateOrderStatus status, OrderResponse? order, string? errorField, string? errorMessage)
    {
        Status = status;
        Order = order;
        ErrorField = errorField;
        ErrorMessage = errorMessage;
    }

    public CreateOrderStatus Status { get; }

    /// <summary>Set only when <see cref="Status"/> is <see cref="CreateOrderStatus.Created"/>.</summary>
    public OrderResponse? Order { get; }

    /// <summary>The request field that failed validation, e.g. "items[2].quantity".</summary>
    public string? ErrorField { get; }

    public string? ErrorMessage { get; }

    public static CreateOrderResult Success(OrderResponse order)
    {
        return new CreateOrderResult(CreateOrderStatus.Created, order, null, null);
    }

    public static CreateOrderResult Invalid(string field, string message)
    {
        return new CreateOrderResult(CreateOrderStatus.Invalid, null, field, message);
    }

    public static CreateOrderResult Failure(CreateOrderStatus status, string message)
    {
        return new CreateOrderResult(status, null, null, message);
    }
}
