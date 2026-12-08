using Microsoft.AspNetCore.Http.HttpResults;

namespace LegacyShop;

/// <summary>
/// HTTP layer for orders (Minimal API). Its only jobs: define the route, hand the request to
/// OrderService, and translate the service's result into an HTTP response.
/// The original, unrefactored version is preserved in legacy/OrderController.cs.
/// </summary>
public static class OrderController
{
    public static IEndpointRouteBuilder MapOrderEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPost("/api/orders", CreateOrderAsync)
            .WithName("CreateOrder");

        return app;
    }

    // ASP.NET Core fills these parameters for us:
    //   request           <- JSON body (malformed JSON is rejected with 400 before we get here)
    //   orderService      <- dependency injection container
    //   cancellationToken <- HttpContext.RequestAborted (fires if the client disconnects)
    //
    // Results<...> lists every response this endpoint can produce, so the return type documents
    // the API and the compiler rejects anything else.
    public static async Task<Results<Created<OrderResponse>, ValidationProblem, ProblemHttpResult>> CreateOrderAsync(
        CreateOrderRequest request,
        OrderService orderService,
        CancellationToken cancellationToken)
    {
        CreateOrderResult result = await orderService.CreateOrderAsync(request, cancellationToken);

        switch (result.Status)
        {
            case CreateOrderStatus.Created:
                // There is no GET /api/orders/{id} endpoint yet, so no Location header is sent.
                string? location = null;
                return TypedResults.Created(location, result.Order);

            case CreateOrderStatus.Invalid:
                var errors = new Dictionary<string, string[]>
                {
                    [result.ErrorField!] = new[] { result.ErrorMessage! }
                };
                return TypedResults.ValidationProblem(errors);

            case CreateOrderStatus.CustomerNotFound:
                return Problem(StatusCodes.Status404NotFound, "Customer not found", result.ErrorMessage);

            case CreateOrderStatus.CustomerInactive:
                return Problem(StatusCodes.Status403Forbidden, "Customer is not active", result.ErrorMessage);

            case CreateOrderStatus.ProductNotFound:
                return Problem(StatusCodes.Status404NotFound, "Product not found", result.ErrorMessage);

            case CreateOrderStatus.StockConflict:
                return Problem(StatusCodes.Status409Conflict, "Insufficient stock", result.ErrorMessage);

            default:
                // A new enum value was added without updating this mapping: that is a programming error.
                throw new InvalidOperationException($"Unhandled order status '{result.Status}'.");
        }
    }

    private static ProblemHttpResult Problem(int statusCode, string title, string? detail)
    {
        return TypedResults.Problem(statusCode: statusCode, title: title, detail: detail);
    }
}
