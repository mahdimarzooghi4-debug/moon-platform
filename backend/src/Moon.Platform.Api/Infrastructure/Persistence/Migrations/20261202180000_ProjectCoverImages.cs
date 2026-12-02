using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Moon.Platform.Api.Infrastructure.Persistence.Migrations;

[DbContext(typeof(MoonDbContext))]
[Migration("20261202180000_ProjectCoverImages")]
public sealed class ProjectCoverImages : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>("CoverImageDigest", "project_versions", schema:"moon",
            type:"character varying(64)", maxLength:64, nullable:true);
        migrationBuilder.Sql("""
            CREATE TABLE moon.project_cover_images (
                "VersionId" uuid PRIMARY KEY REFERENCES moon.project_versions("Id") ON DELETE RESTRICT,
                "Data" bytea NOT NULL CHECK (octet_length("Data") BETWEEN 1 AND 5242880)
            );
            ALTER TABLE moon.project_versions ADD CONSTRAINT project_cover_digest_shape
                CHECK ("CoverImageDigest" IS NULL OR "CoverImageDigest" ~ '^[0-9a-f]{64}$');
            CREATE FUNCTION moon.guard_project_cover_image() RETURNS trigger LANGUAGE plpgsql AS $$
            BEGIN
                IF TG_OP <> 'INSERT' THEN
                    RAISE EXCEPTION 'Project cover image is immutable' USING ERRCODE = '23514';
                END IF;
                IF NOT EXISTS (SELECT 1 FROM moon.project_versions v WHERE v."Id"=NEW."VersionId"
                    AND NOT v."IsLocked" AND v."CoverImageDigest" = encode(sha256(NEW."Data"), 'hex')) THEN
                    RAISE EXCEPTION 'Project cover must match unlocked version digest' USING ERRCODE = '23514';
                END IF;
                RETURN NEW;
            END $$;
            CREATE TRIGGER guard_project_cover_image BEFORE INSERT OR UPDATE OR DELETE
                ON moon.project_cover_images FOR EACH ROW EXECUTE FUNCTION moon.guard_project_cover_image();
            """);
    }
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            LOCK TABLE moon.project_cover_images IN ACCESS EXCLUSIVE MODE;
            DO $$ BEGIN
                IF EXISTS (SELECT 1 FROM moon.project_cover_images) THEN
                    RAISE EXCEPTION 'Project cover history exists; explicit preservation plan required';
                END IF;
            END $$;
            DROP TABLE moon.project_cover_images;
            DROP FUNCTION moon.guard_project_cover_image();
            ALTER TABLE moon.project_versions DROP CONSTRAINT project_cover_digest_shape;
            """);
        migrationBuilder.DropColumn("CoverImageDigest","project_versions",schema:"moon");
    }
}
