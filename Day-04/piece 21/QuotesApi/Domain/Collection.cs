namespace QuotesApi.Domain;

/// <summary>
/// Aggregate root: a named, curated set of quotes owned by a user.
///
/// Every change goes through a method on this class, and each method checks the rules before
/// changing anything, so a Collection is valid after every operation:
///   - Name is 3-80 characters after trimming, and not blank.
///   - At most 50 items.
///   - A quote appears at most once.
/// Nothing outside can modify the item list: it is exposed read-only and the setters are private.
/// Quotes are a separate aggregate, referenced only by QuoteId.
/// </summary>
public sealed class Collection : IOwnedResource
{
    public const int NameMinLength = 3;
    public const int NameMaxLength = 80;
    public const int OwnerIdMaxLength = 100;
    public const int MaxItems = 50;

    // The real list. EF Core reads and writes this field; callers only ever see Items (read-only).
    private readonly List<CollectionItem> _items = new();

    // Used by EF Core when loading from the database. Private so application code cannot create
    // a Collection that skipped validation.
    private Collection()
    {
        Name = string.Empty;
        OwnerId = string.Empty;
    }

    public Collection(string name, string ownerId)
    {
        Name = ValidateName(name);
        OwnerId = ValidateOwnerId(ownerId);
    }

    public int Id { get; private set; }
    public string Name { get; private set; }
    public string OwnerId { get; private set; }

    /// <summary>Exact, case-sensitive match: owner ids are opaque ids, not names.</summary>
    public bool IsOwnedBy(string? ownerId)
    {
        return ownerId is not null && string.Equals(OwnerId, ownerId, StringComparison.Ordinal);
    }

    /// <summary>
    /// Incremented on every change and used as a concurrency token, so two requests that both
    /// loaded version 7 cannot both save (see QuotesDbContext). Without it, two simultaneous
    /// "add" calls could each see 49 items and together store 51.
    /// </summary>
    public int Version { get; private set; }

    public IReadOnlyList<CollectionItem> Items => _items.AsReadOnly();

    /// <summary>Adds a quote, or throws <see cref="DomainException"/> if a rule would break.</summary>
    public void AddItem(int quoteId, DateTime addedAtUtc)
    {
        if (ContainsQuote(quoteId))
        {
            throw new DomainException("quoteId", $"Quote {quoteId} is already in this collection.");
        }

        if (_items.Count >= MaxItems)
        {
            throw new DomainException("quoteId", $"A collection can contain at most {MaxItems} quotes.");
        }

        _items.Add(new CollectionItem(quoteId, addedAtUtc));
        Version++;
    }

    /// <summary>
    /// Removes a quote, or throws <see cref="DomainException"/> if it is not in the collection.
    /// Callers that want a "not found" answer instead (the DELETE endpoint returns 404) check
    /// <see cref="ContainsQuote"/> first.
    /// </summary>
    public void RemoveItem(int quoteId)
    {
        int removedCount = _items.RemoveAll(item => item.QuoteId == quoteId);
        if (removedCount == 0)
        {
            throw new DomainException("quoteId", $"Quote {quoteId} is not in this collection.");
        }

        Version++;
    }

    public bool ContainsQuote(int quoteId)
    {
        return _items.Any(item => item.QuoteId == quoteId);
    }

    private static string ValidateName(string? name)
    {
        string trimmed = name?.Trim() ?? string.Empty;

        if (trimmed.Length == 0)
        {
            throw new DomainException("name", "Name is required.");
        }

        if (trimmed.Length < NameMinLength || trimmed.Length > NameMaxLength)
        {
            throw new DomainException("name",
                $"Name must be between {NameMinLength} and {NameMaxLength} characters.");
        }

        return trimmed;
    }

    private static string ValidateOwnerId(string? ownerId)
    {
        string trimmed = ownerId?.Trim() ?? string.Empty;

        if (trimmed.Length == 0)
        {
            throw new DomainException("ownerId", "OwnerId is required.");
        }

        if (trimmed.Length > OwnerIdMaxLength)
        {
            throw new DomainException("ownerId", $"OwnerId must not exceed {OwnerIdMaxLength} characters.");
        }

        return trimmed;
    }
}
