using System.Globalization;
using LogInsight.Data;
using LogInsight.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace LogInsight.Services;

public class TenderIngestionService : ITenderIngestionService
{
    private readonly int _maxDetailEnrichments;
    private readonly int _detailLookupTimeoutSeconds;
    private readonly int _enrichmentConcurrency;

    private readonly IMercadoPublicoClient _mercadoPublicoClient;
    private readonly AppDbContext _dbContext;
    private readonly ILogger<TenderIngestionService> _logger;

    public TenderIngestionService(
        IMercadoPublicoClient mercadoPublicoClient,
        AppDbContext dbContext,
        ILogger<TenderIngestionService> logger,
        IOptions<MercadoPublicoApiOptions> options)
    {
        _mercadoPublicoClient = mercadoPublicoClient;
        _dbContext = dbContext;
        _logger = logger;
        _maxDetailEnrichments = options.Value.MaxIngestionEnrichments;
        _detailLookupTimeoutSeconds = options.Value.IngestionEnrichmentTimeoutSeconds;
        _enrichmentConcurrency = Math.Max(1, options.Value.IngestionEnrichmentConcurrency);
    }

    public async Task<IngestionResult> IngestAsync(
        MercadoPublicoQueryOptions? queryOptions = null,
        CancellationToken cancellationToken = default)
    {
        var startTime = DateTime.UtcNow;
        var audit = new IngestionAudit
        {
            IngestionStartedAt = startTime,
            Status = "RUNNING",
            TotalRequested = 0,
            TotalInserted = 0,
            TotalFailed = 0,
            TotalSkipped = 0
        };
        _dbContext.IngestionAudits.Add(audit);
        await _dbContext.SaveChangesAsync(cancellationToken);

        var errorLogs = new List<IngestionErrorLog>();
        var failureReasons = new Dictionary<string, int>();

        try
        {
            var fallbackPublishedDateUtc = ParseQueryDate(queryOptions?.Fecha);

            IReadOnlyList<MercadoPublicoTenderRawDto> rawTenders;
            try
            {
                rawTenders = await _mercadoPublicoClient.GetRawTendersAsync(queryOptions, cancellationToken);
            }
            catch (Exception ex)
            {
                var errorCode = GetErrorCode(ex);
                LogError(errorLogs, failureReasons, errorCode, $"Fallo al traer datos de API: {ex.Message}", null, true);
                audit.TotalFailed++;
                throw;
            }
            var enrichmentCache = new Dictionary<string, MercadoPublicoTenderRawDto>(StringComparer.OrdinalIgnoreCase);
            audit.TotalRequested = rawTenders.Count;

            await PreloadEnrichmentCacheAsync(rawTenders, enrichmentCache, cancellationToken);

            var externalIds = rawTenders
                .Select(t => NormalizeText(t.ExternalId))
                .Where(id => !string.IsNullOrWhiteSpace(id))
                .Distinct()
                .ToList();

            var existingTenders = await _dbContext.Tenders
                .Where(t => externalIds.Contains(t.ExternalId))
                .ToListAsync(cancellationToken);

            var existingById = existingTenders
                .GroupBy(t => t.ExternalId, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

            var existingIdSet = existingById.Keys.ToHashSet(StringComparer.OrdinalIgnoreCase);

            var inserted = 0;
            var skippedDuplicates = 0;
            var skippedInvalid = 0;
            var updatedExisting = 0;
            var organizationEvaluated = 0;
            var unknownOrganizations = 0;

            foreach (var raw in rawTenders)
            {
                try
                {
                    var externalId = NormalizeText(raw.ExternalId);
                    if (string.IsNullOrWhiteSpace(externalId))
                    {
                        skippedInvalid++;
                        audit.TotalSkipped++;
                        LogError(errorLogs, failureReasons, "validation_error", "ExternalId vacío o inválido", null, false);
                        continue;
                    }

                    var enrichedRaw = EnrichIfNeeded(raw, enrichmentCache);
                    organizationEvaluated++;
                    if (IsUnknownOrganization(enrichedRaw.Organization))
                    {
                        unknownOrganizations++;
                    }

                    if (existingIdSet.Contains(externalId))
                    {
                        var existing = existingById[externalId];
                        if (UpdateExistingTender(existing, enrichedRaw, fallbackPublishedDateUtc))
                        {
                            updatedExisting++;
                        }

                        skippedDuplicates++;
                        audit.TotalSkipped++;
                        continue;
                    }

                    var tender = new Tender
                    {
                        ExternalId = externalId,
                        Title = DefaultIfEmpty(NormalizeText(enrichedRaw.Title), "SIN_TITULO"),
                        Organization = DefaultIfEmpty(NormalizeText(enrichedRaw.Organization), "ORGANIZACION_DESCONOCIDA"),
                        Amount = ParseAmount(enrichedRaw.AmountRaw),
                        Status = DefaultIfEmpty(NormalizeStatus(enrichedRaw.Status), "SIN_ESTADO"),
                        PublishedDate = ParseDate(enrichedRaw.PublishedDateRaw, fallbackPublishedDateUtc),
                        CreatedAt = DateTime.UtcNow
                    };

                    _dbContext.Tenders.Add(tender);
                    existingIdSet.Add(externalId);
                    existingById[externalId] = tender;
                    inserted++;
                    audit.TotalInserted++;
                }
                catch (Exception ex)
                {
                    var errorCode = GetErrorCode(ex);
                    LogError(errorLogs, failureReasons, errorCode, $"Error procesando licitación: {ex.Message}", raw, true);
                    audit.TotalFailed++;
                }
            }

            if (inserted > 0 || updatedExisting > 0)
            {
                await _dbContext.SaveChangesAsync(cancellationToken);
            }

            var endTime = DateTime.UtcNow;
            audit.IngestionEndedAt = endTime;
            audit.DurationSeconds = (endTime - startTime).TotalSeconds;
            audit.FailureReasonsJson = failureReasons.Any() ? System.Text.Json.JsonSerializer.Serialize(failureReasons) : null;
            audit.RawErrorsLog = errorLogs.Any() ? string.Join("\n", errorLogs.Select(e => $"[{e.ErrorCode}] {e.ErrorMessage}")) : null;
            audit.Status = audit.TotalFailed == 0 ? "SUCCESS" : (audit.TotalInserted > 0 ? "PARTIAL_SUCCESS" : "FAILED");

            _dbContext.IngestionErrorLogs.AddRange(errorLogs);
            _dbContext.IngestionAudits.Update(audit);
            await _dbContext.SaveChangesAsync(cancellationToken);


            var result = new IngestionResult(
                Fetched: rawTenders.Count,
                Inserted: inserted,
                SkippedDuplicates: skippedDuplicates,
                SkippedInvalid: skippedInvalid,
                OrganizationEvaluated: organizationEvaluated,
                UnknownOrganizations: unknownOrganizations,
                UnknownOrganizationPercentage: CalculatePercentage(unknownOrganizations, organizationEvaluated));

            _logger.LogInformation(
                "Ingesta completada. fetched={Fetched}, inserted={Inserted}, updated={UpdatedExisting}, dup={SkippedDuplicates}, invalid={SkippedInvalid}, status={Status}",
                result.Fetched,
                result.Inserted,
                updatedExisting,
                result.SkippedDuplicates,
                result.SkippedInvalid,
                audit.Status);

            return result;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error crítico durante ingesta");
            audit.IngestionEndedAt = DateTime.UtcNow;
            audit.DurationSeconds = (audit.IngestionEndedAt.Value - audit.IngestionStartedAt).TotalSeconds;
            audit.Status = "FAILED";
            audit.RawErrorsLog = ex.ToString();
            
            _dbContext.IngestionErrorLogs.AddRange(errorLogs);
            _dbContext.IngestionAudits.Update(audit);
            await _dbContext.SaveChangesAsync(cancellationToken);
            
            throw;
        }
    }

    private static string GetErrorCode(Exception ex)
    {
        if (ex is HttpRequestException httpEx)
        {
            return httpEx.StatusCode switch
            {
                System.Net.HttpStatusCode.TooManyRequests => "429",
                System.Net.HttpStatusCode.ServiceUnavailable => "503",
                System.Net.HttpStatusCode.BadGateway => "502",
                System.Net.HttpStatusCode.GatewayTimeout => "504",
                _ => "http_error"
            };
        }

        if (ex is OperationCanceledException)
        {
            return "timeout";
        }

        return "parse_error";
    }

    private static void LogError(
        List<IngestionErrorLog> errorLogs,
        Dictionary<string, int> failureReasons,
        string errorCode,
        string message,
        MercadoPublicoTenderRawDto? data,
        bool retryable)
    {
        if (!failureReasons.ContainsKey(errorCode))
        {
            failureReasons[errorCode] = 0;
        }
        failureReasons[errorCode]++;

        var errorLog = new IngestionErrorLog
        {
            ErrorCode = errorCode,
            ErrorMessage = message,
            FailedDataJson = data is not null ? System.Text.Json.JsonSerializer.Serialize(data) : null,
            Retryable = retryable,
            AttemptCount = 1,
            CreatedAt = DateTime.UtcNow
        };

        errorLogs.Add(errorLog);
    }

    private static decimal CalculatePercentage(int part, int total)
    {
        if (total <= 0)
        {
            return 0m;
        }

        return Math.Round((decimal)part * 100m / total, 2, MidpointRounding.AwayFromZero);
    }

    private static string NormalizeText(string? value) => (value ?? string.Empty).Trim();

    private static string NormalizeStatus(string? value)
    {
        var trimmed = (value ?? string.Empty).Trim().ToLowerInvariant();
        if (trimmed.Length == 0) return string.Empty;
        return char.ToUpperInvariant(trimmed[0]) + trimmed[1..];
    }

    private static string DefaultIfEmpty(string value, string fallback) =>
        string.IsNullOrWhiteSpace(value) ? fallback : value;

    private static decimal ParseAmount(string? raw)
    {
        var value = NormalizeText(raw);
        if (string.IsNullOrWhiteSpace(value))
        {
            return 0m;
        }

        if (decimal.TryParse(value, NumberStyles.Any, CultureInfo.InvariantCulture, out var amount))
        {
            return amount;
        }

        // Soporta montos con coma decimal local.
        if (decimal.TryParse(value, NumberStyles.Any, new CultureInfo("es-CL"), out amount))
        {
            return amount;
        }

        return 0m;
    }

    private static DateTime ParseDate(string? raw, DateTime? fallbackUtc = null)
    {
        var value = NormalizeText(raw);
        if (string.IsNullOrWhiteSpace(value))
        {
            return fallbackUtc ?? DateTime.UtcNow;
        }

        if (DateTime.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var parsed))
        {
            return parsed.ToUniversalTime();
        }

        if (DateTime.TryParse(value, new CultureInfo("es-CL"), DateTimeStyles.AssumeLocal, out parsed))
        {
            return parsed.ToUniversalTime();
        }

        return fallbackUtc ?? DateTime.UtcNow;
    }

    private static DateTime? ParseQueryDate(string? rawFecha)
    {
        var value = NormalizeText(rawFecha);
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        if (DateTime.TryParseExact(
                value,
                "ddMMyyyy",
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                out var parsed))
        {
            return DateTime.SpecifyKind(parsed.Date, DateTimeKind.Utc);
        }

        return null;
    }

    private async Task PreloadEnrichmentCacheAsync(
        IReadOnlyList<MercadoPublicoTenderRawDto> rawTenders,
        IDictionary<string, MercadoPublicoTenderRawDto> cache,
        CancellationToken cancellationToken)
    {
        var candidates = rawTenders
            .Where(NeedsEnrichment)
            .Select(t => NormalizeText(t.ExternalId))
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(_maxDetailEnrichments)
            .ToList();

        if (candidates.Count == 0)
        {
            return;
        }

        _logger.LogInformation(
            "Enrichment: procesando hasta {Max} codigos con timeout {TimeoutSeconds}s y concurrencia {Concurrency}",
            _maxDetailEnrichments,
            _detailLookupTimeoutSeconds,
            _enrichmentConcurrency);

        var concurrency = Math.Min(_enrichmentConcurrency, candidates.Count);
        using var semaphore = new SemaphoreSlim(concurrency, concurrency);

        var tasks = candidates.Select(async code =>
        {
            await semaphore.WaitAsync(cancellationToken);
            try
            {
                using var detailCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                detailCts.CancelAfter(TimeSpan.FromSeconds(_detailLookupTimeoutSeconds));

                var detail = await _mercadoPublicoClient.GetTenderByCodeAsync(code, detailCts.Token);
                if (detail is not null)
                {
                    lock (cache)
                    {
                        cache[code] = detail;
                    }
                }
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                _logger.LogWarning(
                    "Enrichment timeout para codigo {ExternalId} tras {TimeoutSeconds}s",
                    code,
                    _detailLookupTimeoutSeconds);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "No se pudo enriquecer licitacion por codigo. externalId={ExternalId}", code);
            }
            finally
            {
                semaphore.Release();
            }
        });

        await Task.WhenAll(tasks);
    }

    private static MercadoPublicoTenderRawDto EnrichIfNeeded(
        MercadoPublicoTenderRawDto raw,
        IDictionary<string, MercadoPublicoTenderRawDto> cache)
    {
        if (!NeedsEnrichment(raw))
        {
            return raw;
        }

        var externalId = NormalizeText(raw.ExternalId);
        if (string.IsNullOrWhiteSpace(externalId))
        {
            return raw;
        }

        if (cache.TryGetValue(externalId, out var cached))
        {
            return MergeRaw(raw, cached);
        }

        return raw;
    }

    private static bool NeedsEnrichment(MercadoPublicoTenderRawDto raw)
    {
        return string.IsNullOrWhiteSpace(NormalizeText(raw.Organization)) || ParseAmount(raw.AmountRaw) <= 0;
    }

    private static MercadoPublicoTenderRawDto MergeRaw(
        MercadoPublicoTenderRawDto baseRow,
        MercadoPublicoTenderRawDto? detail)
    {
        if (detail is null)
        {
            return baseRow;
        }

        return new MercadoPublicoTenderRawDto
        {
            ExternalId = FirstNonEmpty(detail.ExternalId, baseRow.ExternalId),
            Title = FirstNonEmpty(detail.Title, baseRow.Title),
            Organization = FirstNonEmpty(detail.Organization, baseRow.Organization),
            AmountRaw = FirstNonEmpty(detail.AmountRaw, baseRow.AmountRaw),
            Status = FirstNonEmpty(detail.Status, baseRow.Status),
            PublishedDateRaw = FirstNonEmpty(detail.PublishedDateRaw, baseRow.PublishedDateRaw)
        };
    }

    private static string FirstNonEmpty(string? preferred, string? fallback)
    {
        var normalizedPreferred = NormalizeText(preferred);
        if (!string.IsNullOrWhiteSpace(normalizedPreferred))
        {
            return normalizedPreferred;
        }

        return NormalizeText(fallback);
    }

    private static bool IsUnknownOrganization(string value)
    {
        var normalized = NormalizeText(value);
        return string.IsNullOrWhiteSpace(normalized)
               || string.Equals(normalized, "ORGANIZACION_DESCONOCIDA", StringComparison.OrdinalIgnoreCase);
    }

    private static bool UpdateExistingTender(
        Tender existing,
        MercadoPublicoTenderRawDto source,
        DateTime? fallbackPublishedDateUtc)
    {
        var changed = false;

        var organization = NormalizeText(source.Organization);
        if (IsUnknownOrganization(existing.Organization) && !string.IsNullOrWhiteSpace(organization))
        {
            existing.Organization = organization;
            changed = true;
        }

        var title = NormalizeText(source.Title);
        if (string.Equals(existing.Title, "SIN_TITULO", StringComparison.OrdinalIgnoreCase)
            && !string.IsNullOrWhiteSpace(title))
        {
            existing.Title = title;
            changed = true;
        }

        var amount = ParseAmount(source.AmountRaw);
        if (existing.Amount <= 0 && amount > 0)
        {
            existing.Amount = amount;
            changed = true;
        }

        var parsedPublishedDate = ParseDate(source.PublishedDateRaw, fallbackPublishedDateUtc);
        if (existing.PublishedDate.Date != parsedPublishedDate.Date)
        {
            existing.PublishedDate = parsedPublishedDate;
            changed = true;
        }

        return changed;
    }
}
