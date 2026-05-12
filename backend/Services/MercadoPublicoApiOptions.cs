namespace LogInsight.Services;

public class MercadoPublicoApiOptions
{
    public const string SectionName = "MercadoPublicoApi";

    public string BaseUrl { get; set; } = "https://api.mercadopublico.cl";
    public string Endpoint { get; set; } = "/servicios/v1/publico/licitaciones.json";
    public string ApiKey { get; set; } = string.Empty;
    public bool UseDefaultFechaFilter { get; set; } = true;
    public int DefaultDaysBack { get; set; } = 1;
    public string? DefaultEstado { get; set; } = "publicada";

    public int DetailMinDelayMs { get; set; } = 3000;
    public int DetailMaxDelayMs { get; set; } = 30000;
    public int DetailMaxRetries { get; set; } = 4;
    public int DetailRetryBaseDelayMs { get; set; } = 1500;
    public int DetailTimeoutSeconds { get; set; } = 35;
    public int MaxDetailEnrichments { get; set; } = 300;
    public int EnrichmentConcurrency { get; set; } = 3;
    public int MaxEnrichmentWallClockSeconds { get; set; } = 900;
    public int MaxIngestionEnrichments { get; set; } = 100;
    public int IngestionEnrichmentConcurrency { get; set; } = 3;
    public int IngestionEnrichmentTimeoutSeconds { get; set; } = 25;
    public string? ApiAuthKey { get; set; }
}
