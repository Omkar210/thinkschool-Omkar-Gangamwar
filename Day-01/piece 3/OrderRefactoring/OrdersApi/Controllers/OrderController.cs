using Microsoft.AspNetCore.Mvc;

namespace LegacyShop;

public class OrderController
{
    private readonly AppDbContext _db;

    public OrderController(AppDbContext db)
    {
        _db = db;
    }

    public static void MapRoutes(WebApplication app)
    {
        app.MapPost("/api/orders", ([FromServices] OrderController controller, HttpContext ctx) => controller.CreateOrder(ctx));
    }

    public async Task<object> CreateOrder(HttpContext ctx)
    {
        CreateOrderRequest req = null;
        try
        {
            req = await ctx.Request.ReadFromJsonAsync<CreateOrderRequest>();
        }
        catch { }

        if (req == null)
        {
            ctx.Response.StatusCode = 400;
            return new { error = "Invalid request body" };
        }

        if (req.CustomerId <= 0)
        {
            ctx.Response.StatusCode = 400;
            return new { error = "CustomerId is required" };
        }

        if (req.Items == null || req.Items.Count == 0)
        {
            ctx.Response.StatusCode = 400;
            return new { error = "At least one item is required" };
        }

        if (req.Items.Count > 50)
        {
            ctx.Response.StatusCode = 400;
            return new { error = "Too many items in order" };
        }

        int totalUnits = 0;
        foreach (var check in req.Items)
        {
            if (check == null)
            {
                ctx.Response.StatusCode = 400;
                return new { error = "Item cannot be null" };
            }
            else
            {
                if (check.ProductId <= 0)
                {
                    ctx.Response.StatusCode = 400;
                    return new { error = "Invalid product id" };
                }
                else
                {
                    if (check.Quantity <= 0)
                    {
                        ctx.Response.StatusCode = 400;
                        return new { error = "Quantity must be greater than zero" };
                    }
                    else
                    {
                        totalUnits = totalUnits + check.Quantity;
                    }
                }
            }
        }

        if (totalUnits > 5000)
        {
            ctx.Response.StatusCode = 400;
            return new { error = "Too many units in order" };
        }

        Customer customer = null;
        try
        {
            customer = _db.Customers.FirstOrDefault(cu => cu.Id == req.CustomerId);
        }
        catch { }

        if (customer != null)
        {
            if (customer.IsActive)
            {
                decimal previewSubtotal = 0;
                foreach (var line in req.Items)
                {
                    if (line != null)
                    {
                        if (line.ProductId > 0)
                        {
                            if (line.Quantity > 0)
                            {
                                if (line.Quantity <= 999)
                                {
                                    var p = _db.Products.FirstOrDefault(pr => pr.Id == line.ProductId);
                                    if (p.Stock <= line.Quantity)
                                    {
                                        ctx.Response.StatusCode = 409;
                                        return new { error = "Insufficient stock for " + p.Name };
                                    }
                                    previewSubtotal = previewSubtotal + (p.Price * line.Quantity);
                                }
                                else
                                {
                                    ctx.Response.StatusCode = 400;
                                    return new { error = "Quantity too large" };
                                }
                            }
                            else
                            {
                                ctx.Response.StatusCode = 400;
                                return new { error = "Quantity must be greater than zero" };
                            }
                        }
                        else
                        {
                            ctx.Response.StatusCode = 400;
                            return new { error = "Invalid product id" };
                        }
                    }
                    else
                    {
                        ctx.Response.StatusCode = 400;
                        return new { error = "Item cannot be null" };
                    }
                }

                decimal previewDiscount = 0;
                if (previewSubtotal > 5000)
                {
                    previewDiscount = previewSubtotal * 0.10m;
                }
                decimal previewTax = (previewSubtotal - previewDiscount) * 0.18m;
                decimal previewTotal = previewSubtotal - previewDiscount + previewTax;

                if (previewTotal > 500000)
                {
                    ctx.Response.StatusCode = 400;
                    return new { error = "Order value exceeds allowed limit" };
                }

                var order = new Order();
                order.CustomerId = customer.Id;
                order.OrderNumber = "ORD-" + (_db.Orders.ToList().Count + 1001);
                order.CreatedAt = DateTime.UtcNow;
                order.Status = "PENDING";

                decimal subtotal = 0;
                var orderItems = new List<OrderItem>();
                var responseItems = new List<object>();
                foreach (var item in req.Items)
                {
                    if (item.ProductId > 0)
                    {
                        if (item.Quantity > 0)
                        {
                            var product = _db.Products.FirstOrDefault(pr => pr.Id == item.ProductId);
                            if (product.Stock <= item.Quantity)
                            {
                                ctx.Response.StatusCode = 409;
                                return new { error = "Insufficient stock for " + product.Name };
                            }
                            else
                            {
                                decimal lineTotal = product.Price * item.Quantity;
                                subtotal = subtotal + lineTotal;

                                var orderItem = new OrderItem();
                                orderItem.ProductId = product.Id;
                                orderItem.Quantity = item.Quantity;
                                orderItem.UnitPrice = product.Price;
                                orderItem.LineTotal = lineTotal;
                                orderItems.Add(orderItem);

                                responseItems.Add(new
                                {
                                    productId = product.Id,
                                    name = product.Name,
                                    quantity = item.Quantity,
                                    unitPrice = product.Price,
                                    lineTotal = lineTotal
                                });
                            }
                        }
                    }
                }

                foreach (var si in orderItems)
                {
                    var stockProduct = _db.Products.FirstOrDefault(pr => pr.Id == si.ProductId);
                    stockProduct.Stock -= si.Quantity;
                    _db.SaveChanges();
                }

                foreach (var vi in orderItems)
                {
                    var verify = _db.Products.FirstOrDefault(pr => pr.Id == vi.ProductId);

                    if (verify.Stock < 0)
                    {
                        verify.Stock = 0;
                        _db.SaveChanges();
                    }
#pragma warning restore CS8602 // Dereference of a possibly null reference.

                }

                decimal discount = 0;
                if (subtotal > 5000)
                {
                    discount = subtotal * 0.10m;
                }
                decimal taxableAmount = subtotal - discount;
                decimal tax = taxableAmount * 0.18m;
                decimal total = taxableAmount + tax;

                order.Subtotal = Math.Round(subtotal, 2);
                order.Discount = Math.Round(discount, 2);
                order.Tax = Math.Round(tax, 2);
                order.Total = Math.Round(total, 2);

                try
                {
                    _db.Orders.Add(order);
                    _db.SaveChanges();
                }
                catch { }

                foreach (var ri in orderItems)
                {
                    ri.OrderId = order.Id;
                    _db.OrderItems.Add(ri);
                    _db.SaveChanges();
                }

                string logLine = DateTime.Now + " " + order.OrderNumber + " customer=" + customer.Id;
                foreach (var li in orderItems)
                {
                    logLine = logLine + " [" + li.ProductId + "x" + li.Quantity + "]";
                }
                try
                {
                    File.AppendAllText("orders.log", logLine + " total=" + total + Environment.NewLine);
                }
                catch { }

                Console.WriteLine("Order created " + order.OrderNumber + " for customer " + customer.Id);

                ctx.Response.StatusCode = 201;
                return new
                {
                    orderId = order.Id,
                    orderNumber = order.OrderNumber,
                    customerId = customer.Id,
                    customerName = customer.Name,
                    status = order.Status,
                    createdAt = order.CreatedAt,
                    items = responseItems,
                    subtotal = order.Subtotal,
                    discount = order.Discount,
                    tax = order.Tax,
                    total = order.Total
                };
            }
            else
            {
                ctx.Response.StatusCode = 403;
                return new { error = "Customer is not active" };
            }
        }
        else
        {
            ctx.Response.StatusCode = 404;
            return new { error = "Customer not found" };
        }
    }
}
