using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using QuotesApi.Auth;

namespace QuotesApi.Tests.Unit;

/// <summary>
/// Where a setting's value comes from, lowest to highest priority:
///   appsettings.json  &lt;  appsettings.{Environment}.json  &lt;  environment variables.
/// These tests use the same host builder the API uses, pointed at a temporary folder holding the
/// JSON files, so they check the real layering, not a copy of it.
/// (Python comparison: like a dict updated three times, where the last update wins.)
/// </summary>
public sealed class ConfigurationPrecedenceTests : IDisposable
{
    // "Jwt__Audience" in an environment variable is the key "Jwt:Audience" ("__" stands for ":").
    private const string EnvironmentVariableName = "Jwt__Audience";

    private readonly string _contentRoot = Directory.CreateTempSubdirectory("config-precedence-").FullName;
    private readonly string? _originalEnvironmentVariable = Environment.GetEnvironmentVariable(EnvironmentVariableName);

    public ConfigurationPrecedenceTests()
    {
        Environment.SetEnvironmentVariable(EnvironmentVariableName, null);
    }

    public void Dispose()
    {
        Environment.SetEnvironmentVariable(EnvironmentVariableName, _originalEnvironmentVariable);
        Directory.Delete(_contentRoot, recursive: true);
    }

    [Fact]
    public void OnlyAppsettingsJson_GivesTheDefaultValue()
    {
        WriteJson("appsettings.json", "from-appsettings");

        BuildHost("Staging").Services.GetRequiredService<IOptions<JwtOptions>>().Value.Audience
            .Should().Be("from-appsettings");
    }

    [Fact]
    public void EnvironmentFile_OverridesAppsettingsJson()
    {
        WriteJson("appsettings.json", "from-appsettings");
        WriteJson("appsettings.Staging.json", "from-staging-file");

        BuildHost("Staging").Services.GetRequiredService<IOptions<JwtOptions>>().Value.Audience
            .Should().Be("from-staging-file");
    }

    [Fact]
    public void EnvironmentVariable_OverridesBothFiles()
    {
        WriteJson("appsettings.json", "from-appsettings");
        WriteJson("appsettings.Staging.json", "from-staging-file");
        Environment.SetEnvironmentVariable(EnvironmentVariableName, "from-environment-variable");

        BuildHost("Staging").Services.GetRequiredService<IOptions<JwtOptions>>().Value.Audience
            .Should().Be("from-environment-variable");
    }

    [Fact]
    public void AnotherEnvironmentsFile_IsIgnored()
    {
        WriteJson("appsettings.json", "from-appsettings");
        WriteJson("appsettings.Development.json", "from-development-file");

        // The host runs as Staging, so the Development file must not be read.
        BuildHost("Staging").Services.GetRequiredService<IOptions<JwtOptions>>().Value.Audience
            .Should().Be("from-appsettings");
    }

    private void WriteJson(string fileName, string audience) =>
        File.WriteAllText(Path.Combine(_contentRoot, fileName), $$"""{ "Jwt": { "Audience": "{{audience}}" } }""");

    private IHost BuildHost(string environmentName)
    {
        HostApplicationBuilder builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
        {
            ContentRootPath = _contentRoot,
            EnvironmentName = environmentName,
        });

        // The binding the API uses (see AuthServiceExtensions): section "Jwt" -> JwtOptions.
        builder.Services.AddOptions<JwtOptions>().BindConfiguration(JwtOptions.SectionName);
        return builder.Build();
    }
}
