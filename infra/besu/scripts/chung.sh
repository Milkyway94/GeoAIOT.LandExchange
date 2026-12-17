#!/usr/bin/env bash
# Hàm và biến dùng chung cho các script mạng thử Besu. Nạp bằng: source "$(dirname "$0")/chung.sh"
set -euo pipefail

BESU_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
GEN_DIR="$BESU_DIR/generated"

# .env.example rồi .env (nếu có) đè, giống Makefile gốc.
set -a
# shellcheck disable=SC1091
source "$BESU_DIR/.env.example"
if [[ -f "$BESU_DIR/.env" ]]; then
  # shellcheck disable=SC1091
  source "$BESU_DIR/.env"
fi
set +a

VALIDATORS=(validator1 validator2 validator3 validator4)
ALL_NODES=(boot "${VALIDATORS[@]}")
RPC_URL="http://127.0.0.1:${BESU_RPC_HOST_PORT}"
# RPC vận hành của boot node: chỉ trong mạng Docker riêng, không mở ra máy chủ.
OPS_RPC_URL="http://gddd-besu-boot:8545"

compose() {
  local env_args=(--env-file "$BESU_DIR/.env.example")
  [[ -f "$BESU_DIR/.env" ]] && env_args+=(--env-file "$BESU_DIR/.env")
  docker compose -p "$BESU_COMPOSE_PROJECT" -f "$BESU_DIR/docker-compose.yml" "${env_args[@]}" "$@"
}

log() { printf '[besu] %s\n' "$*"; }
fail() { printf '[besu] LỖI: %s\n' "$*" >&2; exit 1; }

# Gửi một yêu cầu HTTP/1.0 tới máy trong mạng riêng, chạy bằng /dev/tcp của bash trong container boot node
# (docker exec, không tạo container mới). $1 = host, $2 = cổng, $3 = đường dẫn, $4 = thân JSON (rỗng = GET).
# In phần thân phản hồi.
http_in_net() {
  local host="$1" port="$2" path="$3" body="${4:-}"
  docker exec -i gddd-besu-boot bash -c '
    host="$1"; port="$2"; path="$3"; body="$(cat)"
    exec 3<>"/dev/tcp/$host/$port" || exit 1
    if [[ -n "$body" ]]; then
      printf "POST %s HTTP/1.0\r\nHost: %s\r\nContent-Type: application/json\r\nContent-Length: %d\r\n\r\n%s" \
        "$path" "$host" "${#body}" "$body" >&3
    else
      printf "GET %s HTTP/1.0\r\nHost: %s\r\n\r\n" "$path" "$host" >&3
    fi
    timeout 5 cat <&3 | sed "1,/^\r\{0,1\}$/d"
  ' _ "$host" "$port" "$path" <<<"$body"
}

# Gọi JSON-RPC. $1 = URL, $2 = phương thức, $3 = mảng tham số JSON. In trường result (JSON).
# RPC ghi mốc (127.0.0.1) gọi thẳng từ máy chủ; RPC vận hành của boot node gọi trong mạng riêng.
rpc() {
  local url="$1" method="$2" params="${3:-[]}" body out hp
  body="{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"$method\",\"params\":$params}"
  if [[ "$url" == http://127.0.0.1:* ]]; then
    out="$(curl -sS --max-time 5 -H 'Content-Type: application/json' -d "$body" "$url")"
  else
    hp="${url#http://}"
    out="$(http_in_net "${hp%%:*}" "${hp##*:}" / "$body")"
  fi
  if ! jq -e 'has("result")' >/dev/null 2>&1 <<<"$out"; then
    printf '[besu] RPC %s lỗi: %s\n' "$method" "$out" >&2
    return 1
  fi
  jq -c '.result' <<<"$out"
}

hex_to_dec() { printf '%d' "$1"; }

block_number() { hex_to_dec "$(rpc "$RPC_URL" eth_blockNumber | tr -d '"')"; }

# Chiều cao khối và số peer của mọi node, đọc từ cổng metrics nội bộ 9545.
# In mỗi dòng: <node> <chiều cao> <số peer>
node_metrics() {
  local n m h p
  for n in "$@"; do
    m="$(http_in_net "gddd-besu-$n" 9545 /metrics 2>/dev/null || true)"
    h="$(awk '$1 == "ethereum_blockchain_height" {print $2}' <<<"$m")"
    p="$(awk '$1 == "ethereum_peer_count" {print $2}' <<<"$m")"
    echo "$n ${h:-NA} ${p:-NA}"
  done
}
