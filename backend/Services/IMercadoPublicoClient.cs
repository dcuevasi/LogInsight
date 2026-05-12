using LogInsight.Models;

namespace LogInsight.Services;

public interface IMercadoPublicoClient
{
    Task<IReadOnlyList<MercadoPublicoTenderRawDto>> GetRawTendersAsync(
        MercadoPublicoQueryOptions? queryOptions = null,
        CancellationToken cancellationToken = default);

    Task<MercadoPublicoTenderRawDto?> GetTenderByCodeAsync(
        string externalId,
        CancellationToken cancellationToken = default);

    void ResetRateLimiter();
}
