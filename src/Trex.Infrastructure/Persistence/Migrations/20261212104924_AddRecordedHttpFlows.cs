using System;

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Trex.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddRecordedHttpFlows : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "recorded_http_flows",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    engagement_id = table.Column<Guid>(type: "uuid", nullable: false),
                    source = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    timestamp_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    host = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    method = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    url = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                    path = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    status_code = table.Column<int>(type: "integer", nullable: false),
                    content_type = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    response_size_bytes = table.Column<long>(type: "bigint", nullable: false),
                    redacted_request_headers = table.Column<string>(type: "character varying(8000)", maxLength: 8000, nullable: false),
                    redacted_request_body_preview = table.Column<string>(type: "character varying(4096)", maxLength: 4096, nullable: false),
                    redacted_response_headers = table.Column<string>(type: "character varying(8000)", maxLength: 8000, nullable: false),
                    redacted_response_body_preview = table.Column<string>(type: "character varying(4096)", maxLength: 4096, nullable: false),
                    evidence_id = table.Column<Guid>(type: "uuid", nullable: true),
                    sha256_hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_recorded_http_flows", x => new { x.tenant_id, x.id });
                });

            migrationBuilder.CreateIndex(
                name: "ix_http_flows_tenant_engagement_time",
                table: "recorded_http_flows",
                columns: new[] { "tenant_id", "engagement_id", "timestamp_utc" });

            migrationBuilder.CreateIndex(
                name: "ix_http_flows_tenant_host",
                table: "recorded_http_flows",
                columns: new[] { "tenant_id", "host" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "recorded_http_flows");
        }
    }
}