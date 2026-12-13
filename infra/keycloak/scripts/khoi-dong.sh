#!/bin/bash
# Khởi động Keycloak sau gateway, chỉ tin header proxy từ hai cụm gateway (task T2.17).
#
# Keycloak đọc IP người dùng từ X-Forwarded-For (KC_PROXY_HEADERS=xforwarded) để ghi vào phiên
# (client_ip_masked của GET /api/v1/me/sessions) và sự kiện đăng nhập (cảnh báo chống dò AC-035 kèm IP).
# Không giới hạn nguồn thì Keycloak tin header từ mọi địa chỉ: ai gọi thẳng được Keycloak cũng giả được IP.
#
# Hai gateway nói chuyện với Keycloak qua mạng riêng "keycloak-edge" (docker-compose.yml): mạng internal,
# chỉ có keycloak, gateway-public, gateway-admin. Mạng do Docker tự cấp dải (không cố định dải để nhiều dự án
# Compose chạy song song không đụng nhau), nên dải tin cậy tính lúc khởi động: mọi địa chỉ của mạng
# keycloak-edge TRỪ địa chỉ cầu nối (gateway của mạng, là địa chỉ máy chủ Docker nhìn từ trong mạng): tiến
# trình trên máy chủ gọi thẳng vào mạng này đi ra từ địa chỉ đó và không được tin.
# Cổng Keycloak công bố trên 127.0.0.1 đi qua mạng mặc định, không thuộc dải tin cậy.
#
# Không tính được dải thì dừng (thoát khác 0), không chạy Keycloak với KC_PROXY_TRUSTED_ADDRESSES rỗng:
# rỗng nghĩa là tin mọi nguồn.
set -euo pipefail

EDGE_ALIAS="${KC_EDGE_ALIAS:?thiếu KC_EDGE_ALIAS (bí danh của keycloak trên mạng keycloak-edge)}"

die() {
    echo "khoi-dong.sh: $*" >&2
    exit 1
}

ip_to_int() {
    local IFS=.
    # shellcheck disable=SC2086
    set -- $1
    echo $(( ($1 << 24) | ($2 << 16) | ($3 << 8) | $4 ))
}

int_to_ip() {
    local n=$1
    echo "$(( (n >> 24) & 255 )).$(( (n >> 16) & 255 )).$(( (n >> 8) & 255 )).$(( n & 255 ))"
}

# /proc/net/route ghi địa chỉ dạng hex little-endian.
hex_le_to_int() {
    local h=$1
    echo $(( (0x${h:6:2} << 24) | (0x${h:4:2} << 16) | (0x${h:2:2} << 8) | 0x${h:0:2} ))
}

# Docker DNS trả địa chỉ của bí danh trên đúng mạng có bí danh đó.
edge_ip=""
for _ in $(seq 1 30); do
    # Ảnh Keycloak không có awk: lấy cột đầu của dòng đầu bằng read.
    read -r edge_ip _ < <(getent ahostsv4 "$EDGE_ALIAS" || true) || true
    [ -n "$edge_ip" ] && break
    sleep 1
done
[ -n "$edge_ip" ] || die "không phân giải được $EDGE_ALIAS"
edge_int=$(ip_to_int "$edge_ip")

# Tìm tuyến kết nối trực tiếp (Gateway = 0) chứa địa chỉ của Keycloak trên mạng keycloak-edge.
prefix=""
net_int=""
while read -r _iface dest gw _flags _ref _use _metric mask _rest; do
    [ "$gw" = "00000000" ] || continue
    [ "$mask" != "00000000" ] || continue
    d=$(hex_le_to_int "$dest")
    m=$(hex_le_to_int "$mask")
    if (( (edge_int & m) == d )); then
        net_int=$d
        bits=0
        for i in $(seq 31 -1 0); do
            if (( (m >> i) & 1 )); then bits=$((bits + 1)); else break; fi
        done
        prefix=$bits
        break
    fi
done < <(tail -n +2 /proc/net/route)
[ -n "$prefix" ] || die "không tìm thấy tuyến của mạng keycloak-edge cho $edge_ip"
(( prefix >= 8 && prefix <= 30 )) || die "độ dài tiền tố bất thường /$prefix"

# Cầu nối của mạng Docker là địa chỉ dùng được đầu tiên (Docker IPAM mặc định). Phần bù của địa chỉ đó trong
# dải: với mỗi bit phần máy i, khối /(32-i) gồm các địa chỉ khác cầu nối đúng ở bit i và giống ở mọi bit cao hơn.
bridge_int=$(( net_int + 1 ))
trusted=()
for i in $(seq 0 $(( 31 - prefix ))); do
    flipped=$(( bridge_int ^ (1 << i) ))
    block=$(( flipped & ~((1 << i) - 1) & 0xFFFFFFFF ))
    trusted+=("$(int_to_ip "$block")/$(( 32 - i ))")
done
(( ${#trusted[@]} > 0 )) || die "danh sách proxy tin cậy rỗng"

KC_PROXY_TRUSTED_ADDRESSES="$(IFS=,; echo "${trusted[*]}")"
export KC_PROXY_TRUSTED_ADDRESSES
echo "khoi-dong.sh: mạng keycloak-edge $(int_to_ip "$net_int")/$prefix, không tin cầu nối $(int_to_ip "$bridge_int"); KC_PROXY_TRUSTED_ADDRESSES=$KC_PROXY_TRUSTED_ADDRESSES"

exec /opt/keycloak/bin/kc.sh "$@"
