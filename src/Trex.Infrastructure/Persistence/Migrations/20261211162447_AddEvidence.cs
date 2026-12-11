using System;

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1861

namespace Trex.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddEvidence : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "evidence_blobs",
                columns: table => new
                {
                    tenant_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    sha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    ciphertext = table.Column<byte[]>(type: "bytea", nullable: false),
                    key_id = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    plaintext_length = table.Column<long>(type: "bigint", nullable: false),
                    created_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_evidence_blobs", x => new { x.tenant_id, x.sha256 });
                });

            migrationBuilder.CreateTable(
                name: "evidence_records",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    engagement_id = table.Column<Guid>(type: "uuid", nullable: false),
                    worker_id = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    tool_id = table.Column<Guid>(type: "uuid", nullable: false),
                    tool_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    tool_version = table.Column<int>(type: "integer", nullable: false),
                    action_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    correlation_id = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    target_host = table.Column<string>(type: "character varying(253)", maxLength: 253, nullable: false),
                    target_port = table.Column<int>(type: "integer", nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    failure_reason = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    request_content_type = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    request_sha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    request_length = table.Column<long>(type: "bigint", nullable: true),
                    request_key_id = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    request_status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    request_redaction_summary = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    response_content_type = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    response_sha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    response_length = table.Column<long>(type: "bigint", nullable: true),
                    response_key_id = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    response_status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    response_redaction_summary = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    labels_json = table.Column<string>(type: "text", nullable: false),
                    captured_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_evidence_records", x => new { x.tenant_id, x.id });
                });

            migrationBuilder.CreateIndex(
                name: "ix_evidence_records_tenant_engagement_time",
                table: "evidence_records",
                columns: new[] { "tenant_id", "engagement_id", "captured_at_utc" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "evidence_blobs");

            migrationBuilder.DropTable(
                name: "evidence_records");
        }
    }
}