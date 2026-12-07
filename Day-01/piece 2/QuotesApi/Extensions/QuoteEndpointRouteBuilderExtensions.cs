using Microsoft.AspNetCore.Mvc;
using QuotesApi.Contracts;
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
            var errors = new Dictionary<string, string[]>();

            if(string.IsNullOrWhiteSpace(request.Author))
                errors["author"] = ["Author is required."];
            else if(request.Author.Length > 100)
                errors["author"] = ["Author must not exceed 100 characters."];

            if(string.IsNullOrWhiteSpace(request.Text))
                errors["text"] = ["Quote text is required."];
            else if(request.Text.Length > 2000)
                errors["text"] = ["Quote text must not exceed 2000 characters."];

            if (errors.Count > 0)
                return Results.ValidationProblem(errors);

            var quote = new Quote
            {
                Author = request.Author!.Trim(),
                Text = request.Text!.Trim()
            };

            var created = await repository.AddAsync(quote, ct);

            var response = new QuoteResponse(created.Id, created.Author, created.Text);
            return Results.Created($"/api/quotes/{created.Id}", response);
        });

        group.MapDelete("/{id:int}", async (
            IQuoteRepository repository,
            int id,
            CancellationToken ct) =>
        {
            var deleted = await repository.DeleteAsync(id, ct);

            if (!deleted)
                return Results.NotFound();

            return Results.NoContent();
        });

        return app;

    }
}