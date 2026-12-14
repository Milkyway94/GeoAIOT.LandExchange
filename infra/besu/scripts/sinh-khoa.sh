#!/usr/bin/env bash
# Sinh khoá và genesis cho mạng thử Besu vào infra/besu/generated/ (bị .gitignore, không bao giờ commit).
#   - 4 khoá validator + genesis IBFT 2.0 bằng `besu operator generate-blockchain-config`
#   - 1 khoá boot node (không phải validator, không vào extraData)
#   - 1 khoá tài khoản ký giao dịch ghi mốc của blockchain-service (initialWriter của AnchorRegistry, T5.1)
#   - 1 khoá quản trị hợp đồng ghi mốc (initialAdmin, tách riêng khỏi khoá ký; CC-213 — mạng thử: đơn vị vận hành giữ)
#   - danh sách node được phép (permissions_config.toml) và cấu hình node chung
# Không ghi đè khoá đã có: muốn sinh lại thì chạy `make besu-xoa-khoa XAC_NHAN=co` trước.
source "$(dirname "$0")/chung.sh"

[[ -e "$GEN_DIR/keys" ]] && fail "đã có khoá ở $GEN_DIR/keys; không ghi đè. Xoá có chủ đích bằng make besu-xoa-khoa XAC_NHAN=co."

umask 077
mkdir -p "$GEN_DIR"/{keys,config,tmp}
chmod 700 "$GEN_DIR"

besu_run() {
  docker run --rm -u "$(id -u):$(id -g)" -v "$GEN_DIR:/w" "$BESU_IMAGE" "$@" >/dev/null 2>"$GEN_DIR/tmp/besu.log" \
    || { cat "$GEN_DIR/tmp/besu.log" >&2; fail "lệnh besu lỗi: $*"; }
}

# Khoá secp256k1 sinh bởi Besu khi data-path chưa có tệp key.
gen_single_key() {
  local name="$1"
  mkdir -p "$GEN_DIR/keys/$name"
  besu_run --data-path="/w/keys/$name" public-key export --to="/w/keys/$name/key.pub"
  besu_run --data-path="/w/keys/$name" public-key export-address --to="/w/keys/$name/address"
}

log "sinh khoá boot node, tài khoản ký ghi mốc, tài khoản quản trị hợp đồng"
gen_single_key boot
gen_single_key ghi-moc
gen_single_key quan-tri
SIGNER_ADDRESS="$(tr -d '[:space:]' < "$GEN_DIR/keys/ghi-moc/address")"
ADMIN_ADDRESS="$(tr -d '[:space:]' < "$GEN_DIR/keys/quan-tri/address")"

log "sinh 4 khoá validator và genesis IBFT 2.0 (chain ID $BESU_CHAIN_ID)"
sed -e "s/__CHAIN_ID__/$BESU_CHAIN_ID/" \
    -e "s/__BLOCK_PERIOD__/$BESU_BLOCK_PERIOD_SECONDS/" \
    -e "s/__EPOCH_LENGTH__/$BESU_EPOCH_LENGTH/" \
    -e "s/__REQUEST_TIMEOUT__/$BESU_REQUEST_TIMEOUT_SECONDS/" \
    -e "s/__GAS_LIMIT__/$BESU_GAS_LIMIT/" \
    -e "s/__SIGNER_ADDRESS__/${SIGNER_ADDRESS#0x}/" \
    -e "s/__ADMIN_ADDRESS__/${ADMIN_ADDRESS#0x}/" \
    "$BESU_DIR/config/ibft-config.template.json" > "$GEN_DIR/tmp/ibft-config.json"
besu_run operator generate-blockchain-config \
  --config-file=/w/tmp/ibft-config.json --to=/w/tmp/out --private-key-file-name=key

cp "$GEN_DIR/tmp/out/genesis.json" "$GEN_DIR/config/genesis.json"
i=0
for dir in "$GEN_DIR"/tmp/out/keys/*/; do
  i=$((i + 1))
  node="validator$i"
  mkdir -p "$GEN_DIR/keys/$node"
  cp "$dir/key" "$dir/key.pub" "$GEN_DIR/keys/$node/"
  basename "$dir" > "$GEN_DIR/keys/$node/address"
done
[[ $i -eq 4 ]] || fail "generate-blockchain-config sinh $i khoá, cần 4"

# Địa chỉ IP cố định trong mạng riêng: boot .10, validator1..4 .11-.14 (khớp docker-compose.yml).
ip_of() {
  case "$1" in
    boot) echo "$BESU_IP_PREFIX.10" ;;
    validator*) echo "$BESU_IP_PREFIX.$((10 + ${1#validator}))" ;;
  esac
}
enode_of() { echo "enode://$(sed 's/^0x//' "$GEN_DIR/keys/$1/key.pub")@$(ip_of "$1"):30303"; }

BOOT_ENODE="$(enode_of boot)"
sed -e "s|__BOOT_ENODE__|$BOOT_ENODE|" "$BESU_DIR/config/besu-node.template.toml" > "$GEN_DIR/config/besu-node.toml"

{
  echo "# Sinh bởi scripts/sinh-khoa.sh — danh sách node được phép kết nối (local permissioning)."
  echo "nodes-allowlist=["
  for n in "${ALL_NODES[@]}"; do echo "  \"$(enode_of "$n")\","; done
  echo "]"
} > "$GEN_DIR/config/permissions_config.toml"

{
  echo "["
  sep=""
  for n in "${ALL_NODES[@]}"; do printf '%s  "%s"' "$sep" "$(enode_of "$n")"; sep=$',\n'; done
  printf '\n]\n'
} > "$GEN_DIR/config/static-nodes.json"

# Tóm tắt không bí mật cho blockchain-service (T5.3).
{
  echo "# Sinh bởi scripts/sinh-khoa.sh. Không chứa khoá riêng."
  echo "BESU_CHAIN_ID=$BESU_CHAIN_ID"
  echo "BESU_RPC_URL=$RPC_URL"
  echo "BESU_SIGNER_ADDRESS=$SIGNER_ADDRESS"
  echo "BESU_SIGNER_KEY_FILE=$GEN_DIR/keys/ghi-moc/key"
  echo "BESU_ADMIN_ADDRESS=$ADMIN_ADDRESS"
  echo "BESU_ADMIN_KEY_FILE=$GEN_DIR/keys/quan-tri/key"
  for n in "${VALIDATORS[@]}"; do echo "BESU_${n^^}_ADDRESS=$(cat "$GEN_DIR/keys/$n/address")"; done
  echo "BESU_BOOT_ADDRESS=$(cat "$GEN_DIR/keys/boot/address")"
} > "$GEN_DIR/thong-tin-mang.env"

rm -rf "$GEN_DIR/tmp"
# Giữ quyền chặt: thư mục 700, khoá riêng 600; tệp cấu hình đọc được để container đọc.
find "$GEN_DIR/keys" -type d -exec chmod 700 {} +
find "$GEN_DIR/keys" -name key -exec chmod 600 {} +
chmod 755 "$GEN_DIR" "$GEN_DIR/config"
chmod 644 "$GEN_DIR"/config/*

log "xong. Khoá ở $GEN_DIR/keys (không commit). Tóm tắt: $GEN_DIR/thong-tin-mang.env"
