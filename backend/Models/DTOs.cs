namespace LogInsight.Models.DTOs;

/// <summary>
/// DTO para CREAR una licitación (desde Mercado Público)
/// Lo que recibimos de la API externa
/// </summary>
public class CreateTenderDto
{
    /// <summary>ID de Mercado Público</summary>
    public string ExternalId { get; set; } = string.Empty;

    /// <summary>Título de la licitación</summary>
    public string Title { get; set; } = string.Empty;

    /// <summary>Organismo responsable</summary>
    public string Organization { get; set; } = string.Empty;

    /// <summary>Monto en pesos chilenos</summary>
    public decimal Amount { get; set; }

    /// <summary>Estado actual</summary>
    public string Status { get; set; } = string.Empty;

    /// <summary>Fecha de publicación</summary>
    public DateTime PublishedDate { get; set; }
}

/// <summary>
/// DTO para LEER datos de una licitación.
/// Lo que enviamos al cliente (GET /tenders)
/// 
/// </summary>
public class TenderDto
{
    public int Id { get; set; }
    public string Title { get; set; } = string.Empty;
    public string Organization { get; set; } = string.Empty;
    public decimal Amount { get; set; }
    public string Status { get; set; } = string.Empty;
    public DateTime PublishedDate { get; set; }
    public DateTime CreatedAt { get; set; }
}

/// <summary>
/// DTO para respuesta de métricas
/// GET /metrics/total-amount-by-day
/// </summary>
public class DailyMetricDto
{
    /// <summary>Fecha sin hora</summary>
    public DateTime Date { get; set; }

    /// <summary>Suma total de montos ese día</summary>
    public decimal TotalAmount { get; set; }

    /// <summary>Cantidad de licitaciones</summary>
    public int Count { get; set; }
}

/// <summary>
/// DTO para top organismos
/// GET /metrics/top-organizations
/// </summary>
public class OrganizationMetricDto
{
    /// <summary>Nombre del organismo</summary>
    public string Organization { get; set; } = string.Empty;

    /// <summary>Gasto total del organismo</summary>
    public decimal TotalAmount { get; set; }

    /// <summary>Cantidad de licitaciones</summary>
    public int TenderCount { get; set; }
}

/// <summary>
/// DTO para métricas por estado
/// GET /metrics/count-by-status
/// </summary>
public class StatusMetricDto
{
    public string Status { get; set; } = string.Empty;
    public int Count { get; set; }
}

/// <summary>
/// DTO para métrica simple
/// GET /metrics/average-amount
/// </summary>
public class AverageMetricDto
{
    public decimal AverageAmount { get; set; }
    public int TotalCount { get; set; }
    public decimal MinAmount { get; set; }
    public decimal MaxAmount { get; set; }
}

/// <summary>
/// DTO para el estado actual de la ingesta
/// GET /ingest/status
/// Permite que el frontend vea qué datos tiene, si está completo, etc
/// </summary>
public class IngestionStatusDto
{
    /// <summary>Estado actual: SUCCESS, PARTIAL_SUCCESS, FAILED, RUNNING</summary>
    public string? Status { get; set; }

    /// <summary>Total de registros exitosamente insertados</summary>
    public int TotalRecords { get; set; }

    /// <summary>Porcentaje de éxito (0 a 1)</summary>
    public double SuccessRate { get; set; }

    /// <summary>Desglose de errores: {"429": 12, "timeout": 3, "validation": 5}</summary>
    public Dictionary<string, int> FailureReasons { get; set; } = new();

    /// <summary>Cuándo fue la última ingesta exitosa/parcial</summary>
    public DateTime? LastIngestedAt { get; set; }

    /// <summary>¿Hay advertencias/errores en la última ingesta?</summary>
    public bool HasWarnings { get; set; }

    /// <summary>Duración de la última ingesta en segundos</summary>
    public double? LastDurationSeconds { get; set; }

    /// <summary>Qué tipo de errores ocurrieron</summary>
    public List<string> WarningDetails { get; set; } = new();
}

public class DataQualityDto
{
    public int Total { get; set; }
    public int KnownOrganizations { get; set; }
    public int UnknownOrganizations { get; set; }
    public decimal KnownOrganizationPercentage { get; set; }
    public int HasAmount { get; set; }
    public int ZeroAmount { get; set; }
    public decimal HasAmountPercentage { get; set; }
}
