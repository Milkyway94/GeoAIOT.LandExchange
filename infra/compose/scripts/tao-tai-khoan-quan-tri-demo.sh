#!/usr/bin/env bash
# Tạo/cập nhật (idempotent) tài khoản quản trị hệ thống mẫu `quantri.hethong` cho bản demo Cô Tô/Besu.
#
# - Nạp identity.officer + identity.officer_role (system_admin) từ gia-lap/coto-besu-demo.sql nếu chưa có.
# - Tạo người dùng realm Keycloak `officers` với id cố định 00000000-0000-4000-8000-0000000c0002,
#   mật khẩu demo (mặc định QuanTri@2026, ghi trong gia-lap/README-coto.md), vai trò realm system_admin.
# - Đăng ký TOTP qua luồng trình duyệt (realm cán bộ bắt buộc 2FA) và lưu bí mật TOTP vào tệp chỉ
#   trên máy chủ (mặc định <gốc triển khai>/.demo-system-admin-totp, mode 600, mẫu tên tệp có trong
#   .gitignore) cho automation Task 8. KHÔNG in, KHÔNG commit bí mật này.
# - Cập nhật identity.officer.external_id = id Keycloak (claim sub của token, AC-063).
#
# Chạy lại an toàn: không tạo trùng, không đổi mật khẩu đang dùng, không đổi TOTP đã có.
# Biến môi trường tuỳ chọn: KC_URL, KC_ADMIN_USER, KC_ADMIN_PASSWORD, GW_ADM, ADMIN_WEB,
# TOTP_FILE, DEMO_ADMIN_PASSWORD, PG_CONTAINER, PG_USER, PG_DATABASE.
#
# Lưu ý: mật khẩu QuanTri@2026 là mật khẩu DEMO trình diễn, không phải bí mật thật.
set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
ROOT="$(cd "$SCRIPT_DIR/../../.." && pwd)"
SQL_FILE="${DEMO_ADMIN_SQL:-$SCRIPT_DIR/../gia-lap/coto-besu-demo.sql}"
PG_CONTAINER="${PG_CONTAINER:-landexchange-dev-postgres-1}"
PG_USER="${PG_USER:-landexchange}"
PG_DATABASE="${PG_DATABASE:-landexchange}"
TOTP_FILE="${TOTP_FILE:-$ROOT/.demo-system-admin-totp}"

export DEMO_ROOT="$ROOT"
export DEMO_TOTP_FILE="$TOTP_FILE"
export PYTHONIOENCODING=utf-8

command -v python3 >/dev/null 2>&1 || { echo "LỖI: thiếu python3 để gọi API quản trị Keycloak." >&2; exit 1; }
[ -f "$SQL_FILE" ] || { echo "LỖI: không thấy tệp SQL $SQL_FILE" >&2; exit 1; }

if command -v docker >/dev/null 2>&1 && [ "$(docker inspect -f '{{.State.Running}}' "$PG_CONTAINER" 2>/dev/null || true)" = "true" ]; then
  PSQL=(docker exec -i "$PG_CONTAINER" psql -X -q -v ON_ERROR_STOP=1 -U "$PG_USER" -d "$PG_DATABASE")
elif command -v psql >/dev/null 2>&1; then
  PSQL=(psql -X -q -v ON_ERROR_STOP=1 -U "$PG_USER" -d "$PG_DATABASE")
else
  echo "LỖI: không có container PostgreSQL đang chạy ($PG_CONTAINER) và không có lệnh psql." >&2
  exit 1
fi

echo "== 1. Nạp dữ liệu identity.officer/officer_role (idempotent)"
"${PSQL[@]}" < "$SQL_FILE"

ID_FILE="$(mktemp)"
trap 'rm -f "$ID_FILE"' EXIT

echo "== 2. Tạo/liên kết tài khoản Keycloak realm officers"
python3 -I - "$ID_FILE" <<'PY'
# -*- coding: utf-8 -*-
"""Tạo (idempotent) tài khoản system_admin demo trong Keycloak realm officers và đăng ký TOTP.

Chỉ dùng thư viện chuẩn Python (chạy được Python 3.6 của máy chủ demo).
Không in mật khẩu hay bí mật TOTP ra đầu ra.
"""
import base64
import hashlib
import hmac
import html
import http.cookiejar
import json
import os
import re
import secrets
import struct
import sys
import tempfile
import time
import urllib.error
import urllib.parse
import urllib.request


def _force_utf8_stdio():
    """Máy chủ đặt LANG=C/POSIX và python3 -I bỏ qua PYTHONIOENCODING: ép stdout/stderr sang UTF-8."""
    for name in ("stdout", "stderr"):
        stream = getattr(sys, name, None)
        if stream is None:
            continue
        try:
            stream.reconfigure(encoding="utf-8", errors="replace")
        except AttributeError:
            import io
            buf = getattr(stream, "buffer", None)
            if buf is not None:
                setattr(sys, name, io.TextIOWrapper(buf, encoding="utf-8", errors="replace", line_buffering=True))


_force_utf8_stdio()

ROOT = os.environ.get("DEMO_ROOT") or os.path.abspath(".")
TOTP_FILE = os.environ.get("DEMO_TOTP_FILE") or os.path.join(ROOT, ".demo-system-admin-totp")
REALM = "officers"
ROLE_CODE = "system_admin"
FIXED_USER_ID = os.environ.get("DEMO_ADMIN_ID", "00000000-0000-4000-8000-0000000c0002")
USERNAME = os.environ.get("DEMO_ADMIN_USERNAME", "quantri.hethong")
PASSWORD = os.environ.get("DEMO_ADMIN_PASSWORD", "QuanTri@2026")
EMAIL = os.environ.get("DEMO_ADMIN_EMAIL", "quantri.hethong@example.com")
FIRST_NAME = os.environ.get("DEMO_ADMIN_FIRST_NAME", "Minh Quản")
LAST_NAME = os.environ.get("DEMO_ADMIN_LAST_NAME", "Nguyễn")


def load_env():
    """Đọc .env.example -> .env -> .env.dev (sau đè trước); bỏ dòng không phải KEY=VALUE."""
    env = {}
    for name in (".env.example", ".env", ".env.dev"):
        path = os.path.join(ROOT, name)
        if not os.path.isfile(path):
            continue
        try:
            with open(path, encoding="utf-8", errors="replace") as f:
                for raw in f:
                    line = raw.strip()
                    if not line or line.startswith("#") or "=" not in line:
                        continue
                    key, value = line.split("=", 1)
                    key = key.strip()
                    if re.match(r"^[A-Za-z_][A-Za-z0-9_]*$", key):
                        env[key] = value.strip()
        except OSError:
            pass
    return env


ENV = load_env()


def cfg_from_env(name):
    return os.environ.get(name) or ENV.get(name)


def cfg(name, default=None):
    value = cfg_from_env(name)
    return default if value in (None, "") else value


KC_URL = (os.environ.get("KC_URL") or cfg_from_env("KC_URL")
          or "http://127.0.0.1:" + cfg("KEYCLOAK_HOST_PORT", "15480")).rstrip("/")
ADMIN_USER = os.environ.get("KC_ADMIN_USER") or cfg_from_env("KC_BOOTSTRAP_ADMIN_USERNAME")
ADMIN_PASSWORD = os.environ.get("KC_ADMIN_PASSWORD") or cfg_from_env("KC_BOOTSTRAP_ADMIN_PASSWORD")
GW_ADM = (os.environ.get("GW_ADM") or cfg_from_env("KC_OFFICERS_FRONTEND_URL")
          or "http://localhost:" + cfg("GATEWAY_ADMIN_HOST_PORT", "15486")).rstrip("/")
ADMIN_WEB = (os.environ.get("ADMIN_WEB") or cfg_from_env("KC_ADMIN_WEB_ORIGIN") or GW_ADM).rstrip("/")
REDIRECT_URI = ADMIN_WEB + "/admin"


def fail(message):
    sys.stderr.write("LỖI: " + message + "\n")
    sys.exit(1)


def note(message):
    print(message, flush=True)


if not ADMIN_USER or not ADMIN_PASSWORD:
    fail("thiếu KC_BOOTSTRAP_ADMIN_USERNAME/KC_BOOTSTRAP_ADMIN_PASSWORD (hoặc KC_ADMIN_USER/KC_ADMIN_PASSWORD)")


# ---------------------------------------------------------------- HTTP như trình duyệt, không tự chuyển hướng
class NoRedirect(urllib.request.HTTPRedirectHandler):
    def redirect_request(self, *args, **kwargs):
        return None


class LocalhostSecurePolicy(http.cookiejar.DefaultCookiePolicy):
    """Keycloak 26 đặt Secure cho cookie phiên; trình duyệt coi http://localhost là ngữ cảnh an toàn."""

    def return_ok_secure(self, cookie, request):
        host = urllib.parse.urlsplit(request.get_full_url()).hostname
        return host in ("localhost", "127.0.0.1") or super().return_ok_secure(cookie, request)

    def set_ok(self, cookie, request):
        return super().set_ok(cookie, request)


class Browser:
    def __init__(self):
        jar = http.cookiejar.CookieJar(policy=LocalhostSecurePolicy())
        self.opener = urllib.request.build_opener(
            urllib.request.HTTPCookieProcessor(jar), NoRedirect(), urllib.request.HTTPSHandler())

    def request(self, method, url, data=None, headers=None):
        body = urllib.parse.urlencode(data).encode() if isinstance(data, dict) else data
        req = urllib.request.Request(url, data=body, method=method, headers=headers or {})
        if isinstance(data, dict):
            req.add_header("Content-Type", "application/x-www-form-urlencoded")
        try:
            with self.opener.open(req, timeout=60) as resp:
                return resp.status, resp.headers, resp.read().decode("utf-8", "replace")
        except urllib.error.HTTPError as e:
            return e.code, e.headers, e.read().decode("utf-8", "replace")

    def follow(self, method, url, data=None, stop_prefix=None, max_hops=15):
        hops = []
        for _ in range(max_hops):
            status, headers, body = self.request(method, url, data)
            hops.append((status, url))
            loc = headers.get("Location")
            if status in (301, 302, 303, 307) and loc:
                loc = urllib.parse.urljoin(url, loc)
                if stop_prefix and loc.startswith(stop_prefix):
                    return status, loc, body, hops
                method, url, data = "GET", loc, None
                continue
            return status, url, body, hops
        raise RuntimeError("quá nhiều lần chuyển hướng: " + " -> ".join(u for _, u in hops))


def query_of(url):
    return dict(urllib.parse.parse_qsl(urllib.parse.urlsplit(url).query))


def pkce():
    verifier = secrets.token_urlsafe(48)
    challenge = base64.urlsafe_b64encode(hashlib.sha256(verifier.encode()).digest()).rstrip(b"=").decode()
    return verifier, challenge


def form_action(body, form_id):
    m = re.search(r'<form[^>]*id="%s"[^>]*action="([^"]+)"' % re.escape(form_id), body) or \
        re.search(r'<form[^>]*action="([^"]+)"[^>]*id="%s"' % re.escape(form_id), body)
    return html.unescape(m.group(1)) if m else None


def input_value(body, name):
    m = re.search(r'<input[^>]*name="%s"[^>]*value="([^"]*)"' % re.escape(name), body) or \
        re.search(r'<input[^>]*value="([^"]*)"[^>]*name="%s"' % re.escape(name), body)
    return html.unescape(m.group(1)) if m else None


def totp(raw_secret, at=None, step=30, digits=6):
    """Cùng công thức với infra/keycloak/tests/kiem-thu-realm.py và infra/compose/scripts/smoke-v2.py."""
    counter = int((at or time.time()) // step)
    mac = hmac.new(raw_secret.encode(), struct.pack(">Q", counter), hashlib.sha1).digest()
    off = mac[-1] & 0x0F
    code = (struct.unpack(">I", mac[off:off + 4])[0] & 0x7FFFFFFF) % (10 ** digits)
    return str(code).zfill(digits)


def jwt_sub(token):
    try:
        part = token.split(".")[1]
        part += "=" * (-len(part) % 4)
        return json.loads(base64.urlsafe_b64decode(part.encode()).decode("utf-8")).get("sub")
    except Exception:
        return None


def err_brief(body):
    if isinstance(body, dict):
        picked = {k: body.get(k) for k in ("error", "errorMessage", "error_description", "errorMessage") if body.get(k)}
        return json.dumps(picked, ensure_ascii=False)[:300] if picked else str(sorted(body.keys()))[:300]
    if isinstance(body, str):
        return re.sub(r"\s+", " ", body)[:200]
    return str(body)[:200]


class Admin:
    REFRESH_MARGIN = 20

    def __init__(self):
        self.b = Browser()
        self.token = None
        self.expires_at = 0.0

    def _login(self):
        started = time.monotonic()
        try:
            st, _, body = self.b.request("POST", KC_URL + "/realms/master/protocol/openid-connect/token", {
                "grant_type": "password", "client_id": "admin-cli",
                "username": ADMIN_USER, "password": ADMIN_PASSWORD})
        except (urllib.error.URLError, TimeoutError, OSError) as e:
            fail("không kết nối được Keycloak ở %s: %s" % (KC_URL, e))
        if st != 200:
            fail("không lấy được token quản trị Keycloak ở %s (HTTP %s)" % (KC_URL, st))
        data = json.loads(body)
        self.token = data["access_token"]
        self.expires_at = started + float(data.get("expires_in") or 60)

    def call(self, method, path, payload=None):
        if self.token is None or time.monotonic() > self.expires_at - self.REFRESH_MARGIN:
            self._login()
        st, headers, body, parsed = 0, {}, "", ""
        for attempt in (0, 1):
            hdrs = {"Authorization": "Bearer " + self.token}
            data = None
            if payload is not None:
                data = json.dumps(payload, ensure_ascii=False).encode("utf-8")
                hdrs["Content-Type"] = "application/json"
            try:
                st, headers, body = self.b.request(method, KC_URL + "/admin/realms" + path, data, hdrs)
            except (urllib.error.URLError, TimeoutError, OSError) as e:
                fail("không gọi được API quản trị Keycloak %s %s: %s" % (method, path, e))
            if st == 401 and attempt == 0:
                self._login()
                continue
            parsed = body
            if body and body.lstrip()[:1] in "[{":
                try:
                    parsed = json.loads(body)
                except ValueError:
                    parsed = body
            break
        return st, headers, parsed


def user_lookup(admin):
    st, _, user = admin.call("GET", "/%s/users/%s" % (REALM, FIXED_USER_ID))
    if st == 200 and isinstance(user, dict):
        uid = user.get("id") or FIXED_USER_ID
        if user.get("username") != USERNAME:
            fail("id cố định %s đang thuộc tài khoản %r, không phải %s"
                 % (FIXED_USER_ID, user.get("username"), USERNAME))
        return uid, user, False
    if st != 404:
        fail("không tra được người dùng Keycloak %s (HTTP %s): %s" % (FIXED_USER_ID, st, err_brief(user)))
    st, _, found = admin.call("GET", "/%s/users?username=%s&exact=true" % (REALM, urllib.parse.quote(USERNAME)))
    if st == 200 and isinstance(found, list) and found:
        uid = found[0]["id"]
        if uid != FIXED_USER_ID:
            note("CẢNH BÁO: đã có tài khoản %s với id %s khác id cố định %s; dùng id hiện có."
                 % (USERNAME, uid, FIXED_USER_ID))
        return uid, found[0], False
    payload = {
        "id": FIXED_USER_ID,
        "username": USERNAME,
        "enabled": True,
        "email": EMAIL,
        "emailVerified": True,
        "firstName": FIRST_NAME,
        "lastName": LAST_NAME,
        "requiredActions": ["CONFIGURE_TOTP"],
        "credentials": [{"type": "password", "value": PASSWORD, "temporary": False}],
    }
    # POST /users của Keycloak tự sinh id và bỏ qua trường id; partialImport giữ đúng id cố định
    # (đã kiểm trên Keycloak 26.4.7) để external_id trong CSDL ổn định giữa các lần dựng lại.
    st, _, body = admin.call("POST", "/%s/partialImport" % REALM, {
        "ifResourceExists": "SKIP", "users": [payload]})
    if st not in (200, 201):
        fail("tạo tài khoản Keycloak thất bại (HTTP %s): %s" % (st, err_brief(body)))
    if isinstance(body, dict) and any(r.get("action") == "SKIP" for r in (body.get("results") or [])):
        fail("Keycloak bỏ qua tạo tài khoản %s (trùng username/email với bản ghi khác)" % USERNAME)
    st, _, user = admin.call("GET", "/%s/users/%s" % (REALM, FIXED_USER_ID))
    if st != 200 or not isinstance(user, dict):
        fail("Keycloak báo tạo xong nhưng không đọc được người dùng id cố định %s (HTTP %s): %s"
             % (FIXED_USER_ID, st, err_brief(user)))
    return FIXED_USER_ID, user, True


def get_credentials(admin, uid):
    st, _, creds = admin.call("GET", "/%s/users/%s/credentials" % (REALM, uid))
    if st != 200 or not isinstance(creds, list):
        fail("không đọc được thông tin xác thực của tài khoản (HTTP %s): %s" % (st, err_brief(creds)))
    return creds


def ensure_password(admin, uid, created, creds):
    if any(c.get("type") == "password" for c in creds):
        if created:
            note("Đã tạo tài khoản kèm mật khẩu demo.")
        else:
            note("Tài khoản đã tồn tại và có mật khẩu; KHÔNG đổi mật khẩu đang dùng.")
        return
    st, _, body = admin.call("PUT", "/%s/users/%s/reset-password" % (REALM, uid), {
        "type": "password", "value": PASSWORD, "temporary": False})
    if st not in (200, 204):
        fail("đặt mật khẩu demo thất bại (HTTP %s): %s" % (st, err_brief(body)))
    if not any(c.get("type") == "password" for c in get_credentials(admin, uid)):
        fail("đã gọi đặt mật khẩu nhưng Keycloak chưa ghi nhận credential password")
    note("Tài khoản chưa có mật khẩu; đã đặt mật khẩu demo.")


def ensure_role(admin, uid):
    st, _, role = admin.call("GET", "/%s/roles/%s" % (REALM, ROLE_CODE))
    if st != 200 or not isinstance(role, dict):
        fail("không tìm thấy vai trò realm %s (HTTP %s)" % (ROLE_CODE, st))
    st, _, mappings = admin.call("GET", "/%s/users/%s/role-mappings" % (REALM, uid))
    if st != 200 or not isinstance(mappings, dict):
        fail("không đọc được phân vai trò Keycloak (HTTP %s): %s" % (st, err_brief(mappings)))
    names = [r.get("name") for r in (mappings.get("realmMappings") or [])]
    if ROLE_CODE in names:
        note("Vai trò realm %s đã được gán." % ROLE_CODE)
        return
    st, _, body = admin.call("POST", "/%s/users/%s/role-mappings/realm" % (REALM, uid), [role])
    if st not in (200, 204):
        fail("gán vai trò realm %s thất bại (HTTP %s): %s" % (ROLE_CODE, st, err_brief(body)))
    note("Đã gán vai trò realm %s." % ROLE_CODE)


def write_secret(path, secret):
    """Ghi bí mật nguyên tử: mkstemp mode 600 cùng thư mục rồi os.replace; không để lại tệp dở."""
    directory = os.path.dirname(os.path.abspath(path)) or "."
    if not os.path.isdir(directory):
        os.makedirs(directory, exist_ok=True)
    fd, tmp = tempfile.mkstemp(prefix=".demo-system-admin-totp.", suffix=".tmp", dir=directory)
    try:
        try:
            os.write(fd, (secret + "\n").encode("ascii"))
            os.fsync(fd)
        finally:
            os.close(fd)
        os.chmod(tmp, 0o600)
        os.replace(tmp, path)
    except Exception:
        try:
            os.unlink(tmp)
        except OSError:
            pass
        raise
    os.chmod(path, 0o600)


def read_existing_secret():
    if not os.path.isfile(TOTP_FILE):
        fail("tài khoản đã có TOTP trong Keycloak nhưng thiếu tệp bí mật TOTP %s; "
             "không lấy lại được bí mật từ Keycloak" % TOTP_FILE)
    with open(TOTP_FILE, "r", encoding="ascii", errors="replace") as f:
        secret = f.read().strip()
    if not secret:
        fail("tệp bí mật TOTP %s rỗng" % TOTP_FILE)
    os.chmod(TOTP_FILE, 0o600)
    return secret


def enroll_totp(uid):
    verifier, challenge = pkce()
    params = {
        "client_id": "officer-portal", "redirect_uri": REDIRECT_URI, "response_type": "code",
        "scope": "openid", "state": secrets.token_hex(8), "code_challenge": challenge,
        "code_challenge_method": "S256",
    }
    b = Browser()
    auth_url = GW_ADM + "/realms/" + REALM + "/protocol/openid-connect/auth?" + urllib.parse.urlencode(params)
    st, url, body, _ = b.follow("GET", auth_url, stop_prefix=None)
    action = form_action(body, "kc-form-login")
    if st != 200 or not action:
        fail("không mở được biểu mẫu đăng nhập Keycloak (HTTP %s, trang %s)" % (st, url.split("?")[0]))
    st, url, body, _ = b.follow("POST", urllib.parse.urljoin(url, action), {
        "username": USERNAME, "password": PASSWORD, "credentialId": ""}, stop_prefix=REDIRECT_URI)
    if url.startswith(REDIRECT_URI) and query_of(url).get("code"):
        fail("Keycloak không buộc đăng ký TOTP (nhận mã uỷ quyền khi chưa có credential otp)")
    if 'name="password"' in body and form_action(body, "kc-form-login"):
        fail("đăng nhập Keycloak bằng tài khoản demo thất bại (sai mật khẩu hoặc bị khoá); "
             "không thử lại để tránh khoá do chống dò")
    raw = input_value(body, "totpSecret")
    taction = form_action(body, "kc-totp-settings-form")
    if not raw or not taction:
        fail("sau đăng nhập không thấy biểu mẫu đăng ký TOTP (HTTP %s, trang %s)" % (st, url.split("?")[0]))
    st, url, body, _ = b.follow("POST", urllib.parse.urljoin(url, taction), {
        "totp": totp(raw), "totpSecret": raw, "userLabel": USERNAME, "mode": "manual"},
        stop_prefix=REDIRECT_URI)
    code = query_of(url).get("code") if url.startswith(REDIRECT_URI) else None
    if not code:
        fail("gửi mã TOTP đăng ký không thành công (HTTP %s, trang %s)" % (st, url.split("?")[0]))
    st, _, token_body = Browser().request(
        "POST", GW_ADM + "/realms/" + REALM + "/protocol/openid-connect/token", {
            "grant_type": "authorization_code", "code": code, "redirect_uri": REDIRECT_URI,
            "client_id": "officer-portal", "code_verifier": verifier})
    if st != 200:
        fail("đổi mã uỷ quyền sau đăng ký TOTP thất bại (HTTP %s)" % st)
    token = json.loads(token_body)
    sub = jwt_sub(token.get("access_token") or "")
    if sub != uid:
        fail("sub của token (%s) khác id người dùng Keycloak (%s)" % (sub, uid))
    note("Đã đăng ký TOTP và đăng nhập thử thành công (token có sub khớp tài khoản).")
    write_secret(TOTP_FILE, raw)
    # .git có thể là tệp (git worktree) chứ không chỉ thư mục (checkout thường).
    if os.path.exists(os.path.join(ROOT, ".git")) and \
            os.path.abspath(TOTP_FILE).startswith(os.path.abspath(ROOT) + os.sep):
        note("CẢNH BÁO: tệp bí mật TOTP nằm trong thư mục git %s (đã có mẫu trong .gitignore); "
             "đây là tệp chỉ dành cho máy chủ, KHÔNG commit." % ROOT)
    note("Đã lưu bí mật TOTP vào tệp chỉ trên máy chủ: %s (mode 600). KHÔNG in/commit bí mật." % TOTP_FILE)


def main():
    if len(sys.argv) < 2:
        fail("thiếu đường dẫn tệp đầu ra id Keycloak")
    admin = Admin()
    uid, user, created = user_lookup(admin)
    if created:
        note("Đã tạo tài khoản Keycloak %s trong realm %s (id %s)." % (USERNAME, REALM, uid))
    else:
        note("Tài khoản Keycloak %s đã tồn tại (id %s); giữ nguyên thông tin." % (USERNAME, uid))
    if not user.get("enabled", True):
        note("CẢNH BÁO: tài khoản đang bị tắt (enabled=false) trong Keycloak.")

    creds = get_credentials(admin, uid)
    ensure_password(admin, uid, created, creds)
    ensure_role(admin, uid)

    creds = get_credentials(admin, uid)
    if any(c.get("type") == "otp" for c in creds):
        secret = read_existing_secret()
        note("TOTP đã được đăng ký; giữ nguyên credential và tệp bí mật (dài %d ký tự)." % len(secret))
        note("Tệp bí mật TOTP (chỉ trên máy chủ): %s" % TOTP_FILE)
    else:
        note("Chưa có TOTP; đăng ký TOTP qua luồng đăng nhập trình duyệt (realm bắt buộc 2FA)...")
        enroll_totp(uid)
        if not any(c.get("type") == "otp" for c in get_credentials(admin, uid)):
            fail("đăng ký TOTP xong nhưng Keycloak chưa ghi nhận credential otp")

    with open(sys.argv[1], "w", encoding="ascii") as f:
        f.write(uid + "\n")
    note("Id Keycloak của tài khoản: %s" % uid)


if __name__ == "__main__":
    main()
PY

KC_SUB="$(tr -d '[:space:]' < "$ID_FILE")"
if ! printf '%s' "$KC_SUB" | grep -Eq '^[0-9a-fA-F-]{36}$'; then
  echo "LỖI: id người dùng Keycloak không hợp lệ: '$KC_SUB'" >&2
  exit 1
fi

echo "== 3. Cập nhật identity.officer.external_id và kiểm vai trò"
"${PSQL[@]}" -v kc_id="$KC_SUB" <<'SQL'
UPDATE identity.officer
   SET external_id = :'kc_id'
 WHERE id = '00000000-0000-4000-8000-0000000c0002'
   AND external_id IS DISTINCT FROM :'kc_id'
RETURNING id, username, external_id;
SQL

ACTUAL_EXT="$("${PSQL[@]}" -tA -c \
  "SELECT external_id FROM identity.officer WHERE id = '00000000-0000-4000-8000-0000000c0002' AND external_id = '$KC_SUB';")"
if [ "$ACTUAL_EXT" != "$KC_SUB" ]; then
  echo "LỖI: chưa liên kết được identity.officer quantri.hethong với id Keycloak $KC_SUB" >&2
  exit 1
fi

ROLE_ROW="$("${PSQL[@]}" -tA -c \
  "SELECT role_code FROM identity.officer_role WHERE officer_id = '00000000-0000-4000-8000-0000000c0002' AND role_code = 'system_admin' AND valid_to IS NULL;")"
if [ "$ROLE_ROW" != "system_admin" ]; then
  echo "LỖI: thiếu vai trò system_admin hiệu lực cho quantri.hethong" >&2
  exit 1
fi

echo "Xong: quantri.hethong (id Keycloak $KC_SUB), vai trò system_admin, đã liên kết identity.officer.external_id."
echo "Bí mật TOTP (chỉ đọc trên máy chủ, không in): $TOTP_FILE"
