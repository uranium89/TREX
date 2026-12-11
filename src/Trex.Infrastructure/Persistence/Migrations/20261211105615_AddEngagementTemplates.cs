using System;

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Trex.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddEngagementTemplates : Migration
    {
        private static readonly string[] TenantNameColumns = ["tenant_id", "name"];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "template_id",
                table: "engagements",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "template_version",
                table: "engagements",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "engagement_templates",
                columns: table => new
                {
                    tenant_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    version = table.Column<int>(type: "integer", nullable: false),
                    revision = table.Column<long>(type: "bigint", nullable: false),
                    modes_json = table.Column<string>(type: "text", nullable: false),
                    budget_max_actions = table.Column<int>(type: "integer", nullable: true),
                    budget_max_tokens = table.Column<int>(type: "integer", nullable: true),
                    budget_max_duration_seconds = table.Column<double>(type: "double precision", nullable: true),
                    rate_limits_json = table.Column<string>(type: "text", nullable: false),
                    tool_profiles_json = table.Column<string>(type: "text", nullable: false),
                    created_by = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    created_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_by = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    updated_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_engagement_templates", x => new { x.tenant_id, x.id });
                });

            migrationBuilder.CreateIndex(
                name: "ix_engagement_templates_tenant_name",
                table: "engagement_templates",
                columns: TenantNameColumns);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "engagement_templates");

            migrationBuilder.DropColumn(
                name: "template_id",
                table: "engagements");

            migrationBuilder.DropColumn(
                name: "template_version",
                table: "engagements");
        }
    }
}