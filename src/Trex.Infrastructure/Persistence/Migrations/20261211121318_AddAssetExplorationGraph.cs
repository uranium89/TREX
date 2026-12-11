using System;

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Trex.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddAssetExplorationGraph : Migration
    {
        private static readonly string[] TenantEngagementAssetColumns = ["tenant_id", "engagement_id", "asset_id"];
        private static readonly string[] TenantEngagementColumns = ["tenant_id", "engagement_id"];
        private static readonly string[] TenantEngagementTypeColumns = ["tenant_id", "engagement_id", "type"];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "graph_anchors",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    engagement_id = table.Column<Guid>(type: "uuid", nullable: false),
                    node_id = table.Column<Guid>(type: "uuid", nullable: false),
                    asset_id = table.Column<Guid>(type: "uuid", nullable: false),
                    evidence_reference = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    provenance = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_graph_anchors", x => new { x.tenant_id, x.engagement_id, x.id });
                });

            migrationBuilder.CreateTable(
                name: "graph_asset_edges",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    engagement_id = table.Column<Guid>(type: "uuid", nullable: false),
                    from_asset_id = table.Column<Guid>(type: "uuid", nullable: false),
                    to_asset_id = table.Column<Guid>(type: "uuid", nullable: false),
                    relationship = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    provenance = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_graph_asset_edges", x => new { x.tenant_id, x.engagement_id, x.id });
                });

            migrationBuilder.CreateTable(
                name: "graph_assets",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    engagement_id = table.Column<Guid>(type: "uuid", nullable: false),
                    type = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    value = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    source = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    provenance = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    discovered_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_graph_assets", x => new { x.tenant_id, x.engagement_id, x.id });
                });

            migrationBuilder.CreateTable(
                name: "graph_exploration_edges",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    engagement_id = table.Column<Guid>(type: "uuid", nullable: false),
                    from_node_id = table.Column<Guid>(type: "uuid", nullable: false),
                    to_node_id = table.Column<Guid>(type: "uuid", nullable: false),
                    edge_type = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    provenance = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_graph_exploration_edges", x => new { x.tenant_id, x.engagement_id, x.id });
                });

            migrationBuilder.CreateTable(
                name: "graph_exploration_nodes",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    engagement_id = table.Column<Guid>(type: "uuid", nullable: false),
                    type = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    key = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    label = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    coverage = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    provenance = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    created_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_graph_exploration_nodes", x => new { x.tenant_id, x.engagement_id, x.id });
                });

            migrationBuilder.CreateIndex(
                name: "ix_graph_anchors_asset",
                table: "graph_anchors",
                columns: TenantEngagementAssetColumns);

            migrationBuilder.CreateIndex(
                name: "ix_graph_assets_engagement",
                table: "graph_assets",
                columns: TenantEngagementColumns);

            migrationBuilder.CreateIndex(
                name: "ix_graph_nodes_engagement_type",
                table: "graph_exploration_nodes",
                columns: TenantEngagementTypeColumns);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "graph_anchors");

            migrationBuilder.DropTable(
                name: "graph_asset_edges");

            migrationBuilder.DropTable(
                name: "graph_assets");

            migrationBuilder.DropTable(
                name: "graph_exploration_edges");

            migrationBuilder.DropTable(
                name: "graph_exploration_nodes");
        }
    }
}