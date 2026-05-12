namespace LogInsight.Models;

/// <summary>
/// Entidad Tender - representa una licitación desde Mercado Público
/// Esta es la tabla principal de la BD
/// 
/// </summary>
public class Tender
{
    /// <summary>
    /// ID único en nuestra BD (autoincrementado)
    /// PK = Primary Key
    /// </summary>
    public int Id { get; set; }

    /// <summary>
    /// ID externo de Mercado Público
    /// Importante: hay que validar que no exista ya en la BD
    /// para evitar duplicados en ingesta
    /// </summary>
    public string ExternalId { get; set; } = string.Empty;

    /// <summary>
    /// Nombre/título de la licitación
    /// Ej: "Compra de equipos de oficina 2024"
    /// </summary>
    public string Title { get; set; } = string.Empty;

    /// <summary>
    /// Organismo que publica (gobierno, municipalidad, etc)
    /// Ej: "Municipalidad de Santiago"
    /// </summary>
    public string Organization { get; set; } = string.Empty;

    /// <summary>
    /// Monto de la licitación en CLP (pesos chilenos)
    /// Usamos decimal para precisión financiera
    /// 0 si no especifica
    /// </summary>
    public decimal Amount { get; set; }

    /// <summary>
    /// Estado actual: "Publicada", "Cerrada", "Adjudicada", etc
    /// Viene de Mercado Público
    /// </summary>
    public string Status { get; set; } = string.Empty;

    /// <summary>
    /// Fecha de publicación en Mercado Público
    /// Importante para agrupar por día en métricas
    /// </summary>
    public DateTime PublishedDate { get; set; }

    /// <summary>
    /// Metadato: cuándo ingresamos este registro
    /// Útil para auditoría
    /// </summary>
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
