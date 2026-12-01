using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Moon.Platform.Api.Infrastructure.Persistence.Migrations;

[DbContext(typeof(MoonDbContext))]
[Migration("20261130130000_IndividualReservationContacts")]
public sealed class IndividualReservationContacts : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            CREATE TABLE moon.individual_reservation_contacts (
                "ReservationId" uuid PRIMARY KEY REFERENCES moon.direct_contribution_reservations("Id") ON DELETE RESTRICT,
                "Mobile" varchar(11) NOT NULL CHECK ("Mobile" ~ '^09[0-9]{9}$'),
                "SourceRef" varchar(200) NOT NULL CHECK (length(btrim("SourceRef"))>0)
            );
            CREATE FUNCTION moon.guard_individual_reservation_contact() RETURNS trigger LANGUAGE plpgsql AS $$
            BEGIN
                IF TG_OP<>'INSERT' THEN
                    RAISE EXCEPTION 'Individual reservation contact history is immutable' USING ERRCODE='23514';
                END IF;
                IF NOT EXISTS (SELECT 1 FROM moon.direct_contribution_reservations r
                    WHERE r."Id"=NEW."ReservationId" AND r."ContributorKind"='INDIVIDUAL') THEN
                    RAISE EXCEPTION 'Individual reservation contact scope mismatch' USING ERRCODE='23514';
                END IF;
                RETURN NEW;
            END $$;
            CREATE TRIGGER guard_individual_reservation_contact BEFORE INSERT OR UPDATE OR DELETE
                ON moon.individual_reservation_contacts FOR EACH ROW EXECUTE FUNCTION moon.guard_individual_reservation_contact();
            CREATE TRIGGER guard_individual_reservation_contact_truncate BEFORE TRUNCATE
                ON moon.individual_reservation_contacts FOR EACH STATEMENT EXECUTE FUNCTION moon.guard_individual_reservation_contact();
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            LOCK TABLE moon.individual_reservation_contacts IN ACCESS EXCLUSIVE MODE;
            DO $$ BEGIN
                IF EXISTS (SELECT 1 FROM moon.individual_reservation_contacts) THEN
                    RAISE EXCEPTION 'Individual reservation contacts exist; explicit recovery required';
                END IF;
            END $$;
            DROP TABLE moon.individual_reservation_contacts;
            DROP FUNCTION moon.guard_individual_reservation_contact();
            """);
    }
}
