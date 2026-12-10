#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""Sinh specs/openapi.yaml (ban gop) tu bo OpenAPI tach theo service o contracts/openapi/.

Tu task T0.7, nguon chuan cua dac ta API la contracts/openapi/ (common.yaml va chin tep
<service>.openapi.yaml). specs/openapi.yaml la ban gop sinh tu dong, KHONG SUA TAY.

Chay:  python3 -I contracts/openapi/gop-openapi.py
Can goi pyyaml. Kiem ban gop khop tep tach: contracts/openapi/kiem-tra-openapi.py.

Cach gop:
  - paths: lan luot chin service theo thu tu SERVICES, giu thu tu trong tung tep;
  - components: common.yaml truoc, roi tung service; securitySchemes chi lay tu common.yaml
    (tep service chi chua $ref toi common.yaml);
  - moi $ref 'common.yaml#/x' doi ve '#/x';
  - info lay tu common.yaml (doi tieu de), servers va security lay tu tep service (phai
    giong nhau o moi tep), tags la hop theo thu tu xuat hien.
"""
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
OUT = os.path.join(ROOT, "specs", "openapi.yaml")
COMMON = "common.yaml"
COMPONENT_KINDS = ("securitySchemes", "parameters", "responses", "schemas")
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
MERGED_TITLE = "Sàn giao dịch đất đai thành phố Cần Thơ — API"
HEADER = """\
# =============================================================================
# BẢN GỘP, SINH TỰ ĐỘNG — KHÔNG SỬA TAY TỆP NÀY.
# Nguồn chuẩn của đặc tả API là contracts/openapi/ (common.yaml và một tệp cho mỗi
# service, task T0.6; thành nguồn chuẩn từ task T0.7). Tệp này sinh bằng
#   python3 -I contracts/openapi/gop-openapi.py
# và được contracts/openapi/kiem-tra-openapi.py kiểm khớp với các tệp tách.
# Sửa đặc tả thì sửa tệp trong contracts/openapi/, rồi chạy lại lệnh trên.
# =============================================================================
"""


def service_file(service):
    return "%s.openapi.yaml" % service


def load_yaml(path):
    with io.open(path, encoding="utf-8") as fh:
        return yaml.safe_load(fh)


def load_split(directory=HERE):
    """Doc common.yaml va chin tep service. Tra ve dict ten tep -> noi dung."""
    names = [COMMON] + [service_file(s) for s in SERVICES]
    return {n: load_yaml(os.path.join(directory, n)) for n in names}


def localize(node):
    """Doi $ref 'common.yaml#/x' (hoac './common.yaml#/x') ve '#/x'."""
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


def merge(docs):
    """Gop bo tep tach thanh mot tai lieu OpenAPI. Loi neu trung duong dan hay thanh phan."""
    common = docs[COMMON]
    first = docs[service_file(SERVICES[0])]
    info = dict(common["info"])
    info["title"] = MERGED_TITLE
    paths, tags, tag_desc = {}, [], {}
    comps = {k: {} for k in COMPONENT_KINDS}
    for kind in COMPONENT_KINDS:
        for cname, body in ((common.get("components") or {}).get(kind) or {}).items():
            comps[kind][cname] = localize(body)
    for s in SERVICES:
        d = docs[service_file(s)]
        for key in ("servers", "security"):
            if d.get(key) != first.get(key):
                raise ValueError("%s: %s khac %s" % (service_file(s), key, service_file(SERVICES[0])))
        for t in d.get("tags") or []:
            if t["name"] in tag_desc:
                if tag_desc[t["name"]] != t.get("description"):
                    raise ValueError("tag %s mo ta khac nhau giua cac tep" % t["name"])
                continue
            tag_desc[t["name"]] = t.get("description")
            tags.append(dict(t))
        for p, item in (d.get("paths") or {}).items():
            if p in paths:
                raise ValueError("duong dan o hai tep: %s" % p)
            paths[p] = localize(item)
        for kind, items in (d.get("components") or {}).items():
            if kind == "securitySchemes":
                continue
            for cname, body in items.items():
                if cname in comps[kind]:
                    raise ValueError("thanh phan trung: %s/%s (%s)" % (kind, cname, s))
                comps[kind][cname] = localize(body)
    merged = {
        "openapi": common["openapi"],
        "info": info,
        "servers": first.get("servers"),
        "security": first.get("security"),
        "tags": tags,
        "paths": paths,
        "components": {k: v for k, v in comps.items() if v},
    }
    return merged


class _Dumper(yaml.SafeDumper):
    pass


def _str_presenter(dumper, data):
    if "\n" in data:
        return dumper.represent_scalar("tag:yaml.org,2002:str", data, style="|")
    return dumper.represent_scalar("tag:yaml.org,2002:str", data)


_Dumper.add_representer(str, _str_presenter)


def dump(doc):
    return yaml.dump(doc, Dumper=_Dumper, sort_keys=False, allow_unicode=True, width=100)


def render_merged(docs=None):
    return HEADER + "\n" + dump(merge(docs if docs is not None else load_split()))


def main():
    text = render_merged()
    with io.open(OUT, "w", encoding="utf-8") as fh:
        fh.write(text)
    print("Da ghi %s (%d duong dan)" % (os.path.relpath(OUT, ROOT),
                                         len(yaml.safe_load(text)["paths"])))
    return 0


if __name__ == "__main__":
    sys.exit(main())
