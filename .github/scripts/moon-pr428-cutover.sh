#!/usr/bin/env bash
# Exact PR428 coordinated release. No downgrade, no deletion of live volumes.
set -Eeuo pipefail
umask 077
dir=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd)
prod=/opt/moon/app/deploy/production
release=04c220e04dc8c7c2a2fe707476645f6e2894905d
old=08b1bbd65a6a659002c697cf57e56d3f985e8bc9
backup_root=/opt/moon/backups
env_file=$prod/.env.production
compose_file=$prod/compose.yaml
test ! -L "$backup_root" && test -d "$backup_root"
exec 9>/opt/moon/.pr428-release.lock
flock -n 9
unset MOON_IMAGE_TAG MOON_API_IMAGE_TAG COMPOSE_FILE COMPOSE_PROJECT_NAME
base=(docker compose --project-name moon-platform --project-directory "$prod" --env-file "$env_file" -f "$compose_file")
python3 "$dir/moon-pr428-attest-loaded-images.py"
test "$(df -PB1 "$(docker info --format '{{.DockerRootDir}}')" | awk 'NR==2 {print $4}')" -ge 3221225472
grep -v '^#' "$dir/pr428-migration-manifest.txt" > "$dir/full-history"
head -n 48 "$dir/full-history" > "$dir/old-history"
test "$(wc -l < "$dir/full-history")" -eq 49

B=$(mktemp -d "$backup_root/pr428-cutover-XXXXXXXX")
echo "CUTOVER_EVIDENCE_DIRECTORY $B"
phase=preflight
test_db=""
test_api=""
next_yaml=""
next_env=""
public_health() {
  local path
  for path in /health/live /health/ready /projects/; do
    curl -fsS --retry 8 --retry-connrefused --retry-delay 2 --max-time 10 "https://mahcsr.ir$path" -o /dev/null || return 1
  done
}
cleanup() {
  local rc=$?
  trap - EXIT INT TERM HUP
  set +e
  if [[ -n "$test_api" ]]; then docker rm -fv "$test_api" >/dev/null 2>&1 || true; fi
  if [[ -n "$test_db" ]]; then docker rm -fv "$test_db" >/dev/null 2>&1 || true; fi
  if [[ -n "$next_yaml" ]]; then rm -f -- "$next_yaml"; fi
  if [[ -n "$next_env" ]]; then rm -f -- "$next_env"; fi
  if [[ "$rc" -ne 0 ]]; then
    printf '%s\n' "$phase" > "$B/failed-phase"
    if [[ "$phase" == quiescing || "$phase" == backup ]]; then
      # No migration was attempted. Restart only the original containers.
      if docker start "${ids[api]}" "${ids[web]}" "${ids[keycloak]}" >/dev/null && docker start "${ids[gateway]}" >/dev/null && public_health; then
        echo ORIGINAL_BASELINE_RESTARTED
      else
        echo ORIGINAL_BASELINE_REQUIRES_OPERATOR
      fi
    elif [[ "$phase" == migrating || "$phase" == activating ]]; then
      # DB may have changed. Never restore or downgrade over possible later writes.
      "${base[@]}" stop -t 45 gateway api web keycloak > "$B/failure-quiesce.log" 2>&1
      echo CUTOVER_FAILED_REQUIRES_OPERATOR_RECOVERY
    fi
    echo "CUTOVER_FAILED_PHASE $phase"
  fi
  exit "$rc"
}
trap cleanup EXIT
trap 'exit 130' INT
trap 'exit 143' TERM HUP
one() {
  local service=$1 id
  if [[ "$service" == moon-login-otp-db ]]; then
    # Known exact container from the successful live backup/restore.
    id=$(docker inspect -f '{{.Id}}' moon-platform-moon-login-otp-db-1) || return 1
  else
    id=$("${base[@]}" ps -q "$service") || return 1
  fi
  [[ "$id" =~ ^[a-f0-9]{64}$ ]] || return 1
  test "$(docker inspect -f '{{.State.Running}}' "$id")" = true || return 1
  printf '%s\n' "$id"
}
history() {
  docker exec -e 'PGOPTIONS=-c default_transaction_read_only=on -c statement_timeout=15000' "$1" psql -X -qAt -v ON_ERROR_STOP=1 -U moon -d moon -c 'SELECT "MigrationId" FROM public."__EFMigrationsHistory" ORDER BY "MigrationId"'
}
declare -A ids
for s in api web keycloak gateway moon-db keycloak-db moon-login-otp-db; do
  ids[$s]=$(one "$s")
  docker inspect -f '{{.Config.Image}} {{.Image}}' "${ids[$s]}" >> "$B/previous-images"
done
# Protect recovery metadata locally; never emit the container environment.
docker inspect "${ids[moon-login-otp-db]}" > "$B/otp-runtime-inspect.json"
python3 - "$B/otp-runtime-inspect.json" <<'PY'
import json,sys
x=json.load(open(sys.argv[1]))[0]
assert x["Name"] == "/moon-platform-moon-login-otp-db-1"
assert x["State"]["Running"] and x["State"]["Health"]["Status"] == "healthy"
assert not x["HostConfig"].get("PortBindings")
assert x["HostConfig"]["NetworkMode"] not in ("host", "none")
assert any(m["Type"]=="volume" and m["RW"] and m["Destination"].startswith("/var/lib/postgresql") for m in x["Mounts"])
PY
test "$(docker inspect -f '{{.Image}}' "${ids[moon-login-otp-db]}")" = "$(docker inspect -f '{{.Image}}' "${ids[moon-db]}")"
otp_role=$(docker exec "${ids[moon-login-otp-db]}" sh -ec '
  psql -X -qAt -v ON_ERROR_STOP=1 -U "$POSTGRES_USER" -d "${POSTGRES_DB:-$POSTGRES_USER}" -c "SELECT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = '\''moon_login_otp'\'')"
')
test "$otp_role" = t
echo OTP_RUNTIME_IDENTITY_VERIFIED
test "$(docker inspect -f '{{.Config.Image}}' "${ids[api]}")" = "moon-platform/api:$old"
test "$(docker inspect -f '{{.Config.Image}}' "${ids[web]}")" = "moon-platform/web:$old"
for s in api web; do
  test "$(docker image inspect -f '{{.Id}}' "moon-platform/$s:$old")" = "$(docker inspect -f '{{.Image}}' "${ids[$s]}")"
done
history "${ids[moon-db]}" | cmp - "$dir/old-history"
# Prepare a minimal, persistent edit from the actual live configuration.
next_yaml="$prod/.pr428-next-$$.yaml"
next_env="$prod/.pr428-next-$$.env"
cp -- "$compose_file" "$next_yaml"
python3 - "$env_file" "$next_env" "$old" "$release" <<'PY'
import pathlib,re,sys
source,target,old,new=sys.argv[1:]
s=pathlib.Path(source).read_text()
for key in ("MOON_IMAGE_TAG","MOON_API_IMAGE_TAG"):
    p=r"(?m)^"+key+r"="+re.escape(old)+r"$"
    s,n=re.subn(p,key+"="+new,s)
    assert n==1, "unexpected live tag setting"
with pathlib.Path(target).open("x") as f: f.write(s)
PY
next=(docker compose --project-name moon-platform --project-directory "$prod" --env-file "$next_env" -f "$next_yaml")
"${base[@]}" --profile migrations config --format json > "$B/before-config.json"
"${next[@]}" --profile migrations config --format json > "$B/next-config.json"
python3 - "$B/before-config.json" "$B/next-config.json" "$old" "$release" <<'PY'
import json,sys
a,b,old,new=sys.argv[1:]
before=json.load(open(a)); after=json.load(open(b))
for name,kind in (("api","api"),("migrate","api"),("web","web")):
    service=before["services"][name]
    assert service["image"]=="moon-platform/"+kind+":"+old
    service["image"]="moon-platform/"+kind+":"+new
assert before==after, "unexpected live configuration diff"
for name in ("api","migrate"):
    e=after["services"][name]["environment"]
    assert e.get("Database__MigrateOnStartup")=="false"
    assert e.get("ExternalServices__Payment__Provider")=="Disabled"
    assert e.get("ExternalServices__Sms__PaymentConfirmationEnabled")=="false"
    assert e.get("ExternalServices__Sms__GuestCheckoutEnabled")=="false"
    assert e.get("Messaging__OutboxDispatchEnabled")=="false"
assert after["services"]["migrate"]["environment"]["Database__MigrateOnly"]=="true"
print("ONLY_IMAGE_TAGS_CHANGED")
PY
# API/Web are recreated: their current image/environment must match the admitted
# configuration. Identity, ingress and databases are NOT recreated: retain their
# exact existing containers even where a separately administered runtime differs
# from the stock Compose definition. Preserve their complete inspection locally.
for s in api web keycloak gateway moon-db keycloak-db moon-login-otp-db; do
  docker inspect "${ids[$s]}" > "$B/$s-runtime.json"
  python3 - "$B/before-config.json" "$s" "$B/$s-runtime.json" <<'PY'
import json,sys
services=json.load(open(sys.argv[1]))["services"]
name=sys.argv[2]
container=json.load(open(sys.argv[3]))[0]
actual=container["Config"]
assert container["State"]["Running"], "service not running: "+name
if name=="moon-login-otp-db" and name not in services:
    print("RUNTIME_INDEPENDENT_OTP_VERIFIED")
    sys.exit(0)
cfg=services[name]
env=dict(v.split("=",1) for v in actual["Env"])
diff=sorted(k for k,v in cfg.get("environment",{}).items() if env.get(k)!=v)
image_diff=cfg["image"]!=actual["Image"]
if name in ("api","web"):
    assert not image_diff, "recreated service image drift: "+name
    assert not diff, "recreated service environment drift: "+name+" keys="+",".join(diff)
elif name=="keycloak":
    assert actual["Image"]=="moon-platform/keycloak:f8bdad2639c043806f5ff9a09f8a4f87494045d2", "unexpected custom identity image"
    assert container["Image"]=="sha256:2734286d16b7b45009891c57bfa80cf2c91a131fbe0361cfa2bf76a283f050ac", "unexpected identity image digest"
    print("CUSTOM_IDENTITY_CONTAINER_PRESERVED")
elif name=="gateway":
    assert actual["Image"]=="public.ecr.aws/docker/library/caddy:2.10.2-alpine"
    assert container["Image"]=="sha256:4c6e91c6ed0e2fa03efd5b44747b625fec79bc9cd06ac5235a779726618e530d"
    assert not image_diff and not diff, "gateway configuration drift"
else:
    assert container["Image"]=="sha256:0115267ab5a509022df9319c77be365cef335adb71556c75f60f5360ee247e71", "unexpected database image"
    assert not image_diff and not diff, "database configuration drift: "+name
print("RUNTIME_VERIFIED",name)
PY
done
echo CURRENT_RUNTIME_CONFIG_VERIFIED
# Capture a fresh consistent 48-migration snapshot while the old service remains live.
# Test only the new additive migration on the isolated restored snapshot.
phase=rehearsal
docker exec "${ids[moon-db]}" sh -ec 'pg_dump -U "$POSTGRES_USER" -d "${POSTGRES_DB:-$POSTGRES_USER}" -Fc' > "$B/rehearsal-baseline.dump"
test -s "$B/rehearsal-baseline.dump"
(cd "$B" && sha256sum rehearsal-baseline.dump > REHEARSAL_SHA256SUMS && sha256sum -c REHEARSAL_SHA256SUMS)
history "${ids[moon-db]}" | cmp - "$dir/old-history"
echo FRESH_48_MIGRATION_SNAPSHOT_CAPTURED
test_db="pr428-rehearsal-db-$$"
test_api="pr428-rehearsal-api-$$"
pw=$(openssl rand -hex 32)
pg_image=$(docker inspect -f '{{.Image}}' "${ids[moon-db]}")
docker run -d --name "$test_db" --pull never --network none --restart=no \
  -e POSTGRES_USER=moon -e POSTGRES_DB=moon -e POSTGRES_PASSWORD="$pw" "$pg_image" >/dev/null
ready=false
for i in $(seq 1 60); do
  if docker exec "$test_db" pg_isready -h 127.0.0.1 -U moon -d moon >/dev/null 2>&1; then ready=true; break; fi
  sleep 2
done
test "$ready" = true
docker exec -i "$test_db" pg_restore --exit-on-error --single-transaction -U moon -d moon < "$B/rehearsal-baseline.dump" > "$B/rehearsal-restore.log" 2>&1
history "$test_db" | cmp - "$dir/old-history"
docker run --rm --name "$test_api" --pull never --network "container:$test_db" \
  -e ASPNETCORE_ENVIRONMENT=Production -e Database__MigrateOnly=true \
  -e "ConnectionStrings__Postgres=Host=127.0.0.1;Port=5432;Database=moon;Username=moon;Password=$pw;Search Path=public,moon" \
  "moon-platform/api:$release" > "$B/rehearsal-migrate.log" 2>&1
test_api=""
history "$test_db" | cmp - "$dir/full-history"
docker rm -fv "$test_db" >/dev/null
test_db=""
unset pw
echo REAL_BACKUP_MIGRATION_REHEARSAL_49_VERIFIED

# Only now begin a short maintenance interval. All known application/identity
# writers are stopped; database containers remain intact.
phase=quiescing
printf '%s\n' "$phase" > "$B/state"
docker stop -t 45 "${ids[gateway]}" >/dev/null
docker stop -t 60 "${ids[api]}" "${ids[web]}" "${ids[keycloak]}" >/dev/null
for s in gateway api web keycloak; do
  test "$(docker inspect -f '{{.State.Running}}' "${ids[$s]}")" = false
done
phase=backup
printf '%s\n' "$phase" > "$B/state"
for s in moon-db keycloak-db moon-login-otp-db; do
  c="${ids[$s]}"
  # Wait for the stopped writers' connections to disappear. Unknown clients block.
  quiet=false
  for i in $(seq 1 15); do
    count=$(docker exec "$c" sh -ec '
      psql -X -qAt -v ON_ERROR_STOP=1 -U "$POSTGRES_USER" -d "${POSTGRES_DB:-$POSTGRES_USER}" -c "SELECT count(*) FROM pg_stat_activity WHERE backend_type = '\''client backend'\'' AND pid <> pg_backend_pid()"
    ')
    if [[ "$count" == 0 ]]; then quiet=true; break; fi
    sleep 2
  done
  test "$quiet" = true
  docker exec "$c" sh -ec 'pg_dump -U "$POSTGRES_USER" -d "${POSTGRES_DB:-$POSTGRES_USER}" -Fc' > "$B/$s.dump"
  test -s "$B/$s.dump"
  docker exec -i "$c" pg_restore -l < "$B/$s.dump" > /dev/null
  # Full globals include password verifiers: restricted server-only recovery material.
  docker exec "$c" sh -ec 'pg_dumpall -U "$POSTGRES_USER" --globals-only' > "$B/$s.globals.sql"
  test -s "$B/$s.globals.sql"
  echo "FINAL_BACKUP_OK $s"
done
tar -C "$prod" -czf "$B/production-config.tar.gz" .env.production compose.yaml Caddyfile
(cd "$B" && sha256sum *.dump *.globals.sql production-config.tar.gz previous-images otp-runtime-inspect.json *-runtime.json > SHA256SUMS && sha256sum -c SHA256SUMS)
history "${ids[moon-db]}" | cmp - "$dir/old-history"
sync -f "$B"
echo FINAL_QUIESCED_BACKUPS_VERIFIED

phase=migrating
printf '%s\n' "$phase" > "$B/state"
"${next[@]}" --profile migrations run --rm --no-deps --no-TTY --pull never migrate < /dev/null > "$B/production-migrate.log" 2>&1
history "${ids[moon-db]}" | cmp - "$dir/full-history"
echo PRODUCTION_MIGRATIONS_49_VERIFIED

phase=activating
printf '%s\n' "$phase" > "$B/state"
# Persist only validated changes. No checkout/reset of the live repository.
cmp "$next_yaml" "$compose_file"
rm -f -- "$next_yaml"
next_yaml=""
chmod 600 "$next_env"
mv -f -- "$next_env" "$env_file"
next_env=""
"${base[@]}" --profile migrations config --format json | cmp - "$B/next-config.json"
docker start "${ids[keycloak]}" >/dev/null
"${base[@]}" up -d --no-deps --no-build --pull never --wait --wait-timeout 120 api web
for s in api web; do
  id=$(one "$s")
  test "$(docker inspect -f '{{.Config.Image}}' "$id")" = "moon-platform/$s:$release"
  test "$(docker inspect -f '{{.Image}}' "$id")" = "$(docker image inspect -f '{{.Id}}' "moon-platform/$s:$release")"
done
web_id=$(one web)
ready=false
for i in $(seq 1 60); do
  if docker exec "$web_id" wget -q -O /dev/null http://api:8080/health/ready &&
     docker exec "$web_id" wget -q -O /dev/null http://keycloak:8080/identity/realms/moon/.well-known/openid-configuration; then
    ready=true
    break
  fi
  sleep 2
done
test "$ready" = true
for s in moon-db keycloak-db moon-login-otp-db keycloak; do
  test "$(one "$s")" = "${ids[$s]}"
done
docker start "${ids[gateway]}" >/dev/null
test "$(one gateway)" = "${ids[gateway]}"
public_health
for path in / /panel/admin /panel/admin/support-requests /identity/realms/moon/.well-known/openid-configuration; do
  curl -fsS --retry 5 --retry-connrefused --max-time 10 "https://mahcsr.ir$path" -o /dev/null
done
code=$(curl -sS --max-time 10 -o /dev/null -w '%{http_code}' https://mahcsr.ir/api/v1/me)
test "$code" = 401
code=$(curl -sS --max-time 10 -o /dev/null -w '%{http_code}' https://mahcsr.ir/identity/admin/)
test "$code" = 403
history "${ids[moon-db]}" | cmp - "$dir/full-history"
# Read-only public endpoint check; never log configured URLs or mutate settings.
if ! curl -fsS --max-time 10 https://mahcsr.ir/api/v1/public/footer-contact | python3 -c 'import json,sys; x=json.load(sys.stdin); assert isinstance(x.get("revision"),int); print("PUBLIC_FOOTER_CONFIGURED_COUNT",sum(bool(x.get(k)) for k in ("instagramUrl","linkedInUrl","telegramUrl","baleUrl")))'; then
  echo PUBLIC_FOOTER_DIAGNOSTIC_UNVERIFIED
fi
phase=complete
printf '%s\n' "$phase" > "$B/state"
echo PRODUCTION_PR428_CUTOVER_VERIFIED
