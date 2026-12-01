\set ON_ERROR_STOP on
BEGIN TRANSACTION ISOLATION LEVEL REPEATABLE READ READ ONLY;

WITH membership_facts AS (
    SELECT m."UserId" AS user_id, m."OrganizationId" AS org_id,
           u."ExternalSubject" AS subject, r."Code" AS role_code,
           o."Type" AS org_type,
           count(*) OVER (PARTITION BY m."UserId") AS active_memberships
    FROM moon.memberships m
    JOIN moon.users u ON u."Id" = m."UserId" AND u."IsActive"
    JOIN moon.roles r ON r."Id" = m."RoleId"
    JOIN moon.organizations o ON o."Id" = m."OrganizationId" AND o."Status" = 'active'
    WHERE m."IsActive"
), latest AS (
    SELECT DISTINCT ON ("ScopeKey") "ScopeKey", "OrganizationId",
           "TargetUserId", "TargetSubject", "Kind"
    FROM moon.principal_designation_events
    ORDER BY "ScopeKey", "Revision" DESC
), inventory AS (
    SELECT f.*, CASE
        WHEN org_type = 'creative_house' THEN 'aineh'
        ELSE 'organization:' || org_id::text
    END AS scope
    FROM membership_facts f
    WHERE (org_type = 'creative_house' AND role_code IN ('product_owner','evaluator','creative_house_manager','creative_house_user'))
       OR (org_type IN ('emdad','supervisor') AND role_code IN ('supervisor','organization_manager','organization_user'))
)
SELECT jsonb_build_object(
    'activeCreativeHouseContexts', (SELECT count(*) FROM moon.organizations WHERE "Type" = 'creative_house' AND "Status" = 'active'),
    'roles', COALESCE(jsonb_object_agg(role_code, metrics), '{}'::jsonb)
)
FROM (
    SELECT role_code, jsonb_build_object(
        'activeMemberships', count(*),
        'membershipsOnMultiScopeAccounts', count(*) FILTER (WHERE active_memberships > 1),
        'matchingLatestAcceptance', count(*) FILTER (WHERE l."Kind" = 'ACCEPTED'
            AND l."OrganizationId" = i.org_id AND l."TargetUserId" = i.user_id AND l."TargetSubject" = i.subject)
    ) AS metrics
    FROM inventory i LEFT JOIN latest l ON l."ScopeKey" = i.scope
    GROUP BY role_code
) counts;

COMMIT;
