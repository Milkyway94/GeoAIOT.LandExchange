#!/usr/bin/env bash
# Kiểm sức khoẻ mạng thử Besu. Thoát 0 khi mọi mục đạt.
#   1. đủ 5 container chạy và healthy
#   2. chain ID qua RPC ghi mốc khớp BESU_CHAIN_ID
#   3. ibft_getValidatorsByBlockNumber trả đúng 4 validator, khớp khoá đã sinh; boot node không trong danh sách
#   4. block tăng
#   5. mỗi node có peer, độ lệch chiều cao khối <= BESU_MAX_HEIGHT_LAG
#   6. chỉ RPC ghi mốc mở ra máy chủ, và chỉ ở 127.0.0.1
source "$(dirname "$0")/chung.sh"

pass=0; failed=0
ok() { log "ĐẠT  $*"; pass=$((pass + 1)); }
ko() { log "HỎNG $*"; failed=$((failed + 1)); }

# 1
for n in "${ALL_NODES[@]}"; do
  st="$(docker inspect -f '{{.State.Status}}/{{if .State.Health}}{{.State.Health.Status}}{{end}}' "gddd-besu-$n" 2>/dev/null || echo "không có")"
  [[ "$st" == "running/healthy" ]] && ok "container gddd-besu-$n: $st" || ko "container gddd-besu-$n: $st"
done

# 2
chain_hex="$(rpc "$RPC_URL" eth_chainId | tr -d '"')" || chain_hex=0x0
chain_dec="$(hex_to_dec "$chain_hex")"
[[ "$chain_dec" == "$BESU_CHAIN_ID" ]] && ok "chain ID $chain_dec" || ko "chain ID $chain_dec, cần $BESU_CHAIN_ID"

# 3
validators="$(rpc "$OPS_RPC_URL" ibft_getValidatorsByBlockNumber '["latest"]')" || validators='[]'
count="$(jq 'length' <<<"$validators")"
[[ "$count" == 4 ]] && ok "ibft_getValidatorsByBlockNumber(latest) trả $count validator" || ko "số validator $count, cần 4"
expected="$(for n in "${VALIDATORS[@]}"; do tr -d '[:space:]' < "$GEN_DIR/keys/$n/address" | tr 'A-F' 'a-f'; echo; done \
  | sort | jq -R . | jq -sc .)"
actual="$(jq -c '[.[] | ascii_downcase] | sort' <<<"$validators")"
[[ "$expected" == "$actual" ]] && ok "danh sách validator khớp khoá đã sinh" || ko "danh sách validator lệch: $actual / $expected"
boot_addr="$(tr -d '[:space:]' < "$GEN_DIR/keys/boot/address" | tr 'A-F' 'a-f')"
jq -e --arg a "$boot_addr" 'map(ascii_downcase) | index($a) == null' >/dev/null <<<"$validators" \
  && ok "boot node không phải validator" || ko "boot node nằm trong danh sách validator"

# 4
b0="$(block_number)"
sleep "$((BESU_BLOCK_PERIOD_SECONDS * 3))"
b1="$(block_number)"
(( b1 > b0 )) && ok "block tăng $b0 -> $b1 sau $((BESU_BLOCK_PERIOD_SECONDS * 3)) giây" || ko "block không tăng ($b0 -> $b1)"

# 5
mapfile -t rows < <(node_metrics "${ALL_NODES[@]}")
max=0; min=-1
for row in "${rows[@]}"; do
  read -r n h p <<<"$row"
  log "      $n: chiều cao $h, peer $p"
  if [[ "$h" == NA || "$p" == NA ]]; then ko "không đọc được metrics của $n"; continue; fi
  h=${h%.*}; p=${p%.*}
  (( p >= 1 )) || ko "$n không có peer"
  (( h > max )) && max=$h
  (( min < 0 || h < min )) && min=$h
done
lag=$((max - min))
(( lag <= BESU_MAX_HEIGHT_LAG )) && ok "độ lệch chiều cao giữa các node $lag khối (ngưỡng $BESU_MAX_HEIGHT_LAG)" \
  || ko "độ lệch chiều cao $lag khối vượt ngưỡng $BESU_MAX_HEIGHT_LAG"

# 6
for n in "${ALL_NODES[@]}"; do
  ports="$(docker port "gddd-besu-$n" 2>/dev/null | sort -u | tr '\n' ' ')"
  if [[ "$n" == validator1 ]]; then
    [[ "$ports" == "8545/tcp -> 127.0.0.1:${BESU_RPC_HOST_PORT} " ]] && ok "validator1 chỉ mở RPC ở 127.0.0.1:${BESU_RPC_HOST_PORT}" \
      || ko "validator1 cổng mở: '$ports'"
  else
    [[ -z "$ports" ]] && ok "$n không mở cổng ra máy chủ" || ko "$n mở cổng: '$ports'"
  fi
done

log "kết quả: $pass đạt, $failed hỏng"
(( failed == 0 ))
