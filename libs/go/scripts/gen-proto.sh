#!/usr/bin/env bash
# Sinh lại mã Go từ contracts/proto vào libs/go/gen/proto.
#
# Không dùng plugin remote của buf.build. Ba công cụ cài bằng `go install` với phiên bản ghim
# vào thư mục bin cục bộ (mặc định libs/go/.bin, có trong .gitignore), rồi chạy buf tại chỗ.
#
#   scripts/gen-proto.sh          sinh lại
#   scripts/gen-proto.sh --check  sinh vào thư mục tạm, so với bản đã commit; khác thì thoát 1
set -euo pipefail

BUF_VERSION="v1.69.0"
PROTOC_GEN_GO_VERSION="v1.36.11"
PROTOC_GEN_GO_GRPC_VERSION="v1.6.2"

here="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
proto_dir="$(cd "${here}/../../contracts/proto" && pwd)"
bin_dir="${GDDD_TOOLS_BIN:-${here}/.bin}"
mkdir -p "${bin_dir}"

install_tool() {
  local name="$1" pkg="$2" version="$3"
  local stamp="${bin_dir}/.${name}.version"
  if [[ -x "${bin_dir}/${name}" && -f "${stamp}" && "$(cat "${stamp}")" == "${version}" ]]; then
    return
  fi
  GOBIN="${bin_dir}" go install "${pkg}@${version}"
  echo "${version}" > "${stamp}"
}

install_tool buf github.com/bufbuild/buf/cmd/buf "${BUF_VERSION}"
install_tool protoc-gen-go google.golang.org/protobuf/cmd/protoc-gen-go "${PROTOC_GEN_GO_VERSION}"
install_tool protoc-gen-go-grpc google.golang.org/grpc/cmd/protoc-gen-go-grpc "${PROTOC_GEN_GO_GRPC_VERSION}"

export PATH="${bin_dir}:${PATH}"

# Dùng thẳng mẫu của hợp đồng contracts/proto/buf.gen.go.yaml (task T1.C3). Mẫu đó ghi đích
# ../../libs/go/gen/proto tương đối với thư mục gốc đầu ra; -o đặt thư mục gốc đó. Đầu ra thật:
# -o contracts/proto ghi vào libs/go/gen/proto; chế độ --check đặt gốc ở <tmp>/a/b nên mã sinh
# nằm ở <tmp>/libs/go/gen/proto.
generate_into() {
  local out_base="$1"
  (cd "${proto_dir}" && buf generate --template buf.gen.go.yaml -o "${out_base}")
}

if [[ "${1:-}" == "--check" ]]; then
  tmp="$(mktemp -d)"
  trap 'rm -rf "${tmp}"' EXIT
  mkdir -p "${tmp}/a/b"
  generate_into "${tmp}/a/b"
  if ! diff -r "${tmp}/libs/go/gen/proto" "${here}/gen/proto"; then
    echo "gen/proto lệch với contracts/proto: chạy scripts/gen-proto.sh rồi commit." >&2
    exit 1
  fi
  echo "gen/proto khớp contracts/proto."
  exit 0
fi

rm -rf "${here}/gen/proto"
mkdir -p "${here}/gen/proto"
generate_into "${proto_dir}"
echo "Đã sinh mã vào ${here}/gen/proto"
