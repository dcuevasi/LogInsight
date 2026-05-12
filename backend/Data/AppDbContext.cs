using LogInsight.Models;
using Microsoft.EntityFrameworkCore;

namespace LogInsight.Data;

public class AppDbContext : DbContext
{
    public AppDbContext(DbContextOptions<AppDbContext> options) : base(options)
    {
    }

    public DbSet<Tender> Tenders => Set<Tender>();
    public DbSet<IngestionAudit> IngestionAudits => Set<IngestionAudit>();
    public DbSet<IngestionErrorLog> IngestionErrorLogs => Set<IngestionErrorLog>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.Entity<Tender>(entity =>
        {
            entity.ToTable("tenders");

            entity.HasKey(t => t.Id);

            entity.Property(t => t.ExternalId)
                .HasColumnName("external_id")
                .IsRequired()
                .HasMaxLength(100);

            entity.Property(t => t.Title)
                .HasColumnName("title")
                .IsRequired()
                .HasMaxLength(500);

            entity.Property(t => t.Organization)
                .HasColumnName("organization")
                .IsRequired()
                .HasMaxLength(300);

            entity.Property(t => t.Amount)
                .HasColumnName("amount")
                .HasPrecision(18, 2);

            entity.Property(t => t.Status)
                .HasColumnName("status")
                .IsRequired()
                .HasMaxLength(100);

            entity.Property(t => t.PublishedDate)
                .HasColumnName("published_date")
                .IsRequired();

            entity.Property(t => t.CreatedAt)
                .HasColumnName("created_at")
                .IsRequired();

            // Evita duplicar licitaciones al ingerir varias veces.
            entity.HasIndex(t => t.ExternalId).IsUnique();
        });

        // Configuración para IngestionAudit
        modelBuilder.Entity<IngestionAudit>(entity =>
        {
            entity.ToTable("ingestion_audits");

            entity.HasKey(a => a.Id);

            entity.Property(a => a.Status)
                .HasColumnName("status")
                .IsRequired()
                .HasMaxLength(50);

            entity.Property(a => a.IngestionStartedAt)
                .HasColumnName("ingestion_started_at")
                .IsRequired();

            entity.Property(a => a.IngestionEndedAt)
                .HasColumnName("ingestion_ended_at");

            entity.Property(a => a.TotalRequested)
                .HasColumnName("total_requested");

            entity.Property(a => a.TotalInserted)
                .HasColumnName("total_inserted");

            entity.Property(a => a.TotalFailed)
                .HasColumnName("total_failed");

            entity.Property(a => a.TotalSkipped)
                .HasColumnName("total_skipped");

            entity.Property(a => a.FailureReasonsJson)
                .HasColumnName("failure_reasons_json")
                .HasColumnType("jsonb");

            entity.Property(a => a.RawErrorsLog)
                .HasColumnName("raw_errors_log")
                .HasColumnType("text");

            entity.Property(a => a.DurationSeconds)
                .HasColumnName("duration_seconds");

            entity.Property(a => a.CreatedAt)
                .HasColumnName("created_at")
                .IsRequired();

            // Index para búsquedas rápidas de auditorías recientes
            entity.HasIndex(a => a.IngestionStartedAt).IsDescending();

            // Relación con ErrorLogs
            entity.HasMany(a => a.ErrorLogs)
                .WithOne(e => e.IngestionAudit)
                .HasForeignKey(e => e.IngestionAuditId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        // Configuración para IngestionErrorLog
        modelBuilder.Entity<IngestionErrorLog>(entity =>
        {
            entity.ToTable("ingestion_error_logs");

            entity.HasKey(e => e.Id);

            entity.Property(e => e.IngestionAuditId)
                .HasColumnName("ingestion_audit_id")
                .IsRequired();

            entity.Property(e => e.ErrorCode)
                .HasColumnName("error_code")
                .IsRequired()
                .HasMaxLength(50);

            entity.Property(e => e.ErrorMessage)
                .HasColumnName("error_message")
                .IsRequired()
                .HasColumnType("text");

            entity.Property(e => e.FailedDataJson)
                .HasColumnName("failed_data_json")
                .HasColumnType("jsonb");

            entity.Property(e => e.Retryable)
                .HasColumnName("retryable");

            entity.Property(e => e.AttemptCount)
                .HasColumnName("attempt_count");

            entity.Property(e => e.CreatedAt)
                .HasColumnName("created_at")
                .IsRequired();

            // Index para búsquedas por tipo de error
            entity.HasIndex(e => e.ErrorCode);

            // Index para buscar errores de una auditoría
            entity.HasIndex(e => e.IngestionAuditId);
        });
    }
}