using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Moon.Platform.Api.Infrastructure.Persistence.Migrations;

[DbContext(typeof(MoonDbContext))]
[Migration("20261202135400_StartupApplicationRejection")]
public sealed class StartupApplicationRejection : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
        => migrationBuilder.AddColumn<string>(
            name: "RejectionReason", schema: "moon", table: "startup_applications",
            type: "character varying(2000)", maxLength: 2000, nullable: true);

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            LOCK TABLE moon.startup_applications IN SHARE ROW EXCLUSIVE MODE;
            DO $$
            BEGIN
                IF EXISTS (SELECT 1 FROM moon.startup_applications WHERE "RejectionReason" IS NOT NULL) THEN
                    RAISE EXCEPTION 'Startup rejection decisions exist; downgrade requires an explicit preservation plan';
                END IF;
            END $$;
            """);
        migrationBuilder.DropColumn(name: "RejectionReason", table: "startup_applications", schema: "moon");
    }
}
