using System.Globalization;
using System.Text.Json;
using System.Web;
using LogInsight.Models;
using Microsoft.Extensions.Options;

namespace LogInsight.Services;

public class MercadoPublicoClient : IMercadoPublicoClient
{
    private readonly HttpClient _httpClient;
    private readonly MercadoPublicoApiOptions _options;
    private readonly ILogger<MercadoPublicoClient> _logger;

    public MercadoPublicoClient(
        HttpClient httpClient,
        IOptions<MercadoPublicoApiOptions> options,
        ILogger<MercadoPublicoClient> logger)
    {
        _httpClient = httpClient;
        _options = options.Value;
        _logger = logger;
    }

    private static readonly SemaphoreSlim _detailRateGate = new(1, 1);
    private static DateTime _lastDetailRequestUtc = DateTime.MinValue;
    private static int _currentDetailDelayMs = 2000;

    public async Task<IReadOnlyList<MercadoPublicoTenderRawDto>> GetRawTendersAsync(
        MercadoPublicoQueryOptions? queryOptions = null,
        CancellationToken cancellationToken = default)
    {
        var url = BuildRequestUrl(queryOptions);

        using var response = await _httpClient.GetAsync(url, cancellationToken);
        response.EnsureSuccessStatusCode();

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);

        var rows = ExtractRows(document.RootElement);
        var result = rows.Select(MapRow).ToList();

        _logger.LogInformation("MercadoPublico: se obtuvieron {Count} licitaciones crudas", result.Count);
        return result;
    }

    public async Task<MercadoPublicoTenderRawDto?> GetTenderByCodeAsync(
        string externalId,
        CancellationToken cancellationToken = default)
    {
        var normalizedCode = NormalizeQueryValue(externalId);
        if (string.IsNullOrWhiteSpace(normalizedCode))
        {
            return null;
        }

        var url = BuildCodeRequestUrl(normalizedCode);
        var maxRetries = _options.DetailMaxRetries;
        var timeoutSeconds = _options.DetailTimeoutSeconds;
        var isRateLimited = false;

        for (var attempt = 0; attempt <= maxRetries; attempt++)
        {
            if (attempt > 0)
            {
                var backoffMs = _options.DetailRetryBaseDelayMs * (int)Math.Pow(2, attempt - 1) + Random.Shared.Next(0, 500);
                await Task.Delay(backoffMs, cancellationToken);
            }

            await WaitForDetailRateSlotAsync(cancellationToken);

            try
            {
                using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                timeoutCts.CancelAfter(TimeSpan.FromSeconds(timeoutSeconds));

                using var response = await _httpClient.GetAsync(url, timeoutCts.Token);

                if (response.StatusCode == System.Net.HttpStatusCode.TooManyRequests)
                {
                    OnDetailRateLimited();
                    if (!isRateLimited)
                    {
                        isRateLimited = true;
                        maxRetries += 2;
                    }
                    continue;
                }

                response.EnsureSuccessStatusCode();

                await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
                using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);

                var firstRow = ExtractRows(document.RootElement).FirstOrDefault();
                if (firstRow.ValueKind == JsonValueKind.Undefined)
                {
                    return null;
                }

                OnDetailSuccess();
                return MapRow(firstRow);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
            }
            catch (HttpRequestException ex) when (ex.StatusCode.HasValue && (int)ex.StatusCode.Value >= 500)
            {
            }
            catch (HttpRequestException)
            {
            }
        }

        return null;
    }

    private string BuildRequestUrl(MercadoPublicoQueryOptions? queryOptions)
    {
        var endpoint = _options.Endpoint.StartsWith('/') ? _options.Endpoint : $"/{_options.Endpoint}";

        var uri = new Uri(new Uri(_options.BaseUrl), endpoint);
        var query = HttpUtility.ParseQueryString(uri.Query);

        query["ticket"] = _options.ApiKey;

        var fecha = NormalizeQueryValue(queryOptions?.Fecha);
        if (string.IsNullOrWhiteSpace(fecha) && _options.UseDefaultFechaFilter)
        {
            var daysBack = _options.DefaultDaysBack < 0 ? 0 : _options.DefaultDaysBack;
            fecha = DateTime.UtcNow.Date.AddDays(-daysBack).ToString("ddMMyyyy", CultureInfo.InvariantCulture);
        }

        var estado = NormalizeQueryValue(queryOptions?.Estado);
        if (string.IsNullOrWhiteSpace(estado))
        {
            estado = NormalizeQueryValue(_options.DefaultEstado);
        }

        if (!string.IsNullOrWhiteSpace(fecha))
        {
            query["fecha"] = fecha;
        }

        if (!string.IsNullOrWhiteSpace(estado))
        {
            query["estado"] = estado;
        }

        var builder = new UriBuilder(uri)
        {
            Query = query.ToString() ?? string.Empty
        };

        return builder.Path + builder.Query;
    }

    private string BuildCodeRequestUrl(string code)
    {
        var endpoint = _options.Endpoint.StartsWith('/') ? _options.Endpoint : $"/{_options.Endpoint}";

        var uri = new Uri(new Uri(_options.BaseUrl), endpoint);
        var query = HttpUtility.ParseQueryString(uri.Query);

        query["ticket"] = _options.ApiKey;
        query["codigo"] = code;

        var builder = new UriBuilder(uri)
        {
            Query = query.ToString() ?? string.Empty
        };

        return builder.Path + builder.Query;
    }

    private static string? NormalizeQueryValue(string? value)
    {
        var normalized = (value ?? string.Empty).Trim();
        return string.IsNullOrWhiteSpace(normalized) ? null : normalized;
    }

    private static IEnumerable<JsonElement> ExtractRows(JsonElement root)
    {
        if (root.ValueKind == JsonValueKind.Array)
        {
            return root.EnumerateArray();
        }

        if (TryGetPropertyIgnoreCase(root, "Listado", out var listado) && listado.ValueKind == JsonValueKind.Array)
        {
            return listado.EnumerateArray();
        }

        if (TryGetPropertyIgnoreCase(root, "listado", out var listadoLower) && listadoLower.ValueKind == JsonValueKind.Array)
        {
            return listadoLower.EnumerateArray();
        }

        if (TryGetPropertyIgnoreCase(root, "Listado", out var listadoObj) && listadoObj.ValueKind == JsonValueKind.Object)
        {
            if (TryGetPropertyIgnoreCase(listadoObj, "Licitacion", out var licitacion) && licitacion.ValueKind == JsonValueKind.Array)
            {
                return licitacion.EnumerateArray();
            }

            if (TryGetPropertyIgnoreCase(listadoObj, "Licitaciones", out var licitaciones) && licitaciones.ValueKind == JsonValueKind.Array)
            {
                return licitaciones.EnumerateArray();
            }
        }

        return Array.Empty<JsonElement>();
    }

    private static MercadoPublicoTenderRawDto MapRow(JsonElement row)
    {
        var organization = GetOrganization(row);
        var status = GetStatus(row);
        var amount = GetAmountRaw(row);
        var publishedDate = GetPublishedDateRaw(row);

        return new MercadoPublicoTenderRawDto
        {
            ExternalId = GetString(row, "CodigoExterno", "Codigo", "codigoExterno", "codigo", "ExternalId"),
            Title = GetString(row, "Nombre", "Titulo", "nombre", "titulo", "Title"),
            Organization = organization,
            AmountRaw = amount,
            Status = status,
            PublishedDateRaw = publishedDate
        };
    }

    private static string GetOrganization(JsonElement row)
    {
        var direct = GetString(
            row,
            "NombreOrganismo",
            "Organismo",
            "NombreEntidad",
            "Entidad",
            "Organization",
            "NombreUnidad",
            "UnidadCompradora");
        if (!string.IsNullOrWhiteSpace(direct))
        {
            return direct;
        }

        if (TryGetPropertyIgnoreCase(row, "Comprador", out var buyer) && buyer.ValueKind == JsonValueKind.Object)
        {
            var nested = GetString(
                buyer,
                "NombreOrganismo",
                "NombreEntidad",
                "RazonSocial",
                "Nombre",
                "NombreUnidad",
                "UnidadCompradora");
            if (!string.IsNullOrWhiteSpace(nested))
            {
                return nested;
            }
        }

        if (TryGetPropertyIgnoreCase(row, "EntidadCompradora", out var buyerEntity) && buyerEntity.ValueKind == JsonValueKind.Object)
        {
            var nested = GetString(
                buyerEntity,
                "Nombre",
                "NombreOrganismo",
                "RazonSocial",
                "NombreEntidad",
                "NombreUnidad");
            if (!string.IsNullOrWhiteSpace(nested))
            {
                return nested;
            }
        }

        return string.Empty;
    }

    private static string GetStatus(JsonElement row)
    {
        var statusText = GetString(row, "Estado", "estado", "Status", "NombreEstado");
        if (!string.IsNullOrWhiteSpace(statusText))
        {
            return CapitalizeFirst(statusText);
        }

        var code = GetString(row, "CodigoEstado", "codigoEstado", "EstadoCodigo");
        if (string.IsNullOrWhiteSpace(code))
        {
            return string.Empty;
        }

        return code switch
        {
            "5" => "Publicada",
            "6" => "Cerrada",
            "7" => "Desierta",
            "8" => "Adjudicada",
            "18" => "Revocada",
            _ => $"Estado_{code}"
        };
    }

    private static string GetAmountRaw(JsonElement row)
    {
        var direct = GetNumberAsString(row, "MontoEstimado", "MontoTotal", "Monto", "montoEstimado", "montoTotal", "Amount");
        if (!string.IsNullOrWhiteSpace(direct))
        {
            return direct;
        }

        if (TryGetPropertyIgnoreCase(row, "Adjudicacion", out var award) && award.ValueKind == JsonValueKind.Object)
        {
            var awardAmount = GetNumberAsString(award, "Monto", "MontoTotal", "ValorTotal", "MontoAdjudicado");
            if (!string.IsNullOrWhiteSpace(awardAmount))
            {
                return awardAmount;
            }
        }

        if (!TryGetPropertyIgnoreCase(row, "Items", out var items))
        {
            return string.Empty;
        }

        IEnumerable<JsonElement> itemRows = Array.Empty<JsonElement>();
        if (items.ValueKind == JsonValueKind.Array)
        {
            itemRows = items.EnumerateArray();
        }
        else if (items.ValueKind == JsonValueKind.Object)
        {
            if (TryGetPropertyIgnoreCase(items, "Listado", out var itemsList) && itemsList.ValueKind == JsonValueKind.Array)
            {
                itemRows = itemsList.EnumerateArray();
            }
        }

        decimal sum = 0;
        var found = false;

        foreach (var item in itemRows)
        {
            var raw = GetNumberAsString(item, "Monto", "MontoTotal", "PrecioUnitario", "Total");
            if (decimal.TryParse(raw, NumberStyles.Any, CultureInfo.InvariantCulture, out var value)
                || decimal.TryParse(raw, NumberStyles.Any, new CultureInfo("es-CL"), out value))
            {
                found = true;
                sum += value;
                continue;
            }

            if (TryGetPropertyIgnoreCase(item, "Adjudicacion", out var itemAward) && itemAward.ValueKind == JsonValueKind.Object)
            {
                var quantityRaw = GetNumberAsString(itemAward, "Cantidad");
                var unitRaw = GetNumberAsString(itemAward, "MontoUnitario", "PrecioUnitario", "Monto");

                if ((decimal.TryParse(quantityRaw, NumberStyles.Any, CultureInfo.InvariantCulture, out var quantity)
                    || decimal.TryParse(quantityRaw, NumberStyles.Any, new CultureInfo("es-CL"), out quantity))
                    && (decimal.TryParse(unitRaw, NumberStyles.Any, CultureInfo.InvariantCulture, out var unit)
                        || decimal.TryParse(unitRaw, NumberStyles.Any, new CultureInfo("es-CL"), out unit)))
                {
                    found = true;
                    sum += quantity * unit;
                }
            }
        }

        if (found)
        {
            return sum.ToString(CultureInfo.InvariantCulture);
        }

        return string.Empty;
    }

    private static string GetPublishedDateRaw(JsonElement row)
    {
        return GetString(
            row,
            "FechaCreacion",
            "FechaPublicacion",
            "FechaPublicacionAviso",
            "FechaPublicacionPortal",
            "fechaCreacion",
            "fechaPublicacion",
            "PublishedDate");
    }

    private static string GetString(JsonElement element, params string[] names)
    {
        foreach (var name in names)
        {
            if (TryGetPropertyIgnoreCase(element, name, out var value) && value.ValueKind != JsonValueKind.Null)
            {
                return value.ValueKind switch
                {
                    JsonValueKind.String => value.GetString() ?? string.Empty,
                    JsonValueKind.Number => value.GetRawText(),
                    JsonValueKind.True => bool.TrueString,
                    JsonValueKind.False => bool.FalseString,
                    _ => value.GetRawText().Trim('"')
                };
            }
        }

        return string.Empty;
    }

    private static bool TryGetPropertyIgnoreCase(JsonElement element, string propertyName, out JsonElement value)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            value = default;
            return false;
        }

        foreach (var property in element.EnumerateObject())
        {
            if (string.Equals(property.Name, propertyName, StringComparison.OrdinalIgnoreCase))
            {
                value = property.Value;
                return true;
            }
        }

        value = default;
        return false;
    }

    private static string GetNumberAsString(JsonElement element, params string[] names)
    {
        var raw = GetString(element, names);
        if (string.IsNullOrWhiteSpace(raw))
        {
            return string.Empty;
        }

        if (decimal.TryParse(raw, NumberStyles.Any, CultureInfo.InvariantCulture, out var value))
        {
            return value.ToString(CultureInfo.InvariantCulture);
        }

        if (decimal.TryParse(raw, NumberStyles.Any, new CultureInfo("es-CL"), out value))
        {
            return value.ToString(CultureInfo.InvariantCulture);
        }

        return raw;
    }

    private async Task WaitForDetailRateSlotAsync(CancellationToken cancellationToken)
    {
        await _detailRateGate.WaitAsync(cancellationToken);
        try
        {
            var elapsed = DateTime.UtcNow - _lastDetailRequestUtc;
            var delayMs = _currentDetailDelayMs - (int)elapsed.TotalMilliseconds;
            if (delayMs > 0)
            {
                await Task.Delay(delayMs, cancellationToken);
            }

            _lastDetailRequestUtc = DateTime.UtcNow;
        }
        finally
        {
            _detailRateGate.Release();
        }
    }

    private void OnDetailRateLimited()
    {
        var newDelay = Math.Min(_currentDetailDelayMs * 2, _options.DetailMaxDelayMs);
        Interlocked.Exchange(ref _currentDetailDelayMs, newDelay);
    }

    private void OnDetailSuccess()
    {
        var newDelay = Math.Max(_options.DetailMinDelayMs, _currentDetailDelayMs - 1000);
        Interlocked.Exchange(ref _currentDetailDelayMs, newDelay);
    }

    public void ResetRateLimiter()
    {
        Interlocked.Exchange(ref _currentDetailDelayMs, _options.DetailMinDelayMs);
    }

    private static string CapitalizeFirst(string value)
    {
        var trimmed = value.Trim().ToLowerInvariant();
        if (trimmed.Length == 0) return string.Empty;
        return char.ToUpperInvariant(trimmed[0]) + trimmed[1..];
    }
}
