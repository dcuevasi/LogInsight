using LogInsight.Data;
using LogInsight.Models.DTOs;
using Microsoft.EntityFrameworkCore;

namespace LogInsight.Repositories;

public class MetricsRepository : IMetricsRepository
{
    private readonly AppDbContext _dbContext;

    public MetricsRepository(AppDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    private IQueryable<Models.Tender> ApplyFilters(IQueryable<Models.Tender> query, DateOnly? date, string? estado)
    {
        if (date.HasValue)
        {
            var start = date.Value.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
            var end = start.AddDays(1);
            query = query.Where(t => t.PublishedDate >= start && t.PublishedDate < end);
        }

        if (!string.IsNullOrWhiteSpace(estado))
        {
            query = query.Where(t => t.Status.ToUpper() == estado.Trim().ToUpper());
        }

        return query;
    }

    public async Task<IReadOnlyList<DailyMetricDto>> GetTotalAmountByDayAsync(
        DateOnly? date = null, string? estado = null, CancellationToken cancellationToken = default)
    {
        var query = ApplyFilters(_dbContext.Tenders.AsNoTracking(), date, estado);

        return await query
            .GroupBy(t => t.PublishedDate.Date)
            .Select(g => new DailyMetricDto
            {
                Date = g.Key,
                TotalAmount = g.Sum(x => x.Amount),
                Count = g.Count()
            })
            .OrderBy(x => x.Date)
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<OrganizationMetricDto>> GetTopOrganizationsAsync(
        int top, DateOnly? date = null, string? estado = null, CancellationToken cancellationToken = default)
    {
        var topValue = top <= 0 ? 10 : top;
        var query = ApplyFilters(_dbContext.Tenders.AsNoTracking(), date, estado);

        return await query
            .GroupBy(t => t.Organization)
            .Select(g => new OrganizationMetricDto
            {
                Organization = g.Key,
                TotalAmount = g.Sum(x => x.Amount),
                TenderCount = g.Count()
            })
            .OrderByDescending(x => x.TotalAmount)
            .ThenByDescending(x => x.TenderCount)
            .Take(topValue)
            .ToListAsync(cancellationToken);
    }

    public async Task<AverageMetricDto> GetAverageAmountAsync(
        DateOnly? date = null, string? estado = null, CancellationToken cancellationToken = default)
    {
        var query = ApplyFilters(_dbContext.Tenders.AsNoTracking(), date, estado);
        var totalCount = await query.CountAsync(cancellationToken);

        if (totalCount == 0)
        {
            return new AverageMetricDto
            {
                AverageAmount = 0,
                TotalCount = 0,
                MinAmount = 0,
                MaxAmount = 0
            };
        }

        var aggregate = await query
            .GroupBy(_ => 1)
            .Select(g => new
            {
                AverageAmount = g.Average(x => x.Amount),
                MinAmount = g.Min(x => x.Amount),
                MaxAmount = g.Max(x => x.Amount)
            })
            .FirstAsync(cancellationToken);

        return new AverageMetricDto
        {
            AverageAmount = aggregate.AverageAmount,
            TotalCount = totalCount,
            MinAmount = aggregate.MinAmount,
            MaxAmount = aggregate.MaxAmount
        };
    }

    public async Task<IReadOnlyList<StatusMetricDto>> GetCountByStatusAsync(
        DateOnly? date = null, string? estado = null, CancellationToken cancellationToken = default)
    {
        var query = ApplyFilters(_dbContext.Tenders.AsNoTracking(), date, estado);

        return await query
            .GroupBy(t => t.Status)
            .Select(g => new StatusMetricDto
            {
                Status = g.Key,
                Count = g.Count()
            })
            .OrderByDescending(x => x.Count)
            .ToListAsync(cancellationToken);
    }
}
