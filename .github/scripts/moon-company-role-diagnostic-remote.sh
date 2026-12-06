#!/usr/bin/env bash
# Read-only, exact target diagnostic. Never emit identities, tokens, credentials or profile data.
set -Eeuo pipefail
umask 077
prod=/opt/moon/app/deploy/production
env_file="$prod/.env.production"
test -f "$env_file" && test ! -L "$env_file"
test "$(stat -c %a "$env_file")" = 600
base=(docker compose --project-name moon-platform --project-directory "$prod" --env-file "$env_file" -f "$prod/compose.yaml")
api_id=$("${base[@]}" ps -q api)
test -n "$api_id"
test "$(docker inspect -f '{{.State.Running}}' "$api_id")" = true
test "$(docker inspect -f '{{.Config.Image}}' "$api_id")" = moon-platform/api:9f25740bec9c7f26f48ccdd6a75ffab752067b11
moon_sql() {
  "${base[@]}" exec -T -e 'PGOPTIONS=-c default_transaction_read_only=on -c statement_timeout=10000' moon-db psql -X -qAt -v ON_ERROR_STOP=1 -U moon -d moon "$@"
}
kc_sql() {
  "${base[@]}" exec -T -e 'PGOPTIONS=-c default_transaction_read_only=on -c statement_timeout=10000' keycloak-db psql -X -qAt -v ON_ERROR_STOP=1 -U keycloak -d keycloak "$@"
}
# The display name is supplied by the owner's screenshot. Ambiguous names stop.
if ! evidence=$(moon_sql 2>/dev/null <<'SQL'
WITH org AS (
 SELECT "Id" FROM moon.organizations WHERE "Type"='company' AND "Status"='active' AND "Name"='گروه'
), members AS (
 SELECT DISTINCT o."Id" AS org_id,u."ExternalSubject" AS subject
 FROM org o JOIN moon.memberships m ON m."OrganizationId"=o."Id"
 JOIN moon.users u ON u."Id"=m."UserId" JOIN moon.roles r ON r."Id"=m."RoleId"
 WHERE m."IsActive" AND u."IsActive" AND r."Id"='00000000-0000-0000-0000-000000000003' AND r."Code"='company'
), profiles AS (
 SELECT a."Id" FROM moon.company_applications a JOIN members m ON a."ActivatedOrganizationId"=m.org_id
 AND a."ActivationSubject"=m.subject WHERE a."Status"='approved'
)
SELECT json_build_object('org_count',(SELECT count(*) FROM org),'member_count',(SELECT count(*) FROM members),
 'approved_profile_count',(SELECT count(*) FROM profiles),
 'subject',CASE WHEN (SELECT count(*) FROM org)=1 AND (SELECT count(*) FROM members)=1 THEN (SELECT min(subject) FROM members) ELSE NULL END);
SQL
); then echo 'MOON_READ_ONLY_QUERY_FAILED'; exit 1; fi
# Only counts leave the remote process. Keep the subject in shell memory.
subject=$(printf '%s' "$evidence" | python3 -c 'import json,sys; v=json.load(sys.stdin); print(v.get("subject") or "")')
printf '%s' "$evidence" | python3 -c 'import json,sys; v=json.load(sys.stdin); print(json.dumps({k:v[k] for k in ("org_count","member_count","approved_profile_count")},sort_keys=True))'
unset evidence
if [[ ! "$subject" =~ ^[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}$ ]]; then
  echo 'EXACT_KEYCLOAK_ACCOUNT_NOT_RESOLVED'; exit 0
fi
# Keycloak PostgreSQL readback: exact realm account, direct/group/composite
# effective realm roles. No writes or role assignments. Unknown schema fails closed.
if ! result=$(kc_sql -v subject="$subject" 2>/dev/null <<'SQL'
WITH RECURSIVE target_realm AS (
 SELECT id FROM public.realm WHERE name='moon'
), target_user AS (
 SELECT u.id,u.enabled FROM public.user_entity u JOIN target_realm r ON u.realm_id=r.id
 WHERE u.id=:'subject'
), groups(id) AS (
 SELECT g.id FROM public.user_group_membership m JOIN target_user u ON m.user_id=u.id
 JOIN public.keycloak_group g ON m.group_id=g.id
 UNION
 SELECT p.id FROM groups c JOIN public.keycloak_group g ON g.id=c.id
 JOIN public.keycloak_group p ON p.id=g.parent_group
), direct_roles(id) AS (
 SELECT m.role_id FROM public.user_role_mapping m JOIN target_user u ON m.user_id=u.id
), effective_roles(id) AS (
 (SELECT id FROM direct_roles
 UNION
 SELECT m.role_id FROM public.group_role_mapping m JOIN groups g ON g.id=m.group_id)
 UNION
 SELECT c.child_role FROM public.composite_role c JOIN effective_roles e ON c.composite=e.id
), realm_roles AS (
 SELECT k.id,k.name FROM public.keycloak_role k JOIN target_realm r ON k.realm_id=r.id
 WHERE NOT k.client_role
)
SELECT json_build_object(
 'keycloak_account_count',(SELECT count(*) FROM target_user),
 'account_enabled',COALESCE((SELECT bool_and(enabled) FROM target_user),false),
 'company_realm_role_exists',EXISTS(SELECT 1 FROM realm_roles WHERE name='company'),
 'direct_company_role',EXISTS(SELECT 1 FROM direct_roles d JOIN realm_roles r ON r.id=d.id WHERE r.name='company'),
 'effective_company_role',EXISTS(SELECT 1 FROM effective_roles e JOIN realm_roles r ON r.id=e.id WHERE r.name='company'),
 'conflicting_business_role',EXISTS(SELECT 1 FROM effective_roles e JOIN realm_roles r ON r.id=e.id WHERE r.name IN ('startup','system_admin','product_owner','evaluator','finance','supervisor','auditor','creative_house_manager','creative_house_user','organization_manager','organization_user','moon_internal_user')));
SQL
); then echo 'KEYCLOAK_READ_ONLY_QUERY_FAILED'; exit 1; fi
unset subject
printf '%s' "$result" | python3 -c 'import json,sys; v=json.load(sys.stdin); keys=("keycloak_account_count","account_enabled","company_realm_role_exists","direct_company_role","effective_company_role","conflicting_business_role"); assert set(v)==set(keys); assert type(v["keycloak_account_count"]) is int; assert all(type(v[k]) is bool for k in keys[1:]); print(json.dumps(v,sort_keys=True))'
unset result
# Inspect only the custom mapper's presence and access-token emission flag.
# A missing custom mapper alone is not proof of missing standard realm roles.
if ! mapper=$(kc_sql 2>/dev/null <<'SQL'
SELECT json_build_object(
 'moon_web_client_count',count(DISTINCT c.id),
 'flat_company_mapper_count',count(DISTINCT p.id) FILTER (WHERE p.protocol_mapper_name='oidc-usermodel-realm-role-mapper' AND cfg.value='roles'),
 'flat_mapper_access_token_enabled',COALESCE(bool_or(p.protocol_mapper_name='oidc-usermodel-realm-role-mapper' AND cfg.value='roles' AND token.value='true'),false),
 'full_scope_allowed',COALESCE(bool_and(c.full_scope_allowed),false))
FROM public.client c JOIN public.realm r ON r.id=c.realm_id
LEFT JOIN public.protocol_mapper p ON p.client_id=c.id
LEFT JOIN public.protocol_mapper_config cfg ON cfg.protocol_mapper_id=p.id AND cfg.name='claim.name'
LEFT JOIN public.protocol_mapper_config token ON token.protocol_mapper_id=p.id AND token.name='access.token.claim'
WHERE r.name='moon' AND c.client_id='moon-web';
SQL
); then echo 'KEYCLOAK_MAPPER_QUERY_FAILED'; exit 1; fi
printf '%s' "$mapper" | python3 -c 'import json,sys; v=json.load(sys.stdin); keys=("moon_web_client_count","flat_company_mapper_count","flat_mapper_access_token_enabled","full_scope_allowed"); assert set(v)==set(keys); assert all(type(v[k]) is int for k in keys[:2]); assert all(type(v[k]) is bool for k in keys[2:]); print(json.dumps(v,sort_keys=True))'
echo 'COMPANY_ROLE_READ_ONLY_DIAGNOSTIC_COMPLETE'
