#!/usr/bin/env python3
"""Kiểm khói hạ tầng hồ sơ "v2" đang chạy (task T2.12). Chỉ thư viện chuẩn Python.

Chạy sau `make up-v2`: `make smoke-v2` (biến COMPOSE là lệnh docker compose của dự án, Makefile đặt sẵn).

Nội dung:
  1. Mọi dịch vụ chạy lâu của hồ sơ v2 ở trạng thái healthy (healthcheck gọi /healthz của từng service).
  2. /readyz của service có điểm này (kết nối được CSDL bằng tài khoản svc_* của chính nó).
  3. Token cán bộ thật từ Keycloak dev: tạo tài khoản tạm trong realm officers, đăng nhập qua gateway quản
     trị bằng mật khẩu + đăng ký TOTP (luồng trình duyệt, không cấp token bằng mật khẩu), đổi code + PKCE.
     Thêm bản ghi identity.officer (DỮ LIỆU GIẢ LẬP, external_id = sub) để identity-service nhận ra cán bộ.
  4. Gọi /api/v1/admin/me qua gateway quản trị: không token thì 401 ở gateway, có token thì 200 từ
     identity-service. Gán vai trò system_admin rồi gọi /api/v1/admin/cases: phải 403 (AC-010).
  4c. /api/v1/admin/sync-errors tới integration-gateway: cán bộ chưa có parcel.sync.resolve bị 403.
  5. Tra mã xác minh công khai qua gateway công khai (/api/v1/verification-codes/{mã}): sai dạng, không có. Mã thật
     tra ở mục 6c.
  6. Công dân đăng nhập qua identity-service (giả lập VNeID, task T2.16): GET /api/v1/auth/vneid/authorize-url,
     đi luồng trình duyệt qua realm citizens sang giả lập VNeID, POST /api/v1/auth/vneid/callback lấy token,
     rồi GET /api/v1/me/sessions: có đúng phiên của token (sid, is_current), không lộ token hay IP dạng rõ.
  6b. Hồ sơ trên dev seed nguyên bản qua gateway công khai (task T2.18, V2 G6, L2, L3; T2.21 G-SEED): national_id_hash
     của chủ sử dụng giả lập (dev seed) trùng băm của công dân vừa đăng nhập; GET /me/parcels và land-parcel-service
     tự gắn parcel_owner.citizen_id theo docs/04 QT-P1a (không sửa CSDL bằng SQL), thấy GL-000002 và GL-000003;
     GET /document-types không token, POST /cases (mã CT-GL-901-xxx), PATCH giá khai (giá tham chiếu từ kỳ bảng giá
     giả lập), POST /cases/{id}/documents dạng multipart qua gateway phải 201 từ document-service, rồi huỷ hồ sơ.
  7. IP người gọi Keycloak ghi nhận (task T2.17): gửi X-Forwarded-For, X-Real-IP, Forwarded giả (203.0.113.77) qua
     hai gateway. Phiên công dân và sự kiện đăng nhập sai của cán bộ (AC-035) phải ghi IP máy chủ gọi vào (cầu nối
     mạng mặc định của dự án Compose), không ghi IP giả, không ghi IP container gateway. Gọi thẳng cổng Keycloak
     kèm header giả: Keycloak bỏ header (nguồn không tin cậy).
  6d. Dev seed (T2.20, V2 lần 2 L4): ba dòng document.signer_certificate_binding của cán bộ giả lập trùng số sê-ri,
     tổ chức cấp, chủ thể, hiệu lực của tài khoản ký officer-gl-01..04 ở ca-mock (GET /ca/v1/signers/{ref}).
  6c. Luồng có ký thật (T2.20, T2.21 L1): thửa GL-000003, công dân tạo hồ sơ, PATCH giá khai cùng bên nhận chuyển
     nhượng (transferee, docs/04 PATCH /cases/{id}: transfer phải đủ transferor, transferee), tải đủ giấy tờ bắt buộc, POST /signing-requests
     (ca-mock tự xác nhận) rồi submit; cán bộ dev seed GL 01 (gắn tạm với một tài khoản Keycloak tạm) tiếp nhận, nhận
     xử lý, POST /admin/signing-requests rồi approve; chờ mã xác minh của quyết định và tra qua gateway công khai (G13).
     document-service chưa có đường ký thì mục ký báo CHƯA CÓ và tự chuyển ĐẠT khi có. Hồ sơ công bố không thu hồi
     được: một stack chỉ chạy trọn luồng một lần; lần sau báo CHƯA CÓ cho luồng và vẫn tra mã thật của hồ sơ đó.
  6 (T2.22, docs/04 QT-VR1, QT-VR2): authorize-url với redirect_uri = <origin>/dang-nhap/xu-ly 200; giá trị cũ
     <origin>/auth/callback 400 VALIDATION_FAILED, details redirect_uri not_allowed.
  6c (T2.22, docs/04 QT-AC10a, báo cáo V2 lần 3 L10): khi hồ sơ ở verifying, cán bộ từ chối bằng mẫu supplement_expired
     (chữ ký giữ chỗ, không ký thật để hành vi cũ không từ chối nhầm hồ sơ) phải 422 CASE_REJECT_REASON_REQUIRED, issue
     inactive; CSDL đã ngừng dùng mẫu đó (transaction V007).
  6e (T2.22, docs/04 QT-SIG6 nhánh công dân, G-SEC1): trên một hồ sơ nháp ở GL-000004 (thửa riêng của dev seed),
     chữ ký lấy thẳng ở ca-mock trên đúng mã băm JCS của đối tượng nộp: (a) chứng thư cán bộ officer-gl-01 (có dòng gắn active) → 403
     AUTH_SIGNATURE_INVALID, signer_mismatch; (b) chứng thư công dân không số định danh (kịch bản ca-mock
     citizen_no_national_id) → 403 AUTH_SIGNATURE_INVALID, signer_identity_unverifiable. Hồ sơ huỷ ở bước dọn.
  Các ca của transaction-service, document-service chưa sửa (hành vi cũ) báo CHƯA CÓ kèm kết quả thật, tự chuyển ĐẠT
  khi service có hành vi mới.
Cuối cùng xoá tài khoản Keycloak và bản ghi officer tạm; trả external_id giữ chỗ cho cán bộ dev seed.

Kết quả: ĐẠT / LỖI / CHƯA CÓ (service chưa có mã nguồn, không tính là đạt). Thoát 1 nếu có LỖI.
"""

import base64
import hashlib
import importlib.util
import json
import os
import re
import secrets
import shlex
import subprocess
import sys
import time
import urllib.parse
import uuid

sys.dont_write_bytecode = True  # không để __pycache__ trong infra/keycloak/tests khi nạp mô-đun kiểm realm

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
HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.abspath(os.path.join(HERE, "..", "..", ".."))

_spec = importlib.util.spec_from_file_location("kc", os.path.join(ROOT, "infra", "keycloak", "tests", "kiem-thu-realm.py"))
kc = importlib.util.module_from_spec(_spec)
_spec.loader.exec_module(kc)

# Chờ tối đa khi gateway trả 429 (cửa sổ cố định 1 phút của limit-count, docs/04 mục 1.7).
MAX_RETRY_AFTER = 61


class RateLimitAwareBrowser(kc.Browser):
    """Chạy smoke-v2 nhiều lần liền nhau (V2 lần 4 L12: 3 lần trên một stack) vượt mức 10 yêu cầu mỗi phút mỗi IP của
    /api/v1/auth/vneid/* (GATEWAY_RL_VNEID_PER_MIN): gặp 429 của gateway thì chờ đúng Retry-After rồi gửi lại một lần.
    Giới hạn tần suất là hành vi đúng của sản phẩm, không phải lỗi; lần gửi lại vẫn 429 thì trả 429 cho phép kiểm."""

    def request(self, method, url, data=None, headers=None):
        st, hd, body = super().request(method, url, data, headers)
        if st != 429:
            return st, hd, body
        wait = min(int(hd.get("Retry-After") or MAX_RETRY_AFTER), MAX_RETRY_AFTER)
        print(f"    429 ở {method} {urllib.parse.urlsplit(url).path}: chờ {wait} giây theo Retry-After rồi gửi lại",
              flush=True)
        time.sleep(wait + 1)
        return super().request(method, url, data, headers)



COMPOSE = shlex.split(os.environ.get("COMPOSE") or
                      "docker compose -p landexchange-dev -f infra/compose/docker-compose.yml --profile v2")
INFRA = ["postgres", "redis", "elasticsearch", "kafka", "rabbitmq", "minio", "clickhouse", "keycloak",
         "vneid-mock", "ilis-mock", "pg-tileserv", "gateway-public", "gateway-admin"]
MOCKS = ["ca-mock", "tsa-mock", "treasury-mock", "sms-mock", "zalo-mock", "mailpit"]
# Cổng web (T2.23): hai đơn vị triển khai citizen-web, admin-web sau gateway (make web-smoke kiểm sâu hơn).
WEB = ["citizen-web", "admin-web"]
SERVICES = ["identity-service", "land-parcel-service", "transaction-service", "pricing-service", "document-service",
            "blockchain-service", "notification-service", "integration-gateway", "reporting-service"]
# Ảnh .NET có bash: gọi /readyz bằng /dev/tcp. Ảnh Go distroless không có shell: kiểm qua healthcheck.
# reporting-service (T4.1): /readyz kiểm PostgreSQL, ClickHouse và bucket tệp kết xuất.
READYZ = ["identity-service", "land-parcel-service", "transaction-service", "pricing-service", "document-service",
          "reporting-service"]
MISSING = []

RESULTS = {"ĐẠT": 0, "LỖI": 0, "CHƯA CÓ": 0}
# Tài khoản Keycloak tạm trong realm officers do lượt chạy này tạo (V2 lần 4 L12): xoá ở bước dọn của main() dù
# bước nào lỗi hay ném ngoại lệ; xoá xong thì bỏ khỏi tập.
CREATED_OFFICER_USERS = set()


def mark(state, name, detail=""):
    RESULTS[state] += 1
    print(f"[{state}] {name}" + (f" — {detail}" if detail else ""), flush=True)


def check(name, ok, detail=""):
    mark("ĐẠT" if ok else "LỖI", name, detail)
    return ok


def compose(*args, stdin=None):
    return subprocess.run(COMPOSE + list(args), cwd=ROOT, input=stdin, stdout=subprocess.PIPE, stderr=subprocess.PIPE, universal_newlines=True, encoding="utf-8", errors="replace", timeout=120)


def psql(sql):
    r = compose("exec", "-T", "postgres", "sh", "-c",
                'psql -X -q -t -A -v ON_ERROR_STOP=1 -U "$POSTGRES_USER" -d "$POSTGRES_DB"', stdin=sql)
    if r.returncode != 0:
        raise RuntimeError(r.stderr.strip())
    return r.stdout.strip()


def health():
    print("== 1. Trạng thái healthcheck")
    r = compose("ps", "-a", "--format", "json")
    rows = [json.loads(line) for line in r.stdout.splitlines() if line.strip()]
    if rows and isinstance(rows[0], list):
        rows = rows[0]
    state = {row["Service"]: (row.get("Health") or row.get("State")) for row in rows}
    for svc in INFRA + MOCKS + SERVICES + WEB:
        check(f"{svc} healthy", state.get(svc) == "healthy", state.get(svc, "không có container"))
    for svc in MISSING:
        mark("CHƯA CÓ", f"{svc}", "chưa có mã nguồn, chưa có trong Compose")
    r = compose("ps", "-a", "--format", "json", "trust-init")
    rows = [json.loads(line) for line in r.stdout.splitlines() if line.strip()]
    ok = any(row.get("State") == "exited" and "Exited (0)" in row.get("Status", "") for row in rows)
    check("trust-init thoát 0 (gốc CA, gốc TSA, chứng thư ký TSA)", ok, rows[0].get("Status") if rows else "chưa chạy")


def readyz():
    print("\n== 2. /readyz (kết nối CSDL bằng tài khoản svc_*)")
    script = ("exec 3<>/dev/tcp/127.0.0.1/8080 && printf 'GET /readyz HTTP/1.1\\r\\nHost: localhost\\r\\n"
              "Connection: close\\r\\n\\r\\n' >&3 && head -c 400 <&3")
    for svc in READYZ:
        r = compose("exec", "-T", svc, "bash", "-c", script)
        first = r.stdout.splitlines()[0] if r.stdout else r.stderr.strip()[:200]
        check(f"{svc} /readyz 200", " 200 " in first, first)


def officer_token(admin, heading="== 3. Token cán bộ từ Keycloak dev (qua gateway quản trị)", prefix="smoke-v2-"):
    """Tài khoản cán bộ tạm, đăng nhập mật khẩu + đăng ký TOTP qua gateway quản trị. Trả (token, user_id, username)."""
    print("\n" + heading)
    username = prefix + secrets.token_hex(4)
    password = "Sk-" + secrets.token_urlsafe(18)
    st, h, _ = admin.call("POST", "/officers/users", {
        "username": username, "enabled": True, "email": username + "@kiem-thu.invalid",
        "firstName": "Kiểm khói", "lastName": "Giả lập",
        "credentials": [{"type": "password", "value": password, "temporary": False}]})
    user_id = h.get("Location", "").rsplit("/", 1)[-1] if st == 201 else None
    if user_id:
        CREATED_OFFICER_USERS.add(user_id)
    if not check("tạo tài khoản cán bộ tạm trong realm officers", st == 201, str(st)):
        return None, None, username
    _, _, role = admin.call("GET", "/officers/roles/verification_officer")
    admin.call("POST", f"/officers/users/{user_id}/role-mappings/realm", [role])

    b = kc.Browser()
    page, verifier, note = kc.officer_start(b, username, password)
    if not check("trang đăng nhập realm cán bộ qua gateway quản trị", page is not None, note):
        return None, user_id, username
    st, url, body = page
    raw = kc.input_value(body, "totpSecret")
    action = kc.form_action(body, "kc-totp-settings-form")
    if not check("tài khoản mới bị buộc đăng ký TOTP", bool(raw and action), f"{st} {url[:80]}"):
        return None, user_id, username
    st, url, _, _ = b.follow("POST", urllib.parse.urljoin(url, action), {
        "totp": kc.totp(raw), "totpSecret": raw, "userLabel": "smoke-v2", "mode": "manual"}, stop_prefix=kc.ADMIN_WEB_PAGES)
    code = kc.query_of(url).get("code") if url.startswith(kc.OFFICER_REDIRECT) else None
    if not check("đăng ký TOTP xong có code", bool(code), f"{st} {url[:80]}"):
        return None, user_id, username
    st, tok = kc.officer_token(code, verifier)
    check("đổi code + PKCE lấy access_token", st == 200, str(st))
    return (tok["access_token"] if st == 200 else None), user_id, username


def delete_officer_user(admin, user_id):
    """Xoá tài khoản tạm (204; 404 là đã xoá). Lỗi mạng không làm hỏng các bước dọn còn lại."""
    try:
        st, _, body = admin.call("DELETE", f"/officers/users/{user_id}")
    except (OSError, RuntimeError) as e:
        print(f"    cảnh báo: không xoá được tài khoản Keycloak tạm {user_id}: {e}")
        return
    if st in (204, 404):
        CREATED_OFFICER_USERS.discard(user_id)
    else:
        print(f"    cảnh báo: xoá tài khoản Keycloak tạm {user_id} trả {st} {str(body)[:200]}")


def seed_officer(sub, username):
    # DỮ LIỆU GIẢ LẬP của lần kiểm khói, xoá ở cuối.
    sql = ("INSERT INTO identity.officer (username, full_name, email, unit_name, external_id) VALUES ("
           f"'{username}', 'Cán bộ kiểm khói (giả lập)', '{username}@kiem-thu.invalid', "
           f"'Đơn vị giả lập', '{sub}') RETURNING id;")
    return psql(sql)


def gateway_admin(token):
    print("\n== 4. Tuyến /admin qua gateway quản trị")
    st, _, body = kc.Browser().request("GET", kc.GW_ADM + "/api/v1/admin/me")
    check("không token: 401 ở gateway", st == 401, str(st))
    if not token:
        mark("LỖI", "có token: không thử được vì không lấy được token")
        return
    st, _, body = kc.Browser().request("GET", kc.GW_ADM + "/api/v1/admin/me", headers={"Authorization": "Bearer " + token})
    check("token cán bộ: GET /api/v1/admin/me 200 từ identity-service", st == 200, f"{st} {body[:300]}")


def system_admin_cannot_read_cases(token, officer_id):
    """AC-010, ràng buộc 9: cán bộ chỉ có vai trò system_admin không đọc được hồ sơ nghiệp vụ."""
    print("\n== 4b. system_admin không đọc được hồ sơ (AC-010)")
    if not token or not officer_id:
        mark("LỖI", "không thử được vì thiếu token hoặc officer giả lập")
        return
    psql(f"INSERT INTO identity.officer_role (officer_id, role_code) VALUES ('{officer_id}', 'system_admin');")
    st, _, body = kc.Browser().request("GET", kc.GW_ADM + "/api/v1/admin/cases",
                                       headers={"Authorization": "Bearer " + token})
    check("system_admin: GET /api/v1/admin/cases bị từ chối 403 ở transaction-service", st == 403, f"{st} {body[:300]}")


def sync_errors(token):
    """Hàng đợi lỗi đồng bộ (QD-V1-01) qua gateway quản trị: tới được integration-gateway, cán bộ chưa có quyền
    parcel.sync.resolve bị 403. Luồng có quyền và lọc theo phường xã cần dữ liệu vai trò, phạm vi: V2 kiểm."""
    print("\n== 4c. Hàng đợi lỗi đồng bộ qua gateway quản trị")
    if not token:
        mark("LỖI", "không thử được vì thiếu token")
        return
    st, _, body = kc.Browser().request("GET", kc.GW_ADM + "/api/v1/admin/sync-errors",
                                       headers={"Authorization": "Bearer " + token})
    check("GET /api/v1/admin/sync-errors không có parcel.sync.resolve: 403 từ integration-gateway", st == 403, f"{st} {body[:200]}")


def verification_code():
    print("\n== 5. Tra mã xác minh công khai (gateway-public → blockchain-service)")
    st, _, body = kc.Browser().request("GET", kc.GW_PUB + "/api/v1/verification-codes/sai")
    check("mã sai định dạng: 400", st == 400, f"{st} {body[:200]}")
    st, _, body = kc.Browser().request("GET", kc.GW_PUB + "/api/v1/verification-codes/SMOKE0000000000000000000")
    # docs/04 (tra mã xác minh): mã không có trả 200, is_valid = false, mọi trường khác null; không lộ có hay không.
    try:
        data = json.loads(body).get("data", {})
    except ValueError:
        data = {}
    check("mã đúng định dạng, không có: 200, is_valid = false", st == 200 and data.get("is_valid") is False
          and data.get("anchored_at") is None, f"{st} {body[:200]}")
    # Tra một mã thật: ở mục 6c sau khi duyệt hồ sơ có ký (G13, báo cáo V2 lần 2).


def citizen_sessions():
    """Đăng nhập công dân đầu-cuối qua identity-service rồi đọc /me/sessions (T2.16). Công dân giả lập vneid-gl-0001
    của infra/mocks/vneid; bản ghi citizen và phiên Keycloak để lại (cùng tài khoản make keycloak-test dùng)."""
    print("\n== 6. Công dân: đăng nhập VNeID qua identity-service, GET /api/v1/me/sessions")
    b = kc.Browser()
    st, _, body = b.request("GET", kc.GW_PUB + "/api/v1/auth/vneid/authorize-url?" +
                            urllib.parse.urlencode({"redirect_uri": kc.CITIZEN_REDIRECT}))
    data = _data(body)
    if not check(f"GET /api/v1/auth/vneid/authorize-url (redirect_uri {kc.CITIZEN_REDIRECT}) 200, có authorize_url và state",
                 st == 200
                 and isinstance(data, dict) and data.get("authorize_url") and data.get("state"), f"{st} {body[:200]}"):
        return
    old_redirect_rejected()
    st, url, body, _ = b.follow("GET", data["authorize_url"], stop_prefix=kc.CITIZEN_WEB_PAGES)
    req_id = kc.input_value(body, "request_id")
    if not check("authorize_url (kc_idp_hint) chuyển thẳng tới giả lập VNeID", url.startswith(kc.VNEID + "/authorize")
                 and bool(req_id), f"{st} {url[:100]}"):
        return
    st, url, body, _ = b.follow("POST", kc.VNEID + "/authorize/decision", {
        "request_id": req_id, "sub": "vneid-gl-0001", "decision": "approve", "scenario": "normal"}, stop_prefix=kc.CITIZEN_WEB_PAGES)
    q = kc.query_of(url) if url.startswith(kc.CITIZEN_REDIRECT) else {}
    if not check("VNeID giả lập đồng ý: Keycloak trả code về redirect_uri, state khớp",
                 bool(q.get("code")) and q.get("state") == data["state"], f"{st} {url[:100]}"):
        return
    st, _, body = kc.Browser().request("POST", kc.GW_PUB + "/api/v1/auth/vneid/callback",
                                       json.dumps({"code": q["code"], "state": q["state"]}).encode(),
                                       {"Content-Type": "application/json"})
    tokens = _data(body)
    token = tokens.get("access_token") if isinstance(tokens, dict) else None
    if not check("POST /api/v1/auth/vneid/callback 200, có access_token", st == 200 and bool(token), f"{st} {body[:200]}"):
        return None
    sid = kc.jwt_parts(token)[1].get("sid")
    st, _, body = kc.Browser().request("GET", kc.GW_PUB + "/api/v1/me/sessions")
    check("GET /api/v1/me/sessions không token: 401 ở gateway", st == 401, str(st))
    st, _, body = kc.Browser().request("GET", kc.GW_PUB + "/api/v1/me/sessions",
                                       headers={"Authorization": "Bearer " + token})
    items = _data(body)
    items = items if isinstance(items, list) else []
    current = [s for s in items if s.get("sid") == sid]
    check("GET /api/v1/me/sessions 200, có phiên của token với is_current = true",
          st == 200 and len(current) == 1 and current[0].get("is_current") is True, f"{st} {body[:300]}")
    # contracts/openapi (CitizenSession): không có trường token, chỉ IP đã che (client_ip_masked).
    keys = {k for s in items for k in s}
    leaked = sorted(k for k in keys if "token" in k or ("ip" in k.split("_") and k != "client_ip_masked"))
    check("phiên không mang token hay địa chỉ IP dạng rõ (chỉ client_ip_masked)", st == 200 and not leaked,
          f"trường: {sorted(keys)}")
    return token


def _error(body):
    """(code, details) của ErrorEnvelope; thân không phải lỗi JSON thì ("", [])."""
    try:
        err = json.loads(body).get("error") or {}
    except (ValueError, AttributeError):
        return "", []
    return err.get("code") or "", err.get("details") or []


def old_redirect_uri_rejected_detail(st, body):
    code, details = _error(body)
    issues = {(d.get("field"), d.get("issue")) for d in details if isinstance(d, dict)}
    return st == 400 and code == "VALIDATION_FAILED" and ("redirect_uri", "not_allowed") in issues


def old_redirect_rejected():
    """QT-VR1, QT-VR2 (T2.22): chỉ <origin>/dang-nhap/xu-ly được nhận; giá trị cũ /auth/callback, có chuỗi truy vấn: 400."""
    for bad in (kc.CITIZEN_REDIRECT_OLD, kc.CITIZEN_REDIRECT + "?quay_lai=%2Ftong-quan"):
        st, _, body = kc.Browser().request("GET", kc.GW_PUB + "/api/v1/auth/vneid/authorize-url?" +
                                           urllib.parse.urlencode({"redirect_uri": bad}))
        check(f"QT-VR2: authorize-url với redirect_uri {bad[len(kc.WEB):]}: 400 VALIDATION_FAILED, redirect_uri not_allowed",
              old_redirect_uri_rejected_detail(st, body), f"{st} {body[:200]}")


# Dev seed (infra/compose/gia-lap/du-lieu-gia-lap.sql): thửa GL-000002 tờ 901 của Phường Giả Lập Một (mã viết tắt GL),
# chủ sử dụng giả lập trùng công dân vneid-gl-0001 (national_id_hash giả lập cùng công thức identity-service, T2.21).
SEED_PARCEL = "GL-000002"
SEED_OWNER_ID = "00000000-0000-4000-8000-0000000e0002"
# PDF tối giản một trang, nội dung giả lập.
SAMPLE_PDF = (b"%PDF-1.4\n1 0 obj<</Type/Catalog/Pages 2 0 R>>endobj\n2 0 obj<</Type/Pages/Kids[3 0 R]/Count 1>>endobj\n"
              b"3 0 obj<</Type/Page/Parent 2 0 R/MediaBox[0 0 200 200]>>endobj\ntrailer<</Root 1 0 R>>\n%%EOF\n")


def _multipart(fields, filename, content):
    boundary = "----smoke-v2-" + secrets.token_hex(8)
    parts = [f"--{boundary}\r\nContent-Disposition: form-data; name=\"{k}\"\r\n\r\n{v}\r\n".encode()
             for k, v in fields.items()]
    parts.append(f"--{boundary}\r\nContent-Disposition: form-data; name=\"file\"; filename=\"{filename}\"\r\n"
                 "Content-Type: application/pdf\r\n\r\n".encode() + content + b"\r\n")
    parts.append(f"--{boundary}--\r\n".encode())
    return b"".join(parts), "multipart/form-data; boundary=" + boundary


def _json(method, url, token=None, body=None, headers=None):
    h = dict(headers or {})
    if token:
        h["Authorization"] = "Bearer " + token
    data = None
    if body is not None:
        data = json.dumps(body).encode()
        h["Content-Type"] = "application/json"
    st, hd, text = kc.Browser().request(method, url, data, h)
    try:
        return st, hd, json.loads(text)
    except ValueError:
        return st, hd, text


def owners_linked_by_qt_p1a(token):
    """G-SEED, QT-P1a: chỉ đọc CSDL. Băm của chủ sử dụng giả lập khớp công dân; /me/parcels tự gắn citizen_id."""
    citizen = psql("SELECT id || '|' || encode(national_id_hash, 'hex') FROM identity.citizen "
                   "WHERE vneid_subject_id = 'vneid-gl-0001';")
    citizen_id, _, citizen_hash = citizen.partition("|")
    owners = psql("SELECT string_agg(encode(national_id_hash, 'hex'), ',' ORDER BY id) FROM land_parcel.parcel_owner "
                  f"WHERE id IN ('{SEED_OWNER_ID}', '{SIGNED_OWNER_ID}');")
    hashes = set((owners or "").split(","))
    check("dev seed: national_id_hash của hai chủ sử dụng giả lập trùng băm của công dân vneid-gl-0001 (G-SEED)",
          bool(citizen_hash) and hashes == {citizen_hash}, "trùng" if hashes == {citizen_hash} else "khác hoặc rỗng")
    st, _, js = _json("GET", kc.GW_PUB + "/api/v1/me/parcels", token)
    codes = [p.get("parcel_code") for p in (js.get("data") or [])] if isinstance(js, dict) else []
    check(f"GET /api/v1/me/parcels 200, có thửa {SEED_PARCEL}, {SIGNED_PARCEL} của dev seed (không gắn bằng SQL)",
          st == 200 and SEED_PARCEL in codes and SIGNED_PARCEL in codes, f"{st} {codes}")
    linked = psql("SELECT string_agg(coalesce(citizen_id::text, 'rỗng'), ',' ORDER BY id) FROM land_parcel.parcel_owner "
                  f"WHERE id IN ('{SEED_OWNER_ID}', '{SIGNED_OWNER_ID}');")
    check("QT-P1a: land-parcel-service tự gắn parcel_owner.citizen_id = identity.citizen.id cho hai dòng",
          bool(citizen_id) and linked == f"{citizen_id},{citizen_id}", linked)


def case_and_upload(token):
    print("\n== 6b. Hồ sơ trên dev seed qua gateway công khai: tạo hồ sơ, tải giấy tờ (multipart)")
    if not token:
        mark("LỖI", "không thử được vì thiếu token công dân")
        return
    owners_linked_by_qt_p1a(token)
    st, _, js = _json("GET", kc.GW_PUB + "/api/v1/document-types?case_type=transfer")
    types = (js.get("data") or []) if isinstance(js, dict) else []
    check("GET /api/v1/document-types không token: 200 từ document-service", st == 200 and len(types) > 0,
          f"{st} {len(types)} loại")
    st, hd, js = _json("POST", kc.GW_PUB + "/api/v1/cases", token, {"parcel_code": SEED_PARCEL, "case_type": "transfer"},
                       {"Idempotency-Key": str(uuid.uuid4())})
    case = js.get("data") if isinstance(js, dict) else None
    if not check("POST /api/v1/cases 201", st == 201 and isinstance(case, dict), f"{st} {str(js)[:300]}"):
        return
    case_id = case["id"]
    try:
        check("mã hồ sơ CT-GL-901-xxx (short_code GL, tờ 901 của dev seed)",
              re.fullmatch(r"CT-GL-901-\d{3,4}", case.get("case_code") or "") is not None, case.get("case_code"))
        version = (hd.get("ETag") or "").strip('"') or str(case.get("version"))
        st, _, js = _json("PATCH", kc.GW_PUB + f"/api/v1/cases/{case_id}", token,
                          {"declared_price_vnd": 1_000_000_000}, {"If-Match": f'"{version}"'})
        data = js.get("data") if isinstance(js, dict) else {}
        check("PATCH /api/v1/cases/{id} 200, có giá tham chiếu từ kỳ bảng giá giả lập",
              st == 200 and isinstance(data, dict) and data.get("reference_price_vnd") is not None,
              f"{st} {str(js)[:300]}")
        code = types[0].get("code") if types else "certificate_scan"
        raw, ctype = _multipart({"document_type_code": code}, "giay-to-gia-lap.pdf", SAMPLE_PDF)
        st, hd, body = kc.Browser().request("POST", kc.GW_PUB + f"/api/v1/cases/{case_id}/documents", raw, {
            "Authorization": "Bearer " + token, "Content-Type": ctype, "Idempotency-Key": str(uuid.uuid4())})
        check(f"POST /api/v1/cases/{{id}}/documents (multipart, {code}) qua gateway: 201 từ document-service",
              st == 201, f"{st} {body[:300]}")
        # Tuyến tải tệp riêng (giới hạn 30 mỗi giờ, docs/04 mục 1.7) đã khớp: bộ đếm trả đúng mức của tuyến đó.
        want = kc.ENV.get("GATEWAY_RL_UPLOAD_PER_HOUR", "30")
        check(f"giới hạn tải tệp có hiệu lực: X-RateLimit-Limit = GATEWAY_RL_UPLOAD_PER_HOUR ({want})",
              hd.get("X-RateLimit-Limit") == want,
              f"X-RateLimit-Limit {hd.get('X-RateLimit-Limit')}, còn {hd.get('X-RateLimit-Remaining')}")
    finally:
        st, _, js = _json("POST", kc.GW_PUB + f"/api/v1/cases/{case_id}/cancel", token, {},
                          {"Idempotency-Key": str(uuid.uuid4())})
        check("dọn: POST /api/v1/cases/{id}/cancel 200", st == 200, f"{st} {str(js)[:200]}")


# ---------------------------------------------------------------------------------------------------------------
# 6c, 6d (task T2.20, V2 lần 2 L4, G13; hợp đồng T2.C11): ký từ xa qua ca-mock, gắn chứng thư cán bộ của dev seed.
# ---------------------------------------------------------------------------------------------------------------
# Cán bộ giả lập của dev seed và tài khoản ký riêng ở infra/mocks/ca (OfficerAccounts của ca.go).
SEED_SIGNERS = [("officer-gl-01", "00000000-0000-4000-8000-0000000b0001"),
                ("officer-gl-02", "00000000-0000-4000-8000-0000000b0002"),
                ("officer-gl-03", "00000000-0000-4000-8000-0000000b0003"),
                ("officer-gl-04", "00000000-0000-4000-8000-0000000b0004")]
SIGNER_OFFICER_ID = SEED_SIGNERS[0][1]
SIGNER_PLACEHOLDER = "gia-lap-chua-gan-keycloak-gl-01"
SIGNED_PARCEL = "GL-000003"
SIGNED_PARCEL_ID = "00000000-0000-4000-8000-00000000a003"
SIGNED_OWNER_ID = "00000000-0000-4000-8000-0000000e0003"
SIGN_POLL_LIMIT_SECONDS = 60
ANCHOR_POLL_LIMIT_SECONDS = 120
CONDITIONS = ["has_certificate", "no_dispute", "no_seizure", "within_term"]
# Bên nhận chuyển nhượng (docs/04 PATCH /cases/{id}, case_party): công dân giả lập vneid-gl-0002 của infra/mocks/vneid,
# số định danh GIẢ 999000000002. Bên chuyển nhượng do transaction-service lấy từ chủ sử dụng của thửa.
TRANSFEREE = {"role": "transferee", "party_kind": "citizen", "national_id": "999000000002",
              "share_pct": None, "share_area_m2": None, "relation_to_subject": None}


CA_MOCK_ATTEMPTS = 2


def ca_mock(method, path, body=None, scenario=None):
    """Gọi ca-mock trong mạng Compose (ca-mock không lộ cổng máy chủ): chạy curl của ảnh trust-init. scenario đặt header
    X-Mock-Scenario cho riêng lời gọi này (không đổi kịch bản toàn cục, không ảnh hưởng lời gọi của service)."""
    args = ["run", "--rm", "--no-deps", "-T", "--entrypoint", "curl", "trust-init", "-sS", "-X", method,
            "-H", "Authorization: Bearer " + kc.ENV.get("CA_MOCK_TOKEN", "")]
    if scenario:
        args += ["-H", "X-Mock-Scenario: " + scenario]
    stdin = None
    if body is not None:
        args += ["-H", "Content-Type: application/json", "--data-binary", "@-"]
        stdin = json.dumps(body)
    # "compose run" tạo container mới mỗi lần; máy tải nặng có lúc treo: thử lại một lần, không làm đổ cả lượt kiểm.
    for attempt in range(CA_MOCK_ATTEMPTS):
        try:
            r = compose(*args, "http://ca-mock:8080" + path, stdin=stdin)
            break
        except subprocess.TimeoutExpired:
            if attempt == CA_MOCK_ATTEMPTS - 1:
                return {"_raw": f"compose run curl quá {CA_MOCK_ATTEMPTS} lần chờ"}
    try:
        return json.loads(r.stdout)
    except ValueError:
        return {"_raw": (r.stdout or r.stderr)[:200]}


def ca_mock_get(path):
    return ca_mock("GET", path)


def signer_bindings_match_ca():
    """6d. Dòng document.signer_certificate_binding của dev seed khớp chứng thư ca-mock (QT-SIG6: tổ chức cấp + số sê-ri)."""
    print("\n== 6d. Dev seed: gắn chứng thư cán bộ khớp tài khoản ký của ca-mock (L4)")
    for ref, officer in SEED_SIGNERS:
        row = psql("SELECT certificate_serial, certificate_issuer, certificate_subject, "
                   "to_char(certificate_valid_from AT TIME ZONE 'UTC', 'YYYY-MM-DD\"T\"HH24:MI:SS\"Z\"'), "
                   "to_char(certificate_valid_to AT TIME ZONE 'UTC', 'YYYY-MM-DD\"T\"HH24:MI:SS\"Z\"') "
                   "FROM document.signer_certificate_binding WHERE provider_code = 'ca_mock' "
                   f"AND provider_signer_ref = '{ref}' AND officer_id = '{officer}' AND status = 'active';")
        ca = ca_mock_get("/ca/v1/signers/" + ref)
        want = "|".join([ca.get("serial_number", "?"), ca.get("issuer", "?"), ca.get("subject", "?"),
                         ca.get("not_before", "?"), ca.get("not_after", "?")])
        check(f"{ref}: dòng gắn active của cán bộ {officer[-4:]} trùng số sê-ri, tổ chức cấp, chủ thể, hiệu lực ở ca-mock",
              bool(row) and row == want, f"CSDL [{row}] ca-mock [{want}]")


def _endpoint_missing(st):
    """document-service chưa có đường dẫn: 404/405/501 trên POST tạo yêu cầu ký (hợp đồng không khai 404 cho POST này)."""
    return st in (404, 405, 501)


def _sign(base, token, signed_object, display_text):
    """Tạo yêu cầu ký rồi thăm dò tới trạng thái cuối. Trả (mã HTTP lúc tạo, yêu cầu cuối hoặc None, chi tiết)."""
    st, _, js = _json("POST", base, token, {"signed_object": signed_object, "display_text": display_text},
                      {"Idempotency-Key": str(uuid.uuid4())})
    req = js.get("data") if isinstance(js, dict) else None
    if st not in (200, 201) or not isinstance(req, dict):
        return st, None, f"{st} {str(js)[:300]}"
    deadline = time.monotonic() + SIGN_POLL_LIMIT_SECONDS
    while req.get("status") == "pending" and time.monotonic() < deadline:
        time.sleep(max(1, int(req.get("poll_after_seconds") or 2)))
        pst, _, pjs = _json("GET", f"{base}/{req['id']}", token)
        if pst == 200 and isinstance(pjs, dict) and isinstance(pjs.get("data"), dict):
            req = pjs["data"]
    return st, req, f"{req.get('status')} {req.get('status_reason')} signature_id={req.get('signature_id')}"


def _signature(req):
    return {"signature_id": req["signature_id"], "certificate_serial": req["certificate_serial"]}


def _admin_case(officer_token, case_id):
    st, hd, js = _json("GET", kc.GW_ADM + f"/api/v1/admin/cases/{case_id}", officer_token)
    data = js.get("data") if isinstance(js, dict) else {}
    version = (hd.get("ETag") or "").strip('"') or str((data or {}).get("version"))
    return st, data or {}, version


def _published_code(citizen_token, case_id):
    """Chờ blockchain-service ghi mốc quyết định và gán mã xác minh (không bao giờ mã giả)."""
    deadline = time.monotonic() + ANCHOR_POLL_LIMIT_SECONDS
    anchor = {}
    while time.monotonic() < deadline:
        st, _, js = _json("GET", kc.GW_PUB + f"/api/v1/cases/{case_id}", citizen_token)
        anchor = ((js.get("data") or {}).get("decision_anchor") or {}) if isinstance(js, dict) else {}
        if anchor.get("verification_code"):
            return anchor["verification_code"], anchor
        time.sleep(3)
    return None, anchor


def real_verification_code(code, detail):
    """G13: tra một mã xác minh thật qua gateway công khai, không token."""
    if not code:
        mark("LỖI", "tra ra một mã xác minh thật qua gateway công khai", detail)
        return
    st, _, body = kc.Browser().request("GET", kc.GW_PUB + "/api/v1/verification-codes/" + code)
    data = _data(body) or {}
    check("tra ra một mã xác minh thật qua gateway công khai: is_valid = true, case_decision, confirmed",
          st == 200 and data.get("is_valid") is True and data.get("event_category") == "case_decision"
          and data.get("integrity_status") == "confirmed", f"{st} {body[:300]}")


def _existing_published_case():
    return psql("SELECT c.id FROM shared.transaction_case c WHERE c.parcel_id = "
                f"'{SIGNED_PARCEL_ID}' AND c.state = 'published' ORDER BY c.published_at DESC LIMIT 1;")


def _leftover_open_case():
    """Hồ sơ dở của một lần chạy trước bị ngắt sau bước gửi: (id, state) hoặc ("", "")."""
    row = psql("SELECT c.id || '|' || c.state FROM shared.transaction_case c WHERE c.parcel_id = "
               f"'{SIGNED_PARCEL_ID}' AND c.state NOT IN ('draft', 'cancelled', 'published') "
               "ORDER BY c.submitted_at DESC NULLS LAST LIMIT 1;")
    case_id, _, state = (row or "").partition("|")
    return case_id, state


def signed_case_flow(admin, citizen_token):
    """6c. Nộp → tiếp nhận → nhận xử lý → duyệt, mỗi chữ ký lấy qua POST /signing-requests (ca-mock tự xác nhận)."""
    print(f"\n== 6c. Luồng có ký thật qua ca-mock trên thửa {SIGNED_PARCEL}: nộp, tiếp nhận, nhận xử lý, duyệt")
    if not citizen_token:
        mark("LỖI", "không thử được vì thiếu token công dân")
        return
    earlier = _existing_published_case()
    if earlier:
        mark("CHƯA CÓ", f"luồng ký trên {SIGNED_PARCEL}",
             f"thửa đã có hồ sơ công bố {earlier} từ lần chạy trước trên stack này (hồ sơ công bố không thu hồi được); "
             "chạy trên stack mới (make down-v2, make up-v2) để kiểm lại luồng")
        code, anchor = _published_code(citizen_token, earlier)
        real_verification_code(code, f"hồ sơ {earlier}: decision_anchor {anchor}")
        return
    leftover, state = _leftover_open_case()
    if leftover and state == "submitted":
        # Lần chạy trước dừng sau bước gửi (phía cán bộ lỗi): đi tiếp phía cán bộ trên chính hồ sơ đó.
        print(f"    hồ sơ {leftover} đã gửi từ lần chạy trước, chưa tiếp nhận: chạy tiếp phía cán bộ")
        approve_with_signature(admin, citizen_token, leftover)
        return
    if leftover:
        mark("CHƯA CÓ", f"luồng ký trên {SIGNED_PARCEL}",
             f"thửa có hồ sơ dở {leftover} ở {state} từ lần chạy trước; chạy trên stack mới (make down-v2, make up-v2)")
        real_verification_code_from_db()
        return
    st, hd, js = _json("POST", kc.GW_PUB + "/api/v1/cases", citizen_token,
                       {"parcel_code": SIGNED_PARCEL, "case_type": "transfer"}, {"Idempotency-Key": str(uuid.uuid4())})
    case = js.get("data") if isinstance(js, dict) else None
    if not check(f"POST /api/v1/cases trên {SIGNED_PARCEL} 201", st == 201 and isinstance(case, dict), f"{st} {str(js)[:300]}"):
        return
    case_id, done = case["id"], False
    try:
        version = (hd.get("ETag") or "").strip('"') or str(case.get("version"))
        st, _, js = _json("PATCH", kc.GW_PUB + f"/api/v1/cases/{case_id}", citizen_token,
                          {"declared_price_vnd": 1_000_000_000, "parties": [TRANSFEREE]}, {"If-Match": f'"{version}"'})
        check("PATCH giá khai và bên nhận chuyển nhượng (parties: transferee) 200", st == 200, f"{st} {str(js)[:200]}")
        # Kết quả PATCH không mang parties; đọc chi tiết hồ sơ (CitizenCaseDetail.parties).
        gst, _, gjs = _json("GET", kc.GW_PUB + f"/api/v1/cases/{case_id}", citizen_token)
        roles = sorted(str(p.get("role")) for p in (((gjs.get("data") or {}).get("parties") or [])
                                                      if isinstance(gjs, dict) else []))
        check("GET /api/v1/cases/{id}: hồ sơ transfer có đủ cặp vai transferor, transferee",
              gst == 200 and {"transferor", "transferee"} <= set(roles), f"{gst} vai {roles}")
        _, _, js = _json("GET", kc.GW_PUB + "/api/v1/document-types?case_type=transfer")
        required = [t["code"] for t in ((js.get("data") or []) if isinstance(js, dict) else []) if t.get("is_required")]
        uploaded = 0
        for code in required:
            raw, ctype = _multipart({"document_type_code": code}, f"{code}-gia-lap.pdf", SAMPLE_PDF)
            st, _, _ = kc.Browser().request("POST", kc.GW_PUB + f"/api/v1/cases/{case_id}/documents", raw, {
                "Authorization": "Bearer " + citizen_token, "Content-Type": ctype, "Idempotency-Key": str(uuid.uuid4())})
            uploaded += st == 201
        check(f"tải đủ {len(required)} giấy tờ bắt buộc qua gateway (201)", uploaded == len(required) > 0,
              f"{uploaded}/{len(required)}")

        submit_body = {"confirm_declaration": True}
        st, req, detail = _sign(kc.GW_PUB + "/api/v1/signing-requests", citizen_token, {
            "action_code": "case.submit", "target_type": "transaction_case", "target_id": case_id,
            "target_version": None, "body": submit_body}, f"Ký và gửi hồ sơ {case.get('case_code')}")
        if _endpoint_missing(st):
            mark("CHƯA CÓ", "POST /api/v1/signing-requests (công dân)",
                 f"document-service chưa có đường ký từ xa (HTTP {st}); tự chuyển ĐẠT khi có")
            real_verification_code_from_db()
            return
        if not check("công dân: yêu cầu ký qua ca-mock tới signed, có signature_id, certificate_serial",
                     req is not None and req.get("status") == "signed" and bool(req.get("signature_id"))
                     and bool(req.get("certificate_serial")), detail):
            return
        own = ca_mock_get("/ca/v1/signers/" + CITIZEN_NATIONAL_ID)
        check("công dân ký bằng tài khoản ký công dân của ca-mock (signer_ref = số định danh, chứng thư UID CCCD:<số>)",
              own.get("serial_number") == req.get("certificate_serial")
              and _subject_has_national_id(own.get("subject"), "CCCD:"),
              f"yêu cầu ký {req.get('certificate_serial')}, ca-mock {own.get('serial_number')} {own.get('subject')}")
        st, _, js = _json("POST", kc.GW_PUB + f"/api/v1/cases/{case_id}/submit", citizen_token,
                          dict(submit_body, signature=_signature(req)), {"Idempotency-Key": str(uuid.uuid4())})
        state = ((js.get("data") or {}).get("state")) if isinstance(js, dict) else None
        if not check("POST /api/v1/cases/{id}/submit với chữ ký ca-mock: 200, submitted", st == 200 and state == "submitted",
                     f"{st} {str(js)[:300]}"):
            return
        done = True  # đã gửi: công dân không huỷ ở bước dọn (hồ sơ đi tiếp ở phía cán bộ)
        approve_with_signature(admin, citizen_token, case_id)
    finally:
        if not done:
            _, _, js = _json("GET", kc.GW_PUB + f"/api/v1/cases/{case_id}", citizen_token)
            v = str(((js.get("data") or {}) if isinstance(js, dict) else {}).get("version", ""))
            st, _, js = _json("POST", kc.GW_PUB + f"/api/v1/cases/{case_id}/cancel", citizen_token, {},
                              {"Idempotency-Key": str(uuid.uuid4()), "If-Match": f'"{v}"'})
            check("dọn: huỷ hồ sơ chưa gửi của mục 6c", st == 200, f"{st} {str(js)[:200]}")


def real_verification_code_from_db():
    """Khi luồng ký chưa chạy được: vẫn tra mã thật nếu stack đã có mã nào (blockchain.verification_code)."""
    code = psql("SELECT code FROM blockchain.verification_code ORDER BY assigned_at DESC LIMIT 1;") or None
    if code:
        real_verification_code(code, "")
    else:
        mark("CHƯA CÓ", "tra ra một mã xác minh thật",
             "stack chưa có quyết định nào được ghi mốc; mã sinh từ bước duyệt có ký ở mục 6c, chờ document-service")


def approve_with_signature(admin, citizen_token, case_id):
    """Cán bộ dev seed GL 01 (gắn tạm với tài khoản Keycloak tạm): tiếp nhận, nhận xử lý, duyệt có ký qua ca-mock."""
    token, user_id, _ = officer_token(admin, "== 6c'. Cán bộ dev seed GL 01: đăng nhập (tài khoản Keycloak tạm)",
                                      "smoke-v2-ky-")
    linked = False
    try:
        if not token:
            mark("LỖI", "không thử được phía cán bộ vì không lấy được token")
            return
        sub = kc.jwt_parts(token)[1]["sub"]
        # DỮ LIỆU GIẢ LẬP: cán bộ dev seed không có tài khoản Keycloak (AC-069); gắn tạm external_id rồi trả lại.
        psql(f"UPDATE identity.officer SET external_id = '{sub}' WHERE id = '{SIGNER_OFFICER_ID}';")
        linked = True
        # Phiên cán bộ ở identity-service mở ở GET /admin/me (cổng quản trị gọi khi vào); gọi API khác trước là 401.
        st, _, js = _json("GET", kc.GW_ADM + "/api/v1/admin/me", token)
        if not check("GET /api/v1/admin/me 200 (cán bộ GL 01 của dev seed, mở phiên)", st == 200, f"{st} {str(js)[:200]}"):
            return
        st, data, version = _admin_case(token, case_id)
        st, _, js = _json("POST", kc.GW_ADM + f"/api/v1/admin/cases/{case_id}/receive", token, {},
                          {"If-Match": f'"{version}"'})
        if not check("POST /api/v1/admin/cases/{id}/receive (cán bộ GL 01, phạm vi GL00001): 200, received",
                     st == 200 and ((js.get("data") or {}).get("state") == "received"), f"{st} {str(js)[:300]}"):
            return
        st, data, version = _admin_case(token, case_id)
        st, _, js = _json("POST", kc.GW_ADM + f"/api/v1/admin/cases/{case_id}/verification/claim", token, None,
                          {"If-Match": f'"{version}"'})
        detail = js.get("data") if isinstance(js, dict) else None
        if not check("POST /api/v1/admin/cases/{id}/verification/claim: 200", st == 200 and isinstance(detail, dict),
                     f"{st} {str(js)[:300]}"):
            return
        st, data, version = _admin_case(token, case_id)
        check("hồ sơ ở verifying sau khi nhận xử lý", data.get("state") == "verifying", str(data.get("state")))
        reject_with_inactive_reason(token, case_id, version)
        st, data, version = _admin_case(token, case_id)
        conds = {c.get("condition_code"): c for c in detail.get("conditions") or []}
        sups = detail.get("supplementary_checks") or [{"check_code": "no_right_restriction"}]
        body = {
            "verification_results": [{"condition_code": c, "result": "pass",
                                      "data_source": (conds.get(c) or {}).get("data_source") or "ilis",
                                      "evidence_note": "Kiểm khói, dữ liệu giả lập"} for c in CONDITIONS],
            "supplementary_check_results": [{"check_code": x.get("check_code"), "result": "pass",
                                             "data_source": x.get("data_source") or "planning_db",
                                             "evidence_note": "Kiểm khói, dữ liệu giả lập"} for x in sups],
            "note": "Kiểm khói make smoke-v2 (giả lập)"}
        st, req, sdetail = _sign(kc.GW_ADM + "/api/v1/admin/signing-requests", token, {
            "action_code": "case.approve", "target_type": "transaction_case", "target_id": case_id,
            "target_version": version, "body": body}, f"Duyệt hồ sơ {data.get('case_code')}")
        if _endpoint_missing(st):
            mark("CHƯA CÓ", "POST /api/v1/admin/signing-requests (cán bộ)",
                 f"document-service chưa có đường ký từ xa (HTTP {st}); tự chuyển ĐẠT khi có")
            return
        if not check("cán bộ: yêu cầu ký qua ca-mock (tài khoản officer-gl-01 của dev seed) tới signed",
                     req is not None and req.get("status") == "signed" and req.get("certificate_serial") == "7a0001",
                     sdetail):
            return
        st, _, js = _json("POST", kc.GW_ADM + f"/api/v1/admin/cases/{case_id}/approve", token,
                          dict(body, signature=_signature(req)),
                          {"Idempotency-Key": str(uuid.uuid4()), "If-Match": f'"{version}"'})
        result = (js.get("data") or {}) if isinstance(js, dict) else {}
        if not check("POST /api/v1/admin/cases/{id}/approve với chữ ký ca-mock: 200, published (không signer_mismatch)",
                     st == 200 and result.get("state") == "published", f"{st} {str(js)[:400]}"):
            return
        hist = psql("SELECT signature_id FROM \"transaction\".case_state_history WHERE case_id = "
                    f"'{case_id}' AND action_code = 'approve' ORDER BY created_at DESC LIMIT 1;")
        check("case_state_history ghi signature_id đã kiểm (QT-SIG5)", hist == req["signature_id"], hist)
        code, anchor = _published_code(citizen_token, case_id)
        real_verification_code(code, f"decision_anchor sau {ANCHOR_POLL_LIMIT_SECONDS} giây: {anchor}")
    finally:
        if linked:
            try:
                psql(f"BEGIN; DELETE FROM identity.officer_session WHERE officer_id = '{SIGNER_OFFICER_ID}'; "
                     f"UPDATE identity.officer SET external_id = '{SIGNER_PLACEHOLDER}' WHERE id = '{SIGNER_OFFICER_ID}'; "
                     "COMMIT;")
            except RuntimeError as e:
                print(f"    cảnh báo: không trả external_id giữ chỗ cho cán bộ dev seed: {e}")
        if user_id:
            delete_officer_user(admin, user_id)


# ---------------------------------------------------------------------------------------------------------------
# T2.22: QT-AC10a (L10) và QT-SIG6 nhánh công dân (G-SEC1) của hợp đồng T2.C12.
# ---------------------------------------------------------------------------------------------------------------
INACTIVE_REASON = "supplement_expired"
# Số định danh GIẢ LẬP của công dân vneid-gl-0001 (infra/mocks/vneid), signer_ref công dân ở ca-mock (QT-SR3).
CITIZEN_NATIONAL_ID = "999000000001"
OFFICER_SIGNER_REF = SEED_SIGNERS[0][0]
CA_NO_ID_SCENARIO = "citizen_no_national_id"
CA_POLL_LIMIT = 15
# Thửa riêng của mục 6e (dev seed T2.22): service còn hành vi cũ nhận chữ ký không thuộc công dân thì hồ sơ thành
# submitted và công dân không huỷ được nữa; chỉ thửa này bị giữ, mục 6b (GL-000002) không bị ảnh hưởng.
NEG_PARCEL = "GL-000004"
NEG_PARCEL_ID = "00000000-0000-4000-8000-00000000a004"


def _subject_has_national_id(subject, prefix=""):
    """Chủ thể RFC 4514 do Go in ra: thuộc tính UID không có tên ngắn nên in dạng OID=#<DER hex>. Tìm số định danh
    (kèm tiền tố) ở cả dạng chữ lẫn dạng hex."""
    text = (subject or "").lower()
    needle = prefix + CITIZEN_NATIONAL_ID
    return needle.lower() in text or needle.encode().hex() in text


def _issue_of(body, field, issue):
    code, details = _error(body)
    return code, any(isinstance(d, dict) and d.get("field") == field and d.get("issue") == issue for d in details)


def _pending_or_fail(name, ok, regression, detail):
    """ĐẠT khi có hành vi mới; LỖI khi hành vi sai không thể chấp nhận (regression); còn lại CHƯA CÓ (service chưa sửa)."""
    if ok:
        mark("ĐẠT", name, detail)
    elif regression:
        mark("LỖI", name, detail)
    else:
        mark("CHƯA CÓ", name, "hành vi cũ, chờ service theo hợp đồng T2.C12; tự chuyển ĐẠT khi có — " + detail)


def reject_with_inactive_reason(token, case_id, version):
    """QT-AC10a: reject_reason_code ngừng dùng (supplement_expired) → 422 CASE_REJECT_REASON_REQUIRED, issue inactive,
    kiểm trước VerifySignature. Gửi chữ ký giữ chỗ (signature_id ngẫu nhiên): hành vi cũ dừng ở bước kiểm chữ ký, không
    từ chối nhầm hồ sơ đang dùng cho luồng duyệt."""
    active = psql("SELECT is_active FROM \"transaction\".reject_reason WHERE code = '%s';" % INACTIVE_REASON)
    check(f"CSDL: mẫu lý do {INACTIVE_REASON} đã ngừng dùng (transaction V007, is_active = false)", active == "f",
          active or "không có dòng")
    st, _, js = _json("GET", kc.GW_ADM + "/api/v1/admin/reject-reasons?page_size=100", token)
    codes = [r.get("code") for r in ((js.get("data") or []) if isinstance(js, dict) else [])]
    _pending_or_fail(f"GET /api/v1/admin/reject-reasons 200, không liệt kê {INACTIVE_REASON} (QT-AC10a)",
                     st == 200 and bool(codes) and INACTIVE_REASON not in codes, False, f"{st} {codes}")
    st, _, js = _json("POST", kc.GW_ADM + f"/api/v1/admin/cases/{case_id}/reject", token,
                      {"reject_reason_code": INACTIVE_REASON,
                       "signature": {"signature_id": str(uuid.uuid4()), "certificate_serial": "7a0001"}},
                      {"Idempotency-Key": str(uuid.uuid4()), "If-Match": f'"{version}"'})
    body = json.dumps(js, ensure_ascii=False) if not isinstance(js, str) else js
    code, inactive = _issue_of(body, "reject_reason_code", "inactive")
    _, data, _ = _admin_case(token, case_id)
    unchanged = data.get("state") == "verifying"
    _pending_or_fail(f"từ chối bằng {INACTIVE_REASON}: 422 CASE_REJECT_REASON_REQUIRED, issue inactive, hồ sơ giữ verifying",
                     st == 422 and code == "CASE_REJECT_REASON_REQUIRED" and inactive and unchanged,
                     200 <= st < 300 or data.get("state") == "rejected", f"{st} {body[:300]}; state {data.get('state')}")


def _jcs_digest_b64(obj):
    """RFC 8785 cho đối tượng chỉ có khoá ASCII, chuỗi, bool, null (đối tượng nộp hồ sơ), SHA-256, base64."""
    canon = json.dumps(obj, sort_keys=True, separators=(",", ":"), ensure_ascii=False).encode("utf-8")
    return base64.b64encode(hashlib.sha256(canon).digest()).decode()


def _ca_sign_request(hash_b64, scenario):
    """Yêu cầu ký của công dân thẳng ở ca-mock, thăm dò tới trạng thái cuối. Trả (signature_id, chi tiết)."""
    req = ca_mock("POST", "/ca/v1/sign-requests", {"signer_ref": CITIZEN_NATIONAL_ID, "hash_algorithm": "SHA-256",
                                                    "hash": hash_b64, "display_text": "Kiểm khói T2.22 (giả lập)"},
                  scenario)
    for _ in range(CA_POLL_LIMIT):
        if req.get("status") != "pending" or not req.get("request_id"):
            break
        time.sleep(1)
        req = ca_mock("GET", "/ca/v1/sign-requests/" + req["request_id"], scenario=scenario)
    return req.get("signature_id"), str(req)[:200]


def _new_submittable_case(token):
    """Hồ sơ nháp trên NEG_PARCEL đủ điều kiện nộp trừ chữ ký: giá khai, bên nhận, giấy tờ bắt buộc. Trả id hoặc None."""
    st, hd, js = _json("POST", kc.GW_PUB + "/api/v1/cases", token, {"parcel_code": NEG_PARCEL, "case_type": "transfer"},
                       {"Idempotency-Key": str(uuid.uuid4())})
    case = js.get("data") if isinstance(js, dict) else None
    if not check(f"6e: POST /api/v1/cases trên {NEG_PARCEL} 201", st == 201 and isinstance(case, dict), f"{st} {str(js)[:200]}"):
        return None
    version = (hd.get("ETag") or "").strip('"') or str(case.get("version"))
    st, _, js = _json("PATCH", kc.GW_PUB + f"/api/v1/cases/{case['id']}", token,
                      {"declared_price_vnd": 1_000_000_000, "parties": [TRANSFEREE]}, {"If-Match": f'"{version}"'})
    check("6e: PATCH giá khai và bên nhận 200", st == 200, f"{st} {str(js)[:200]}")
    _, _, js = _json("GET", kc.GW_PUB + "/api/v1/document-types?case_type=transfer")
    required = [t["code"] for t in ((js.get("data") or []) if isinstance(js, dict) else []) if t.get("is_required")]
    uploaded = 0
    for code in required:
        raw, ctype = _multipart({"document_type_code": code}, f"{code}-gia-lap.pdf", SAMPLE_PDF)
        st, _, _ = kc.Browser().request("POST", kc.GW_PUB + f"/api/v1/cases/{case['id']}/documents", raw, {
            "Authorization": "Bearer " + token, "Content-Type": ctype, "Idempotency-Key": str(uuid.uuid4())})
        uploaded += st == 201
    check(f"6e: tải đủ {len(required)} giấy tờ bắt buộc (201)", uploaded == len(required) > 0, f"{uploaded}/{len(required)}")
    return case["id"]


def _cancel_case(token, case_id):
    _, _, js = _json("GET", kc.GW_PUB + f"/api/v1/cases/{case_id}", token)
    data = (js.get("data") or {}) if isinstance(js, dict) else {}
    if data.get("state") not in ("draft", "submitted"):
        return data.get("state")
    st, _, js = _json("POST", kc.GW_PUB + f"/api/v1/cases/{case_id}/cancel", token, {},
                      {"Idempotency-Key": str(uuid.uuid4()), "If-Match": f'"{data.get("version", "")}"'})
    if data.get("state") == "draft":
        check(f"6e dọn: huỷ hồ sơ nháp {data.get('case_code')}", st == 200, f"{st} {str(js)[:200]}")
    elif st != 200:
        # Chỉ xảy ra khi service còn hành vi cũ đã nhận chữ ký sai (hồ sơ submitted): không tính LỖI ở bước dọn.
        mark("CHƯA CÓ", f"6e dọn: hồ sơ {data.get('case_code')} đã gửi do hành vi cũ, công dân không huỷ được",
             f"{st}; thửa {NEG_PARCEL} bị giữ tới khi make down-v2")
    return "cancelled" if st == 200 else data.get("state")


def _neg_parcel_ready(token):
    """Hồ sơ mở trên NEG_PARCEL từ lần chạy trước: nháp thì huỷ; đã gửi (hành vi cũ) thì không chạy được mục 6e."""
    rows = psql("SELECT string_agg(c.id || '|' || c.state, ',') FROM shared.transaction_case c WHERE c.parcel_id = "
                f"'{NEG_PARCEL_ID}' AND c.state NOT IN ('cancelled', 'published', 'rejected', 'returned');")
    for row in filter(None, (rows or "").split(",")):
        case_id, _, state = row.partition("|")
        if state == "draft":
            _cancel_case(token, case_id)
            continue
        mark("CHƯA CÓ", "mục 6e (QT-SIG6 nhánh công dân)",
             f"thửa {NEG_PARCEL} có hồ sơ {case_id} ở {state} từ lần chạy trước (service hành vi cũ đã nhận chữ ký không "
             "thuộc công dân); chạy trên stack mới (make down-v2, make up-v2)")
        return False
    return True


def _submit_expect(token, case_id, signature, issue, name):
    """Nộp với chữ ký cho trước, mong 403 AUTH_SIGNATURE_INVALID với details signature/<issue>. Trả True nếu hồ sơ đã
    rời draft (hành vi cũ nhận chữ ký: phải huỷ và tạo hồ sơ mới cho ca sau)."""
    st, _, js = _json("POST", kc.GW_PUB + f"/api/v1/cases/{case_id}/submit", token,
                      {"confirm_declaration": True, "signature": signature}, {"Idempotency-Key": str(uuid.uuid4())})
    body = json.dumps(js, ensure_ascii=False) if not isinstance(js, str) else js
    code, has_issue = _issue_of(body, "signature", issue)
    _pending_or_fail(name, st == 403 and code == "AUTH_SIGNATURE_INVALID" and has_issue, False, f"{st} {body[:300]}")
    return 200 <= st < 300


def citizen_signer_identity(token):
    """6e. QT-SIG6 nhánh công dân (G-SEC1): chứng thư cán bộ và chứng thư không số định danh không dùng được để nộp."""
    print(f"\n== 6e. Chữ ký công dân khi nộp (QT-SIG6 nhánh công dân, G-SEC1) trên hồ sơ nháp ở {NEG_PARCEL}")
    if not token:
        mark("LỖI", "không thử được vì thiếu token công dân")
        return
    if not _neg_parcel_ready(token):
        return
    case_id = _new_submittable_case(token)
    try:
        if not case_id:
            return
        signed_object = {"action_code": "case.submit", "target_type": "transaction_case", "target_id": case_id,
                         "target_version": None, "body": {"confirm_declaration": True}}
        digest = _jcs_digest_b64(signed_object)
        # (a) Chứng thư cán bộ officer-gl-01 có dòng signer_certificate_binding active (dev seed): tái hiện G-SEC1.
        sig = ca_mock("POST", "/ca/v1/signatures", {"key_id": OFFICER_SIGNER_REF, "hash_algorithm": "SHA-256",
                                                    "hash": digest})
        if check(f"ca-mock ký mã băm JCS của đối tượng nộp bằng {OFFICER_SIGNER_REF} (số sê-ri 7a0001)",
                 bool(sig.get("signature_id")) and sig.get("serial_number") == "7a0001", str(sig)[:200]):
            left = _submit_expect(token, case_id, {"signature_id": sig["signature_id"], "certificate_serial": "7a0001"},
                                  "signer_mismatch", "công dân nộp bằng chữ ký cán bộ: 403 AUTH_SIGNATURE_INVALID, "
                                  "signer_mismatch (QT-SIG6 bước a)")
            if left and _cancel_case(token, case_id) != "cancelled":
                mark("CHƯA CÓ", "công dân ký bằng chứng thư không số định danh: 403 signer_identity_unverifiable",
                     f"không thử được: hồ sơ trên {NEG_PARCEL} đã gửi bằng chữ ký cán bộ (hành vi cũ ở ca trên)")
                case_id = None
                return
            if left:
                case_id = _new_submittable_case(token)
                if not case_id:
                    return
                signed_object["target_id"] = case_id
                digest = _jcs_digest_b64(signed_object)
        # (b) Chứng thư công dân không mang số định danh (kịch bản ca-mock citizen_no_national_id).
        signature_id, detail = _ca_sign_request(digest, CA_NO_ID_SCENARIO)
        signer = ca_mock("GET", "/ca/v1/signers/" + CITIZEN_NATIONAL_ID, scenario=CA_NO_ID_SCENARIO)
        subject = signer.get("subject") or ""
        if check("ca-mock (kịch bản citizen_no_national_id): công dân ký được, chứng thư không mang số định danh",
                 bool(signature_id) and bool(signer.get("serial_number")) and not _subject_has_national_id(subject),
                 f"{detail}; chủ thể {subject}"):
            _submit_expect(token, case_id, {"signature_id": signature_id, "certificate_serial": signer["serial_number"]},
                           "signer_identity_unverifiable", "công dân ký bằng chứng thư không số định danh: 403 "
                           "AUTH_SIGNATURE_INVALID, signer_identity_unverifiable (QT-SIG6 bước c)")
    finally:
        if case_id:
            _cancel_case(token, case_id)


# Địa chỉ dành cho tài liệu (RFC 5737), không thuộc mạng nào của Compose.
SPOOFED_IP = "203.0.113.77"
SPOOF_HEADERS = {"X-Forwarded-For": SPOOFED_IP, "X-Real-IP": SPOOFED_IP, "Forwarded": f"for={SPOOFED_IP}"}


class SpoofBrowser(kc.Browser):
    """Trình duyệt gửi kèm header IP giả ở mọi yêu cầu, kể cả khi theo chuyển hướng."""

    def request(self, method, url, data=None, headers=None):
        return super().request(method, url, data, dict(SPOOF_HEADERS, **(headers or {})))


def _docker_json(*args):
    r = subprocess.run(["docker", *args], stdout=subprocess.PIPE, stderr=subprocess.PIPE, universal_newlines=True, encoding="utf-8", errors="replace", timeout=60)
    return json.loads(r.stdout) if r.returncode == 0 and r.stdout.strip() else []


def edge_addresses():
    """(IP máy chủ nhìn từ gateway qua cổng công bố, tập IP container của hai gateway). Cổng công bố đi qua mạng
    không internal của container (mạng mặc định); địa chỉ máy chủ là cầu nối (Gateway) của mạng đó."""
    host_ip, gateway_ips = None, set()
    for svc in ("gateway-public", "gateway-admin"):
        cid = compose("ps", "-q", svc).stdout.strip()
        info = _docker_json("inspect", cid) if cid else []
        nets = info[0]["NetworkSettings"]["Networks"] if info else {}
        for name, net in nets.items():
            gateway_ips.add(net.get("IPAddress"))
            detail = _docker_json("network", "inspect", name)
            if detail and not detail[0].get("Internal"):
                cfg = (detail[0].get("IPAM") or {}).get("Config") or [{}]
                host_ip = host_ip or cfg[0].get("Gateway")
    return host_ip, gateway_ips - {None, ""}


def _ip_ok(name, got, host_ip, gateway_ips):
    check(name, got == host_ip and got != SPOOFED_IP and got not in gateway_ips,
          f"ghi nhận {got}, mong đợi {host_ip}; IP giả {SPOOFED_IP}; IP container gateway {sorted(gateway_ips)}")


def client_ip(admin):
    print("\n== 7. IP người gọi Keycloak ghi nhận qua gateway (T2.17)")
    host_ip, gateway_ips = edge_addresses()
    if not check("đọc được IP cầu nối mạng mặc định và IP hai container gateway", bool(host_ip and gateway_ips),
                 f"{host_ip} {sorted(gateway_ips)}"):
        return
    # 7a. Phiên công dân (nguồn của client_ip_masked trong GET /api/v1/me/sessions).
    b = SpoofBrowser()
    verifier, challenge = kc.pkce()
    params = {"client_id": "citizen-portal", "redirect_uri": kc.CITIZEN_REDIRECT, "response_type": "code",
              "scope": "openid", "state": secrets.token_hex(8), "nonce": secrets.token_hex(8),
              "code_challenge": challenge, "code_challenge_method": "S256"}
    st, url, body, _ = b.follow("GET", kc.GW_PUB + "/realms/citizens/protocol/openid-connect/auth?" +
                                urllib.parse.urlencode(params), stop_prefix=kc.CITIZEN_WEB_PAGES)
    req_id = kc.input_value(body, "request_id")
    st, url, body, _ = b.follow("POST", kc.VNEID + "/authorize/decision", {
        "request_id": req_id or "", "sub": "vneid-gl-0001", "decision": "approve", "scenario": "normal"},
        stop_prefix=kc.CITIZEN_WEB_PAGES)
    code = kc.query_of(url).get("code") if url.startswith(kc.CITIZEN_REDIRECT) else None
    st, tok = kc.citizen_token(code, verifier) if code else (st, url)
    if check("công dân đăng nhập qua gateway công khai với header IP giả", st == 200 and isinstance(tok, dict),
             f"{st} {str(tok)[:120]}"):
        claims = kc.jwt_parts(tok["access_token"])[1]
        _, _, sessions = admin.call("GET", f"/citizens/users/{claims['sub']}/sessions")
        ip = next((x.get("ipAddress") for x in sessions if x.get("id") == claims.get("sid")), None) \
            if isinstance(sessions, list) else None
        _ip_ok("phiên công dân trong Keycloak ghi IP máy chủ gọi vào", ip, host_ip, gateway_ips)
    # 7b. Đăng nhập sai ở realm cán bộ (sự kiện LOGIN_ERROR, nguồn IP của cảnh báo chống dò AC-035).
    # Hai yêu cầu tính vào GATEWAY_RL_OFFICER_LOGIN_PER_15MIN.
    username = "smoke-ip-" + secrets.token_hex(4)
    page, _, note = kc.officer_start(SpoofBrowser(), username, "Sai-" + secrets.token_urlsafe(12))
    if check("đăng nhập sai realm cán bộ qua gateway quản trị với header IP giả", page is not None, note):
        _, _, events = admin.call("GET", "/officers/events?type=LOGIN_ERROR&max=50")
        ip = next((e.get("ipAddress") for e in events if (e.get("details") or {}).get("username") == username), None) \
            if isinstance(events, list) else None
        _ip_ok("sự kiện LOGIN_ERROR của realm cán bộ ghi IP máy chủ gọi vào", ip, host_ip, gateway_ips)
    # 7c. Gọi thẳng cổng Keycloak (không qua gateway): nguồn không tin cậy, header proxy bị bỏ.
    st, _, _ = SpoofBrowser().request("POST", kc.KC_DIRECT + "/realms/citizens/protocol/openid-connect/token", {
        "grant_type": "client_credentials", "client_id": "identity-service-citizen-sessions",
        "client_secret": kc.ENV["KC_IDENTITY_SERVICE_CITIZEN_SESSIONS_CLIENT_SECRET"]})
    _, _, events = admin.call("GET", "/citizens/events?type=CLIENT_LOGIN&client=identity-service-citizen-sessions&max=1")
    ip = events[0].get("ipAddress") if st == 200 and isinstance(events, list) and events else None
    _ip_ok("gọi thẳng Keycloak kèm header giả: Keycloak bỏ header, ghi IP kết nối", ip, host_ip, gateway_ips)


def _data(body):
    try:
        return json.loads(body).get("data")
    except (ValueError, AttributeError):
        return None


def main():
    # Mọi Browser của mô-đun kiểm realm (kc.officer_start, kc.citizen_token...) và của tệp này dùng bản chờ 429. Đặt ở
    # main(), không đặt lúc nạp mô-đun: make gateway-route-test nạp tệp này và tự xử lý 429 theo X-Request-Id riêng.
    kc.Browser = RateLimitAwareBrowser
    print("Lệnh Compose: " + " ".join(COMPOSE))
    health()
    readyz()
    admin = kc.Admin()
    officer_id = None
    try:
        token, _, username = officer_token(admin)
        if token:
            claims = kc.jwt_parts(token)[1]
            officer_id = seed_officer(claims["sub"], username)
            check("thêm identity.officer giả lập với external_id = sub", bool(officer_id), officer_id)
        gateway_admin(token)
        sync_errors(token)
        system_admin_cannot_read_cases(token, officer_id)
        verification_code()
        citizen = citizen_sessions()
        case_and_upload(citizen)
        signer_bindings_match_ca()
        citizen_signer_identity(citizen)
        signed_case_flow(admin, citizen)
        client_ip(admin)
    finally:
        if officer_id:
            try:
                # Phiên identity-service ghi khi cán bộ gọi /admin/me; xoá trước bản ghi officer.
                psql(f"BEGIN; DELETE FROM identity.officer_session WHERE officer_id = '{officer_id}'; "
                     f"DELETE FROM identity.officer_role WHERE officer_id = '{officer_id}'; "
                     f"DELETE FROM identity.officer WHERE id = '{officer_id}'; COMMIT;")
            except RuntimeError as e:
                print(f"    cảnh báo: không xoá được officer giả lập {officer_id}: {e}")
        # Token quản trị mới (kc.Admin tự làm mới) để bước dọn không hỏng vì token cũ hết hạn (L12).
        for leftover in sorted(CREATED_OFFICER_USERS):
            delete_officer_user(admin, leftover)
        check("dọn: không sót tài khoản Keycloak tạm của lần chạy này trong realm officers",
              not CREATED_OFFICER_USERS, ", ".join(sorted(CREATED_OFFICER_USERS)))
    print(f"\nKết quả: {RESULTS['ĐẠT']} đạt, {RESULTS['LỖI']} lỗi, {RESULTS['CHƯA CÓ']} chưa có")
    return 1 if RESULTS["LỖI"] else 0


if __name__ == "__main__":
    sys.exit(main())
