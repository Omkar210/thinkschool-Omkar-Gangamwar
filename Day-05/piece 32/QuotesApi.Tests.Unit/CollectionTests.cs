using FluentAssertions;
using QuotesApi.Domain;

namespace QuotesApi.Tests.Unit;

/// <summary>
/// The Collection aggregate's rules on the plain C# object: no database, no web host.
/// Each test builds its own aggregate, so tests cannot affect each other.
/// </summary>
public class CollectionTests
{
    private static readonly DateTime AddedAt = new(2026, 1, 15, 10, 30, 0, DateTimeKind.Utc);

    // ---- Constructor: name and owner validation (every branch) ----

    [Fact]
    public void Constructor_ValidNameAndOwner_TrimsNameAndStartsEmpty()
    {
        var collection = new Collection("  Favourites  ", "local:1");

        collection.Name.Should().Be("Favourites");
        collection.OwnerId.Should().Be("local:1");
        collection.Items.Should().BeEmpty();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("    ")]
    public void Constructor_BlankName_ThrowsNameRequired(string? name)
    {
        Action act = () => new Collection(name!, "local:1");

        act.Should().Throw<DomainException>()
            .Which.Should().Match<DomainException>(e => e.Field == "name" && e.Message == "Name is required.");
    }

    [Theory]
    [InlineData(Collection.NameMinLength - 1)]
    [InlineData(Collection.NameMaxLength + 1)]
    public void Constructor_NameOutsideLengthRange_ThrowsNameLengthError(int length)
    {
        string name = new('a', length);

        Action act = () => new Collection(name, "local:1");

        act.Should().Throw<DomainException>().Which.Field.Should().Be("name");
    }

    [Theory]
    [InlineData(Collection.NameMinLength)]
    [InlineData(Collection.NameMaxLength)]
    public void Constructor_NameAtLengthLimit_Succeeds(int length)
    {
        string name = new('a', length);

        var collection = new Collection(name, "local:1");

        collection.Name.Should().HaveLength(length);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Constructor_BlankOwner_ThrowsOwnerRequired(string? ownerId)
    {
        Action act = () => new Collection("Favourites", ownerId!);

        act.Should().Throw<DomainException>().Which.Field.Should().Be("ownerId");
    }

    [Fact]
    public void Constructor_OwnerOverMaxLength_ThrowsOwnerLengthError()
    {
        string ownerId = new('o', Collection.OwnerIdMaxLength + 1);

        Action act = () => new Collection("Favourites", ownerId);

        act.Should().Throw<DomainException>().Which.Field.Should().Be("ownerId");
    }

    // ---- AddItem / RemoveItem ----

    [Fact]
    public void AddItem_NewQuote_StoresQuoteIdAndTime()
    {
        var collection = new Collection("Favourites", "local:1");

        collection.AddItem(7, AddedAt);

        collection.Items.Should().ContainSingle()
            .Which.Should().Match<CollectionItem>(i => i.QuoteId == 7 && i.AddedAt == AddedAt);
    }

    [Fact]
    public void AddItem_51stItem_ThrowsAndKeeps50()
    {
        var collection = new Collection("Favourites", "local:1");
        for (int quoteId = 1; quoteId <= Collection.MaxItems; quoteId++)
            collection.AddItem(quoteId, AddedAt);

        Action act = () => collection.AddItem(Collection.MaxItems + 1, AddedAt);

        act.Should().Throw<DomainException>().Which.Field.Should().Be("quoteId");
        collection.Items.Should().HaveCount(Collection.MaxItems);
    }

    [Fact]
    public void AddItem_DuplicateQuoteId_ThrowsAndKeepsOne()
    {
        var collection = new Collection("Favourites", "local:1");
        collection.AddItem(7, AddedAt);

        Action act = () => collection.AddItem(7, AddedAt);

        act.Should().Throw<DomainException>().Which.Field.Should().Be("quoteId");
        collection.Items.Should().ContainSingle();
    }

    [Fact]
    public void RemoveItem_QuoteInCollection_LeavesNoItems()
    {
        var collection = new Collection("Favourites", "local:1");
        collection.AddItem(7, AddedAt);

        collection.RemoveItem(7);

        collection.Items.Should().BeEmpty();
    }

    [Fact]
    public void RemoveItem_QuoteNotInCollection_Throws()
    {
        var collection = new Collection("Favourites", "local:1");

        Action act = () => collection.RemoveItem(42);

        act.Should().Throw<DomainException>().Which.Field.Should().Be("quoteId");
    }

    // ---- Version: the optimistic-concurrency token (see QuotesDbContext) ----

    [Fact]
    public void AddItem_Succeeds_IncrementsVersion()
    {
        var collection = new Collection("Favourites", "local:1");
        int before = collection.Version;

        collection.AddItem(7, AddedAt);

        collection.Version.Should().Be(before + 1);
    }

    [Fact]
    public void RemoveItem_Succeeds_IncrementsVersion()
    {
        var collection = new Collection("Favourites", "local:1");
        collection.AddItem(7, AddedAt);
        int before = collection.Version;

        collection.RemoveItem(7);

        collection.Version.Should().Be(before + 1);
    }

    [Fact]
    public void AddItem_RejectedDuplicate_LeavesVersionUnchanged()
    {
        // A refused change must not look like a change, or a concurrent writer would get a
        // false conflict.
        var collection = new Collection("Favourites", "local:1");
        collection.AddItem(7, AddedAt);
        int before = collection.Version;

        Action act = () => collection.AddItem(7, AddedAt);

        act.Should().Throw<DomainException>();
        collection.Version.Should().Be(before);
    }

    // ---- Ownership ----

    [Theory]
    [InlineData("entra:tenant:alice", true)]
    [InlineData("entra:tenant:bob", false)]
    [InlineData("ENTRA:TENANT:ALICE", false)] // ids are compared exactly
    [InlineData(null, false)]
    public void IsOwnedBy_GivenCallerId_ReturnsTrueOnlyForExactOwner(string? callerId, bool expected)
    {
        var collection = new Collection("Favourites", "entra:tenant:alice");

        bool owned = collection.IsOwnedBy(callerId);

        owned.Should().Be(expected);
    }
}
