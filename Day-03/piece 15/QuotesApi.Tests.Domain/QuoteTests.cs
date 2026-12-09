using FluentAssertions;
using QuotesApi.Models;

namespace QuotesApi.Tests.Domain;

public class QuoteTests
{
    private const string Owner = "local:1";

    [Fact]
    public void Create_ValidInput_ReturnsTrimmedQuote()
    {
        QuoteCreationResult result = Quote.Create("  Seneca  ", "  Luck is preparation.  ", Owner);

        result.Succeeded.Should().BeTrue();
        result.Quote!.Author.Should().Be("Seneca");
        result.Quote.Text.Should().Be("Luck is preparation.");
    }

    [Fact]
    public void Create_EmptyAuthorAndText_ReturnsBothErrors()
    {
        QuoteCreationResult result = Quote.Create("   ", null, Owner);

        result.Quote.Should().BeNull();
        result.Errors.Select(e => e.Field).Should().BeEquivalentTo("author", "text");
    }

    [Fact]
    public void Create_AuthorAtLimit_Succeeds_OneOverFails()
    {
        Quote.Create(new string('a', Quote.AuthorMaxLength), "Text", Owner).Succeeded.Should().BeTrue();

        Quote.Create(new string('a', Quote.AuthorMaxLength + 1), "Text", Owner)
            .Errors.Should().ContainSingle(e => e.Field == "author");
    }

    [Fact]
    public void Create_TextAtLimit_Succeeds_OneOverFails()
    {
        Quote.Create("Seneca", new string('t', Quote.TextMaxLength), Owner).Succeeded.Should().BeTrue();

        Quote.Create("Seneca", new string('t', Quote.TextMaxLength + 1), Owner)
            .Errors.Should().ContainSingle(e => e.Field == "text");
    }

    [Fact]
    public void Delete_MarksDeleted_AndKeepsText()
    {
        Quote quote = Quote.Create("Seneca", "Original", Owner).Quote!;

        quote.Delete();

        quote.IsDeleted.Should().BeTrue();
        quote.Text.Should().Be("Original");
    }

    [Fact]
    public void Text_HasNoSetter()
    {
        // The real guard is the compiler: `quote.Text = "..."` does not build. This test keeps
        // anyone from quietly adding a setter back.
        typeof(Quote).GetProperty(nameof(Quote.Text))!.CanWrite.Should().BeFalse();
    }

    // ---- Owner ----

    [Fact]
    public void Create_RecordsTheOwner_AndOnlyThatOwnerOwnsIt()
    {
        Quote quote = Quote.Create("Seneca", "Text", "entra:tenant:alice").Quote!;

        quote.OwnerId.Should().Be("entra:tenant:alice");
        quote.IsOwnedBy("entra:tenant:alice").Should().BeTrue();
        quote.IsOwnedBy("entra:tenant:bob").Should().BeFalse();
        quote.IsOwnedBy("ENTRA:TENANT:ALICE").Should().BeFalse(); // exact match only
        quote.IsOwnedBy(null).Should().BeFalse();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Create_WithoutOwner_Throws(string? ownerId)
    {
        // The owner comes from the token, not the user, so a missing one is a programming bug.
        Action create = () => Quote.Create("Seneca", "Text", ownerId!);

        create.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void Create_OwnerOverMaxLength_Throws()
    {
        Action create = () => Quote.Create("Seneca", "Text", new string('o', Quote.OwnerIdMaxLength + 1));

        create.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void Owner_HasNoSetter()
    {
        typeof(Quote).GetProperty(nameof(Quote.OwnerId))!.CanWrite.Should().BeFalse();
    }
}
