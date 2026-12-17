#!/usr/bin/env python3
"""Kiểm tĩnh tuyến của hai cụm APISIX so với bảng định tuyến docs/04 mục 1.9 và contracts/openapi (task T4.25,
V4 lần 1 L2). Không cần cụm đang chạy; chạy trong `make check`.

Bổ sung cho `make gateway-route-test` (kiem-thu-tuyen.py, gửi yêu cầu thật tới APISIX trên hạ tầng v2): bản tĩnh
này bắt lỗi thiếu tuyến ngay khi sửa hợp đồng hay cấu hình, không chờ dựng cụm.

Mô phỏng bộ định tuyến radixtree_uri_with_parameter của APISIX ở mức đủ cho cấu hình của kho:
  - uri không có "*" hay ":" là khớp đúng; khớp đúng được xét trước;
  - "/a/b/*" khớp mọi đường bắt đầu bằng "/a/b/"; ":ten" khớp một đoạn đường dẫn;
  - tuyến khớp tiền tố: tiền tố chữ dài trước rồi priority, và priority trước rồi tiền tố dài, phải ra cùng tuyến
    (khác nhau thì báo lỗi, vì kết quả phụ thuộc chi tiết bộ định tuyến);
  - lọc theo methods và vars dạng ["uri", "~~", re] / ["uri", "!", "~~", re].

Kiểm:
  1. Mỗi cặp đường dẫn + phương thức của contracts/openapi/<service>.openapi.yaml khớp tuyến ở đúng cụm (đường
     /admin/** ở cụm quản trị, còn lại ở cụm công khai; /land-types, /admin-units ở cả hai) và tuyến đó tới đúng
     <service> (ba lớp tile có hàm MVT tới pg_tileserv, ADR-010). Ở cụm còn lại không tuyến nào khớp.
  2. Mỗi mẫu đường dẫn của bảng 1.9 có ít nhất một tuyến ở đúng cụm, tới đúng service, nằm trong phạm vi mẫu.
  3. Đường dẫn mẫu (gốc của mẫu và một đoạn con), phương thức GET, nếu khớp tuyến thì tuyến đó tới service của mẫu cụ thể nhất
     trong bảng 1.9 chứa đường dẫn ấy (không chuyển nhầm service).
  4. Cụm công khai không khai đường dẫn /api/v1/admin/** (docs/04 mục 1.9).
Thoát 1 nếu có lỗi.
"""

import os
import re
import sys

sys.dont_write_bytecode = True
HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.abspath(os.path.join(HERE, "..", "..", ".."))

try:
    import yaml
except ImportError:
    print("Cần PyYAML (pip install pyyaml).")
    sys.exit(2)

DOC_04 = os.path.join(ROOT, "docs", "04-api.md")
OPENAPI_DIR = os.path.join(ROOT, "contracts", "openapi")
GATEWAY_DIR = os.path.join(ROOT, "infra", "gateway", "apisix")
API_PREFIX = "/api/v1"
METHODS = ("get", "post", "put", "patch", "delete")
SERVICES = {"identity-service", "land-parcel-service", "transaction-service", "pricing-service",
            "blockchain-service", "notification-service", "reporting-service", "document-service",
            "integration-gateway"}
# ADR-010: lớp tile có hàm MVT đi thẳng pg_tileserv (upstream geo-tile), không qua service sở hữu.
TILE_DIRECT_PREFIXES = ("/tiles/listings/", "/tiles/admin-units/", "/tiles/parcels/")
TILE_UPSTREAM = "geo-tile"
# Danh mục công khai phục vụ ở cả hai cụm (T3.6, docs/04 mục 1.9 "Ngoại lệ định tuyến của cụm quản trị").
BOTH_CLUSTERS = {"/land-types", "/admin-units"}
SAMPLE_SEGMENT = "kiem-thu"
SAMPLE_TILE = "0/0/0.mvt"
# Kiểm 3 chỉ dùng GET. Phương thức không có trong hợp đồng có thể rơi sang tuyến bắt rộng hơn của service khác
# (ví dụ PUT /me/receipts tới citizen-identity); service đó trả 404/405, không lộ dữ liệu. Phương thức có trong
# hợp đồng đã kiểm đủ ở kiểm 1.
PROBE_METHOD = "GET"

ERRORS = []


def fail(msg):
    ERRORS.append(msg)
    print("[LỖI] " + msg)


# ---------------------------------------------------------------- bộ định tuyến mô phỏng


def load_routes(cluster):
    with open(os.path.join(GATEWAY_DIR, f"apisix-{cluster}.yaml"), encoding="utf-8") as f:
        doc = yaml.safe_load(f)
    routes = []
    for r in doc.get("routes", []):
        uris = r.get("uris") or [r["uri"]]
        routes.append({
            "id": str(r["id"]),
            "uris": uris,
            "methods": set(r.get("methods") or []),
            "priority": int(r.get("priority", 0)),
            "vars": r.get("vars") or [],
            "upstream": r.get("upstream_id"),
        })
    return routes


def literal_prefix(uri):
    cut = len(uri)
    for ch in ("*", ":"):
        i = uri.find(ch)
        if i >= 0:
            cut = min(cut, i)
    return uri[:cut]


def uri_matches(uri, path):
    if "*" not in uri and ":" not in uri:
        return uri == path
    rx = ""
    for part in re.split(r"(\*|:[A-Za-z_][A-Za-z0-9_]*)", uri):
        if part == "*":
            rx += ".*"
        elif part.startswith(":") and len(part) > 1:
            rx += "[^/]+"
        else:
            rx += re.escape(part)
    return re.fullmatch(rx, path) is not None


def vars_pass(route, path):
    for expr in route["vars"]:
        if len(expr) == 3 and expr[0] == "uri" and expr[1] == "~~":
            if not re.search(expr[2], path):
                return False
        elif len(expr) == 4 and expr[0] == "uri" and expr[1] == "!" and expr[2] == "~~":
            if re.search(expr[3], path):
                return False
        else:
            raise SystemExit(f"vars chưa hỗ trợ trong mô phỏng: {route['id']} {expr}")
    return True


def _first(ordered, path, method):
    for r in ordered:
        if r["methods"] and method not in r["methods"]:
            continue
        if not vars_pass(r, path):
            continue
        return r
    return None


def match(routes, path, method):
    """Tuyến APISIX khớp (path, method), hoặc None (gateway trả 404).

    Giữa các tuyến khớp tiền tố, thứ tự "tiền tố dài trước rồi priority" và "priority trước rồi tiền tố dài"
    (infra/gateway/README.md) phải cho cùng một tuyến; khác nhau là cấu hình phụ thuộc chi tiết bộ định tuyến, báo lỗi.
    """
    exact, prefix = [], []
    for r in routes:
        for uri in r["uris"]:
            if not uri_matches(uri, path):
                continue
            if "*" in uri or ":" in uri:
                prefix.append((len(literal_prefix(uri)), r["priority"], r))
            else:
                exact.append((r["priority"], r))
    head = [r for _, r in sorted(exact, key=lambda t: -t[0])]
    by_length = _first(head + [r for _, _, r in sorted(prefix, key=lambda t: (-t[0], -t[1]))], path, method)
    by_priority = _first(head + [r for _, _, r in sorted(prefix, key=lambda t: (-t[1], -t[0]))], path, method)
    if by_length is not by_priority:
        fail(f"{method} {path}: tuyến khớp phụ thuộc thứ tự priority/tiền tố "
             f"({by_length and by_length['id']} hay {by_priority and by_priority['id']}); đặt priority rõ ràng")
    return by_length


# ---------------------------------------------------------------- nguồn: OpenAPI và bảng 1.9


def openapi_operations():
    ops = []
    for name in sorted(os.listdir(OPENAPI_DIR)):
        if not name.endswith(".openapi.yaml"):
            continue
        service = name.split(".")[0]
        with open(os.path.join(OPENAPI_DIR, name), encoding="utf-8") as f:
            doc = yaml.safe_load(f)
        for path, item in (doc.get("paths") or {}).items():
            for method in METHODS:
                if item.get(method) is not None:
                    ops.append((service, path, method.upper()))
    return ops


def routing_table():
    """[(mẫu, service)] từ bảng định tuyến docs/04 mục 1.9."""
    with open(DOC_04, encoding="utf-8") as f:
        text = f.read()
    start = text.find("### 1.9 ")
    if start < 0:
        raise SystemExit("Không thấy mục 1.9 trong docs/04-api.md.")
    end = text.find("\n## ", start)
    section = text[start:end if end > 0 else len(text)]
    rows = []
    for line in section.splitlines():
        if not line.startswith("| `/"):
            continue
        cells = [c.strip() for c in line.strip().strip("|").split("|")]
        if len(cells) < 2:
            continue
        service = cells[1].strip("`")
        if service not in SERVICES:
            continue
        for pattern in re.findall(r"`(/[^`]*)`", cells[0]):
            rows.append((pattern, service))
    if not rows:
        raise SystemExit("Không đọc được dòng nào của bảng định tuyến mục 1.9.")
    return rows


def pattern_regex(pattern):
    base = pattern[:-3] if pattern.endswith("/**") else pattern
    rx = re.sub(r"\\\{[^}]+\\\}", "[^/]+", re.escape(base))
    if pattern.endswith("/**"):
        rx += "(/.*)?"
    return re.compile(rx)


def specificity(pattern):
    return len(re.sub(r"\{[^}]+\}", "", pattern.replace("/**", "")))


def owner(table, path):
    """Service của mẫu cụ thể nhất trong bảng chứa path (path không có tiền tố /api/v1), hoặc None."""
    best = None
    for pattern, service in table:
        if pattern_regex(pattern).fullmatch(path):
            if best is None or specificity(pattern) > specificity(best[0]):
                best = (pattern, service)
    return best


def cluster_of(path):
    return "admin" if path.startswith("/admin/") else "public"


def expected_upstream(path, service):
    return TILE_UPSTREAM if path.startswith(TILE_DIRECT_PREFIXES) else service


def concrete(path):
    return API_PREFIX + re.sub(r"\{[^}]+\}", SAMPLE_SEGMENT, path)


# ---------------------------------------------------------------- bốn nhóm kiểm


def check_openapi(routes, ops):
    count = 0
    for service, path, method in ops:
        count += 1
        clusters = ("public", "admin") if path in BOTH_CLUSTERS else (cluster_of(path),)
        want = expected_upstream(path, service)
        url = concrete(path)
        if path.startswith(TILE_DIRECT_PREFIXES):
            url = API_PREFIX + re.sub(r"\{z\}/\{x\}/\{y\}\.mvt$", SAMPLE_TILE, path)
        for cluster in clusters:
            r = match(routes[cluster], url, method)
            if r is None:
                fail(f"{method} {path} ({service}): cụm {cluster} không có tuyến khớp (gateway trả 404)")
            elif r["upstream"] != want:
                fail(f"{method} {path} ({service}): cụm {cluster} tuyến {r['id']} tới {r['upstream']}, cần {want}")
        if path not in BOTH_CLUSTERS:
            other = "public" if clusters[0] == "admin" else "admin"
            r = match(routes[other], url, method)
            if r is not None:
                fail(f"{method} {path}: cụm {other} không được khớp, đang khớp tuyến {r['id']}")
    return count


def check_table_coverage(routes, table):
    for pattern, service in table:
        cluster = cluster_of(pattern)
        base = pattern[:-3] if pattern.endswith("/**") else pattern
        scope = API_PREFIX + re.sub(r"\{[^}]+\}.*$", "", base)
        want = expected_upstream(base + "/", service) if pattern.endswith("/**") else service
        sample = concrete(base)

        def in_scope(uri):
            return (literal_prefix(uri).startswith(scope) or uri_matches(uri, sample)
                    or uri_matches(uri, sample + "/" + SAMPLE_SEGMENT))

        found = any(r["upstream"] in (service, want) and any(in_scope(u) for u in r["uris"])
                    for r in routes[cluster])
        if not found:
            fail(f"bảng 1.9: mẫu {pattern} ({service}) không có tuyến nào ở cụm {cluster}")


def check_table_probes(routes, table):
    probes = set()
    for pattern, _ in table:
        base = pattern[:-3] if pattern.endswith("/**") else pattern
        probes.add(base)
        if pattern.endswith("/**"):
            probes.add(base + "/" + SAMPLE_SEGMENT)
    for probe in sorted(probes):
        found = owner(table, probe)
        if found is None:
            continue
        pattern, service = found
        want = expected_upstream(probe, service)
        clusters = ("public", "admin") if probe in BOTH_CLUSTERS else (cluster_of(probe),)
        for cluster in clusters:
            r = match(routes[cluster], concrete(probe), PROBE_METHOD)
            if r is not None and r["upstream"] not in (want, service):
                fail(f"{PROBE_METHOD} {probe}: cụm {cluster} tuyến {r['id']} tới {r['upstream']}, "
                     f"bảng 1.9 (mẫu {pattern}) cần {service}")


def check_public_has_no_admin(routes):
    for r in routes["public"]:
        for uri in r["uris"]:
            if uri.startswith(API_PREFIX + "/admin/") or uri == API_PREFIX + "/admin":
                fail(f"cụm công khai khai đường dẫn quản trị: tuyến {r['id']} uri {uri}")


def main():
    routes = {c: load_routes(c) for c in ("public", "admin")}
    table = routing_table()
    ops = openapi_operations()
    n_ops = check_openapi(routes, ops)
    check_table_coverage(routes, table)
    check_table_probes(routes, table)
    check_public_has_no_admin(routes)
    print(f"Tuyến gateway (tĩnh): {n_ops} thao tác OpenAPI, {len(table)} mẫu bảng 1.9, {len(ERRORS)} lỗi.")
    return 1 if ERRORS else 0


if __name__ == "__main__":
    sys.exit(main())
