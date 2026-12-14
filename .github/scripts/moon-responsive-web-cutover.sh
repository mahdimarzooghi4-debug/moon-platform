#!/usr/bin/env bash
# Exact verified frontend-only release. No migration, no database or identity restart.
set -Eeuo pipefail
umask 077
dir=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd)
prod=/opt/moon/app/deploy/production
release=e486e371a770417bc4f529c2dfeaf892ad2c349f
old=84d5a8541e53a866732ee1ac820720cf3ef03bd4
api_baseline=04c220e04dc8c7c2a2fe707476645f6e2894905d
env_file="$prod/.env.production"
compose_file="$prod/compose.yaml"
exec 9>/opt/moon/.web-release.lock
flock -n 9
unset MOON_IMAGE_TAG MOON_API_IMAGE_TAG COMPOSE_FILE COMPOSE_PROJECT_NAME
base=(docker compose --project-name moon-platform --project-directory "$prod" --env-file "$env_file" -f "$compose_file")
python3 "$dir/moon-responsive-attest-loaded-images.py"
test ! -L /opt/moon/backups && test -d /opt/moon/backups
B=$(mktemp -d /opt/moon/backups/responsive-web-XXXXXXXX)
echo "WEB_RELEASE_EVIDENCE_DIRECTORY $B"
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
 docker inspect -f '{{.Config.Image}} {{.Image}}' "${ids[$s]}" >> "$B/previous-images"
done
for s in api web; do
 tag="$old"
 if [[ "$s" == api ]]; then tag="$api_baseline"; fi
 test "$(docker inspect -f '{{.Config.Image}}' "${ids[$s]}")" = "moon-platform/$s:$tag"
 test "$(docker inspect -f '{{.Image}}' "${ids[$s]}")" = "$(docker image inspect -f '{{.Id}}' "moon-platform/$s:$tag")"
done
health() {
 local path code
 # The public Keycloak discovery alias returns 404 on the current live baseline.
 # This frontend-only cutover verifies the API and public web routes; Keycloak's
 # running container identity is separately required to remain unchanged.
 for path in /health/live /health/ready / /projects/ /panel/admin; do
  code=$(curl -sS --retry 5 --retry-connrefused --retry-delay 2 --max-time 10 -o /dev/null -w '%{http_code}' "https://mahcsr.ir$path") || {
   echo "RELEASE_HEALTH_CHECK_FAILED $path connection"
   return 1
  }
  if [[ "$code" != 200 ]]; then
   echo "RELEASE_HEALTH_CHECK_FAILED $path HTTP $code"
   return 1
  fi
 done
}
health
history() {
 docker exec -e 'PGOPTIONS=-c default_transaction_read_only=on -c statement_timeout=15000' "${ids[moon-db]}" psql -X -qAt -v ON_ERROR_STOP=1 -U moon -d moon -c 'SELECT "MigrationId" FROM public."__EFMigrationsHistory" ORDER BY "MigrationId"'
}
grep -v '^#' "$dir/pr428-migration-manifest.txt" > "$B/expected-history"
test "$(wc -l < "$B/expected-history")" -eq 49
history | cmp - "$B/expected-history"
cp -- "$env_file" "$B/previous.env"
tar -C "$prod" -czf "$B/production-config.tar.gz" .env.production compose.yaml Caddyfile
(cd "$B" && sha256sum previous.env production-config.tar.gz previous-images expected-history > SHA256SUMS && sha256sum -c SHA256SUMS)
next_env="$prod/.responsive-web-next-$$.env"
changed=false
cleanup() {
 local rc=$?
 trap - EXIT INT TERM HUP
 set +e
 rm -f -- "$next_env"
 if [[ "$rc" -ne 0 && "$changed" == true ]]; then
  # Only the web tag changed. Restore this exact saved configuration and prior web image.
  restore="$prod/.responsive-web-restore-$$.env"
  cp -- "$B/previous.env" "$restore" && chmod 600 "$restore" && mv -f -- "$restore" "$env_file"
  if "${base[@]}" up -d --no-deps --no-build --pull never --wait --wait-timeout 120 web && health; then
   echo PRIOR_WEB_RESTORED
  else
   echo WEB_RECOVERY_REQUIRES_OPERATOR
  fi
 fi
 exit "$rc"
}
trap cleanup EXIT
trap 'exit 130' INT
trap 'exit 143' TERM HUP
python3 - "$env_file" "$next_env" "$old" "$release" "$api_baseline" <<'PY'
import pathlib,re,sys
source,target,old,new,api=sys.argv[1:]
s=pathlib.Path(source).read_text()
s,n=re.subn(r"(?m)^MOON_IMAGE_TAG="+re.escape(old)+r"$","MOON_IMAGE_TAG="+new,s)
assert n==1
assert re.search(r"(?m)^MOON_API_IMAGE_TAG="+re.escape(api)+r"$",s)
with pathlib.Path(target).open("x") as f: f.write(s)
PY
next=(docker compose --project-name moon-platform --project-directory "$prod" --env-file "$next_env" -f "$compose_file")
"${base[@]}" --profile migrations config --format json > "$B/before-config.json"
"${next[@]}" --profile migrations config --format json > "$B/next-config.json"
docker inspect "${ids[web]}" > "$B/web-runtime.json"
python3 - "$B/before-config.json" "$B/next-config.json" "$B/web-runtime.json" "$old" "$release" "$api_baseline" <<'PY'
import json,sys
a,b,c,old,new,api=sys.argv[1:]
before=json.load(open(a));after=json.load(open(b));runtime=json.load(open(c))[0]["Config"]
web=before["services"]["web"]
assert web["image"]==runtime["Image"]=="moon-platform/web:"+old
env=dict(x.split("=",1) for x in runtime["Env"])
assert all(env.get(k)==v for k,v in web.get("environment",{}).items())
assert before["services"]["api"]["image"]=="moon-platform/api:"+api
assert before["services"]["migrate"]["image"]=="moon-platform/api:"+api
web["image"]="moon-platform/web:"+new
assert before==after, "unexpected config diff"
print("ONLY_WEB_IMAGE_TAG_CHANGED")
PY
chmod 600 "$next_env"
changed=true
mv -f -- "$next_env" "$env_file"
"${base[@]}" --profile migrations config --format json | cmp - "$B/next-config.json"
"${base[@]}" up -d --no-deps --no-build --pull never --wait --wait-timeout 120 web
id=$(one web)
test "$(docker inspect -f '{{.Config.Image}}' "$id")" = "moon-platform/web:$release"
test "$(docker inspect -f '{{.Image}}' "$id")" = "$(docker image inspect -f '{{.Id}}' "moon-platform/web:$release")"
for s in api keycloak gateway moon-db keycloak-db moon-login-otp-db; do test "$(one "$s")" = "${ids[$s]}"; done
history | cmp - "$B/expected-history"
health
test "$(curl -sS --max-time 10 -o /dev/null -w '%{http_code}' https://mahcsr.ir/api/v1/me)" = 401
changed=false
echo WEB_ONLY_RELEASE_VERIFIED
# Check media availability without disclosing metadata, downloading full video, or mutating it.
for endpoint in meta media; do
 if [[ "$endpoint" == meta ]]; then
  code=$(curl -sS --max-time 10 -o /dev/null -w '%{http_code}' https://mahcsr.ir/api/v1/public/content/hero/meta) || code=unverified
 else
  code=$(curl -sS --range 0-0 --max-filesize 1048576 --max-time 10 -o /dev/null -w '%{http_code}' https://mahcsr.ir/api/v1/public/content/hero) || code=unverified
 fi
 echo "HERO_${endpoint}_HTTP $code"
done
