#!/usr/bin/env bash
# Sinh binding Go của hợp đồng ghi mốc AnchorRegistry (task T5.3) từ ABI và bytecode do T5.1 sinh ở
# contracts/solidity/abi/. Dùng abigen của go-ethereum (đề xuất D-04), phiên bản ghim trùng phiên bản
# go-ethereum trong go.mod; cài bằng `go install` vào thư mục bin cục bộ (mặc định .bin, ngoài git),
# không cài toàn cục.
#
#   scripts/sinh-abigen.sh          sinh lại internal/ledger/anchorregistry/anchor_registry.go
#   scripts/sinh-abigen.sh --check  sinh vào thư mục tạm, so với bản đã commit; khác thì thoát 1
set -euo pipefail

export GOTOOLCHAIN=local

here="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
abi_dir="$(cd "${here}/../../contracts/solidity/abi" && pwd)"
out_file="${here}/internal/ledger/anchorregistry/anchor_registry.go"
bin_dir="${GDDD_TOOLS_BIN:-${here}/.bin}"

# Phiên bản abigen phải trùng go-ethereum trong go.mod: binding sinh ra gọi API của đúng phiên bản đó.
GETH_VERSION="$(cd "${here}" && go list -m -f '{{.Version}}' github.com/ethereum/go-ethereum)"
if [[ -z "${GETH_VERSION}" ]]; then
  echo "không đọc được phiên bản go-ethereum trong go.mod" >&2
  exit 1
fi

mkdir -p "${bin_dir}"
stamp="${bin_dir}/.abigen.version"
if [[ ! -x "${bin_dir}/abigen" || ! -f "${stamp}" || "$(cat "${stamp}")" != "${GETH_VERSION}" ]]; then
  GOBIN="${bin_dir}" go install "github.com/ethereum/go-ethereum/cmd/abigen@${GETH_VERSION}"
  echo "${GETH_VERSION}" > "${stamp}"
fi

generate() {
  local dest="$1"
  mkdir -p "$(dirname "${dest}")"
  "${bin_dir}/abigen" \
    --abi "${abi_dir}/AnchorRegistry.abi.json" \
    --bin "${abi_dir}/AnchorRegistry.bin" \
    --pkg anchorregistry --type AnchorRegistry --out "${dest}"
  gofmt -w "${dest}"
}

if [[ "${1:-}" == "--check" ]]; then
  tmp="$(mktemp -d)"
  trap 'rm -rf "${tmp}"' EXIT
  generate "${tmp}/anchor_registry.go"
  if ! diff -u "${out_file}" "${tmp}/anchor_registry.go" > "${tmp}/diff"; then
    head -40 "${tmp}/diff" >&2
    echo "binding AnchorRegistry lệch với contracts/solidity/abi (abigen ${GETH_VERSION}); chạy scripts/sinh-abigen.sh" >&2
    exit 1
  fi
  echo "binding AnchorRegistry khớp contracts/solidity/abi (abigen ${GETH_VERSION})"
  exit 0
fi

generate "${out_file}"
echo "đã sinh ${out_file#"${here}/"} (abigen ${GETH_VERSION})"
