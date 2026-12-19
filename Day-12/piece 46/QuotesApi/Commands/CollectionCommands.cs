using System.Security.Claims;

namespace QuotesApi.Commands;

// Day 12: the WRITE side of Collections. A command is a plain record that says "do this".
// It carries everything the handler needs, including who is asking (the Caller), so the
// handler does not depend on HTTP. Each command has one handler class next to it.

/// <summary>Create a collection owned by the caller.</summary>
public sealed record CreateCollectionCommand(string? Name, ClaimsPrincipal Caller);

/// <summary>Add one quote to a collection. Only the collection's owner may do this.</summary>
public sealed record AddCollectionItemCommand(int CollectionId, int QuoteId, ClaimsPrincipal Caller);

/// <summary>Remove one quote from a collection. Only the collection's owner may do this.</summary>
public sealed record RemoveCollectionItemCommand(int CollectionId, int QuoteId, ClaimsPrincipal Caller);
