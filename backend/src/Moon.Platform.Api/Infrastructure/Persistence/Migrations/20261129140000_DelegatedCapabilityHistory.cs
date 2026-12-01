using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Moon.Platform.Api.Infrastructure.Persistence.Migrations;

[DbContext(typeof(MoonDbContext))]
[Migration("20261129140000_DelegatedCapabilityHistory")]
public sealed class DelegatedCapabilityHistory : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            CREATE TABLE moon.delegated_capability_events (
                "Id" uuid PRIMARY KEY,
                "ScopeKey" varchar(60) NOT NULL,
                "OrganizationId" uuid REFERENCES moon.organizations("Id") ON DELETE RESTRICT,
                "TargetUserId" uuid NOT NULL REFERENCES moon.users("Id") ON DELETE RESTRICT,
                "TargetSubject" varchar(200) NOT NULL,
                "Operation" varchar(120) NOT NULL,
                "Revision" integer NOT NULL CHECK ("Revision">0),
                "PreviousEventId" uuid REFERENCES moon.delegated_capability_events("Id") ON DELETE RESTRICT,
                "Kind" varchar(20) NOT NULL CHECK ("Kind" IN ('GRANTED','REVOKED')),
                "ActorAcceptanceEventId" uuid NOT NULL REFERENCES moon.principal_designation_events("Id") ON DELETE RESTRICT,
                "ActorSubject" varchar(200) NOT NULL,
                "CorrelationId" varchar(128) NOT NULL,
                "OccurredAtUtc" timestamptz NOT NULL,
                CHECK ("TargetSubject"<>"ActorSubject"),
                CHECK (length(btrim("TargetSubject"))>0 AND length(btrim("ActorSubject"))>0
                    AND length(btrim("Operation"))>0 AND length(btrim("CorrelationId"))>0),
                CHECK (("ScopeKey"='moon' AND "OrganizationId" IS NULL) OR
                    ("OrganizationId" IS NOT NULL AND ("ScopeKey"='aineh' OR "ScopeKey"='organization:'||"OrganizationId"::text)))
            );
            CREATE UNIQUE INDEX "IX_delegated_capability_events_CorrelationId" ON moon.delegated_capability_events("CorrelationId");
            CREATE UNIQUE INDEX "IX_delegated_capability_events_ScopeKey_TargetUserId_Operation_R~" ON moon.delegated_capability_events("ScopeKey","TargetUserId","Operation","Revision");
            CREATE INDEX "IX_delegated_capability_events_OrganizationId" ON moon.delegated_capability_events("OrganizationId");
            CREATE INDEX "IX_delegated_capability_events_TargetUserId" ON moon.delegated_capability_events("TargetUserId");
            CREATE INDEX "IX_delegated_capability_events_PreviousEventId" ON moon.delegated_capability_events("PreviousEventId");
            CREATE INDEX "IX_delegated_capability_events_ActorAcceptanceEventId" ON moon.delegated_capability_events("ActorAcceptanceEventId");
            CREATE FUNCTION moon.guard_delegated_capability_history() RETURNS trigger LANGUAGE plpgsql AS $$
            DECLARE prior moon.delegated_capability_events%ROWTYPE; actor moon.principal_designation_events%ROWTYPE;
            BEGIN
                IF TG_OP <> 'INSERT' THEN
                    RAISE EXCEPTION 'Delegation history is immutable' USING ERRCODE='23514';
                END IF;
                PERFORM pg_advisory_xact_lock(hashtextextended('moon.principal:'||NEW."ScopeKey",0));
                SELECT * INTO actor FROM moon.principal_designation_events WHERE "ScopeKey"=NEW."ScopeKey"
                    ORDER BY "Revision" DESC LIMIT 1;
                IF NOT FOUND OR actor."Kind"<>'ACCEPTED' OR actor."Id"<>NEW."ActorAcceptanceEventId"
                    OR actor."TargetSubject"<>NEW."ActorSubject" OR actor."OrganizationId" IS DISTINCT FROM NEW."OrganizationId"
                    OR actor."TargetUserId"=NEW."TargetUserId" THEN
                    RAISE EXCEPTION 'Invalid delegation actor' USING ERRCODE='23514';
                END IF;
                IF NOT EXISTS (SELECT 1 FROM moon.users WHERE "Id"=NEW."TargetUserId" AND "ExternalSubject"=NEW."TargetSubject") THEN
                    RAISE EXCEPTION 'Invalid delegation target' USING ERRCODE='23514';
                END IF;
                SELECT * INTO prior FROM moon.delegated_capability_events WHERE "ScopeKey"=NEW."ScopeKey"
                    AND "TargetUserId"=NEW."TargetUserId" AND "Operation"=NEW."Operation" ORDER BY "Revision" DESC LIMIT 1;
                IF NOT FOUND THEN
                    IF NEW."Revision"<>1 OR NEW."PreviousEventId" IS NOT NULL OR NEW."Kind"<>'GRANTED' THEN
                        RAISE EXCEPTION 'Invalid initial delegation' USING ERRCODE='23514';
                    END IF;
                ELSIF NEW."Revision"<>prior."Revision"+1 OR NEW."PreviousEventId" IS DISTINCT FROM prior."Id"
                    OR NEW."OrganizationId" IS DISTINCT FROM prior."OrganizationId" OR NEW."TargetSubject"<>prior."TargetSubject"
                    OR NEW."Kind"=prior."Kind" THEN
                    RAISE EXCEPTION 'Stale or invalid delegation transition' USING ERRCODE='23514';
                END IF;
                RETURN NEW;
            END $$;
            CREATE TRIGGER guard_delegated_capability_history BEFORE INSERT OR UPDATE OR DELETE
                ON moon.delegated_capability_events FOR EACH ROW EXECUTE FUNCTION moon.guard_delegated_capability_history();
            CREATE TRIGGER guard_delegated_capability_truncate BEFORE TRUNCATE
                ON moon.delegated_capability_events FOR EACH STATEMENT EXECUTE FUNCTION moon.guard_delegated_capability_history();
            """);
    }
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            LOCK TABLE moon.delegated_capability_events IN ACCESS EXCLUSIVE MODE;
            DO $$ BEGIN
                IF EXISTS (SELECT 1 FROM moon.delegated_capability_events) THEN
                    RAISE EXCEPTION 'Delegation history exists; explicit recovery required';
                END IF;
            END $$;
            DROP TABLE moon.delegated_capability_events;
            DROP FUNCTION moon.guard_delegated_capability_history();
            """);
    }
}
