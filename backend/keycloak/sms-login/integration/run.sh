#!/usr/bin/env bash
set -euo pipefail
root="$(cd "$(dirname "$0")/.." && pwd)"
fixture="$(mktemp -d)"
cleanup() {
  if [[ -n "${api_pid:-}" ]]; then kill "$api_pid" >/dev/null 2>&1 || true; fi
  docker rm -f moon-ci-gateway moon-ci-keycloak moon-ci-sms moon-ci-pg >/dev/null 2>&1 || true
  docker network rm moon-ci-otp >/dev/null 2>&1 || true
  rm -rf "$fixture"
}
trap cleanup EXIT
chmod 755 "$fixture"
# CI only. Trust a temporary cert for a local container with the SMS.ir DNS alias.
openssl req -x509 -newkey rsa:2048 -nodes -days 1 -subj '/CN=api.sms.ir' \
  -addext 'subjectAltName=DNS:api.sms.ir,IP:127.0.0.1' \
  -keyout "$fixture/sms.key" -out "$fixture/sms.crt" >/dev/null 2>&1
keytool -importcert -noprompt -alias ci-sms -file "$fixture/sms.crt" \
  -keystore "$fixture/trust.p12" -storetype PKCS12 -storepass ci-only-trust >/dev/null 2>&1
chmod 644 "$fixture/trust.p12" "$fixture/sms.crt"
cp "$root/integration/mock_sms.py" "$fixture/mock_sms.py"
python "$root/integration/make_realm.py" "$root/../moon-realm-production.json" "$fixture/moon-realm.json"
chmod 644 "$fixture/moon-realm.json"
if [[ "${MOON_CI_ATTESTED_PROVIDER:-0}" == 1 ]]; then
  # Same-run artifact only; never accept an unchecked local file.
  (cd "$root/target"; test -n "${GITHUB_SHA:-}"; test "$(cat provider-source-sha.txt)" = "$GITHUB_SHA"; sha256sum --strict -c provider.sha256)
else
# Retry only recognized Maven Central throttling; never suppress build failures.
for attempt in 1 2 3; do
  if mvn -B -U -q -f "$root/pom.xml" -Dmaven.test.skip=true package >"$fixture/maven-build.log" 2>&1; then
    cat "$fixture/maven-build.log"
    break
  else
    status=$?
    cat "$fixture/maven-build.log"
    if [ "$attempt" -eq 3 ] || ! grep -Eqi 'HTTP Status: 429|status code: 429|429 Too Many Requests' "$fixture/maven-build.log"; then
      exit "$status"
    fi
    echo "Maven Central rate limited; retry $((attempt + 1))/3" >&2
    sleep "$((attempt * 30))"
  fi
done
fi
jar="$root/target/moon-sms-login-1.0.0.jar"
chmod a+r "$jar"
docker build -t moon-platform/keycloak:ci-browser "$root"
docker network create --subnet 172.30.88.0/24 moon-ci-otp >/dev/null
db_ports=()
if [[ "${MOON_CI_INTERNAL_USER_API:-0}" == 1 ]]; then db_ports=(-p 127.0.0.1:15433:5432); fi
docker run -d --name moon-ci-pg --network moon-ci-otp "${db_ports[@]}" -e POSTGRES_USER=moonci \
  -e POSTGRES_PASSWORD=ci-only-db -e POSTGRES_DB=keycloak postgres:18 >/dev/null
# The init-only PostgreSQL server does not accept TCP connections.
postgres_ready=0
for i in $(seq 1 60); do
  if docker exec -e PGPASSWORD=ci-only-db moon-ci-pg psql -h 127.0.0.1 -U moonci -d keycloak -v ON_ERROR_STOP=1 -Atc 'SELECT 1' >/dev/null 2>&1; then
    postgres_ready=1
    break
  fi
  sleep 1
done
if [[ "$postgres_ready" != 1 ]]; then
  echo 'PostgreSQL did not become ready on TCP' >&2
  exit 1
fi
docker exec -e PGPASSWORD=ci-only-db moon-ci-pg createdb -h 127.0.0.1 -U moonci otp
docker exec -i -e PGPASSWORD=ci-only-db moon-ci-pg psql -h 127.0.0.1 -U moonci -d otp -v ON_ERROR_STOP=1 < "$root/schema.sql"
docker run -d --name moon-ci-sms --network moon-ci-otp --network-alias api.sms.ir \
  -p 127.0.0.1:18443:443 -v "$fixture:/fixture:ro" python:3.13-alpine \
  python /fixture/mock_sms.py >/dev/null
hmac="$(openssl rand -base64 32)"
docker run -d --name moon-ci-keycloak --network moon-ci-otp --network-alias keycloak -p 127.0.0.1:18083:8080 \
  -e KC_DB=postgres -e KC_DB_URL=jdbc:postgresql://moon-ci-pg:5432/keycloak \
  -e KC_DB_USERNAME=moonci -e KC_DB_PASSWORD=ci-only-db \
  -e KC_HOSTNAME=http://127.0.0.1:18081/identity -e KC_HTTP_ENABLED=true \
  -e KC_HTTP_RELATIVE_PATH=/identity -e KC_PROXY_HEADERS=xforwarded -e KC_PROXY_TRUSTED_ADDRESSES=172.30.88.10 \
  -e KC_BOOTSTRAP_ADMIN_USERNAME=ci-admin -e KC_BOOTSTRAP_ADMIN_PASSWORD=ci-only-admin-password \
  -e MOON_LOGIN_OTP_JDBC_URL=jdbc:postgresql://moon-ci-pg:5432/otp \
  -e MOON_LOGIN_OTP_DB_USER=moonci -e MOON_LOGIN_OTP_DB_PASSWORD=ci-only-db \
  -e MOON_LOGIN_OTP_HMAC_KEY="$hmac" \
  -e MOON_SMS_IR_API_KEY=ci-only-not-a-real-sms-key \
  -e MOON_SMS_IR_LOGIN_TEMPLATE_ID=123456 -e MOON_SMS_IR_LOGIN_CODE_PARAMETER=LOGIN_CODE \
  -e 'JAVA_OPTS_APPEND=-Djavax.net.ssl.trustStore=/fixture/trust.p12 -Djavax.net.ssl.trustStorePassword=ci-only-trust -Djavax.net.ssl.trustStoreType=PKCS12' \
  -v "$fixture/trust.p12:/fixture/trust.p12:ro" \
  -v "$fixture/moon-realm.json:/opt/keycloak/data/import/moon-realm.json:ro" \
  moon-platform/keycloak:ci-browser start --optimized --import-realm >/dev/null
# Fail on Keycloak startup errors before trying to resolve it through Caddy.
ready=0
for i in $(seq 1 90); do
  if [ "$(docker inspect -f '{{.State.Running}}' moon-ci-keycloak)" != true ]; then
    docker inspect -f 'exit={{.State.ExitCode}} oom={{.State.OOMKilled}}' moon-ci-keycloak
    docker logs --tail 100 moon-ci-keycloak
    exit 1
  fi
  if curl -fsS http://127.0.0.1:18083/identity/realms/moon/.well-known/openid-configuration >/dev/null 2>&1; then ready=1; break; fi
  sleep 2
done
if [ "$ready" != 1 ]; then docker logs --tail 100 moon-ci-keycloak; exit 1; fi
# Pull the exact approved Caddy version; a registry 429 is transient, not
# a reason to change versions or bypass the browser test.
# Both registries serve the official Docker Library image at the same version.
# Only recognized registry throttling permits switching source; all other errors fail.
caddy_image=public.ecr.aws/docker/library/caddy:2.10.2-alpine
fallback_image=docker.io/library/caddy:2.10.2-alpine
pulled=0
for candidate in "$caddy_image" "$fallback_image"; do
  for attempt in 1 2 3; do
    if docker pull "$candidate" >"$fixture/caddy-pull.log" 2>&1; then
      cat "$fixture/caddy-pull.log"
      caddy_image="$candidate"
      pulled=1
      break 2
    else
      status=$?
      cat "$fixture/caddy-pull.log"
      if ! grep -Eqi 'toomanyrequests|rate exceeded|429' "$fixture/caddy-pull.log"; then
        exit "$status"
      fi
      echo "Caddy registry rate limited: $candidate (attempt $attempt)" >&2
      # Try the other official source quickly instead of blocking on one registry.
      if [[ "$candidate" == public.ecr.aws/* || "$attempt" == 3 ]]; then break; fi
      sleep "$((attempt * 30))"
    fi
  done
done
test "$pulled" = 1
docker run --pull never --rm --entrypoint caddy "$caddy_image" version | grep -E '^v2\.10\.2([[:space:]]|$)'
# Use the actual production Caddyfile with a disposable HTTP-only site address.
# The private admin port is loopback-only in CI; no public admin route.
docker run --pull never -d --name moon-ci-gateway --network moon-ci-otp --ip 172.30.88.10 \
  -p 127.0.0.1:18081:8080 -e MOON_PUBLIC_DOMAIN=http://:8080 \
  -e TLS_CONTACT_EMAIL=ci@example.invalid \
  -v "$root/../../../deploy/production/Caddyfile:/etc/caddy/Caddyfile:ro" \
  "$caddy_image" >/dev/null
ready=0
for i in $(seq 1 180); do
  if curl -fsS http://127.0.0.1:18081/identity/realms/moon/.well-known/openid-configuration >/dev/null 2>&1; then ready=1; break; fi
  sleep 2
done
if [ "$ready" != 1 ]; then docker logs --tail 100 moon-ci-keycloak; docker logs --tail 100 moon-ci-gateway; exit 1; fi
for path in /identity/admin /identity/admin/ /identity/admin/realms/moon; do
  status="$(curl -sS -o /dev/null -w '%{http_code}' "http://127.0.0.1:18081$path")"
  if [ "$status" != 403 ]; then
    echo "Public admin deny failed: $path returned $status (expected 403)" >&2
    exit 1
  fi
done
echo "Public Keycloak admin routes denied; continuing private activation rehearsal."
python "$root/integration/flow_rehearsal.py" "$fixture" "$root/../../../deploy/production/sms-client-flow.py"
if [[ "${MOON_CI_INTERNAL_USER_API:-0}" == 1 ]]; then
  docker exec -e PGPASSWORD=ci-only-db moon-ci-pg createdb -h 127.0.0.1 -U moonci moon_api
  project="$root/../../src/Moon.Platform.Api/Moon.Platform.Api.csproj"
  ASPNETCORE_ENVIRONMENT=Production ASPNETCORE_URLS=http://127.0.0.1:18084 \
    ConnectionStrings__Postgres='Host=127.0.0.1;Port=15433;Database=moon_api;Username=moonci;Password=ci-only-db' \
    Authentication__Authority=http://127.0.0.1:18081/identity/realms/moon \
    Authentication__RequireHttpsMetadata=false Database__MigrateOnStartup=true \
    KeycloakProvisioning__Authority=http://127.0.0.1:18083/identity/realms/moon \
    KeycloakProvisioning__ClientSecret=ci-only-account-provisioning \
    dotnet run --project "$project" -c Release --no-launch-profile >"$fixture/api.log" 2>&1 &
  api_pid=$!
  api_ready=0
  for i in $(seq 1 120); do
    if curl -fsS http://127.0.0.1:18084/health/ready >/dev/null 2>&1; then api_ready=1; break; fi
    if ! kill -0 "$api_pid" 2>/dev/null; then break; fi
    sleep 1
  done
  if [[ "$api_ready" != 1 ]]; then tail -100 "$fixture/api.log"; exit 1; fi
fi
python "$root/integration/browser_test.py" "$fixture"
