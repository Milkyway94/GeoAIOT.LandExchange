#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""Kiem tra bo OpenAPI tach theo service o contracts/openapi/ (task T0.6).

Chay:  python3 -I contracts/openapi/kiem-tra-openapi.py
Can goi pyyaml va openapi-spec-validator. Neu may khong co, chay trong docker:
  docker run --rm -v "$PWD:/w" -w /w python:3.12-slim sh -c \
    "pip install -q openapi-spec-validator pyyaml && python -I contracts/openapi/kiem-tra-openapi.py"

Cac viec kiem:
  1. Moi tep (common.yaml va chin tep <service>.openapi.yaml) hop le OpenAPI 3.1
     theo openapi-spec-validator (thieu goi la loi).
  2. Khong $ref treo: moi $ref tro toi tep co that trong thu muc nay va JSON pointer
     co that; khong $ref ra ngoai thu muc.
  3. Tong duong dan = 219; khong duong dan nao nam o hai tep.
  4. Tap (duong dan, phuong thuc) hop lai bang dung specs/openapi.yaml.
  5. Noi dung khong doi: moi path item va moi thanh phan (sau khi doi $ref
     common.yaml#/... ve #/...) bang dung ban goc; moi thanh phan nam o dung mot
     tep; thanh phan dung chung (>= 2 service) nam o common.yaml, thanh phan
     mot service dung nam o tep service do.
  6. Moi duong dan nam dung service theo bang dinh tuyen docs/04-api.md muc 1.9
     (doc truc tiep tu chuong 04), phan bang 1.9 khong gan duoc thi theo
     dinh-tuyen-bo-sung.yaml (de xuat, co ma CAN CHOT).
Thoat 0 khi sach, 1 khi co loi.
"""
import copy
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
SOURCE = os.path.join(ROOT, "specs", "openapi.yaml")
CH04 = os.path.join(ROOT, "docs", "04-api.md")
EXTRA = os.path.join(HERE, "dinh-tuyen-bo-sung.yaml")
COMMON = "common.yaml"
EXPECTED_PATHS = 219
METHODS = ("get", "put", "post", "delete", "options", "head", "patch", "trace")
COMPONENT_KINDS = ("schemas", "parameters", "responses", "securitySchemes")

SERVICES = (
    "identity-service",
    "land-parcel-service",
    "transaction-service",
    "pricing-service",
    "blockchain-service",
    "notification-service",
    "reporting-service",
    "document-service",
    "integration-gateway",
)


def service_file(service):
    return "%s.openapi.yaml" % service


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

    Tra ve (rules, unresolved): rules la danh sach (mau, service); unresolved la
    danh sach mau o dong ma cot service ghi [CAN CHOT].
    """
    start = text.find("**Bảng định tuyến.**")
    if start < 0:
        raise ValueError("khong thay 'Bang dinh tuyen' o chuong 04 muc 1.9")
    rules, unresolved = [], []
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
        svc_cell = "|".join(cells[1:])
        if "[CẦN CHỐT]" in svc_cell:
            unresolved.extend(patterns)
            continue
        svcs = [s for s in re.findall(r"`([a-z-]+)`", svc_cell) if s in SERVICES]
        if len(svcs) != 1:
            raise ValueError("dong bang 1.9 khong ro service: %s" % line)
        rules.extend((p, svcs[0]) for p in patterns)
    return rules, unresolved


def best_match(path, rules):
    """Mau cu the nhat khop path. Tra ve (mau, service) hoac None; loi neu mo ho."""
    hits = [(specificity(p), p, s) for p, s in rules if pattern_regex(p).match(path)]
    if not hits:
        return None, None
    hits.sort(key=lambda h: h[0], reverse=True)
    top = [h for h in hits if h[0] == hits[0][0]]
    if len({h[2] for h in top}) > 1:
        return ("MO_HO", [h[1] for h in top]), None
    return (hits[0][1], hits[0][2]), None


def expected_routing(paths, errors):
    """Service dung cho tung duong dan: bang 1.9 truoc, roi bang bo sung."""
    table, unresolved = parse_routing_table(io.open(CH04, encoding="utf-8").read())
    extra = load_yaml(EXTRA)["rules"]
    extra_rules = [(r["pattern"], r["service"]) for r in extra]
    for r in extra:
        if r["service"] not in SERVICES:
            errors.append("bo sung: service la '%s'" % r["service"])
    result, source = {}, {}
    used_table, used_extra = set(), set()
    for path in paths:
        hit, _ = best_match(path, table)
        if hit and hit[0] == "MO_HO":
            errors.append("bang 1.9 mo ho cho %s: %s" % (path, hit[1]))
            continue
        ehit, _ = best_match(path, extra_rules)
        if ehit and ehit[0] == "MO_HO":
            errors.append("bo sung mo ho cho %s: %s" % (path, ehit[1]))
            continue
        if hit:
            if ehit:
                errors.append("bo sung '%s' de len duong dan bang 1.9 da gan: %s -> %s"
                              % (ehit[0], path, hit[1]))
            result[path], source[path] = hit[1], "1.9 " + hit[0]
            used_table.add(hit[0])
        elif ehit:
            result[path], source[path] = ehit[1], "bo-sung " + ehit[0]
            used_extra.add(ehit[0])
        else:
            errors.append("duong dan khong co service (bang 1.9 va bo sung): %s" % path)
    for p, _ in extra_rules:
        if p not in used_extra:
            errors.append("dong bo sung khong khop duong dan nao: %s" % p)
    unused_table = sorted({p for p, _ in table} - used_table)
    return result, source, unused_table, unresolved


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


def localize(node):
    """Doi $ref 'common.yaml#/x' (hoac './common.yaml#/x') ve '#/x' de so voi ban goc."""
    if isinstance(node, dict):
        out = {}
        for k, v in node.items():
            if k == "$ref" and isinstance(v, str):
                out[k] = re.sub(r"^(\./)?" + re.escape(COMMON) + "#", "#", v)
            else:
                out[k] = localize(v)
        return out
    if isinstance(node, list):
        return [localize(v) for v in node]
    return node


# ----------------------------------------------------------------- hop le 3.1
def validate_files(names, errors):
    try:
        from openapi_spec_validator import validate
        from openapi_spec_validator.readers import read_from_filename
        from openapi_spec_validator import OpenAPIV31SpecValidator
    except ImportError:
        errors.append("thieu goi openapi-spec-validator: khong kiem duoc hop le OpenAPI 3.1 "
                      "(chay bang docker, xem dau tep)")
        return
    for name in names:
        spec, base_uri = read_from_filename(os.path.join(HERE, name))
        if spec.get("openapi") != "3.1.0":
            errors.append("%s: openapi khong phai 3.1.0" % name)
        try:
            validate(spec, base_uri=base_uri, cls=OpenAPIV31SpecValidator)
            print("  [OK]   %s hop le OpenAPI 3.1" % name)
        except Exception as exc:  # noqa: BLE001 - bao nguyen van loi cua validator
            errors.append("%s: khong hop le OpenAPI 3.1: %s" % (name, str(exc).splitlines()[0]))


# ----------------------------------------------------------------- chinh
def main():
    errors = []
    src = load_yaml(SOURCE)
    names = [COMMON] + [service_file(s) for s in SERVICES]
    missing = [n for n in names if not os.path.isfile(os.path.join(HERE, n))]
    if missing:
        print("[LOI] thieu tep: %s" % ", ".join(missing))
        return 1
    extra_files = sorted(f for f in os.listdir(HERE)
                         if f.endswith(".yaml") and f not in names and f != os.path.basename(EXTRA))
    if extra_files:
        errors.append("tep OpenAPI la trong thu muc: %s" % extra_files)
    docs = {n: load_yaml(os.path.join(HERE, n)) for n in names}

    print("1. Hop le OpenAPI 3.1")
    validate_files(names, errors)

    print("2. $ref treo")
    before = len(errors)
    for n in names:
        check_refs(n, docs[n], docs, errors)
    if len(errors) == before:
        print("  [OK]   khong co $ref treo")

    print("3-4. Duong dan, phuong thuc, trung lap")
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
        errors.append("tong duong dan %d, can %d" % (total, EXPECTED_PATHS))
    src_ops = {(p, m) for p, it in src["paths"].items() for m in it if m in METHODS}
    got_ops = set()
    for s in SERVICES:
        for p, it in (docs[service_file(s)].get("paths") or {}).items():
            got_ops |= {(p, m) for m in it if m in METHODS}
    for p, m in sorted(src_ops - got_ops):
        errors.append("thieu thao tac: %s %s" % (m.upper(), p))
    for p, m in sorted(got_ops - src_ops):
        errors.append("thua thao tac: %s %s" % (m.upper(), p))

    print("5. Noi dung khong doi so voi specs/openapi.yaml")
    before = len(errors)
    for s in SERVICES:
        for p, it in (docs[service_file(s)].get("paths") or {}).items():
            if p in src["paths"] and localize(it) != src["paths"][p]:
                errors.append("noi dung khac ban goc: %s (%s)" % (p, service_file(s)))
    comp_home = {}
    for n in names:
        comps = docs[n].get("components") or {}
        for kind, items in comps.items():
            if kind not in COMPONENT_KINDS:
                errors.append("%s: loai thanh phan la: %s" % (n, kind))
                continue
            for cname, body in items.items():
                if n != COMMON and kind == "securitySchemes":
                    want = {"$ref": "%s#/components/securitySchemes/%s" % (COMMON, cname)}
                    if body != want:
                        errors.append("%s: securitySchemes.%s phai la $ref toi common.yaml"
                                      % (n, cname))
                    continue
                key = (kind, cname)
                if key in comp_home:
                    errors.append("thanh phan nhan ban: %s/%s o %s va %s"
                                  % (kind, cname, comp_home[key], n))
                comp_home[key] = n
                orig = src["components"].get(kind, {}).get(cname)
                if orig is None:
                    errors.append("thanh phan la: %s/%s o %s" % (kind, cname, n))
                elif localize(body) != orig:
                    errors.append("thanh phan khac ban goc: %s/%s o %s" % (kind, cname, n))
    for kind, items in src["components"].items():
        for cname in items:
            if (kind, cname) not in comp_home:
                errors.append("thieu thanh phan: %s/%s" % (kind, cname))
    # thanh phan dung chung o common, thanh phan mot service o tep service
    users = component_users(docs)
    for key, home in comp_home.items():
        u = users.get(key, set())
        if key[0] == "securitySchemes":
            if home != COMMON:
                errors.append("securitySchemes/%s phai o common.yaml" % key[1])
        elif len(u) >= 2 and home != COMMON:
            errors.append("%s/%s dung o %d service, phai o common.yaml (dang o %s)"
                          % (key[0], key[1], len(u), home))
        elif len(u) == 1 and home != service_file(next(iter(u))):
            errors.append("%s/%s chi %s dung, phai o tep service do (dang o %s)"
                          % (key[0], key[1], next(iter(u)), home))
    if len(errors) == before:
        print("  [OK]   path item va thanh phan bang ban goc; moi thanh phan o dung mot tep")

    print("6. Dinh tuyen theo docs/04 muc 1.9")
    expect, source, unused_table, unresolved = expected_routing(sorted(src["paths"]), errors)
    for p, s in sorted(owner.items()):
        if p in expect and expect[p] != s:
            errors.append("sai service: %s nam o %s, can %s (%s)" % (p, s, expect[p], source[p]))
    n_extra = sum(1 for p in owner if source.get(p, "").startswith("bo-sung"))
    print("  bang 1.9 gan: %d duong dan; bo sung (de xuat, CAN CHOT): %d" % (total - n_extra, n_extra))
    if unresolved:
        print("  dong bang 1.9 ghi [CAN CHOT] thay service: %s" % ", ".join(unresolved))
    if unused_table:
        print("  mau bang 1.9 khong khop duong dan nao: %s" % ", ".join(unused_table))

    print("\nSo duong dan theo service:")
    for s in SERVICES:
        it = docs[service_file(s)].get("paths") or {}
        nops = sum(1 for v in it.values() for m in v if m in METHODS)
        print("  %-22s %3d duong dan, %3d thao tac" % (s, len(it), nops))
    print("  %-22s %3d duong dan, %3d thao tac" % ("TONG", total, len(got_ops)))

    if errors:
        print("\n[LOI] %d loi:" % len(errors))
        for e in errors:
            print("  -", e)
        return 1
    print("\n[SACH] contracts/openapi khop specs/openapi.yaml va bang dinh tuyen 1.9")
    return 0


def component_users(docs):
    """(loai, ten) -> tap service dung toi, tinh bac cau qua cac thanh phan."""
    comp_body = {}
    for n, d in docs.items():
        for kind, items in (d.get("components") or {}).items():
            for cname, body in items.items():
                if n != COMMON and kind == "securitySchemes":
                    continue
                comp_body[(kind, cname)] = localize(body)

    def ref_key(ref):
        m = re.match(r"^(?:\./)?(?:" + re.escape(COMMON) + r")?#/components/([^/]+)/([^/]+)$", ref)
        return (m.group(1), m.group(2)) if m else None

    users = {}
    for s in SERVICES:
        d = docs[service_file(s)]
        stack = [ref_key(r) for _, r in iter_refs(d.get("paths") or {})]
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


if __name__ == "__main__":
    sys.exit(main())
