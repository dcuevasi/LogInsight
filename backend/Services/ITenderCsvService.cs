using LogInsight.Models;

namespace LogInsight.Services;

public interface ITenderCsvService
{
    Task<CsvExportResult> GenerateDailyCsvAsync(
        MercadoPublicoQueryOptions? queryOptions = null,
        IProgress<ExportProgress>? progress = null,
        CancellationToken cancellationToken = default);

    Task<CsvImportResult> ImportAsync(Stream csvStream, CancellationToken cancellationToken = default);
}

public sealed record CsvExportResult(
    string FileName,
    byte[] Content,
    int RowCount,
    int UnknownOrganizations,
    decimal UnknownOrganizationPercentage,
    int DetailCandidates,
    int DetailAttempts,
    int DetailSucceeded,
    int DetailTimeouts,
    int DetailFailed,
    int DetailRateLimited);

public sealed record CsvImportResult(
    int TotalRows,
    int Inserted,
    int UpdatedExisting,
    int SkippedDuplicates,
    int InvalidRows,
    int UnknownOrganizations,
    decimal UnknownOrganizationPercentage,
    IReadOnlyList<string> Errors)
{
    public bool Success => Errors.Count == 0;
}