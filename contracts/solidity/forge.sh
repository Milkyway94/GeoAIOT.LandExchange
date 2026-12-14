#!/usr/bin/env bash
# Chạy forge trong Docker (ảnh Foundry ghim theo digest), thư mục làm việc là contracts/solidity.
#
#   ./forge.sh build
#   ./forge.sh test -vvv
#
# Trình biên dịch solc tải một lần vào contracts/solidity/.home (có trong .gitignore).
set -euo pipefail

# ghcr.io/foundry-rs/foundry:stable, forge 1.5.1-stable (b0a9dd9).
FOUNDRY_IMAGE="${FOUNDRY_IMAGE:-ghcr.io/foundry-rs/foundry@sha256:043752653d5be351c71709091b3db97c4421c907eb40ea294195e7f532aadf46}"

here="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
mkdir -p "${here}/.home"

exec docker run --rm \
  --user "$(id -u):$(id -g)" \
  -e HOME=/work/.home \
  -e FOUNDRY_DISABLE_NIGHTLY_WARNING=1 \
  -v "${here}:/work" -w /work \
  --entrypoint forge \
  "${FOUNDRY_IMAGE}" "$@"
