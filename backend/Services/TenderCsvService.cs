using System.Globalization;
using System.Text;
using LogInsight.Data;
using LogInsight.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace LogInsight.Services;

public class TenderCsvService : ITenderCsvService
{
    private const int DetailLookupMaxAttempts = 1;

    private static readonly string[] RequiredHeaders =
    [
        "external_id",
        "title",
        "organization",
        "amount",
        "status",
        "published_date"
    ];

    private readonly IMercadoPublicoClient _mercadoPublicoClient;
    private readonly AppDbContext _dbContext;
    private readonly ILogger<TenderCsvService> _logger;
    private readonly int _enrichmentConcurrency;
    private readonly int _detailLookupTimeoutSeconds;
    private readonly int _maxEnrichmentWallClockSeconds;

    public TenderCsvService(
        IMercadoPublicoClient mercadoPublicoClient,
        AppDbContext dbContext,
        ILogger<TenderCsvService> logger,
        IOptions<MercadoPublicoApiOptions> options)
    {
        _mercadoPublicoClient = mercadoPublicoClient;
        _dbContext = dbContext;
        _logger = logger;
        _enrichmentConcurrency = Math.Max(1, options.Value.EnrichmentConcurrency);
        _detailLookupTimeoutSeconds = options.Value.DetailTimeoutSeconds;
        _maxEnrichmentWallClockSeconds = options.Value.MaxEnrichmentWallClockSeconds;
    }

    public async Task<CsvExportResult> GenerateDailyCsvAsync(
        MercadoPublicoQueryOptions? queryOptions = null,
        IProgress<ExportProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        _mercadoPublicoClient.ResetRateLimiter();
        progress?.Report(new ExportProgress());
        var fallbackPublishedDateUtc = ParseQueryDate(queryOptions?.Fecha);
        var rawTenders = await _mercadoPublicoClient.GetRawTendersAsync(queryOptions, cancellationToken);

        var progressData = new ExportProgress { Fetched = rawTenders.Count };
        progress?.Report(progressData);

        var diagnostics = new DetailEnrichmentDiagnostics();
        var rows = await BuildExportRowsAsync(rawTenders, fallbackPublishedDateUtc, diagnostics, progress, progressData, cancellationToken);

        var csv = new StringBuilder();
        csv.AppendLine(string.Join(",", RequiredHeaders));

        var unknownOrganizations = 0;
        foreach (var row in rows)
        {
            if (IsUnknownOrganization(row.Organization))
            {
                unknownOrganizations++;
            }

            csv.AppendLine(string.Join(",", new[]
            {
                EscapeCsv(row.ExternalId),
                EscapeCsv(row.Title),
                EscapeCsv(row.Organization),
                EscapeCsv(row.Amount.ToString(CultureInfo.InvariantCulture)),
                EscapeCsv(row.Status),
                EscapeCsv(row.PublishedDate.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture))
            }));
        }

        var fileName = BuildFileName(queryOptions?.Fecha, queryOptions?.Estado);
        var content = Encoding.UTF8.GetBytes(csv.ToString());

        return new CsvExportResult(
            FileName: fileName,
            Content: content,
            RowCount: rows.Count,
            UnknownOrganizations: unknownOrganizations,
            UnknownOrganizationPercentage: CalculatePercentage(unknownOrganizations, rows.Count),
            DetailCandidates: diagnostics.Candidates,
            DetailAttempts: diagnostics.Attempts,
            DetailSucceeded: diagnostics.Succeeded,
            DetailTimeouts: diagnostics.Timeouts,
            DetailFailed: diagnostics.Failed,
            DetailRateLimited: diagnostics.RateLimited);
    }

    public async Task<CsvImportResult> ImportAsync(Stream csvStream, CancellationToken cancellationToken = default)
    {
        using var reader = new StreamReader(csvStream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true, leaveOpen: true);

        var headerLine = await reader.ReadLineAsync(cancellationToken);
        if (string.IsNullOrWhiteSpace(headerLine))
        {
            return new CsvImportResult(0, 0, 0, 0, 0, 0, 0m, ["El CSV esta vacio o no tiene encabezados."]);
        }

        var headers = ParseCsvLine(headerLine).Select(NormalizeHeader).ToList();
        var missingHeaders = RequiredHeaders.Where(required => !headers.Contains(required, StringComparer.OrdinalIgnoreCase)).ToList();
        if (missingHeaders.Count > 0)
        {
            return new CsvImportResult(
                0,
                0,
                0,
                0,
                0,
                0,
                0m,
                [$"Faltan columnas obligatorias: {string.Join(", ", missingHeaders)}"]);
        }

        var columnMap = headers
            .Select((header, index) => new { header, index })
            .ToDictionary(x => x.header, x => x.index, StringComparer.OrdinalIgnoreCase);

        var rows = new List<CsvImportRow>();
        var lineNumber = 1;
        string? line;
        while ((line = await reader.ReadLineAsync(cancellationToken)) is not null)
        {
            lineNumber++;

            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }

            var fields = ParseCsvLine(line);
            var row = new CsvImportRow(
                ExternalId: GetField(fields, columnMap, "external_id"),
                Title: GetField(fields, columnMap, "title"),
                Organization: GetField(fields, columnMap, "organization"),
                AmountRaw: GetField(fields, columnMap, "amount"),
                Status: GetField(fields, columnMap, "status"),
                PublishedDateRaw: GetField(fields, columnMap, "published_date"));

            rows.Add(row);
        }

        if (rows.Count == 0)
        {
            return new CsvImportResult(0, 0, 0, 0, 0, 0, 0m, ["El CSV no contiene filas de datos."]);
        }

        var errors = new List<string>();
        var seenExternalIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var normalizedRows = new List<NormalizedCsvImportRow>();

        for (var index = 0; index < rows.Count; index++)
        {
            var row = rows[index];
            var rowNumber = index + 2;
            var normalizedExternalId = NormalizeText(row.ExternalId);

            if (string.IsNullOrWhiteSpace(normalizedExternalId))
            {
                errors.Add($"Fila {rowNumber}: external_id es obligatorio.");
            }

            if (!seenExternalIds.Add(normalizedExternalId))
            {
                errors.Add($"Fila {rowNumber}: external_id duplicado dentro del CSV.");
            }

            var title = NormalizeText(row.Title);
            if (string.IsNullOrWhiteSpace(title))
            {
                errors.Add($"Fila {rowNumber}: title es obligatorio.");
            }

            var parsedAmount = ParseAmount(row.AmountRaw, out var amountError);
            if (amountError is not null)
            {
                errors.Add($"Fila {rowNumber}: {amountError}");
            }

            var status = NormalizeStatus(row.Status);            if (string.IsNullOrWhiteSpace(status))
            {
                errors.Add($"Fila {rowNumber}: status es obligatorio.");
            }

            var publishedDate = ParseDate(row.PublishedDateRaw, null, out var dateError);
            if (dateError is not null)
            {
                errors.Add($"Fila {rowNumber}: {dateError}");
            }

            normalizedRows.Add(new NormalizedCsvImportRow(
                ExternalId: normalizedExternalId,
                Title: title,
                Organization: DefaultIfEmpty(NormalizeText(row.Organization), "ORGANIZACION_DESCONOCIDA"),
                Amount: parsedAmount,
                Status: status,
                PublishedDate: publishedDate));
        }

        if (errors.Count > 0)
        {
            return new CsvImportResult(rows.Count, 0, 0, 0, errors.Count, CountUnknownOrganizations(normalizedRows), CalculatePercentage(CountUnknownOrganizations(normalizedRows), normalizedRows.Count), errors);
        }

        var externalIds = normalizedRows.Select(r => r.ExternalId).ToList();
        var existingTenders = await _dbContext.Tenders
            .Where(t => externalIds.Contains(t.ExternalId))
            .ToListAsync(cancellationToken);

        var existingById = existingTenders
            .GroupBy(t => t.ExternalId, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

        var existingSet = existingById.Keys.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var inserted = 0;
        var skippedDuplicates = 0;
        var updatedExisting = 0;
        var unknownOrganizations = CountUnknownOrganizations(normalizedRows);

        foreach (var row in normalizedRows)
        {
            if (existingSet.Contains(row.ExternalId))
            {
                var existing = existingById[row.ExternalId];
                if (UpdateExistingTenderFromCsv(existing, row))
                {
                    updatedExisting++;
                }

                skippedDuplicates++;
                continue;
            }

            _dbContext.Tenders.Add(new Tender
            {
                ExternalId = row.ExternalId,
                Title = row.Title,
                Organization = row.Organization,
                Amount = row.Amount,
                Status = row.Status,
                PublishedDate = row.PublishedDate,
                CreatedAt = DateTime.UtcNow
            });

            inserted++;
        }

        if (inserted > 0)
        {
            await _dbContext.SaveChangesAsync(cancellationToken);
        }
        else if (updatedExisting > 0)
        {
            await _dbContext.SaveChangesAsync(cancellationToken);
        }

        _logger.LogInformation(
            "CSV importado. totalRows={TotalRows}, inserted={Inserted}, updated={UpdatedExisting}, dup={SkippedDuplicates}, unknownOrg={UnknownOrganizations}",
            rows.Count,
            inserted,
            updatedExisting,
            skippedDuplicates,
            unknownOrganizations);

        return new CsvImportResult(
            TotalRows: rows.Count,
            Inserted: inserted,
            UpdatedExisting: updatedExisting,
            SkippedDuplicates: skippedDuplicates,
            InvalidRows: 0,
            UnknownOrganizations: unknownOrganizations,
            UnknownOrganizationPercentage: CalculatePercentage(unknownOrganizations, rows.Count),
            Errors: Array.Empty<string>());
    }

    private async Task<IReadOnlyList<CsvTenderRow>> BuildExportRowsAsync(
        IReadOnlyList<MercadoPublicoTenderRawDto> rawTenders,
        DateTime? fallbackPublishedDateUtc,
        DetailEnrichmentDiagnostics diagnostics,
        IProgress<ExportProgress>? progress,
        ExportProgress progressData,
        CancellationToken cancellationToken)
    {
        var rows = rawTenders
            .Select(raw => MapRow(raw, fallbackPublishedDateUtc, forcePublishedDate: fallbackPublishedDateUtc.HasValue))
            .ToArray();

        try
        {
            await ApplyPersistentCacheAsync(rows, cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "CSV export: no se pudo leer cache persistente desde DB, se continua con enrichment remoto.");
        }

        var candidates = rows
            .Select((row, index) => new
            {
                Raw = ToRawDto(row),
                Index = index,
                Priority = GetEnrichmentPriority(row),
                ExternalId = NormalizeText(row.ExternalId)
            })
            .Where(x => x.Priority > 0 && !string.IsNullOrWhiteSpace(x.ExternalId))
            .OrderByDescending(x => x.Priority)
            .ToList();

        diagnostics.Candidates = candidates.Count;
        progressData.Candidates = candidates.Count;
        progress?.Report(progressData);

        if (candidates.Count == 0)
        {
            return rows;
        }

        var concurrency = Math.Min(_enrichmentConcurrency, candidates.Count);
        using var semaphore = new SemaphoreSlim(concurrency, concurrency);
        var deadlineUtc = DateTime.UtcNow.AddSeconds(_maxEnrichmentWallClockSeconds);

        _logger.LogInformation(
            "CSV export: enriqueciendo {Candidates} filas (timeout={TimeoutSeconds}s, concurrency={Concurrency})",
            candidates.Count,
            _detailLookupTimeoutSeconds,
            concurrency);

        var tasks = candidates.Select(async candidate =>
        {
            if (DateTime.UtcNow >= deadlineUtc)
            {
                diagnostics.SkippedByBudget++;
                return;
            }

            await semaphore.WaitAsync(cancellationToken);
            try
            {
                if (DateTime.UtcNow >= deadlineUtc)
                {
                    diagnostics.SkippedByBudget++;
                    return;
                }

                diagnostics.Attempts++;

                try
                {
                    var detail = await _mercadoPublicoClient.GetTenderByCodeAsync(candidate.ExternalId, cancellationToken);
                    if (detail is null)
                    {
                        return;
                    }

                    var hydrated = MergeRaw(candidate.Raw, detail);
                    rows[candidate.Index] = MapRow(
                        hydrated,
                        fallbackPublishedDateUtc,
                        forcePublishedDate: fallbackPublishedDateUtc.HasValue);

                    if (HasEnrichmentImprovement(candidate.Raw, hydrated))
                    {
                        diagnostics.Succeeded++;
                    }
                }
                catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
                {
                    diagnostics.Timeouts++;
                }
                catch (HttpRequestException ex) when (ex.StatusCode == System.Net.HttpStatusCode.TooManyRequests)
                {
                    diagnostics.RateLimited++;
                }
                catch (Exception)
                {
                    diagnostics.Failed++;
                }
            }
            finally
            {
                var enriched = Interlocked.Increment(ref progressData.Enriched);
                var candidates = progressData.Candidates;
                if (enriched % 3 == 0 || enriched == candidates)
                {
                    progress?.Report(new ExportProgress
                    {
                        Fetched = progressData.Fetched,
                        Enriched = enriched,
                        Candidates = candidates
                    });
                }

                semaphore.Release();
            }
        });

        await Task.WhenAll(tasks);
        return rows;
    }

    private async Task ApplyPersistentCacheAsync(CsvTenderRow[] rows, CancellationToken cancellationToken)
    {
        var externalIds = rows
            .Select(row => NormalizeText(row.ExternalId))
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (externalIds.Count == 0)
        {
            return;
        }

        var cacheRows = await _dbContext.Tenders
            .AsNoTracking()
            .Where(t => externalIds.Contains(t.ExternalId))
            .OrderByDescending(t => t.CreatedAt)
            .ToListAsync(cancellationToken);

        var cacheByExternalId = cacheRows
            .GroupBy(t => t.ExternalId, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

        for (var i = 0; i < rows.Length; i++)
        {
            var row = rows[i];
            var externalId = NormalizeText(row.ExternalId);
            if (string.IsNullOrWhiteSpace(externalId))
            {
                continue;
            }

            if (!cacheByExternalId.TryGetValue(externalId, out var cacheRow))
            {
                continue;
            }

            var organization = row.Organization;
            if (IsUnknownOrganization(organization) && !IsUnknownOrganization(cacheRow.Organization))
            {
                organization = cacheRow.Organization;
            }

            var amount = row.Amount;
            if (amount <= 0 && cacheRow.Amount > 0)
            {
                amount = cacheRow.Amount;
            }

            rows[i] = row with
            {
                Organization = organization,
                Amount = amount
            };
        }
    }

    private async Task PersistExportCacheAsync(
        IReadOnlyList<CsvTenderRow> rows,
        CancellationToken cancellationToken)
    {
        var externalIds = rows
            .Select(row => NormalizeText(row.ExternalId))
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (externalIds.Count == 0)
        {
            return;
        }

        var existing = await _dbContext.Tenders
            .Where(t => externalIds.Contains(t.ExternalId))
            .ToListAsync(cancellationToken);

        var byExternalId = existing
            .GroupBy(t => t.ExternalId, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

        var changed = 0;

        foreach (var row in rows)
        {
            var externalId = NormalizeText(row.ExternalId);
            if (string.IsNullOrWhiteSpace(externalId))
            {
                continue;
            }

            var hasUsefulData = !IsUnknownOrganization(row.Organization) || row.Amount > 0;

            if (byExternalId.TryGetValue(externalId, out var current))
            {
                if (UpdateExistingTenderFromCache(current, row))
                {
                    changed++;
                }

                continue;
            }

            if (!hasUsefulData)
            {
                continue;
            }

            _dbContext.Tenders.Add(new Tender
            {
                ExternalId = externalId,
                Title = DefaultIfEmpty(NormalizeText(row.Title), "SIN_TITULO"),
                Organization = DefaultIfEmpty(NormalizeText(row.Organization), "ORGANIZACION_DESCONOCIDA"),
                Amount = row.Amount,
                Status = DefaultIfEmpty(NormalizeText(row.Status), "SIN_ESTADO"),
                PublishedDate = row.PublishedDate,
                CreatedAt = DateTime.UtcNow
            });

            changed++;
        }

        if (changed > 0)
        {
            await _dbContext.SaveChangesAsync(cancellationToken);
        }
    }

    private static bool HasEnrichmentImprovement(MercadoPublicoTenderRawDto original, MercadoPublicoTenderRawDto enriched)
    {
        var originalOrgMissing = IsUnknownOrganization(original.Organization);
        var enrichedOrgKnown = !IsUnknownOrganization(enriched.Organization);

        var originalAmount = ParseAmount(original.AmountRaw, out _);
        var enrichedAmount = ParseAmount(enriched.AmountRaw, out _);

        var amountImproved = originalAmount <= 0 && enrichedAmount > 0;
        return (originalOrgMissing && enrichedOrgKnown) || amountImproved;
    }

    private static CsvTenderRow MapRow(
        MercadoPublicoTenderRawDto raw,
        DateTime? fallbackPublishedDateUtc,
        bool forcePublishedDate = false)
    {
        var publishedDate = forcePublishedDate && fallbackPublishedDateUtc.HasValue
            ? DateTime.SpecifyKind(fallbackPublishedDateUtc.Value.Date, DateTimeKind.Utc)
            : ParseDate(raw.PublishedDateRaw, fallbackPublishedDateUtc, out _);

        return new CsvTenderRow(
            ExternalId: DefaultIfEmpty(NormalizeText(raw.ExternalId), string.Empty),
            Title: DefaultIfEmpty(NormalizeText(raw.Title), "SIN_TITULO"),
            Organization: DefaultIfEmpty(NormalizeText(raw.Organization), "ORGANIZACION_DESCONOCIDA"),
            Amount: ParseAmount(raw.AmountRaw, out _),
            Status: DefaultIfEmpty(NormalizeText(raw.Status), "SIN_ESTADO"),
            PublishedDate: publishedDate);
    }

    private static MercadoPublicoTenderRawDto ToRawDto(CsvTenderRow row)
    {
        return new MercadoPublicoTenderRawDto
        {
            ExternalId = NormalizeText(row.ExternalId),
            Title = NormalizeText(row.Title),
            Organization = NormalizeText(row.Organization),
            AmountRaw = row.Amount.ToString(CultureInfo.InvariantCulture),
            Status = NormalizeText(row.Status),
            PublishedDateRaw = row.PublishedDate.ToString("O", CultureInfo.InvariantCulture)
        };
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

    private static string BuildFileName(string? fecha, string? estado)
    {
        var safeDate = NormalizeText(fecha);
        var normalizedDate = string.IsNullOrWhiteSpace(safeDate)
            ? DateTime.UtcNow.ToString("yyyyMMdd", CultureInfo.InvariantCulture)
            : safeDate;

        var normalizedEstado = NormalizeFileFragment(estado);
        return string.IsNullOrWhiteSpace(normalizedEstado)
            ? $"licitaciones_{normalizedDate}.csv"
            : $"licitaciones_{normalizedDate}_{normalizedEstado}.csv";
    }

    private static string NormalizeFileFragment(string? value)
    {
        var normalized = NormalizeText(value).ToLowerInvariant();
        return string.Concat(normalized.Where(ch => char.IsLetterOrDigit(ch) || ch == '-' || ch == '_'));
    }

    private static string NormalizeHeader(string value) => NormalizeText(value).ToLowerInvariant();

    private static string GetField(IReadOnlyList<string> fields, IReadOnlyDictionary<string, int> columnMap, string columnName)
    {
        if (!columnMap.TryGetValue(columnName, out var index) || index < 0 || index >= fields.Count)
        {
            return string.Empty;
        }

        return fields[index];
    }

    private static List<string> ParseCsvLine(string line)
    {
        var result = new List<string>();
        var current = new StringBuilder();
        var inQuotes = false;

        for (var index = 0; index < line.Length; index++)
        {
            var currentChar = line[index];

            if (inQuotes)
            {
                if (currentChar == '"')
                {
                    if (index + 1 < line.Length && line[index + 1] == '"')
                    {
                        current.Append('"');
                        index++;
                    }
                    else
                    {
                        inQuotes = false;
                    }
                }
                else
                {
                    current.Append(currentChar);
                }

                continue;
            }

            if (currentChar == ',')
            {
                result.Add(current.ToString());
                current.Clear();
                continue;
            }

            if (currentChar == '"')
            {
                inQuotes = true;
                continue;
            }

            current.Append(currentChar);
        }

        result.Add(current.ToString());
        return result;
    }

    private static string EscapeCsv(string value)
    {
        if (value.Contains('"') || value.Contains(',') || value.Contains('\n') || value.Contains('\r'))
        {
            return $"\"{value.Replace("\"", "\"\"")}\"";
        }

        return value;
    }

    private static string NormalizeText(string? value) => (value ?? string.Empty).Trim();

    private static string NormalizeStatus(string? value)
    {
        var trimmed = (value ?? string.Empty).Trim().ToLowerInvariant();
        if (trimmed.Length == 0) return string.Empty;
        return char.ToUpperInvariant(trimmed[0]) + trimmed[1..];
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

    private static string DefaultIfEmpty(string value, string fallback) =>
        string.IsNullOrWhiteSpace(value) ? fallback : value;

    private static bool NeedsEnrichment(MercadoPublicoTenderRawDto raw)
    {
        return string.IsNullOrWhiteSpace(NormalizeText(raw.Organization)) || ParseAmount(raw.AmountRaw, out _) <= 0;
    }

    private static int GetEnrichmentPriority(CsvTenderRow row)
    {
        var missingOrganization = IsUnknownOrganization(row.Organization);
        var amount = row.Amount;
        var zeroOrMissingAmount = amount <= 0;

        return (missingOrganization, zeroOrMissingAmount) switch
        {
            (true, true) => 3,
            (true, false) => 2,
            (false, true) => 1,
            _ => 0
        };
    }

    private static decimal ParseAmount(string? raw, out string? error)
    {
        var value = NormalizeText(raw);
        if (string.IsNullOrWhiteSpace(value))
        {
            error = "amount es obligatorio.";
            return 0m;
        }

        if (decimal.TryParse(value, NumberStyles.Any, CultureInfo.InvariantCulture, out var amount)
            || decimal.TryParse(value, NumberStyles.Any, new CultureInfo("es-CL"), out amount))
        {
            if (amount < 0)
            {
                error = "amount no puede ser negativo.";
                return 0m;
            }

            error = null;
            return amount;
        }

        error = $"amount invalido: '{value}'.";
        return 0m;
    }

    private static DateTime ParseDate(string? raw, DateTime? fallbackUtc, out string? error)
    {
        var value = NormalizeText(raw);
        if (string.IsNullOrWhiteSpace(value))
        {
            error = null;
            return fallbackUtc ?? DateTime.UtcNow;
        }

        if (DateTime.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var parsed)
            || DateTime.TryParse(value, new CultureInfo("es-CL"), DateTimeStyles.AssumeLocal, out parsed))
        {
            error = null;
            return parsed.ToUniversalTime();
        }

        error = null;
        return fallbackUtc ?? DateTime.UtcNow;
    }

    private static bool IsUnknownOrganization(string value)
    {
        var normalized = NormalizeText(value);
        return string.IsNullOrWhiteSpace(normalized)
               || string.Equals(normalized, "ORGANIZACION_DESCONOCIDA", StringComparison.OrdinalIgnoreCase);
    }

    private static int CountUnknownOrganizations(IEnumerable<NormalizedCsvImportRow> rows)
    {
        return rows.Count(row => IsUnknownOrganization(row.Organization));
    }

    private static bool UpdateExistingTenderFromCsv(Tender existing, NormalizedCsvImportRow row)
    {
        var changed = false;

        if (IsUnknownOrganization(existing.Organization) && !IsUnknownOrganization(row.Organization))
        {
            existing.Organization = row.Organization;
            changed = true;
        }

        if (existing.Amount <= 0 && row.Amount > 0)
        {
            existing.Amount = row.Amount;
            changed = true;
        }

        if (string.Equals(existing.Title, "SIN_TITULO", StringComparison.OrdinalIgnoreCase)
            && !string.IsNullOrWhiteSpace(row.Title)
            && !string.Equals(row.Title, "SIN_TITULO", StringComparison.OrdinalIgnoreCase))
        {
            existing.Title = row.Title;
            changed = true;
        }

        if (!string.IsNullOrWhiteSpace(row.Status)
            && !string.Equals(row.Status, "SIN_ESTADO", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(existing.Status, row.Status, StringComparison.OrdinalIgnoreCase))
        {
            existing.Status = row.Status;
            changed = true;
        }

        if (existing.PublishedDate != row.PublishedDate)
        {
            existing.PublishedDate = row.PublishedDate;
            changed = true;
        }

        return changed;
    }

    private static bool UpdateExistingTenderFromCache(Tender existing, CsvTenderRow row)
    {
        var changed = false;

        if (IsUnknownOrganization(existing.Organization) && !IsUnknownOrganization(row.Organization))
        {
            existing.Organization = row.Organization;
            changed = true;
        }

        if (existing.Amount <= 0 && row.Amount > 0)
        {
            existing.Amount = row.Amount;
            changed = true;
        }

        if (string.Equals(existing.Title, "SIN_TITULO", StringComparison.OrdinalIgnoreCase)
            && !string.IsNullOrWhiteSpace(row.Title)
            && !string.Equals(row.Title, "SIN_TITULO", StringComparison.OrdinalIgnoreCase))
        {
            existing.Title = row.Title;
            changed = true;
        }

        if (!string.IsNullOrWhiteSpace(row.Status)
            && !string.Equals(row.Status, "SIN_ESTADO", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(existing.Status, row.Status, StringComparison.OrdinalIgnoreCase))
        {
            existing.Status = row.Status;
            changed = true;
        }

        if (existing.PublishedDate != row.PublishedDate)
        {
            existing.PublishedDate = row.PublishedDate;
            changed = true;
        }

        return changed;
    }

    private static decimal CalculatePercentage(int part, int total)
    {
        if (total <= 0)
        {
            return 0m;
        }

        return Math.Round((decimal)part * 100m / total, 2, MidpointRounding.AwayFromZero);
    }

    private sealed record CsvTenderRow(
        string ExternalId,
        string Title,
        string Organization,
        decimal Amount,
        string Status,
        DateTime PublishedDate);

    private sealed class DetailEnrichmentDiagnostics
    {
        public int Candidates { get; set; }
        public int Attempts { get; set; }
        public int Succeeded { get; set; }
        public int Timeouts { get; set; }
        public int Failed { get; set; }
        public int RateLimited { get; set; }
        public int SkippedByBudget { get; set; }
    }

    private sealed record CsvImportRow(
        string ExternalId,
        string Title,
        string Organization,
        string AmountRaw,
        string Status,
        string PublishedDateRaw);

    private sealed record NormalizedCsvImportRow(
        string ExternalId,
        string Title,
        string Organization,
        decimal Amount,
        string Status,
        DateTime PublishedDate);
}