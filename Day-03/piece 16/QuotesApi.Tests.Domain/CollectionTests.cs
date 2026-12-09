using FluentAssertions;
using QuotesApi.Domain;

namespace QuotesApi.Tests.Domain;

/// <summary>
/// The Collection aggregate's rules, tested on the plain C# object: no database, no web host,
/// no setup. Each test builds its own aggregate, so tests cannot affect each other.
/// </summary>
public class CollectionTests
{
    private static readonly DateTime AddedAt = new(2026, 1, 15, 10, 30, 0, DateTimeKind.Utc);

    [Fact]
    public void Constructor_EmptyName_Throws()
    {
        Action act = () => new Collection("", "owner-1");

        act.Should().Throw<DomainException>().Which.Field.Should().Be("name");
    }

    [Fact]
    public void Constructor_NameLongerThan80Characters_Throws()
    {
        string name = new('a', Collection.NameMaxLength + 1);

        Action act = () => new Collection(name, "owner-1");

        act.Should().Throw<DomainException>().Which.Field.Should().Be("name");
    }

    [Fact]
    public void AddItem_51stItem_Throws()
    {
        var collection = new Collection("Favourites", "owner-1");
        for (int quoteId = 1; quoteId <= Collection.MaxItems; quoteId++)
            collection.AddItem(quoteId, AddedAt);

        Action act = () => collection.AddItem(Collection.MaxItems + 1, AddedAt);

        act.Should().Throw<DomainException>().Which.Field.Should().Be("quoteId");
        collection.Items.Should().HaveCount(Collection.MaxItems);
    }

    [Fact]
    public void AddItem_DuplicateQuoteId_Throws()
    {
        var collection = new Collection("Favourites", "owner-1");
        collection.AddItem(7, AddedAt);

        Action act = () => collection.AddItem(7, AddedAt);

        act.Should().Throw<DomainException>().Which.Field.Should().Be("quoteId");
        collection.Items.Should().ContainSingle();
    }

    [Fact]
    public void RemoveItem_QuoteNotInCollection_Throws()
    {
        var collection = new Collection("Favourites", "owner-1");

        Action act = () => collection.RemoveItem(42);

        act.Should().Throw<DomainException>().Which.Field.Should().Be("quoteId");
    }

    [Fact]
    public void AddItemThenRemoveItem_LeavesZeroItems()
    {
        var collection = new Collection("Favourites", "owner-1");

        collection.AddItem(7, AddedAt);
        collection.RemoveItem(7);

        collection.Items.Should().BeEmpty();
    }

    [Fact]
    public void IsOwnedBy_OnlyTheExactOwner()
    {
        var collection = new Collection("Favourites", "entra:tenant:alice");

        collection.IsOwnedBy("entra:tenant:alice").Should().BeTrue();
        collection.IsOwnedBy("entra:tenant:bob").Should().BeFalse();
        collection.IsOwnedBy("ENTRA:TENANT:ALICE").Should().BeFalse(); // ids are compared exactly
        collection.IsOwnedBy(null).Should().BeFalse();
    }
}
