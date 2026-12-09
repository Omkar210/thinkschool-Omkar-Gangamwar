using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using QuotesApi.Auth;
using QuotesApi.Contracts;
using QuotesApi.Domain;
using QuotesApi.Repositories;
using QuotesApi.Models;

namespace QuotesApi.Extensions;

public static class QuoteEndpointRouteBuilderExtensions
{
    public static IEndpointRouteBuilder MapQuoteEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/quotes");

        group.MapGet("/", async (
            IQuoteRepository repository,
            int page = 1,
            int size = 10,
            CancellationToken ct = default) =>
        {
            if (page < 1 || size < 1 || size > 100)
            {
                return Results.ValidationProblem(
                    new Dictionary<string, string[]>
                    {
                        ["page"] = page < 1
                            ? ["Page must be at least 1."]
                            : [],
                        ["size"] = size < 1 || size > 100
                            ? ["Size must be between 1 and 100."]
                            : []
                    });
            }

            var (items, totalCount) = await repository.GetQuotesAsync(page, size, ct);

            var response = new QuotePageResponse(
                Page: page,
                Size: size,
                TotalCount: totalCount,
                Items: items.Select(q => new QuoteResponse(q.Id, q.Author, q.Text)).ToList());

            return Results.Ok(response);
        });

        group.MapGet("/{id:int}", async (
            IQuoteRepository repository,
            int id,
            CancellationToken ct) =>
        {
            var quote = await repository.GetByIdAsync(id, ct);

            if (quote is null)
                return Results.NotFound();

            var response = new QuoteResponse(quote.Id, quote.Author, quote.Text);
            return Results.Ok(response);
        });

        group.MapPost("/", async (
            IQuoteRepository repository,
            CreateQuoteRequest request,
            ClaimsPrincipal user,
            CancellationToken ct) =>
        {
            // The owner comes from the validated token, never from the request body.
            string? ownerId = CallerIdentity.GetOwnerId(user);
            if (ownerId is null)
                return Results.Forbid(); // a token that names no user can't own anything

            // The entity checks its own rules; the endpoint only turns errors into HTTP.
            QuoteCreationResult result = Quote.Create(request.Author, request.Text, ownerId);

            if (!result.Succeeded)
            {
                var errors = new Dictionary<string, string[]>();
                foreach (DomainError error in result.Errors)
                    errors[error.Field] = [error.Message];

                return Results.ValidationProblem(errors);
            }

            var created = await repository.AddAsync(result.Quote!, ct);

            var response = new QuoteResponse(created.Id, created.Author, created.Text);
            return Results.Created($"/api/quotes/{created.Id}", response);
        })
        // Writes need the quotes.write scope (401 with no valid token, 403 without the scope).
        // Reads stay open.
        .RequireAuthorization(QuotePolicies.CanEditQuotes);

        group.MapDelete("/{id:int}", async (
            IQuoteRepository repository,
            IAuthorizationService authorization,
            ClaimsPrincipal user,
            int id,
            CancellationToken ct) =>
        {
            // Rule 1 (the scope) already ran before this code, from RequireAuthorization below.
            // Rule 2 needs the quote itself, so it can only run once the quote is loaded:
            // this is resource-based authorization.
            Quote? quote = await repository.GetForUpdateAsync(id, ct);
            if (quote is null)
                return Results.NotFound();

            AuthorizationResult ownership = await authorization.AuthorizeAsync(user, quote, QuotePolicies.CanDeleteOwnQuote);
            if (!ownership.Succeeded)
                return Results.Forbid();

            await repository.DeleteAsync(quote, ct);
            return Results.NoContent();
        })
        .RequireAuthorization(QuotePolicies.CanEditQuotes);

        return app;

    }
}