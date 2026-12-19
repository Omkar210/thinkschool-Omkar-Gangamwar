using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using QuotesApi.Auth;
using QuotesApi.Configuration;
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
            // IOptionsSnapshot: re-read for every request, so a changed MaxPageSize applies at once.
            IOptionsSnapshot<QuotesOptions> quotesOptions,
            int page = 1,
            int size = 10,
            CancellationToken ct = default) =>
        {
            Dictionary<string, string[]>? pagingErrors = PageQuery.Validate(page, size, quotesOptions.Value.MaxPageSize);
            if (pagingErrors is not null)
                return Results.ValidationProblem(pagingErrors);

            var (items, totalCount) = await repository.GetQuotesAsync(page, size, ct);

            var response = new QuotePageResponse(
                Page: page,
                Size: size,
                TotalCount: totalCount,
                Items: items.Select(q => new QuoteResponse(q.Id, q.Author, q.Text)).ToList());

            return Results.Ok(response);
        });

        // Several quotes by id in one request: GET /api/quotes/batch?ids=3&ids=1&ids=2
        // One SQL command for any number of ids (IQuoteRepository.GetByIdsAsync). The route is
        // "batch", which the "{id:int}" route below can never match, so the two do not clash.
        group.MapGet("/batch", async (
            IQuoteRepository repository,
            // The limit is the same MaxPageSize that caps GET /api/quotes, re-read per request.
            IOptionsSnapshot<QuotesOptions> quotesOptions,
            int[] ids,
            CancellationToken ct) =>
        {
            int maxIds = quotesOptions.Value.MaxPageSize;
            string? problem = null;
            if (ids.Length == 0)
                problem = "Give at least one id, for example ?ids=1&ids=2.";
            else if (ids.Length > maxIds)
                problem = $"Ask for at most {maxIds} ids at a time.";
            else if (ids.Any(id => id <= 0))
                problem = "Every id must be a positive number.";

            if (problem is not null)
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["ids"] = [problem] });

            // The same id twice is looked up once. The database returns rows in any order, so the
            // answer is put back in the order the caller asked for.
            List<int> wanted = ids.Distinct().ToList();
            IReadOnlyList<Quote> loaded = await repository.GetByIdsAsync(wanted, ct);
            Dictionary<int, Quote> byId = loaded.ToDictionary(quote => quote.Id);

            var items = new List<QuoteResponse>();
            var missing = new List<int>();
            foreach (int id in wanted)
            {
                if (byId.TryGetValue(id, out Quote? quote))
                    items.Add(new QuoteResponse(quote.Id, quote.Author, quote.Text));
                else
                    missing.Add(id); // unknown or soft-deleted
            }

            return Results.Ok(new QuoteBatchResponse(items, missing));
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