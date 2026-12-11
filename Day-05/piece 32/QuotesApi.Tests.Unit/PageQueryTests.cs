using FluentAssertions;
using QuotesApi.Contracts;
using QuotesApi.Configuration;

namespace QuotesApi.Tests.Unit;

/// <summary>The paging rules for GET /api/quotes: every branch and both edges of each range.</summary>
public class PageQueryTests
{
    [Theory]
    [InlineData(1, 1)]     // smallest valid page and size
    [InlineData(1, 100)]   // largest valid size
    [InlineData(500, 10)]  // no upper limit on page
    public void Validate_PageAndSizeInRange_ReturnsNull(int page, int size)
    {
        Dictionary<string, string[]>? errors = PageQuery.Validate(page, size, QuotesOptions.DefaultMaxPageSize);

        errors.Should().BeNull();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Validate_PageBelowOne_ReturnsPageErrorOnly(int page)
    {
        Dictionary<string, string[]>? errors = PageQuery.Validate(page, size: 10, maxSize: QuotesOptions.DefaultMaxPageSize);

        errors!["page"].Should().Equal("Page must be at least 1.");
        errors["size"].Should().BeEmpty();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(101)]
    [InlineData(-5)]
    public void Validate_SizeOutsideOneToHundred_ReturnsSizeErrorOnly(int size)
    {
        Dictionary<string, string[]>? errors = PageQuery.Validate(page: 1, size, maxSize: QuotesOptions.DefaultMaxPageSize);

        errors!["size"].Should().Equal("Size must be between 1 and 100.");
        errors["page"].Should().BeEmpty();
    }

    [Fact]
    public void Validate_BothInvalid_ReturnsBothErrors()
    {
        Dictionary<string, string[]>? errors = PageQuery.Validate(page: 0, size: 0, maxSize: QuotesOptions.DefaultMaxPageSize);

        errors!["page"].Should().ContainSingle();
        errors["size"].Should().ContainSingle();
    }

    [Theory]
    [InlineData(250, 250, true)]   // exactly the configured limit is allowed
    [InlineData(250, 251, false)]  // one above it is not
    [InlineData(5, 6, false)]      // a smaller limit than the default is honoured too
    [InlineData(5, 5, true)]
    public void Validate_UsesTheConfiguredMaximumSize(int maxSize, int size, bool shouldBeValid)
    {
        Dictionary<string, string[]>? errors = PageQuery.Validate(page: 1, size, maxSize);

        (errors is null).Should().Be(shouldBeValid);
    }

    [Fact]
    public void Validate_SizeTooLarge_NamesTheConfiguredMaximumInTheMessage()
    {
        Dictionary<string, string[]>? errors = PageQuery.Validate(page: 1, size: 300, maxSize: 250);

        errors!["size"].Should().Equal("Size must be between 1 and 250.");
    }
}
