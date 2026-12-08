using Microsoft.AspNetCore.Mvc;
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
            CancellationToken ct) =>
        {
            // The entity checks its own rules; the endpoint only turns errors into HTTP.
            QuoteCreationResult result = Quote.Create(request.Author, request.Text);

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
        .RequireAuthorization(); // writes need a valid bearer token; reads stay open

        group.MapDelete("/{id:int}", async (
            IQuoteRepository repository,
            int id,
            CancellationToken ct) =>
        {
            var deleted = await repository.DeleteAsync(id, ct);

            if (!deleted)
                return Results.NotFound();

            return Results.NoContent();
        })
        .RequireAuthorization();

        return app;

    }
}