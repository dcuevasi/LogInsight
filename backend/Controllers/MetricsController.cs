using LogInsight.Models.DTOs;
using LogInsight.Repositories;
using Microsoft.AspNetCore.Mvc;

namespace LogInsight.Controllers;

[ApiController]
[Route("metrics")]
public class MetricsController : ControllerBase
{
    private readonly IMetricsRepository _metricsRepository;

    public MetricsController(IMetricsRepository metricsRepository)
    {
        _metricsRepository = metricsRepository;
    }

    [HttpGet("total-amount-by-day")]
    public async Task<ActionResult<IReadOnlyList<DailyMetricDto>>> GetTotalAmountByDay(
        [FromQuery] DateOnly? date = null,
        [FromQuery] string? estado = null,
        CancellationToken cancellationToken = default)
    {
        var result = await _metricsRepository.GetTotalAmountByDayAsync(date, estado, cancellationToken);
        return Ok(result);
    }

    [HttpGet("top-organizations")]
    public async Task<ActionResult<IReadOnlyList<OrganizationMetricDto>>> GetTopOrganizations(
        [FromQuery] int top = 10,
        [FromQuery] DateOnly? date = null,
        [FromQuery] string? estado = null,
        CancellationToken cancellationToken = default)
    {
        var result = await _metricsRepository.GetTopOrganizationsAsync(top, date, estado, cancellationToken);
        return Ok(result);
    }

    [HttpGet("average-amount")]
    public async Task<ActionResult<AverageMetricDto>> GetAverageAmount(
        [FromQuery] DateOnly? date = null,
        [FromQuery] string? estado = null,
        CancellationToken cancellationToken = default)
    {
        var result = await _metricsRepository.GetAverageAmountAsync(date, estado, cancellationToken);
        return Ok(result);
    }

    [HttpGet("count-by-status")]
    public async Task<ActionResult<IReadOnlyList<StatusMetricDto>>> GetCountByStatus(
        [FromQuery] DateOnly? date = null,
        [FromQuery] string? estado = null,
        CancellationToken cancellationToken = default)
    {
        var result = await _metricsRepository.GetCountByStatusAsync(date, estado, cancellationToken);
        return Ok(result);
    }
}
