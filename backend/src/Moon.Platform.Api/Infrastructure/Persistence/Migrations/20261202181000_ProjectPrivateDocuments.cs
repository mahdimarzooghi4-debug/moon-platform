using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Moon.Platform.Api.Infrastructure.Persistence.Migrations;

[DbContext(typeof(MoonDbContext))]
[Migration("20261202181000_ProjectPrivateDocuments")]
public sealed class ProjectPrivateDocuments : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>("PrivateDocumentDigest", "project_versions", schema:"moon",
            type:"character varying(64)", maxLength:64, nullable:true);
        migrationBuilder.Sql("""
            CREATE TABLE moon.project_private_documents (
                "VersionId" uuid PRIMARY KEY REFERENCES moon.project_versions("Id") ON DELETE RESTRICT,
                "Data" bytea NOT NULL CHECK (octet_length("Data") BETWEEN 1 AND 2097152)
            );
            ALTER TABLE moon.project_versions ADD CONSTRAINT project_private_document_digest_shape
                CHECK ("PrivateDocumentDigest" IS NULL OR "PrivateDocumentDigest" ~ '^[0-9a-f]{64}$');
            CREATE FUNCTION moon.guard_project_private_document_digest() RETURNS trigger LANGUAGE plpgsql AS $$
            BEGIN
                IF OLD."PrivateDocumentDigest" IS DISTINCT FROM NEW."PrivateDocumentDigest" THEN
                    RAISE EXCEPTION 'Project private document digest is immutable' USING ERRCODE = '23514';
                END IF;
                RETURN NEW;
            END $$;
            CREATE TRIGGER guard_project_private_document_digest BEFORE UPDATE OF "PrivateDocumentDigest"
                ON moon.project_versions FOR EACH ROW EXECUTE FUNCTION moon.guard_project_private_document_digest();
            CREATE FUNCTION moon.guard_project_private_document() RETURNS trigger LANGUAGE plpgsql AS $$
            BEGIN
                IF TG_OP <> 'INSERT' THEN
                    RAISE EXCEPTION 'Project private document is immutable' USING ERRCODE = '23514';
                END IF;
                IF NOT EXISTS (SELECT 1 FROM moon.project_versions v WHERE v."Id"=NEW."VersionId"
                    AND NOT v."IsLocked" AND v."PrivateDocumentDigest" = encode(sha256(NEW."Data"), 'hex')) THEN
                    RAISE EXCEPTION 'Project private document must match unlocked version digest' USING ERRCODE = '23514';
                END IF;
                RETURN NEW;
            END $$;
            CREATE TRIGGER guard_project_private_document BEFORE INSERT OR UPDATE OR DELETE
                ON moon.project_private_documents FOR EACH ROW EXECUTE FUNCTION moon.guard_project_private_document();
            """);
    }
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            LOCK TABLE moon.project_private_documents IN ACCESS EXCLUSIVE MODE;
            DO $$ BEGIN
                IF EXISTS (SELECT 1 FROM moon.project_private_documents) THEN
                    RAISE EXCEPTION 'Project private document history exists; explicit preservation plan required';
                END IF;
            END $$;
            DROP TABLE moon.project_private_documents;
            DROP FUNCTION moon.guard_project_private_document();
            DROP TRIGGER guard_project_private_document_digest ON moon.project_versions;
            DROP FUNCTION moon.guard_project_private_document_digest();
            ALTER TABLE moon.project_versions DROP CONSTRAINT project_private_document_digest_shape;
            """);
        migrationBuilder.DropColumn("PrivateDocumentDigest","project_versions",schema:"moon");
    }
}
