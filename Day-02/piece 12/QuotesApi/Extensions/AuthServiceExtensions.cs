using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using QuotesApi.Auth;
using QuotesApi.Data;
using QuotesApi.Models;

namespace QuotesApi.Extensions;

public static class AuthServiceExtensions
{
    public static IServiceCollection AddJwtAuthentication(this IServiceCollection services)
    {
        // IOptions<JwtOptions>, filled from the "Jwt" section and checked when the app starts.
        // A missing or short key stops startup with a clear message, instead of failing on the
        // first login.
        services.AddOptions<JwtOptions>()
            .BindConfiguration(JwtOptions.SectionName)
            .Validate(o => !string.IsNullOrWhiteSpace(o.Issuer), "Jwt:Issuer is required.")
            .Validate(o => !string.IsNullOrWhiteSpace(o.Audience), "Jwt:Audience is required.")
            .Validate(
                o => o.GetSigningKeyBytes().Length >= JwtOptions.MinimumKeyBytes,
                "Jwt:SigningKey must be base64 of at least 32 random bytes (256 bits). " +
                "Set it with 'dotnet user-secrets set Jwt:SigningKey <key>' or the Jwt__SigningKey environment variable.")
            .Validate(o => o.AccessTokenMinutes > 0 && o.RefreshTokenDays > 0, "Jwt token lifetimes must be positive.")
            .ValidateOnStart();

        // Reads "Authorization: Bearer <token>" on every request and checks the token.
        services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer();

        // Configure the bearer handler from JwtOptions (not from IConfiguration directly), so
        // there is one source of truth for issuer, audience and key.
        services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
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

        services.AddAuthorization();

        services.AddSingleton<TokenService>();
        services.AddScoped<LoginService>();

        return services;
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

        string? email = app.Configuration["DevUser:Email"];
        string? password = app.Configuration["DevUser:Password"];
        if (string.IsNullOrWhiteSpace(email) || string.IsNullOrEmpty(password))
            return;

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
