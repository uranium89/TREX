using System;

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Trex.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddPlannerPlansAndIntents : Migration
    {
        private static readonly string[] TenantEngagementStatusColumns = ["tenant_id", "engagement_id", "status"];
        private static readonly string[] TenantEngagementDedupColumns = ["tenant_id", "engagement_id", "dedup_key"];
        private static readonly string[] TenantEngagementPlanColumns = ["tenant_id", "engagement_id", "plan_key"];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "intents",
                columns: table => new
                {
                    tenant_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    engagement_id = table.Column<Guid>(type: "uuid", nullable: false),
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    plan_id = table.Column<Guid>(type: "uuid", nullable: false),
                    dedup_key = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    goal = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    target_host = table.Column<string>(type: "character varying(253)", maxLength: 253, nullable: true),
                    target_port = table.Column<int>(type: "integer", nullable: true),
                    action_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    action_class = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                    rationale = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    policy_outcome = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    attempts = table.Column<int>(type: "integer", nullable: false),
                    claimed_by = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    claimed_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    created_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    revision = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_intents", x => new { x.tenant_id, x.engagement_id, x.id });
                });

            migrationBuilder.CreateTable(
                name: "plans",
                columns: table => new
                {
                    tenant_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    engagement_id = table.Column<Guid>(type: "uuid", nullable: false),
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    plan_key = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    goal = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    graph_version = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    rationale = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                    model_provider = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    created_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_plans", x => new { x.tenant_id, x.engagement_id, x.id });
                });

            migrationBuilder.CreateIndex(
                name: "ix_intents_tenant_status",
                table: "intents",
                columns: TenantEngagementStatusColumns);

            migrationBuilder.CreateIndex(
                name: "ux_intents_tenant_dedup",
                table: "intents",
                columns: TenantEngagementDedupColumns,
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ux_plans_tenant_key",
                table: "plans",
                columns: TenantEngagementPlanColumns,
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "intents");

            migrationBuilder.DropTable(
                name: "plans");
        }
    }
}