using FluentAssertions;
using LogInsight.Data;
using LogInsight.Models;
using LogInsight.Services;
using LogInsight.Tests.TestDoubles;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace LogInsight.Tests.Unit;

public class TenderIngestionServiceTests
{
    [Fact]
    public async Task IngestAsync_ShouldInsertValidRows()
    {
        var db = BuildDbContext();
        var stubClient = new StubMercadoPublicoClient(new List<MercadoPublicoTenderRawDto>
        {
            new()
            {
                ExternalId = "A-001",
                Title = "Licitacion A",
                Organization = "Org A",
                AmountRaw = "1500.25",
                Status = "PUBLICADA",
                PublishedDateRaw = "2026-04-01T12:00:00Z"
            },
            new()
            {
                ExternalId = "A-002",
                Title = "Licitacion B",
                Organization = "Org B",
                AmountRaw = "2000",
                Status = "CERRADA",
                PublishedDateRaw = "2026-04-01T15:00:00Z"
            }
        });

        var sut = new TenderIngestionService(stubClient, db, NullLogger<TenderIngestionService>.Instance, DefaultApiOptions());

        var result = await sut.IngestAsync();

        result.Fetched.Should().Be(2);
        result.Inserted.Should().Be(2);
        result.SkippedDuplicates.Should().Be(0);
        result.SkippedInvalid.Should().Be(0);
        (await db.Tenders.CountAsync()).Should().Be(2);
    }

    [Fact]
    public async Task IngestAsync_ShouldSkipDuplicateExternalId()
    {
        var db = BuildDbContext();
        db.Tenders.Add(new Tender
        {
            ExternalId = "DUP-001",
            Title = "Seed",
            Organization = "Org",
            Amount = 10,
            Status = "PUBLICADA",
            PublishedDate = DateTime.UtcNow,
            CreatedAt = DateTime.UtcNow
        });
        await db.SaveChangesAsync();

        var stubClient = new StubMercadoPublicoClient(new List<MercadoPublicoTenderRawDto>
        {
            new()
            {
                ExternalId = "DUP-001",
                Title = "Duplicada",
                Organization = "Org",
                AmountRaw = "100",
                Status = "PUBLICADA",
                PublishedDateRaw = "2026-04-01T00:00:00Z"
            }
        });

        var sut = new TenderIngestionService(stubClient, db, NullLogger<TenderIngestionService>.Instance, DefaultApiOptions());
        var result = await sut.IngestAsync();

        result.Inserted.Should().Be(0);
        result.SkippedDuplicates.Should().Be(1);
        (await db.Tenders.CountAsync()).Should().Be(1);
    }

    [Fact]
    public async Task IngestAsync_ShouldSkipRowsWithoutExternalId()
    {
        var db = BuildDbContext();
        var stubClient = new StubMercadoPublicoClient(new List<MercadoPublicoTenderRawDto>
        {
            new()
            {
                ExternalId = "   ",
                Title = "Sin ID",
                Organization = "Org",
                AmountRaw = "100",
                Status = "PUBLICADA",
                PublishedDateRaw = "2026-04-01T00:00:00Z"
            }
        });

        var sut = new TenderIngestionService(stubClient, db, NullLogger<TenderIngestionService>.Instance, DefaultApiOptions());
        var result = await sut.IngestAsync();

        result.Inserted.Should().Be(0);
        result.SkippedInvalid.Should().Be(1);
        (await db.Tenders.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task IngestAsync_ShouldEnrichExistingUnknownOrganization_WhenDuplicateArrives()
    {
        var db = BuildDbContext();
        db.Tenders.Add(new Tender
        {
            ExternalId = "ENR-001",
            Title = "Titulo Base",
            Organization = "ORGANIZACION_DESCONOCIDA",
            Amount = 0,
            Status = "PUBLICADA",
            PublishedDate = DateTime.UtcNow,
            CreatedAt = DateTime.UtcNow
        });
        await db.SaveChangesAsync();

        var listRows = new List<MercadoPublicoTenderRawDto>
        {
            new()
            {
                ExternalId = "ENR-001",
                Title = "Titulo Base",
                Organization = string.Empty,
                AmountRaw = "0",
                Status = "PUBLICADA",
                PublishedDateRaw = "2026-04-01T00:00:00Z"
            }
        };

        var detailByCode = new Dictionary<string, MercadoPublicoTenderRawDto>(StringComparer.OrdinalIgnoreCase)
        {
            ["ENR-001"] = new MercadoPublicoTenderRawDto
            {
                ExternalId = "ENR-001",
                Title = "Titulo Base",
                Organization = "Municipalidad de Prueba",
                AmountRaw = "450000",
                Status = "PUBLICADA",
                PublishedDateRaw = "2026-04-01T00:00:00Z"
            }
        };

        var stubClient = new StubMercadoPublicoClient(listRows, detailByCode);
        var sut = new TenderIngestionService(stubClient, db, NullLogger<TenderIngestionService>.Instance, DefaultApiOptions());

        var result = await sut.IngestAsync();

        result.Inserted.Should().Be(0);
        result.SkippedDuplicates.Should().Be(1);

        var updated = await db.Tenders.SingleAsync(t => t.ExternalId == "ENR-001");
        updated.Organization.Should().Be("Municipalidad de Prueba");
        updated.Amount.Should().Be(450000m);
    }

    [Fact]
    public async Task IngestAsync_ShouldReportUnknownOrganizationPercentage_PerRun()
    {
        var db = BuildDbContext();
        var stubClient = new StubMercadoPublicoClient(new List<MercadoPublicoTenderRawDto>
        {
            new()
            {
                ExternalId = "PCT-001",
                Title = "Con Organizacion",
                Organization = "Servicio de Salud Test",
                AmountRaw = "1000",
                Status = "PUBLICADA",
                PublishedDateRaw = "2026-04-01T12:00:00Z"
            },
            new()
            {
                ExternalId = "PCT-002",
                Title = "Sin Organizacion",
                Organization = "",
                AmountRaw = "2000",
                Status = "PUBLICADA",
                PublishedDateRaw = "2026-04-01T12:00:00Z"
            }
        });

        var sut = new TenderIngestionService(stubClient, db, NullLogger<TenderIngestionService>.Instance, DefaultApiOptions());

        var result = await sut.IngestAsync();

        result.OrganizationEvaluated.Should().Be(2);
        result.UnknownOrganizations.Should().Be(1);
        result.UnknownOrganizationPercentage.Should().Be(50m);
    }

    [Fact]
    public async Task GenerateDailyCsvAsync_ShouldReturnCsvWithHeaderAndRows()
    {
        var db = BuildDbContext();
        var stubClient = new StubMercadoPublicoClient(new List<MercadoPublicoTenderRawDto>
        {
            new()
            {
                ExternalId = "CSV-001",
                Title = "Titulo Uno",
                Organization = "Org Uno",
                AmountRaw = "1000",
                Status = "PUBLICADA",
                PublishedDateRaw = "2026-04-01T12:00:00Z"
            }
        });

        var sut = new TenderCsvService(stubClient, db, NullLogger<TenderCsvService>.Instance, DefaultApiOptions());

        var result = await sut.GenerateDailyCsvAsync();
        var csv = System.Text.Encoding.UTF8.GetString(result.Content);

        result.RowCount.Should().Be(1);
        result.UnknownOrganizations.Should().Be(0);
        csv.Should().Contain("external_id,title,organization,amount,status,published_date");
        csv.Should().Contain("CSV-001");
        csv.Should().Contain("Titulo Uno");
    }

    [Fact]
    public async Task GenerateDailyCsvAsync_ShouldHydrateDetailDataAndAnchorSelectedDate()
    {
        var db = BuildDbContext();
        var rawRows = new List<MercadoPublicoTenderRawDto>
        {
            new()
            {
                ExternalId = "DET-001",
                Title = "Titulo Resumen",
                Organization = string.Empty,
                AmountRaw = "0",
                Status = "ADJUDICADA",
                PublishedDateRaw = string.Empty
            }
        };

        var detailByCode = new Dictionary<string, MercadoPublicoTenderRawDto>(StringComparer.OrdinalIgnoreCase)
        {
            ["DET-001"] = new MercadoPublicoTenderRawDto
            {
                ExternalId = "DET-001",
                Title = "Titulo Resumen",
                Organization = "Servicio de Salud Test",
                AmountRaw = "123456",
                Status = "ADJUDICADA",
                PublishedDateRaw = "2026-03-13T10:30:00Z"
            }
        };

        var stubClient = new StubMercadoPublicoClient(rawRows, detailByCode);
        var sut = new TenderCsvService(stubClient, db, NullLogger<TenderCsvService>.Instance, DefaultApiOptions());

        var result = await sut.GenerateDailyCsvAsync(new MercadoPublicoQueryOptions("13032026", "adjudicada"));
        var csv = System.Text.Encoding.UTF8.GetString(result.Content);

        result.RowCount.Should().Be(1);
        csv.Should().Contain("Servicio de Salud Test");
        csv.Should().Contain(",123456,");
        csv.Should().Contain("2026-03-13T00:00:00Z");
    }

    [Fact]
    public async Task ImportAsync_ShouldInsertRowsFromValidCsv()
    {
        var db = BuildDbContext();
        var stubClient = new StubMercadoPublicoClient(Array.Empty<MercadoPublicoTenderRawDto>());
        var sut = new TenderCsvService(stubClient, db, NullLogger<TenderCsvService>.Instance, DefaultApiOptions());

        var csv = string.Join(Environment.NewLine, new[]
        {
            "external_id,title,organization,amount,status,published_date",
            "CSV-100,Titulo Importado,Org Importada,2500,PUBLICADA,2026-04-01T12:00:00Z",
            "CSV-101,Titulo Sin Organizacion,,3500,CERRADA,2026-04-01T12:30:00Z"
        });

        await using var stream = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(csv));

        var result = await sut.ImportAsync(stream);

        result.Success.Should().BeTrue();
        result.Inserted.Should().Be(2);
        result.UnknownOrganizations.Should().Be(1);
        result.UnknownOrganizationPercentage.Should().Be(50m);
        (await db.Tenders.CountAsync()).Should().Be(2);
    }

    private static AppDbContext BuildDbContext()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase($"db-{Guid.NewGuid()}")
            .Options;

        return new AppDbContext(options);
    }

    private static IOptions<MercadoPublicoApiOptions> DefaultApiOptions() =>
        Options.Create(new MercadoPublicoApiOptions());
}
