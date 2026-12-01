using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Moon.Platform.Api.Infrastructure.Persistence.Migrations;

[DbContext(typeof(MoonDbContext))]
[Migration("20261129150000_DirectFundingReceiptFoundation")]
public sealed class DirectFundingReceiptFoundation : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            CREATE TABLE moon.direct_funding_receipts (
                "Id" uuid PRIMARY KEY,
                "ProjectId" uuid NOT NULL REFERENCES moon.projects("Id") ON DELETE RESTRICT,
                "ProjectVersionId" uuid NOT NULL REFERENCES moon.project_versions("Id") ON DELETE RESTRICT,
                "AssociationId" uuid NOT NULL REFERENCES moon.project_receiving_organizations("AssociationId") ON DELETE RESTRICT,
                "OrganizationId" uuid NOT NULL REFERENCES moon.organizations("Id") ON DELETE RESTRICT,
                "AccountRef" uuid NOT NULL,
                "AccountVerificationEventId" uuid NOT NULL REFERENCES moon.official_account_events("Id") ON DELETE RESTRICT,
                "ContributorRef" uuid NOT NULL,
                "ContributorKind" varchar(20) NOT NULL CHECK ("ContributorKind" IN ('COMPANY','INDIVIDUAL')),
                "AmountRial" bigint NOT NULL CHECK ("AmountRial">0),
                "ReceivedAtUtc" timestamptz NOT NULL,
                "TransactionFingerprint" varchar(64) NOT NULL CHECK ("TransactionFingerprint" ~ '^[0-9a-f]{64}$'),
                "EvidenceRef" varchar(200) NOT NULL CHECK (length(btrim("EvidenceRef"))>0),
                "ReconciliationEvidenceRef" varchar(200) NOT NULL CHECK (length(btrim("ReconciliationEvidenceRef"))>0),
                "ActorSubject" varchar(200) NOT NULL CHECK (length(btrim("ActorSubject"))>0),
                "CommandId" uuid NOT NULL,
                "RecordedAtUtc" timestamptz NOT NULL CHECK ("RecordedAtUtc">="ReceivedAtUtc"),
                CHECK ("ContributorRef"<>'00000000-0000-0000-0000-000000000000'::uuid
                    AND "AccountRef"<>'00000000-0000-0000-0000-000000000000'::uuid
                    AND "CommandId"<>'00000000-0000-0000-0000-000000000000'::uuid)
            );
            CREATE UNIQUE INDEX "IX_direct_funding_receipts_CommandId" ON moon.direct_funding_receipts("CommandId");
            CREATE UNIQUE INDEX "IX_direct_funding_receipts_TransactionFingerprint" ON moon.direct_funding_receipts("TransactionFingerprint");
            CREATE INDEX "IX_direct_funding_receipts_ProjectId" ON moon.direct_funding_receipts("ProjectId");
            CREATE INDEX "IX_direct_funding_receipts_ProjectVersionId" ON moon.direct_funding_receipts("ProjectVersionId");
            CREATE INDEX "IX_direct_funding_receipts_OrganizationId" ON moon.direct_funding_receipts("OrganizationId");
            CREATE INDEX "IX_direct_funding_receipts_AccountVerificationEventId" ON moon.direct_funding_receipts("AccountVerificationEventId");
            CREATE FUNCTION moon.guard_direct_funding_receipt() RETURNS trigger LANGUAGE plpgsql AS $$
            BEGIN
                IF TG_OP<>'INSERT' THEN
                    RAISE EXCEPTION 'Direct receipt history is immutable' USING ERRCODE='23514';
                END IF;
                IF NOT EXISTS (SELECT 1 FROM moon.project_receiving_organizations a
                    JOIN moon.project_versions v ON v."ProjectId"=a."ProjectId" AND v."VersionNumber"=a."ReviewedVersionNumber"
                    WHERE a."ProjectId"=NEW."ProjectId" AND a."AssociationId"=NEW."AssociationId"
                        AND a."RegisteredOrganizationId"=NEW."OrganizationId" AND v."Id"=NEW."ProjectVersionId") THEN
                    RAISE EXCEPTION 'Direct receipt association mismatch' USING ERRCODE='23514';
                END IF;
                IF NOT EXISTS (SELECT 1 FROM moon.official_account_events e WHERE e."Id"=NEW."AccountVerificationEventId"
                    AND e."OrganizationId"=NEW."OrganizationId" AND e."AccountRef"=NEW."AccountRef"
                    AND e."Kind"='VERIFIED' AND e."OccurredAtUtc"<=NEW."ReceivedAtUtc"
                    AND NOT EXISTS (SELECT 1 FROM moon.official_account_events later WHERE later."OrganizationId"=e."OrganizationId"
                        AND later."Revision">e."Revision" AND later."OccurredAtUtc"<=NEW."ReceivedAtUtc")) THEN
                    RAISE EXCEPTION 'Direct receipt account mismatch' USING ERRCODE='23514';
                END IF;
                RETURN NEW;
            END $$;
            CREATE TRIGGER guard_direct_funding_receipt BEFORE INSERT OR UPDATE OR DELETE
                ON moon.direct_funding_receipts FOR EACH ROW EXECUTE FUNCTION moon.guard_direct_funding_receipt();
            CREATE TRIGGER guard_direct_funding_receipt_truncate BEFORE TRUNCATE
                ON moon.direct_funding_receipts FOR EACH STATEMENT EXECUTE FUNCTION moon.guard_direct_funding_receipt();
            """);
    }
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            LOCK TABLE moon.direct_funding_receipts IN ACCESS EXCLUSIVE MODE;
            DO $$ BEGIN
                IF EXISTS (SELECT 1 FROM moon.direct_funding_receipts) THEN
                    RAISE EXCEPTION 'Direct receipts exist; explicit recovery required';
                END IF;
            END $$;
            DROP TABLE moon.direct_funding_receipts;
            DROP FUNCTION moon.guard_direct_funding_receipt();
            """);
    }
}
