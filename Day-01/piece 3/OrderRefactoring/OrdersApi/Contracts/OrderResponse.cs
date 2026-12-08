namespace LegacyShop;

// 201 Created response body. Same field names as the original anonymous object, but now the
// compiler (and OpenAPI) know the exact shape. A positional record is an immutable data class:
// the constructor parameters become read-only properties.
public sealed record OrderResponse(
    int OrderId,
    string OrderNumber,
    int CustomerId,
    string CustomerName,
    string Status,
    DateTime CreatedAt,
    IReadOnlyList<OrderItemResponse> Items,
    decimal Subtotal,
    decimal Discount,
    decimal Tax,
    decimal Total);

public sealed record OrderItemResponse(
    int ProductId,
    string Name,
    int Quantity,
    decimal UnitPrice,
    decimal LineTotal);
