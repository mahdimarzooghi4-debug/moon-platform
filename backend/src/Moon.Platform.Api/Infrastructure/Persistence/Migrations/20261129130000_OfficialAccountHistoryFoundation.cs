using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Moon.Platform.Api.Infrastructure.Persistence.Migrations;

[DbContext(typeof(MoonDbContext))]
[Migration("20261129130000_OfficialAccountHistoryFoundation")]
public sealed class OfficialAccountHistoryFoundation : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            CREATE TABLE moon.official_account_events (
                "Id" uuid PRIMARY KEY,
                "OrganizationId" uuid NOT NULL REFERENCES moon.organizations("Id") ON DELETE RESTRICT,
                "Revision" integer NOT NULL,
                "PreviousEventId" uuid REFERENCES moon.official_account_events("Id") ON DELETE RESTRICT,
                "Kind" varchar(20) NOT NULL,
                "AccountRef" uuid NOT NULL,
                "ActorSubject" varchar(200) NOT NULL,
                "EvidenceRef" varchar(200) NOT NULL,
                "CorrelationId" varchar(128) NOT NULL,
                "OccurredAtUtc" timestamptz NOT NULL,
                CHECK ("Id" <> '00000000-0000-0000-0000-000000000000'::uuid),
                CHECK ("AccountRef" <> '00000000-0000-0000-0000-000000000000'::uuid),
                CHECK ("Revision" > 0 AND "Kind" IN ('REGISTERED','VERIFIED')),
                CHECK (length(btrim("ActorSubject")) > 0 AND length(btrim("EvidenceRef")) > 0
                    AND length(btrim("CorrelationId")) > 0)
            );
            CREATE UNIQUE INDEX "IX_official_account_events_OrganizationId_Revision"
                ON moon.official_account_events("OrganizationId","Revision");
            CREATE UNIQUE INDEX "IX_official_account_events_CorrelationId"
                ON moon.official_account_events("CorrelationId");
            CREATE INDEX "IX_official_account_events_PreviousEventId" ON moon.official_account_events("PreviousEventId");

            CREATE FUNCTION moon.guard_official_account_history() RETURNS trigger LANGUAGE plpgsql AS $$
            DECLARE prior moon.official_account_events%ROWTYPE;
            BEGIN
                IF TG_OP <> 'INSERT' THEN
                    RAISE EXCEPTION 'Official account history is immutable' USING ERRCODE = '23514';
                END IF;
                PERFORM pg_advisory_xact_lock(hashtextextended('moon.official-account:' || NEW."OrganizationId"::text,0));
                IF NOT EXISTS (SELECT 1 FROM moon.organizations o WHERE o."Id" = NEW."OrganizationId"
                    AND o."Type" IN ('supervisor','emdad') AND o."Status" = 'active') THEN
                    RAISE EXCEPTION 'Official account requires registered active organization' USING ERRCODE = '23514';
                END IF;
                SELECT * INTO prior FROM moon.official_account_events
                    WHERE "OrganizationId" = NEW."OrganizationId" ORDER BY "Revision" DESC LIMIT 1;
                IF NOT FOUND THEN
                    IF NEW."Revision" <> 1 OR NEW."PreviousEventId" IS NOT NULL OR NEW."Kind" <> 'REGISTERED' THEN
                        RAISE EXCEPTION 'Invalid initial account event' USING ERRCODE = '23514';
                    END IF;
                ELSE
                    IF NEW."Revision" <> prior."Revision" + 1 OR NEW."PreviousEventId" IS DISTINCT FROM prior."Id" THEN
                        RAISE EXCEPTION 'Stale official account lineage' USING ERRCODE = '23514';
                    END IF;
                    IF NEW."Kind" = 'VERIFIED' AND (prior."Kind" <> 'REGISTERED' OR NEW."AccountRef" <> prior."AccountRef") THEN
                        RAISE EXCEPTION 'Verification must match exact registration' USING ERRCODE = '23514';
                    END IF;
                END IF;
                RETURN NEW;
            END $$;
            CREATE TRIGGER guard_official_account_history BEFORE INSERT OR UPDATE OR DELETE
                ON moon.official_account_events FOR EACH ROW EXECUTE FUNCTION moon.guard_official_account_history();
            CREATE TRIGGER guard_official_account_truncate BEFORE TRUNCATE
                ON moon.official_account_events FOR EACH STATEMENT EXECUTE FUNCTION moon.guard_official_account_history();
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            LOCK TABLE moon.official_account_events IN ACCESS EXCLUSIVE MODE;
            DO $$ BEGIN
                IF EXISTS (SELECT 1 FROM moon.official_account_events) THEN
                    RAISE EXCEPTION 'Official account history exists; explicit recovery plan required';
                END IF;
            END $$;
            DROP TABLE moon.official_account_events;
            DROP FUNCTION moon.guard_official_account_history();
            """);
    }
}
