namespace LegacyShop;

/// <summary>
/// One request-level rule for a new order (strategy pattern). Each rule checks one concern and
/// needs no database. To add a rule: write a class that implements this interface and add it
/// to <see cref="OrderValidationRules.CreateDefault"/>. OrderService does not change.
/// </summary>
public interface IOrderValidationRule
{
    /// <summary>Returns null when the request passes this rule, otherwise the problem found.</summary>
    ValidationFailure? Validate(CreateOrderRequest request);
}

/// <summary>A failed rule: which request field is wrong and why.</summary>
public sealed record ValidationFailure(string Field, string Message);
