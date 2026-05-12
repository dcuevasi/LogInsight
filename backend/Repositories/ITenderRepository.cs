using LogInsight.Models;
using LogInsight.Models.DTOs;

namespace LogInsight.Repositories;

public interface ITenderRepository
{
    Task<IReadOnlyList<Tender>> GetAsync(
        string? organization,
        DateOnly? date,
        string? estado,
        CancellationToken cancellationToken = default);

    Task<DataQualityDto> GetDataQualityAsync(DateOnly? date, string? estado, CancellationToken cancellationToken = default);
}
