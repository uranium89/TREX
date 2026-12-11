using System;

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Trex.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddRulesOfEngagement : Migration
    {
        private static readonly string[] TenantEngagementStatusColumns = ["tenant_id", "engagement_id", "status"];
        private static readonly string[] TenantIdColumns = ["tenant_id", "id"];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "rules_of_engagement",
                columns: table => new
                {
                    tenant_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    engagement_id = table.Column<Guid>(type: "uuid", nullable: false),
                    version = table.Column<int>(type: "integer", nullable: false),
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    amends_version = table.Column<int>(type: "integer", nullable: true),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    authorizing_party = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    document_hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    signature_metadata = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                    valid_from_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    valid_until_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    time_zone_id = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    allow_rules_json = table.Column<string>(type: "text", nullable: false),
                    deny_rules_json = table.Column<string>(type: "text", nullable: false),
                    permitted_action_classes_json = table.Column<string>(type: "text", nullable: false),
                    rate_limits_json = table.Column<string>(type: "text", nullable: false),
                    created_by = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    created_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    approved_by = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    approved_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    approval_correlation_id = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    revision = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_rules_of_engagement", x => new { x.tenant_id, x.engagement_id, x.version });
                });

            migrationBuilder.CreateIndex(
                name: "ix_rules_of_engagement_tenant_status",
                table: "rules_of_engagement",
                columns: TenantEngagementStatusColumns);

            migrationBuilder.CreateIndex(
                name: "ux_rules_of_engagement_tenant_id",
                table: "rules_of_engagement",
                columns: TenantIdColumns,
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "rules_of_engagement");
        }
    }
}