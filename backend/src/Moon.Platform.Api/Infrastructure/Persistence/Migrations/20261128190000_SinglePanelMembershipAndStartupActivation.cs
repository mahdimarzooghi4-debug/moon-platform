using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Moon.Platform.Api.Infrastructure.Persistence.Migrations;

[DbContext(typeof(MoonDbContext))]
[Migration("20261128190000_SinglePanelMembershipAndStartupActivation")]
public sealed class SinglePanelMembershipAndStartupActivation : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // Do not infer the organization of a legacy incomplete activation.
        // Existing approved applications and historical memberships are preserved.
        migrationBuilder.Sql("""
            LOCK TABLE moon.startup_applications, moon.memberships IN SHARE ROW EXCLUSIVE MODE;
            DO $$
            BEGIN
                IF EXISTS (SELECT 1 FROM moon.startup_applications WHERE "Status" = 'pending_activation') THEN
                    RAISE EXCEPTION 'Legacy pending startup activation requires explicit reconciliation before migration';
                END IF;
                IF EXISTS (
                    SELECT "OrganizationId" FROM moon.memberships
                    WHERE "IsActive" AND "RoleId" IN (
                        '00000000-0000-0000-0000-000000000003'::uuid,
                        '00000000-0000-0000-0000-000000000004'::uuid)
                    GROUP BY "OrganizationId" HAVING count(*) > 1
                ) THEN
                    RAISE EXCEPTION 'Multiple active company/startup role memberships require audited reconciliation before migration';
                END IF;
            END $$;
            CREATE UNIQUE INDEX ux_memberships_single_panel_role
                ON moon.memberships ("OrganizationId")
                WHERE "IsActive" AND "RoleId" IN (
                    '00000000-0000-0000-0000-000000000003'::uuid,
                    '00000000-0000-0000-0000-000000000004'::uuid);
            """);
        migrationBuilder.AddColumn<Guid>("ActivatedOrganizationId", "startup_applications", type: "uuid", schema: "moon", nullable: true);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // New pending activation lineage must not be discarded by downgrade.
        migrationBuilder.Sql("""
            LOCK TABLE moon.startup_applications IN SHARE ROW EXCLUSIVE MODE;
            DO $$ BEGIN
                IF EXISTS (SELECT 1 FROM moon.startup_applications WHERE "ActivatedOrganizationId" IS NOT NULL) THEN
                    RAISE EXCEPTION 'Startup activation lineage exists; downgrade requires explicit recovery plan';
                END IF;
            END $$;
            DROP INDEX moon.ux_memberships_single_panel_role;
            """);
        migrationBuilder.DropColumn("ActivatedOrganizationId", "startup_applications", schema: "moon");
    }
}
