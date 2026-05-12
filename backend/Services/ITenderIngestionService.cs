namespace LogInsight.Services;

public interface ITenderIngestionService
{
    Task<IngestionResult> IngestAsync(
        MercadoPublicoQueryOptions? queryOptions = null,
        CancellationToken cancellationToken = default);
}

public sealed record IngestionResult(
    int Fetched,
    int Inserted,
    int SkippedDuplicates,
    int SkippedInvalid,
    int OrganizationEvaluated,
    int UnknownOrganizations,
    decimal UnknownOrganizationPercentage);
