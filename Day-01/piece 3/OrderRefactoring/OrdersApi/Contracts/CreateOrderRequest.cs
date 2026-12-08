namespace LegacyShop;

// JSON body of POST /api/orders. The JSON field names are unchanged from the original API
// (customerId, items[].productId, items[].quantity).
//
// Items and its elements are declared nullable on purpose: System.Text.Json will happily put
// null there if the client sends "items": null or "items": [null], so the type tells the truth
// and the compiler forces the service to check.
public sealed class CreateOrderRequest
{
    public int CustomerId { get; set; }
    public List<CreateOrderItemRequest?>? Items { get; set; }
}

public sealed class CreateOrderItemRequest
{
    public int ProductId { get; set; }
    public int Quantity { get; set; }
}
