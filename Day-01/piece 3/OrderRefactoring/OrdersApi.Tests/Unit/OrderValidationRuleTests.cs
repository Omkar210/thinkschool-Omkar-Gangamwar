using LegacyShop;

namespace OrdersApi.Tests.Unit;

public sealed class OrderValidationRuleTests
{
    [Fact]
    public void ShouldRejectOrdersWithNegativeQuantity()
    {
        var request = new CreateOrderRequest
        {
            CustomerId = 1,
            Items = new List<CreateOrderItemRequest?>
            {
                new() { ProductId = 1, Quantity = -1 }
            }
        };

        ValidationFailure? failure = ValidateRequest(request);

        Assert.NotNull(failure);
        Assert.Equal("items[0].quantity", failure.Field);
    }

    [Fact]
    public void ShouldRejectOrdersWithMoreThan50Lines()
    {
        var request = new CreateOrderRequest
        {
            CustomerId = 1,
            Items = Enumerable.Range(0, 51)
                .Select(_ => (CreateOrderItemRequest?)new() { ProductId = 1, Quantity = 1 })
                .ToList()
        };

        ValidationFailure? failure = ValidateRequest(request);

        Assert.NotNull(failure);
        Assert.Equal("items", failure.Field);
    }

    [Fact]
    public void ShouldAcceptLineWithExactly999Units()
    {
        var request = new CreateOrderRequest
        {
            CustomerId = 1,
            Items = new List<CreateOrderItemRequest?>
            {
                new() { ProductId = 1, Quantity = 999 }
            }
        };

        ValidationFailure? failure = ValidateRequest(request);

        Assert.Null(failure);
    }

    private static ValidationFailure? ValidateRequest(CreateOrderRequest request)
    {
        foreach (IOrderValidationRule rule in OrderValidationRules.CreateDefault())
        {
            ValidationFailure? failure = rule.Validate(request);
            if (failure is not null)
            {
                return failure;
            }
        }

        return null;
    }
}