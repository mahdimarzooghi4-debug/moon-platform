#!/usr/bin/env bash
# Verify the versioned hero image in the exact web image before release.
set -Eeuo pipefail
image="${1:?usage: check-versioned-hero-asset.sh IMAGE}"
tmp="$(mktemp -d)"
cid=""
cleanup() {
  if [[ -n "$cid" ]]; then docker rm -f "$cid" >/dev/null 2>&1 || true; fi
  rm -rf "$tmp"
}
trap cleanup EXIT
cid="$(docker run -d -p 127.0.0.1::8080 "$image")"
address="$(docker port "$cid" 8080/tcp)"
base="http://$address"
curl -fsS --retry 10 --retry-connrefused --retry-delay 1 --max-time 5 "$base/healthz" >/dev/null
curl -fsS -D "$tmp/headers" -o "$tmp/hero.webp" "$base/assets/mah-hero/landing-0e973307.webp"
grep -Eqi '^Content-Type: image/webp' "$tmp/headers"
grep -Eqi '^Cache-Control: max-age=86400' "$tmp/headers"
grep -Eqi '^X-Content-Type-Options: nosniff' "$tmp/headers"
test "$(sha256sum "$tmp/hero.webp" | awk '{print $1}')" = "0e973307ab2a0d48e53d9af062b77f9595f48d51946360d31e344687193fe35c"
echo "VERSIONED_HERO_ASSET_VERIFIED"
