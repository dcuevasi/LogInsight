using LogInsight.Models.DTOs;
using LogInsight.Repositories;
using Microsoft.AspNetCore.Mvc;

namespace LogInsight.Controllers;

[ApiController]
[Route("tenders")]
public class TendersController : ControllerBase
{
    private readonly ITenderRepository _tenderRepository;

    public TendersController(ITenderRepository tenderRepository)
    {
        _tenderRepository = tenderRepository;
    }

    /// <summary>
    /// Obtiene licitaciones almacenadas en la base de datos.
    /// Filtros opcionales:
    /// - organization: filtra por nombre de organismo (contiene)
    /// - date: filtra por fecha de publicacion exacta en formato yyyy-MM-dd
    /// - estado: filtra por estado (ej. publicada, adjudicada). Vacio = todos.
    /// </summary>
    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<TenderDto>>> Get(
        [FromQuery] string? organization,
        [FromQuery] DateOnly? date,
        [FromQuery] string? estado,
        CancellationToken cancellationToken)
    {
        var tenders = await _tenderRepository.GetAsync(organization, date, estado, cancellationToken);

        var result = tenders.Select(t => new TenderDto
        {
            Id = t.Id,
            Title = t.Title,
            Organization = t.Organization,
            Amount = t.Amount,
            Status = t.Status,
            PublishedDate = t.PublishedDate,
            CreatedAt = t.CreatedAt
        }).ToList();

        return Ok(result);
    }

    [HttpGet("data-quality")]
    public async Task<ActionResult<DataQualityDto>> GetDataQuality(
        [FromQuery] DateOnly? date,
        [FromQuery] string? estado,
        CancellationToken cancellationToken)
    {
        var quality = await _tenderRepository.GetDataQualityAsync(date, estado, cancellationToken);
        return Ok(quality);
    }
}
