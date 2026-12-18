using FluentAssertions;
using QuotesApi.Configuration;

namespace QuotesApi.Tests.Unit;

/// <summary>The rules for the "Quotes" settings, checked when the app starts.</summary>
public class QuotesOptionsValidatorTests
{
    private readonly QuotesOptionsValidator _validator = new();

    [Fact]
    public void Defaults_AreValid()
    {
        _validator.Validate(null, new QuotesOptions()).Succeeded.Should().BeTrue();
    }

    [Theory]
    [InlineData(1)]
    [InlineData(100)]
    [InlineData(QuotesOptions.HighestAllowedMaxPageSize)]
    public void MaxPageSizeInsideTheAllowedRange_IsValid(int maxPageSize)
    {
        var options = new QuotesOptions { MaxPageSize = maxPageSize };

        _validator.Validate(null, options).Succeeded.Should().BeTrue();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    [InlineData(QuotesOptions.HighestAllowedMaxPageSize + 1)]
    public void MaxPageSizeOutsideTheAllowedRange_FailsWithAMessageNamingTheSetting(int maxPageSize)
    {
        var options = new QuotesOptions { MaxPageSize = maxPageSize };

        var result = _validator.Validate(null, options);

        result.Failed.Should().BeTrue();
        result.Failures.Should().ContainSingle().Which.Should().Contain("Quotes:MaxPageSize");
    }
}
