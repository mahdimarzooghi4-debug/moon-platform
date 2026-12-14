#!/usr/bin/env bash
# Stage a verified web image only. Never change live service configuration.
set -Eeuo pipefail
umask 077
cd "$(dirname "$0")"
candidate=0206496898056a43d685dcefd54a108e9eefe074
baseline=0fd45130925f202fc9049bad5e08109e6de76feb
image="moon-platform/web:$candidate"
exec 9>/opt/moon/.web-release.lock
flock -n 9
sha256sum -c SHA256SUMS
test "$(cat source-sha.txt)" = "$candidate"
read -r expected os arch < image-identity.txt
[[ "$expected" =~ ^sha256:[a-f0-9]{64}$ && "$os" = linux && "$arch" = amd64 ]]
for kind in api web; do
  cid="moon-platform-$kind-1"
  test "$(docker inspect -f '{{.State.Running}}' "$cid")" = true
  test "$(docker inspect -f '{{.Config.Image}}' "$cid")" = "moon-platform/$kind:$baseline"
done
for path in /health/live /health/ready / /identity/realms/moon/.well-known/openid-configuration; do
  curl -fsS --max-time 15 "https://mahcsr.ir$path" -o /dev/null
done
# Preserve the existing active image and its writable-layer hotfix.
oldweb="$(docker inspect -f '{{.Id}} {{.Image}}' moon-platform-web-1)"
oldapi="$(docker inspect -f '{{.Id}} {{.Image}}' moon-platform-api-1)"
oldkc="$(docker inspect -f '{{.Id}} {{.Image}}' moon-platform-keycloak-1)"
if docker image inspect "$image" >/dev/null 2>&1; then
  test "$(docker image inspect -f '{{.Id}}' "$image")" = "$expected"
else
  root="$(docker info --format '{{.DockerRootDir}}')"
  free="$(df -PB1 "$root" | awk 'NR==2 {print $4}')"
  oldsize="$(docker image inspect -f '{{.Size}}' "moon-platform/web:$baseline")"
  compressed="$(stat -c %s web-image.tar.gz)"
  test "$free" -ge "$((2 * oldsize + 3 * compressed + 3 * 1024 * 1024 * 1024))"
  gzip -dc web-image.tar.gz | docker load
fi
test "$(docker image inspect -f '{{.Id}} {{.Os}} {{.Architecture}}' "$image")" = "$expected linux amd64"
test "$(docker inspect -f '{{.Id}} {{.Image}}' moon-platform-web-1)" = "$oldweb"
test "$(docker inspect -f '{{.Id}} {{.Image}}' moon-platform-api-1)" = "$oldapi"
test "$(docker inspect -f '{{.Id}} {{.Image}}' moon-platform-keycloak-1)" = "$oldkc"
for path in /health/live /health/ready / /identity/realms/moon/.well-known/openid-configuration; do
  curl -fsS --max-time 15 "https://mahcsr.ir$path" -o /dev/null
done
echo "MAH_WEB_IMAGE_STAGED_NO_CUTOVER $candidate $expected"
