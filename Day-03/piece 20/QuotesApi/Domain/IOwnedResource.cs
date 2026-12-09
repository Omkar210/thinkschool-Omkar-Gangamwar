namespace QuotesApi.Domain;

/// <summary>
/// Something a user created and only that user may change (a Quote, a Collection).
/// Lets one authorization rule, ResourceOwnerRequirement, protect every kind of owned thing.
/// </summary>
public interface IOwnedResource
{
    int Id { get; }

    /// <summary>"local:{sub}" or "entra:{tid}:{oid}"; null if the owner was never recorded.</summary>
    string? OwnerId { get; }

    /// <summary>True only for a recorded owner that matches exactly.</summary>
    bool IsOwnedBy(string? ownerId);
}
