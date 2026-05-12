using LogInsight.Models.DTOs;

namespace LogInsight.Repositories;

public interface IMetricsRepository
{
    Task<IReadOnlyList<DailyMetricDto>> GetTotalAmountByDayAsync(
        DateOnly? date = null, string? estado = null, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<OrganizationMetricDto>> GetTopOrganizationsAsync(
        int top, DateOnly? date = null, string? estado = null, CancellationToken cancellationToken = default);
    Task<AverageMetricDto> GetAverageAmountAsync(
        DateOnly? date = null, string? estado = null, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<StatusMetricDto>> GetCountByStatusAsync(
        DateOnly? date = null, string? estado = null, CancellationToken cancellationToken = default);
}
