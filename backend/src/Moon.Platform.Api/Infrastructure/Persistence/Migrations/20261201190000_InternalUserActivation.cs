using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Moon.Platform.Api.Infrastructure.Persistence.Migrations;

[DbContext(typeof(MoonDbContext))]
[Migration("20261201190000_InternalUserActivation")]
public sealed class InternalUserActivation : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<Guid>("ActivationUserId", "internal_user_requests",
            type: "uuid", schema: "moon", nullable: true);
        migrationBuilder.AddColumn<DateTimeOffset>("ActivatedAtUtc", "internal_user_requests",
            type: "timestamp with time zone", schema: "moon", nullable: true);
        migrationBuilder.CreateIndex("IX_internal_user_requests_ActivationUserId", "internal_user_requests",
            "ActivationUserId", "moon", unique: true);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            DO $$
            BEGIN
                LOCK TABLE moon.internal_user_requests IN ACCESS EXCLUSIVE MODE;
                IF EXISTS (SELECT 1 FROM moon.internal_user_requests WHERE "ActivationUserId" IS NOT NULL) THEN
                    RAISE EXCEPTION 'Cannot remove recorded internal user activation';
                END IF;
            END $$;
            """);
        migrationBuilder.DropIndex("IX_internal_user_requests_ActivationUserId", "internal_user_requests", "moon");
        migrationBuilder.DropColumn("ActivatedAtUtc", "internal_user_requests", "moon");
        migrationBuilder.DropColumn("ActivationUserId", "internal_user_requests", "moon");
    }
}
