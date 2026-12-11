using System;

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Trex.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddTokenTurnBudgets : Migration
    {
        private static readonly string[] TenantEngagementColumns = ["tenant_id", "engagement_id"];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "llm_budget_policies",
                columns: table => new
                {
                    tenant_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    engagement_id = table.Column<Guid>(type: "uuid", nullable: false),
                    engagement_token_cap = table.Column<long>(type: "bigint", nullable: false),
                    engagement_turn_cap = table.Column<long>(type: "bigint", nullable: false),
                    worker_token_cap = table.Column<long>(type: "bigint", nullable: false),
                    worker_turn_cap = table.Column<long>(type: "bigint", nullable: false),
                    wrap_up_threshold_percent = table.Column<int>(type: "integer", nullable: false),
                    revision = table.Column<long>(type: "bigint", nullable: false),
                    updated_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_by = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_llm_budget_policies", x => new { x.tenant_id, x.engagement_id });
                });

            migrationBuilder.CreateTable(
                name: "llm_budget_reservations",
                columns: table => new
                {
                    tenant_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    engagement_id = table.Column<Guid>(type: "uuid", nullable: false),
                    worker_id = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    intent_id = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    estimated_tokens = table.Column<long>(type: "bigint", nullable: false),
                    actual_tokens = table.Column<long>(type: "bigint", nullable: true),
                    is_estimated = table.Column<bool>(type: "boolean", nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    reserved_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    reconciled_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_llm_budget_reservations", x => new { x.tenant_id, x.id });
                });

            migrationBuilder.CreateTable(
                name: "llm_budget_usage",
                columns: table => new
                {
                    tenant_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    engagement_id = table.Column<Guid>(type: "uuid", nullable: false),
                    scope = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    worker_id = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    token_cap = table.Column<long>(type: "bigint", nullable: false),
                    turn_cap = table.Column<long>(type: "bigint", nullable: false),
                    tokens_used = table.Column<long>(type: "bigint", nullable: false),
                    turns_used = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_llm_budget_usage", x => new { x.tenant_id, x.engagement_id, x.scope, x.worker_id });
                });

            migrationBuilder.CreateIndex(
                name: "ix_llm_budget_reservations_engagement",
                table: "llm_budget_reservations",
                columns: TenantEngagementColumns);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "llm_budget_policies");

            migrationBuilder.DropTable(
                name: "llm_budget_reservations");

            migrationBuilder.DropTable(
                name: "llm_budget_usage");
        }
    }
}