#!/usr/bin/env python3
"""Nạp và phát hành mẫu thông báo khởi tạo cho cụm Compose MÁY PHÁT TRIỂN (task T4.25, V4 lần 1 G-02).

Chỉ dùng cho hồ sơ v2 của infra/compose (GDDD_ENV=dev). Không dùng cho staging, prod: ở đó lãnh đạo phát hành
từng mẫu trên màn A-15 sau khi đọc nội dung (services-go/notification/README.md, "Nạp mẫu khởi tạo").

Hai bước, đúng như README của notification-service, giữ luật hai người (QT-TP2, PUBLISH_SELF_APPROVAL_FORBIDDEN):
  1. Soạn: `notification-service -seed-templates -seed-drafted-by <GL 02>` chạy trong container dùng một lần của
     chính ảnh notification-service. Bản nháp v1 của tám mẫu ghi người soạn là cán bộ dev seed GL 02 (DỮ LIỆU GIẢ
     LẬP). Chạy lại không đổi gì (README).
  2. Phát hành: cán bộ dev seed GL 04 (unit_leader, có template.publish; khác người soạn) gọi API thật
     POST /api/v1/admin/templates/{code}/drafts/{draft_id}/publish qua gateway quản trị. Service ghi
     audit.entry_recorded như mọi lần phát hành; không đi tắt bằng SQL, không có cờ bỏ luật hai người.
     GL 04 không có tài khoản Keycloak (AC-069): như make smoke-v2, tạo tài khoản Keycloak tạm, gắn tạm
     external_id của GL 04, xong thì trả giá trị giữ chỗ và xoá tài khoản tạm.
     Chỉ phát hành bản nháp đang mở do GL 02 soạn (bản nháp khởi tạo); bản nháp của người khác giữ nguyên.

Gọi từ Makefile (make up-v2, make seed-templates-dev) với biến COMPOSE là lệnh docker compose của dự án.
Thoát 1 nếu bước nào lỗi.
"""

import importlib.util
import json
import os
import subprocess
import sys

sys.dont_write_bytecode = True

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

_spec = importlib.util.spec_from_file_location("smoke", os.path.join(HERE, "smoke-v2.py"))
smoke = importlib.util.module_from_spec(_spec)
_spec.loader.exec_module(smoke)
kc = smoke.kc

# Cán bộ dev seed (infra/compose/gia-lap/du-lieu-gia-lap.sql), DỮ LIỆU GIẢ LẬP.
DRAFTER_ID = "00000000-0000-4000-8000-0000000b0002"  # GL 02, người soạn bản nháp khởi tạo
PUBLISHER_ID = "00000000-0000-4000-8000-0000000b0004"  # GL 04, unit_leader toàn thành phố, phát hành
SERVICE = "notification-service"
PAGE_SIZE = 100
PUBLISH_NOTE = "Phát hành mẫu khởi tạo của cụm máy phát triển (DỮ LIỆU GIẢ LẬP, make up-v2)"
ADMIN_API = kc.GW_ADM + "/api/v1/admin"


def require_dev():
    """Từ chối chạy nếu notification-service của dự án Compose không ở GDDD_ENV=dev."""
    r = smoke.compose("config", "--format", "json", SERVICE)
    if r.returncode != 0:
        raise SystemExit(f"Không đọc được cấu hình Compose: {r.stderr.strip()[:300]}")
    env = json.loads(r.stdout)["services"][SERVICE].get("environment") or {}
    if env.get("GDDD_ENV") != "dev":
        raise SystemExit(f"Chỉ chạy trên cụm máy phát triển (GDDD_ENV=dev), gặp GDDD_ENV={env.get('GDDD_ENV')!r}.")


def seed_drafts():
    print("== 1. Soạn bản nháp khởi tạo (notification-service -seed-templates)", flush=True)
    r = subprocess.run(smoke.COMPOSE + ["run", "--rm", "--no-deps", "-T", SERVICE, "-seed-templates",
                                        "-seed-drafted-by", DRAFTER_ID],
                       cwd=ROOT, stdout=subprocess.PIPE, stderr=subprocess.PIPE, universal_newlines=True, encoding="utf-8", errors="replace", timeout=300)
    print((r.stdout + r.stderr).strip()[-2000:])
    if r.returncode != 0:
        raise SystemExit(f"-seed-templates thoát mã {r.returncode}.")


def list_templates(token):
    st, _, js = smoke._json("GET", f"{ADMIN_API}/templates?page=1&page_size={PAGE_SIZE}", token)
    if st != 200 or not isinstance(js, dict):
        raise RuntimeError(f"GET /admin/templates trả {st} {str(js)[:300]}")
    return js.get("data") or []


def draft_author(token, code, draft_id):
    """drafted_by.id của bản nháp draft_id. drafted_by ở danh sách là của phiên bản ĐANG PHÁT HÀNH (rỗng khi chưa
    phát hành), nên đọc lịch sử phiên bản ở endpoint chi tiết."""
    st, _, js = smoke._json("GET", f"{ADMIN_API}/templates/{code}", token)
    if st != 200 or not isinstance(js, dict):
        raise RuntimeError(f"GET /admin/templates/{code} trả {st} {str(js)[:300]}")
    for v in (js.get("data") or {}).get("versions") or []:
        if v.get("id") == draft_id:
            return (v.get("drafted_by") or {}).get("id")
    return None


def publish_drafts(token):
    published, failed = 0, 0
    for t in list_templates(token):
        draft_id = t.get("open_draft_id")
        if not draft_id or draft_author(token, t["code"], draft_id) != DRAFTER_ID:
            continue
        st, _, js = smoke._json("POST", f"{ADMIN_API}/templates/{t['code']}/drafts/{draft_id}/publish", token,
                                {"publish_note": PUBLISH_NOTE})
        ok = smoke.check(f"phát hành mẫu {t['code']} (GL 04, người soạn GL 02)", st == 200, f"{st} {str(js)[:200]}")
        published += ok
        failed += not ok
    return published, failed


def summary(token):
    rows = list_templates(token)
    live = [t["code"] for t in rows if t.get("published_version_no")]
    print(f"Mẫu thông báo: {len(rows)} mẫu, {len(live)} mẫu có phiên bản phát hành: {', '.join(sorted(live))}")
    return smoke.check("mọi mẫu thông báo có phiên bản phát hành", bool(rows) and len(live) == len(rows),
                       f"{len(live)}/{len(rows)}")


def main():
    print("Lệnh Compose: " + " ".join(smoke.COMPOSE))
    require_dev()
    seed_drafts()
    kc.Browser = smoke.RateLimitAwareBrowser
    admin = kc.Admin()
    placeholder = smoke.psql(f"SELECT external_id FROM identity.officer WHERE id = '{PUBLISHER_ID}';")
    if not placeholder:
        raise SystemExit("Không thấy cán bộ dev seed GL 04 trong identity.officer.")
    token, user_id, _ = smoke.officer_token(admin, "== 2. Cán bộ dev seed GL 04: đăng nhập (tài khoản Keycloak tạm)",
                                            "nap-mau-")
    linked = False
    try:
        if not token:
            raise SystemExit("Không lấy được token cán bộ tạm.")
        sub = kc.jwt_parts(token)[1]["sub"]
        # DỮ LIỆU GIẢ LẬP: gắn tạm external_id của GL 04 với tài khoản Keycloak tạm, trả lại ở finally.
        smoke.psql(f"UPDATE identity.officer SET external_id = '{sub}' WHERE id = '{PUBLISHER_ID}';")
        linked = True
        # Phiên cán bộ ở identity-service mở ở GET /admin/me; gọi API khác trước là 401.
        st, _, js = smoke._json("GET", f"{ADMIN_API}/me", token)
        if not smoke.check("GET /api/v1/admin/me 200 (cán bộ GL 04, mở phiên)", st == 200, f"{st} {str(js)[:200]}"):
            raise SystemExit(1)
        print("\n== 3. Phát hành bản nháp khởi tạo", flush=True)
        published, failed = publish_drafts(token)
        print(f"Đã phát hành {published} bản nháp, {failed} lỗi.")
        summary(token)
    finally:
        if linked:
            try:
                smoke.psql(f"BEGIN; DELETE FROM identity.officer_session WHERE officer_id = '{PUBLISHER_ID}'; "
                           f"UPDATE identity.officer SET external_id = '{placeholder}' WHERE id = '{PUBLISHER_ID}'; "
                           "COMMIT;")
            except RuntimeError as e:
                print(f"    cảnh báo: không trả external_id giữ chỗ cho cán bộ dev seed GL 04: {e}")
        for leftover in sorted(smoke.CREATED_OFFICER_USERS | ({user_id} if user_id else set())):
            smoke.delete_officer_user(admin, leftover)
    print(f"\nKết quả: {smoke.RESULTS['ĐẠT']} đạt, {smoke.RESULTS['LỖI']} lỗi")
    return 1 if smoke.RESULTS["LỖI"] else 0


if __name__ == "__main__":
    sys.exit(main())
