namespace QuotesApi.Queries;

// Day 12: the READ side of Collections. A query is a plain record that says "give me this".
// It changes nothing. Its answer is a read model (CollectionQuotesResponse): the shape the
// "collection page" screen needs, built straight from the database without loading the
// Collection aggregate.

/// <summary>The collection page: its name and its quotes, with their text, in the order they were added.</summary>
public sealed record GetCollectionQuotesQuery(int CollectionId);
