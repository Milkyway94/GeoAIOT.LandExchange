#!/usr/bin/env python3
"""Kiểm khói cổng web sau gateway (task T2.23, V2 lần 4 L11). Chỉ thư viện chuẩn Python.

Chạy sau `make up-v2`: `make web-smoke`. Gateway là ingress cùng nguồn của web (docs/02 mục 2.1):
  1. Gateway công khai: GET / trả trang cổng công dân (HTML của citizen-web), tài nguyên /_next/static/... 200,
     GET /dang-nhap 200 và có liên kết tuyệt đối tới cổng quản trị (<KC_ADMIN_WEB_ORIGIN>/admin, T2.24); trang web mang CSP của web (không phải CSP "default-src 'none'" của API), X-Frame-Options
     DENY; trang không tồn tại là 404 HTML của web.
  2. Cùng nguồn: GET /api/v1/listings 200 JSON trên đúng origin của trang; 404 của /api/** vẫn là 404 JSON do gateway
     sinh (tuyến web không nuốt đường API); /realms/officers/** không có trên gateway công khai.
  3. Cổng quản trị KHÔNG truy cập được qua gateway công khai: /admin, /admin/... là 404 JSON của gateway.
  4. Gateway quản trị: GET /admin trả trang cổng quản trị (HTML của admin-web), /_next/static/... 200, / chuyển về
     /admin; /api/v1/admin/me không token 401 JSON của gateway.
  5. Header proxy giả của client bị gateway ghi đè (T2.23 theo T2.13f, web/src/lib/publicOrigin.ts): gửi
     X-Forwarded-Host: evil.example, X-Forwarded-Proto: https qua gateway thì chuyển hướng của web vẫn về đúng host
     trình duyệt gọi (http://localhost:<cổng gateway>); POST /dang-nhap/phien với Origin evil.example kèm
     X-Forwarded-Host evil.example bị web từ chối 403, cùng nguồn thật thì qua bước kiểm nguồn (400 vì thân rỗng).
Thoát 1 nếu có LỖI.
"""

import html
import importlib.util
import json
import os
import re
import sys
import urllib.parse

sys.dont_write_bytecode = True
HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.abspath(os.path.join(HERE, "..", "..", ".."))

_spec = importlib.util.spec_from_file_location("kc", os.path.join(ROOT, "infra", "keycloak", "tests", "kiem-thu-realm.py"))
kc = importlib.util.module_from_spec(_spec)
_spec.loader.exec_module(kc)

API_CSP = "default-src 'none'; frame-ancestors 'none'"
STATIC_RE = re.compile(r'(/_next/static/[^"\'\s<>]+\.js)')
TITLE_RE = re.compile(r"<title>([^<]*)</title>", re.I)
# Thẻ <a> của liên kết cổng quản trị trên trang đăng nhập công dân (web/src/features/login/LoginPage.tsx).
ADMIN_LINK_RE = re.compile(r'<a href="([^"]+)" class="l-note__link"')
# Tiêu đề trang (web/src/app/layout.tsx và trang con): chuỗi hiển thị của web, đọc để phân biệt hai cổng.
CITIZEN_MARK = "Sàn giao dịch đất đai"
RESULTS = {"ĐẠT": 0, "LỖI": 0}


def check(name, ok, detail=""):
    RESULTS["ĐẠT" if ok else "LỖI"] += 1
    print(f"[{'ĐẠT' if ok else 'LỖI'}] {name}" + (f" — {detail}" if detail else ""), flush=True)
    return ok


def get(url, headers=None):
    st, hd, body = kc.Browser().request("GET", url, None, headers or {})
    return st, hd, body


SPOOF = {"X-Forwarded-Host": "evil.example", "X-Forwarded-Proto": "https", "X-Forwarded-Port": "443",
         "Forwarded": "host=evil.example;proto=https"}


def title(body):
    m = TITLE_RE.search(body)
    return m.group(1).strip() if m else ""


def error_code(body):
    try:
        return (json.loads(body).get("error") or {}).get("code")
    except (ValueError, AttributeError):
        return None


def is_html(hd):
    return "text/html" in (hd.get("Content-Type") or "")


def web_page_headers(label, hd):
    csp = hd.get("Content-Security-Policy") or ""
    check(f"{label}: CSP của trang web (không phải CSP API), có frame-ancestors 'none'",
          csp != API_CSP and "default-src 'self'" in csp and "frame-ancestors 'none'" in csp, csp[:120])
    check(f"{label}: X-Frame-Options DENY, nosniff", hd.get("X-Frame-Options") == "DENY"
          and hd.get("X-Content-Type-Options") == "nosniff", f"{hd.get('X-Frame-Options')} {hd.get('X-Content-Type-Options')}")


def static_asset(label, base, body):
    m = STATIC_RE.search(body)
    if not check(f"{label}: trang có tài nguyên /_next/static/", bool(m)):
        return
    st, hd, _ = get(base + m.group(1))
    check(f"{label}: GET {m.group(1)[:70]} 200, JavaScript", st == 200 and "javascript" in (hd.get("Content-Type") or ""),
          f"{st} {hd.get('Content-Type')}")


def gateway_404(label, url):
    st, hd, body = get(url)
    check(f"{label}: 404 NOT_FOUND JSON do gateway sinh, CSP API", st == 404 and error_code(body) == "NOT_FOUND"
          and hd.get("Content-Security-Policy") == API_CSP, f"{st} {hd.get('Content-Type')} {body[:100]}")


def public_gateway():
    base = kc.GW_PUB
    print(f"== 1. Gateway công khai {base}: cổng công dân cùng nguồn")
    st, hd, body = get(base + "/")
    check("GET / 200, HTML trang cổng công dân", st == 200 and is_html(hd) and CITIZEN_MARK in title(body),
          f"{st} {hd.get('Content-Type')} title={title(body)!r}")
    web_page_headers("GET /", hd)
    static_asset("GET /", base, body)
    st, hd, body = get(base + "/dang-nhap")
    check("GET /dang-nhap 200, HTML", st == 200 and is_html(hd), f"{st} title={title(body)!r}")
    web_page_headers("GET /dang-nhap", hd)
    # T2.13g, T2.24: citizen-web build với NEXT_PUBLIC_ADMIN_PORTAL_URL = <origin gateway quản trị>/admin.
    hrefs = [html.unescape(h) for h in ADMIN_LINK_RE.findall(body)]
    want = kc.OFFICER_REDIRECT
    check(f"GET /dang-nhap: liên kết \"cổng quản trị nội bộ\" là URL tuyệt đối {want}", want in hrefs, str(hrefs))
    check("GET /dang-nhap: không có liên kết tương đối /admin (404 trên gateway công khai)",
          not re.search(r'href="/admin[/"?#]', body))
    st, hd, body = get(base + "/trang-khong-ton-tai-kiem-khoi")
    check("trang không tồn tại: 404 HTML của citizen-web (không đổi sang vỏ lỗi JSON)", st == 404 and is_html(hd),
          f"{st} {hd.get('Content-Type')}")

    print(f"\n== 2. API cùng nguồn {base}/api/v1")
    st, hd, body = get(base + "/api/v1/listings", {"Origin": base})
    data = None
    try:
        data = json.loads(body).get("data")
    except (ValueError, AttributeError):
        pass
    check("GET /api/v1/listings cùng origin 200 JSON", st == 200 and isinstance(data, list), f"{st} {body[:120]}")
    gateway_404("GET /api/v1/khong-ton-tai", base + "/api/v1/khong-ton-tai")
    gateway_404("GET /api/v1/admin/me trên gateway công khai", base + "/api/v1/admin/me")
    gateway_404("GET /realms/officers/... trên gateway công khai",
                base + "/realms/officers/protocol/openid-connect/certs")

    print("\n== 3. Cổng quản trị không có trên gateway công khai")
    for path in ("/admin", "/admin/", "/admin/ho-so"):
        gateway_404(f"GET {path} trên gateway công khai", base + path)


def admin_gateway():
    base = kc.GW_ADM
    print(f"\n== 4. Gateway quản trị {base}: cổng quản trị cùng nguồn")
    st, hd, body = get(base + "/admin")
    check("GET /admin 200, HTML trang cổng quản trị", st == 200 and is_html(hd) and "/admin" in body,
          f"{st} {hd.get('Content-Type')} title={title(body)!r}")
    web_page_headers("GET /admin", hd)
    static_asset("GET /admin", base, body)
    st, hd, _ = get(base + "/")
    loc = urllib.parse.urlsplit(hd.get("Location") or "").path
    check("GET / chuyển về /admin (admin-web chỉ phục vụ /admin)", st in (302, 307, 308) and loc == "/admin",
          f"{st} {hd.get('Location')}")
    st, hd, body = get(base + "/api/v1/admin/me")
    check("GET /api/v1/admin/me không token: 401 AUTH_REQUIRED JSON của gateway",
          st == 401 and error_code(body) == "AUTH_REQUIRED", f"{st} {body[:100]}")
    gateway_404("GET /api/v1/listings trên gateway quản trị", base + "/api/v1/listings")


def spoofed_forwarded_headers():
    print("\n== 5. Header X-Forwarded-* giả của client bị gateway ghi đè")
    st, hd, _ = get(kc.GW_PUB + "/tong-quan", SPOOF)
    loc = hd.get("Location") or ""
    check("cổng công dân: /tong-quan chưa đăng nhập chuyển về /dang-nhap trên đúng host thật",
          st in (302, 307, 308) and loc.startswith(kc.GW_PUB + "/dang-nhap"), f"{st} {loc}")
    st, hd, _ = get(kc.GW_ADM + "/", SPOOF)
    loc = hd.get("Location") or ""
    check("cổng quản trị: / chuyển về /admin trên đúng host thật", st in (302, 307, 308)
          and loc == kc.GW_ADM + "/admin", f"{st} {loc}")
    headers = dict(SPOOF, Origin="http://evil.example", **{"Content-Type": "application/json"})
    st, _, body = kc.Browser().request("POST", kc.GW_PUB + "/dang-nhap/phien", b"{}", headers)
    check("POST /dang-nhap/phien từ nguồn evil.example (kèm X-Forwarded-Host giả): 403", st == 403, f"{st} {body[:100]}")
    st, _, body = kc.Browser().request("POST", kc.GW_PUB + "/dang-nhap/phien", b"{}",
                                       {"Origin": kc.GW_PUB, "Content-Type": "application/json"})
    check("POST /dang-nhap/phien cùng nguồn thật: qua kiểm nguồn (400 VALIDATION_FAILED vì token rỗng)",
          st == 400 and error_code(body) == "VALIDATION_FAILED", f"{st} {body[:100]}")


def main():
    public_gateway()
    admin_gateway()
    spoofed_forwarded_headers()
    print(f"\nKết quả: {RESULTS['ĐẠT']} đạt, {RESULTS['LỖI']} lỗi")
    return 1 if RESULTS["LỖI"] else 0


if __name__ == "__main__":
    sys.exit(main())
