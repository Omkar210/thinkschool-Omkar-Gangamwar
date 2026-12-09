using FluentAssertions;
using QuotesApi.Contracts;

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
        Dictionary<string, string[]>? errors = PageQuery.Validate(page, size);

        errors.Should().BeNull();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Validate_PageBelowOne_ReturnsPageErrorOnly(int page)
    {
        Dictionary<string, string[]>? errors = PageQuery.Validate(page, size: 10);

        errors!["page"].Should().Equal("Page must be at least 1.");
        errors["size"].Should().BeEmpty();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(101)]
    [InlineData(-5)]
    public void Validate_SizeOutsideOneToHundred_ReturnsSizeErrorOnly(int size)
    {
        Dictionary<string, string[]>? errors = PageQuery.Validate(page: 1, size);

        errors!["size"].Should().Equal("Size must be between 1 and 100.");
        errors["page"].Should().BeEmpty();
    }

    [Fact]
    public void Validate_BothInvalid_ReturnsBothErrors()
    {
        Dictionary<string, string[]>? errors = PageQuery.Validate(page: 0, size: 0);

        errors!["page"].Should().ContainSingle();
        errors["size"].Should().ContainSingle();
    }
}
