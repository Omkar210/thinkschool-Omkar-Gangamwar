using FluentAssertions;
using QuotesApi.Models;

namespace QuotesApi.Tests.Unit;

/// <summary>
/// Quote.Create: the only way to make a Quote. User input (author, text) breaks rules by
/// returning errors; the owner comes from the token, so a bad owner is a bug and throws.
/// </summary>
public class QuoteTests
{
    private const string Owner = "local:1";

    // ---- Create: success ----

    [Fact]
    public void Create_ValidInput_ReturnsTrimmedQuoteWithOwner()
    {
        // Arrange
        const string author = "  Seneca  ";
        const string text = "  Luck is preparation.  ";

        // Act
        QuoteCreationResult result = Quote.Create(author, text, Owner);

        // Assert
        result.Succeeded.Should().BeTrue();
        result.Errors.Should().BeEmpty();
        result.Quote!.Author.Should().Be("Seneca");
        result.Quote.Text.Should().Be("Luck is preparation.");
        result.Quote.OwnerId.Should().Be(Owner);
        result.Quote.IsDeleted.Should().BeFalse();
    }

    [Fact]
    public void Create_AuthorAndTextAtMaxLength_Succeeds()
    {
        string author = new('a', Quote.AuthorMaxLength);
        string text = new('t', Quote.TextMaxLength);

        QuoteCreationResult result = Quote.Create(author, text, Owner);

        result.Succeeded.Should().BeTrue();
    }

    [Fact]
    public void Create_AuthorAtMaxLengthPlusSurroundingSpaces_SucceedsBecauseLengthIsCheckedAfterTrimming()
    {
        string author = "   " + new string('a', Quote.AuthorMaxLength) + "   ";

        QuoteCreationResult result = Quote.Create(author, "Text", Owner);

        result.Succeeded.Should().BeTrue();
        result.Quote!.Author.Should().HaveLength(Quote.AuthorMaxLength);
    }

    // ---- Create: every failure mode of the user's input ----

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("    ")]
    public void Create_BlankAuthor_ReturnsAuthorRequiredError(string? author)
    {
        QuoteCreationResult result = Quote.Create(author, "Text", Owner);

        result.Succeeded.Should().BeFalse();
        result.Quote.Should().BeNull();
        result.Errors.Should().ContainSingle()
            .Which.Should().Be(new QuotesApi.Domain.DomainError("author", "Author is required."));
    }

    [Fact]
    public void Create_AuthorOneOverMaxLength_ReturnsAuthorLengthError()
    {
        string author = new('a', Quote.AuthorMaxLength + 1);

        QuoteCreationResult result = Quote.Create(author, "Text", Owner);

        result.Errors.Should().ContainSingle()
            .Which.Should().Be(new QuotesApi.Domain.DomainError("author", "Author must not exceed 200 characters."));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("\t \n")]
    public void Create_BlankText_ReturnsTextRequiredError(string? text)
    {
        QuoteCreationResult result = Quote.Create("Seneca", text, Owner);

        result.Errors.Should().ContainSingle()
            .Which.Should().Be(new QuotesApi.Domain.DomainError("text", "Quote text is required."));
    }

    [Fact]
    public void Create_TextOneOverMaxLength_ReturnsTextLengthError()
    {
        string text = new('t', Quote.TextMaxLength + 1);

        QuoteCreationResult result = Quote.Create("Seneca", text, Owner);

        result.Errors.Should().ContainSingle()
            .Which.Should().Be(new QuotesApi.Domain.DomainError("text", "Quote text must not exceed 1000 characters."));
    }

    [Fact]
    public void Create_AuthorAndTextBothInvalid_ReturnsBothErrorsAndNoQuote()
    {
        QuoteCreationResult result = Quote.Create("   ", null, Owner);

        result.Quote.Should().BeNull();
        result.Errors.Select(e => e.Field).Should().BeEquivalentTo("author", "text");
    }

    // ---- Create: the owner (from the token, not the user) ----

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Create_BlankOwner_ThrowsArgumentException(string? ownerId)
    {
        Action create = () => Quote.Create("Seneca", "Text", ownerId!);

        create.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void Create_OwnerOverMaxLength_ThrowsArgumentException()
    {
        string ownerId = new('o', Quote.OwnerIdMaxLength + 1);

        Action create = () => Quote.Create("Seneca", "Text", ownerId);

        create.Should().Throw<ArgumentException>().WithParameterName("ownerId");
    }

    // ---- Ownership and deletion ----

    [Theory]
    [InlineData("entra:tenant:alice", true)]
    [InlineData("entra:tenant:bob", false)]
    [InlineData("ENTRA:TENANT:ALICE", false)] // ids are compared exactly
    [InlineData(null, false)]
    public void IsOwnedBy_GivenCallerId_ReturnsTrueOnlyForExactOwner(string? callerId, bool expected)
    {
        Quote quote = Quote.Create("Seneca", "Text", "entra:tenant:alice").Quote!;

        bool owned = quote.IsOwnedBy(callerId);

        owned.Should().Be(expected);
    }

    [Fact]
    public void Delete_ActiveQuote_MarksDeletedAndKeepsText()
    {
        Quote quote = Quote.Create("Seneca", "Original", Owner).Quote!;

        quote.Delete();

        quote.IsDeleted.Should().BeTrue();
        quote.Text.Should().Be("Original");
    }

    [Theory]
    [InlineData(nameof(Quote.Author))]
    [InlineData(nameof(Quote.Text))]
    [InlineData(nameof(Quote.OwnerId))]
    public void Property_AfterCreate_HasNoSetter(string propertyName)
    {
        // The real guard is the compiler: `quote.Text = "..."` does not build. This keeps anyone
        // from quietly adding a setter back.
        bool canWrite = typeof(Quote).GetProperty(propertyName)!.CanWrite;

        canWrite.Should().BeFalse();
    }
}
