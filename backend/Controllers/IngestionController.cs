using LogInsight.Services;
using Microsoft.AspNetCore.Mvc;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace LogInsight.Controllers;

[ApiController]
[Route("ingest")]
public class IngestionController : ControllerBase
{
    private readonly ITenderIngestionService _tenderIngestionService;
    private readonly ITenderCsvService _tenderCsvService;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ExportJobStore _exportJobStore;
    private readonly ILogger<IngestionController> _logger;

    public IngestionController(
        ITenderIngestionService tenderIngestionService,
        ITenderCsvService tenderCsvService,
        IServiceScopeFactory scopeFactory,
        ExportJobStore exportJobStore,
        ILogger<IngestionController> logger)
    {
        _tenderIngestionService = tenderIngestionService;
        _tenderCsvService = tenderCsvService;
        _scopeFactory = scopeFactory;
        _exportJobStore = exportJobStore;
        _logger = logger;
    }

    /// <summary>
    /// Ejecuta una ingesta manual desde Mercado Publico hacia PostgreSQL.
    /// Este endpoint no requiere body y no publica datos externos.
    ///
    /// Query params opcionales:
    /// - fecha: formato ddMMyyyy (ej. 01042026)
    /// - estado: ej. publicada
    /// </summary>
    [HttpPost]
    public async Task<IActionResult> Run(
        [FromQuery] string? fecha,
        [FromQuery] string? estado,
        CancellationToken cancellationToken)
    {
        if (!IsValidFecha(fecha))
        {
            return BadRequest(new
            {
                message = "Parametro 'fecha' invalido. Usa formato ddMMyyyy, por ejemplo 02042026."
            });
        }

        try
        {
            var options = new MercadoPublicoQueryOptions(fecha, estado);
            var result = await _tenderIngestionService.IngestAsync(options, cancellationToken);

            return Ok(new
            {
                message = "Ingesta ejecutada correctamente.",
                fecha,
                estado,
                fetched = result.Fetched,
                inserted = result.Inserted,
                skippedDuplicates = result.SkippedDuplicates,
                skippedInvalid = result.SkippedInvalid,
                organizationEvaluated = result.OrganizationEvaluated,
                unknownOrganizations = result.UnknownOrganizations,
                unknownOrganizationPercentage = result.UnknownOrganizationPercentage
            });
        }
        catch (HttpRequestException ex)
        {
            _logger.LogWarning(ex, "Fallo HTTP al consultar MercadoPublico. fecha={Fecha}, estado={Estado}", fecha, estado);
            return StatusCode(StatusCodes.Status502BadGateway, new
            {
                message = "No fue posible consultar MercadoPublico en este momento.",
                detail = ex.Message
            });
        }
        catch (JsonException ex)
        {
            _logger.LogWarning(ex, "Respuesta invalida de MercadoPublico. fecha={Fecha}, estado={Estado}", fecha, estado);
            return StatusCode(StatusCodes.Status502BadGateway, new
            {
                message = "MercadoPublico devolvio una respuesta no valida.",
                detail = ex.Message
            });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error inesperado en ingesta. fecha={Fecha}, estado={Estado}", fecha, estado);
            return StatusCode(StatusCodes.Status500InternalServerError, new
            {
                message = "Ocurrio un error inesperado durante la ingesta."
            });
        }
    }

    /// <summary>
    /// Genera un CSV diario con el mismo filtro de fecha/estado usado por la ingesta.
    /// </summary>
    [HttpPost("export-csv")]
    public IActionResult ExportCsv(
        [FromQuery] string? fecha,
        [FromQuery] string? estado)
    {
        if (!IsValidFecha(fecha))
        {
            return BadRequest(new
            {
                message = "Parametro 'fecha' invalido. Usa formato ddMMyyyy, por ejemplo 02042026."
            });
        }

        var job = _exportJobStore.Create(fecha, estado);

        _ = Task.Run(async () =>
        {
            try
            {
                var progress = new Progress<ExportProgress>(p =>
                {
                    var j = _exportJobStore.Get(job.JobId);
                    if (j is null) return;

                    if (p.Fetched > 0 && p.Candidates == 0)
                    {
                        j.Phase = "fetching";
                        j.Fetched = p.Fetched;
                    }
                    else if (p.Candidates > 0)
                    {
                        j.Phase = "enriching";
                        j.Fetched = p.Fetched;
                        j.Candidates = p.Candidates;
                        j.Enriched = p.Enriched;
                    }
                });

                using var scope = _scopeFactory.CreateScope();
                var csvService = scope.ServiceProvider.GetRequiredService<ITenderCsvService>();
                var queryOptions = new MercadoPublicoQueryOptions(fecha, estado);

                var result = await csvService.GenerateDailyCsvAsync(queryOptions, progress, default);

                var tempPath = Path.Combine(Path.GetTempPath(), $"loginsight-{job.JobId}.csv");
                await System.IO.File.WriteAllBytesAsync(tempPath, result.Content);

                job.Phase = "done";
                job.Status = "done";
                job.FileName = result.FileName;
                job.FilePath = tempPath;
                job.Fetched = result.RowCount;
            }
            catch (Exception ex)
            {
                var j = _exportJobStore.Get(job.JobId);
                if (j is not null)
                {
                    j.Status = "failed";
                    j.Error = ex.Message;
                }
            }
        });

        return Accepted(new { jobId = job.JobId, status = job.Status });
    }

    [HttpGet("export-csv/{jobId}")]
    public IActionResult GetExportJobStatus(string jobId)
    {
        var job = _exportJobStore.Get(jobId);
        if (job is null)
        {
            return NotFound(new { message = "Job no encontrado o expirado." });
        }

        return Ok(new
        {
            jobId = job.JobId,
            status = job.Status,
            phase = job.Phase,
            fetched = job.Fetched,
            enriched = job.Enriched,
            candidates = job.Candidates,
            error = job.Error
        });
    }

    [HttpGet("export-csv/{jobId}/download")]
    public IActionResult DownloadExportedCsv(string jobId)
    {
        var job = _exportJobStore.Get(jobId);
        if (job is null || job.Status != "done" || job.FilePath is null)
        {
            return NotFound(new { message = "CSV no disponible." });
        }

        var content = System.IO.File.ReadAllBytes(job.FilePath);
        return File(content, "text/csv; charset=utf-8", job.FileName ?? "licitaciones.csv");
    }

    /// <summary>
    /// Importa un CSV previamente generado por la exportacion diaria.
    /// </summary>
    [HttpPost("import-csv")]
    [Consumes("multipart/form-data")]
    [ApiExplorerSettings(IgnoreApi = true)]
    public async Task<IActionResult> ImportCsv([FromForm] IFormFile? file, CancellationToken cancellationToken)
    {
        if (file is null || file.Length == 0)
        {
            return BadRequest(new
            {
                message = "Debes adjuntar un archivo CSV no vacio."
            });
        }

        if (!string.Equals(Path.GetExtension(file.FileName), ".csv", StringComparison.OrdinalIgnoreCase))
        {
            return BadRequest(new
            {
                message = "El archivo debe tener extension .csv."
            });
        }

        try
        {
            await using var stream = file.OpenReadStream();
            var result = await _tenderCsvService.ImportAsync(stream, cancellationToken);

            if (!result.Success)
            {
                return BadRequest(new
                {
                    message = "El CSV no cumple con las validaciones minimas.",
                    errors = result.Errors
                });
            }

            return Ok(new
            {
                message = "CSV importado correctamente.",
                totalRows = result.TotalRows,
                inserted = result.Inserted,
                updatedExisting = result.UpdatedExisting,
                skippedDuplicates = result.SkippedDuplicates,
                invalidRows = result.InvalidRows,
                unknownOrganizations = result.UnknownOrganizations,
                unknownOrganizationPercentage = result.UnknownOrganizationPercentage
            });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error inesperado al importar CSV. file={FileName}", file.FileName);
            return StatusCode(StatusCodes.Status500InternalServerError, new
            {
                message = "Ocurrio un error inesperado durante la importacion del CSV."
            });
        }
    }

    private static bool IsValidFecha(string? fecha)
    {
        if (string.IsNullOrWhiteSpace(fecha))
        {
            return true;
        }

        return Regex.IsMatch(fecha, "^\\d{8}$");
    }
}
