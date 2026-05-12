using System.Collections.Concurrent;
using LogInsight.Models;

namespace LogInsight.Services;

public class ExportJobStore
{
    private readonly ConcurrentDictionary<string, ExportJob> _jobs = new();
    private readonly TimeSpan _cleanupAge = TimeSpan.FromHours(1);
    private DateTime _lastCleanup = DateTime.UtcNow;

    public ExportJob Create(string? fecha, string? estado)
    {
        var job = new ExportJob
        {
            JobId = Guid.NewGuid().ToString("N")[..12],
            Fecha = fecha,
            Estado = estado,
        };

        _jobs[job.JobId] = job;
        CleanupIfNeeded();
        return job;
    }

    public ExportJob? Get(string jobId)
    {
        _jobs.TryGetValue(jobId, out var job);
        return job;
    }

    public void Delete(string jobId)
    {
        var job = Get(jobId);
        if (job?.FilePath is not null && File.Exists(job.FilePath))
        {
            try { File.Delete(job.FilePath); } catch { }
        }
        _jobs.TryRemove(jobId, out _);
    }

    private void CleanupIfNeeded()
    {
        if ((DateTime.UtcNow - _lastCleanup).TotalMinutes < 10) return;
        _lastCleanup = DateTime.UtcNow;

        var expired = _jobs
            .Where(kv => DateTime.UtcNow - kv.Value.CreatedAt > _cleanupAge)
            .Select(kv => kv.Key)
            .ToList();

        foreach (var key in expired)
        {
            Delete(key);
        }
    }
}
