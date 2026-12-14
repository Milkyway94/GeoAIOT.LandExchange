#!/usr/bin/env bash
# Chờ mạng ghi khối: chiều cao khối qua RPC ghi mốc tăng ít nhất 2 trong CHO_KHOI_TIMEOUT giây.
source "$(dirname "$0")/chung.sh"
timeout_s=${CHO_KHOI_TIMEOUT:-180}
start=$SECONDS; b0=""
while (( SECONDS - start < timeout_s )); do
  if b="$(block_number 2>/dev/null)"; then
    [[ -z "$b0" ]] && b0=$b
    if (( b >= b0 + 2 )); then log "mạng đang ghi khối (khối $b)"; exit 0; fi
  fi
  sleep 2
done
fail "sau $timeout_s giây mạng chưa ghi khối (khối đầu ${b0:-không đọc được})"
