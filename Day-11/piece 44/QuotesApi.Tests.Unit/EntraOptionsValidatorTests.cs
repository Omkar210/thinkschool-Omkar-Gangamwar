using FluentAssertions;
using Microsoft.Extensions.Options;
using QuotesApi.Auth;

namespace QuotesApi.Tests.Unit;

/// <summary>Every rule of the "Entra" settings check that runs at startup.</summary>
public class EntraOptionsValidatorTests
{
    private const string TenantId = "11111111-2222-3333-4444-555555555555";
    private const string ClientId = "aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee";

    [Fact]
    public void Validate_AllSettingsValid_Succeeds()
    {
        var options = new EntraOptions { TenantId = TenantId, ClientId = ClientId, AppIdUri = "api://" + ClientId };
        var validator = new EntraOptionsValidator();

        ValidateOptionsResult result = validator.Validate(name: null, options);

        result.Succeeded.Should().BeTrue();
    }

    [Theory]
    [InlineData("")]
    [InlineData("common")]    // the multi-tenant alias: this API is single tenant on purpose
    [InlineData("11111111")]  // a truncated copy-paste
    public void Validate_TenantIdNotAGuid_FailsWithTenantMessage(string tenantId)
    {
        var options = new EntraOptions { TenantId = tenantId, ClientId = ClientId, AppIdUri = "api://" + ClientId };
        var validator = new EntraOptionsValidator();

        ValidateOptionsResult result = validator.Validate(name: null, options);

        result.Failures.Should().ContainSingle().Which.Should().StartWith("Entra:TenantId must be");
    }

    [Theory]
    [InlineData("")]
    [InlineData("QuotesApi")] // the app's display name instead of its id
    public void Validate_ClientIdNotAGuid_FailsWithClientMessage(string clientId)
    {
        var options = new EntraOptions { TenantId = TenantId, ClientId = clientId, AppIdUri = "api://" + ClientId };
        var validator = new EntraOptionsValidator();

        ValidateOptionsResult result = validator.Validate(name: null, options);

        result.Failures.Should().ContainSingle().Which.Should().StartWith("Entra:ClientId must be");
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    public void Validate_BlankAppIdUri_FailsWithAppIdUriMessage(string appIdUri)
    {
        var options = new EntraOptions { TenantId = TenantId, ClientId = ClientId, AppIdUri = appIdUri };
        var validator = new EntraOptionsValidator();

        ValidateOptionsResult result = validator.Validate(name: null, options);

        result.Failures.Should().ContainSingle().Which.Should().StartWith("Entra:AppIdUri is required");
    }

    [Fact]
    public void Validate_NothingConfigured_ReportsAllThreeProblems()
    {
        var options = new EntraOptions();
        var validator = new EntraOptionsValidator();

        ValidateOptionsResult result = validator.Validate(name: null, options);

        result.Failures.Should().HaveCount(3);
    }
}
