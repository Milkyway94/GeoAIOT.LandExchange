#!/usr/bin/env python3
"""Kiem tra hop dong su kien contracts/events/ doi chieu docs/04-api.md muc 4.2.

Chay: python3 -I contracts/events/kiem-tra-su-kien.py
Thoat 0 khi sach, 1 khi co loi. Chi dung thu vien chuan; neu co san goi
jsonschema thi kiem them metaschema 2020-12 va nap thu mot ban ghi mau cho
moi su kien (khong co goi thi bo qua phan nay va bao ro). Giai $ref giua cac
tep bang thu vien referencing (jsonschema >= 4.18, T1.C2); jsonschema.RefResolver
chi con la duong du phong cho jsonschema < 4.18 khong co referencing.
Kiem voi jsonschema moi nhat:
  docker run --rm -v "$PWD:/w" -w /w python:3.12-slim sh -c \
    "pip install -q jsonschema referencing pyyaml && python -I contracts/events/kiem-tra-su-kien.py"

Cac viec kiem:
  1. Moi su kien o chuong 04 muc 4.2 co dung mot schema trong schemas/, khong thua.
  2. Moi tep .json la JSON hop le, khai bao draft 2020-12.
  3. Moi $ref tro toi tep va JSON pointer co that (khong treo), khong tro ra ngoai.
  4. Schema su kien: ke thua vo chung, event_name/event_version/aggregate_type
     khop catalog, tap truong payload khop dung cot payload o chuong 04.
  5. Enum trong common/types khop dung specs/schema.sql (CREATE TYPE hoac CHECK).
  6. Khong co kieu number (tien la so nguyen dong), truong *_vnd dung kieu tien,
     ten truong snake_case, khong co ten truong du lieu ca nhan tho.
  7. catalog.yaml khop tep schema va chuong 04; su kien nghiep vu di Kafka (topic
     gddd.domain.<tien to>, transport.kafka.active = true, khong khoa dinh tuyen RabbitMQ;
     dead letter gddd.domain.dlt.<ten service nguyen van, giu hau to -service>);
     su kien doc_status = "cho_chuong_04" (de xuat, chua co o chuong 04, T1.C5) duoc
     vang mat o chuong 04: payload doi chieu voi payload_fields khai trong catalog; khi
     chuong 04 da co dong thi doi chieu chuong 04 nhu moi su kien khac.
     rabbitmq.yaml chi con tac vu nen va gui thong bao, moi queue co dead letter,
     khong queue nao gan ten su kien nghiep vu (T0.7, EV-01).
"""
import json
import os
import re
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.abspath(os.path.join(HERE, "..", ".."))
DOC = os.path.join(ROOT, "docs", "04-api.md")
SQL = os.path.join(ROOT, "specs", "schema.sql")
DRAFT = "https://json-schema.org/draft/2020-12/schema"
SNAKE = re.compile(r"^[a-z][a-z0-9_]*$")
PII_NAME = re.compile(r"(cccd|cmnd|national_id|id_number|identity_number|phone|email|full_name|"
                      r"date_of_birth|birth_date|home_address|permanent_address|passport)")

errors = []


def err(msg):
    errors.append(msg)


def rel(path):
    return os.path.relpath(path, ROOT)


# ---------------------------------------------------------------- YAML con
def _strip_comment(line):
    out, quote = [], False
    for i, ch in enumerate(line):
        if ch == '"' and (i == 0 or line[i - 1] != "\\"):
            quote = not quote
        if ch == "#" and not quote and (i == 0 or line[i - 1] in " \t"):
            break
        out.append(ch)
    return "".join(out).rstrip()


def _scalar(tok, where):
    tok = tok.strip()
    if tok.startswith('"'):
        if not tok.endswith('"') or len(tok) < 2:
            raise ValueError(f"{where}: chuỗi nháy kép không đóng: {tok}")
        return json.loads(tok)
    if tok.startswith("[") and tok.endswith("]"):
        inner = tok[1:-1].strip()
        if not inner:
            return []
        parts, buf, quote = [], [], False
        for ch in inner:
            if ch == '"':
                quote = not quote
            if ch == "," and not quote:
                parts.append("".join(buf))
                buf = []
            else:
                buf.append(ch)
        parts.append("".join(buf))
        return [_scalar(p, where) for p in parts]
    if tok in ("null", "~"):
        return None
    if tok == "true":
        return True
    if tok == "false":
        return False
    if re.fullmatch(r"-?\d+", tok):
        return int(tok)
    if re.search(r"[{}&*!|>'%@`]", tok[:1]) or ": " in tok:
        raise ValueError(f"{where}: giá trị ngoài tập con YAML: {tok}")
    return tok


def load_yaml_subset(path):
    """Doc tap con YAML ma catalog.yaml va rabbitmq.yaml dung. Gap cu phap khac thi bao loi."""
    lines = []
    with open(path, encoding="utf-8") as f:
        for no, raw in enumerate(f, 1):
            if "\t" in raw[: len(raw) - len(raw.lstrip())]:
                raise ValueError(f"{rel(path)}:{no}: thụt lề bằng tab")
            text = _strip_comment(raw.rstrip("\n"))
            if text.strip():
                lines.append((no, len(text) - len(text.lstrip(" ")), text.strip()))
    pos = [0]

    def block(indent):
        no, ind, text = lines[pos[0]]
        if ind != indent:
            raise ValueError(f"{rel(path)}:{no}: thụt lề không khớp")
        if text.startswith("- ") or text == "-":
            out = []
            while pos[0] < len(lines) and lines[pos[0]][1] == indent and lines[pos[0]][2].startswith("-"):
                no, ind, text = lines[pos[0]]
                rest = text[1:].strip()
                if not rest:
                    pos[0] += 1
                    out.append(block(lines[pos[0]][1]))
                elif re.match(r"^[A-Za-z_][\w.\-]*:( |$)", rest) or rest.startswith('"') and '":' in rest:
                    # phan tu la anh xa: dong dau nam cung dong voi "-"
                    lines[pos[0]] = (no, indent + 2, rest)
                    out.append(block(indent + 2))
                else:
                    out.append(_scalar(rest, f"{rel(path)}:{no}"))
                    pos[0] += 1
            return out
        out = {}
        while pos[0] < len(lines) and lines[pos[0]][1] == indent and not lines[pos[0]][2].startswith("- "):
            no, ind, text = lines[pos[0]]
            m = re.match(r'^("(?:[^"\\]|\\.)*"|[A-Za-z_][\w.\-]*):(?: (.*))?$', text)
            if not m:
                raise ValueError(f"{rel(path)}:{no}: dòng không phải khoá: {text}")
            key = json.loads(m.group(1)) if m.group(1).startswith('"') else m.group(1)
            if key in out:
                raise ValueError(f"{rel(path)}:{no}: khoá trùng {key}")
            pos[0] += 1
            if m.group(2) is not None and m.group(2).strip():
                out[key] = _scalar(m.group(2), f"{rel(path)}:{no}")
            elif pos[0] < len(lines) and lines[pos[0]][1] > indent:
                out[key] = block(lines[pos[0]][1])
            elif pos[0] < len(lines) and lines[pos[0]][1] == indent and lines[pos[0]][2].startswith("- "):
                out[key] = block(indent)
            else:
                out[key] = None
        return out

    result = block(0)
    if pos[0] != len(lines):
        raise ValueError(f"{rel(path)}:{lines[pos[0]][0]}: không đọc hết tệp")
    return result


# ---------------------------------------------------------------- chuong 04
def read_doc_events():
    text = open(DOC, encoding="utf-8").read()
    if "### 4.2 Sự kiện nội bộ" not in text:
        err("docs/04-api.md: không tìm thấy mục '### 4.2 Sự kiện nội bộ'")
        return {}
    sec = text.split("### 4.2 Sự kiện nội bộ", 1)[1]
    sec = re.split(r"\nQuy tắc tiêu thụ|\n#{2,3} ", sec, maxsplit=1)[0]
    out = {}
    for line in sec.splitlines():
        m = re.match(r"^\| `([a-z_]+\.[a-z_]+)` \| (.*?) \| (.*?) \| (.*) \|$", line)
        if not m:
            continue
        name, when, cons, payload = m.groups()
        if name in out:
            err(f"docs/04-api.md: sự kiện {name} xuất hiện hai lần")
        out[name] = {"when": when, "consumers": cons, "fields": re.findall(r"`([a-z_]+)`", payload)}
    return out


# ---------------------------------------------------------------- schema.sql
def read_sql_enums():
    src = open(SQL, encoding="utf-8").read()
    enums = {n: re.findall(r"'([^']*)'", body)
             for n, body in re.findall(r"CREATE TYPE\s+(\w+)\s+AS ENUM\s*\((.*?)\);", src, re.S)}
    checks = {}
    for m in re.finditer(r"CONSTRAINT\s+(\w+)\s+CHECK\s*\(", src):
        i, depth = m.end(), 1
        while depth and i < len(src):
            depth += {"(": 1, ")": -1}.get(src[i], 0)
            i += 1
        body = src[m.end():i - 1]
        if re.search(r"\bIN\s*\(", body):
            checks.setdefault(m.group(1), []).append(re.findall(r"'([^']*)'", body))
    return enums, checks


# ---------------------------------------------------------------- JSON va $ref
def load_json(path):
    try:
        with open(path, encoding="utf-8") as f:
            return json.load(f)
    except (OSError, json.JSONDecodeError) as e:
        err(f"{rel(path)}: JSON không hợp lệ: {e}")
        return None


def pointer(doc, ptr, where):
    if ptr in ("", "/"):
        return doc
    cur = doc
    for part in ptr.lstrip("/").split("/"):
        part = part.replace("~1", "/").replace("~0", "~")
        if isinstance(cur, dict) and part in cur:
            cur = cur[part]
        elif isinstance(cur, list) and part.isdigit() and int(part) < len(cur):
            cur = cur[int(part)]
        else:
            err(f"{where}: JSON pointer treo #{ptr}")
            return None
    return cur


def walk(node, fn, path=""):
    fn(node, path)
    if isinstance(node, dict):
        for k, v in node.items():
            walk(v, fn, f"{path}/{k}")
    elif isinstance(node, list):
        for i, v in enumerate(node):
            walk(v, fn, f"{path}/{i}")


def check_refs(path, doc, cache):
    def fn(node, where):
        if not (isinstance(node, dict) and "$ref" in node):
            return
        ref = node["$ref"]
        loc = f"{rel(path)}{where}"
        if re.match(r"^[a-z]+:", ref):
            err(f"{loc}: $ref ra ngoài contracts/events: {ref}")
            return
        file_part, _, frag = ref.partition("#")
        target_path = os.path.normpath(os.path.join(os.path.dirname(path), file_part)) if file_part else path
        if not target_path.startswith(HERE + os.sep):
            err(f"{loc}: $ref ra ngoài contracts/events: {ref}")
            return
        if target_path not in cache:
            if not os.path.isfile(target_path):
                err(f"{loc}: $ref treo, không có tệp {rel(target_path)}")
                return
            cache[target_path] = load_json(target_path)
        if cache[target_path] is not None:
            pointer(cache[target_path], frag, loc)
    walk(doc, fn)


def deref(node, base_path, cache):
    """Tra ve (node, path) sau khi lan theo $ref (mot nut chi co $ref va chu thich)."""
    while isinstance(node, dict) and "$ref" in node:
        file_part, _, frag = node["$ref"].partition("#")
        p = os.path.normpath(os.path.join(os.path.dirname(base_path), file_part)) if file_part else base_path
        if p not in cache:
            cache[p] = load_json(p)
        node, base_path = pointer(cache[p], frag, rel(p)), p
    return node, base_path


# ---------------------------------------------------------------- main
def main():
    doc_events = read_doc_events()
    enums, checks = read_sql_enums()
    cache = {}

    # 2. Moi tep JSON
    json_files = []
    for d, _, files in os.walk(HERE):
        for fn in files:
            if fn.endswith(".json"):
                json_files.append(os.path.join(d, fn))
    for p in sorted(json_files):
        doc = load_json(p)
        cache[p] = doc
        if doc is None:
            continue
        if doc.get("$schema") != DRAFT:
            err(f"{rel(p)}: thiếu \"$schema\": \"{DRAFT}\"")
        check_refs(p, doc, cache)

        def fn(node, where, p=p):
            if not isinstance(node, dict):
                return
            t = node.get("type")
            if t == "number" or (isinstance(t, list) and "number" in t):
                err(f"{rel(p)}{where}: kiểu number bị cấm (tiền và số đếm là số nguyên)")
            for k in (node.get("properties") or {}):
                if not SNAKE.match(k):
                    err(f"{rel(p)}{where}/properties/{k}: tên trường không phải snake_case")
                if PII_NAME.search(k):
                    err(f"{rel(p)}{where}/properties/{k}: tên trường gợi dữ liệu cá nhân thô (QT-E3)")
                if k.endswith("_vnd"):
                    v = json.dumps(node["properties"][k])
                    if "money_vnd" not in v:
                        err(f"{rel(p)}{where}/properties/{k}: trường tiền phải dùng kiểu money_vnd")
        walk(doc, fn)

    # 5. Enum
    types_path = os.path.join(HERE, "common", "types.v1.schema.json")
    types = cache.get(types_path) or {}
    for name, d in (types.get("$defs") or {}).items():
        src = d.get("x-source", "")
        if "enum" not in d:
            continue
        m1 = re.match(r"^specs/schema\.sql: CREATE TYPE (\w+)$", src)
        m2 = re.match(r"^specs/schema\.sql: CONSTRAINT (\w+)$", src)
        if m1:
            if enums.get(m1.group(1)) != d["enum"]:
                err(f"types $defs/{name}: khác enum {m1.group(1)} trong schema.sql: {enums.get(m1.group(1))}")
        elif m2:
            vals = checks.get(m2.group(1))
            if not vals or len(vals) != 1 or vals[0] != d["enum"]:
                err(f"types $defs/{name}: khác CHECK {m2.group(1)} trong schema.sql: {vals}")
        elif not src.startswith("docs/04-api.md"):
            err(f"types $defs/{name}: enum không ghi nguồn x-source hợp lệ")

    # Su kien de xuat chua co o chuong 04 (doc_status = cho_chuong_04, T1.C5)
    try:
        pre_catalog = load_yaml_subset(os.path.join(HERE, "catalog.yaml"))
    except (OSError, ValueError):
        pre_catalog = {}
    pending = {e.get("name"): e for e in pre_catalog.get("events") or []
               if e.get("doc_status") == "cho_chuong_04"}
    for n in pending:
        if n in doc_events:
            print(f"Ghi chú: {n} đã có ở docs/04-api.md mục 4.2, bỏ doc_status cho_chuong_04 ở catalog.yaml")
        elif not isinstance(pending[n].get("payload_fields"), list):
            err(f"catalog[{n}]: doc_status cho_chuong_04 phải khai payload_fields")

    # 1. Mot schema cho moi su kien
    sdir = os.path.join(HERE, "schemas")
    files = sorted(os.listdir(sdir)) if os.path.isdir(sdir) else []
    by_event = {}
    for fn in files:
        m = re.match(r"^([a-z_]+\.[a-z_]+)\.v(\d+)\.schema\.json$", fn)
        if not m:
            err(f"schemas/{fn}: tên tệp không theo mẫu <tên-sự-kiện>.v<n>.schema.json")
            continue
        by_event.setdefault(m.group(1), []).append((int(m.group(2)), fn))
    for name in doc_events:
        if name not in by_event:
            err(f"thiếu schema cho sự kiện {name}")
        elif len(by_event[name]) != 1:
            err(f"sự kiện {name} có {len(by_event[name])} schema, cần đúng một: {by_event[name]}")
    for name in by_event:
        if name not in doc_events and name not in pending:
            err(f"schema thừa: {name} không có ở docs/04-api.md mục 4.2")

    # 7. catalog
    try:
        catalog = load_yaml_subset(os.path.join(HERE, "catalog.yaml"))
        rabbit = load_yaml_subset(os.path.join(HERE, "rabbitmq.yaml"))
    except (OSError, ValueError) as e:
        err(f"đọc YAML: {e}")
        catalog, rabbit = {}, {}
    try:  # doi chieu bo doc rieng voi PyYAML neu co
        import yaml  # noqa: E402
        for fn, mine in (("catalog.yaml", catalog), ("rabbitmq.yaml", rabbit)):
            with open(os.path.join(HERE, fn), encoding="utf-8") as f:
                if yaml.safe_load(f) != mine:
                    err(f"{fn}: bộ đọc tập con và PyYAML cho kết quả khác nhau")
        yaml_note = "có PyYAML, đã đối chiếu bộ đọc"
    except ImportError:
        yaml_note = "không có PyYAML, chỉ dùng bộ đọc tập con"

    services = catalog.get("services") or []
    if len(services) != 9:
        err(f"catalog.services phải có đúng 9 service, có {len(services)}")
    cat_events = {}
    for e in catalog.get("events") or []:
        n = e.get("name")
        if n in cat_events:
            err(f"catalog: sự kiện {n} khai báo hai lần")
        cat_events[n] = e
    for n in doc_events:
        if n not in cat_events:
            err(f"catalog: thiếu sự kiện {n}")
    for n in cat_events:
        if n not in doc_events and n not in pending:
            err(f"catalog: sự kiện thừa {n}")

    env_path = os.path.join(HERE, "common", "envelope.v1.schema.json")
    envelope = cache.get(env_path) or {}
    env_req = set(envelope.get("required") or [])
    if catalog.get("envelope", {}).get("fields") != list(envelope.get("properties", {}).keys()):
        err("catalog.envelope.fields khác danh sách trường của common/envelope.v1.schema.json")

    for n, e in cat_events.items():
        d = doc_events.get(n)
        if d is None and n in pending:
            e0 = pending[n]
            d = {"when": e0.get("emitted_when"), "consumers": e0.get("consumers_doc"),
                 "fields": list(e0.get("payload_fields") or [])}
        if d is None:
            continue
        where = f"catalog[{n}]"
        sp = os.path.join(HERE, e.get("schema") or "")
        if not os.path.isfile(sp):
            err(f"{where}: schema {e.get('schema')} không tồn tại")
            continue
        m = re.search(r"\.v(\d+)\.schema\.json$", sp)
        if not m or int(m.group(1)) != e.get("version"):
            err(f"{where}: version {e.get('version')} khác số phiên bản trong tên tệp")
        if e.get("emitted_when") != d["when"]:
            err(f"{where}: emitted_when khác chương 04: {d['when']!r}")
        if e.get("consumers_doc") != d["consumers"]:
            err(f"{where}: consumers_doc khác chương 04: {d['consumers']!r}")
        if d["consumers"].strip() == "—" and e.get("consumers"):
            err(f"{where}: chương 04 không nêu người tiêu thụ nhưng catalog có")
        for s in (e.get("producers") or []) + (e.get("consumers") or []):
            if s not in services:
                err(f"{where}: {s} không thuộc chín service")
        if not e.get("producers"):
            err(f"{where}: thiếu producers")
        if "rabbitmq_routing_key" in e:
            err(f"{where}: sự kiện nghiệp vụ không đi RabbitMQ, bỏ rabbitmq_routing_key (EV-01)")
        if e.get("kafka_topic") != "gddd.domain." + n.split(".")[0]:
            err(f"{where}: kafka_topic không theo mẫu gddd.domain.<tiền tố>")

        sch = cache.get(sp)
        if not sch:
            continue
        refs = [x.get("$ref") for x in sch.get("allOf", [])]
        if "../common/envelope.v1.schema.json" not in refs:
            err(f"{rel(sp)}: không kế thừa vỏ chung qua allOf/$ref")
        if sch.get("unevaluatedProperties") is not False:
            err(f"{rel(sp)}: thiếu unevaluatedProperties: false ở gốc")
        props = sch.get("properties", {})
        if props.get("event_name", {}).get("const") != n:
            err(f"{rel(sp)}: event_name.const khác {n}")
        if props.get("event_version", {}).get("const") != e.get("version"):
            err(f"{rel(sp)}: event_version.const khác catalog")
        if props.get("aggregate_type", {}).get("const") != e.get("aggregate_type"):
            err(f"{rel(sp)}: aggregate_type.const khác catalog")
        payload = props.get("payload", {})
        pprops = payload.get("properties", {})
        if list(pprops) != d["fields"]:
            err(f"{rel(sp)}: trường payload {list(pprops)} khác chương 04 {d['fields']}")
        if payload.get("additionalProperties") is not False:
            err(f"{rel(sp)}: payload phải có additionalProperties: false")
        for r in payload.get("required", []):
            if r not in pprops:
                err(f"{rel(sp)}: required {r} không có trong properties")
        pk = e.get("partition_key") or ""
        scope, _, field = pk.partition(".")
        if scope == "envelope":
            if field not in env_req:
                err(f"{where}: partition_key {pk} không phải trường bắt buộc của vỏ")
        elif scope == "payload":
            if field not in payload.get("required", []):
                err(f"{where}: partition_key {pk} không phải trường bắt buộc của payload")
            else:
                node, _ = deref(pprops[field], sp, cache)
                if isinstance(node, dict) and "oneOf" in node:
                    err(f"{where}: partition_key {pk} có thể null")
        else:
            err(f"{where}: partition_key phải dạng envelope.<trường> hoặc payload.<trường>")

    # transport: Kafka cho su kien nghiep vu
    tr = catalog.get("transport") or {}
    kt = tr.get("kafka") or {}
    if tr.get("default") != "kafka" or kt.get("active") is not True:
        err("catalog.transport: sự kiện nghiệp vụ phải đi Kafka (default = kafka, kafka.active = true)")
    if kt.get("topic_pattern") != "gddd.domain.<tiền tố tên sự kiện>":
        err("catalog.transport.kafka.topic_pattern phải là gddd.domain.<tiền tố tên sự kiện>")
    if kt.get("dead_letter_topic_pattern") != "gddd.domain.dlt.<tên service tiêu thụ>":
        err("catalog.transport.kafka.dead_letter_topic_pattern phải là gddd.domain.dlt.<tên service tiêu thụ> (QT-E2)")
    # Quy uoc ten (T1.C2): ten service giu nguyen van trong danh sach services, ke ca hau to -service.
    for ex in kt.get("dead_letter_topic_examples") or []:
        if not (isinstance(ex, str) and ex.startswith("gddd.domain.dlt.")
                and ex[len("gddd.domain.dlt."):] in services):
            err(f"catalog.transport.kafka.dead_letter_topic_examples: {ex!r} không phải "
                "gddd.domain.dlt.<tên nguyên văn trong services>")
    for key in ("partitions", "replication_factor", "retention"):
        if kt.get(key) is not None:
            err(f"catalog.transport.kafka.{key} phải để null tới khi EV-02 có kết quả")
    kpol = tr.get("consumer_policy") or {}
    if kpol.get("max_retries") != 5 or kpol.get("dedup_key") != "event_id" or kpol.get("dedup_ttl_hours") != 24:
        err("catalog.transport.consumer_policy phải khớp QT-E1 (event_id, 24 giờ) và QT-E2 (5 lần)")

    # rabbitmq.yaml: chi tac vu nen va gui thong bao
    exchanges = {x.get("name"): x for x in rabbit.get("exchanges") or []}
    rt = tr.get("rabbitmq") or {}
    if rt.get("business_events") is not False:
        err("catalog.transport.rabbitmq.business_events phải là false (EV-01)")
    for k in ("task_exchange", "dead_letter_exchange"):
        if rt.get(k) not in exchanges:
            err(f"catalog.transport.rabbitmq.{k} = {rt.get(k)} không khai báo trong rabbitmq.yaml")
    qnames = set()
    for qd in rabbit.get("queues") or []:
        qn = qd.get("name")
        if qn in qnames:
            err(f"rabbitmq.yaml: queue {qn} trùng")
        qnames.add(qn)
        if qd.get("exchange") not in exchanges:
            err(f"rabbitmq.yaml: queue {qn} gắn exchange chưa khai báo {qd.get('exchange')}")
        dlx = qd.get("dead_letter_exchange")
        if dlx is not None and dlx not in exchanges:
            err(f"rabbitmq.yaml: queue {qn} dead_letter_exchange chưa khai báo {dlx}")
        if qd.get("consumer") not in services:
            err(f"rabbitmq.yaml: queue {qn} có consumer ngoài chín service")
        if qd.get("exchange") == rt.get("task_exchange") and dlx != rt.get("dead_letter_exchange"):
            err(f"rabbitmq.yaml: queue {qn} phải dead letter về {rt.get('dead_letter_exchange')} (QT-E2)")
        # T1.C3: khai tuong minh, khong dua vao mac dinh 20 lan giao lai cua quorum queue (4.x)
        if qd.get("queue_type") != "quorum" or not isinstance(qd.get("delivery_limit"), int):
            err(f"rabbitmq.yaml: queue {qn} phải khai queue_type quorum và delivery_limit số nguyên")
        elif dlx is None and qd.get("delivery_limit") != -1:
            err(f"rabbitmq.yaml: queue {qn} không có dead letter nên delivery_limit phải là -1 (QT-E2 không bỏ thông điệp)")
        elif dlx is not None and qd.get("delivery_limit") != (rabbit.get("consumer_policy") or {}).get("delivery_limit"):
            err(f"rabbitmq.yaml: queue {qn} delivery_limit lệch consumer_policy.delivery_limit")
        for b in qd.get("bindings") or []:
            if b in cat_events:
                err(f"rabbitmq.yaml: queue {qn} gắn sự kiện nghiệp vụ {b}; sự kiện đi Kafka (EV-01)")
    if not any(qd.get("exchange") == rt.get("dead_letter_exchange") for qd in rabbit.get("queues") or []):
        err("rabbitmq.yaml: không có queue nào đọc dead letter exchange")
    if not (rabbit.get("broker") or {}).get("min_version"):
        err("rabbitmq.yaml: thiếu broker.min_version")
    policy = rabbit.get("consumer_policy") or {}
    if policy.get("max_retries") != 5 or policy.get("dedup_key") != "event_id" or policy.get("dedup_ttl_hours") != 24:
        err("rabbitmq.yaml consumer_policy phải khớp QT-E1 (event_id, 24 giờ) và QT-E2 (5 lần)")

    # jsonschema (tuy chon). Chi chay khi phan kiem tinh da sach, vi $ref treo
    # hay JSON hong se lam validator nem ngoai le thay vi bao loi ro rang.
    if errors:
        js_note = "bỏ qua vì phần kiểm tĩnh còn lỗi"
    else:
        try:
            js_note = jsonschema_checks(cat_events, cache)
        except Exception as e:  # noqa: BLE001 - moi loi cua validator deu la loi hop dong
            err(f"jsonschema: {type(e).__name__}: {e}")
            js_note = "lỗi khi chạy validator"

    print(f"Sự kiện ở docs/04-api.md mục 4.2: {len(doc_events)}")
    print(f"Schema sự kiện trong schemas/: {sum(len(v) for v in by_event.values())}")
    print(f"Sự kiện trong catalog.yaml: {len(cat_events)}")
    print(f"Tệp JSON đã đọc: {len(json_files)}")
    print(f"YAML: {yaml_note}")
    print(f"jsonschema: {js_note}")
    if errors:
        print(f"\nLỖI ({len(errors)}):")
        for x in errors:
            print(" -", x)
        return 1
    print("SẠCH")
    return 0


# ---------------------------------------------------------------- jsonschema
SAMPLE_BY_DEF = {
    "uuid": "01932b90-4004-7d5e-bf60-718293a4b5c6",
    "timestamp": "2026-12-08T14:32:08+07:00",
    "date": "2026-12-31",
    "area_m2": "150.00",
    "share_ratio": "0.5000",
}


def sample(node, base, cache, name=""):
    """Sinh ban ghi nho nhat hop le de nap thu vao validator."""
    if isinstance(node, dict) and "$ref" in node:
        frag = node["$ref"].partition("#")[2]
        leaf = frag.rsplit("/", 1)[-1]
        if leaf in SAMPLE_BY_DEF:
            return SAMPLE_BY_DEF[leaf]
        tgt, tbase = deref({"$ref": node["$ref"]}, base, cache)
        merged = dict(tgt)
        merged.update({k: v for k, v in node.items() if k != "$ref"})
        return sample(merged, tbase, cache, name)
    if "const" in node:
        return node["const"]
    if "enum" in node:
        return node["enum"][0]
    if "allOf" in node and "properties" not in node:
        v = sample(node["allOf"][0], base, cache, name)
        if isinstance(v, int) and "minimum" in node:
            v = max(v, node["minimum"])
        return v
    if "oneOf" in node:
        return sample(node["oneOf"][0], base, cache, name)
    t = node.get("type")
    if isinstance(t, list):
        t = t[0]
    if t == "string":
        if name == "client_ip":
            return "203.0.113.10"
        if name == "event_name":
            return "case.created"
        if node.get("pattern") == "^[a-z][a-z0-9_]*$":
            return "land_parcel"
        if node.get("pattern") == "^[0-9a-f]{64}$":
            return "0" * 64
        if name == "action_code":
            return "case.approve"
        return "giá_trị_mẫu"
    if t == "integer":
        return node.get("minimum", 0)
    if t == "boolean":
        return False
    if t == "array":
        return [sample(node.get("items", {}), base, cache, name) for _ in range(node.get("minItems", 0))]
    if t == "object" or "properties" in node:
        return {k: sample(v, base, cache, k) for k, v in node.get("properties", {}).items()
                if k in node.get("required", [])}
    return {}


def make_validator_builder(jsonschema, store):
    """Tra ve (ham dung validator cho mot tep schema, ten co che giai $ref).

    Uu tien referencing (jsonschema >= 4.18): moi tep la mot Resource dang ky theo URI
    file://<duong dan tuyet doi>; validator bat dau tu {"$ref": <URI tep>} nen $ref tuong
    doi trong tep giai theo dung vi tri tep. RefResolver da hong tu jsonschema 4.18 nen
    chi dung khi khong co referencing (jsonschema < 4.18).
    """
    from jsonschema import Draft202012Validator
    try:
        from referencing import Registry, Resource
        from referencing.jsonschema import DRAFT202012
    except ImportError:
        def build_legacy(sp, sch):
            resolver = jsonschema.RefResolver(base_uri="file://" + sp, referrer=sch, store=store)
            return Draft202012Validator(sch, resolver=resolver)
        return build_legacy, "jsonschema.RefResolver (jsonschema < 4.18, không có referencing)"
    registry = Registry().with_resources(
        (uri, Resource.from_contents(doc, default_specification=DRAFT202012))
        for uri, doc in store.items())

    def build(sp, sch):
        return Draft202012Validator({"$ref": "file://" + sp}, registry=registry)
    return build, "referencing"


def jsonschema_checks(cat_events, cache):
    try:
        import jsonschema
        from jsonschema import Draft202012Validator
    except ImportError:
        return "không có gói jsonschema, bỏ qua kiểm metaschema và nạp thử"
    store = {}
    for p, d in cache.items():
        if d is not None:
            store["file://" + p] = d
    build, how = make_validator_builder(jsonschema, store)
    for p, d in cache.items():
        if d is None:
            continue
        try:
            Draft202012Validator.check_schema(d)
        except jsonschema.exceptions.SchemaError as e:
            err(f"{rel(p)}: sai metaschema 2020-12: {e.message}")
    tried = 0
    for n, e in cat_events.items():
        sp = os.path.join(HERE, e.get("schema") or "")
        sch = cache.get(sp)
        if not sch:
            continue
        v = build(sp, sch)
        env = cache[os.path.join(HERE, "common", "envelope.v1.schema.json")]
        inst = sample(env, os.path.join(HERE, "common", "envelope.v1.schema.json"), cache)
        inst["event_name"] = n
        inst["event_version"] = e["version"]
        inst["aggregate_type"] = e["aggregate_type"]
        inst["aggregate_id"] = SAMPLE_BY_DEF["uuid"]
        inst["actor"] = {"kind": "system", "id": None, "label": "Hệ thống"}
        inst["request_id"] = None
        inst["payload"] = sample(sch["properties"]["payload"], sp, cache)
        probs = [x.message for x in v.iter_errors(inst)]
        if probs:
            err(f"{rel(sp)}: bản ghi mẫu tối thiểu không qua: {probs[:3]}")
        # ca am: thoi diem khong mui gio, truong la o goc, truong la trong payload
        bad = [dict(inst, occurred_at="2026-12-08T14:32:08"), dict(inst, extra_field=1),
               dict(inst, payload=dict(inst["payload"], extra_field=1)), dict(inst, event_name="x.y")]
        for b in bad:
            if v.is_valid(b):
                err(f"{rel(sp)}: schema chấp nhận bản ghi sai (ca âm)")
        tried += 1
    return (f"có jsonschema, đã kiểm metaschema {len(cache)} tệp và nạp thử {tried} sự kiện "
            f"(1 ca dương, 4 ca âm mỗi sự kiện), giải $ref bằng {how}")


if __name__ == "__main__":
    sys.exit(main())
