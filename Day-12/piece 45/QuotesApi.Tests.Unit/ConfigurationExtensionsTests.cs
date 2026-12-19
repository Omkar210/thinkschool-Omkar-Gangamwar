using FluentAssertions;
using Microsoft.Extensions.Configuration;
using QuotesApi.Configuration;

namespace QuotesApi.Tests.Unit;

/// <summary>Small helpers on IConfiguration (a C# 14 "extension" block).</summary>
public class ConfigurationExtensionsTests
{
    private static IConfiguration Config(params (string Key, string? Value)[] values) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(values.Select(v => new KeyValuePair<string, string?>(v.Key, v.Value)))
            .Build();

    [Fact]
    public void HasValue_ForASetting_IsTrue() =>
        Config(("A:B", "x")).HasValue("A:B").Should().BeTrue();

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void HasValue_ForMissingEmptyOrBlank_IsFalse(string? value) =>
        Config(("A:B", value)).HasValue("A:B").Should().BeFalse();

    [Fact]
    public void HasValue_ForAKeyThatDoesNotExist_IsFalse() =>
        Config().HasValue("Nope").Should().BeFalse();

    [Fact]
    public void FirstValue_ReturnsTheFirstKeyThatHasAValue()
    {
        IConfiguration config = Config(("First", ""), ("Second", "two"), ("Third", "three"));

        config.FirstValue("First", "Second", "Third").Should().Be("two");
    }

    [Fact]
    public void FirstValue_WithNoValueAnywhere_IsNull() =>
        Config().FirstValue("A", "B").Should().BeNull();
}
