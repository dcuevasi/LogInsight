using FluentAssertions;
using LogInsight.Data;
using LogInsight.Models;
using LogInsight.Repositories;
using LogInsight.Services;
using LogInsight.Tests.TestDoubles;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace LogInsight.Tests.Integration;

public class ApiIntegrationTests
{
    [Fact]
    public async Task Ingest_ThenQueryTenders_ShouldReturnInsertedData()
    {
        await using var db = BuildDbContext();
        var stubClient = new StubMercadoPublicoClient(new List<MercadoPublicoTenderRawDto>
        {
            new()
            {
                ExternalId = "INT-001",
                Title = "Licitacion Integracion",
                Organization = "Org Integracion",
                AmountRaw = "5000",
                Status = "PUBLICADA",
                PublishedDateRaw = "2026-04-01T10:00:00Z"
            }
        });

        var ingestionService = new TenderIngestionService(stubClient, db, NullLogger<TenderIngestionService>.Instance, DefaultApiOptions());
        var tenderRepository = new TenderRepository(db);

        var result = await ingestionService.IngestAsync();
        var tenders = await tenderRepository.GetAsync(null, null, null);

        result.Inserted.Should().Be(1);
        tenders.Should().HaveCount(1);
        tenders[0].Title.Should().Be("Licitacion Integracion");
        tenders[0].Organization.Should().Be("Org Integracion");
    }

    [Fact]
    public async Task Ingest_ThenMetricsAverage_ShouldReturnComputedAggregate()
    {
        await using var db = BuildDbContext();
        var stubClient = new StubMercadoPublicoClient(new List<MercadoPublicoTenderRawDto>
        {
            new() { ExternalId = "M-1", Title = "T1", Organization = "Org", AmountRaw = "100", Status = "PUBLICADA", PublishedDateRaw = "2026-04-01T10:00:00Z" },
            new() { ExternalId = "M-2", Title = "T2", Organization = "Org", AmountRaw = "300", Status = "PUBLICADA", PublishedDateRaw = "2026-04-01T11:00:00Z" }
        });

        var ingestionService = new TenderIngestionService(stubClient, db, NullLogger<TenderIngestionService>.Instance, DefaultApiOptions());
        var metricsRepository = new MetricsRepository(db);

        var result = await ingestionService.IngestAsync();
        var avg = await metricsRepository.GetAverageAmountAsync();

        result.Inserted.Should().Be(2);
        avg.TotalCount.Should().Be(2);
        avg.AverageAmount.Should().Be(200);
        avg.MinAmount.Should().Be(100);
        avg.MaxAmount.Should().Be(300);
    }

    private static AppDbContext BuildDbContext()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase($"it-db-{Guid.NewGuid()}")
            .Options;

        return new AppDbContext(options);
    }

    private static IOptions<MercadoPublicoApiOptions> DefaultApiOptions() =>
        Options.Create(new MercadoPublicoApiOptions());
}
