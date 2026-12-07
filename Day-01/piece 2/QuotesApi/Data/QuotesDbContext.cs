using QuotesApi.Models;
using Microsoft.EntityFrameworkCore;

namespace QuotesApi.Data;

public class QuotesDbContext(
    DbContextOptions<QuotesDbContext> options)
    : DbContext(options)
{
    public DbSet<Quote> Quotes => Set<Quote>();
}
