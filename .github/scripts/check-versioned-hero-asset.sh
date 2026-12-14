#!/usr/bin/env bash
# Verify the versioned hero image serves the optimized landing asset in the exact web image.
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
for name in landing.webp landing-0e973307.webp; do
  curl -fsS -D "$tmp/$name.headers" -o "$tmp/$name" "$base/assets/mah-hero/$name"
  grep -Eqi '^Content-Type: image/webp' "$tmp/$name.headers"
  grep -Eqi '^Cache-Control: max-age=86400' "$tmp/$name.headers"
  grep -Eqi '^X-Content-Type-Options: nosniff' "$tmp/$name.headers"
done
canonical_sha="$(sha256sum "$tmp/landing.webp" | awk '{print $1}')"
versioned_sha="$(sha256sum "$tmp/landing-0e973307.webp" | awk '{print $1}')"
if [[ "$canonical_sha" != "$versioned_sha" ]]; then
  echo "Versioned hero differs from the optimized landing asset: canonical=$canonical_sha versioned=$versioned_sha" >&2
  exit 1
fi
echo "VERSIONED_HERO_ASSET_VERIFIED $versioned_sha"
