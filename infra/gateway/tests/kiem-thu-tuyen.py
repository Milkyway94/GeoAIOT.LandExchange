#!/usr/bin/env python3
"""Kiểm tuyến của hai cụm gateway so với contracts/openapi trên hạ tầng v2 đang chạy (task T2.18, V2 L2, L3).

Chạy sau `make up-v2`: `make gateway-route-test` (biến COMPOSE là lệnh docker compose của dự án, Makefile đặt sẵn).
Cần python3 với PyYAML (đọc contracts/openapi/*.openapi.yaml và infra/gateway/apisix/apisix-*.yaml).

Cách kiểm: gửi yêu cầu THẬT tới APISIX (bộ định tuyến thật, không mô phỏng) cho mọi cặp đường dẫn + phương thức
của contracts/openapi, mỗi yêu cầu một X-Request-Id riêng, rồi đọc nhật ký truy cập của gateway (config.yaml:
route_id, upstream_addr, upstream_status) theo X-Request-Id:
  1. Cụm đúng: /admin/** vào gateway quản trị, đường dẫn khác vào gateway công khai. Gửi cùng đường dẫn sang
     cụm còn lại phải bị chính gateway trả 404 (route_id "-"), không có upstream. Ngoại lệ (T3.6): hai danh mục
     công khai /land-types, /admin-units phục vụ ở cả hai cụm (cổng quản trị đọc cùng nguồn), kiểm như tuyến
     công khai ở cả hai.
  2. Có tuyến khớp: route_id khác "-". 404 do gateway sinh (không tuyến nào khớp) là LỖI; 404 do service trả
     (upstream_status có giá trị, đối tượng giả không có) là bình thường.
  3. Đúng service đích: upstream_id của tuyến đã khớp (đọc từ apisix-*.yaml) là service khai đường dẫn đó trong
     contracts/openapi (tên tệp). Ngoại lệ có chủ đích: lớp tile có hàm MVT đi thẳng pg_tileserv (ADR-010).
     Yêu cầu tới được service thì upstream_addr phải là địa chỉ của container service đó.
  4. Đúng xác thực: đường dẫn công khai (security: []) không token vẫn tới service, không bị 401 ở gateway;
     đường dẫn cần token mà không token thì 401 ở gateway.

Token dùng:
  - Công dân: đăng nhập VNeID giả lập (vneid-gl-0001) như smoke-v2. Chỉ GET mang token thật (tới service).
    Phương thức ghi của công dân mang token không hợp lệ: gateway trả 401 sau khi khớp tuyến, nên kiểm được
    tuyến và service đích (qua route_id) mà không tạo dữ liệu (yêu cầu xoá tài khoản, đăng xuất...).
  - Cán bộ: tài khoản Keycloak tạm, bản ghi identity.officer giả lập KHÔNG có vai trò: phương thức ghi tới service
    và bị service từ chối 403 (không đổi dữ liệu). Xoá ở cuối.
Đối tượng trong đường dẫn là giá trị giả (UUID 0...ff, mã "kiem-thu") nên service trả 4xx là bình thường.

Kết quả: ĐẠT / LỖI / CHƯA CÓ (service chưa có trong Compose, ví dụ reporting-service: gateway trả 503, không
kiểm được địa chỉ đích, vẫn kiểm tuyến). Thoát 1 nếu có LỖI.
"""

import importlib.util
import json
import os
import re
import subprocess
import sys
import time
import urllib.parse
import uuid

sys.dont_write_bytecode = True
HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.abspath(os.path.join(HERE, "..", "..", ".."))

try:
    import yaml
except ImportError:
    print("Cần PyYAML (pip install pyyaml).")
    sys.exit(2)

_spec = importlib.util.spec_from_file_location("smoke", os.path.join(ROOT, "infra", "compose", "scripts", "smoke-v2.py"))
smoke = importlib.util.module_from_spec(_spec)
_spec.loader.exec_module(smoke)
kc = smoke.kc

OPENAPI_DIR = os.path.join(ROOT, "contracts", "openapi")
GATEWAY_DIR = os.path.join(ROOT, "infra", "gateway", "apisix")
METHODS = ("get", "post", "put", "patch", "delete")
SAFE = ("GET",)
# ADR-010: lớp tile có hàm MVT trong infra/geo-tile đi thẳng pg_tileserv, không qua service sở hữu.
TILE_DIRECT = {"/tiles/listings/{z}/{x}/{y}.mvt", "/tiles/admin-units/{z}/{x}/{y}.mvt",
               "/tiles/parcels/{z}/{x}/{y}.mvt"}
# Danh mục công khai mà cổng quản trị đọc cùng nguồn qua cụm quản trị (T3.6): phục vụ ở cả hai cụm, không token.
BOTH_CLUSTERS = {"/land-types", "/admin-units"}
# upstream_id trong apisix-*.yaml → dịch vụ Compose.
COMPOSE_SERVICE = {"geo-tile": "pg-tileserv", "keycloak": "keycloak"}
# Chờ tối đa khi gặp 429. Đủ cho cửa sổ 1 phút; tuyến cửa sổ 1 giờ (tải tệp, kết xuất) còn 429 sau lần gửi lại
# thì báo LỖI.
MAX_RETRY_AFTER = 61
GATEWAY_TOKENS = {"citizenToken", "officerToken"}
BAD_TOKEN = "kiem-thu-token-khong-hop-le"
# Giá trị giả cho tham số đường dẫn.
SAMPLE_ID = "00000000-0000-4000-8000-0000000000ff"
SAMPLES = {"z": "0", "x": "0", "y": "0", "parcel_code": "GL-000002", "version_no": "1",
           "verification_code": "SMOKE0000000000000000000", "type_a": "transfer", "type_b": "mortgage"}

RESULTS = {"ĐẠT": 0, "LỖI": 0, "CHƯA CÓ": 0}


def mark(state, name, detail=""):
    RESULTS[state] += 1
    print(f"[{state}] {name}" + (f" — {detail}" if detail else ""), flush=True)


def operations():
    """[(service, path, METHOD, anonymous)] từ contracts/openapi/*.openapi.yaml."""
    ops = []
    for name in sorted(os.listdir(OPENAPI_DIR)):
        if not name.endswith(".openapi.yaml"):
            continue
        service = name.split(".")[0]
        with open(os.path.join(OPENAPI_DIR, name), encoding="utf-8") as f:
            doc = yaml.safe_load(f)
        default = doc.get("security") or []
        for path, item in (doc.get("paths") or {}).items():
            for method in METHODS:
                op = item.get(method)
                if op is None:
                    continue
                security = op.get("security", default)
                # Gateway chỉ kiểm token của hai realm. security: [], phần tử {} (token tuỳ chọn) hoặc cách xác
                # thực khác (chữ ký webhook do integration-gateway kiểm) là công khai ở gateway.
                anonymous = security == [] or any(not set(s) & GATEWAY_TOKENS for s in security)
                ops.append((service, path, method.upper(), anonymous))
    return ops


def route_upstreams():
    """{'public'|'admin': {route_id: upstream_id}}."""
    out = {}
    for cluster in ("public", "admin"):
        with open(os.path.join(GATEWAY_DIR, f"apisix-{cluster}.yaml"), encoding="utf-8") as f:
            doc = yaml.safe_load(f)
        out[cluster] = {str(r["id"]): r.get("upstream_id") for r in doc.get("routes", [])}
    return out


def concrete(path):
    return "/api/v1" + re.sub(r"\{([^}]+)\}", lambda m: SAMPLES.get(m.group(1), SAMPLE_ID if "id" in m.group(1) else "kiem-thu"), path)


def send(base, method, url_path, token=None):
    """Gửi một yêu cầu. Gặp 429 (bộ đếm 300 mỗi phút mỗi IP của người đã đăng nhập, cửa sổ cố định) thì chờ
    Retry-After rồi gửi lại một lần với X-Request-Id mới: một lượt kiểm gửi khoảng 170 yêu cầu có token tới
    cụm quản trị, chạy hai lượt liền nhau thì vượt mức."""
    for attempt in range(2):
        rid = str(uuid.uuid4())
        headers = {"X-Request-Id": rid}
        data = None
        if token:
            headers["Authorization"] = "Bearer " + token
        if method not in SAFE:
            data = b"{}"
            headers["Content-Type"] = "application/json"
        st, hd, body = kc.Browser().request(method, base + url_path, data, headers)
        if st != 429 or attempt:
            return rid, st, body
        wait = min(int(hd.get("Retry-After") or 60), MAX_RETRY_AFTER)
        print(f"    429 ở {method} {url_path}: chờ {wait} giây theo Retry-After rồi gửi lại", flush=True)
        time.sleep(wait + 1)
    return rid, st, body


def service_ips():
    """{upstream_id: tập IP container} của mọi dịch vụ đang chạy."""
    ips = {}
    for upstream in set(route_upstreams()["public"].values()) | set(route_upstreams()["admin"].values()):
        svc = COMPOSE_SERVICE.get(upstream, upstream)
        cid = smoke.compose("ps", "-q", svc).stdout.strip()
        info = smoke._docker_json("inspect", cid) if cid else []
        nets = info[0]["NetworkSettings"]["Networks"] if info else {}
        ips[upstream] = {n.get("IPAddress") for n in nets.values()} - {None, ""}
    return ips


def access_logs(want, deadline=30):
    """Dòng nhật ký truy cập JSON của hai gateway theo request_id; chờ tới khi đủ (nhật ký ghi trễ)."""
    found = {}
    end = time.time() + deadline
    while True:
        for cluster in ("public", "admin"):
            r = smoke.compose("logs", "--no-log-prefix", "--since", "30m", f"gateway-{cluster}")
            for line in r.stdout.splitlines():
                line = line.strip()
                if not line.startswith("{") or '"request_id"' not in line:
                    continue
                try:
                    row = json.loads(line)
                except ValueError:
                    continue
                if row.get("request_id") in want:
                    found[row["request_id"]] = dict(row, cluster=cluster)
        if want <= set(found) or time.time() > end:
            return found
        time.sleep(2)


def citizen_token():
    """Token công dân vneid-gl-0001 qua identity-service (giống smoke-v2 mục 6)."""
    b = kc.Browser()
    st, _, body = b.request("GET", kc.GW_PUB + "/api/v1/auth/vneid/authorize-url?" +
                            urllib.parse.urlencode({"redirect_uri": kc.CITIZEN_REDIRECT}))
    data = smoke._data(body) or {}
    if st != 200 or not data.get("authorize_url"):
        return None, f"authorize-url {st} {body[:200]}"
    _, url, body, _ = b.follow("GET", data["authorize_url"], stop_prefix=kc.CITIZEN_WEB_PAGES)
    req_id = kc.input_value(body, "request_id")
    _, url, _, _ = b.follow("POST", kc.VNEID + "/authorize/decision", {
        "request_id": req_id or "", "sub": "vneid-gl-0001", "decision": "approve", "scenario": "normal"},
        stop_prefix=kc.CITIZEN_WEB_PAGES)
    q = kc.query_of(url)
    st, _, body = kc.Browser().request("POST", kc.GW_PUB + "/api/v1/auth/vneid/callback",
                                       json.dumps({"code": q.get("code"), "state": q.get("state")}).encode(),
                                       {"Content-Type": "application/json"})
    tokens = smoke._data(body) or {}
    return tokens.get("access_token"), f"callback {st}"


def plan(ops, citizen, officer):
    """Danh sách yêu cầu: (nhãn, cụm gửi, method, url, token, mong đợi)."""
    reqs = []
    for service, path, method, anonymous in ops:
        admin = path.startswith("/admin/")
        cluster = "admin" if admin else "public"
        other = "public" if admin else "admin"
        url = concrete(path)
        expected = "geo-tile" if path in TILE_DIRECT else service
        if anonymous:
            token, mode = None, "anonymous"
        elif admin:
            token, mode = (officer, "token") if officer else (BAD_TOKEN, "bad-token")
        elif method in SAFE:
            token, mode = citizen, "token"
        else:
            token, mode = BAD_TOKEN, "bad-token"
        label = f"{method} {path}"
        reqs.append({"label": label, "cluster": cluster, "method": method, "url": url, "token": token,
                     "mode": mode, "expected": expected, "service": service})
        if path in BOTH_CLUSTERS:
            reqs.append({"label": label, "cluster": other, "method": method, "url": url, "token": None,
                         "mode": "anonymous", "expected": expected, "service": service})
            continue
        reqs.append({"label": label, "cluster": other, "method": method, "url": url, "token": None,
                     "mode": "wrong-cluster", "expected": None, "service": service})
    return reqs


def evaluate(req, row, routes, ips):
    label = f"{req['label']} → gateway {req['cluster']}"
    if row is None:
        mark("LỖI", label, f"không thấy dòng nhật ký của request_id (HTTP {req['status']})")
        return
    route = row.get("route_id") or "-"
    upstream_status = row.get("upstream_status") or ""
    if req["mode"] == "wrong-cluster":
        ok = route == "-" and req["status"] == 404 and not upstream_status
        mark("ĐẠT" if ok else "LỖI", label + " (sai cụm)", f"HTTP {req['status']}, route {route}"
             + ("" if ok else ", phải là 404 của gateway"))
        return
    if req["status"] == 429:
        mark("LỖI", label, f"HTTP 429 (giới hạn tần suất), route {route}: chạy lại sau cửa sổ đếm")
        return
    if route == "-":
        mark("LỖI", label, f"HTTP {req['status']}: gateway không có tuyến khớp")
        return
    upstream = routes[req["cluster"]].get(route)
    if upstream != req["expected"]:
        mark("LỖI", label, f"tuyến {route} đi tới {upstream}, đường dẫn thuộc {req['expected']} "
             f"(HTTP {req['status']}, upstream_status {upstream_status or '-'})")
        return
    detail = f"tuyến {route} → {upstream}, HTTP {req['status']}"
    if req["mode"] == "bad-token":
        ok = req["status"] == 401 and not upstream_status
        mark("ĐẠT" if ok else "LỖI", label, detail + ("" if ok else ", token sai phải bị 401 ở gateway"))
        return
    if not upstream_status:
        if not ips.get(upstream):
            mark("CHƯA CÓ", label, detail + f": {upstream} chưa chạy trong Compose, không kiểm được địa chỉ đích")
            return
        why = " (gateway trả 401" + (": đường dẫn công khai không được đòi token)" if req["mode"] == "anonymous" else ")")
        mark("LỖI", label, detail + ": không tới được service" + (why if req["status"] == 401 else ""))
        return
    addr = (row.get("upstream_addr") or "").split(",")[-1].strip().rsplit(":", 1)[0]
    if addr not in ips.get(upstream, set()):
        mark("LỖI", label, detail + f": upstream_addr {addr} không phải container {upstream} {sorted(ips.get(upstream, []))}")
        return
    mark("ĐẠT", label, detail + f", service trả {upstream_status}")


def main():
    print("Lệnh Compose: " + " ".join(smoke.COMPOSE))
    ops = operations()
    routes = route_upstreams()
    ips = service_ips()
    print(f"OpenAPI: {len(ops)} cặp đường dẫn + phương thức")
    citizen, note = citizen_token()
    if not citizen:
        mark("LỖI", "token công dân (vneid-gl-0001) qua identity-service", note)
        return 1
    admin = kc.Admin()
    officer, user_id, username = smoke.officer_token(admin)
    officer_id = None
    try:
        if officer:
            officer_id = smoke.seed_officer(kc.jwt_parts(officer)[1]["sub"], username)
        else:
            # Thường do giới hạn đăng nhập cán bộ (20 mỗi 15 phút). Vẫn kiểm tuyến /admin bằng token hỏng:
            # gateway trả 401 sau khi khớp tuyến, route_id cho biết service đích; không kiểm được địa chỉ đích.
            mark("LỖI", "token cán bộ tạm qua gateway quản trị", "kiểm tiếp tuyến /admin bằng token hỏng")
        print("\n== Gửi yêu cầu tới hai gateway")
        reqs = plan(ops, citizen, officer)
        base = {"public": kc.GW_PUB, "admin": kc.GW_ADM}
        for req in reqs:
            req["rid"], req["status"], _ = send(base[req["cluster"]], req["method"], req["url"], req["token"])
        rows = access_logs({r["rid"] for r in reqs})
        print(f"\n== Đối chiếu nhật ký truy cập ({len(rows)}/{len(reqs)} dòng)")
        for req in reqs:
            evaluate(req, rows.get(req["rid"]), routes, ips)
    finally:
        if officer_id:
            smoke.psql(f"BEGIN; DELETE FROM identity.officer_session WHERE officer_id = '{officer_id}'; "
                       f"DELETE FROM identity.officer_role WHERE officer_id = '{officer_id}'; "
                       f"DELETE FROM identity.officer WHERE id = '{officer_id}'; COMMIT;")
        if user_id:
            admin.call("DELETE", f"/officers/users/{user_id}")
        print("\n    dọn: xoá tài khoản Keycloak và bản ghi officer tạm của lần chạy này")
    print(f"\nKết quả: {RESULTS['ĐẠT']} đạt, {RESULTS['LỖI']} lỗi, {RESULTS['CHƯA CÓ']} chưa có")
    return 1 if RESULTS["LỖI"] else 0


if __name__ == "__main__":
    sys.exit(main())
