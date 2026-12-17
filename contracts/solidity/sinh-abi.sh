#!/usr/bin/env bash
# Sinh ABI và bytecode của AnchorRegistry vào abi/ cho blockchain-service dùng `abigen`
# (go-ethereum, task T5.3). Chạy forge trong Docker qua ./forge.sh.
#
#   ./sinh-abi.sh          biên dịch rồi ghi abi/
#   ./sinh-abi.sh --check  biên dịch vào thư mục tạm, so với abi/ đã commit; kiểm thêm danh sách hàm
#                          (không có hàm sửa, xoá mốc hay tạm dừng) và bytecode không có PUSH0
#                          (evm_version london). Lệch thì thoát 1.
#
# Tệp .bin, .bin-runtime là chuỗi hex không có tiền tố 0x và không có dòng mới cuối tệp, đúng dạng
# `abigen --bin` đọc.
set -euo pipefail

here="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
CONTRACT="AnchorRegistry"

# Danh sách hàm của ABI. Thêm hàm mới phải sửa danh sách này có chủ ý; không được có hàm sửa, xoá mốc
# hay tạm dừng (CLAUDE.md ràng buộc 6).
EXPECTED_FUNCTIONS="MERKLE_FORMAT_VERSION acceptAdmin addWriter admin anchor anchorCount anchorGroupIdAt \
anchorGroupIdOf getAnchor isAnchored isWriter pendingAdmin removeWriter transferAdmin verifyInclusion \
verifyProof writerCount"

forge() { "${here}/forge.sh" "$@"; }

# inspect chạy trong /work, ghi kết quả ra stdout; bỏ tiền tố 0x và dòng mới.
emit_into() {
  local dir="$1"
  mkdir -p "${dir}"
  forge build --quiet
  forge inspect "${CONTRACT}" abi --json > "${dir}/${CONTRACT}.abi.json"
  forge inspect "${CONTRACT}" bytecode | tr -d '\n' | sed 's/^0x//' > "${dir}/${CONTRACT}.bin"
  forge inspect "${CONTRACT}" deployedBytecode | tr -d '\n' | sed 's/^0x//' > "${dir}/${CONTRACT}.bin-runtime"
}

check_functions() {
  local abi="$1" got want
  got="$(python3 -I -c 'import json,sys; print(" ".join(sorted(i["name"] for i in json.load(open(sys.argv[1])) if i["type"]=="function")))' "${abi}")"
  want="$(tr ' ' '\n' <<<"${EXPECTED_FUNCTIONS}" | sed '/^$/d' | sort | tr '\n' ' ' | sed 's/ $//')"
  if [[ "${got}" != "${want}" ]]; then
    echo "Danh sách hàm của ${CONTRACT} khác danh sách đã duyệt." >&2
    echo "  có:   ${got}" >&2
    echo "  muốn: ${want}" >&2
    return 1
  fi
}

check_no_push0() {
  local bin="$1"
  if docker run --rm --entrypoint cast "$(sed -n 's/^FOUNDRY_IMAGE="\${FOUNDRY_IMAGE:-\(.*\)}"$/\1/p' "${here}/forge.sh")" \
      disassemble "0x$(cat "${bin}")" | grep -q 'PUSH0'; then
    echo "Bytecode ${bin} có PUSH0: evm_version phải là london (foundry.toml)." >&2
    return 1
  fi
}

if [[ "${1:-}" == "--check" ]]; then
  rel=".check-abi"
  tmp="${here}/${rel}"
  rm -rf "${tmp}"
  trap 'rm -rf "${tmp}"' EXIT
  emit_into "${tmp}"
  status=0
  diff -r "${here}/abi" "${tmp}" || { echo "abi/ lệch với src/: chạy ./sinh-abi.sh rồi commit." >&2; status=1; }
  check_functions "${here}/abi/${CONTRACT}.abi.json" || status=1
  check_no_push0 "${here}/abi/${CONTRACT}.bin-runtime" || status=1
  check_no_push0 "${here}/abi/${CONTRACT}.bin" || status=1
  if [[ ${status} -eq 0 ]]; then
    echo "abi/ khớp src/; danh sách hàm đúng; bytecode không có PUSH0."
  fi
  exit ${status}
fi

emit_into "${here}/abi"
check_functions "${here}/abi/${CONTRACT}.abi.json"
echo "Đã sinh ${here}/abi/${CONTRACT}.{abi.json,bin,bin-runtime}"
