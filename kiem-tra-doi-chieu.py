#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""Doi chieu ba thu giua bo tai lieu va nguon chuan:
  A. Moi bang co muc rieng trong docs/03-mo-hinh-du-lieu.md phai co CREATE TABLE
     trong specs/schema.sql va nguoc lai (tru bang phan vung).
  B. Moi enum va moi gia tri enum khop giua hai tep do.
  C. Moi ma quyen nhac o docs/06-phan-quyen.md va docs/07-man-hinh.md phai co
     trong phan nap permission cua specs/schema.sql.
  D. Moi duong dan API nhac o docs/07-man-hinh.md phai co trong specs/openapi.yaml.
Tra ve ma thoat khac 0 neu con lech.
"""
import io, os, re, sys

BASE = os.path.dirname(os.path.abspath(__file__))
SCHEMA = os.path.join(BASE, "specs/schema.sql")
CH03 = os.path.join(BASE, "docs/03-mo-hinh-du-lieu.md")
CH06 = os.path.join(BASE, "docs/06-phan-quyen.md")
CH07 = os.path.join(BASE, "docs/07-man-hinh.md")
OPENAPI = os.path.join(BASE, "specs/openapi.yaml")

def rd(p):
    return io.open(p, encoding="utf-8").read()

sql = rd(SCHEMA)
d03 = rd(CH03)
d06 = rd(CH06)
d07 = rd(CH07)
fail = 0

def report(title, items, note=""):
    global fail
    if items:
        fail += len(items)
        print("  [LECH] %s: %d" % (title, len(items)))
        for i in sorted(items):
            print("         -", i)
    else:
        print("  [OK]   %s%s" % (title, note))

# ---------------------------------------------------------------- A. bang
print("=" * 72)
print("A. Bang: muc rieng o chuong 03  <->  CREATE TABLE o schema.sql")

sql_tables = set(re.findall(r"CREATE TABLE ([a-z_0-9]+)", sql))
# bang phan vung: CREATE TABLE <ten> PARTITION OF <cha>
partitions = set(re.findall(r"CREATE TABLE ([a-z_0-9]+)\s+PARTITION OF", sql))
sql_base = sql_tables - partitions

# muc rieng o chuong 03: tieu de dang "### <so>[a] `ten_bang` — ...", vd 10.1a
doc_tables = set(re.findall(r"^### [0-9.]+[a-z]? `([a-z_0-9]+)` — ", d03, re.M))

report("Bang co muc o chuong 03 nhung khong co CREATE TABLE", doc_tables - sql_base)
report("Bang co CREATE TABLE nhung khong co muc o chuong 03", sql_base - doc_tables)
print("  Tong: %d bang goc, %d bang phan vung, %d muc o chuong 03"
      % (len(sql_base), len(partitions), len(doc_tables)))

# ---------------------------------------------------------------- B. enum
print("=" * 72)
print("B. Enum va gia tri enum: chuong 03 muc 11  <->  schema.sql")

sql_enums = {}
for name, body in re.findall(r"CREATE TYPE\s+([a-z_0-9]+)\s+AS ENUM\s*\(([^)]*)\)", sql, re.S | re.I):
    sql_enums[name] = re.findall(r"'([^']+)'", body)

# bang enum o chuong 03: dong "| `ten_enum` | `gia_tri` | nghia |" roi "| | `gia_tri` | nghia |"
sec = d03.split("## 11. Toàn bộ enum", 1)
assert len(sec) == 2, "khong tim thay muc 11 o chuong 03"
enum_block = sec[1].split("\n## ", 1)[0]
doc_enums = {}
cur = None
for line in enum_block.split("\n"):
    m = re.match(r"^\|\s*`([a-z_0-9]+)`\s*\|\s*`([^`]+)`\s*\|", line)
    if m:
        cur = m.group(1)
        doc_enums.setdefault(cur, []).append(m.group(2))
        continue
    m = re.match(r"^\|\s*\|\s*`([^`]+)`\s*\|", line)
    if m and cur:
        doc_enums[cur].append(m.group(1))

report("Enum co o chuong 03 nhung khong co trong schema.sql",
       set(doc_enums) - set(sql_enums))
report("Enum co trong schema.sql nhung khong co o chuong 03",
       set(sql_enums) - set(doc_enums))
diff_vals = []
for name in sorted(set(doc_enums) & set(sql_enums)):
    a, b = sql_enums[name], doc_enums[name]
    if a != b:
        diff_vals.append("%s: schema=%s | chuong03=%s" % (name, a, b))
report("Enum lech gia tri hoac lech thu tu", diff_vals)
print("  Tong: %d enum, %d gia tri" % (len(sql_enums), sum(len(v) for v in sql_enums.values())))

# ---------------------------------------------------------------- C. ma quyen
print("=" * 72)
print("C. Ma quyen: chuong 06 va chuong 07  ->  phan nap permission o schema.sql")

# Moi khoi INSERT INTO permission (V001 va cac migration them ma quyen sau, tu T3.C1 identity V005).
perm_blocks = re.findall(r"INSERT INTO permission \(code[^;]+;", sql, re.S)
assert perm_blocks, "khong tim thay INSERT INTO permission"
seeded = set()
for blk in perm_blocks:
    seeded |= set(re.findall(r"^\s*\('([a-z][a-z_0-9.]*)'", blk, re.M))

# ma quyen nhac trong tai lieu: chuoi trong backtick co dang <doi tuong>.<hanh dong>
# va co tien to la mot trong cac nhom da nap
prefixes = {c.split(".")[0] for c in seeded}
def perm_codes(text):
    found = set()
    for tok in re.findall(r"`([a-z][a-z_0-9]*(?:\.[a-z][a-z_0-9]*)+)`", text):
        if tok.split(".")[0] in prefixes and not tok.endswith((".sql", ".yaml", ".md", ".html")):
            found.add(tok)
    return found

# bo cac chuoi la ten cot dang bang.cot (vi du officer.password_algo).
# Chi bo khi CA hai phan deu dung: phan dau la ten bang, phan sau la ten cot
# cua luoc do. Nho vay listing.read_public van duoc coi la ma quyen du co bang
# ten listing, con officer.password_algo thi khong.
sql_columns = set()
for part in sql.split("CREATE TABLE ")[1:]:
    depth, started, body = 0, False, []
    for line in part.split("\n"):
        body.append(line)
        depth += line.count("(") - line.count(")")
        if "(" in line:
            started = True
        if started and depth <= 0:
            break
    for line in body:
        mm = re.match(r"^\s*([a-z][a-z_0-9]*)\s+[A-Za-z]", line)
        if mm and mm.group(1).upper() not in (
                "CONSTRAINT", "PRIMARY", "FOREIGN", "UNIQUE", "CHECK",
                "EXCLUDE", "LIKE", "PARTITION"):
            sql_columns.add(mm.group(1))

def is_column_ref(tok):
    parts = tok.split(".")
    return len(parts) == 2 and parts[0] in sql_tables and parts[1] in sql_columns

c06 = {t for t in perm_codes(d06) if not is_column_ref(t)}
c07 = {t for t in perm_codes(d07) if not is_column_ref(t)}
report("Ma quyen o chuong 06 khong co trong phan nap permission", c06 - seeded)
report("Ma quyen o chuong 07 khong co trong phan nap permission", c07 - seeded)
print("  Tong: %d ma da nap | chuong 06 nhac %d | chuong 07 nhac %d"
      % (len(seeded), len(c06), len(c07)))

# role_permission phai tro den ma da nap
rp_blocks = re.findall(r"INSERT INTO role_permission \(role_code[^;]+;", sql, re.S)
assert rp_blocks, "khong tim thay INSERT INTO role_permission"
grants = [g for blk in rp_blocks
          for g in re.findall(r"\('([a-z_]+)',\s*'([a-z][a-z_0-9.]*)'\)", blk)]
roles_seeded = set(re.findall(r"^\s*\('([a-z_]+)',", re.search(
    r"INSERT INTO role \(code[^;]+;", sql, re.S).group(0), re.M))
report("Dong role_permission tro den ma quyen chua nap",
       {p for r, p in grants if p not in seeded})
report("Dong role_permission tro den vai tro chua nap",
       {r for r, p in grants if r not in roles_seeded})
print("  Tong: %d dong gan quyen cho %d vai tro" % (len(grants), len({r for r, _ in grants})))

# ---------------------------------------------------------------- D. duong dan API
print("=" * 72)
print("D. Duong dan API: chuong 07  ->  specs/openapi.yaml")
try:
    import yaml
    spec = yaml.safe_load(rd(OPENAPI))
    oa = set(spec["paths"])
    doc_paths = set()
    for mt, p in re.findall(r"^(GET|POST|PUT|PATCH|DELETE)\s+(/api/v1/\S+)", d07, re.M):
        doc_paths.add(p.split("?")[0][len("/api/v1"):])
    report("Duong dan nhac o chuong 07 khong co trong openapi.yaml", doc_paths - oa)
    print("  Tong: %d duong dan o openapi.yaml | chuong 07 nhac %d"
          % (len(oa), len(doc_paths)))
except ImportError:
    print("  [BO QUA] khong co thu vien yaml")

print("=" * 72)
print("TONG SO CHO CON LECH:", fail)
sys.exit(1 if fail else 0)
