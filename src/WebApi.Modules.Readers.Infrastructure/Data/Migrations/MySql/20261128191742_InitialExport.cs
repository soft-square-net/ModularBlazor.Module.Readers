using System;
using Microsoft.EntityFrameworkCore.Migrations;
using MySql.EntityFrameworkCore.Metadata;

#nullable disable

namespace soft.square.net.WebApi.Modules.Readers.Infrastructure.Data.Migrations.MySql
{
    /// <inheritdoc />
    public partial class InitialExport : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterDatabase()
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "readers_BreakingSends",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("MySQL:ValueGenerationStrategy", MySQLValueGenerationStrategy.IdentityColumn),
                    TenantId = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false),
                    SendId = table.Column<Guid>(type: "char(36)", nullable: false),
                    PostId = table.Column<int>(type: "int", nullable: false),
                    PublicId = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false),
                    Culture = table.Column<string>(type: "varchar(35)", maxLength: 35, nullable: false),
                    Title = table.Column<string>(type: "varchar(1000)", maxLength: 1000, nullable: false),
                    Url = table.Column<string>(type: "varchar(1000)", maxLength: 1000, nullable: false),
                    SentById = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: false),
                    SentBy = table.Column<string>(type: "varchar(256)", maxLength: 256, nullable: false),
                    SentAt = table.Column<DateTime>(type: "datetime(6)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_readers_BreakingSends", x => x.Id);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "readers_integration_inbox",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "char(36)", nullable: false),
                    Type = table.Column<string>(type: "varchar(200)", maxLength: 200, nullable: false),
                    Source = table.Column<string>(type: "varchar(100)", maxLength: 100, nullable: false),
                    ProcessedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_readers_integration_inbox", x => x.Id);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "readers_integration_outbox",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "char(36)", nullable: false),
                    Type = table.Column<string>(type: "varchar(200)", maxLength: 200, nullable: false),
                    TenantId = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false),
                    Envelope = table.Column<string>(type: "longtext", nullable: false),
                    OccurredAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    SentAt = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    Attempts = table.Column<int>(type: "int", nullable: false),
                    LastError = table.Column<string>(type: "varchar(1000)", maxLength: 1000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_readers_integration_outbox", x => x.Id);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "readers_PostExports",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("MySQL:ValueGenerationStrategy", MySQLValueGenerationStrategy.IdentityColumn),
                    TenantId = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false),
                    PostId = table.Column<int>(type: "int", nullable: false),
                    PublicId = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: true),
                    Status = table.Column<int>(type: "int", nullable: false),
                    Title = table.Column<string>(type: "varchar(300)", maxLength: 300, nullable: true),
                    Permalink = table.Column<string>(type: "varchar(600)", maxLength: 600, nullable: true),
                    UnitId = table.Column<Guid>(type: "char(36)", nullable: true),
                    CategoriesJson = table.Column<string>(type: "longtext", nullable: true),
                    CulturesJson = table.Column<string>(type: "longtext", nullable: true),
                    LastVersion = table.Column<long>(type: "bigint", nullable: false),
                    LastExportedAt = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    AnnouncedVersion = table.Column<int>(type: "int", nullable: false),
                    RedirectsJson = table.Column<string>(type: "longtext", nullable: true),
                    RemovalReason = table.Column<string>(type: "varchar(16)", maxLength: 16, nullable: true),
                    SentReason = table.Column<string>(type: "varchar(16)", maxLength: 16, nullable: true),
                    Pending = table.Column<bool>(type: "tinyint(1)", nullable: false),
                    Priority = table.Column<int>(type: "int", nullable: false),
                    RequestedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    NextAttemptAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    Attempts = table.Column<int>(type: "int", nullable: false),
                    LastError = table.Column<string>(type: "varchar(1000)", maxLength: 1000, nullable: true),
                    Warnings = table.Column<string>(type: "varchar(1000)", maxLength: 1000, nullable: true),
                    Token = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_readers_PostExports", x => x.Id);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "readers_ResyncRuns",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("MySQL:ValueGenerationStrategy", MySQLValueGenerationStrategy.IdentityColumn),
                    TenantId = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false),
                    StartedBy = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: false),
                    StartedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    Cursor = table.Column<long>(type: "bigint", nullable: false),
                    Queued = table.Column<int>(type: "int", nullable: false),
                    Scanning = table.Column<bool>(type: "tinyint(1)", nullable: false),
                    ScanFinishedAt = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    Problem = table.Column<string>(type: "varchar(1000)", maxLength: 1000, nullable: true),
                    Token = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_readers_ResyncRuns", x => x.Id);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "readers_SiteSettings",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("MySQL:ValueGenerationStrategy", MySQLValueGenerationStrategy.IdentityColumn),
                    TenantId = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false),
                    ValuesJson = table.Column<string>(type: "longtext", nullable: false),
                    UpdatedBy = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    Version = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_readers_SiteSettings", x => x.Id);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateIndex(
                name: "IX_readers_BreakingSends_TenantId",
                table: "readers_BreakingSends",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_readers_BreakingSends_TenantId_PostId",
                table: "readers_BreakingSends",
                columns: new[] { "TenantId", "PostId" });

            migrationBuilder.CreateIndex(
                name: "IX_readers_integration_inbox_ProcessedAt",
                table: "readers_integration_inbox",
                column: "ProcessedAt");

            migrationBuilder.CreateIndex(
                name: "IX_readers_integration_outbox_SentAt_OccurredAt",
                table: "readers_integration_outbox",
                columns: new[] { "SentAt", "OccurredAt" });

            migrationBuilder.CreateIndex(
                name: "IX_readers_PostExports_TenantId",
                table: "readers_PostExports",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_readers_PostExports_TenantId_Pending_Priority_NextAttemptAt",
                table: "readers_PostExports",
                columns: new[] { "TenantId", "Pending", "Priority", "NextAttemptAt" });

            migrationBuilder.CreateIndex(
                name: "IX_readers_PostExports_TenantId_PostId",
                table: "readers_PostExports",
                columns: new[] { "TenantId", "PostId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_readers_PostExports_TenantId_RequestedAt",
                table: "readers_PostExports",
                columns: new[] { "TenantId", "RequestedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_readers_PostExports_TenantId_UnitId",
                table: "readers_PostExports",
                columns: new[] { "TenantId", "UnitId" });

            migrationBuilder.CreateIndex(
                name: "IX_readers_ResyncRuns_TenantId",
                table: "readers_ResyncRuns",
                column: "TenantId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_readers_SiteSettings_TenantId",
                table: "readers_SiteSettings",
                column: "TenantId",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "readers_BreakingSends");

            migrationBuilder.DropTable(
                name: "readers_integration_inbox");

            migrationBuilder.DropTable(
                name: "readers_integration_outbox");

            migrationBuilder.DropTable(
                name: "readers_PostExports");

            migrationBuilder.DropTable(
                name: "readers_ResyncRuns");

            migrationBuilder.DropTable(
                name: "readers_SiteSettings");
        }
    }
}
