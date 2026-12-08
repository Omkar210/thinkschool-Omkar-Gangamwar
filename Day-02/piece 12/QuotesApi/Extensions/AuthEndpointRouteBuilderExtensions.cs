using QuotesApi.Auth;
using QuotesApi.Contracts;

namespace QuotesApi.Extensions;

public static class AuthEndpointRouteBuilderExtensions
{
    public static IEndpointRouteBuilder MapAuthEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/auth");

        group.MapPost("/login", async (
            LoginRequest request,
            LoginService loginService,
            CancellationToken ct) =>
        {
            var errors = new Dictionary<string, string[]>();
            if (string.IsNullOrWhiteSpace(request.Email))
                errors["email"] = ["Email is required."];
            if (string.IsNullOrEmpty(request.Password))
                errors["password"] = ["Password is required."];
            if (errors.Count > 0)
                return Results.ValidationProblem(errors);

            LoginResponse? response = await loginService.LoginAsync(request.Email!, request.Password!, ct);

            // Same answer for an unknown email and a wrong password, so the response does not
            // reveal which emails have accounts.
            if (response is null)
            {
                return Results.Problem(
                    statusCode: StatusCodes.Status401Unauthorized,
                    title: "Invalid email or password.");
            }

            return Results.Ok(response);
        })
        .AllowAnonymous();

        return app;
    }
}
