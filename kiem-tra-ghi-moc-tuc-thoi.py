#!/usr/bin/env python3
"""Kiem tap loai ban ghi BAT BUOC ghi moc tuc thoi (anchor_mode = immediate) khop giua
hop dong va ma nguon (task T2.C10, ghi nhan G1 cua bao cao V2).

Nguon chuan: tap toi thieu ma trigger guard_system_setting giu cho khoa anchor_immediate, trong
migration MOI NHAT cua db/transaction/migrations/ co dinh nghia ham do. Doi chieu voi:
  1. docs/09-bao-mat.md   dau may doc  <!-- kiem-tra:ghi-moc-tuc-thoi=a,b,... -->
  2. docs/03-mo-hinh-du-lieu.md  cung dau may doc
  3. Go:   services-go/blockchain/internal/ledger/types.go   var MandatoryImmediate
           services-go/blockchain/internal/config/config.go  mac dinh GDDD_ANCHOR_IMMEDIATE_TYPES
           (mac dinh phai CHUA du tap bat buoc; duoc them loai)
  4. .NET: libs/dotnet/Gddd.Outbox/AuditRecorder.cs           MandatoryImmediateTypes

Script CHI DOC, khong sua tep nao. Thoat 0 khi moi nguon khop, 1 khi lech, 2 khi khong doc duoc nguon.
Chay tu bat ky dau: python3 -I kiem-tra-ghi-moc-tuc-thoi.py
"""
import os
import re
import sys

BASE = os.path.dirname(os.path.abspath(__file__))
MARK = re.compile(r"<!--\s*kiem-tra:ghi-moc-tuc-thoi\s*=\s*([a-z_,\s]+?)\s*-->")
# Loai da vao tap bat buoc o hop dong (db, docs) nhung ma nguon chua cap nhat. Ma nguon THIEU dung loai trong
# danh sach nay thi ghi [CHO] va khong tinh la lech; thieu loai khac van la lech. Xoa dong khi ma nguon da co.
# docs/09 muc 9.6. Khong bao gio dung danh sach nay de bot loai khoi tap cua db hay docs.
CHO_MA_NGUON = {
    "privacy_request_decision": "T4.C1 (tu bao cao T4.9): services-go/blockchain MandatoryImmediate, "
    "GDDD_ANCHOR_IMMEDIATE_TYPES va libs/dotnet/Gddd.Outbox AuditRecorder.MandatoryImmediateTypes phai them",
}


def doc(path):
    with open(os.path.join(BASE, path), encoding="utf-8") as f:
        return f.read()


def nguon_db():
    """Tap toi thieu trong ham guard_system_setting cua migration moi nhat."""
    thu_muc = os.path.join(BASE, "db/transaction/migrations")
    tep = sorted(
        (t for t in os.listdir(thu_muc) if re.match(r"V\d+__.*\.sql$", t)),
        key=lambda t: int(re.match(r"V(\d+)", t).group(1)))
    tap, noi = None, None
    for t in tep:
        s = doc(f"db/transaction/migrations/{t}")
        if "FUNCTION guard_system_setting" not in s:
            continue
        m = re.search(r"NEW\.key\s*=\s*'anchor_immediate'.*?NEW\.value\s*@>\s*'(\[[^']*\])'", s, re.S)
        if m:
            tap, noi = set(re.findall(r'"([a-z_]+)"', m.group(1))), f"db/transaction/migrations/{t}"
    if not tap:
        raise ValueError("khong tim thay tap toi thieu anchor_immediate trong guard_system_setting")
    return tap, noi


def nguon_dau(path):
    m = MARK.findall(doc(path))
    if len(m) != 1:
        raise ValueError(f"{path}: can dung mot dau <!-- kiem-tra:ghi-moc-tuc-thoi=... -->, thay {len(m)}")
    return {x.strip() for x in m[0].split(",") if x.strip()}


def nguon_go():
    s = doc("services-go/blockchain/internal/ledger/types.go")
    hang = dict(re.findall(r"\b(Record[A-Za-z]+)\s+RecordType\s*=\s*\"([a-z_]+)\"", s))
    m = re.search(r"var\s+MandatoryImmediate\s*=\s*\[\]RecordType\{([^}]*)\}", s)
    if not m:
        raise ValueError("types.go: khong thay var MandatoryImmediate")
    ten = re.findall(r"\b(Record[A-Za-z]+)\b", m.group(1))
    thieu = [t for t in ten if t not in hang]
    if thieu:
        raise ValueError(f"types.go: hang khong ro gia tri {thieu}")
    tap = {hang[t] for t in ten}
    c = doc("services-go/blockchain/internal/config/config.go")
    m = re.search(r'env:"GDDD_ANCHOR_IMMEDIATE_TYPES"\s+default:"([a-z_,]*)"', c)
    if not m:
        raise ValueError("config.go: khong thay mac dinh GDDD_ANCHOR_IMMEDIATE_TYPES")
    mac_dinh = {x for x in m.group(1).split(",") if x}
    return tap, mac_dinh


def snake(pascal):
    return re.sub(r"(?<!^)(?=[A-Z])", "_", pascal).lower()


def nguon_dotnet():
    s = doc("libs/dotnet/Gddd.Outbox/AuditRecorder.cs")
    m = re.search(r"MandatoryImmediateTypes\s*\{[^}]*\}\s*=\s*new\s+HashSet<LedgerRecordType>\s*\{([^}]*)\}", s)
    if not m:
        raise ValueError("AuditRecorder.cs: khong thay MandatoryImmediateTypes")
    return {snake(x) for x in re.findall(r"LedgerRecordType\.([A-Za-z]+)", m.group(1))}


def main():
    loi = []
    try:
        chuan, noi = nguon_db()
        docs09 = nguon_dau("docs/09-bao-mat.md")
        docs03 = nguon_dau("docs/03-mo-hinh-du-lieu.md")
        go, go_mac_dinh = nguon_go()
        dotnet = nguon_dotnet()
    except (OSError, ValueError) as e:
        print(f"[LOI] khong doc duoc nguon: {e}")
        return 2

    print(f"Nguon chuan ({noi}): {sorted(chuan)}")
    cho = set(CHO_MA_NGUON) & chuan
    for ten, tap, la_ma in (("docs/09 dau may doc", docs09, False), ("docs/03 dau may doc", docs03, False),
                            ("Go ledger.MandatoryImmediate", go, True),
                            ("NET AuditRecorder.MandatoryImmediateTypes", dotnet, True)):
        thieu = chuan - tap
        thieu_cho = thieu & cho if la_ma else set()
        thieu_that = thieu - thieu_cho
        if not thieu_that and tap <= chuan:
            print(f"[KHOP] {ten}")
            for t in sorted(thieu_cho):
                print(f"[CHO]  {ten}: chua co {t} — {CHO_MA_NGUON[t]}")
        else:
            loi.append(ten)
            print(f"[LECH] {ten}: thieu {sorted(thieu_that)}, thua {sorted(tap - chuan)}")
    thieu_md = chuan - go_mac_dinh
    if not (thieu_md - cho):
        print(f"[KHOP] Go mac dinh GDDD_ANCHOR_IMMEDIATE_TYPES chua du tap bat buoc ({sorted(go_mac_dinh)})")
        for t in sorted(thieu_md):
            print(f"[CHO]  Go mac dinh GDDD_ANCHOR_IMMEDIATE_TYPES: chua co {t} — {CHO_MA_NGUON[t]}")
    else:
        loi.append("Go mac dinh GDDD_ANCHOR_IMMEDIATE_TYPES")
        print(f"[LECH] Go mac dinh GDDD_ANCHOR_IMMEDIATE_TYPES thieu {sorted(thieu_md - cho)}")

    if loi:
        print(f"KET QUA: {len(loi)} nguon lech")
        return 1
    print("KET QUA: SACH")
    return 0


if __name__ == "__main__":
    sys.exit(main())
