using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Moon.Platform.Api.Infrastructure.Persistence.Migrations;

[DbContext(typeof(MoonDbContext))]
[Migration("20261129120000_PrincipalDesignationHistoryFoundation")]
public sealed class PrincipalDesignationHistoryFoundation : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            CREATE TABLE moon.principal_designation_events (
                "Id" uuid PRIMARY KEY,
                "ScopeKey" varchar(60) NOT NULL,
                "OrganizationId" uuid REFERENCES moon.organizations("Id") ON DELETE RESTRICT,
                "Revision" integer NOT NULL,
                "PreviousEventId" uuid REFERENCES moon.principal_designation_events("Id") ON DELETE RESTRICT,
                "Kind" varchar(20) NOT NULL,
                "TargetUserId" uuid NOT NULL REFERENCES moon.users("Id") ON DELETE RESTRICT,
                "TargetSubject" varchar(200) NOT NULL,
                "ActorSubject" varchar(200) NOT NULL,
                "EvidenceRef" varchar(200) NOT NULL,
                "CorrelationId" varchar(128) NOT NULL,
                "OccurredAtUtc" timestamptz NOT NULL,
                CHECK ("Id" <> '00000000-0000-0000-0000-000000000000'::uuid),
                CHECK ("Revision" > 0),
                CHECK (length(btrim("TargetSubject")) > 0 AND length(btrim("ActorSubject")) > 0
                    AND length(btrim("EvidenceRef")) > 0 AND length(btrim("CorrelationId")) > 0),
                CHECK ("Kind" IN ('APPOINTED','ACCEPTED','REVOKED')),
                CHECK (("ScopeKey" = 'moon' AND "OrganizationId" IS NULL)
                    OR ("OrganizationId" IS NOT NULL AND "OrganizationId" <> '00000000-0000-0000-0000-000000000000'::uuid
                    AND ("ScopeKey" = 'aineh' OR "ScopeKey" = 'organization:' || "OrganizationId"::text)))
            );
            CREATE UNIQUE INDEX "IX_principal_designation_events_ScopeKey_Revision"
                ON moon.principal_designation_events("ScopeKey","Revision");
            CREATE INDEX "IX_principal_designation_events_OrganizationId" ON moon.principal_designation_events("OrganizationId");
            CREATE INDEX "IX_principal_designation_events_TargetUserId" ON moon.principal_designation_events("TargetUserId");
            CREATE INDEX "IX_principal_designation_events_PreviousEventId" ON moon.principal_designation_events("PreviousEventId");

            CREATE FUNCTION moon.guard_principal_designation_history() RETURNS trigger LANGUAGE plpgsql AS $$
            DECLARE prior moon.principal_designation_events%ROWTYPE;
            BEGIN
                IF TG_OP <> 'INSERT' THEN
                    RAISE EXCEPTION 'Principal designation history is immutable' USING ERRCODE = '23514';
                END IF;
                -- Serialize writers per logical principal position; unique revision is the final concurrency guard.
                PERFORM pg_advisory_xact_lock(hashtextextended('moon.principal:' || NEW."ScopeKey", 0));
                IF NOT EXISTS (SELECT 1 FROM moon.users u WHERE u."Id" = NEW."TargetUserId"
                    AND u."ExternalSubject" = NEW."TargetSubject") THEN
                    RAISE EXCEPTION 'Principal target identity mismatch' USING ERRCODE = '23514';
                END IF;
                IF NEW."OrganizationId" IS NOT NULL AND NOT EXISTS (
                    SELECT 1 FROM moon.organizations o WHERE o."Id" = NEW."OrganizationId"
                        AND ((NEW."ScopeKey" = 'aineh' AND o."Type" = 'creative_house')
                            OR (NEW."ScopeKey" <> 'aineh' AND o."Type" IN ('supervisor','emdad')))
                ) THEN
                    RAISE EXCEPTION 'Invalid principal context' USING ERRCODE = '23514';
                END IF;
                SELECT * INTO prior FROM moon.principal_designation_events
                    WHERE "ScopeKey" = NEW."ScopeKey" ORDER BY "Revision" DESC LIMIT 1;
                IF NOT FOUND THEN
                    IF NEW."Revision" <> 1 OR NEW."PreviousEventId" IS NOT NULL OR NEW."Kind" <> 'APPOINTED' THEN
                        RAISE EXCEPTION 'Invalid initial principal event' USING ERRCODE = '23514';
                    END IF;
                ELSE
                    IF NEW."Revision" <> prior."Revision" + 1 OR NEW."PreviousEventId" IS DISTINCT FROM prior."Id"
                        OR NEW."OrganizationId" IS DISTINCT FROM prior."OrganizationId" THEN
                        RAISE EXCEPTION 'Stale principal lineage' USING ERRCODE = '23514';
                    END IF;
                    IF NEW."Kind" = 'APPOINTED' THEN
                        IF prior."Kind" <> 'REVOKED' THEN
                            RAISE EXCEPTION 'Principal position is not vacant' USING ERRCODE = '23514';
                        END IF;
                    ELSIF NEW."TargetUserId" <> prior."TargetUserId" OR NEW."TargetSubject" <> prior."TargetSubject"
                        OR (NEW."Kind" = 'ACCEPTED' AND (prior."Kind" <> 'APPOINTED' OR NEW."ActorSubject" <> NEW."TargetSubject"))
                        OR (NEW."Kind" = 'REVOKED' AND prior."Kind" NOT IN ('APPOINTED','ACCEPTED')) THEN
                        RAISE EXCEPTION 'Invalid principal transition' USING ERRCODE = '23514';
                    END IF;
                END IF;
                RETURN NEW;
            END $$;
            CREATE TRIGGER guard_principal_designation_history BEFORE INSERT OR UPDATE OR DELETE
                ON moon.principal_designation_events FOR EACH ROW EXECUTE FUNCTION moon.guard_principal_designation_history();
            CREATE TRIGGER guard_principal_designation_truncate BEFORE TRUNCATE
                ON moon.principal_designation_events FOR EACH STATEMENT EXECUTE FUNCTION moon.guard_principal_designation_history();
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            LOCK TABLE moon.principal_designation_events IN ACCESS EXCLUSIVE MODE;
            DO $$ BEGIN
                IF EXISTS (SELECT 1 FROM moon.principal_designation_events) THEN
                    RAISE EXCEPTION 'Principal designation history exists; explicit recovery plan required';
                END IF;
            END $$;
            DROP TABLE moon.principal_designation_events;
            DROP FUNCTION moon.guard_principal_designation_history();
            """);
    }
}
