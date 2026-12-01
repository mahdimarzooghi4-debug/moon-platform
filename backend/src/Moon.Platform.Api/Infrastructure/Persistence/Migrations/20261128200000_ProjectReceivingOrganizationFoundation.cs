using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Moon.Platform.Api.Infrastructure.Persistence.Migrations;

[DbContext(typeof(MoonDbContext))]
[Migration("20261128200000_ProjectReceivingOrganizationFoundation")]
public sealed class ProjectReceivingOrganizationFoundation : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddUniqueConstraint("AK_project_versions_ProjectId_VersionNumber", "project_versions",
            new[] { "ProjectId", "VersionNumber" }, schema: "moon");
        migrationBuilder.Sql("""
            CREATE TABLE moon.project_receiving_organizations (
                "ProjectId" uuid PRIMARY KEY,
                "AssociationId" uuid NOT NULL UNIQUE,
                "RegisteredOrganizationId" uuid NOT NULL REFERENCES moon.organizations("Id") ON DELETE RESTRICT,
                "ReviewedVersionNumber" integer NOT NULL,
                "SelectedBySubject" varchar(200) NOT NULL,
                "CorrelationId" varchar(120) NOT NULL,
                "SelectedAtUtc" timestamptz NOT NULL,
                FOREIGN KEY ("ProjectId", "ReviewedVersionNumber")
                    REFERENCES moon.project_versions("ProjectId", "VersionNumber") ON DELETE RESTRICT,
                CHECK ("AssociationId" <> '00000000-0000-0000-0000-000000000000'::uuid),
                CHECK ("ReviewedVersionNumber" > 0),
                CHECK (length(btrim("SelectedBySubject")) > 0 AND length(btrim("CorrelationId")) > 0)
            );
            CREATE INDEX "IX_project_receiving_organizations_RegisteredOrganizationId"
                ON moon.project_receiving_organizations("RegisteredOrganizationId");
            CREATE INDEX "IX_project_receiving_organizations_ProjectId_ReviewedVersionNumber"
                ON moon.project_receiving_organizations("ProjectId", "ReviewedVersionNumber");
            CREATE FUNCTION moon.guard_receiving_organization_foundation() RETURNS trigger LANGUAGE plpgsql AS $$
            BEGIN
                IF TG_OP <> 'INSERT' THEN
                    RAISE EXCEPTION 'Receiving organization foundation is immutable' USING ERRCODE = '23514';
                END IF;
                IF NOT EXISTS (
                    SELECT 1 FROM moon.organizations o
                    WHERE o."Id" = NEW."RegisteredOrganizationId" AND o."Type" IN ('supervisor','emdad')
                ) THEN
                    RAISE EXCEPTION 'Receiving organization must reference a registered organization type' USING ERRCODE = '23514';
                END IF;
                RETURN NEW;
            END $$;
            CREATE TRIGGER guard_receiving_organization_foundation
                BEFORE INSERT OR UPDATE OR DELETE ON moon.project_receiving_organizations
                FOR EACH ROW EXECUTE FUNCTION moon.guard_receiving_organization_foundation();
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            LOCK TABLE moon.project_receiving_organizations IN ACCESS EXCLUSIVE MODE;
            DO $$ BEGIN
                IF EXISTS (SELECT 1 FROM moon.project_receiving_organizations) THEN
                    RAISE EXCEPTION 'Receiving organization history exists; explicit recovery plan required';
                END IF;
            END $$;
            DROP TABLE moon.project_receiving_organizations;
            DROP FUNCTION moon.guard_receiving_organization_foundation();
            """);
        migrationBuilder.DropUniqueConstraint("AK_project_versions_ProjectId_VersionNumber", "project_versions", schema: "moon");
    }
}
