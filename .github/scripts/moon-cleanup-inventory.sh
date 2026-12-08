#!/usr/bin/env bash
# Read-only inventory. Never emit secrets, personal data or transaction identifiers.
set -Eeuo pipefail
prod=/opt/moon/app/deploy/production
unset MOON_IMAGE_TAG MOON_API_IMAGE_TAG COMPOSE_FILE COMPOSE_PROJECT_NAME
base=(docker compose --project-name moon-platform --project-directory "$prod" --env-file "$prod/.env.production" -f "$prod/compose.yaml")
one() {
 local id
 if [[ "$1" == moon-login-otp-db ]]; then id=$(docker inspect -f '{{.Id}}' moon-platform-moon-login-otp-db-1); else id=$("${base[@]}" ps -q "$1"); fi
 [[ "$id" =~ ^[a-f0-9]{64}$ ]]
 test "$(docker inspect -f '{{.State.Running}}' "$id")" = true
 printf '%s\n' "$id"
}
declare -A ids
for s in api web keycloak gateway moon-db keycloak-db moon-login-otp-db; do
 ids[$s]=$(one "$s")
 printf 'RUNTIME %s ' "$s"
 docker inspect -f '{{.Config.Image}} {{.State.Status}} {{if .State.Health}}{{.State.Health.Status}}{{end}}' "${ids[$s]}"
done
test "$(docker inspect -f '{{.Config.Image}}' "${ids[api]}")" = moon-platform/api:04c220e04dc8c7c2a2fe707476645f6e2894905d
test "$(docker inspect -f '{{.Config.Image}}' "${ids[web]}")" = moon-platform/web:c4d101463931d5cb49c6152d70955d111170b7d7
echo DISK_INVENTORY
df -hP /opt/moon "$(docker info --format '{{.DockerRootDir}}')"
docker system df
echo IMAGE_INVENTORY
docker image ls --no-trunc --format '{{.Repository}}:{{.Tag}} {{.ID}} {{.Size}}'
echo CONTAINER_IMAGE_REFERENCES
docker ps -a --format '{{.Names}} {{.Image}} {{.Status}}'
echo BACKUP_INVENTORY
if test -d /opt/moon/backups; then
 find /opt/moon/backups -mindepth 1 -maxdepth 1 -type d -print0 | xargs -0 -r du -sh -- | sort -h
fi
echo MANAGED_DIRECTORY_SIZES
du -sh /opt/moon/app /opt/moon/backups 2>/dev/null || true
# Exact database counts in one read-only repeatable-read transaction; bound query time.
docker exec -i -e 'PGOPTIONS=-c default_transaction_read_only=on -c statement_timeout=15000 -c lock_timeout=3000' "${ids[moon-db]}" psql -X -qAt -v ON_ERROR_STOP=1 -U moon -d moon <<'SQL'
BEGIN ISOLATION LEVEL REPEATABLE READ READ ONLY;
SELECT 'MIGRATION_COUNT|'||count(*) FROM public."__EFMigrationsHistory";
SELECT 'DB_SIZE|'||pg_size_pretty(pg_database_size(current_database()));
SELECT format('SELECT %L || count(*) FROM %I.%I;', 'TABLE_COUNT|'||tablename||'|', schemaname,tablename)
FROM pg_tables WHERE schemaname='moon' ORDER BY tablename
\gexec
SELECT 'PROJECT_STATE|'||"Status"||'|'||count(*) FROM moon.projects GROUP BY "Status" ORDER BY "Status";
SELECT 'SCREENSHOT_TEST_PROJECT|'||count(*) FROM moon.projects WHERE "Id"='00b3879c-aad1-4db8-9716-bbbc7c04242f';
SELECT 'SCREENSHOT_TEST_RECEIPTS|'||count(*) FROM moon.direct_funding_receipts WHERE "ProjectId"='00b3879c-aad1-4db8-9716-bbbc7c04242f';
SELECT 'ORGANIZATION_TYPE_STATUS|'||"Type"||'|'||"Status"||'|'||count(*) FROM moon.organizations GROUP BY "Type","Status" ORDER BY "Type","Status";
SELECT 'USER_ACTIVE_STATE|'||"IsActive"||'|'||count(*) FROM moon.users GROUP BY "IsActive";
SELECT 'STARTUP_APPLICATION_STATE|'||"Status"||'|'||count(*) FROM moon.startup_applications GROUP BY "Status" ORDER BY "Status";
SELECT 'COMPANY_APPLICATION_STATE|'||"Status"||'|'||count(*) FROM moon.company_applications GROUP BY "Status" ORDER BY "Status";
SELECT 'NEWS_STATE|'||"Status"||'|'||count(*) FROM moon.admin_news_articles GROUP BY "Status" ORDER BY "Status";
SELECT 'TRUSTED_COMPANIES_PUBLISHED|'||count(*) FILTER(WHERE "IsPublished")||'|'||count(*) FILTER(WHERE "LogoData" IS NOT NULL) FROM moon.admin_trusted_companies;
SELECT 'HERO_VIDEO_COUNT|'||count(*) FROM moon.admin_hero_video;
SELECT 'FOOTER_CONFIGURED_COUNT|'||COALESCE(sum((CASE WHEN nullif(btrim("InstagramUrl"),'') IS NULL THEN 0 ELSE 1 END)+(CASE WHEN nullif(btrim("LinkedInUrl"),'') IS NULL THEN 0 ELSE 1 END)+(CASE WHEN nullif(btrim("TelegramUrl"),'') IS NULL THEN 0 ELSE 1 END)+(CASE WHEN nullif(btrim("BaleUrl"),'') IS NULL THEN 0 ELSE 1 END)),0) FROM moon.public_footer_contact_settings;
COMMIT;
SQL
# Identity databases: counts only, no subjects, contacts, credentials or OTP values.
for s in keycloak-db moon-login-otp-db; do
 echo "IDENTITY_COUNTS $s"
 docker exec -i -e 'PGOPTIONS=-c default_transaction_read_only=on -c statement_timeout=15000 -c lock_timeout=3000' "${ids[$s]}" sh -ec 'exec psql -X -qAt -v ON_ERROR_STOP=1 -U "$POSTGRES_USER" -d "${POSTGRES_DB:-$POSTGRES_USER}"' <<'SQL'
BEGIN ISOLATION LEVEL REPEATABLE READ READ ONLY;
SELECT 'DB_SIZE|'||pg_size_pretty(pg_database_size(current_database()));
SELECT format('SELECT %L || count(*) FROM %I.%I;', 'IDENTITY_TABLE_COUNT|'||schemaname||'.'||tablename||'|',schemaname,tablename)
FROM pg_tables WHERE schemaname NOT IN ('pg_catalog','information_schema') AND (tablename IN ('user_entity','realm','user_role_mapping','user_group_membership','credential') OR current_database() LIKE '%otp%') ORDER BY schemaname,tablename
\gexec
COMMIT;
SQL
done
for path in /health/live /health/ready / /projects/; do curl -fsS --max-time 10 "https://mahcsr.ir$path" -o /dev/null; done
echo READ_ONLY_CLEANUP_INVENTORY_COMPLETE
