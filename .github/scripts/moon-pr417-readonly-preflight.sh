#!/usr/bin/env bash
# Read-only server inventory; no deploy, migration, backup or secret output.
set -Eeuo pipefail
umask 077
prod="${1:-/opt/moon/app/deploy/production}"
test -d "$prod" && test ! -L "$prod"
env_file="$prod/.env.production"
compose_file="$prod/compose.yaml"
test -f "$env_file" && test ! -L "$env_file"
test "$(stat -c %a "$env_file")" = 600
test -f "$compose_file" && test ! -L "$compose_file"
base=(docker compose --project-name moon-platform --project-directory "$prod" --env-file "$env_file" -f "$compose_file")
"${base[@]}" config --quiet
one() {
  local service="$1" ids
  mapfile -t ids < <("${base[@]}" ps -q "$service")
  test "${#ids[@]}" -eq 1
  [[ "${ids[0]}" =~ ^[a-f0-9]{64}$ ]]
  test "$(docker inspect -f '{{.State.Running}}' "${ids[0]}")" = true
  printf '%s\n' "${ids[0]}"
}
for service in api web keycloak moon-db keycloak-db gateway; do
  id=$(one "$service")
  ref=$(docker inspect -f '{{.Config.Image}}' "$id")
  digest=$(docker inspect -f '{{.Image}}' "$id")
  [[ "$ref" =~ ^[a-zA-Z0-9._:/@-]+$ && "$digest" =~ ^sha256:[a-f0-9]{64}$ ]]
  printf 'SERVICE %s %s %s\n' "$service" "$ref" "$digest"
  if [[ "$service" == api ]]; then api_ref="$ref"; fi
  if [[ "$service" == web ]]; then web_ref="$ref"; fi
  if [[ "$service" == moon-db ]]; then db_id="$id"; fi
done
# Only migration identifiers, not row contents. PostgreSQL explicitly read-only.
history=$(docker exec -e 'PGOPTIONS=-c default_transaction_read_only=on -c statement_timeout=15000' "$db_id" \
  psql -X -qAt -v ON_ERROR_STOP=1 -U moon -d moon \
  -c 'SELECT "MigrationId" FROM public."__EFMigrationsHistory" ORDER BY "MigrationId"')
expected=$(cat <<'EOF'
20260911163358_Phase0Foundation
20260911174913_Phase1Project
20260911175826_Phase1EvaluationDecision
20260911180818_Phase1Publish
20260911182407_Phase2Commitment
20260911184209_Phase2Payment
20260911185701_Phase2Ledger
20260911191616_Phase2OutboxThreshold
20260911194107_Phase3ExecutionReporting
20260911200553_Phase3ExecutionControls
20260911203019_Phase3ImpactCloseout
20260914165000_AdminManagementPersistence
20260914212000_AdminNewsImages
20261123190000_AdminTrustedCompanies
20261123200000_ProjectProposalData
20261125160000_StartupApplications
20261126110000_StartupApplicationAttachments
20261126123000_RetireAuditorRole
20261127120000_CompanyApplications
20261127130000_CompanyApplicationActivation
20261127140000_CompanyTaxOfficeCode
20261127150000_SupportTickets
20261128190000_SinglePanelMembershipAndStartupActivation
20261128200000_ProjectReceivingOrganizationFoundation
20261129120000_PrincipalDesignationHistoryFoundation
20261129130000_OfficialAccountHistoryFoundation
20261129140000_DelegatedCapabilityHistory
20261129150000_DirectFundingReceiptFoundation
20261129160000_DirectContributionReservations
20261129170000_IndividualReceiptContacts
20261130130000_IndividualReservationContacts
20261201150000_GovernedAccountRoleDefinitions
20261201170000_InternalUserRequests
20261201180000_InternalUserDisabledProvisioning
20261201190000_InternalUserActivation
20261201200000_UnifiedAinehUserIntent
20261201210000_AinehRequestCancellation
20261202135400_StartupApplicationRejection
20261202180000_ProjectCoverImages
20261202181000_ProjectPrivateDocuments
20261202223000_StartupBankAccounts
20261203120000_PublicFooterContactSettings
20261203153000_AdminUserProvisioningRequests
EOF
)
[[ "$history" =~ ^[0-9A-Za-z_[:space:]]+$ ]]
printf 'MIGRATIONS_BEGIN\n%s\nMIGRATIONS_END\n' "$history"
printf 'COMPOSE_SHA256 %s\n' "$(sha256sum "$compose_file" | cut -d' ' -f1)"
# Do not print env values. The health query is a read-only HTTP GET.
for path in /health/live /health/ready /projects/; do
  curl -fsS --max-time 15 "https://mahcsr.ir$path" -o /dev/null
  printf 'HEALTH %s OK\n' "$path"
done
if [[ "$api_ref" != moon-platform/api:9f25740bec9c7f26f48ccdd6a75ffab752067b11 && "$api_ref" != moon-platform/api:dd55074fe49b9d8b84e066ad3dd08639b34fdae3 ]]; then
  echo 'PREFLIGHT_BLOCKED_UNREVIEWED_API_BASELINE'
  exit 1
fi
if [[ ! "$web_ref" =~ ^moon-platform/web:[a-f0-9]{40}$ ]]; then
  echo 'PREFLIGHT_BLOCKED_UNPINNED_WEB'
  exit 1
fi
if [[ "$history" != "$expected" ]]; then
  echo 'PREFLIGHT_BLOCKED_MIGRATION_HISTORY_MISMATCH'
  exit 1
fi
echo 'PR417_READONLY_BASELINE_MATCHED'
# This is NOT a deployment or recovery approval. Compose hash and all image IDs require review.
