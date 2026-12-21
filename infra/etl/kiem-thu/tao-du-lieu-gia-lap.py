#!/usr/bin/env python3
"""Sinh dòng thay đổi CDC DỮ LIỆU GIẢ LẬP cho kiểm thử đường ETL (task T4.1).

Mọi tên, mã, số tiền dưới đây là dữ liệu giả lập để kiểm thử, không phải số liệu nghiệp vụ thật.
Định dạng giống hệt tệp reporting-service ghi vào Data Lake (Lake/CdcLakeWriter.cs): mỗi dòng
{"topic", "partition", "offset", "kafka_ts", "key", "value"}, value là thông điệp Debezium (pgoutput,
JsonConverter có vỏ schema/payload, decimal.handling.mode=string, time.precision.mode=adaptive).

Cách dùng: python3 -I tao-du-lieu-gia-lap.py <thư mục đích>
"""

import json
import os
import sys
from datetime import date, datetime, timezone

BRANCH = "00000000-0000-4000-8000-0000000b0001"


def ts(text):
    return datetime.fromisoformat(text).astimezone(timezone.utc).strftime("%Y-%m-%dT%H:%M:%S.%f") + "Z"


def days(text):
    return (date.fromisoformat(text) - date(1970, 1, 1)).days


class Topic:
    def __init__(self, name):
        self.name = name
        self.offset = 0
        self.lines = []

    def emit(self, op, row, lsn, before=None, duplicate=False):
        payload = {
            "before": before if op in ("u", "d") else None,
            "after": None if op == "d" else row,
            "source": {"connector": "postgresql", "lsn": lsn, "table": self.name.split(".")[-1]},
            "op": op,
            "ts_ms": 1764547200000 + lsn,
        }
        if op == "d":
            payload["before"] = row
        line = {
            "topic": self.name,
            "partition": 0,
            "offset": self.offset,
            "kafka_ts": "2026-12-01 00:00:00.000",
            "key": None,
            # Vỏ schema tối giản: dbt chỉ đọc payload.
            "value": {"schema": {"type": "struct", "optional": False}, "payload": payload},
        }
        self.offset += 1
        self.lines.append(line)
        if duplicate:
            # At-least-once: cùng sự kiện (cùng lsn) gửi lại ở offset sau.
            again = dict(line)
            again["offset"] = self.offset
            self.offset += 1
            self.lines.append(again)


def build():
    topics = {}

    def topic(name):
        return topics.setdefault(name, Topic(name))

    lsn = [1000]

    def next_lsn():
        lsn[0] += 10
        return lsn[0]

    units = [
        ("GL000", "Thành phố Giả lập", "city", None, "active", None, None),
        ("GL001", "Phường Giả lập A", "ward", "GL000", "active", None, "GL-CU-1"),
        ("GL002", "Xã Giả lập B", "commune", "GL000", "active", None, "GL-CU-2"),
        ("GL099", "Phường Giả lập Cũ", "ward", "GL000", "merged", "2025-06-30", "GL-CU-1"),
    ]
    for code, name, level, parent, status, valid_to, legacy in units:
        topic("gddd.land_parcel.admin_unit").emit("r", {
            "code": code, "name": name, "short_code": None, "level": level, "parent_code": parent,
            "status": status, "valid_from": days("2025-07-01") if status == "active" else days("2020-01-01"),
            "valid_to": days(valid_to) if valid_to else None, "previous_code": None, "legal_basis": None,
            "legacy_province_code": legacy, "created_at": ts("2025-07-01T00:00:00+07:00"),
            "updated_at": ts("2025-07-01T00:00:00+07:00"), "version": 1,
        }, next_lsn())

    for unit in ("GL001", "GL002"):
        topic("gddd.identity.registry_branch_coverage").emit("r", {
            "branch_id": BRANCH, "admin_unit_code": unit, "valid_from": days("2025-07-01"), "valid_to": None,
            "created_at": ts("2025-07-01T00:00:00+07:00"),
        }, next_lsn())

    for code, name in (("ODT", "Đất ở tại đô thị (giả lập)"), ("CLN", "Đất trồng cây lâu năm (giả lập)")):
        topic("gddd.land_parcel.land_type").emit("r", {
            "code": code, "name": name, "group_code": "GL", "default_term_type": "indefinite",
            "is_tradable": True, "sort_order": 1, "is_active": True,
            "created_at": ts("2025-07-01T00:00:00+07:00"), "updated_at": ts("2025-07-01T00:00:00+07:00"), "version": 1,
        }, next_lsn())

    parcels = [
        ("00000000-0000-4000-8000-0000000a0001", "GL001", "ODT", "100.00", True),
        ("00000000-0000-4000-8000-0000000a0002", "GL002", "CLN", "250.50", False),
        ("00000000-0000-4000-8000-0000000a0003", "GL001", "ODT", "80.00", True),
    ]
    for pid, unit, land_type, area, digitized in parcels:
        topic("gddd.shared.land_parcel").emit("r", {
            "id": pid, "parcel_code": "GL-" + pid[-4:], "map_sheet_no": "1", "parcel_no": pid[-2:],
            "admin_unit_code": unit, "land_type_code": land_type, "area_m2": area, "is_digitized": digitized,
            "trade_status": "tradable", "sync_status": "synced", "term_type": "indefinite",
            "updated_at": ts("2026-10-01T00:00:00+07:00"), "version": 1,
        }, next_lsn())

    def case(cid, ctype, state, parcel, unit, submitted, completed=None, price=None, publish=False, step=1, breached=False):
        return {
            "id": cid, "case_code": "GL-GL-001-" + cid[-3:], "case_type": ctype, "state": state, "step_no": step,
            "parcel_id": parcel, "admin_unit_code": unit, "admin_unit_provisional": False,
            "registry_branch_id": BRANCH, "declared_price_vnd": price, "declared_price_per_m2": None,
            "allow_price_publication": publish, "is_partial": False, "partial_area_m2": None,
            "submitted_at": ts(submitted) if submitted else None, "completed_at": ts(completed) if completed else None,
            "rejected_at": None, "sla_breached": breached, "updated_at": ts("2026-11-30T00:00:00+07:00"), "version": 1,
        }

    p1, p2, p3 = (p[0] for p in parcels)
    c1 = "00000000-0000-4000-8000-0000000c0001"
    c2 = "00000000-0000-4000-8000-0000000c0002"
    c3 = "00000000-0000-4000-8000-0000000c0003"
    c4 = "00000000-0000-4000-8000-0000000c0004"
    c5 = "00000000-0000-4000-8000-0000000c0005"
    c6 = "00000000-0000-4000-8000-0000000c0006"

    sync_errors = topic("gddd.land_parcel.sync_error_queue")
    sync_errors.emit("r", {
        "id": "00000000-0000-4000-8000-000000110001", "endpoint_code": "ilis", "sync_job_id": None,
        "error_code": "e_area_diff", "parcel_id": p1, "case_id": c1, "payment_transaction_id": None,
        "occurrence_count": 2, "first_seen_at": ts("2026-11-25T09:00:00+07:00"),
        "last_seen_at": ts("2026-11-26T10:00:00+07:00"), "status": "open",
        "resolution_action": None, "resolved_by": None, "resolved_at": None,
        "locked_parcel": True, "created_at": ts("2026-11-25T09:00:00+07:00"),
        "updated_at": ts("2026-11-26T10:00:00+07:00"), "version": 2,
        "admin_unit_code": "GL001", "treasury_reconciliation_id": None,
    }, next_lsn())
    sync_errors.emit("r", {
        "id": "00000000-0000-4000-8000-000000110002", "endpoint_code": "ilis", "sync_job_id": None,
        "error_code": "e_cert_not_found", "parcel_id": p2, "case_id": c2, "payment_transaction_id": None,
        "occurrence_count": 1, "first_seen_at": ts("2026-10-15T09:00:00+07:00"),
        "last_seen_at": ts("2026-10-15T09:00:00+07:00"), "status": "open",
        "resolution_action": None, "resolved_by": None, "resolved_at": None,
        "locked_parcel": False, "created_at": ts("2026-10-15T09:00:00+07:00"),
        "updated_at": ts("2026-10-15T09:00:00+07:00"), "version": 1,
        "admin_unit_code": "GL002", "treasury_reconciliation_id": None,
    }, next_lsn())
    sync_errors.emit("r", {
        "id": "00000000-0000-4000-8000-000000110003", "endpoint_code": "ilis", "sync_job_id": None,
        "error_code": "e_other", "parcel_id": p1, "case_id": c1, "payment_transaction_id": None,
        "occurrence_count": 1, "first_seen_at": ts("2026-11-02T09:00:00+07:00"),
        "last_seen_at": ts("2026-11-02T09:00:00+07:00"), "status": "resolved",
        "resolution_action": "confirm_platform", "resolved_by": BRANCH, "resolved_at": ts("2026-11-03T09:00:00+07:00"),
        "locked_parcel": False, "created_at": ts("2026-11-02T09:00:00+07:00"),
        "updated_at": ts("2026-11-03T09:00:00+07:00"), "version": 2,
        "admin_unit_code": "GL001", "treasury_reconciliation_id": None,
    }, next_lsn())
    tc = topic("gddd.shared.transaction_case")
    tc.emit("r", case(c1, "transfer", "completed", p1, "GL001", "2026-11-05T09:00:00+07:00",
                      "2026-11-25T10:00:00+07:00", "1000000000", True, 8), next_lsn())
    tc.emit("r", case(c2, "gift", "rejected", p2, "GL002", "2026-11-10T09:00:00+07:00"), next_lsn())
    tc.emit("r", case(c3, "transfer", "returned", p3, "GL001", "2026-11-12T09:00:00+07:00"), next_lsn())
    tc.emit("r", case(c4, "transfer", "draft", p3, "GL001", None), next_lsn())
    first = case(c5, "mortgage", "received", p3, "GL001", "2026-11-20T09:00:00+07:00", step=2)
    tc.emit("c", first, next_lsn())
    later = dict(first, state="verifying", step_no=3, sla_breached=True)
    tc.emit("u", later, next_lsn(), before=first, duplicate=True)
    gone = case(c6, "lease", "submitted", p2, "GL002", "2026-11-21T09:00:00+07:00")
    tc.emit("c", gone, next_lsn())
    tc.emit("d", gone, next_lsn())

    topic("gddd.transaction.case_state_history").emit("c", {
        "id": "00000000-0000-4000-8000-0000000d0001", "case_id": c1, "from_state": "draft", "to_state": "submitted",
        "action_code": "submit", "actor_kind": "citizen", "is_internal_note": False, "visible_to_citizen": True,
        "occurred_at": ts("2026-11-05T09:00:00+07:00"), "created_at": ts("2026-11-05T09:00:00+07:00"),
    }, next_lsn())

    vc = topic("gddd.transaction.verification_check")
    n = 0
    for cond in ("has_certificate", "no_dispute", "no_seizure", "within_term"):
        n += 1
        vc.emit("c", {
            "id": "00000000-0000-4000-8000-0000000e%04d" % n, "case_id": c1, "condition_code": cond,
            "legal_clause": "Điều 45 (giả lập)", "result": "pass", "is_preliminary": False, "data_source": "ilis",
            "checked_at": ts("2026-11-07T09:00:00+07:00"), "updated_at": ts("2026-11-07T09:00:00+07:00"), "version": 1,
        }, next_lsn())
    n += 1
    vc.emit("c", {
        "id": "00000000-0000-4000-8000-0000000e%04d" % n, "case_id": c1, "condition_code": "has_certificate",
        "legal_clause": "Điều 45 (giả lập)", "result": "fail", "is_preliminary": True, "data_source": "ilis",
        "checked_at": ts("2026-11-06T09:00:00+07:00"), "updated_at": ts("2026-11-06T09:00:00+07:00"), "version": 1,
    }, next_lsn())
    n += 1
    vc.emit("c", {
        "id": "00000000-0000-4000-8000-0000000e%04d" % n, "case_id": c2, "condition_code": "no_dispute",
        "legal_clause": "Điều 45 (giả lập)", "result": "fail", "is_preliminary": False, "data_source": "officer_manual",
        "checked_at": ts("2026-11-11T09:00:00+07:00"), "updated_at": ts("2026-11-11T09:00:00+07:00"), "version": 1,
    }, next_lsn())

    fee = topic("gddd.transaction.fee_item")
    fee.emit("c", {
        "id": "00000000-0000-4000-8000-0000000f0001", "case_id": c1, "fee_type": "registration_fee",
        "name": "Lệ phí trước bạ (giả lập)", "amount_vnd": "5000000", "payer_role": "transferee", "status": "paid",
        "paid_at": ts("2026-11-20T10:00:00+07:00"), "updated_at": ts("2026-11-20T10:00:00+07:00"), "version": 2,
    }, next_lsn())
    fee.emit("c", {
        "id": "00000000-0000-4000-8000-0000000f0002", "case_id": c1, "fee_type": "personal_income_tax",
        "name": "Thuế thu nhập cá nhân (giả lập)", "amount_vnd": "20000000", "payer_role": "transferor",
        "status": "unpaid", "paid_at": None, "updated_at": ts("2026-11-20T10:00:00+07:00"), "version": 1,
    }, next_lsn())

    topic("gddd.transaction.escrow_deposit").emit("c", {
        "id": "00000000-0000-4000-8000-000000100001", "case_id": c1, "amount_vnd": "100000000",
        "treasury_account_masked": "****0001", "status": "holding",
        "deposited_at": ts("2026-11-15T10:00:00+07:00"), "updated_at": ts("2026-11-15T10:00:00+07:00"), "version": 1,
    }, next_lsn())
    return topics


def main():
    if len(sys.argv) != 2:
        print(__doc__)
        return 2
    root = sys.argv[1]
    for name, t in build().items():
        folder = os.path.join(root, "cdc", name, "2026", "12", "01")
        os.makedirs(folder, exist_ok=True)
        path = os.path.join(folder, "p0-o%020d-%020d.ndjson" % (0, t.offset - 1))
        with open(path, "w", encoding="utf-8") as f:
            for line in t.lines:
                f.write(json.dumps(line, ensure_ascii=False) + "\n")
    return 0


if __name__ == "__main__":
    sys.exit(main())
