#!/usr/bin/env bash
# Sinh test/MerkleVectors.sol bằng chính mã cây Merkle của lớp 1
# (services-go/blockchain/internal/merkle/merkle.go), chạy Go trong Docker.
#
#   ./sinh-vector-merkle.sh          sinh lại
#   ./sinh-vector-merkle.sh --check  so với bản đã commit; khác thì thoát 1
set -euo pipefail

GO_IMAGE="${GO_IMAGE:-golang:1.25-alpine}"

here="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
repo="$(cd "${here}/../.." && pwd)"
target="${here}/test/MerkleVectors.sol"

tmp="$(mktemp -d)"
trap 'rm -rf "${tmp}"' EXIT
mkdir -p "${tmp}/merkle"
cp "${repo}/services-go/blockchain/internal/merkle/merkle.go" "${tmp}/merkle/merkle.go"
cp "${here}/tools/merkle-vectors/main.go" "${tmp}/main.go"
printf 'module vectors\n\ngo 1.25\n' > "${tmp}/go.mod"

docker run --rm --user "$(id -u):$(id -g)" -e HOME=/tmp -e GOCACHE=/tmp/gocache -e GOFLAGS=-mod=mod \
  -v "${tmp}:/src" -w /src "${GO_IMAGE}" go run . > "${tmp}/MerkleVectors.sol"

if [[ "${1:-}" == "--check" ]]; then
  if ! diff -u "${target}" "${tmp}/MerkleVectors.sol"; then
    echo "test/MerkleVectors.sol lệch với services-go/blockchain/internal/merkle: chạy ./sinh-vector-merkle.sh rồi commit." >&2
    exit 1
  fi
  echo "test/MerkleVectors.sol khớp services-go/blockchain/internal/merkle."
  exit 0
fi
cp "${tmp}/MerkleVectors.sol" "${target}"
echo "Đã sinh ${target}"
