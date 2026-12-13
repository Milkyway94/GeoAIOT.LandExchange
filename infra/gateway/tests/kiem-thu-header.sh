#!/usr/bin/env bash
# Kiểm header bảo mật của hai cụm gateway trên hạ tầng đang chạy (task T2.1b). Chạy sau `make up`:
# `make gateway-test`. Chỉ cần bash và curl. Đọc cổng từ .env.example rồi .env ở gốc kho.
#
# Nội dung kiểm:
#   1. Tuyến API (lỗi do gateway sinh và phản hồi thật của upstream pg_tileserv) giữ CSP chặt
#      "default-src 'none'; frame-ancestors 'none'" và X-Frame-Options DENY.
#   2. Trang Keycloak (/realms/citizens/... qua cụm công khai, /realms/officers/... qua cụm quản trị)
#      mang đúng CSP và X-Frame-Options mà Keycloak gửi khi gọi thẳng, không bị gateway ghi đè;
#      trang lỗi HTML của Keycloak không bị đổi sang vỏ lỗi JSON; chuyển hướng và tài nguyên tĩnh
#      /resources/* không bị CSP "default-src 'none'".
#   3. Header bảo mật còn lại (nosniff, Referrer-Policy) vẫn có trên mọi phản hồi.
set -uo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/../../.." && pwd)"

env_get() {
  local name="$1" default="$2" value=""
  local f line
  for f in "$ROOT/.env.example" "$ROOT/.env"; do
    [[ -f "$f" ]] || continue
    line=$(grep -E "^${name}=" "$f" | tail -n 1 || true)
    [[ -n "$line" ]] && value="${line#*=}"
  done
  printf '%s' "${value:-$default}"
}

GW_PUB="http://localhost:$(env_get GATEWAY_PUBLIC_HOST_PORT 15485)"
GW_ADM="http://localhost:$(env_get GATEWAY_ADMIN_HOST_PORT 15486)"
KC_DIRECT="http://127.0.0.1:$(env_get KEYCLOAK_HOST_PORT 15480)"
# Web sau gateway (ingress cùng nguồn, T2.23): mặc định origin web = origin gateway (T2.24 bỏ mặc định cổng 3000).
WEB="$(env_get KC_WEB_ORIGIN "$GW_PUB")"
ADMIN_WEB="$(env_get KC_ADMIN_WEB_ORIGIN "$GW_ADM")"
API_CSP="default-src 'none'; frame-ancestors 'none'"

failures=0
check() {
  local name="$1" ok="$2" detail="${3:-}"
  if [[ "$ok" == 1 ]]; then
    echo "[ĐẠT] $name${detail:+ — $detail}"
  else
    echo "[LỖI] $name${detail:+ — $detail}"
    failures=$((failures + 1))
  fi
}

# In header phản hồi (không theo chuyển hướng). Tham số 2 (tuỳ chọn): header Host gửi kèm.
headers() {
  local url="$1" host="${2:-}"
  if [[ -n "$host" ]]; then
    curl -sS -o /dev/null -D - -H "Host: $host" "$url"
  else
    curl -sS -o /dev/null -D - "$url"
  fi | tr -d '\r'
}

# Giá trị header (không phân biệt hoa thường tên header), dòng đầu nếu lặp.
hval() { grep -i "^$2:" <<<"$1" | head -n 1 | cut -d: -f2- | sed 's/^ //'; }
hcount() { grep -ci "^$2:" <<<"$1"; }
status_of() { head -n 1 <<<"$1" | awk '{print $2}'; }

expect_api_headers() {
  local label="$1" h="$2"
  local csp xfo
  csp=$(hval "$h" Content-Security-Policy)
  xfo=$(hval "$h" X-Frame-Options)
  check "$label: CSP chặt của API" "$([[ "$csp" == "$API_CSP" && $(hcount "$h" Content-Security-Policy) == 1 ]] && echo 1)" "HTTP $(status_of "$h"), CSP: $csp"
  check "$label: X-Frame-Options DENY" "$([[ "$xfo" == DENY ]] && echo 1)" "$xfo"
  check "$label: nosniff, Referrer-Policy" \
    "$([[ $(hval "$h" X-Content-Type-Options) == nosniff && $(hval "$h" Referrer-Policy) == no-referrer ]] && echo 1)"
}

# So header của trang Keycloak qua gateway với chính trang đó gọi thẳng Keycloak (cùng Host để
# Keycloak dựng cùng URL frontend). Tham số 4: mã HTTP mong đợi.
expect_keycloak_headers() {
  local label="$1" gw_base="$2" path="$3" want="$4"
  local host="${gw_base#http://}"
  local via direct csp_via csp_direct xfo_via xfo_direct st
  via=$(headers "$gw_base$path")
  direct=$(headers "$KC_DIRECT$path" "$host")
  st=$(status_of "$via")
  csp_via=$(hval "$via" Content-Security-Policy)
  csp_direct=$(hval "$direct" Content-Security-Policy)
  xfo_via=$(hval "$via" X-Frame-Options)
  xfo_direct=$(hval "$direct" X-Frame-Options)
  check "$label: HTTP $want như Keycloak trả" "$([[ "$st" == "$want" && "$(status_of "$direct")" == "$want" ]] && echo 1)" "HTTP $st"
  check "$label: Content-Type của Keycloak (không bị đổi sang vỏ lỗi JSON)" \
    "$([[ "$(hval "$via" Content-Type)" == "$(hval "$direct" Content-Type)" ]] && echo 1)" "$(hval "$via" Content-Type)"
  check "$label: Keycloak có gửi CSP khi gọi thẳng" "$([[ -n "$csp_direct" ]] && echo 1)" "$csp_direct"
  check "$label: CSP qua gateway đúng CSP của Keycloak" \
    "$([[ -n "$csp_via" && "$csp_via" == "$csp_direct" && $(hcount "$via" Content-Security-Policy) == 1 ]] && echo 1)" "$csp_via"
  check "$label: không có CSP default-src 'none' của API" "$([[ "$csp_via" != *"default-src 'none'"* ]] && echo 1)"
  check "$label: X-Frame-Options đúng như Keycloak" "$([[ "$xfo_via" == "$xfo_direct" ]] && echo 1)" "${xfo_via:-(không có, như Keycloak)}"
  check "$label: nosniff, Referrer-Policy" \
    "$([[ $(hval "$via" X-Content-Type-Options) == nosniff && $(hval "$via" Referrer-Policy) == no-referrer ]] && echo 1)"
}

# Phản hồi Keycloak không mang CSP (chuyển hướng): gateway gắn bản chỉ cấm nhúng nguồn khác.
expect_keycloak_redirect() {
  local label="$1" url="$2"
  local h st csp
  h=$(headers "$url")
  st=$(status_of "$h")
  csp=$(hval "$h" Content-Security-Policy)
  check "$label: HTTP 30x" "$([[ "$st" == 30? ]] && echo 1)" "HTTP $st, Location: $(hval "$h" Location | cut -c1-80)"
  check "$label: CSP không phải default-src 'none'" "$([[ -n "$csp" && "$csp" != *"default-src 'none'"* ]] && echo 1)" "$csp"
}

# Lấy một đường dẫn CSS/JS /resources/... từ trang đăng nhập rồi kiểm không bị CSP của API.
expect_resource_ok() {
  local label="$1" gw_base="$2" page="$3"
  local res h csp st
  res=$(curl -sS "$gw_base$page" | grep -oE '/resources/[^"]+\.(css|js)' | head -n 1)
  if [[ -z "$res" ]]; then
    check "$label: tìm thấy tài nguyên /resources/ trong trang" 0
    return
  fi
  h=$(headers "$gw_base$res")
  st=$(status_of "$h")
  csp=$(hval "$h" Content-Security-Policy)
  check "$label: $res HTTP 200" "$([[ "$st" == 200 ]] && echo 1)" "HTTP $st"
  check "$label: tài nguyên tĩnh không bị CSP default-src 'none'" "$([[ "$csp" != *"default-src 'none'"* ]] && echo 1)" "CSP: $csp"
}

echo "== Cụm công khai $GW_PUB"
expect_api_headers "API /api/v1/listings (gateway sinh lỗi, service chưa chạy)" "$(headers "$GW_PUB/api/v1/listings")"
expect_api_headers "API /api/v1/khong-ton-tai (404 gateway)" "$(headers "$GW_PUB/api/v1/khong-ton-tai")"
expect_api_headers "API /api/v1/tiles/admin-units/0/0/0.mvt (upstream pg_tileserv)" \
  "$(headers "$GW_PUB/api/v1/tiles/admin-units/0/0/0.mvt")"
enc() { printf '%s' "$1" | sed 's/:/%3A/g; s#/#%2F#g'; }
PKCE="code_challenge=E9Melhoa2OwvFrEMTJguCHaoeK1t8URWbuGJSstw-cM&code_challenge_method=S256&state=kiem-thu"
# Realm công dân chỉ có VNeID: trang auth chuyển thẳng sang môi giới VNeID, không có biểu mẫu.
CIT_AUTH="/realms/citizens/protocol/openid-connect/auth?client_id=citizen-portal&response_type=code&scope=openid&redirect_uri=$(enc "$WEB/dang-nhap/xu-ly")&$PKCE"
CIT_BAD="/realms/citizens/protocol/openid-connect/auth?client_id=citizen-portal&response_type=code&scope=openid&redirect_uri=$(enc "http://khong-hop-le.example/cb")&$PKCE"
CIT_IFRAME="/realms/citizens/protocol/openid-connect/login-status-iframe.html"
expect_keycloak_redirect "Realm công dân /realms/citizens/.../auth (chuyển sang VNeID)" "$GW_PUB$CIT_AUTH"
expect_keycloak_headers "Realm công dân, trang lỗi redirect_uri" "$GW_PUB" "$CIT_BAD" 400
expect_keycloak_headers "Realm công dân, login-status-iframe.html" "$GW_PUB" "$CIT_IFRAME" 200
expect_resource_ok "Realm công dân" "$GW_PUB" "$CIT_BAD"

echo "== Cụm quản trị $GW_ADM"
expect_api_headers "API /api/v1/admin/users (gateway sinh lỗi)" "$(headers "$GW_ADM/api/v1/admin/users")"
# docs/04 QT-VR5: redirect_uri cán bộ đúng một giá trị <origin cổng quản trị>/admin (task T2.24).
OFF_AUTH_BASE="/realms/officers/protocol/openid-connect/auth?client_id=officer-portal&response_type=code&scope=openid"
OFF_AUTH="$OFF_AUTH_BASE&redirect_uri=$(enc "$ADMIN_WEB/admin")&$PKCE"
expect_keycloak_headers "Realm cán bộ /realms/officers/.../auth (trang đăng nhập)" "$GW_ADM" "$OFF_AUTH" 200
for bad in "$ADMIN_WEB/admin/auth/callback" "$ADMIN_WEB/admin/ho-so" "$ADMIN_WEB/*"; do
  expect_keycloak_headers "Realm cán bộ, redirect_uri $bad bị từ chối" "$GW_ADM" \
    "$OFF_AUTH_BASE&redirect_uri=$(enc "$bad")&$PKCE" 400
done
expect_keycloak_headers "Realm cán bộ, login-status-iframe.html" "$GW_ADM" "/realms/officers/protocol/openid-connect/login-status-iframe.html" 200
expect_resource_ok "Realm cán bộ" "$GW_ADM" "$OFF_AUTH"

if (( failures > 0 )); then
  echo "KẾT QUẢ: $failures mục LỖI"
  exit 1
fi
echo "KẾT QUẢ: tất cả ĐẠT"
