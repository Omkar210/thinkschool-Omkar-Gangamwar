# Why a rich Quote

The anemic `Quote` was three public setters. Its rules lived in `CreateQuoteRequestValidator`, which only the POST endpoint called. So the rules protected one door, not the data.

The rich `Quote` moves the rules onto the entity. Its constructor is private, so `Quote.Create(author, text)` is the only way to make one. It trims input, enforces author 1-200 and text 1-1000 characters, and returns every broken rule as a `DomainError`. `Author` and `Text` are get-only, so after creation not even the class can change them. Deleting sets `IsDeleted`, and a global query filter hides deleted quotes from every query, including ones written later.

## The bug it catches

Before the refactor I ran a check against the anemic code. A second code path, like a seed script or bulk import, called the repository directly:

- `new Quote { Author = "", Text = new string('x', 5000) }` saved: an empty author and 5,000 characters of text.
- Setting `Text` on a saved quote and calling `SaveChanges` changed a published quote. Every collection showing it now showed different words.

Both shipped silently. With the rich model, neither line compiles.

Hard delete was a quieter bug: it left collections holding ids of quotes that no longer existed. Soft delete keeps the row.
