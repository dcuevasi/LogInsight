namespace LogInsight.Models;

public class ExportJob
{
    public string JobId { get; init; } = string.Empty;
    public string Status { get; set; } = "running";
    public string Phase { get; set; } = "fetching";
    public int Fetched { get; set; }
    public int Enriched { get; set; }
    public int Candidates { get; set; }
    public string? Error { get; set; }
    public DateTime CreatedAt { get; init; } = DateTime.UtcNow;
    public string? FileName { get; set; }
    public string? FilePath { get; set; }
    public string? Fecha { get; init; }
    public string? Estado { get; init; }
}
