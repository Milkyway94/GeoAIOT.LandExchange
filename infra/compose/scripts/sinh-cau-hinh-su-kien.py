#!/usr/bin/env python3
"""Sinh cấu hình Kafka và RabbitMQ cho Docker Compose từ hợp đồng sự kiện.

Nguồn (không sửa ở đây): contracts/events/catalog.yaml, contracts/events/rabbitmq.yaml.
Đích: infra/compose/kafka/topics.txt, infra/compose/rabbitmq/definitions.json.

Chạy:  python3 -I infra/compose/scripts/sinh-cau-hinh-su-kien.py          # ghi tệp
       python3 -I infra/compose/scripts/sinh-cau-hinh-su-kien.py --check  # thoát 1 nếu tệp lệch nguồn

Cần gói PyYAML. Máy không có thì chạy qua Docker (make gen-events làm việc này).
"""
from __future__ import annotations

import json
import os
import sys

import yaml

ROOT = os.path.abspath(os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "..", ".."))
CATALOG = os.path.join(ROOT, "contracts", "events", "catalog.yaml")
RABBIT = os.path.join(ROOT, "contracts", "events", "rabbitmq.yaml")
TOPICS_OUT = os.path.join(ROOT, "infra", "compose", "kafka", "topics.txt")
DEFS_OUT = os.path.join(ROOT, "infra", "compose", "rabbitmq", "definitions.json")
VHOST = "/"


def load(path: str) -> dict:
    with open(path, encoding="utf-8") as fh:
        return yaml.safe_load(fh)


def kafka_topics(catalog: dict) -> str:
    kafka = catalog["transport"]["kafka"]
    prefix = "gddd.domain."
    domain = sorted({e["kafka_topic"] for e in catalog["events"] if e.get("kafka_topic")})
    bad = [t for t in domain if not t.startswith(prefix)]
    if bad:
        raise SystemExit(f"topic không theo mẫu {kafka['topic_pattern']}: {bad}")
    dlt_pattern = kafka["dead_letter_topic_pattern"]
    placeholder = "<tên service tiêu thụ>"
    if placeholder not in dlt_pattern:
        raise SystemExit(f"dead_letter_topic_pattern đổi dạng: {dlt_pattern}")
    consumers = sorted({c for e in catalog["events"] for c in (e.get("consumers") or [])})
    dlt = [dlt_pattern.replace(placeholder, c) for c in consumers]
    lines = [
        "# SINH TỰ ĐỘNG từ contracts/events/catalog.yaml bằng infra/compose/scripts/sinh-cau-hinh-su-kien.py.",
        "# Không sửa tay. Mỗi dòng một topic.",
        "# Topic sự kiện nghiệp vụ: transport.kafka.topic_pattern, trường kafka_topic của từng sự kiện.",
        "# Topic dead letter: transport.kafka.dead_letter_topic_pattern, mỗi service tiêu thụ một topic (đề xuất, QT-E2).",
        "# Số phân vùng, hệ số nhân bản, thời gian giữ: CẦN CHỐT: EV-02 (catalog để null).",
        "# Máy phát triển dùng KAFKA_TOPIC_PARTITIONS trong .env, hệ số nhân bản 1.",
    ]
    return "\n".join(lines + domain + dlt) + "\n"


def queue_args(q: dict, policy: dict) -> dict:
    args = {}
    if policy.get("queue_type") == "quorum":
        args["x-queue-type"] = "quorum"
        if q.get("dead_letter_exchange"):
            args["x-delivery-limit"] = int(policy["delivery_limit"])
    if q.get("dead_letter_exchange"):
        args["x-dead-letter-exchange"] = q["dead_letter_exchange"]
    return args


def rabbit_definitions(rabbit: dict) -> str:
    policy = rabbit["consumer_policy"]
    exchange_names = {x["name"] for x in rabbit["exchanges"]}
    exchanges = [{
        "name": x["name"], "vhost": VHOST, "type": x["type"], "durable": bool(x["durable"]),
        "auto_delete": False, "internal": False, "arguments": {},
    } for x in rabbit["exchanges"]]
    queues, bindings = [], []
    for q in rabbit["queues"]:
        if q["exchange"] not in exchange_names:
            raise SystemExit(f"queue {q['name']} gắn exchange không khai báo: {q['exchange']}")
        dlx = q.get("dead_letter_exchange")
        if dlx and dlx not in exchange_names:
            raise SystemExit(f"queue {q['name']} có dead letter exchange không khai báo: {dlx}")
        queues.append({"name": q["name"], "vhost": VHOST, "durable": bool(q["durable"]),
                       "auto_delete": False, "arguments": queue_args(q, policy)})
        for key in q["bindings"]:
            bindings.append({"source": q["exchange"], "vhost": VHOST, "destination": q["name"],
                             "destination_type": "queue", "routing_key": key, "arguments": {}})
    doc = {
        "_comment": ("SINH TỰ ĐỘNG từ contracts/events/rabbitmq.yaml bằng "
                     "infra/compose/scripts/sinh-cau-hinh-su-kien.py. Không sửa tay. "
                     "Không chứa người dùng hay mật khẩu; rabbitmq-init nạp qua HTTP API."),
        "exchanges": exchanges, "queues": queues, "bindings": bindings,
    }
    return json.dumps(doc, ensure_ascii=False, indent=2) + "\n"


def main(argv: list[str]) -> int:
    check = "--check" in argv
    outputs = {
        TOPICS_OUT: kafka_topics(load(CATALOG)),
        DEFS_OUT: rabbit_definitions(load(RABBIT)),
    }
    stale = []
    for path, content in outputs.items():
        current = open(path, encoding="utf-8").read() if os.path.exists(path) else None
        if current == content:
            continue
        if check:
            stale.append(os.path.relpath(path, ROOT))
            continue
        os.makedirs(os.path.dirname(path), exist_ok=True)
        with open(path, "w", encoding="utf-8") as fh:
            fh.write(content)
        sys.stdout.write(f"đã ghi {os.path.relpath(path, ROOT)}\n")
    if stale:
        sys.stderr.write("Tệp sinh lệch hợp đồng, chạy make gen-events: " + ", ".join(stale) + "\n")
        return 1
    sys.stdout.write("Cấu hình sự kiện khớp hợp đồng.\n")
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
