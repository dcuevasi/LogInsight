using LogInsight.Data;
using LogInsight.Models;
using LogInsight.Models.DTOs;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.Text.Json;

namespace LogInsight.Controllers;

/// <summary>
/// Controlador para consultar el estado de las ingestas realizadas
/// Permite que el frontend sepa qué datos tiene, si están completos, cuántos errores hubo, etc
/// </summary>
[ApiController]
[Route("api/[controller]")]
public class IngestionStatusController : ControllerBase
{
    private readonly AppDbContext _dbContext;

    public IngestionStatusController(AppDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    /// <summary>
    /// Obtiene el estado de la última ingesta realizada
    /// GET /api/ingestionstatus
    /// Responde con:
    /// - Status: SUCCESS, PARTIAL_SUCCESS, FAILED
    /// - TotalRecords: Cantidad de registros insertados
    /// - SuccessRate: Porcentaje de éxito
    /// - FailureReasons: Desglose de errores {429: 12, timeout: 3, etc}
    /// - LastIngestedAt: Cuándo fue la última ingesta
    /// - HasWarnings: Si hay advertencias
    /// - WarningDetails: Detalle de las advertencias
    /// </summary>
    [HttpGet]
    public async Task<ActionResult<IngestionStatusDto>> GetStatus(CancellationToken cancellationToken)
    {
        var lastAudit = await _dbContext.IngestionAudits
            .OrderByDescending(a => a.IngestionStartedAt)
            .FirstOrDefaultAsync(cancellationToken);

        if (lastAudit is null)
        {
            return Ok(new IngestionStatusDto
            {
                Status = "NEVER_RUN",
                TotalRecords = 0,
                SuccessRate = 0,
                FailureReasons = new(),
                LastIngestedAt = null,
                HasWarnings = false,
                LastDurationSeconds = null,
                WarningDetails = new()
            });
        }

        var failureReasons = new Dictionary<string, int>();
        if (!string.IsNullOrEmpty(lastAudit.FailureReasonsJson))
        {
            try
            {
                failureReasons = JsonSerializer.Deserialize<Dictionary<string, int>>(lastAudit.FailureReasonsJson) 
                    ?? new Dictionary<string, int>();
            }
            catch
            {
                // Si hay error al desserializar, ignorar
            }
        }

        var totalRequests = lastAudit.TotalInserted + lastAudit.TotalFailed;
        var successRate = totalRequests > 0 
            ? (double)lastAudit.TotalInserted / totalRequests 
            : 0;

        var warningDetails = new List<string>();
        if (lastAudit.TotalFailed > 0)
        {
            warningDetails.Add($"{lastAudit.TotalFailed} registros fallaron durante la ingesta");
        }
        
        if (lastAudit.TotalSkipped > 0)
        {
            warningDetails.Add($"{lastAudit.TotalSkipped} registros fueron saltados (duplicados o inválidos)");
        }

        if (failureReasons.ContainsKey("429"))
        {
            warningDetails.Add($"⚠️ {failureReasons["429"]} solicitudes recibieron límite de tasa (429)");
        }

        if (failureReasons.ContainsKey("timeout"))
        {
            warningDetails.Add($"⏱️ {failureReasons["timeout"]} solicitudes expiraron por timeout");
        }

        if (failureReasons.ContainsKey("validation_error"))
        {
            warningDetails.Add($"❌ {failureReasons["validation_error"]} errores de validación");
        }

        return Ok(new IngestionStatusDto
        {
            Status = lastAudit.Status,
            TotalRecords = lastAudit.TotalInserted,
            SuccessRate = successRate,
            FailureReasons = failureReasons,
            LastIngestedAt = lastAudit.IngestionEndedAt,
            HasWarnings = lastAudit.TotalFailed > 0 || failureReasons.Count > 0,
            LastDurationSeconds = lastAudit.DurationSeconds,
            WarningDetails = warningDetails
        });
    }

    /// <summary>
    /// Obtiene el historial de las últimas N ingestas
    /// GET /api/ingestionstatus/history?limit=10
    /// </summary>
    [HttpGet("history")]
    public async Task<ActionResult<List<IngestionStatusDto>>> GetHistory(
        [FromQuery] int limit = 10,
        CancellationToken cancellationToken = default)
    {
        if (limit < 1 || limit > 100)
        {
            return BadRequest(new { message = "Limit debe estar entre 1 y 100" });
        }

        var audits = await _dbContext.IngestionAudits
            .OrderByDescending(a => a.IngestionStartedAt)
            .Take(limit)
            .ToListAsync(cancellationToken);

        var results = audits.Select(audit => new IngestionStatusDto
        {
            Status = audit.Status,
            TotalRecords = audit.TotalInserted,
            SuccessRate = audit.TotalInserted + audit.TotalFailed > 0 
                ? (double)audit.TotalInserted / (audit.TotalInserted + audit.TotalFailed) 
                : 0,
            FailureReasons = string.IsNullOrEmpty(audit.FailureReasonsJson) 
                ? new() 
                : JsonSerializer.Deserialize<Dictionary<string, int>>(audit.FailureReasonsJson) ?? new(),
            LastIngestedAt = audit.IngestionEndedAt,
            HasWarnings = audit.TotalFailed > 0,
            LastDurationSeconds = audit.DurationSeconds,
            WarningDetails = new()
        }).ToList();

        return Ok(results);
    }

    /// <summary>
    /// Obtiene el log detallado de errores de la última ingesta
    /// GET /api/ingestionstatus/errors?limit=50
    /// </summary>
    [HttpGet("errors")]
    public async Task<ActionResult<object>> GetLatestErrors(
        [FromQuery] int limit = 50,
        CancellationToken cancellationToken = default)
    {
        if (limit < 1 || limit > 500)
        {
            return BadRequest(new { message = "Limit debe estar entre 1 y 500" });
        }

        var lastAudit = await _dbContext.IngestionAudits
            .OrderByDescending(a => a.IngestionStartedAt)
            .FirstOrDefaultAsync(cancellationToken);

        if (lastAudit is null)
        {
            return Ok(new { message = "No hay ingestas registradas" });
        }

        var errors = await _dbContext.IngestionErrorLogs
            .Where(e => e.IngestionAuditId == lastAudit.Id)
            .OrderByDescending(e => e.CreatedAt)
            .Take(limit)
            .Select(e => new
            {
                e.ErrorCode,
                e.ErrorMessage,
                e.Retryable,
                e.AttemptCount,
                e.CreatedAt
            })
            .ToListAsync(cancellationToken);

        return Ok(new
        {
            auditId = lastAudit.Id,
            auditStatus = lastAudit.Status,
            auditStartedAt = lastAudit.IngestionStartedAt,
            totalErrors = await _dbContext.IngestionErrorLogs
                .Where(e => e.IngestionAuditId == lastAudit.Id)
                .CountAsync(cancellationToken),
            errors = errors
        });
    }

    /// <summary>
    /// Obtiene resumen estadístico de todas las ingestas
    /// GET /api/ingestionstatus/summary
    /// </summary>
    [HttpGet("summary")]
    public async Task<ActionResult<object>> GetSummary(CancellationToken cancellationToken)
    {
        var totalAudits = await _dbContext.IngestionAudits.CountAsync(cancellationToken);
        var successfulAudits = await _dbContext.IngestionAudits
            .CountAsync(a => a.Status == "SUCCESS" || a.Status == "PARTIAL_SUCCESS", cancellationToken);
        var failedAudits = await _dbContext.IngestionAudits
            .CountAsync(a => a.Status == "FAILED", cancellationToken);

        var totalRecordsInserted = await _dbContext.IngestionAudits
            .SumAsync(a => a.TotalInserted, cancellationToken);

        var totalErrorsLogged = await _dbContext.IngestionErrorLogs
            .CountAsync(cancellationToken);

        var avgSuccessRate = totalAudits > 0 
            ? (double)successfulAudits / totalAudits * 100
            : 0;

        return Ok(new
        {
            totalIngestionsRun = totalAudits,
            successfulIngestionsCount = successfulAudits,
            failedIngestionsCount = failedAudits,
            averageSuccessRate = Math.Round(avgSuccessRate, 2),
            totalRecordsInserted = totalRecordsInserted,
            totalErrorsLogged = totalErrorsLogged,
            lastIngestionTime = await _dbContext.IngestionAudits
                .OrderByDescending(a => a.IngestionStartedAt)
                .Select(a => a.IngestionStartedAt)
                .FirstOrDefaultAsync(cancellationToken)
        });
    }
}
