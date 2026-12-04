#!/usr/bin/env bash
set -Eeuo pipefail
umask 077

[[ "${IMAGE_TAG:-}" =~ ^[a-f0-9]{40}$ ]]
[[ "${MIGRATION_COMPOSE_PATH:-}" == /opt/moon/.moon-migrate-compose-*.yaml ]]

prod=/opt/moon/app/deploy/production
env_file="$prod/.env.production"
compose_file="$prod/compose.yaml"
test -f "$env_file" && test ! -L "$env_file"
test "$(stat -c %a "$env_file")" = 600
test -f "$compose_file" && test ! -L "$compose_file"
test -f "$MIGRATION_COMPOSE_PATH" && test ! -L "$MIGRATION_COMPOSE_PATH"

base=(docker compose --project-name moon-platform --project-directory "$prod" --env-file "$env_file" -f "$compose_file")
"${base[@]}" config --quiet

one() {
  local service="$1"
  local -a ids
  mapfile -t ids < <("${base[@]}" ps -q "$service")
  test "${#ids[@]}" -eq 1
  test "$(docker inspect -f '{{.State.Running}}' "${ids[0]}")" = true
  printf '%s\n' "${ids[0]}"
}

api_id=$(one api)
web_id=$(one web)
keycloak_id=$(one keycloak)
db_id=$(one moon-db)
keycloak_db_id=$(one keycloak-db)
old_api_ref=$(docker inspect -f '{{.Config.Image}}' "$api_id")
old_web_ref=$(docker inspect -f '{{.Config.Image}}' "$web_id")
old_api_image_id=$(docker inspect -f '{{.Image}}' "$api_id")
old_web_image_id=$(docker inspect -f '{{.Image}}' "$web_id")
keycloak_image_id=$(docker inspect -f '{{.Image}}' "$keycloak_id")
db_image_id=$(docker inspect -f '{{.Image}}' "$db_id")
keycloak_db_image_id=$(docker inspect -f '{{.Image}}' "$keycloak_db_id")
[[ "$old_api_ref" =~ ^moon-platform/api:[a-f0-9]{40}$ ]]
[[ "$old_web_ref" =~ ^moon-platform/web:[a-f0-9]{40}$ ]]
docker image inspect "moon-platform/api:$IMAGE_TAG" >/dev/null
docker image inspect "moon-platform/web:$IMAGE_TAG" >/dev/null
available_bytes=$(df -PB1 / | awk 'NR == 2 { print $4 }')
test "${available_bytes:-0}" -ge 500000000

probe() {
  for route in /health/live /health/ready /projects/ /projects/00b3879c-aad1-4db8-9716-bbbc7c04242f; do
    curl -fsS --retry 5 --retry-connrefused --retry-delay 2 --max-time 15 "https://mahcsr.ir$route" -o /dev/null
  done
}

backup_root=/opt/moon/backups
test ! -L "$backup_root"
install -d -m 700 "$backup_root"
backup_dir="$backup_root/coordinated-project-$IMAGE_TAG-${RUN_ID:-manual}-${RUN_ATTEMPT:-1}"
test ! -e "$backup_dir" && test ! -L "$backup_dir"
install -d -m 700 "$backup_dir"
cp --preserve=mode,timestamps "$env_file" "$backup_dir/env.production.before"
chmod 600 "$backup_dir/env.production.before"
printf '{"releaseSha":"%s","previousApiTag":"%s","previousApiImageId":"%s","previousWebTag":"%s","previousWebImageId":"%s","keycloakImageId":"%s","databaseImageId":"%s","keycloakDatabaseImageId":"%s"}\n' \
  "$IMAGE_TAG" "${old_api_ref#moon-platform/api:}" "$old_api_image_id" \
  "${old_web_ref#moon-platform/web:}" "$old_web_image_id" "$keycloak_image_id" "$db_image_id" "$keycloak_db_image_id" \
  > "$backup_dir/manifest.json"
chmod 600 "$backup_dir/manifest.json"

deploy_started=false
env_changed=false
rollback() {
  local status=$?
  trap - ERR
  if [ "$deploy_started" != true ]; then
    echo "RELEASE_ABORTED_BEFORE_SERVICE_CHANGE" >&2
    exit "$status"
  fi
  if [ "$env_changed" = true ]; then
    cp --preserve=mode,timestamps "$backup_dir/env.production.before" "$env_file" || echo "ROLLBACK_WARNING: could not restore env file" >&2
  fi
  local -a old=(${base[@]} -f "$backup_dir/rollback.json")
  if "${old[@]}" up -d --no-deps --no-build --pull never --wait --wait-timeout 180 api web \
    && test "$(docker inspect -f '{{.Config.Image}}' "$(one api)")" = "$old_api_ref" \
    && test "$(docker inspect -f '{{.Image}}' "$(one api)")" = "$old_api_image_id" \
    && test "$(docker inspect -f '{{.Config.Image}}' "$(one web)")" = "$old_web_ref" \
    && test "$(docker inspect -f '{{.Image}}' "$(one web)")" = "$old_web_image_id" \
    && test "$(one keycloak)" = "$keycloak_id" \
    && test "$(one moon-db)" = "$db_id" \
    && test "$(one keycloak-db)" = "$keycloak_db_id" \
    && probe; then
    echo "COORDINATED_RELEASE_ROLLBACK_VERIFIED" >&2
  else
    echo "COORDINATED_RELEASE_ROLLBACK_REQUIRES_OPERATOR" >&2
  fi
  exit "$status"
}

printf '{"services":{"api":{"image":"%s"},"web":{"image":"%s"}}}\n' \
  "$old_api_ref" "$old_web_ref" > "$backup_dir/rollback.json"
printf '{"services":{"api":{"image":"moon-platform/api:%s"},"web":{"image":"moon-platform/web:%s"}}}\n' \
  "$IMAGE_TAG" "$IMAGE_TAG" > "$backup_dir/new.json"
chmod 600 "$backup_dir/rollback.json" "$backup_dir/new.json"

# Take fresh logical backups immediately before the additive migration.
bash "$prod/backup-databases.sh" "$backup_dir/database"
(cd "$backup_dir/database" && sha256sum -c sha256-*.txt)

# This migration only adds a nullable organization reference, index, and FK.
# It is additive, so the existing API remains usable until the new containers start.
MOON_API_IMAGE_TAG="$IMAGE_TAG" MOON_IMAGE_TAG="$IMAGE_TAG" \
  docker compose --project-name moon-platform --project-directory "$prod" \
    --env-file "$env_file" -f "$MIGRATION_COMPOSE_PATH" --profile migrations \
    run --rm --no-deps migrate

trap rollback ERR
deploy_started=true
next=(${base[@]} -f "$backup_dir/new.json")
"${next[@]}" config --format json | python3 -c '
import json, sys
s = json.load(sys.stdin)["services"]
assert s["api"]["image"] == sys.argv[1]
assert s["web"]["image"] == sys.argv[2]
' "moon-platform/api:$IMAGE_TAG" "moon-platform/web:$IMAGE_TAG"
"${next[@]}" up -d --no-deps --no-build --pull never --wait --wait-timeout 180 api web
test "$(docker inspect -f '{{.Config.Image}}' "$(one api)")" = "moon-platform/api:$IMAGE_TAG"
test "$(docker inspect -f '{{.Config.Image}}' "$(one web)")" = "moon-platform/web:$IMAGE_TAG"
test "$(one keycloak)" = "$keycloak_id"
test "$(one moon-db)" = "$db_id"
test "$(one keycloak-db)" = "$keycloak_db_id"
probe

# Persist image tags only after the new API and Web pass health checks.
env_changed=true
python3 - "$env_file" "$IMAGE_TAG" <<'PY'
from pathlib import Path
import os, sys, tempfile

path = Path(sys.argv[1])
tag = sys.argv[2]
lines = path.read_text().splitlines()
keys = {"MOON_IMAGE_TAG": 0, "MOON_API_IMAGE_TAG": 0}
out = []
for line in lines:
    key = line.split("=", 1)[0] if "=" in line else ""
    if key in keys:
        keys[key] += 1
        if keys[key] > 1:
            raise SystemExit(f"Duplicate {key} in protected env file")
        out.append(f"{key}={tag}")
    else:
        out.append(line)
for key, count in keys.items():
    if count == 0:
        out.append(f"{key}={tag}")
fd, tmp = tempfile.mkstemp(prefix=path.name + ".tmp.", dir=path.parent, text=True)
try:
    with os.fdopen(fd, "w", encoding="utf-8") as f:
        f.write("\n".join(out) + "\n")
    os.chmod(tmp, 0o600)
    os.replace(tmp, path)
except Exception:
    try: os.unlink(tmp)
    except FileNotFoundError: pass
    raise
PY
"${base[@]}" config --format json | python3 -c '
import json, sys
s = json.load(sys.stdin)["services"]
assert s["api"]["image"] == sys.argv[1]
assert s["web"]["image"] == sys.argv[2]
' "moon-platform/api:$IMAGE_TAG" "moon-platform/web:$IMAGE_TAG"
"${base[@]}" up -d --no-deps --no-build --pull never --wait --wait-timeout 180 api web
test "$(docker inspect -f '{{.Config.Image}}' "$(one api)")" = "moon-platform/api:$IMAGE_TAG"
test "$(docker inspect -f '{{.Config.Image}}' "$(one web)")" = "moon-platform/web:$IMAGE_TAG"
test "$(one keycloak)" = "$keycloak_id"
test "$(one moon-db)" = "$db_id"
test "$(one keycloak-db)" = "$keycloak_db_id"
probe
trap - ERR
rm -f -- "$MIGRATION_COMPOSE_PATH"
echo "COORDINATED_PROJECT_RELEASE_VERIFIED"
printf 'Release backup: %s\n' "$backup_dir"
