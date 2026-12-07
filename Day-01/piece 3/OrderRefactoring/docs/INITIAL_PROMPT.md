Act as a developer maintaining a poorly designed, two-year-old legacy e-commerce backend.

Generate a deliberately bad but compilable ASP.NET Core .NET 10 Minimal API application using C#, Entity Framework Core and SQLite.

The primary file must be named `OrderController.cs` and contain approximately 300 lines of code, with one giant asynchronous handler for `POST /api/orders`.

Although the file is named OrderController.cs, register the handler using ASP.NET Core Minimal API routing.

**Business requirements:**

- Accept a customer ID and a collection of order items containing product IDs and quantities.
- Validate the customer and order items.
- Retrieve products from the database.
- Check available inventory.
- Calculate the order subtotal.
- Apply a 10% discount when the subtotal is at least 5,000.
- Apply 18% tax to the discounted subtotal.
- Calculate the final order amount.
- Update product inventory.
- Save the order and its order items.
- Return an HTTP response containing the order details.

**Deliberately introduce the following code smells:**

1. One giant method of approximately 300 lines.
2. Mix HTTP handling, business logic, validation and EF Core data access inside the same method.
3. Include exactly four empty `catch { }` blocks that silently swallow exceptions.
4. Use synchronous EF Core methods such as `ToList()`, `FirstOrDefault()` and `SaveChanges()` inside an async handler.
5. Return `Task<object>` instead of strongly typed HTTP results.
6. Use hardcoded business constants and magic numbers.
7. Duplicate validation and calculation logic.
8. Introduce excessive nested conditional statements.
9. Execute database queries inside loops, creating an N+1 query problem.
10. Directly inject the DbContext into the controller without a service or repository abstraction.
11. Perform multiple database writes without an explicit transaction covering the entire order operation.
12. Introduce an off-by-one bug that rejects an order when the requested quantity exactly equals the available stock.
13. Introduce a null dereference when a requested product does not exist.
14. Introduce a discount calculation bug at the exact threshold of 5,000.
15. Do not accept or propagate cancellation tokens.
16. Do not implement structured logging.
17. Do not create any automated tests.

Generate the supporting entity models, DbContext, Program.cs, SQLite configuration and deterministic seed data required to compile and run the application.

Keep supporting files minimal. All deliberately bad business logic must remain inside OrderController.cs.

The project must compile successfully. Runtime and business logic bugs are intentional.

Do not refactor, fix, optimize or improve the deliberately bad implementation.

Do not add comments identifying where the bugs or code smells are located. I will identify them independently during code review.

Generate the original implementation only and stop after completing it.