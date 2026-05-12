namespace LogInsight.Models;

/// <summary>
/// Tabla de auditoría para registrar cada ingesta de datos
/// Permite rastrear qué datos se intentaron traer, cuántos éxito/fallos, etc
/// </summary>
public class IngestionAudit
{
    /// <summary>ID único de auditoría</summary>
    public int Id { get; set; }

    /// <summary>Cuándo comenzó la ingesta</summary>
    public DateTime IngestionStartedAt { get; set; }

    /// <summary>Cuándo terminó (exitoso, partial, o falló)</summary>
    public DateTime? IngestionEndedAt { get; set; }

    /// <summary>Estado final: RUNNING, SUCCESS, PARTIAL_SUCCESS, FAILED</summary>
    public string Status { get; set; } = string.Empty;

    /// <summary>Cuántos registros intentó traer de la API</summary>
    public int TotalRequested { get; set; }

    /// <summary>Cuántos se insertaron exitosamente en BD</summary>
    public int TotalInserted { get; set; }

    /// <summary>Cuántos fallaron (429s, timeouts, validation, etc)</summary>
    public int TotalFailed { get; set; }

    /// <summary>Cuántos se saltaron (duplicados, inválidos, etc)</summary>
    public int TotalSkipped { get; set; }

    /// <summary>Resumen de razones de fallo: {"429": 12, "timeout": 3, "validation_error": 5}</summary>
    public string? FailureReasonsJson { get; set; }

    /// <summary>Log detallado de todos los errores (puede ser largo)</summary>
    public string? RawErrorsLog { get; set; }

    /// <summary>Duración en segundos</summary>
    public double DurationSeconds { get; set; }

    /// <summary>Cuándo se registró este audit</summary>
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    /// <summary>Relación con error logs</summary>
    public ICollection<IngestionErrorLog> ErrorLogs { get; set; } = new List<IngestionErrorLog>();
}

/// <summary>
/// Log detallado de cada error durante la ingesta
/// Cada 429, timeout, validation error, etc genera una fila aquí
/// </summary>
public class IngestionErrorLog
{
    /// <summary>ID único</summary>
    public int Id { get; set; }

    /// <summary>FK a qué auditoría pertenece</summary>
    public int IngestionAuditId { get; set; }

    /// <summary>Tipo de error: "429", "timeout", "validation_error", "parse_error", "http_error", etc</summary>
    public string ErrorCode { get; set; } = string.Empty;

    /// <summary>Mensaje descriptivo del error</summary>
    public string ErrorMessage { get; set; } = string.Empty;

    /// <summary>Los datos JSON que intentamos procesar (para debugging)</summary>
    public string? FailedDataJson { get; set; }

    /// <summary>¿Se puede reintentar? (429 sí; parse_error probablemente no)</summary>
    public bool Retryable { get; set; }

    /// <summary>Cuántos intentos se hicieron</summary>
    public int AttemptCount { get; set; } = 1;

    /// <summary>Cuándo ocurrió el error</summary>
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    /// <summary>Referencia a auditoría padre</summary>
    public IngestionAudit? IngestionAudit { get; set; }
}
