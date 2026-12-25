using QuotesApi.Configuration;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using QuotesApi.Auth;
using QuotesApi.Data;
using QuotesApi.Models;
using QuotesApi.Resilience;

namespace QuotesApi.Extensions;

public static class AuthServiceExtensions
{
    /// <summary>Our own HS256 tokens from /api/auth/login (internal callers).</summary>
    public const string LocalScheme = JwtBearerDefaults.AuthenticationScheme; // "Bearer"

    /// <summary>RS256 tokens issued by Entra ID (SPA users).</summary>
    public const string EntraScheme = "Entra";

    /// <summary>The default scheme: looks at the token and forwards to one of the two above.</summary>
    public const string BearerSelectorScheme = "BearerSelector";

    public static IServiceCollection AddJwtAuthentication(this IServiceCollection services)
    {
        // IOptions<JwtOptions> and IOptions<EntraOptions>, filled from configuration and checked
        // when the app starts. The rules live in JwtOptionsValidator / EntraOptionsValidator
        // (IValidateOptions<T>, found in DI by the options system), so they can be unit-tested.
        services.AddSingleton<IValidateOptions<JwtOptions>, JwtOptionsValidator>();
        services.AddOptions<JwtOptions>()
            .BindConfiguration(JwtOptions.SectionName)
            .ValidateOnStart();

        services.AddSingleton<IValidateOptions<EntraOptions>, EntraOptionsValidator>();
        services.AddOptions<EntraOptions>()
            .BindConfiguration(EntraOptions.SectionName)
            .ValidateOnStart();

        // Three schemes. Every request authenticates with the default, BearerSelector, which
        // doesn't validate anything itself: it reads the token's "iss" claim and forwards the
        // request to the scheme that knows how to check that issuer's tokens.
        services.AddAuthentication(BearerSelectorScheme)
            .AddPolicyScheme(BearerSelectorScheme, "Own JWT or Entra ID", options =>
            {
                options.ForwardDefaultSelector = SelectBearerScheme;
            })
            .AddJwtBearer(LocalScheme)
            .AddJwtBearer(EntraScheme);

        // Entra: signing keys come from Entra's published metadata (downloaded from
        // {Authority}/.well-known/openid-configuration and cached), so there is no key to store.
        // That download is the API's only outbound HTTP call, so it goes through a client with
        // retries, a circuit breaker and timeouts (see EntraMetadataHttpClient).
        services.AddEntraMetadataHttpClient();
        services.AddOptions<JwtBearerOptions>(EntraScheme)
            .Configure<IOptions<EntraOptions>, IHttpClientFactory>((bearer, entraOptions, httpClientFactory) =>
            {
                EntraOptions entra = entraOptions.Value;

                bearer.Authority = entra.Authority;
                // Without this line the handler would build its own plain HttpClient and the
                // resilience pipeline would never run.
                bearer.Backchannel = httpClientFactory.CreateClient(EntraMetadataHttpClient.Name);
                bearer.MapInboundClaims = false;

                bearer.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidateIssuer = true,
                    ValidIssuers = entra.ValidIssuers,
                    ValidateAudience = true,
                    ValidAudiences = entra.ValidAudiences,
                    ValidateIssuerSigningKey = true,
                    // Entra signs with RSA. Only RS256 is accepted, so a token can't steer
                    // this scheme to a symmetric (HMAC) algorithm.
                    ValidAlgorithms = [SecurityAlgorithms.RsaSha256],
                    ValidateLifetime = true,
                    ClockSkew = TimeSpan.FromSeconds(30)
                };
            });

        // Own tokens: configure the bearer handler from JwtOptions (not from IConfiguration
        // directly), so there is one source of truth for issuer, audience and key.
        services.AddOptions<JwtBearerOptions>(LocalScheme)
            .Configure<IOptions<JwtOptions>>((bearer, jwtOptions) =>
            {
                JwtOptions jwt = jwtOptions.Value;

                // Keep claim names as they are in the token ("sub", "email") instead of
                // renaming them to long XML-style URIs.
                bearer.MapInboundClaims = false;

                bearer.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidateIssuer = true,
                    ValidIssuer = jwt.Issuer,
                    ValidateAudience = true,
                    ValidAudience = jwt.Audience,
                    ValidateIssuerSigningKey = true,
                    IssuerSigningKey = new SymmetricSecurityKey(jwt.GetSigningKeyBytes()),
                    // Only HS256: a token claiming any other algorithm (including "none") fails.
                    ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
                    ValidateLifetime = true,
                    // The default allows 5 minutes past expiry; 30 seconds covers small clock drift.
                    ClockSkew = TimeSpan.FromSeconds(30)
                };
            });

        services.AddSingleton<TokenService>();
        services.AddScoped<AuthService>();

        return services;
    }

    /// <summary>
    /// Picks the scheme for one request. The decision itself is in BearerSchemeSelector (pure,
    /// unit-tested); this only feeds it the request's header and the Entra settings.
    /// </summary>
    private static string SelectBearerScheme(HttpContext context)
    {
        EntraOptions entra = context.RequestServices.GetRequiredService<IOptions<EntraOptions>>().Value;
        return BearerSchemeSelector.Select(context.Request.Headers.Authorization, entra, LocalScheme, EntraScheme);
    }

    /// <summary>
    /// Development only: creates one user from configuration (DevUser:Email and DevUser:Password,
    /// set with user-secrets) so you can log in locally. There is no sign-up endpoint yet.
    /// Does nothing if the settings are missing or the user already exists.
    /// </summary>
    public static async Task SeedDevelopmentUserAsync(this WebApplication app, CancellationToken cancellationToken)
    {
        if (!app.Environment.IsDevelopment())
            return;

        DevUserOptions devUser = app.Services.GetRequiredService<IOptions<DevUserOptions>>().Value;
        if (!devUser.IsConfigured)
            return;

        string email = devUser.Email;
        string password = devUser.Password;

        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<QuotesDbContext>();

        string normalizedEmail = User.NormalizeEmail(email);
        if (await db.Users.AnyAsync(u => u.Email == normalizedEmail, cancellationToken))
            return;

        db.Users.Add(new User(email, BCrypt.Net.BCrypt.HashPassword(password)));
        await db.SaveChangesAsync(cancellationToken);

        app.Logger.LogInformation("Created the development user from DevUser settings");
    }
}
