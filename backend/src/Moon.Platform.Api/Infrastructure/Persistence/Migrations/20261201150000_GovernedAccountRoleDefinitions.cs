using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Moon.Platform.Api.Infrastructure.Persistence.Migrations;

[DbContext(typeof(MoonDbContext))]
[Migration("20261201150000_GovernedAccountRoleDefinitions")]
public sealed class GovernedAccountRoleDefinitions : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // Add definitions only. A collision fails closed; do not overwrite
        // existing identifiers, memberships, identities or audit history.
        migrationBuilder.Sql("""
            INSERT INTO moon.roles ("Id", "Code", "Name") VALUES
                ('00000000-0000-0000-0000-000000000009', 'creative_house_manager', 'مدیر خانه خلاق'),
                ('00000000-0000-0000-0000-000000000010', 'organization_manager', 'مدیر سازمان'),
                ('00000000-0000-0000-0000-000000000011', 'moon_internal_user', 'کاربر داخلی ماه'),
                ('00000000-0000-0000-0000-000000000012', 'creative_house_user', 'کاربر داخلی خانه خلاق'),
                ('00000000-0000-0000-0000-000000000013', 'organization_user', 'کاربر داخلی سازمان');
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // Never cascade/delete a membership or repurpose an existing role.
        migrationBuilder.Sql("""
            LOCK TABLE moon.memberships, moon.roles IN SHARE ROW EXCLUSIVE MODE;
            DO $$ BEGIN
                IF EXISTS (SELECT 1 FROM moon.memberships WHERE "RoleId" IN (
                    '00000000-0000-0000-0000-000000000009'::uuid,
                    '00000000-0000-0000-0000-000000000010'::uuid,
                    '00000000-0000-0000-0000-000000000011'::uuid,
                    '00000000-0000-0000-0000-000000000012'::uuid,
                    '00000000-0000-0000-0000-000000000013'::uuid)) THEN
                    RAISE EXCEPTION 'Governed account memberships exist; explicit recovery required';
                END IF;
            END $$;
            DELETE FROM moon.roles WHERE "Id" IN (
                '00000000-0000-0000-0000-000000000009'::uuid,
                '00000000-0000-0000-0000-000000000010'::uuid,
                '00000000-0000-0000-0000-000000000011'::uuid,
                '00000000-0000-0000-0000-000000000012'::uuid,
                '00000000-0000-0000-0000-000000000013'::uuid);
            """);
    }
}
