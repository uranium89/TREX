using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Trex.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddEngagementTargetUrl : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "target_url",
                table: "engagement_metadata",
                type: "character varying(2048)",
                maxLength: 2048,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "target_url",
                table: "engagement_metadata");
        }
    }
}