#!/usr/bin/env python3
"""Kiểm thử realm Keycloak trên hạ tầng đang chạy (task T2.1). Chỉ thư viện chuẩn Python.

Chạy sau `make up`: `make keycloak-test` (hoặc `python3 -I infra/keycloak/tests/kiem-thu-realm.py`).
Đọc cổng và bí mật DEV từ .env.example rồi .env ở gốc kho. Mọi lời gọi tới realm đi qua hai cụm
gateway như trình duyệt thật; riêng API quản trị Keycloak (tạo, xoá tài khoản kiểm thử) gọi thẳng
cổng Keycloak trên 127.0.0.1.

Nội dung kiểm:
  A. Realm công dân: VNeID là IdP duy nhất, không biểu mẫu mật khẩu, không đăng ký, không quên mật
     khẩu, không cấp token bằng mật khẩu; đăng nhập qua giả lập VNeID theo authorization code + PKCE
     lấy được token; claim theo docs/04 mục 2.3; kịch bản lỗi của giả lập không sinh ra token.
  B. Realm cán bộ: tài khoản mới bị buộc đăng ký TOTP trước khi có token; lần sau phải nhập TOTP;
     5 lần sai TOTP thì khoá (AC-035); không cấp token bằng mật khẩu; claim vai trò, acr, aud.
  C. Token không mang mã quyền, phạm vi dữ liệu (docs/06 mục 5.3, docs/04 mục 2.3).
  D. Gateway: token công dân qua cụm công khai, token cán bộ qua cụm quản trị; đổi chéo bị 401.
  Địa chỉ chuyển hướng (docs/04 QT-VR1, QT-VR5, QT-VR6; task T2.24): mỗi client cổng web khai đúng một redirect_uri
  và đúng một địa chỉ quay về sau đăng xuất, khớp tuyệt đối; giá trị cũ, ký tự đại diện, đường con bị Keycloak 400.
  Ứng dụng điện thoại (docs/04 QT-VR7, task T4.19): citizen-portal khai đúng danh sách cho phép {cổng web, ứng dụng},
  redirect_uri của ứng dụng (KC_CITIZEN_APP_REDIRECT_URI, mặc định sangddcantho://dang-nhap/xu-ly, CẦN CHỐT: CC-228)
  được nhận; biến thể của nó (chuỗi truy vấn, đường con, lược đồ khác) bị 400.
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
import time
import urllib.error
import urllib.parse
import urllib.request

# In tiếng Việt được kể cả khi máy chủ đặt LANG=C/POSIX hoặc chạy Python 3.6 (chưa có TextIOWrapper.reconfigure):
# ép stdout/stderr sang UTF-8.
def _force_utf8_stdio():
    for _name in ("stdout", "stderr"):
        _stream = getattr(sys, _name, None)
        if _stream is None:
            continue
        try:
            _stream.reconfigure(encoding="utf-8", errors="replace")
        except AttributeError:
            # Python < 3.7: tách luồng nhị phân khỏi TextIOWrapper cũ (tránh bộ dọn rác đóng buffer) rồi bọc lại UTF-8.
            import io
            _detach = getattr(_stream, "detach", None)
            _buf = _detach() if _detach is not None else getattr(_stream, "buffer", None)
            if _buf is not None:
                setattr(sys, _name, io.TextIOWrapper(_buf, encoding="utf-8", errors="replace", line_buffering=True))
_force_utf8_stdio()

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", "..", ".."))
# Keycloak ghi khoá vĩnh viễn (permanentLockout) bằng failedLoginNotBefore = Long.MAX_VALUE.
PERMANENT_LOCK_NOT_BEFORE = 2 ** 63 - 1
FORBIDDEN_SCOPE_CLAIMS = ("admin_unit_codes", "city_wide", "permissions", "data_scope", "registry_branch_id")


def load_env():
    env = {}
    for name in (".env.example", ".env"):
        path = os.path.join(ROOT, name)
        if not os.path.exists(path):
            continue
        with open(path, encoding="utf-8") as f:
            for line in f:
                line = line.strip()
                if line and not line.startswith("#") and "=" in line:
                    k, v = line.split("=", 1)
                    env[k.strip()] = v.strip()
    env.update({k: v for k, v in os.environ.items() if k.startswith(("KC_", "GATEWAY_", "VNEID_", "KEYCLOAK_"))})
    return env


ENV = load_env()
GW_PUB = ENV.get("KC_CITIZENS_FRONTEND_URL") or f"http://localhost:{ENV.get('GATEWAY_PUBLIC_HOST_PORT', '15485')}"
GW_ADM = ENV.get("KC_OFFICERS_FRONTEND_URL") or f"http://localhost:{ENV.get('GATEWAY_ADMIN_HOST_PORT', '15486')}"
VNEID = ENV.get("VNEID_MOCK_ISSUER") or f"http://localhost:{ENV.get('VNEID_MOCK_HOST_PORT', '15491')}"
KC_DIRECT = f"http://127.0.0.1:{ENV.get('KEYCLOAK_HOST_PORT', '15480')}"
# Từ T2.23 web nằm sau gateway (ingress cùng nguồn): origin web = origin gateway (task T2.24 bỏ mặc định cổng 3000).
WEB = ENV.get("KC_WEB_ORIGIN") or GW_PUB
ADMIN_WEB = ENV.get("KC_ADMIN_WEB_ORIGIN") or GW_ADM
# docs/04 QT-VR1: đúng một redirect_uri của cổng web công dân, khớp tuyệt đối, không chuỗi truy vấn (task T2.22).
CITIZEN_REDIRECT = WEB + "/dang-nhap/xu-ly"
CITIZEN_REDIRECT_OLD = WEB + "/auth/callback"
# docs/04 QT-VR7: redirect_uri của ứng dụng điện thoại, cùng giá trị realm citizens nạp (task T4.19). Đề xuất của tài
# liệu, CẦN CHỐT: CC-228. Danh sách cho phép của citizen-portal là đúng hai phần tử: cổng web và ứng dụng.
CITIZEN_APP_REDIRECT = ENV.get("KC_CITIZEN_APP_REDIRECT_URI") or "sangddcantho://dang-nhap/xu-ly"
CITIZEN_ALLOWED_REDIRECTS = {CITIZEN_REDIRECT, CITIZEN_APP_REDIRECT}
# docs/04 QT-VR6: đúng một địa chỉ quay về sau đăng xuất của cổng công dân (task T2.24).
CITIZEN_POST_LOGOUT = WEB + "/"
# docs/04 QT-VR5: cổng cán bộ dùng cùng một giá trị cho redirect_uri và post_logout_redirect_uri (task T2.24).
OFFICER_REDIRECT = ADMIN_WEB + "/admin"
OFFICER_REDIRECT_OLD = ADMIN_WEB + "/admin/auth/callback"
# Trang của cổng web, nơi Keycloak chuyển về (dừng theo chuyển hướng ở đây). Từ T2.23 nguồn web trùng nguồn gateway
# (gateway là ingress cùng nguồn), nên không dừng theo cả nguồn WEB: trang Keycloak /realms/... cũng thuộc nguồn đó.
CITIZEN_WEB_PAGES = (WEB + "/dang-nhap", WEB + "/auth/")
ADMIN_WEB_PAGES = (ADMIN_WEB + "/admin",)

RESULTS = []


def check(name, ok, detail=""):
    RESULTS.append(bool(ok))
    print(f"[{'ĐẠT' if ok else 'LỖI'}] {name}" + (f" — {detail}" if detail else ""))
    return ok


# ---------------------------------------------------------------- HTTP như trình duyệt, không tự chuyển hướng
class NoRedirect(urllib.request.HTTPRedirectHandler):
    def redirect_request(self, *args, **kwargs):
        return None


class LocalhostSecurePolicy(http.cookiejar.DefaultCookiePolicy):
    """Keycloak 26 luôn đặt cờ Secure cho cookie phiên. Trình duyệt coi http://localhost là ngữ cảnh an
    toàn nên vẫn gửi; cookiejar của Python thì không. Chính sách này làm như trình duyệt, chỉ với localhost."""

    def return_ok_secure(self, cookie, request):
        host = urllib.parse.urlsplit(request.get_full_url()).hostname
        return host in ("localhost", "127.0.0.1") or super().return_ok_secure(cookie, request)

    def set_ok(self, cookie, request):
        return super().set_ok(cookie, request)


class Browser:
    def __init__(self):
        jar = http.cookiejar.CookieJar(policy=LocalhostSecurePolicy())
        self.opener = urllib.request.build_opener(urllib.request.HTTPCookieProcessor(jar), NoRedirect())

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
        """Theo chuyển hướng tới khi gặp trang (2xx/4xx/5xx) hoặc Location bắt đầu bằng stop_prefix."""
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


# ---------------------------------------------------------------- JWT: giải mã và kiểm RS256 bằng JWKS
def b64d(s):
    return base64.urlsafe_b64decode(s + "=" * (-len(s) % 4))


def jwt_parts(token):
    h, p, s = token.split(".")
    return json.loads(b64d(h)), json.loads(b64d(p)), b64d(s), (h + "." + p).encode()


SHA256_PREFIX = bytes.fromhex("3031300d060960864801650304020105000420")


def rs256_valid(token, jwks):
    header, _, sig, signed = jwt_parts(token)
    for key in jwks.get("keys", []):
        if key.get("kid") != header.get("kid") or key.get("kty") != "RSA":
            continue
        n = int.from_bytes(b64d(key["n"]), "big")
        e = int.from_bytes(b64d(key["e"]), "big")
        k = (n.bit_length() + 7) // 8
        em = pow(int.from_bytes(sig, "big"), e, n).to_bytes(k, "big")
        digest_info = SHA256_PREFIX + hashlib.sha256(signed).digest()
        expected = b"\x00\x01" + b"\xff" * (k - len(digest_info) - 3) + b"\x00" + digest_info
        return hmac.compare_digest(em, expected)
    return False


def totp(raw_secret, at=None, step=30, digits=6):
    counter = int((at or time.time()) // step)
    mac = hmac.new(raw_secret.encode(), struct.pack(">Q", counter), hashlib.sha1).digest()
    off = mac[-1] & 0x0F
    code = (struct.unpack(">I", mac[off:off + 4])[0] & 0x7FFFFFFF) % (10 ** digits)
    return str(code).zfill(digits)


def wait_next_totp_window():
    time.sleep(30 - (time.time() % 30) + 1)


# ---------------------------------------------------------------- API quản trị Keycloak (cổng trực tiếp)
class Admin:
    """Gọi API quản trị Keycloak bằng token admin-cli của realm master. Token đó sống 60 giây (V2 lần 4 L12): lấy
    token mới khi token hiện tại đã quá nửa đời hoặc khi Keycloak trả 401, nên đối tượng dùng được suốt một lượt
    kiểm dài (smoke-v2 dùng lại tới bước dọn)."""

    # Làm mới trước khi token còn dưới REFRESH_MARGIN giây (đồng hồ của máy chạy kiểm, không đọc exp để khỏi lệch giờ).
    REFRESH_MARGIN = 30

    def __init__(self):
        self.b = Browser()
        self.token = None
        self.expires_at = 0.0
        self._login()

    def _login(self):
        started = time.monotonic()
        st, _, body = self.b.request("POST", KC_DIRECT + "/realms/master/protocol/openid-connect/token", {
            "grant_type": "password", "client_id": "admin-cli",
            "username": ENV["KC_BOOTSTRAP_ADMIN_USERNAME"], "password": ENV["KC_BOOTSTRAP_ADMIN_PASSWORD"]})
        if st != 200:
            raise RuntimeError(f"không lấy được token quản trị: {st} {body[:200]}")
        data = json.loads(body)
        self.token = data["access_token"]
        self.expires_at = started + float(data.get("expires_in") or 60)

    def _send(self, method, path, data, content_type):
        headers = {"Authorization": "Bearer " + self.token}
        if content_type:
            headers["Content-Type"] = content_type
        return self.b.request(method, KC_DIRECT + "/admin/realms" + path, data, headers)

    def call(self, method, path, payload=None):
        if time.monotonic() > self.expires_at - self.REFRESH_MARGIN:
            self._login()
        data = json.dumps(payload).encode() if payload is not None else None
        content_type = "application/json" if payload is not None else None
        st, h, body = self._send(method, path, data, content_type)
        if st == 401:
            self._login()
            st, h, body = self._send(method, path, data, content_type)
        return st, h, (json.loads(body) if body and body.lstrip()[:1] in "[{" else body)


# ---------------------------------------------------------------- Kiểm địa chỉ chuyển hướng (QT-VR1, VR5, VR6)
def authorize_rejected(gw, realm, client_id, redirect_uri, stop_prefix):
    """Gửi yêu cầu authorize với redirect_uri cho trước. Trả (bị từ chối 400 không chuyển hướng đi, mô tả)."""
    _, challenge = pkce()
    qs = urllib.parse.urlencode({"client_id": client_id, "redirect_uri": redirect_uri, "response_type": "code",
                                 "scope": "openid", "state": "kiem-thu", "code_challenge": challenge,
                                 "code_challenge_method": "S256"})
    st, final_url, _, _ = Browser().follow("GET", f"{gw}/realms/{realm}/protocol/openid-connect/auth?" + qs,
                                           stop_prefix=stop_prefix)
    return st == 400 and not final_url.startswith(stop_prefix) and not final_url.startswith(VNEID), \
        f"{st} {final_url[:90]}"


def authorize_accepted(gw, realm, client_id, redirect_uri):
    """redirect_uri đã khai: Keycloak không trả 400 mà chuyển tiếp sang VNeID (identity-provider-redirector)."""
    _, challenge = pkce()
    qs = urllib.parse.urlencode({"client_id": client_id, "redirect_uri": redirect_uri, "response_type": "code",
                                 "scope": "openid", "state": "kiem-thu", "code_challenge": challenge,
                                 "code_challenge_method": "S256"})
    st, final_url, _, _ = Browser().follow("GET", f"{gw}/realms/{realm}/protocol/openid-connect/auth?" + qs,
                                           stop_prefix=(VNEID,))
    return st != 400 and final_url.startswith(VNEID), f"{st} {final_url[:90]}"


def logout_status(gw, realm, client_id, post_logout_uri):
    """Endpoint đăng xuất RP-initiated của Keycloak: post_logout_redirect_uri không khớp thì 400; khớp thì (không
    có phiên) Keycloak chuyển thẳng 302 về đúng địa chỉ đó. Trả (HTTP, Location)."""
    qs = urllib.parse.urlencode({"client_id": client_id, "post_logout_redirect_uri": post_logout_uri})
    st, h, _ = Browser().request("GET", f"{gw}/realms/{realm}/protocol/openid-connect/logout?" + qs)
    return st, h.get("Location") or ""


def check_post_logout(gw, realm, client_id, good, bads):
    st, loc = logout_status(gw, realm, client_id, good)
    check(f"{realm}: post_logout_redirect_uri đã khai ({good}) được nhận, 302 về đúng địa chỉ đó",
          st == 302 and loc == good, f"{st} {loc}")
    for bad in bads:
        st, _ = logout_status(gw, realm, client_id, bad)
        check(f"{realm}: post_logout_redirect_uri khác giá trị đã khai bị Keycloak từ chối 400 ({bad})", st == 400, str(st))


# ---------------------------------------------------------------- A. Realm công dân
def citizen_login(sub, scenario="normal"):
    """Đi luồng authorization code + PKCE qua gateway công khai và giả lập VNeID.
    Trả (code hoặc None, verifier, mô tả bước, bước đầu tiên có phải chuyển thẳng sang VNeID)."""
    b = Browser()
    verifier, challenge = pkce()
    params = {"client_id": "citizen-portal", "redirect_uri": CITIZEN_REDIRECT, "response_type": "code",
              "scope": "openid", "state": secrets.token_hex(8), "nonce": secrets.token_hex(8),
              "code_challenge": challenge, "code_challenge_method": "S256"}
    url = GW_PUB + "/realms/citizens/protocol/openid-connect/auth?" + urllib.parse.urlencode(params)
    st, final_url, body, hops = b.follow("GET", url, stop_prefix=CITIZEN_WEB_PAGES)
    went_to_vneid = final_url.startswith(VNEID + "/authorize") and st == 200
    no_password_form = 'name="password"' not in body
    req_id = input_value(body, "request_id")
    if not (went_to_vneid and req_id):
        return None, verifier, f"không tới trang VNeID giả lập: {st} {final_url}", went_to_vneid and no_password_form
    st, final_url, body, hops2 = b.follow("POST", VNEID + "/authorize/decision", {
        "request_id": req_id, "sub": sub, "decision": "approve", "scenario": scenario}, stop_prefix=CITIZEN_WEB_PAGES)
    if final_url.startswith(CITIZEN_REDIRECT):
        q = query_of(final_url)
        if q.get("state") != params["state"]:
            return None, verifier, "state không khớp", True
        return q.get("code"), verifier, f"{len(hops) + len(hops2)} bước chuyển hướng", True
    return None, verifier, f"dừng ở {st} {final_url}", True


def citizen_token(code, verifier):
    st, _, body = Browser().request("POST", GW_PUB + "/realms/citizens/protocol/openid-connect/token", {
        "grant_type": "authorization_code", "code": code, "redirect_uri": CITIZEN_REDIRECT,
        "client_id": "citizen-portal", "client_secret": ENV["KC_CITIZEN_PORTAL_CLIENT_SECRET"],
        "code_verifier": verifier})
    return st, json.loads(body) if body.startswith("{") else body


def test_citizens(admin):
    print("\n== A. Realm công dân (citizens)")
    st, _, realm = admin.call("GET", "/citizens")
    check("realm citizens: tắt đăng ký, quên mật khẩu, ghi nhớ đăng nhập",
          not realm["registrationAllowed"] and not realm["resetPasswordAllowed"] and not realm["rememberMe"])
    st, _, idps = admin.call("GET", "/citizens/identity-provider/instances")
    check("IdP duy nhất là vneid", [i["alias"] for i in idps] == ["vneid"], str([i["alias"] for i in idps]))
    st, _, execs = admin.call("GET", "/citizens/authentication/flows/citizens-browser/executions")
    providers = [e.get("providerId") for e in execs]
    check("luồng trình duyệt chỉ có cookie + chuyển sang VNeID, không biểu mẫu mật khẩu/OTP",
          providers == ["auth-cookie", "identity-provider-redirector"], str(providers))
    check("đăng ký, direct grant, quên mật khẩu trỏ luồng chặn",
          realm["registrationFlow"] == realm["directGrantFlow"] == realm["resetCredentialsFlow"] == "citizens-deny-all")
    st, _, actions = admin.call("GET", "/citizens/authentication/required-actions")
    enabled = [a["alias"] for a in actions if a["enabled"]]
    check("không hành động bắt buộc nào về mật khẩu/OTP/thư điện tử",
          not {"UPDATE_PASSWORD", "CONFIGURE_TOTP", "VERIFY_EMAIL", "VERIFY_PROFILE"} & set(enabled), str(enabled))

    st, _, clients = admin.call("GET", "/citizens/clients?clientId=citizen-portal")
    uris = (clients[0].get("redirectUris") if isinstance(clients, list) and clients else None)
    check("QT-VR1, QT-VR7: Valid Redirect URIs của citizen-portal đúng danh sách cho phép {<origin>/dang-nhap/xu-ly, "
          f"{CITIZEN_APP_REDIRECT}}}, không ký tự đại diện",
          isinstance(uris, list) and len(uris) == len(CITIZEN_ALLOWED_REDIRECTS) and set(uris) == CITIZEN_ALLOWED_REDIRECTS,
          str(uris))
    for good in sorted(CITIZEN_ALLOWED_REDIRECTS):
        ok, detail = authorize_accepted(GW_PUB, "citizens", "citizen-portal", good)
        check(f"QT-VR1, QT-VR7: Keycloak nhận redirect_uri đã khai ({good}), chuyển sang VNeID", ok, detail)
    app_scheme = CITIZEN_APP_REDIRECT.split("://", 1)[0]
    for bad in (CITIZEN_REDIRECT_OLD, CITIZEN_REDIRECT + "?quay_lai=%2Ftong-quan", WEB + "/dang-nhap/xu-ly/khac",
                WEB + "/*", WEB + "/", "http://localhost:3000/dang-nhap/xu-ly",
                CITIZEN_APP_REDIRECT + "?quay_lai=%2Fho-so", CITIZEN_APP_REDIRECT + "/khac", app_scheme + "://*",
                app_scheme + "://ho-so/", "sangddgiamao://dang-nhap/xu-ly"):
        ok, detail = authorize_rejected(GW_PUB, "citizens", "citizen-portal", bad, CITIZEN_WEB_PAGES)
        check(f"QT-VR2: Keycloak từ chối redirect_uri khác giá trị đã khai ({bad})", ok, detail)

    attrs = (clients[0].get("attributes") or {}) if isinstance(clients, list) and clients else {}
    check("QT-VR6: citizen-portal có đúng một Valid Post Logout Redirect URI <origin>/, không ký tự đại diện",
          attrs.get("post.logout.redirect.uris") == CITIZEN_POST_LOGOUT, str(attrs.get("post.logout.redirect.uris")))
    check_post_logout(GW_PUB, "citizens", "citizen-portal", CITIZEN_POST_LOGOUT,
                      (WEB + "/*", WEB + "/tong-quan", WEB + "/?quay_lai=%2Ftong-quan", "http://evil.example/"))

    st, _, existing = admin.call("GET", "/citizens/users?briefRepresentation=true&max=200")
    before = {u["username"] for u in existing}

    jwks = json.loads(Browser().request("GET", GW_PUB + "/realms/citizens/protocol/openid-connect/certs")[2])
    code, verifier, note, direct_to_vneid = citizen_login("vneid-gl-0001")
    check("trang đăng nhập realm chuyển thẳng sang VNeID, không có ô mật khẩu", direct_to_vneid)
    check("đăng nhập VNeID giả lập (Nguyễn Văn A) trả code về cổng công dân", bool(code), note)
    st, tok = citizen_token(code, verifier) if code else (0, {})
    check("đổi code lấy token (client bí mật + PKCE) qua gateway công khai", st == 200 and "access_token" in tok, str(st))
    if st != 200:
        return None
    _, at, _, _ = jwt_parts(tok["access_token"])
    _, it, _, _ = jwt_parts(tok["id_token"])
    print("    access_token claims:", json.dumps({k: at[k] for k in sorted(at) if k not in ("jti",)}, ensure_ascii=False))
    print("    id_token claims (định danh):", json.dumps({k: it.get(k) for k in (
        "personal_id", "full_name", "birthdate", "permanent_address", "vneid_level")}, ensure_ascii=False))
    check("chữ ký access_token hợp lệ theo JWKS của realm", rs256_valid(tok["access_token"], jwks))
    check("iss là realm công dân qua gateway công khai", at["iss"] == GW_PUB + "/realms/citizens", at["iss"])
    aud = at["aud"] if isinstance(at["aud"], list) else [at["aud"]]
    check("aud chứa gddd-public-api", "gddd-public-api" in aud, str(aud))
    check("identity_provider = vneid, vneid_level = level_2",
          at.get("identity_provider") == "vneid" and at.get("vneid_level") == "level_2")
    check("vneid_subject_id = sub của VNeID", at.get("vneid_subject_id") == "vneid-gl-0001")
    check("có sid (KC-03)", bool(at.get("sid")), str(at.get("sid")))
    check("access_token 15 phút", at["exp"] - at["iat"] == 900, str(at["exp"] - at["iat"]))
    check("token công dân không mang vai trò", "realm_access" not in at and "resource_access" not in at)
    check("access_token không mang dữ liệu nhân thân (chỉ id_token)",
          not {"personal_id", "full_name", "birthdate", "permanent_address"} & set(at))
    check("id_token mang nhân thân từ VNeID (docs/05 mục 5.3)",
          it.get("personal_id") == "999000000001" and it.get("full_name") == "Nguyễn Văn A (giả lập)"
          and it.get("birthdate") == "1985-04-12" and "Tân An" in (it.get("permanent_address") or ""))
    check("không claim phạm vi dữ liệu, mã quyền trong token", not set(FORBIDDEN_SCOPE_CLAIMS) & (set(at) | set(it)))

    code2, v2, note2, _ = citizen_login("vneid-gl-0009")
    st2, tok2 = citizen_token(code2, v2) if code2 else (0, {})
    it2 = jwt_parts(tok2["id_token"])[1] if st2 == 200 else {}
    check("người đại diện tổ chức: id_token mang định danh tổ chức",
          it2.get("org_tax_code") == "999000000010" and it2.get("org_identity_level") == "level_2", note2)
    code3, v3, note3, _ = citizen_login("vneid-gl-0011")
    st3, tok3 = citizen_token(code3, v3) if code3 else (0, {})
    at3 = jwt_parts(tok3["access_token"])[1] if st3 == 200 else {}
    check("công dân VNeID mức 1: token ghi vneid_level = level_1 (service trả AUTH_IDENTITY_LEVEL_INSUFFICIENT)",
          at3.get("vneid_level") == "level_1", note3)

    for scenario in ("http_503", "bad_signature", "wrong_issuer", "access_denied"):
        c, _, n, _ = citizen_login("vneid-gl-0002", scenario)
        check(f"VNeID kịch bản {scenario}: Keycloak không cấp code", c is None, n)

    b = Browser()
    st, _, body = b.request("POST", GW_PUB + "/realms/citizens/protocol/openid-connect/token", {
        "grant_type": "password", "client_id": "citizen-portal",
        "client_secret": ENV["KC_CITIZEN_PORTAL_CLIENT_SECRET"], "username": "vneid-gl-0001", "password": "bat-ky"})
    check("direct grant (mật khẩu) bị từ chối", st in (400, 401) and "access_token" not in body, f"{st} {body[:120]}")
    reg_qs = urllib.parse.urlencode({"client_id": "citizen-portal", "response_type": "code", "scope": "openid",
                                     "redirect_uri": CITIZEN_REDIRECT})
    for path in ("/realms/citizens/protocol/openid-connect/registrations?" + reg_qs,
                 "/realms/citizens/login-actions/registration?client_id=citizen-portal",
                 "/realms/citizens/login-actions/reset-credentials?client_id=citizen-portal"):
        st, final_url, body, _ = Browser().follow("GET", GW_PUB + path, stop_prefix=CITIZEN_WEB_PAGES)
        has_form = any(k in body for k in ('id="kc-register-form"', 'id="kc-reset-password-form"', 'name="password"'))
        check(f"không có trang đăng ký/quên mật khẩu: {path.split('?')[0]}",
              not has_form and not final_url.startswith(CITIZEN_REDIRECT), f"{st} {final_url[:90]}")

    st, _, after = admin.call("GET", "/citizens/users?briefRepresentation=true&max=200")
    created = [u for u in after if u["username"] not in before]
    return {"token": tok["access_token"], "created": created}


# ---------------------------------------------------------------- B. Realm cán bộ
def officer_start(b, username, password):
    verifier, challenge = pkce()
    params = {"client_id": "officer-portal", "redirect_uri": OFFICER_REDIRECT, "response_type": "code",
              "scope": "openid", "state": secrets.token_hex(8), "code_challenge": challenge,
              "code_challenge_method": "S256"}
    st, url, body, _ = b.follow("GET", GW_ADM + "/realms/officers/protocol/openid-connect/auth?" +
                                urllib.parse.urlencode(params), stop_prefix=ADMIN_WEB_PAGES)
    action = form_action(body, "kc-form-login")
    if st != 200 or not action:
        return None, verifier, f"không có trang đăng nhập: {st} {url}"
    st, url, body, _ = b.follow("POST", urllib.parse.urljoin(url, action),
                                {"username": username, "password": password, "credentialId": ""},
                                stop_prefix=ADMIN_WEB_PAGES)
    return (st, url, body), verifier, ""


def officer_token(code, verifier):
    st, _, body = Browser().request("POST", GW_ADM + "/realms/officers/protocol/openid-connect/token", {
        "grant_type": "authorization_code", "code": code, "redirect_uri": OFFICER_REDIRECT,
        "client_id": "officer-portal", "code_verifier": verifier})
    return st, json.loads(body) if body.startswith("{") else body


def submit_otp(b, page, otp):
    st, url, body = page
    action = form_action(body, "kc-otp-login-form")
    fields = {"otp": otp, "selectedCredentialId": input_value(body, "selectedCredentialId") or ""}
    return b.follow("POST", urllib.parse.urljoin(url, action), fields, stop_prefix=ADMIN_WEB_PAGES)


def test_officers(admin):
    print("\n== B. Realm cán bộ (officers)")
    st, _, realm = admin.call("GET", "/officers")
    check("realm officers: tắt đăng ký, quên mật khẩu qua thư; chống dò 5 lần, khoá đến khi mở (AC-035)",
          not realm["registrationAllowed"] and not realm["resetPasswordAllowed"] and realm["bruteForceProtected"]
          and realm["failureFactor"] == 5 and realm["permanentLockout"] and realm.get("maxTemporaryLockouts") == 0)
    # Kiểm "đăng nhập dồn dập" bật thì hai lần sai cách nhau dưới quickLoginCheckMilliSeconds khoá tạm từ lần thứ
    # hai, trước ngưỡng 5 của AC-035 (T2.16). Tần suất theo IP do gateway giới hạn.
    check("realm officers: tắt khoá tạm vì đăng nhập dồn dập (quickLoginCheckMilliSeconds = 0)",
          realm.get("quickLoginCheckMilliSeconds") == 0, str(realm.get("quickLoginCheckMilliSeconds")))
    st, _, execs = admin.call("GET", "/officers/authentication/flows/officers-browser/executions")
    reqs = {e.get("providerId"): e["requirement"] for e in execs if e.get("providerId")}
    check("luồng trình duyệt: mật khẩu REQUIRED và OTP REQUIRED, không CONDITIONAL",
          reqs.get("auth-username-password-form") == "REQUIRED" and reqs.get("auth-otp-form") == "REQUIRED"
          and "CONDITIONAL" not in [e["requirement"] for e in execs], json.dumps(reqs))
    st, _, users = admin.call("GET", "/officers/users?briefRepresentation=true&max=200")
    humans = [u["username"] for u in users if not u["username"].startswith("service-account-")]
    check("không có tài khoản cán bộ cài sẵn (AC-069)", humans == [], str(humans))
    st, _, clients = admin.call("GET", "/officers/clients?clientId=officer-portal")
    client = clients[0] if isinstance(clients, list) and clients else {}
    check("QT-VR5: officer-portal có đúng một Valid Redirect URI <origin cổng quản trị>/admin, không ký tự đại diện",
          client.get("redirectUris") == [OFFICER_REDIRECT], str(client.get("redirectUris")))
    plr = (client.get("attributes") or {}).get("post.logout.redirect.uris")
    check("QT-VR5: officer-portal có đúng một Valid Post Logout Redirect URI, cùng giá trị <origin>/admin",
          plr == OFFICER_REDIRECT, str(plr))
    for bad in (OFFICER_REDIRECT_OLD, ADMIN_WEB + "/*", ADMIN_WEB + "/admin/*", ADMIN_WEB + "/admin/ho-so",
                OFFICER_REDIRECT + "?quay_lai=%2Fadmin", ADMIN_WEB + "/", "http://evil.example/admin"):
        ok, detail = authorize_rejected(GW_ADM, "officers", "officer-portal", bad, ADMIN_WEB_PAGES)
        check(f"QT-VR5: Keycloak từ chối redirect_uri cán bộ khác giá trị đã khai ({bad})", ok, detail)
    check_post_logout(GW_ADM, "officers", "officer-portal", OFFICER_REDIRECT,
                      (OFFICER_REDIRECT_OLD, ADMIN_WEB + "/*", ADMIN_WEB + "/admin/ho-so", ADMIN_WEB + "/",
                       "http://evil.example/admin"))

    username = "t21-kiem-thu-" + secrets.token_hex(4)
    password = "Kt-" + secrets.token_urlsafe(18)
    st, h, _ = admin.call("POST", "/officers/users", {
        "username": username, "enabled": True, "email": username + "@kiem-thu.invalid",
        "firstName": "Kiểm thử", "lastName": "Giả lập",
        "credentials": [{"type": "password", "value": password, "temporary": False}]})
    user_id = h.get("Location", "").rsplit("/", 1)[-1]
    if not check("tạo tài khoản cán bộ kiểm thử qua API quản trị", st == 201, str(st)):
        return None
    try:
        _, _, role = admin.call("GET", "/officers/roles/verification_officer")
        admin.call("POST", f"/officers/users/{user_id}/role-mappings/realm", [role])

        b = Browser()
        page, verifier, note = officer_start(b, username, password)
        st, url, body = page if page else (0, "", "")
        check("đúng mật khẩu, lần đầu: chưa có code, bị buộc đăng ký TOTP",
              page and not url.startswith(ADMIN_WEB_PAGES) and 'name="totpSecret"' in body, note or f"{st} {url[:80]}")
        raw = input_value(body, "totpSecret")
        action = form_action(body, "kc-totp-settings-form")
        st, url, body, _ = b.follow("POST", urllib.parse.urljoin(url, action), {
            "totp": totp(raw), "totpSecret": raw, "userLabel": "kiem-thu", "mode": "manual"}, stop_prefix=ADMIN_WEB_PAGES)
        code = query_of(url).get("code") if url.startswith(OFFICER_REDIRECT) else None
        check("đăng ký TOTP xong mới có code", bool(code), f"{st} {url[:80]}")
        st, tok = officer_token(code, verifier) if code else (0, {})
        check("đổi code lấy token (client công khai + PKCE) qua gateway quản trị", st == 200, str(st))
        at = jwt_parts(tok["access_token"])[1] if st == 200 else {}
        print("    access_token claims:", json.dumps({k: at[k] for k in sorted(at) if k != "jti"}, ensure_ascii=False))
        jwks = json.loads(Browser().request("GET", GW_ADM + "/realms/officers/protocol/openid-connect/certs")[2])
        check("chữ ký hợp lệ theo JWKS realm cán bộ", st == 200 and rs256_valid(tok["access_token"], jwks))
        check("iss là realm cán bộ qua gateway quản trị", at.get("iss") == GW_ADM + "/realms/officers", at.get("iss"))
        aud = at.get("aud") if isinstance(at.get("aud"), list) else [at.get("aud")]
        check("aud chứa gddd-admin-api", "gddd-admin-api" in aud, str(aud))
        check("realm_access.roles chứa verification_officer",
              "verification_officer" in at.get("realm_access", {}).get("roles", []))
        check("acr = 2fa, có sid", at.get("acr") == "2fa" and bool(at.get("sid")))
        check("access_token 30 phút", at.get("exp", 0) - at.get("iat", 0) == 1800)
        check("không claim phạm vi dữ liệu, mã quyền trong token cán bộ", not set(FORBIDDEN_SCOPE_CLAIMS) & set(at))

        # otpPolicyCodeReusable = false. Đo được trên Keycloak 26.4.7: mã của cửa sổ 30 giây liền sau lần
        # dùng cũng bị từ chối, nên chờ qua hai cửa sổ.
        wait_next_totp_window()
        wait_next_totp_window()
        b2 = Browser()
        page, verifier2, note = officer_start(b2, username, password)
        st, url, body = page
        check("lần sau: đúng mật khẩu vẫn chưa có code, phải nhập TOTP",
              not url.startswith(ADMIN_WEB_PAGES) and 'name="otp"' in body, f"{st} {url[:80]}")
        st, url, _, _ = submit_otp(b2, page, totp(raw))
        check("nhập đúng TOTP thì có code", url.startswith(OFFICER_REDIRECT) and "code=" in url, f"{st} {url[:80]}")

        b3 = Browser()
        page, _, _ = officer_start(b3, username, password)
        # Gửi liền nhau, không chờ: quickLoginCheckMilliSeconds = 0 nên tốc độ gửi không làm khoá sớm (T2.16).
        # Khoá vĩnh viễn (permanentLockout) có failedLoginNotBefore = Long.MAX_VALUE; khoá tạm có mốc hữu hạn.
        locked_after, trail = None, []
        for i in range(1, 6):
            st, url, body, _ = submit_otp(b3, page, "000000" if totp(raw) != "000000" else "111111")
            page = (st, url, body)
            _, _, bf = admin.call("GET", f"/officers/attack-detection/brute-force/users/{user_id}")
            permanent = bool(bf.get("disabled")) and bf.get("failedLoginNotBefore", 0) >= PERMANENT_LOCK_NOT_BEFORE
            trail.append(f"{i}:{st}/{bf.get('numFailures')}/{'khoá' if permanent else 'tạm' if bf.get('disabled') else 'mở'}")
            if bf.get("disabled") and locked_after is None:
                locked_after = i if permanent else -i
        check("5 lần sai TOTP thì tài khoản bị khoá, lần sai TOTP được đếm (AC-035)", locked_after == 5,
              f"khoá sau lần sai thứ {locked_after} (số âm: khoá tạm); lần:HTTP/numFailures/trạng thái {' '.join(trail)}")
        b4 = Browser()
        page, _, _ = officer_start(b4, username, password)
        st, url, body = page
        if 'name="otp"' in body:
            st, url, body, _ = submit_otp(b4, page, totp(raw))
        check("đã khoá: đúng mật khẩu + đúng TOTP vẫn không có code", not url.startswith(OFFICER_REDIRECT),
              f"{st} {url[:80]}")

        st, _, body = Browser().request("POST", GW_ADM + "/realms/officers/protocol/openid-connect/token", {
            "grant_type": "password", "client_id": "officer-portal", "username": username, "password": password})
        check("direct grant (mật khẩu) bị từ chối ở realm cán bộ", st in (400, 401) and "access_token" not in body,
              f"{st} {body[:120]}")
        return {"token": tok.get("access_token")}
    finally:
        st, _, _ = admin.call("DELETE", f"/officers/users/{user_id}")
        print(f"    dọn: xoá tài khoản kiểm thử {username}: {st}")


# ---------------------------------------------------------------- D. Gateway
def test_gateway(citizen_tok, officer_tok):
    print("\n== D. Gateway kiểm token theo realm (docs/06 mục 5.2)")

    def get(base, path, token=None):
        headers = {"Authorization": "Bearer " + token} if token else {}
        st, _, body = Browser().request("GET", base + path, headers=headers)
        return st, body

    # Gateway từ chối token luôn trả 401 AUTH_REQUIRED (infra/gateway, plugin gddd-edge). Token đã qua gateway thì
    # phản hồi do service quyết: 503 khi service chưa chạy (make up), hoặc mã của service khi chạy hồ sơ v2 — ví
    # dụ identity-service trả 401 AUTH_TOKEN_INVALID cho cán bộ chưa có bản ghi identity.officer (T2.16).
    def gateway_rejected(st, body):
        return st == 401 and "AUTH_REQUIRED" in body

    st, body = get(GW_PUB, "/api/v1/me")
    check("cụm công khai, không token: 401 AUTH_REQUIRED", gateway_rejected(st, body), str(st))
    if citizen_tok:
        st, body = get(GW_PUB, "/api/v1/me", citizen_tok)
        check("cụm công khai, token công dân: qua kiểm token của gateway",
              not gateway_rejected(st, body), f"{st} {body[:100]}")
    if officer_tok:
        st, body = get(GW_PUB, "/api/v1/me", officer_tok)
        check("cụm công khai, token cán bộ: gateway trả 401 AUTH_REQUIRED", gateway_rejected(st, body), str(st))
        st, body = get(GW_ADM, "/api/v1/admin/me", officer_tok)
        check("cụm quản trị, token cán bộ: qua kiểm token của gateway",
              not gateway_rejected(st, body), f"{st} {body[:100]}")
    if citizen_tok:
        st, body = get(GW_ADM, "/api/v1/admin/me", citizen_tok)
        check("cụm quản trị, token công dân: gateway trả 401 AUTH_REQUIRED", gateway_rejected(st, body), str(st))
    st, _ = get(GW_PUB, "/realms/officers/.well-known/openid-configuration")
    check("realm cán bộ không phục vụ qua cụm công khai", st == 404, str(st))


def test_citizen_sessions_client(admin, created):
    """Client đọc phiên công dân của identity-service (T2.15): chỉ view-users ở realm citizens."""
    print("\n== A2. Client đọc phiên công dân (identity-service-citizen-sessions)")
    b = Browser()
    st, _, body = b.request("POST", KC_DIRECT + "/realms/citizens/protocol/openid-connect/token", {
        "grant_type": "client_credentials", "client_id": "identity-service-citizen-sessions",
        "client_secret": ENV["KC_IDENTITY_SERVICE_CITIZEN_SESSIONS_CLIENT_SECRET"]})
    if not check("client credentials của client đọc phiên cấp token", st == 200, str(st)):
        return
    tok = json.loads(body)
    _, _, clients = admin.call("GET", "/citizens/clients?clientId=identity-service-citizen-sessions")
    _, _, svc = admin.call("GET", f"/citizens/clients/{clients[0]['id']}/service-account-user")
    _, _, mappings = admin.call("GET", f"/citizens/users/{svc['id']}/role-mappings")
    roles = [r["name"] for r in mappings.get("clientMappings", {}).get("realm-management", {}).get("mappings", [])]
    check("tài khoản dịch vụ chỉ được gán view-users của realm-management, không vai trò realm",
          roles == ["view-users"] and not mappings.get("realmMappings", [])
          or roles == ["view-users"] and {r["name"] for r in mappings.get("realmMappings", [])} <= {"default-roles-citizens"},
          f"{roles} {[r['name'] for r in mappings.get('realmMappings', [])]}")
    check("không cấp refresh_token cho client credentials", "refresh_token" not in tok)
    headers = {"Authorization": "Bearer " + tok["access_token"]}
    # Công dân đã đăng nhập ở mục A (vneid-gl-0001); tài khoản có thể còn từ lần chạy trước nên tìm theo liên kết IdP.
    _, _, linked = admin.call("GET", "/citizens/users?idpAlias=vneid&idpUserId=vneid-gl-0001&briefRepresentation=true")
    user_id = (linked if isinstance(linked, list) and linked else created or [{}])[0].get("id")
    if user_id:
        st, _, body = b.request("GET", f"{KC_DIRECT}/admin/realms/citizens/users/{user_id}/sessions", None, headers)
        check("đọc được phiên của công dân (GET users/{id}/sessions)",
              st == 200 and isinstance(json.loads(body), list) and len(json.loads(body)) >= 1, f"{st} {body[:80]}")
        st, _, _ = b.request("POST", f"{KC_DIRECT}/admin/realms/citizens/users/{user_id}/logout", b"", headers)
        check("không đăng xuất được công dân (POST users/{id}/logout)", st == 403, str(st))
        st, _, _ = b.request("PUT", f"{KC_DIRECT}/admin/realms/citizens/users/{user_id}",
                             json.dumps({"enabled": False}).encode(), dict(headers, **{"Content-Type": "application/json"}))
        check("không sửa được tài khoản công dân", st == 403, str(st))
    else:
        check("có công dân do lần chạy này tạo để đọc phiên", False, "đăng nhập VNeID ở mục A không thành công")
    st, _, _ = b.request("GET", KC_DIRECT + "/admin/realms/citizens/clients", None, headers)
    check("không xem được danh sách client realm citizens", st == 403, str(st))
    st, _, _ = b.request("GET", KC_DIRECT + "/admin/realms/officers/users?max=1", None, headers)
    check("không đọc được realm cán bộ", st in (401, 403), str(st))


def main():
    print(f"gateway công khai {GW_PUB}, gateway quản trị {GW_ADM}, VNeID giả lập {VNEID}, Keycloak {KC_DIRECT}")
    admin = Admin()
    cit = test_citizens(admin)
    test_citizen_sessions_client(admin, (cit or {}).get("created", []))
    off = test_officers(admin)
    test_gateway(cit and cit["token"], off and off["token"])
    for u in (cit or {}).get("created", []):
        admin.call("DELETE", f"/citizens/users/{u['id']}")
    if cit and cit.get("created"):
        print(f"\n    dọn: xoá {len(cit['created'])} tài khoản công dân do lần chạy này tạo trong Keycloak")
    passed = sum(RESULTS)
    print(f"\nKết quả: {passed}/{len(RESULTS)} đạt")
    return 0 if passed == len(RESULTS) else 1


if __name__ == "__main__":
    sys.exit(main())
