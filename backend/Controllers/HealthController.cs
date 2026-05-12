using LogInsight.Data;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace LogInsight.Controllers;

[ApiController]
[Route("health")]
public class HealthController : ControllerBase
{
    private readonly AppDbContext _dbContext;

    public HealthController(AppDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    [HttpGet]
    public async Task<IActionResult> Get(CancellationToken cancellationToken)
    {
        bool dbOk;
        try
        {
            await _dbContext.Database.CanConnectAsync(cancellationToken);
            dbOk = true;
        }
        catch
        {
            dbOk = false;
        }

        var lastIngestion = await _dbContext.IngestionAudits
            .OrderByDescending(a => a.IngestionStartedAt)
            .Select(a => new { a.IngestionEndedAt, a.Status })
            .FirstOrDefaultAsync(cancellationToken);

        return Ok(new
        {
            status = dbOk ? "healthy" : "degraded",
            database = dbOk ? "connected" : "unreachable",
            lastIngestion = lastIngestion?.IngestionEndedAt,
            lastIngestionStatus = lastIngestion?.Status
        });
    }
}
