using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Moon.Platform.Api.Infrastructure.Persistence.Migrations;

[DbContext(typeof(MoonDbContext))]
[Migration("20261206180500_TaxCertificateSignatureArtifacts")]
public sealed class TaxCertificateSignatureArtifacts : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE TABLE moon.tax_certificate_signature_artifacts (
            "RevisionId" uuid PRIMARY KEY REFERENCES moon.audit_events("Id") ON DELETE RESTRICT,
            "Data" bytea NOT NULL CHECK (octet_length("Data") BETWEEN 1 AND 524288)
        );
        CREATE FUNCTION moon.guard_certificate_signature_artifact() RETURNS trigger LANGUAGE plpgsql AS $$
        BEGIN
            IF TG_OP <> 'INSERT' THEN
                RAISE EXCEPTION 'Certificate signature artifact is immutable' USING ERRCODE = '23514';
            END IF;
            IF NOT EXISTS (SELECT 1 FROM moon.audit_events a WHERE a."Id"=NEW."RevisionId"
                AND a."Action"='tax_certificate.signature_approved'
                AND a."SubjectType"='tax_certificate_signature') THEN
                RAISE EXCEPTION 'Signature approval history required' USING ERRCODE = '23514';
            END IF;
            RETURN NEW;
        END $$;
        CREATE TRIGGER guard_certificate_signature_artifact BEFORE INSERT OR UPDATE OR DELETE
            ON moon.tax_certificate_signature_artifacts FOR EACH ROW EXECUTE FUNCTION moon.guard_certificate_signature_artifact();
        """);
    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        LOCK TABLE moon.tax_certificate_signature_artifacts IN ACCESS EXCLUSIVE MODE;
        DO $$ BEGIN
            IF EXISTS (SELECT 1 FROM moon.tax_certificate_signature_artifacts) THEN
                RAISE EXCEPTION 'Signature approval history exists; explicit preservation plan required';
            END IF;
        END $$;
        DROP TABLE moon.tax_certificate_signature_artifacts;
        DROP FUNCTION moon.guard_certificate_signature_artifact();
        """);
}
