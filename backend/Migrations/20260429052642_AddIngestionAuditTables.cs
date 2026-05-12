using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace LogInsight.Migrations
{
    /// <inheritdoc />
    public partial class AddIngestionAuditTables : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ingestion_audits",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ingestion_started_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    ingestion_ended_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    status = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    total_requested = table.Column<int>(type: "integer", nullable: false),
                    total_inserted = table.Column<int>(type: "integer", nullable: false),
                    total_failed = table.Column<int>(type: "integer", nullable: false),
                    total_skipped = table.Column<int>(type: "integer", nullable: false),
                    failure_reasons_json = table.Column<string>(type: "jsonb", nullable: true),
                    raw_errors_log = table.Column<string>(type: "text", nullable: true),
                    duration_seconds = table.Column<double>(type: "double precision", nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ingestion_audits", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "ingestion_error_logs",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ingestion_audit_id = table.Column<int>(type: "integer", nullable: false),
                    error_code = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    error_message = table.Column<string>(type: "text", nullable: false),
                    failed_data_json = table.Column<string>(type: "jsonb", nullable: true),
                    retryable = table.Column<bool>(type: "boolean", nullable: false),
                    attempt_count = table.Column<int>(type: "integer", nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ingestion_error_logs", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ingestion_error_logs_ingestion_audits_ingestion_audit_id",
                        column: x => x.ingestion_audit_id,
                        principalTable: "ingestion_audits",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ingestion_audits_ingestion_started_at",
                table: "ingestion_audits",
                column: "ingestion_started_at",
                descending: new bool[0]);

            migrationBuilder.CreateIndex(
                name: "IX_ingestion_error_logs_error_code",
                table: "ingestion_error_logs",
                column: "error_code");

            migrationBuilder.CreateIndex(
                name: "IX_ingestion_error_logs_ingestion_audit_id",
                table: "ingestion_error_logs",
                column: "ingestion_audit_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ingestion_error_logs");

            migrationBuilder.DropTable(
                name: "ingestion_audits");
        }
    }
}
