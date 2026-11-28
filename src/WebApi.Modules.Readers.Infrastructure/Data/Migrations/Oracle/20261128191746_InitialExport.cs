using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace soft.square.net.WebApi.Modules.Readers.Infrastructure.Data.Migrations.Oracle
{
    /// <inheritdoc />
    public partial class InitialExport : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "readers_BreakingSends",
                columns: table => new
                {
                    Id = table.Column<int>(type: "NUMBER(10)", nullable: false)
                        .Annotation("Oracle:Identity", "START WITH 1 INCREMENT BY 1"),
                    TenantId = table.Column<string>(type: "NVARCHAR2(64)", maxLength: 64, nullable: false),
                    SendId = table.Column<Guid>(type: "RAW(16)", nullable: false),
                    PostId = table.Column<int>(type: "NUMBER(10)", nullable: false),
                    PublicId = table.Column<string>(type: "NVARCHAR2(64)", maxLength: 64, nullable: false),
                    Culture = table.Column<string>(type: "NVARCHAR2(35)", maxLength: 35, nullable: false),
                    Title = table.Column<string>(type: "NVARCHAR2(1000)", maxLength: 1000, nullable: false),
                    Url = table.Column<string>(type: "NVARCHAR2(1000)", maxLength: 1000, nullable: false),
                    SentById = table.Column<string>(type: "NVARCHAR2(128)", maxLength: 128, nullable: false),
                    SentBy = table.Column<string>(type: "NVARCHAR2(256)", maxLength: 256, nullable: false),
                    SentAt = table.Column<DateTimeOffset>(type: "TIMESTAMP(7) WITH TIME ZONE", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_readers_BreakingSends", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "readers_integration_inbox",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "RAW(16)", nullable: false),
                    Type = table.Column<string>(type: "NVARCHAR2(200)", maxLength: 200, nullable: false),
                    Source = table.Column<string>(type: "NVARCHAR2(100)", maxLength: 100, nullable: false),
                    ProcessedAt = table.Column<DateTimeOffset>(type: "TIMESTAMP(7) WITH TIME ZONE", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_readers_integration_inbox", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "readers_integration_outbox",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "RAW(16)", nullable: false),
                    Type = table.Column<string>(type: "NVARCHAR2(200)", maxLength: 200, nullable: false),
                    TenantId = table.Column<string>(type: "NVARCHAR2(64)", maxLength: 64, nullable: false),
                    Envelope = table.Column<string>(type: "NVARCHAR2(2000)", nullable: false),
                    OccurredAt = table.Column<DateTimeOffset>(type: "TIMESTAMP(7) WITH TIME ZONE", nullable: false),
                    SentAt = table.Column<DateTimeOffset>(type: "TIMESTAMP(7) WITH TIME ZONE", nullable: true),
                    Attempts = table.Column<int>(type: "NUMBER(10)", nullable: false),
                    LastError = table.Column<string>(type: "NVARCHAR2(1000)", maxLength: 1000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_readers_integration_outbox", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "readers_PostExports",
                columns: table => new
                {
                    Id = table.Column<int>(type: "NUMBER(10)", nullable: false)
                        .Annotation("Oracle:Identity", "START WITH 1 INCREMENT BY 1"),
                    TenantId = table.Column<string>(type: "NVARCHAR2(64)", maxLength: 64, nullable: false),
                    PostId = table.Column<int>(type: "NUMBER(10)", nullable: false),
                    PublicId = table.Column<string>(type: "NVARCHAR2(64)", maxLength: 64, nullable: true),
                    Status = table.Column<int>(type: "NUMBER(10)", nullable: false),
                    Title = table.Column<string>(type: "NVARCHAR2(300)", maxLength: 300, nullable: true),
                    Permalink = table.Column<string>(type: "NVARCHAR2(600)", maxLength: 600, nullable: true),
                    UnitId = table.Column<Guid>(type: "RAW(16)", nullable: true),
                    CategoriesJson = table.Column<string>(type: "NVARCHAR2(2000)", nullable: true),
                    CulturesJson = table.Column<string>(type: "NVARCHAR2(2000)", nullable: true),
                    LastVersion = table.Column<long>(type: "NUMBER(19)", nullable: false),
                    LastExportedAt = table.Column<DateTimeOffset>(type: "TIMESTAMP(7) WITH TIME ZONE", nullable: true),
                    AnnouncedVersion = table.Column<int>(type: "NUMBER(10)", nullable: false),
                    RedirectsJson = table.Column<string>(type: "NVARCHAR2(2000)", nullable: true),
                    RemovalReason = table.Column<string>(type: "NVARCHAR2(16)", maxLength: 16, nullable: true),
                    SentReason = table.Column<string>(type: "NVARCHAR2(16)", maxLength: 16, nullable: true),
                    Pending = table.Column<bool>(type: "BOOLEAN", nullable: false),
                    Priority = table.Column<int>(type: "NUMBER(10)", nullable: false),
                    RequestedAt = table.Column<DateTimeOffset>(type: "TIMESTAMP(7) WITH TIME ZONE", nullable: false),
                    NextAttemptAt = table.Column<DateTimeOffset>(type: "TIMESTAMP(7) WITH TIME ZONE", nullable: false),
                    Attempts = table.Column<int>(type: "NUMBER(10)", nullable: false),
                    LastError = table.Column<string>(type: "NVARCHAR2(1000)", maxLength: 1000, nullable: true),
                    Warnings = table.Column<string>(type: "NVARCHAR2(1000)", maxLength: 1000, nullable: true),
                    Token = table.Column<int>(type: "NUMBER(10)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_readers_PostExports", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "readers_ResyncRuns",
                columns: table => new
                {
                    Id = table.Column<int>(type: "NUMBER(10)", nullable: false)
                        .Annotation("Oracle:Identity", "START WITH 1 INCREMENT BY 1"),
                    TenantId = table.Column<string>(type: "NVARCHAR2(64)", maxLength: 64, nullable: false),
                    StartedBy = table.Column<string>(type: "NVARCHAR2(128)", maxLength: 128, nullable: false),
                    StartedAt = table.Column<DateTimeOffset>(type: "TIMESTAMP(7) WITH TIME ZONE", nullable: false),
                    Cursor = table.Column<long>(type: "NUMBER(19)", nullable: false),
                    Queued = table.Column<int>(type: "NUMBER(10)", nullable: false),
                    Scanning = table.Column<bool>(type: "BOOLEAN", nullable: false),
                    ScanFinishedAt = table.Column<DateTimeOffset>(type: "TIMESTAMP(7) WITH TIME ZONE", nullable: true),
                    Problem = table.Column<string>(type: "NVARCHAR2(1000)", maxLength: 1000, nullable: true),
                    Token = table.Column<int>(type: "NUMBER(10)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_readers_ResyncRuns", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "readers_SiteSettings",
                columns: table => new
                {
                    Id = table.Column<int>(type: "NUMBER(10)", nullable: false)
                        .Annotation("Oracle:Identity", "START WITH 1 INCREMENT BY 1"),
                    TenantId = table.Column<string>(type: "NVARCHAR2(64)", maxLength: 64, nullable: false),
                    ValuesJson = table.Column<string>(type: "NVARCHAR2(2000)", nullable: false),
                    UpdatedBy = table.Column<string>(type: "NVARCHAR2(128)", maxLength: 128, nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "TIMESTAMP(7) WITH TIME ZONE", nullable: false),
                    Version = table.Column<int>(type: "NUMBER(10)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_readers_SiteSettings", x => x.Id);
                });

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
