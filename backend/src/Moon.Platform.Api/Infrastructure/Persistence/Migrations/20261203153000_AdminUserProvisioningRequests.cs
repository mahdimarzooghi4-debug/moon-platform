using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Moon.Platform.Api.Infrastructure.Persistence;

#nullable disable

namespace Moon.Platform.Api.Infrastructure.Persistence.Migrations;

[DbContext(typeof(MoonDbContext))]
[Migration("20261203153000_AdminUserProvisioningRequests")]
public partial class AdminUserProvisioningRequests : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "admin_user_provisioning_requests",
            schema: "moon",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                PayloadDigest = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                CreatedBySubject = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                Status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                KeycloakSubject = table.Column<string>(type: "character varying(36)", maxLength: 36, nullable: true),
                UserId = table.Column<Guid>(type: "uuid", nullable: true),
                CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                UpdatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_admin_user_provisioning_requests", x => x.Id);
                table.ForeignKey(
                    name: "FK_admin_user_provisioning_requests_users_UserId",
                    column: x => x.UserId,
                    principalSchema: "moon",
                    principalTable: "users",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_admin_user_provisioning_requests_KeycloakSubject",
            schema: "moon",
            table: "admin_user_provisioning_requests",
            column: "KeycloakSubject",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_admin_user_provisioning_requests_UserId",
            schema: "moon",
            table: "admin_user_provisioning_requests",
            column: "UserId",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_admin_user_provisioning_requests_Status",
            schema: "moon",
            table: "admin_user_provisioning_requests",
            column: "Status");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            DO $$
            BEGIN
                LOCK TABLE moon.admin_user_provisioning_requests IN ACCESS EXCLUSIVE MODE;
                IF EXISTS (SELECT 1 FROM moon.admin_user_provisioning_requests) THEN
                    RAISE EXCEPTION 'Admin user provisioning request history is not disposable.';
                END IF;
            END $$;
            """);
        migrationBuilder.DropTable(name: "admin_user_provisioning_requests", schema: "moon");
    }
}
