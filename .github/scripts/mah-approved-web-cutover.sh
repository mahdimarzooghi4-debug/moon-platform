#!/usr/bin/env bash
# Explicit operator execution only. Never run from an automatic push workflow.
set -Eeuo pipefail
umask 077
prod=/opt/moon/app/deploy/production
candidate=0206496898056a43d685dcefd54a108e9eefe074
baseline=0fd45130925f202fc9049bad5e08109e6de76feb
attested=sha256:61b422228bf65fc586a74c893bfd9d87db0c5d40173a1aba3bbef875060088fc
cover=b45dda1682a7217a4ce044f62f9e09f884951e0d
assetdir=/usr/share/nginx/html/assets/mah-hero
envfile="$prod/.env.production"
composefile="$prod/compose.yaml"
exec 9>/opt/moon/.web-release.lock
flock -n 9
unset MOON_IMAGE_TAG MOON_API_IMAGE_TAG COMPOSE_FILE COMPOSE_PROJECT_NAME
test -f "$envfile" && test ! -L "$envfile"
test -f "$composefile" && test ! -L "$composefile"
test -d /opt/moon/backups && test ! -L /opt/moon/backups
B=$(mktemp -d /opt/moon/backups/mah-cover-cutover-XXXXXXXX)
echo "EVIDENCE_DIRECTORY $B"
base=(docker compose --project-name moon-platform --project-directory "$prod" --env-file "$envfile" -f "$composefile")
nextenv=$(mktemp "$prod/.mah-cover-next-XXXXXXXX")
changed=0
oldweb=""
declare -A ids
one() {
  local id
  if [[ "$1" == moon-login-otp-db ]]; then
    id=$(docker inspect -f '{{.Id}}' moon-platform-moon-login-otp-db-1)
  else
    id=$("${base[@]}" ps -q "$1")
  fi
  [[ "$id" =~ ^[a-f0-9]{64}$ ]] || return 1
  [[ "$(docker inspect -f '{{.State.Running}}' "$id")" == true ]] || return 1
  printf '%s\n' "$id"
}
health() {
  local path code attempt ok
  for path in /health/live /health/ready / /projects /panel/admin /api/v1/public/footer-contact /identity/realms/moon/.well-known/openid-configuration /identity/realms/moon/protocol/openid-connect/certs; do
    ok=0
    for attempt in 1 2 3 4 5; do
      code=$(curl -sS --connect-timeout 5 --max-time 12 -o "$B/http-body" -w '%{http_code}' "https://mahcsr.ir$path") || code=000
      if [[ "$code" =~ ^2[0-9][0-9]$ ]]; then ok=1; break; fi
      sleep 2
    done
    echo "HEALTH $path $code"
    [[ "$ok" == 1 ]] || return 1
    if [[ "$path" == */openid-configuration ]]; then
      python3 - "$B/http-body" <<'PY' || return 1
import json,sys
assert json.load(open(sys.argv[1]))["issuer"]=="https://mahcsr.ir/identity/realms/moon"
PY
    fi
  done
  code=$(curl -sS --max-time 12 -o /dev/null -w '%{http_code}' https://mahcsr.ir/api/v1/me) || return 1
  [[ "$code" == 401 ]] || return 1
  echo "UNAUTHENTICATED_API 401"
  rm -f "$B/http-body"
}
unchanged() {
  local s
  for s in api keycloak gateway moon-db keycloak-db moon-login-otp-db; do
    [[ "$(one "$s")" == "${ids[$s]}" ]] || { echo "NON_WEB_SERVICE_CHANGED $s" >&2; return 1; }
  done
}
public_cover() {
  local name
  for name in "$@"; do
    curl -fsS --retry 3 --retry-all-errors --retry-delay 2 --max-time 15 "https://mahcsr.ir/assets/mah-hero/$name?verify=$(date +%s)" -o "$B/public-$name" || return 1
    [[ "$(git hash-object "$B/public-$name")" == "$cover" ]] || return 1
  done
}
cleanup() {
  local rc=$? restore id
  trap - EXIT INT TERM HUP
  set +e
  rm -f -- "$nextenv" "$B/http-body"
  if [[ "$rc" != 0 && "$changed" == 1 ]]; then
    echo "CUTOVER_FAILED_ROLLBACK_STARTED" >&2
    restore=$(mktemp "$prod/.mah-cover-restore-XXXXXXXX")
    if cp -- "$B/previous.env" "$restore" && chmod 600 "$restore" && mv -f -- "$restore" "$envfile" &&
      "${base[@]}" up -d --no-deps --no-build --pull never --wait --wait-timeout 120 web &&
      id=$(one web) &&
      [[ "$(docker inspect -f '{{.Config.Image}}' "$id")" == "moon-platform/web:$baseline" ]] &&
      [[ "$(docker inspect -f '{{.Image}}' "$id")" == "$oldweb" ]] &&
      docker cp "$B/landing.webp" "$id:$assetdir/landing.webp" &&
      docker cp "$B/landing-0e973307.webp" "$id:$assetdir/landing-0e973307.webp" &&
      health && public_cover landing.webp landing-0e973307.webp && unchanged; then
      echo "PREVIOUS_WEB_AND_APPROVED_COVER_RESTORED"
    else
      echo "ROLLBACK_REQUIRES_OPERATOR $B" >&2
    fi
  fi
  exit "$rc"
}
trap cleanup EXIT
trap 'exit 130' INT
trap 'exit 143' TERM HUP
test "$(docker image inspect -f '{{.Id}} {{.Os}} {{.Architecture}}' "moon-platform/web:$candidate")" = "$attested linux amd64"
for s in web api keycloak gateway moon-db keycloak-db moon-login-otp-db; do
  ids[$s]=$(one "$s")
  docker inspect -f '{{.Id}} {{.Config.Image}} {{.Image}}' "${ids[$s]}" >> "$B/previous-images.txt"
done
for s in web api; do
  test "$(docker inspect -f '{{.Config.Image}}' "${ids[$s]}")" = "moon-platform/$s:$baseline"
  test "$(docker inspect -f '{{.Image}}' "${ids[$s]}")" = "$(docker image inspect -f '{{.Id}}' "moon-platform/$s:$baseline")"
done
oldweb=$(docker inspect -f '{{.Image}}' "${ids[web]}")
health
public_cover landing.webp landing-0e973307.webp
cp -- "$envfile" "$B/previous.env"
cp -- "$composefile" "$B/previous-compose.yaml"
cp -- "$prod/Caddyfile" "$B/previous-Caddyfile"
for name in landing.webp landing-0e973307.webp; do
  docker cp "${ids[web]}:$assetdir/$name" "$B/$name"
  test "$(git hash-object "$B/$name")" = "$cover"
done
(cd "$B" && sha256sum previous.env previous-compose.yaml previous-Caddyfile previous-images.txt landing.webp landing-0e973307.webp > SHA256SUMS && sha256sum -c SHA256SUMS)
python3 - "$envfile" "$nextenv" "$baseline" "$candidate" <<'PY'
import pathlib,re,sys
src,dst,old,new=sys.argv[1:]
data=pathlib.Path(src).read_text()
assert re.search(r"(?m)^MOON_API_IMAGE_TAG="+re.escape(old)+r"$",data), "API tag not explicitly pinned"
data,n=re.subn(r"(?m)^MOON_IMAGE_TAG="+re.escape(old)+r"$","MOON_IMAGE_TAG="+new,data)
assert n==1, "unexpected web tag"
pathlib.Path(dst).write_text(data)
PY
next=(docker compose --project-name moon-platform --project-directory "$prod" --env-file "$nextenv" -f "$composefile")
"${base[@]}" --profile migrations config --format json > "$B/before-config.json"
"${next[@]}" --profile migrations config --format json > "$B/after-config.json"
python3 - "$B/before-config.json" "$B/after-config.json" "$baseline" "$candidate" <<'PY'
import json,sys
a,b,old,new=sys.argv[1:]
before=json.load(open(a));after=json.load(open(b))
assert before["services"]["web"]["image"]=="moon-platform/web:"+old
for name in ("api","migrate"):
    assert before["services"][name]["image"]=="moon-platform/api:"+old
before["services"]["web"]["image"]="moon-platform/web:"+new
assert before==after, "unexpected compose configuration change"
print("ONLY_WEB_IMAGE_TAG_CHANGED")
PY
# Preserve the old tag and backups; apply only the approved web tag.
cmp "$envfile" "$B/previous.env"
cmp "$composefile" "$B/previous-compose.yaml"
cmp "$prod/Caddyfile" "$B/previous-Caddyfile"
unchanged
changed=1
chmod 600 "$nextenv"
mv -f -- "$nextenv" "$envfile"
"${base[@]}" --profile migrations config --format json | cmp - "$B/after-config.json"
"${base[@]}" up -d --no-deps --no-build --pull never --wait --wait-timeout 120 web
id=$(one web)
test "$(docker inspect -f '{{.Config.Image}}' "$id")" = "moon-platform/web:$candidate"
test "$(docker inspect -f '{{.Image}}' "$id")" = "$attested"
unchanged
health
public_cover landing-b45dda16.webp landing.webp landing-0e973307.webp
curl -fsS --retry 3 --retry-all-errors --retry-delay 2 --max-time 15 https://mahcsr.ir/ -o "$B/new-index.html"
grep -Fq '/assets/mah-hero/landing-b45dda16.webp' "$B/new-index.html"
cmp "$composefile" "$B/previous-compose.yaml"
cmp "$prod/Caddyfile" "$B/previous-Caddyfile"
unchanged
changed=0
echo "MAH_WEB_ONLY_CUTOVER_SUCCESS $candidate"
echo "BROWSER_QA_REQUIRED: native playback, role login, footer, other shared gateway domain"
