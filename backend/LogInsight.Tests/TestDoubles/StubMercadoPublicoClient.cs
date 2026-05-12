using LogInsight.Models;
using LogInsight.Services;

namespace LogInsight.Tests.TestDoubles;

internal sealed class StubMercadoPublicoClient : IMercadoPublicoClient
{
    private readonly IReadOnlyList<MercadoPublicoTenderRawDto> _items;
    private readonly IReadOnlyDictionary<string, MercadoPublicoTenderRawDto> _detailsByCode;

    public StubMercadoPublicoClient(
        IReadOnlyList<MercadoPublicoTenderRawDto> items,
        IReadOnlyDictionary<string, MercadoPublicoTenderRawDto>? detailsByCode = null)
    {
        _items = items;
        _detailsByCode = detailsByCode ?? new Dictionary<string, MercadoPublicoTenderRawDto>(StringComparer.OrdinalIgnoreCase);
    }

    public Task<IReadOnlyList<MercadoPublicoTenderRawDto>> GetRawTendersAsync(
        MercadoPublicoQueryOptions? queryOptions = null,
        CancellationToken cancellationToken = default)
    {
        return Task.FromResult(_items);
    }

    public Task<MercadoPublicoTenderRawDto?> GetTenderByCodeAsync(
        string externalId,
        CancellationToken cancellationToken = default)
    {
        _detailsByCode.TryGetValue(externalId, out var detail);
        return Task.FromResult(detail);
    }

    public void ResetRateLimiter()
    {
    }
}
