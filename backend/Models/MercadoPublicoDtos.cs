namespace LogInsight.Models;

/// <summary>
/// Representa una licitacion en formato crudo, tal como llega desde la API externa.
/// El procesamiento y normalizacion se realiza en la siguiente fase.
/// </summary>
public class MercadoPublicoTenderRawDto
{
    public string ExternalId { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string Organization { get; set; } = string.Empty;
    public string AmountRaw { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
    public string PublishedDateRaw { get; set; } = string.Empty;
}
