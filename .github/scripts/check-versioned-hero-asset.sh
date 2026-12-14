#!/usr/bin/env bash
# Verify exact approved cover bytes in the built web image; no production access.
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
# A listening published Docker port can reset connections while Nginx starts.
# Retry readiness only; asset and identity checks remain strict.
ready=0
for attempt in $(seq 1 30); do
  if [[ "$(docker inspect -f '{{.State.Running}}' "$cid")" != true ]]; then
    echo "ISOLATED_WEB_EXITED" >&2
    docker inspect -f 'exit={{.State.ExitCode}} oom={{.State.OOMKilled}}' "$cid" >&2
    docker logs --tail 60 "$cid" >&2
    exit 1
  fi
  if curl -fsS --connect-timeout 2 --max-time 5 "$base/healthz" >/dev/null 2>"$tmp/readiness-error"; then
    ready=1
    break
  fi
  sleep 2
done
if [[ "$ready" != 1 ]]; then
  echo "ISOLATED_WEB_READINESS_FAILED" >&2
  cat "$tmp/readiness-error" >&2
  docker logs --tail 60 "$cid" >&2
  exit 1
fi
echo "ISOLATED_WEB_READY"
for name in landing-b45dda16.webp landing.webp landing-0e973307.webp; do
  curl -fsS -D "$tmp/$name.headers" -o "$tmp/$name" "$base/assets/mah-hero/$name"
  grep -Eqi '^Content-Type: image/webp' "$tmp/$name.headers"
  grep -Eqi '^Cache-Control: max-age=86400' "$tmp/$name.headers"
  grep -Eqi '^X-Content-Type-Options: nosniff' "$tmp/$name.headers"
  test "$(git hash-object "$tmp/$name")" = b45dda1682a7217a4ce044f62f9e09f884951e0d
done
curl -fsS "$base/" -o "$tmp/index.html"
grep -Fq '/assets/mah-hero/landing-b45dda16.webp' "$tmp/index.html"
echo "APPROVED_HERO_IMAGE_VERIFIED $(sha256sum "$tmp/landing-b45dda16.webp" | awk '{print $1}')"
