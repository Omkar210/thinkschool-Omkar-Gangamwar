using Microsoft.EntityFrameworkCore;

namespace LegacyShop;

/// <summary>
/// Business logic for placing an order: validation, stock check, pricing, stock update.
/// Knows nothing about HTTP (no status codes, no HttpContext) and nothing about SQL.
/// </summary>
public sealed class OrderService
{
    private readonly IOrderRepository _repository;
    private readonly ILogger<OrderService> _logger;

    public OrderService(IOrderRepository repository, ILogger<OrderService> logger)
    {
        _repository = repository;
        _logger = logger;
    }

    public async Task<CreateOrderResult> CreateOrderAsync(CreateOrderRequest request, CancellationToken cancellationToken)
    {
        // 1. Check the request itself. No database access is needed for this.
        CreateOrderResult? validationError = ValidateRequest(request);
        if (validationError is not null)
        {
            return validationError;
        }

        // ValidateRequest has proved that Items and every element are non-null.
        // The "!" tells the compiler we know this; it does not change runtime behaviour.
        List<CreateOrderItemRequest> lines = request.Items!.Select(item => item!).ToList();

        // 2. The customer must exist and be active.
        Customer? customer = await _repository.GetCustomerAsync(request.CustomerId, cancellationToken);
        if (customer is null)
        {
            return CreateOrderResult.Failure(CreateOrderStatus.CustomerNotFound,
                $"Customer {request.CustomerId} was not found.");
        }

        if (!customer.IsActive)
        {
            return CreateOrderResult.Failure(CreateOrderStatus.CustomerInactive,
                $"Customer {customer.Id} is not active.");
        }

        // 3. Add up the units per product. The same product may appear on several lines,
        //    and the stock check must see the combined amount (the original checked each line alone).
        Dictionary<int, int> unitsByProductId = SumUnitsByProduct(lines);

        // 4. Load every requested product in ONE query and check existence and stock.
        List<Product> products = await _repository.GetProductsAsync(unitsByProductId.Keys, cancellationToken);
        Dictionary<int, Product> productsById = products.ToDictionary(product => product.Id);

        foreach (KeyValuePair<int, int> requested in unitsByProductId)
        {
            int productId = requested.Key;
            int unitsRequested = requested.Value;

            if (!productsById.TryGetValue(productId, out Product? product))
            {
                return CreateOrderResult.Failure(CreateOrderStatus.ProductNotFound,
                    $"Product {productId} was not found.");
            }

            // Ordering exactly the available stock is allowed (the original used <= here).
            if (product.Stock < unitsRequested)
            {
                return CreateOrderResult.Failure(CreateOrderStatus.StockConflict,
                    $"Insufficient stock for {product.Name}: requested {unitsRequested}, available {product.Stock}.");
            }
        }

        // 5. Build the order lines and calculate the money, once.
        var order = new Order
        {
            CustomerId = customer.Id,
            CreatedAt = DateTime.UtcNow,
            Status = OrderRules.InitialStatus
        };

        decimal subtotal = 0m;
        var responseItems = new List<OrderItemResponse>();

        foreach (CreateOrderItemRequest line in lines)
        {
            Product product = productsById[line.ProductId];
            decimal lineTotal = product.Price * line.Quantity;
            subtotal += lineTotal;

            order.Items.Add(new OrderItem
            {
                ProductId = product.Id,
                Quantity = line.Quantity,
                UnitPrice = product.Price,
                LineTotal = lineTotal
            });

            responseItems.Add(new OrderItemResponse(product.Id, product.Name, line.Quantity, product.Price, lineTotal));
        }

        decimal discount = 0m;
        if (subtotal >= OrderRules.DiscountThreshold)
        {
            discount = RoundMoney(subtotal * OrderRules.DiscountRate);
        }

        decimal tax = RoundMoney((subtotal - discount) * OrderRules.TaxRate);
        decimal total = subtotal - discount + tax;

        if (total > OrderRules.MaxOrderTotal)
        {
            return CreateOrderResult.Invalid("items",
                $"Order total {total} exceeds the allowed limit of {OrderRules.MaxOrderTotal}.");
        }

        order.Subtotal = subtotal;
        order.Discount = discount;
        order.Tax = tax;
        order.Total = total;

        // 6. Reduce stock on the tracked products. Nothing is written until SaveOrderAsync.
        foreach (KeyValuePair<int, int> requested in unitsByProductId)
        {
            productsById[requested.Key].Stock -= requested.Value;
        }

        int existingOrderCount = await _repository.CountOrdersAsync(cancellationToken);
        order.OrderNumber = OrderRules.OrderNumberPrefix + (existingOrderCount + OrderRules.FirstOrderNumber);

        // 7. Save everything in one transaction.
        try
        {
            await _repository.SaveOrderAsync(order, cancellationToken);
        }
        catch (DbUpdateConcurrencyException exception)
        {
            // Another request changed the stock of one of these products after we read it.
            // Nothing was saved (the transaction rolled back), so asking the client to retry is safe.
            // Any other exception is NOT caught here: it reaches the global exception handler (HTTP 500).
            _logger.LogWarning(exception,
                "Stock changed concurrently while creating an order for customer {CustomerId}", customer.Id);

            return CreateOrderResult.Failure(CreateOrderStatus.StockConflict,
                "Stock changed while the order was being placed. Please retry.");
        }

        // Structured logging: {OrderNumber} etc. are stored as searchable fields, not just text.
        // No personal data (customer name, email) is logged.
        _logger.LogInformation(
            "Created order {OrderNumber} (id {OrderId}) for customer {CustomerId}: {LineCount} lines, total {Total}",
            order.OrderNumber, order.Id, customer.Id, order.Items.Count, order.Total);

        var response = new OrderResponse(
            order.Id,
            order.OrderNumber,
            customer.Id,
            customer.Name,
            order.Status,
            order.CreatedAt,
            responseItems,
            order.Subtotal,
            order.Discount,
            order.Tax,
            order.Total);

        return CreateOrderResult.Success(response);
    }

    /// <summary>
    /// Checks everything that can be checked without the database.
    /// Returns null when the request is valid, otherwise the first problem found.
    /// </summary>
    private static CreateOrderResult? ValidateRequest(CreateOrderRequest request)
    {
        if (request.CustomerId <= 0)
        {
            return CreateOrderResult.Invalid("customerId", "CustomerId must be a positive number.");
        }

        if (request.Items is null || request.Items.Count == 0)
        {
            return CreateOrderResult.Invalid("items", "At least one item is required.");
        }

        if (request.Items.Count > OrderRules.MaxLinesPerOrder)
        {
            return CreateOrderResult.Invalid("items",
                $"An order can contain at most {OrderRules.MaxLinesPerOrder} lines.");
        }

        int totalUnits = 0;
        for (int index = 0; index < request.Items.Count; index++)
        {
            CreateOrderItemRequest? item = request.Items[index];
            string field = $"items[{index}]";

            if (item is null)
            {
                return CreateOrderResult.Invalid(field, "Item cannot be null.");
            }

            if (item.ProductId <= 0)
            {
                return CreateOrderResult.Invalid($"{field}.productId", "ProductId must be a positive number.");
            }

            if (item.Quantity <= 0)
            {
                return CreateOrderResult.Invalid($"{field}.quantity", "Quantity must be greater than zero.");
            }

            if (item.Quantity > OrderRules.MaxQuantityPerLine)
            {
                return CreateOrderResult.Invalid($"{field}.quantity",
                    $"Quantity cannot exceed {OrderRules.MaxQuantityPerLine} per line.");
            }

            // Cannot overflow: at most 50 lines x 999 units.
            totalUnits += item.Quantity;
        }

        if (totalUnits > OrderRules.MaxUnitsPerOrder)
        {
            return CreateOrderResult.Invalid("items",
                $"An order can contain at most {OrderRules.MaxUnitsPerOrder} units in total.");
        }

        return null;
    }

    private static Dictionary<int, int> SumUnitsByProduct(List<CreateOrderItemRequest> lines)
    {
        var unitsByProductId = new Dictionary<int, int>();
        foreach (CreateOrderItemRequest line in lines)
        {
            unitsByProductId.TryGetValue(line.ProductId, out int unitsSoFar); // 0 if not present yet
            unitsByProductId[line.ProductId] = unitsSoFar + line.Quantity;
        }

        return unitsByProductId;
    }

    /// <summary>Money is rounded to 2 decimals, halves away from zero (0.005 -> 0.01).</summary>
    private static decimal RoundMoney(decimal amount)
    {
        return Math.Round(amount, 2, MidpointRounding.AwayFromZero);
    }
}
