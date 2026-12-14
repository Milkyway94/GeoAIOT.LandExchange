#!/usr/bin/env bash
# Sao lưu dữ liệu một node: dừng đúng node đó, nén volume dữ liệu, bật lại.
# Chỉ sao lưu từng node một: dừng 2 validator cùng lúc là mạng dừng ghi khối.
# Bản sao lưu KHÔNG chứa khoá (khoá nằm ở generated/keys, quản lý riêng theo README).
# Dùng: scripts/sao-luu-node.sh <boot|validator1..4>   -> infra/besu/backups/<node>-<thời điểm>.tar.gz
source "$(dirname "$0")/chung.sh"

node="${1:-}"
[[ " ${ALL_NODES[*]} " == *" $node "* ]] || fail "dùng: $0 <${ALL_NODES[*]}>"

out_dir="$BESU_DIR/backups"
mkdir -p "$out_dir"
stamp="$(date -u +%Y%m%dT%H%M%SZ)"
file="$node-$stamp.tar.gz"

log "dừng gddd-besu-$node"
compose stop "gddd-besu-$node" >/dev/null
trap 'compose start "gddd-besu-$node" >/dev/null' EXIT
docker run --rm -u 0 --entrypoint sh -v "gddd-besu-$node-data:/data:ro" -v "$out_dir:/backup" "$BESU_IMAGE" \
  -c "tar -czf /backup/$file -C /data . && chown $(id -u):$(id -g) /backup/$file && chmod 600 /backup/$file"
log "đã ghi $out_dir/$file"
