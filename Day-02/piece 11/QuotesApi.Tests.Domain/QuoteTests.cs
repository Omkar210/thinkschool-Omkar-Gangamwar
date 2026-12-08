using FluentAssertions;
using QuotesApi.Models;

namespace QuotesApi.Tests.Domain;

public class QuoteTests
{
    [Fact]
    public void Create_ValidInput_ReturnsTrimmedQuote()
    {
        QuoteCreationResult result = Quote.Create("  Seneca  ", "  Luck is preparation.  ");

        result.Succeeded.Should().BeTrue();
        result.Quote!.Author.Should().Be("Seneca");
        result.Quote.Text.Should().Be("Luck is preparation.");
    }

    [Fact]
    public void Create_EmptyAuthorAndText_ReturnsBothErrors()
    {
        QuoteCreationResult result = Quote.Create("   ", null);

        result.Quote.Should().BeNull();
        result.Errors.Select(e => e.Field).Should().BeEquivalentTo("author", "text");
    }

    [Fact]
    public void Create_AuthorAtLimit_Succeeds_OneOverFails()
    {
        Quote.Create(new string('a', Quote.AuthorMaxLength), "Text").Succeeded.Should().BeTrue();

        Quote.Create(new string('a', Quote.AuthorMaxLength + 1), "Text")
            .Errors.Should().ContainSingle(e => e.Field == "author");
    }

    [Fact]
    public void Create_TextAtLimit_Succeeds_OneOverFails()
    {
        Quote.Create("Seneca", new string('t', Quote.TextMaxLength)).Succeeded.Should().BeTrue();

        Quote.Create("Seneca", new string('t', Quote.TextMaxLength + 1))
            .Errors.Should().ContainSingle(e => e.Field == "text");
    }

    [Fact]
    public void Delete_MarksDeleted_AndKeepsText()
    {
        Quote quote = Quote.Create("Seneca", "Original").Quote!;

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
}
