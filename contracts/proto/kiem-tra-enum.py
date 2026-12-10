#!/usr/bin/env python3
"""Kiem tra hop dong gRPC trong contracts/proto/ voi nguon chuan db/<schema>/migrations/.

1. Moi enum proto phai co dong chu thich "// Postgres: <ten_enum>." ngay truoc khai bao,
   va anh xa 1-1 voi enum Postgres do: gia tri 0 la <TIEN_TO>_UNSPECIFIED, cac gia tri
   con lai dung ten va dung thu tu Postgres, viet hoa, tien to la ten enum Postgres viet hoa,
   so thu tu 1..n.
2. Khong co dinh danh nao chua "district" (khong co cap huyen).
3. Khong co truong hay gia tri enum nao mang nghia bo qua ghi moc.

Chay tu goc kho:  python3 -I contracts/proto/kiem-tra-enum.py
Thoat 0 khi dat, 1 khi co loi.
"""
import glob
import os
import re
import sys

PROTO_DIR = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(os.path.dirname(PROTO_DIR))

PG_ENUM = re.compile(r"CREATE TYPE\s+([a-z_0-9]+)\s+AS ENUM\s*\(([^)]*)\)", re.S | re.I)
PROTO_ENUM = re.compile(
    r"//\s*Postgres:\s*([a-z_0-9]+)\b[^\n]*\n(?:\s*//[^\n]*\n)*\s*enum\s+(\w+)\s*\{([^}]*)\}",
    re.S,
)
ANY_PROTO_ENUM = re.compile(r"^\s*enum\s+(\w+)\s*\{", re.M)
VALUE = re.compile(r"^\s*([A-Z0-9_]+)\s*=\s*(\d+)\s*;", re.M)
FORBIDDEN_ANCHOR = re.compile(
    r"\b\w*(skip|bypass|disable|no)_?anchor\w*\b|\banchor_?(enabled|disabled|skip|off)\w*\b",
    re.I,
)


def load_pg_enums():
    enums = {}
    for path in sorted(glob.glob(os.path.join(ROOT, "db", "*", "migrations", "*.sql"))):
        with open(path, encoding="utf-8") as fh:
            for name, body in PG_ENUM.findall(fh.read()):
                enums[name] = re.findall(r"'([^']+)'", body)
    return enums


def strip_comments(text):
    return re.sub(r"//[^\n]*", "", text)


def check_file(path, pg_enums, errors):
    with open(path, encoding="utf-8") as fh:
        text = fh.read()
    rel = os.path.relpath(path, ROOT)
    mapped = {}
    for pg_name, proto_name, body in PROTO_ENUM.findall(text):
        mapped[proto_name] = pg_name
        if pg_name not in pg_enums:
            errors.append(f"{rel}: enum {proto_name} tro toi {pg_name} khong co trong db/")
            continue
        prefix = pg_name.upper() + "_"
        expected = [(prefix + "UNSPECIFIED", 0)] + [
            (prefix + v.upper(), i + 1) for i, v in enumerate(pg_enums[pg_name])
        ]
        actual = [(n, int(num)) for n, num in VALUE.findall(strip_comments(body))]
        if actual != expected:
            errors.append(
                f"{rel}: enum {proto_name} khong khop {pg_name}\n"
                f"    mong doi: {expected}\n    thuc te:  {actual}"
            )
    for proto_name in ANY_PROTO_ENUM.findall(text):
        if proto_name not in mapped:
            errors.append(f"{rel}: enum {proto_name} thieu chu thich '// Postgres: <ten_enum>.'")
    code = strip_comments(text)
    if re.search(r"district", code, re.I):
        errors.append(f"{rel}: co dinh danh chua 'district'")
    for m in FORBIDDEN_ANCHOR.finditer(code):
        errors.append(f"{rel}: dinh danh '{m.group(0)}' mang nghia bo qua ghi moc")
    return mapped


def main():
    pg_enums = load_pg_enums()
    files = sorted(glob.glob(os.path.join(PROTO_DIR, "gddd", "**", "*.proto"), recursive=True))
    errors = []
    total = 0
    for path in files:
        total += len(check_file(path, pg_enums, errors))
    print(f"Enum Postgres trong db/: {len(pg_enums)}")
    print(f"Tep .proto: {len(files)} | enum proto da doi chieu: {total}")
    if errors:
        print("LOI:")
        for e in errors:
            print("  " + e)
        return 1
    print("DAT: moi enum proto khop 1-1 voi enum Postgres; khong co district; khong co co bo qua ghi moc.")
    return 0


if __name__ == "__main__":
    sys.exit(main())
