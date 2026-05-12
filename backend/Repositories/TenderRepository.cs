using LogInsight.Data;
using LogInsight.Models;
using LogInsight.Models.DTOs;
using Microsoft.EntityFrameworkCore;

namespace LogInsight.Repositories;

public class TenderRepository : ITenderRepository
{
    private readonly AppDbContext _dbContext;

    public TenderRepository(AppDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public async Task<IReadOnlyList<Tender>> GetAsync(
        string? organization,
        DateOnly? date,
        string? estado,
        CancellationToken cancellationToken = default)
    {
        var query = _dbContext.Tenders
            .AsNoTracking()
            .AsQueryable();

        if (!string.IsNullOrWhiteSpace(organization))
        {
            var orgFilter = organization.Trim();
            query = query.Where(t => t.Organization.Contains(orgFilter));
        }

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

        return await query
            .OrderByDescending(t =>
                t.Organization != "ORGANIZACION_DESCONOCIDA"
                && !string.IsNullOrWhiteSpace(t.Organization))
            .ThenByDescending(t => t.Amount > 0)
            .ThenByDescending(t => t.PublishedDate)
            .ThenByDescending(t => t.Id)
            .ToListAsync(cancellationToken);
    }

    public async Task<DataQualityDto> GetDataQualityAsync(DateOnly? date, string? estado, CancellationToken cancellationToken = default)
    {
        var query = _dbContext.Tenders.AsNoTracking().AsQueryable();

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

        var total = await query.CountAsync(cancellationToken);
        var knownOrgs = await query.CountAsync(t =>
            t.Organization != "ORGANIZACION_DESCONOCIDA"
            && !string.IsNullOrWhiteSpace(t.Organization), cancellationToken);
        var hasAmount = await query.CountAsync(t => t.Amount > 0, cancellationToken);

        return new DataQualityDto
        {
            Total = total,
            KnownOrganizations = knownOrgs,
            UnknownOrganizations = total - knownOrgs,
            KnownOrganizationPercentage = total > 0 ? Math.Round((decimal)knownOrgs / total * 100, 2) : 0,
            HasAmount = hasAmount,
            ZeroAmount = total - hasAmount,
            HasAmountPercentage = total > 0 ? Math.Round((decimal)hasAmount / total * 100, 2) : 0
        };
    }
}
