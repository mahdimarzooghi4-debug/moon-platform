#!/usr/bin/env bash
# Re-attest the already transferred image. No load or live cutover.
set -Eeuo pipefail
umask 077
cd "$(dirname "$0")"
candidate=0206496898056a43d685dcefd54a108e9eefe074
baseline=0fd45130925f202fc9049bad5e08109e6de76feb
image="moon-platform/web:$candidate"
exec 9>/opt/moon/.web-release.lock
flock -n 9
sha256sum -c verify-SHA256SUMS
test "$(cat source-sha.txt)" = "$candidate"
read -r expected os arch < image-identity.txt
[[ "$expected" =~ ^sha256:[a-f0-9]{64}$ && "$os" = linux && "$arch" = amd64 ]]
test "sha256:$(sha256sum expected-config.json | awk '{print $1}')" = "$expected"
for kind in api web; do
  cid="moon-platform-$kind-1"
  test "$(docker inspect -f '{{.State.Running}}' "$cid")" = true
  test "$(docker inspect -f '{{.Config.Image}}' "$cid")" = "moon-platform/$kind:$baseline"
done
for s in web api keycloak gateway moon-db keycloak-db moon-login-otp-db; do
  docker inspect -f '{{.Id}} {{.Image}} {{.State.Running}}' "moon-platform-$s-1"
done > before.txt
test "$(grep -c ' true$' before.txt)" = 7
health() {
  for path in /health/live /health/ready / /identity/realms/moon/.well-known/openid-configuration; do
    code="$(curl -sS --max-time 15 -o /dev/null -w '%{http_code}' "https://mahcsr.ir$path")"
    echo "LIVE_HEALTH $path $code"
    [[ "$code" =~ ^2[0-9][0-9]$ ]] || return 1
  done
}
health
read -r actual os arch < <(docker image inspect -f '{{.Id}} {{.Os}} {{.Architecture}}' "$image")
echo "IMAGE_ID expected=$expected actual=$actual platform=$os/$arch"
test "$os/$arch" = linux/amd64
# Compare the actual uncompressed filesystem chain to the original archive.
docker image inspect -f '{{json .RootFS.Layers}}' "$image" > actual-layers.json
python3 - <<'PY'
import json
assert json.load(open("actual-layers.json")) == json.load(open("expected-config.json"))["rootfs"]["diff_ids"], "filesystem layer identity mismatch"
print("EXACT_ROOTFS_LAYERS_VERIFIED")
PY
if [[ "$actual" != "$expected" ]]; then
  docker image save "$image" | python3 archive-config.py actual-config.json
  python3 - <<'PY'
import json
a=json.load(open("expected-config.json"))
b=json.load(open("actual-config.json"))
if a != b:
    print("CONFIG_DIFFERENCES", sorted(k for k in a.keys() | b.keys() if a.get(k) != b.get(k)))
    if isinstance(a.get("config"),dict) and isinstance(b.get("config"),dict):
        print("RUNTIME_CONFIG_DIFFERENCES", sorted(k for k in a["config"].keys() | b["config"].keys() if a["config"].get(k) != b["config"].get(k)))
    raise SystemExit("Full image config mismatch; no activation")
print("FULL_ARCHIVE_CONFIG_IDENTITY_VERIFIED")
PY
fi
# Check the actual served assets in the isolated candidate, not on the active web.
bash check-versioned-hero-asset.sh "$image"
for s in web api keycloak gateway moon-db keycloak-db moon-login-otp-db; do
  docker inspect -f '{{.Id}} {{.Image}} {{.State.Running}}' "moon-platform-$s-1"
done > after.txt
cmp before.txt after.txt
health
echo "MAH_WEB_IMAGE_STAGED_NO_CUTOVER $candidate $expected $actual"
