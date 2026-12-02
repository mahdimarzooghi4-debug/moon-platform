using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Moon.Platform.Api.Infrastructure.Persistence.Migrations;

[DbContext(typeof(MoonDbContext))]
[Migration("20261201180000_InternalUserDisabledProvisioning")]
public sealed class InternalUserDisabledProvisioning : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<DateTimeOffset>("ProvisioningStartedAtUtc", "internal_user_requests",
            type: "timestamp with time zone", schema: "moon", nullable: true);
        migrationBuilder.AddColumn<Guid>("KeycloakSubject", "internal_user_requests",
            type: "uuid", schema: "moon", nullable: true);
        migrationBuilder.AddColumn<DateTimeOffset>("DisabledAccountVerifiedAtUtc", "internal_user_requests",
            type: "timestamp with time zone", schema: "moon", nullable: true);
        migrationBuilder.CreateIndex("IX_internal_user_requests_KeycloakSubject", "internal_user_requests",
            "KeycloakSubject", "moon", unique: true);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            DO $$
            BEGIN
                LOCK TABLE moon.internal_user_requests IN ACCESS EXCLUSIVE MODE;
                IF EXISTS (SELECT 1 FROM moon.internal_user_requests WHERE "ProvisioningStartedAtUtc" IS NOT NULL) THEN
                    RAISE EXCEPTION 'Cannot remove recorded disabled-account provisioning';
                END IF;
            END $$;
            """);
        migrationBuilder.DropIndex("IX_internal_user_requests_KeycloakSubject", "internal_user_requests", "moon");
        migrationBuilder.DropColumn("DisabledAccountVerifiedAtUtc", "internal_user_requests", "moon");
        migrationBuilder.DropColumn("KeycloakSubject", "internal_user_requests", "moon");
        migrationBuilder.DropColumn("ProvisioningStartedAtUtc", "internal_user_requests", "moon");
    }
}
