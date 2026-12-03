using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Moon.Platform.Api.Infrastructure.Persistence.Migrations;

[DbContext(typeof(MoonDbContext))]
[Migration("20261129160000_DirectContributionReservations")]
public sealed class DirectContributionReservations : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            CREATE TABLE moon.direct_contribution_reservations (
                "Id" uuid PRIMARY KEY,
                "ProjectId" uuid NOT NULL REFERENCES moon.projects("Id") ON DELETE RESTRICT,
                "ProjectVersionId" uuid NOT NULL REFERENCES moon.project_versions("Id") ON DELETE RESTRICT,
                "AssociationId" uuid NOT NULL REFERENCES moon.project_receiving_organizations("AssociationId") ON DELETE RESTRICT,
                "OrganizationId" uuid NOT NULL REFERENCES moon.organizations("Id") ON DELETE RESTRICT,
                "AccountRef" uuid NOT NULL,
                "AccountVerificationEventId" uuid NOT NULL REFERENCES moon.official_account_events("Id") ON DELETE RESTRICT,
                "ContributorRef" uuid NOT NULL,
                "ContributorKind" varchar(20) NOT NULL CHECK ("ContributorKind" IN ('COMPANY','INDIVIDUAL')),
                "AmountRial" bigint NOT NULL CHECK ("AmountRial">=100000 AND "AmountRial"%50000=0),
                "FundingClosesAtUtc" timestamptz NOT NULL,
                "ReservedAtUtc" timestamptz NOT NULL CHECK ("ReservedAtUtc"<"FundingClosesAtUtc"),
                "EvidenceRef" varchar(200) NOT NULL CHECK (length(btrim("EvidenceRef"))>0)
            );
            CREATE INDEX "IX_direct_contribution_reservations_ProjectId" ON moon.direct_contribution_reservations("ProjectId");
            CREATE INDEX "IX_direct_contribution_reservations_ProjectVersionId" ON moon.direct_contribution_reservations("ProjectVersionId");
            CREATE INDEX "IX_direct_contribution_reservations_OrganizationId" ON moon.direct_contribution_reservations("OrganizationId");
            CREATE INDEX "IX_direct_contribution_reservations_AccountVerificationEventId" ON moon.direct_contribution_reservations("AccountVerificationEventId");
            CREATE TABLE moon.direct_reservation_resolutions (
                "ReservationId" uuid PRIMARY KEY REFERENCES moon.direct_contribution_reservations("Id") ON DELETE RESTRICT,
                "CommandId" uuid NOT NULL,
                "ReceiptId" uuid REFERENCES moon.direct_funding_receipts("Id") ON DELETE RESTRICT,
                "EvidenceRef" varchar(200) NOT NULL CHECK (length(btrim("EvidenceRef"))>0),
                "ActorSubject" varchar(200) NOT NULL CHECK (length(btrim("ActorSubject"))>0),
                "ResolvedAtUtc" timestamptz NOT NULL
            );
            CREATE UNIQUE INDEX "IX_direct_reservation_resolutions_CommandId" ON moon.direct_reservation_resolutions("CommandId");
            CREATE UNIQUE INDEX "IX_direct_reservation_resolutions_ReceiptId" ON moon.direct_reservation_resolutions("ReceiptId");
            CREATE FUNCTION moon.guard_direct_reservation_history() RETURNS trigger LANGUAGE plpgsql AS $$
            BEGIN
                RAISE EXCEPTION 'Direct reservation history is immutable' USING ERRCODE='23514';
            END $$;
            CREATE TRIGGER guard_direct_reservation_history BEFORE UPDATE OR DELETE ON moon.direct_contribution_reservations
                FOR EACH ROW EXECUTE FUNCTION moon.guard_direct_reservation_history();
            CREATE TRIGGER guard_direct_resolution_history BEFORE UPDATE OR DELETE ON moon.direct_reservation_resolutions
                FOR EACH ROW EXECUTE FUNCTION moon.guard_direct_reservation_history();
            CREATE TRIGGER guard_direct_reservation_truncate BEFORE TRUNCATE ON moon.direct_contribution_reservations
                FOR EACH STATEMENT EXECUTE FUNCTION moon.guard_direct_reservation_history();
            CREATE TRIGGER guard_direct_resolution_truncate BEFORE TRUNCATE ON moon.direct_reservation_resolutions
                FOR EACH STATEMENT EXECUTE FUNCTION moon.guard_direct_reservation_history();
            """);
    }
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            LOCK TABLE moon.direct_contribution_reservations, moon.direct_reservation_resolutions IN ACCESS EXCLUSIVE MODE;
            DO $$ BEGIN
                IF EXISTS (SELECT 1 FROM moon.direct_contribution_reservations) THEN
                    RAISE EXCEPTION 'Reservation history exists; explicit recovery required';
                END IF;
            END $$;
            DROP TABLE moon.direct_reservation_resolutions;
            DROP TABLE moon.direct_contribution_reservations;
            DROP FUNCTION moon.guard_direct_reservation_history();
            """);
    }
}
