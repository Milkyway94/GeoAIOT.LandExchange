#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""Kiem tra bo OpenAPI tach theo service o contracts/openapi/ (nguon chuan tu task T0.7).

Chay:  python3 -I contracts/openapi/kiem-tra-openapi.py
Can goi pyyaml va openapi-spec-validator. Neu may khong co, chay trong docker:
  docker run --rm -v "$PWD:/w" -w /w python:3.12-slim sh -c \
    "pip install -q openapi-spec-validator pyyaml && python -I contracts/openapi/kiem-tra-openapi.py"

Cac viec kiem:
  1. Moi tep (common.yaml, chin tep <service>.openapi.yaml va ban gop specs/openapi.yaml)
     hop le OpenAPI 3.1 theo openapi-spec-validator (thieu goi la loi).
  2. Khong $ref treo: moi $ref tro toi tep co that trong thu muc nay va JSON pointer co
     that; khong $ref ra ngoai thu muc.
  3. Tong duong dan = EXPECTED_PATHS; khong duong dan nao nam o hai tep; common.yaml khong
     co duong dan; khong con duong dan xac thuc can bo da bo theo D-08; moi duong dan them
     sau T0.7 (ADDED_AFTER_T07) co that.
  4. Ban gop specs/openapi.yaml co dong "KHONG SUA TAY" va bang dung ket qua cua
     gop-openapi.py tren cac tep tach (so noi dung YAML, khong so khoang trang).
  5. Thanh phan: moi thanh phan o dung mot tep; dung o >= 2 service thi o common.yaml, mot
     service dung thi o tep service do; securitySchemes o common.yaml; khong thanh phan mo coi.
  6. Moi duong dan nam dung service theo bang dinh tuyen docs/04-api.md muc 1.9 (doc truc
     tiep tu chuong 04); moi mau trong bang khop it nhat mot duong dan.
  7. Enum doi chieu Postgres (task T3.C3, de xuat cua tai lieu): moi schema co
     'x-pg-enum: <ten>' phai co 'enum' khop 1-1 (dung gia tri, dung thu tu; bo qua null
     cua schema nullable) voi enum Postgres cung ten trong db/<schema>/migrations/ (ban
     sau cung neu enum duoc tao lai); schema co description bat dau 'Enum <ten>' ma <ten>
     la enum Postgres thi phai co x-pg-enum cung ten; schema 'enum' khong danh dau ma tap
     gia tri bang dung tap cua mot enum Postgres thi phai danh dau (de enum moi khong lot).
     Tap con co chu y (bo loc, trang thai tinh) khong danh dau va khong bi kiem.
Thoat 0 khi sach, 1 khi co loi.
"""
import importlib.util
import io
import os
import re
import sys

try:
    import yaml
except ImportError:  # pragma: no cover
    print("[LOI] thieu goi pyyaml")
    sys.exit(1)

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.abspath(os.path.join(HERE, "..", ".."))
MERGED = os.path.join(ROOT, "specs", "openapi.yaml")
CH04 = os.path.join(ROOT, "docs", "04-api.md")
COMMON = "common.yaml"
# 219 duong dan cua T0.6 tru 7 duong dan xac thuc can bo bo theo D-08 o T0.7.
REMOVED_D08 = (
    "/admin/auth/login",
    "/admin/auth/mfa",
    "/admin/auth/recovery-code",
    "/admin/auth/password",
    "/admin/auth/second-factor/enroll",
    "/admin/auth/second-factor/enroll/confirm",
    "/admin/auth/second-factor/re-enroll",
)
# Duong dan them sau T0.7, moi dong ghi task them. Tong = 219 - 7 (D-08) + so duong dan them.
ADDED_AFTER_T07 = (
    "/digitization-coverage",  # T1.C2: khoi "Pham vi trien khai" cua trang chu (de xuat)
    "/tiles/parcels/{z}/{x}/{y}.mvt",  # T1.C6: lop hinh hoc thua, ham geo_tile.parcels cua T1.9
    "/admin-units",  # T1.C6: danh muc phuong, xa cong khai (docs/07 muc 2, muc 1)
    "/land-types",  # T1.C6: danh muc loai dat cong khai (docs/07 muc 2, muc 1)
    "/notifications",  # T2.C2: thong bao trong ung dung cua cong dan (de xuat, tu T2.4)
    "/notifications/{id}/read",  # T2.C2
    "/admin/notifications",  # T2.C2: thong bao trong ung dung cua can bo
    "/admin/notifications/{id}/read",  # T2.C2
    "/me/sessions",  # T2.C3: phien dang nhap cua cong dan (docs/07 muc 2, endpoint con thieu muc 7)
    "/admin/cases/{id}/verification/claim",  # T2.C3: canh received -> verifying (bao cao T2.6)
    "/admin/cases/{id}/assignable-officers",  # T2.C3: can bo nhan phan cong (bao cao T2.9)
    "/cases/{id}/intake-receipt",  # T2.C3: giay tiep nhan dien tu (docs/01 buoc 2)
    "/case-procedures",  # T2.C3: buoc va thoi han du kien theo hinh thuc (docs/07 muc 2, muc 4)
    "/document-types",  # T2.C3: thanh phan ho so theo hinh thuc (docs/07 muc 2, muc 4)
    "/admin/audit-logs/security-alerts/{id}/acknowledge",  # T2.C3: ghi nhan canh bao (docs/07 muc 3, muc 4)
    "/admin/users/{id}/access-review",  # T2.C5: danh dau can bo da ra soat quyen (AC-034, bao cao T2.2d)
    "/admin/access-reviews/{id}/close",  # T2.C5: dong dot ra soat quyen (bao cao T2.2d)
    "/signing-requests",  # T2.C11: yeu cau ky tu xa cua cong dan (de xuat mac dinh CC-169, V2 lan 2 L5)
    "/signing-requests/{id}",  # T2.C11
    "/admin/signing-requests",  # T2.C11: yeu cau ky tu xa cua can bo
    "/admin/signing-requests/{id}",  # T2.C11
    "/admin/signer-bindings",  # T2.C11: gan chung thu voi can bo (de xuat mac dinh CC-176, V2 lan 2 L4)
    "/admin/signer-bindings/{id}/revoke",  # T2.C11
    "/admin/auth/logout",  # T3.C0: can bo dang xuat phien hien tai (de xuat, QT-SS10; khong thuoc 7 duong dan bo theo D-08)
    "/admin/delegations/{id}/verify",  # hien thuc luong uy quyen cong dan: can bo xac nhan van ban cong chung (de xuat, QT-ID7, QT-ID8)
    "/admin/cases/{id}/start-registration",  # T3.C1: buoc 7 (de xuat, QT-F14, theo hien thuc T3.2)
    "/admin/cases/{id}/complete-registration",  # T3.C1: buoc 7 (de xuat, QT-F15)
    "/admin/escrow/{id}/dispute",  # T3.C1: ghi nhan mo tranh chap tien coc (de xuat, QT-F16, BR-044)
    "/admin/escrow/{id}/dispute/close",  # T3.C1: ghi nhan can cu dong tranh chap (de xuat, QT-F17, BR-045)
    "/admin/retention-policies/{code}/history",  # T4.C1: lich su phien ban danh muc thoi han (de xuat, QT-RT5)
    "/admin/retention-legal-holds",  # T4.C1: co giu lai vi ly do phap ly muc ho so (de xuat, QT-RT9)
    "/admin/retention-legal-holds/{id}/release",  # T4.C1
    "/admin/document-types/{code}/retention-policy",  # T4.C6: gan/go dong danh muc thoi han cho loai giay to (de xuat, QT-RT6b)
    "/admin/document-templates",  # T4.C1: bieu mau hanh chinh o document-service (de xuat, CC-152, QT-TP9)
    "/admin/document-templates/{code}",  # T4.C1
    "/admin/document-templates/{code}/drafts",  # T4.C1
    "/admin/document-templates/{code}/drafts/{draft_id}",  # T4.C1
    "/admin/document-templates/{code}/drafts/{draft_id}/preview",  # T4.C1
    "/admin/document-templates/{code}/drafts/{draft_id}/publish",  # T4.C1
    "/admin/document-templates/{code}/versions/{version_no}/withdraw",  # T4.C1
    "/admin/settings/{key}/approve",  # T4.C2: phe duyet de nghi thay doi cau hinh (de xuat, QT-S6)
    "/admin/settings/{key}/reject",  # T4.C2
    "/admin/periodic-reports/{id}/adjustments",  # T4.C2 phan D: ban dieu chinh ky da chot (de xuat, QT-PP9)
    "/ledger/anchors",  # M23/T1: API cong khai so cai minh bach, lo Besu confirmed (de xuat, C-23, docs/04 muc 3.13b)
    "/ledger/anchors/{tx_hash}",  # M23/T1: chi tiet mot lo Besu confirmed theo tx_hash (de xuat, C-23)
)
EXPECTED_PATHS = 219 - len(REMOVED_D08) + len(ADDED_AFTER_T07)
METHODS = ("get", "put", "post", "delete", "options", "head", "patch", "trace")
COMPONENT_KINDS = ("schemas", "parameters", "responses", "securitySchemes")

sys.dont_write_bytecode = True  # khong de lai __pycache__ trong contracts/openapi
_spec = importlib.util.spec_from_file_location("gop_openapi", os.path.join(HERE, "gop-openapi.py"))
gop = importlib.util.module_from_spec(_spec)
_spec.loader.exec_module(gop)
SERVICES = gop.SERVICES


def service_file(service):
    return gop.service_file(service)


def load_yaml(path):
    with io.open(path, encoding="utf-8") as fh:
        return yaml.safe_load(fh)


# ----------------------------------------------------------------- dinh tuyen
def pattern_regex(pattern):
    """Mau bang 1.9 -> regex tren duong dan OpenAPI (khong tien to /api/v1)."""
    segs = pattern.strip("/").split("/")
    out = ""
    for seg in segs:
        if seg == "**":
            out += r"(?:/[^/]+)*"
        elif re.fullmatch(r"\{[^}]+\}", seg):
            out += r"/[^/]+"
        else:
            out += "/" + re.escape(seg)
    return re.compile("^" + out + "$")


def specificity(pattern):
    segs = pattern.strip("/").split("/")
    literal = sum(1 for s in segs if s != "**" and not s.startswith("{"))
    params = sum(1 for s in segs if s.startswith("{"))
    exact = 0 if "**" in segs else 1
    return (literal, params, exact)


def parse_routing_table(text):
    """Doc bang dinh tuyen o chuong 04 muc 1.9.

    Cot 1: mau duong dan; cot 2: dung mot service; cot 3 (Nguon): ghi chu. Dong co
    [CAN CHOT] o bat ky cot nao van gan theo service de xuat o cot 2.
    Tra ve (rules, can_chot): rules la danh sach (mau, service); can_chot la cac mau
    thuoc dong [CAN CHOT].
    """
    start = text.find("**Bảng định tuyến.**")
    if start < 0:
        raise ValueError("khong thay 'Bang dinh tuyen' o chuong 04 muc 1.9")
    rules, can_chot = [], []
    in_table = False
    for line in text[start:].splitlines()[1:]:
        if not line.startswith("|"):
            if in_table:
                break
            continue
        in_table = True
        cells = [c.strip() for c in line.strip().strip("|").split("|")]
        if len(cells) < 2 or cells[0].startswith("---") or cells[0] == "Nhóm đường dẫn":
            continue
        patterns = re.findall(r"`(/[^`]*)`", cells[0])
        svcs = [s for s in re.findall(r"`([a-z-]+)`", cells[1]) if s in SERVICES]
        if len(svcs) != 1:
            raise ValueError("dong bang 1.9 khong ro service: %s" % line)
        rules.extend((p, svcs[0]) for p in patterns)
        if "[CẦN CHỐT]" in line:
            can_chot.extend(patterns)
    return rules, can_chot


def best_match(path, rules):
    """Mau cu the nhat khop path. Tra ve (mau, service), ('MO_HO', [mau]) hoac None."""
    hits = [(specificity(p), p, s) for p, s in rules if pattern_regex(p).match(path)]
    if not hits:
        return None
    hits.sort(key=lambda h: h[0], reverse=True)
    top = [h for h in hits if h[0] == hits[0][0]]
    if len({h[2] for h in top}) > 1:
        return ("MO_HO", [h[1] for h in top])
    return (hits[0][1], hits[0][2])


# ----------------------------------------------------------------- $ref
def iter_refs(node, where=""):
    if isinstance(node, dict):
        for k, v in node.items():
            if k == "$ref" and isinstance(v, str):
                yield where, v
            else:
                yield from iter_refs(v, where + "/" + str(k))
    elif isinstance(node, list):
        for i, v in enumerate(node):
            yield from iter_refs(v, where + "/" + str(i))


def resolve_pointer(doc, pointer):
    node = doc
    if pointer in ("", "/"):
        return True
    for raw in pointer.lstrip("/").split("/"):
        key = raw.replace("~1", "/").replace("~0", "~")
        if isinstance(node, dict) and key in node:
            node = node[key]
        elif isinstance(node, list) and key.isdigit() and int(key) < len(node):
            node = node[int(key)]
        else:
            return False
    return True


def check_refs(name, doc, docs, errors):
    for where, ref in iter_refs(doc):
        target, _, pointer = ref.partition("#")
        target = target[2:] if target.startswith("./") else target
        if target == "":
            tdoc = doc
        elif "/" in target or target not in docs:
            errors.append("%s%s: $ref treo hoac ra ngoai thu muc: %s" % (name, where, ref))
            continue
        else:
            tdoc = docs[target]
        if not resolve_pointer(tdoc, pointer):
            errors.append("%s%s: $ref treo: %s" % (name, where, ref))


def ref_key(ref):
    m = re.match(r"^(?:\./)?(?:" + re.escape(COMMON) + r")?#/components/([^/]+)/([^/]+)$", ref)
    return (m.group(1), m.group(2)) if m else None


# ----------------------------------------------------------------- hop le 3.1
def validate_files(paths, errors):
    try:
        from openapi_spec_validator import validate
        from openapi_spec_validator.readers import read_from_filename
        from openapi_spec_validator import OpenAPIV31SpecValidator
    except ImportError:
        errors.append("thieu goi openapi-spec-validator: khong kiem duoc hop le OpenAPI 3.1 "
                      "(chay bang docker, xem dau tep)")
        return
    for path in paths:
        name = os.path.relpath(path, ROOT)
        spec, base_uri = read_from_filename(path)
        if spec.get("openapi") != "3.1.0":
            errors.append("%s: openapi khong phai 3.1.0" % name)
        try:
            validate(spec, base_uri=base_uri, cls=OpenAPIV31SpecValidator)
            print("  [OK]   %s hop le OpenAPI 3.1" % name)
        except Exception as exc:  # noqa: BLE001 - bao nguyen van loi cua validator
            errors.append("%s: khong hop le OpenAPI 3.1: %s" % (name, str(exc).splitlines()[0]))


# ----------------------------------------------------------------- thanh phan
def component_users(docs):
    """(loai, ten) -> tap service dung toi, tinh bac cau qua cac thanh phan."""
    comp_body = {}
    for n, d in docs.items():
        for kind, items in (d.get("components") or {}).items():
            for cname, body in items.items():
                if n != COMMON and kind == "securitySchemes":
                    continue
                comp_body[(kind, cname)] = gop.localize(body)
    users = {}
    for s in SERVICES:
        d = docs[service_file(s)]
        stack = [ref_key(r) for _, r in iter_refs(d.get("paths") or {})]
        stack += [("securitySchemes", n) for op in iter_ops(d) for sec in op.get("security") or []
                  for n in sec]
        stack += [("securitySchemes", n) for sec in d.get("security") or [] for n in sec]
        seen = set()
        while stack:
            key = stack.pop()
            if key is None or key in seen:
                continue
            seen.add(key)
            stack.extend(ref_key(r) for _, r in iter_refs(comp_body.get(key, {})))
        for key in seen:
            users.setdefault(key, set()).add(s)
    return users


def iter_ops(doc):
    for item in (doc.get("paths") or {}).values():
        for m, op in item.items():
            if m in METHODS and isinstance(op, dict):
                yield op


def check_components(docs, errors):
    comp_home = {}
    for n, d in docs.items():
        for kind, items in (d.get("components") or {}).items():
            if kind not in COMPONENT_KINDS:
                errors.append("%s: loai thanh phan la: %s" % (n, kind))
                continue
            for cname, body in items.items():
                if n != COMMON and kind == "securitySchemes":
                    want = {"$ref": "%s#/components/securitySchemes/%s" % (COMMON, cname)}
                    if body != want:
                        errors.append("%s: securitySchemes.%s phai la $ref toi common.yaml" % (n, cname))
                    continue
                key = (kind, cname)
                if key in comp_home:
                    errors.append("thanh phan nhan ban: %s/%s o %s va %s" % (kind, cname, comp_home[key], n))
                comp_home[key] = n
    users = component_users(docs)
    for key, home in comp_home.items():
        u = users.get(key, set())
        if key[0] == "securitySchemes":
            if home != COMMON:
                errors.append("securitySchemes/%s phai o common.yaml" % key[1])
        elif not u:
            errors.append("%s/%s o %s khong service nao dung (mo coi)" % (key[0], key[1], home))
        elif len(u) >= 2 and home != COMMON:
            errors.append("%s/%s dung o %d service, phai o common.yaml (dang o %s)"
                          % (key[0], key[1], len(u), home))
        elif len(u) == 1 and home != service_file(next(iter(u))):
            errors.append("%s/%s chi %s dung, phai o tep service do (dang o %s)"
                          % (key[0], key[1], next(iter(u)), home))


# ----------------------------------------------------------------- chinh
PG_ENUM = re.compile(r"CREATE TYPE\s+([a-z_0-9]+)\s+AS ENUM\s*\(([^)]*)\)", re.S | re.I)
DESC_ENUM = re.compile(r"^\s*Enum\s+([a-z_0-9]+)")


def load_pg_enums():
    enums = {}
    db = os.path.join(ROOT, "db")
    for schema in sorted(os.listdir(db)):
        mig = os.path.join(db, schema, "migrations")
        if not os.path.isdir(mig):
            continue
        for f in sorted(os.listdir(mig)):
            if f.endswith(".sql"):
                with io.open(os.path.join(mig, f), encoding="utf-8") as fh:
                    for name, body in PG_ENUM.findall(fh.read()):
                        enums[name] = re.findall(r"'([^']+)'", body)
    return enums


def check_pg_enums(name, node, pg, errors, where="", counter=None):
    if isinstance(node, dict):
        vals = node.get("enum")
        mark = node.get("x-pg-enum")
        desc = node.get("description") if isinstance(node.get("description"), str) else ""
        dm = DESC_ENUM.match(desc)
        if mark is not None:
            counter[0] += 1
            actual = [v for v in (vals or []) if v is not None]
            if mark not in pg:
                errors.append("%s%s: x-pg-enum %s khong co trong db/" % (name, where, mark))
            elif actual != pg[mark]:
                errors.append("%s%s: enum lech %s\n      OpenAPI:  %s\n      Postgres: %s"
                              % (name, where, mark, actual, pg[mark]))
        if dm and dm.group(1) in pg and mark != dm.group(1):
            errors.append("%s%s: description 'Enum %s' nhung x-pg-enum la %s"
                          % (name, where, dm.group(1), mark))
        if mark is None and isinstance(vals, list):
            s = set(v for v in vals if v is not None)
            for pname, pvals in pg.items():
                if s == set(pvals):
                    errors.append("%s%s: enum bang tap enum Postgres %s, thieu x-pg-enum"
                                  % (name, where, pname))
        for k, v in node.items():
            check_pg_enums(name, v, pg, errors, "%s/%s" % (where, k), counter)
    elif isinstance(node, list):
        for i, v in enumerate(node):
            check_pg_enums(name, v, pg, errors, "%s[%d]" % (where, i), counter)


def main():
    errors = []
    names = [COMMON] + [service_file(s) for s in SERVICES]
    missing = [n for n in names if not os.path.isfile(os.path.join(HERE, n))]
    if missing:
        print("[LOI] thieu tep: %s" % ", ".join(missing))
        return 1
    extra_files = sorted(f for f in os.listdir(HERE) if f.endswith(".yaml") and f not in names)
    if extra_files:
        errors.append("tep YAML la trong thu muc: %s" % extra_files)
    docs = {n: load_yaml(os.path.join(HERE, n)) for n in names}

    print("1. Hop le OpenAPI 3.1")
    validate_files([os.path.join(HERE, n) for n in names] + [MERGED], errors)

    print("2. $ref treo")
    before = len(errors)
    for n in names:
        check_refs(n, docs[n], docs, errors)
    if len(errors) == before:
        print("  [OK]   khong co $ref treo")

    print("3. Duong dan, trung lap")
    if docs[COMMON].get("paths"):
        errors.append("common.yaml khong duoc chua duong dan")
    owner = {}
    for s in SERVICES:
        for p in (docs[service_file(s)].get("paths") or {}):
            if p in owner:
                errors.append("duong dan o hai tep: %s (%s, %s)" % (p, owner[p], s))
            owner[p] = s
    total = len(owner)
    if total != EXPECTED_PATHS:
        errors.append("tong duong dan %d, can %d (219 - %d bo theo D-08 + %d them sau T0.7)"
                      % (total, EXPECTED_PATHS, len(REMOVED_D08), len(ADDED_AFTER_T07)))
    for p in REMOVED_D08:
        if p in owner:
            errors.append("duong dan da bo theo D-08 van con: %s" % p)
    for p in ADDED_AFTER_T07:
        if p not in owner:
            errors.append("duong dan them sau T0.7 khong co trong tep nao: %s" % p)
    print("  tong %d duong dan (can %d)" % (total, EXPECTED_PATHS))

    print("4. Ban gop specs/openapi.yaml khop cac tep tach")
    before = len(errors)
    with io.open(MERGED, encoding="utf-8") as fh:
        merged_text = fh.read()
    if "KHÔNG SỬA TAY" not in merged_text.split("\n\n", 1)[0]:
        errors.append("specs/openapi.yaml thieu dong 'KHONG SUA TAY' o dau tep")
    try:
        want = yaml.safe_load(gop.render_merged(docs))
        if yaml.safe_load(merged_text) != want:
            errors.append("specs/openapi.yaml khac ket qua gop-openapi.py: chay lai "
                          "python3 -I contracts/openapi/gop-openapi.py")
    except ValueError as exc:
        errors.append("gop-openapi.py: %s" % exc)
    if len(errors) == before:
        print("  [OK]   ban gop bang dung ket qua gop cac tep tach")

    print("5. Thanh phan")
    before = len(errors)
    check_components(docs, errors)
    if len(errors) == before:
        print("  [OK]   moi thanh phan o dung mot tep, khong thanh phan mo coi")

    print("6. Dinh tuyen theo docs/04 muc 1.9")
    before = len(errors)
    rules, can_chot = parse_routing_table(io.open(CH04, encoding="utf-8").read())
    used = set()
    n_can_chot = 0
    for p, s in sorted(owner.items()):
        hit = best_match(p, rules)
        if hit is None:
            errors.append("duong dan khong khop mau nao o bang 1.9: %s" % p)
            continue
        if hit[0] == "MO_HO":
            errors.append("bang 1.9 mo ho cho %s: %s" % (p, hit[1]))
            continue
        used.add(hit[0])
        if hit[0] in can_chot:
            n_can_chot += 1
        if hit[1] != s:
            errors.append("sai service: %s nam o %s, bang 1.9 gan %s (mau %s)" % (p, s, hit[1], hit[0]))
    for p, _ in rules:
        if p not in used:
            errors.append("mau bang 1.9 khong khop duong dan nao: %s" % p)
    if len(errors) == before:
        print("  [OK]   moi duong dan dung service; moi mau deu dung")
    print("  %d mau, %d duong dan thuoc dong [CAN CHOT] (gan theo de xuat): %s"
          % (len(rules), n_can_chot, ", ".join(can_chot)))

    print("7. Enum doi chieu Postgres (x-pg-enum)")
    before = len(errors)
    pg = load_pg_enums()
    counter = [0]
    for n in names:
        check_pg_enums(n, docs[n], pg, errors, counter=counter)
    print("  %d enum Postgres, %d schema danh dau x-pg-enum" % (len(pg), counter[0]))
    if len(errors) == before:
        print("  [OK]   moi schema danh dau khop 1-1 enum Postgres")

    print("\nSo duong dan theo service:")
    nops_total = 0
    for s in SERVICES:
        it = docs[service_file(s)].get("paths") or {}
        nops = sum(1 for v in it.values() for m in v if m in METHODS)
        nops_total += nops
        print("  %-22s %3d duong dan, %3d thao tac" % (s, len(it), nops))
    print("  %-22s %3d duong dan, %3d thao tac" % ("TONG", total, nops_total))

    if errors:
        print("\n[LOI] %d loi:" % len(errors))
        for e in errors:
            print("  -", e)
        return 1
    print("\n[SACH] contracts/openapi hop le, ban gop khop, dinh tuyen khop bang 1.9")
    return 0


if __name__ == "__main__":
    sys.exit(main())
