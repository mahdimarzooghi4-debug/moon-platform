#!/usr/bin/env bash
set -Eeuo pipefail
cd "$(dirname "$0")"
tmp=$(mktemp -d)
trap 'rm -rf "$tmp"' EXIT
mkdir "$tmp/prod" "$tmp/bin"
touch "$tmp/prod/compose.yaml" "$tmp/prod/.env.production"
chmod 600 "$tmp/prod/.env.production"
export TEST_MANIFEST="$(pwd)/pr417-migration-manifest.txt"
export TEST_CALLS="$tmp/calls"
export PATH="$tmp/bin:$PATH"
cat > "$tmp/bin/docker" <<'EOF'
#!/usr/bin/env bash
set -eu
printf '%s\n' "$1" >> "$TEST_CALLS"
if [[ "$1" == compose ]]; then
  case "${*: -2}" in
    "config --quiet") exit 0;;
  esac
  case "${*: -3:1}" in
    ps) [[ "${*: -2:1}" == -q ]];;
    *) exit 90;;
  esac
  case "${*: -1}" in
    api) ch=a;;web) ch=b;;keycloak) ch=c;;moon-db) ch=d;;keycloak-db) ch=e;;gateway) ch=f;;*)exit 91;;
  esac
  printf '%064d\n' 0 | tr 0 "$ch"
elif [[ "$1" == inspect ]]; then
  case "$3" in
    '{{.State.Running}}') echo true;;
    '{{.Image}}') printf 'sha256:%064d\n' 0;;
    '{{.Config.Image}}')
      case "${4:0:1}" in
        a) echo "moon-platform/api:${TEST_API_TAG:-dd55074fe49b9d8b84e066ad3dd08639b34fdae3}";;
        b) echo "moon-platform/web:dd55074fe49b9d8b84e066ad3dd08639b34fdae3";;
        c) echo "quay.io/keycloak/keycloak:26.7.3";;
        d|e) echo "public.ecr.aws/docker/library/postgres:18-alpine";;
        f) echo "public.ecr.aws/docker/library/caddy:2.10.2-alpine";;
      esac;;
    *) exit 92;;
  esac
elif [[ "$1" == exec ]]; then
  [[ "$2" == -e && "$3" == *default_transaction_read_only=on* && "${5}" == psql ]]
  if [[ "${TEST_BAD_HISTORY:-}" == 1 ]]; then echo 20200101000000_Unexpected; else sed '/^# /d' "$TEST_MANIFEST" | head -n 43; fi
else exit 93
fi
EOF
cat > "$tmp/bin/curl" <<'EOF'
#!/usr/bin/env bash
set -eu
[[ "$1" == -fsS && "$4" == https://mahcsr.ir/* && "$5" == -o && "$6" == /dev/null ]]
EOF
chmod +x "$tmp/bin/"*
bash moon-pr417-readonly-preflight.sh "$tmp/prod" > "$tmp/pass"
grep -Fxq PR417_READONLY_BASELINE_MATCHED "$tmp/pass"
if TEST_BAD_HISTORY=1 bash moon-pr417-readonly-preflight.sh "$tmp/prod" > "$tmp/bad"; then exit 1; fi
grep -Fxq PREFLIGHT_BLOCKED_MIGRATION_HISTORY_MISMATCH "$tmp/bad"
if TEST_API_TAG="$(printf '%040d' 0)" bash moon-pr417-readonly-preflight.sh "$tmp/prod" > "$tmp/bad-api"; then exit 1; fi
grep -Fxq PREFLIGHT_BLOCKED_UNREVIEWED_API_BASELINE "$tmp/bad-api"
chmod 644 "$tmp/prod/.env.production"
if bash moon-pr417-readonly-preflight.sh "$tmp/prod" > "$tmp/bad-mode"; then exit 1; fi
echo PR417_READONLY_PREFLIGHT_FIXTURES_VERIFIED
