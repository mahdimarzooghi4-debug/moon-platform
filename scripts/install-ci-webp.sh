#!/usr/bin/env bash
set -euo pipefail

if command -v cwebp >/dev/null; then
  exit 0
fi

version=1.6.0
archive="libwebp-$version.tar.gz"
work_dir="$(mktemp -d)"
trap 'rm -rf "$work_dir"' EXIT

curl --fail --silent --show-error --location --retry 3 --connect-timeout 15 --max-time 90 \
  "https://storage.googleapis.com/downloads.webmproject.org/releases/webp/$archive" \
  --output "$work_dir/$archive"
cd "$work_dir"
# Official release source checksum recorded by Buildroot.
printf '%s  %s\n' e4ab7009bf0629fd11982d4c2aa83964cf244cffba7347ecd39019a9e38c4564 "$archive" \
  | sha256sum --check --strict
tar -xzf "$archive"
cd "libwebp-$version"
./configure --disable-shared --disable-gl --disable-sdl
make -j "$(nproc)" -C examples cwebp
install -Dm755 examples/cwebp "$RUNNER_TEMP/moon-webp-bin/cwebp"
"$RUNNER_TEMP/moon-webp-bin/cwebp" -version
printf '%s\n' "$RUNNER_TEMP/moon-webp-bin" >> "$GITHUB_PATH"
