using System;

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Trex.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddExecutionTraces : Migration
    {
        private static readonly string[] TenantEngagementCreatedColumns = ["tenant_id", "engagement_id", "created_at_utc"];
        private static readonly string[] TenantEngagementIntentColumns = ["tenant_id", "engagement_id", "intent_id"];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "execution_traces",
                columns: table => new
                {
                    tenant_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    engagement_id = table.Column<Guid>(type: "uuid", nullable: false),
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    intent_id = table.Column<Guid>(type: "uuid", nullable: true),
                    worker_id = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    tool_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    source = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    outcome = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    content = table.Column<string>(type: "text", nullable: false),
                    provenance = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    truncated = table.Column<bool>(type: "boolean", nullable: false),
                    created_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    expires_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_execution_traces", x => new { x.tenant_id, x.engagement_id, x.id });
                });

            migrationBuilder.CreateIndex(
                name: "ix_execution_traces_engagement_created",
                table: "execution_traces",
                columns: TenantEngagementCreatedColumns);

            migrationBuilder.CreateIndex(
                name: "ix_execution_traces_intent",
                table: "execution_traces",
                columns: TenantEngagementIntentColumns);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "execution_traces");
        }
    }
}