using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Moon.Platform.Api.Infrastructure.Persistence.Migrations;

[DbContext(typeof(MoonDbContext))]
[Migration("20261201170000_InternalUserRequests")]
public sealed class InternalUserRequests : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "internal_user_requests", schema: "moon",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                Panel = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                OrganizationId = table.Column<Guid>(type: "uuid", nullable: true),
                Mobile = table.Column<string>(type: "character varying(11)", maxLength: 11, nullable: false),
                DefinedBy = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                DefinedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                ApprovalCommandId = table.Column<Guid>(type: "uuid", nullable: true),
                ApprovedBy = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                ApprovedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table => table.PrimaryKey("PK_internal_user_requests", x => x.Id));
        migrationBuilder.CreateIndex("IX_internal_user_requests_Mobile", "internal_user_requests", "Mobile", "moon", unique: true);
        migrationBuilder.CreateIndex("IX_internal_user_requests_ApprovalCommandId", "internal_user_requests", "ApprovalCommandId", "moon", unique: true);
        migrationBuilder.CreateIndex("IX_internal_user_requests_Panel_OrganizationId", "internal_user_requests", new[] { "Panel", "OrganizationId" }, "moon");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            DO $$
            BEGIN
                LOCK TABLE moon.internal_user_requests IN ACCESS EXCLUSIVE MODE;
                IF EXISTS (SELECT 1 FROM moon.internal_user_requests) THEN
                    RAISE EXCEPTION 'Cannot remove recorded internal user requests';
                END IF;
            END $$;
            """);
        migrationBuilder.DropTable("internal_user_requests", "moon");
    }
}
