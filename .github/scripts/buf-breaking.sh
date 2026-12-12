#!/usr/bin/env bash
# buf breaking cho contracts/proto/ so với một commit gốc.
#   buf-breaking.sh <ref>   ref là nhánh (origin/main), SHA, hoặc rỗng.
# Gốc chưa có contracts/proto/buf.yaml, hoặc ref rỗng / toàn số 0 (nhánh mới),
# thì bỏ qua có thông báo: chưa có gì để so.
set -euo pipefail

ref="${1:-}"
if [[ -z "$ref" || "$ref" =~ ^0+$ ]]; then
  echo "::notice::Không có commit gốc để so (nhánh mới), bỏ qua buf breaking."
  exit 0
fi
if ! git rev-parse --verify --quiet "$ref^{commit}" >/dev/null; then
  echo "::error::Không tìm thấy commit gốc '$ref' (checkout cần fetch-depth: 0)."
  exit 1
fi
if ! git cat-file -e "$ref:contracts/proto/buf.yaml" 2>/dev/null; then
  echo "::notice::Gốc $ref chưa có contracts/proto/buf.yaml, bỏ qua buf breaking."
  exit 0
fi

base="$(mktemp -d)"
trap 'rm -rf "$base"' EXIT
git archive "$ref" contracts/proto | tar -x -C "$base"
echo "So contracts/proto với $ref ($(git rev-parse --short "$ref"))"
buf breaking contracts/proto --against "$base/contracts/proto"
echo "buf breaking: không có thay đổi phá tương thích."
