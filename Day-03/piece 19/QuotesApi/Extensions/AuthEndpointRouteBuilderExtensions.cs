using QuotesApi.Auth;
using QuotesApi.Contracts;

namespace QuotesApi.Extensions;

public static class AuthEndpointRouteBuilderExtensions
{
    public static IEndpointRouteBuilder MapAuthEndpoints(this IEndpointRouteBuilder app)
    {
        // All three are anonymous: login has no token yet, and refresh/logout must work after the
        // access token has expired. The refresh token in the body is the proof.
        var group = app.MapGroup("/api/auth").AllowAnonymous();

        group.MapPost("/login", async (
            LoginRequest request,
            AuthService auth,
            CancellationToken ct) =>
        {
            var errors = new Dictionary<string, string[]>();
            if (string.IsNullOrWhiteSpace(request.Email))
                errors["email"] = ["Email is required."];
            if (string.IsNullOrEmpty(request.Password))
                errors["password"] = ["Password is required."];
            if (errors.Count > 0)
                return Results.ValidationProblem(errors);

            LoginResponse? response = await auth.LoginAsync(request.Email!, request.Password!, ct);

            // Same answer for an unknown email and a wrong password, so the response does not
            // reveal which emails have accounts.
            if (response is null)
            {
                return Results.Problem(
                    statusCode: StatusCodes.Status401Unauthorized,
                    title: "Invalid email or password.");
            }

            return Results.Ok(response);
        });

        group.MapPost("/refresh", async (
            RefreshRequest request,
            AuthService auth,
            CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(request.RefreshToken))
                return RefreshTokenRequired();

            LoginResponse? response = await auth.RefreshAsync(request.RefreshToken, ct);

            // One answer for unknown, expired, revoked and reused tokens: the client's only
            // correct reaction to any of them is to log in again.
            if (response is null)
            {
                return Results.Problem(
                    statusCode: StatusCodes.Status401Unauthorized,
                    title: "Invalid refresh token.",
                    detail: "Log in again to get a new token pair.");
            }

            return Results.Ok(response);
        });

        group.MapPost("/logout", async (
            RefreshRequest request,
            AuthService auth,
            CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(request.RefreshToken))
                return RefreshTokenRequired();

            await auth.LogoutAsync(request.RefreshToken, ct);

            // 204 even for an unknown token: logging out twice is not an error, and the answer
            // should not reveal whether a token exists.
            return Results.NoContent();
        });

        return app;
    }

    private static IResult RefreshTokenRequired()
    {
        return Results.ValidationProblem(new Dictionary<string, string[]>
        {
            ["refresh_token"] = ["Refresh token is required."]
        });
    }
}
