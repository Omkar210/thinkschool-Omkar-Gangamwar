using FluentAssertions;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using NSubstitute;
using QuotesApi.Auth;
using QuotesApi.Models;
using QuotesApi.Time;

namespace QuotesApi.Tests.Unit;

/// <summary>
/// TokenService is a singleton that lives as long as the app, so it reads its settings through
/// IOptionsMonitor: token lifetimes follow a configuration change, and the change is logged.
/// The signing key, issuer and audience deliberately do NOT follow it: the code that checks
/// incoming tokens is wired once at startup, so tokens signed with a new key would all be rejected.
/// </summary>
public class TokenServiceLiveSettingsTests
{
    private static readonly DateTimeOffset FixedNow = new(2026, 3, 1, 10, 0, 0, TimeSpan.Zero);
    private static readonly string StartupKey = Convert.ToBase64String(Enumerable.Repeat((byte)1, 32).ToArray());
    private static readonly string OtherKey = Convert.ToBase64String(Enumerable.Repeat((byte)2, 32).ToArray());

    private readonly User _user = new("alice@example.com", "hash");

    private static JwtOptions Options(int accessMinutes = 15, int refreshDays = 7, string? key = null) => new()
    {
        Issuer = "QuotesApi", Audience = "QuotesApi", SigningKey = key ?? StartupKey,
        AccessTokenMinutes = accessMinutes, RefreshTokenDays = refreshDays
    };

    private static IClock FixedClock()
    {
        IClock clock = Substitute.For<IClock>();
        clock.UtcNow.Returns(FixedNow);
        return clock;
    }

    [Fact]
    public void AccessTokenLifetimeChangedWhileRunning_AppliesToTheNextToken()
    {
        var monitor = new TestOptionsMonitor<JwtOptions>(Options(accessMinutes: 15));
        var service = new TokenService(monitor, FixedClock(), new ListLogger<TokenService>());
        service.CreateAccessToken(_user).ExpiresInSeconds.Should().Be(900);

        monitor.Change(Options(accessMinutes: 5));
        IssuedAccessToken next = service.CreateAccessToken(_user);

        next.ExpiresInSeconds.Should().Be(300);
        new JsonWebTokenHandler().ReadJsonWebToken(next.Token).ValidTo.Should().Be(FixedNow.UtcDateTime.AddMinutes(5));
    }

    [Fact]
    public void RefreshTokenLifetimeChangedWhileRunning_AppliesToTheNextToken()
    {
        var monitor = new TestOptionsMonitor<JwtOptions>(Options(refreshDays: 7));
        var service = new TokenService(monitor, FixedClock(), new ListLogger<TokenService>());

        monitor.Change(Options(refreshDays: 30));

        service.CreateRefreshToken().ExpiresAtUtc.Should().Be(FixedNow.UtcDateTime.AddDays(30));
    }

    [Fact]
    public async Task SigningKeyChangedWhileRunning_IsIgnored_TokensStillUseTheStartupKey()
    {
        var monitor = new TestOptionsMonitor<JwtOptions>(Options());
        var service = new TokenService(monitor, FixedClock(), new ListLogger<TokenService>());

        monitor.Change(Options(key: OtherKey));
        string token = service.CreateAccessToken(_user).Token;

        // Valid with the key the app started with, not with the one set afterwards.
        (await Validate(token, StartupKey)).IsValid.Should().BeTrue();
        (await Validate(token, OtherKey)).IsValid.Should().BeFalse();
    }

    [Fact]
    public void ALifetimeChange_IsLoggedWithTheOldAndNewValues_AndNeverTheKey()
    {
        var monitor = new TestOptionsMonitor<JwtOptions>(Options(accessMinutes: 15, refreshDays: 7));
        var logger = new ListLogger<TokenService>();
        _ = new TokenService(monitor, FixedClock(), logger);

        monitor.Change(Options(accessMinutes: 5, refreshDays: 30, key: OtherKey));

        string message = logger.Messages.Should().ContainSingle().Subject;
        message.Should().Contain("15").And.Contain("5").And.Contain("7").And.Contain("30");
        message.Should().NotContain(OtherKey).And.NotContain(StartupKey);
    }

    private static async Task<TokenValidationResult> Validate(string token, string base64Key) =>
        await new JsonWebTokenHandler().ValidateTokenAsync(token, new TokenValidationParameters
        {
            ValidIssuer = "QuotesApi",
            ValidAudience = "QuotesApi",
            IssuerSigningKey = new SymmetricSecurityKey(Convert.FromBase64String(base64Key)),
            ValidateLifetime = false
        });

    /// <summary>Collects the formatted log messages.</summary>
    private sealed class ListLogger<T> : ILogger<T>
    {
        public List<string> Messages { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter) => Messages.Add(formatter(state, exception));
    }
}
