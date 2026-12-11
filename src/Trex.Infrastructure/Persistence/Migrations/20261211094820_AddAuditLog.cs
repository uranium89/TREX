using System;

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Trex.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddAuditLog : Migration
    {
        private static readonly string[] TenantHashColumns = ["tenant_id", "entry_hash"];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "audit_entries",
                columns: table => new
                {
                    tenant_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    sequence = table.Column<long>(type: "bigint", nullable: false),
                    engagement_id = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    actor_id = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    actor_category = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    action = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    occurred_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    correlation_id = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    outcome = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    reason = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    previous_hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    entry_hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_audit_entries", x => new { x.tenant_id, x.sequence });
                });

            migrationBuilder.CreateIndex(
                name: "ix_audit_entries_engagement",
                table: "audit_entries",
                column: "engagement_id");

            migrationBuilder.CreateIndex(
                name: "ux_audit_entries_tenant_hash",
                table: "audit_entries",
                columns: TenantHashColumns,
                unique: true);

            // Defense in depth: even a bug or a direct SQL client cannot rewrite history.
            // Tests that need to simulate tampering must disable the trigger inside their
            // disposable database.
            migrationBuilder.Sql(
                """
                CREATE FUNCTION trex_audit_entries_append_only()
                RETURNS trigger AS $$
                BEGIN
                    RAISE EXCEPTION 'audit_entries is append-only';
                END;
                $$ LANGUAGE plpgsql;

                CREATE TRIGGER trex_audit_entries_no_mutation
                BEFORE UPDATE OR DELETE ON audit_entries
                FOR EACH ROW EXECUTE FUNCTION trex_audit_entries_append_only();

                CREATE TRIGGER trex_audit_entries_no_truncate
                BEFORE TRUNCATE ON audit_entries
                FOR EACH STATEMENT EXECUTE FUNCTION trex_audit_entries_append_only();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                DROP TRIGGER IF EXISTS trex_audit_entries_no_truncate ON audit_entries;
                DROP TRIGGER IF EXISTS trex_audit_entries_no_mutation ON audit_entries;
                DROP FUNCTION IF EXISTS trex_audit_entries_append_only();
                """);

            migrationBuilder.DropTable(
                name: "audit_entries");
        }
    }
}