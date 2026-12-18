#!/usr/bin/env python3
"""Sinh coto-ttc.sql: cập nhật 3.461 thửa Cô Tô đã khớp từ tệp TTC.xlsx
("tổng hợp dữ liệu đã đẩy lên TTC.xlsx", sheet Data_TongHop) vào bản demo:
địa chỉ, loại đất chính, diện tích pháp lý, thời hạn, nguồn gốc, hình thức sử dụng,
chủ sử dụng (kể cả vợ/chồng), Giấy chứng nhận (số serial/số vào sổ, ngày cấp, loại GCN).

KHÔNG ghi số giấy tờ/CCCD/CMND thô vào SQL: chỉ ghi bản che (national_id_masked).
Không sinh mã giả: chỉ cập nhật trường có trong nguồn; thiếu thì giữ nguyên dữ liệu cũ.
Chạy: python3 -I infra/compose/gia-lap/tao-coto-ttc-sql.py
Tệp sinh ra coto-ttc.sql chứa tên/địa chỉ thật trong nguồn, không commit vào git.
"""
import calendar
import collections
import datetime as dt
import os
import re
import sys

import openpyxl

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.abspath(os.path.join(HERE, "..", "..", ".."))
SRC = os.path.join(ROOT, "docs", "geo_coto", "tổng hợp dữ liệu đã đẩy lên TTC.xlsx")
OUT = os.path.join(HERE, "coto-ttc.sql")
SHEET = "Data_TongHop"

BUILT = {"SKC", "SKX", "TSC", "DGT", "DTL", "DNL", "DGD", "DYT", "DVH", "DTT", "DKV", "DCH", "DCP",
         "DCK", "DCS", "DSH", "DSK", "DDT", "DTS", "DBV", "TIN", "TON", "NTD", "CQP", "CAN", "PNK",
         "QPN", "OTC", "CHN", "NCS", "CSK", "DDD", "DVB"}
LUA = {"LUC", "LUK", "LUA"}
PERENNIAL = {"CLN", "LNC", "LNK", "LNQ", "LMU"}
AGRI_OTHER = {"BHK", "HNK", "NHK", "NTS", "TSN", "NKH", "RPN", "RPH", "RPM", "RPK", "RPT", "RSM",
              "RSN", "RST", "RSK", "RSX", "RDR", "BCS", "COC", "SON", "MNC", "MCS", "DRA", "LDT"}
MASK_CHAR = "\u2022"


def norm(v):
    if v is None:
        return ""
    if isinstance(v, bool):
        return str(v)
    if isinstance(v, float) and v.is_integer():
        return str(int(v))
    return re.sub(r"\s+", " ", str(v)).strip()


def col(r, i):
    return r[i - 1] if len(r) >= i else None


def sql_lit(s):
    return "'" + s.replace("'", "''") + "'"


def mask_id(raw):
    raw = norm(raw)
    if not raw:
        return ""
    if len(raw) <= 7:
        return MASK_CHAR * len(raw)
    return raw[:4] + MASK_CHAR * (len(raw) - 7) + raw[-3:]


def map_land_type(raw):
    tokens = {t.strip() for t in raw.replace(" ", "").split("+") if t.strip()}
    for code in ("ODT", "ONT"):
        if code in tokens:
            return code
    if "TMD" in tokens:
        return "TMD"
    if tokens & BUILT:
        return "SKC"
    if tokens & LUA:
        return "LUA"
    if tokens & PERENNIAL:
        return "CLN"
    if tokens - AGRI_OTHER:
        raise ValueError("mã loại đất chưa phân nhóm: %r" % raw)
    return "NNP"


def parse_area(raw):
    s = norm(raw).replace(" ", "")
    if not s:
        return None
    if "," in s and "." in s:
        # 1.234,56 kiểu Việt Nam
        s = s.replace(".", "").replace(",", ".")
    elif "," in s:
        s = s.replace(",", ".")
    try:
        v = float(s)
    except ValueError:
        return None
    return v if v > 0 else None


def parse_date(v):
    if v is None:
        return None
    if isinstance(v, dt.datetime):
        return v.date()
    if isinstance(v, dt.date):
        return v
    if isinstance(v, (int, float)):
        return None  # chỉ có năm/số, không đủ ngày
    s = norm(v)
    m = re.match(r"^(\d{1,2})/(\d{1,2})/(\d{4})$", s)
    if m:
        d, mo, y = (int(x) for x in m.groups())
        try:
            return dt.date(y, mo, d)
        except ValueError:
            return None
    m = re.match(r"^(\d{4})-(\d{2})-(\d{2})(?:[ T].*)?$", s)
    if m:
        try:
            return dt.date(int(m.group(1)), int(m.group(2)), int(m.group(3)))
        except ValueError:
            return None
    return None


def parse_term(raw):
    """Trả ('indefinite', None) | ('fixed_term', date) | None (không đoán)."""
    s = norm(raw)
    if not s:
        return None
    sl = s.lower()
    if sl in ("lâu dài",):
        return ("indefinite", None)
    m = re.search(r"đến ngày\s*(\d{1,2})/(\d{1,2})/(\d{4})", sl)
    if m:
        d, mo, y = (int(x) for x in m.groups())
        try:
            return ("fixed_term", dt.date(y, mo, d))
        except ValueError:
            return None
    m = re.match(r"^(\d{1,2})/(\d{1,2})/(\d{4})$", sl)
    if m:
        d, mo, y = (int(x) for x in m.groups())
        try:
            return ("fixed_term", dt.date(y, mo, d))
        except ValueError:
            return None
    m = re.search(r"đến năm\s*(\d{4})", sl)
    if m:
        return ("fixed_term", dt.date(int(m.group(1)), 12, 31))
    m = re.search(r"đến tháng\s*(\d{1,2})\s*(?:năm|/)\s*(\d{4})", sl)
    if m:
        mo, y = int(m.group(1)), int(m.group(2))
        if 1 <= mo <= 12:
            return ("fixed_term", dt.date(y, mo, calendar.monthrange(y, mo)[1]))
    return None


def main():
    wb = openpyxl.load_workbook(SRC, read_only=True, data_only=True)
    ws = wb[SHEET]
    rows = list(ws.iter_rows(values_only=True))
    data = rows[4:]
    out_rows = []
    skipped = collections.Counter()
    matched = 0
    for r in data:
        sheet = norm(col(r, 44))
        parcel = norm(col(r, 43))
        if not sheet or not parcel:
            skipped["thiếu tờ/thửa"] += 1
            continue
        code = "CT-%s-%s" % (sheet.replace(" ", "-"), parcel.replace(" ", "-"))
        full_name = norm(col(r, 9))
        if not full_name:
            skipped["thiếu họ tên"] += 1
            continue
        matched += 1
        addr = norm(col(r, 94)) or norm(col(r, 22))
        lt_raw = norm(col(r, 54))
        lt = map_land_type(lt_raw) if lt_raw else ""
        area = parse_area(col(r, 53)) or parse_area(col(r, 52))
        term = parse_term(col(r, 58))
        use_origin = norm(col(r, 61))
        dtsd = norm(col(r, 6))
        id_type = norm(col(r, 13))
        owner_kind = "organization" if "tổ chức" in id_type.lower() else "citizen"
        spouse_name = norm(col(r, 26))
        spouse_id = mask_id(col(r, 31))
        hgd = norm(col(r, 7))
        if dtsd == "TCQ":
            ownership = "sole"
        elif hgd == "1" or spouse_name:
            ownership = "joint_household"
        else:
            ownership = "sole"
        cert_no = norm(col(r, 2)) or norm(col(r, 100))
        cert_date = parse_date(col(r, 106)) or parse_date(col(r, 102))
        out_rows.append({
            "code": code, "addr": addr, "lt": lt, "area": area,
            "term_type": term[0] if term else "", "term_end": term[1].isoformat() if term and term[1] else "",
            "use_origin": use_origin, "ownership": ownership,
            "owner_kind": owner_kind, "owner_name": full_name,
            "owner_masked": mask_id(col(r, 14)),
            "spouse_name": spouse_name, "spouse_masked": spouse_id,
            "cert_no": cert_no, "cert_date": cert_date.isoformat() if cert_date else "",
        })
    print("TTC rows:", len(data), "chuẩn bị cập nhật:", matched, "bỏ:", dict(skipped))
    print("loại đất:", dict(collections.Counter(x["lt"] for x in out_rows)))
    print("có GCN:", sum(1 for x in out_rows if x["cert_no"]), "có vợ/chồng:", sum(1 for x in out_rows if x["spouse_name"]))

    def tsv(v):
        s = "" if v is None else str(v)
        if "\t" in s or "\n" in s or "\r" in s:
            sys.exit("ký tự điều khiển trong giá trị: %r" % s)
        return s

    lines = []
    for x in out_rows:
        lines.append("\t".join(tsv(x[k]) for k in (
            "code", "addr", "lt", "area", "term_type", "term_end", "use_origin", "ownership",
            "owner_kind", "owner_name", "owner_masked", "spouse_name", "spouse_masked", "cert_no", "cert_date")))

    sql = """-- CẬP NHẬT DỮ LIỆU CÔ TÔ TỪ TTC.xlsx (sheet Data_TongHop) — sinh bởi tao-coto-ttc-sql.py.
-- Chỉ cập nhật bản ghi đã có trong shared.land_parcel (khớp theo mã CT-<tờ>-<thửa>); không tạo thửa mới.
-- Không chứa số giấy tờ thô; chỉ bản che. Không đổi hình học/diện tích bản đồ; diện tích cập nhật là diện tích pháp lý.
-- Tệp sinh có tên/địa chỉ thật từ nguồn người dùng cung cấp, không commit vào git.
BEGIN;
SET LOCAL search_path = shared, land_parcel, common, identity, "transaction", public;

CREATE TEMP TABLE ttc_update (
  code text PRIMARY KEY, addr text, lt text, area text,
  term_type text, term_end text, use_origin text, ownership text,
  owner_kind text, owner_name text, owner_masked text,
  spouse_name text, spouse_masked text, cert_no text, cert_date text
) ON COMMIT DROP;

COPY ttc_update FROM STDIN;
""" + "\n".join(lines) + r"""
\.
-- Chỉ giữ các mã thực sự có trong shared.land_parcel (bỏ qua bản ghi không khớp thửa trên bản đồ).
DELETE FROM ttc_update t WHERE NOT EXISTS (SELECT 1 FROM shared.land_parcel p WHERE p.parcel_code = t.code);

UPDATE shared.land_parcel p
   SET address_text = COALESCE(NULLIF(btrim(t.addr), ''), p.address_text),
       land_type_code = COALESCE(NULLIF(t.lt, ''), p.land_type_code),
       area_m2 = COALESCE(NULLIF(t.area, '')::numeric, p.area_m2),
       use_origin = COALESCE(NULLIF(btrim(t.use_origin), ''), p.use_origin),
       ownership_form = CASE WHEN t.ownership IN ('sole', 'joint_household', 'co_owned')
                             THEN t.ownership::ownership_form ELSE p.ownership_form END,
       term_type = CASE WHEN t.term_type IN ('indefinite', 'fixed_term')
                        THEN t.term_type::land_use_term_type ELSE p.term_type END,
       term_end_date = CASE
         WHEN t.term_type = 'indefinite' THEN NULL
         WHEN t.term_type = 'fixed_term' AND NULLIF(t.term_end, '') IS NOT NULL THEN t.term_end::date
         ELSE p.term_end_date END
  FROM ttc_update t
 WHERE p.parcel_code = t.code;

-- Giấy chứng nhận: số serial (hoặc số vào sổ nếu thiếu serial), ngày cấp; cơ quan cấp là UBND đặc khu Cô Tô.
INSERT INTO land_parcel.certificate
  (id, parcel_id, certificate_no, issued_date, issued_by, status, issued_address_text,
   issued_admin_unit_code, area_m2, term_type, term_end_date, synced_at)
SELECT md5('coto-cert:' || t.code)::uuid, p.id, t.cert_no, NULLIF(t.cert_date, '')::date,
       'Ủy ban nhân dân đặc khu Cô Tô', 'issued'::certificate_status,
       COALESCE(NULLIF(btrim(t.addr), ''), p.address_text), '7192',
       COALESCE(NULLIF(t.area, '')::numeric, p.area_m2), p.term_type, p.term_end_date, now()
  FROM ttc_update t JOIN shared.land_parcel p ON p.parcel_code = t.code
 WHERE btrim(t.cert_no) <> ''
ON CONFLICT (id) DO UPDATE
   SET certificate_no = EXCLUDED.certificate_no,
       issued_date = EXCLUDED.issued_date,
       issued_by = EXCLUDED.issued_by,
       issued_address_text = EXCLUDED.issued_address_text,
       area_m2 = EXCLUDED.area_m2,
       term_type = EXCLUDED.term_type,
       term_end_date = EXCLUDED.term_end_date,
       synced_at = now();

-- Chủ sử dụng chính (và vợ/chồng nếu nguồn có ghi): thay bộ chủ sử dụng cũ của các thửa được cập nhật.
DELETE FROM land_parcel.parcel_owner
 WHERE parcel_id IN (SELECT p.id FROM shared.land_parcel p JOIN ttc_update t ON t.code = p.parcel_code);

INSERT INTO land_parcel.parcel_owner
  (id, parcel_id, certificate_id, owner_kind, full_name, national_id_masked, is_primary, match_status, synced_at)
SELECT md5('coto-owner:' || t.code || ':1')::uuid, p.id,
       CASE WHEN btrim(t.cert_no) <> '' THEN md5('coto-cert:' || t.code)::uuid ELSE NULL END,
       t.owner_kind::party_kind, t.owner_name, NULLIF(btrim(t.owner_masked), ''), true, 'matched', now()
  FROM ttc_update t JOIN shared.land_parcel p ON p.parcel_code = t.code
 WHERE btrim(t.owner_name) <> '';

INSERT INTO land_parcel.parcel_owner
  (id, parcel_id, certificate_id, owner_kind, full_name, national_id_masked, is_primary, match_status, synced_at)
SELECT md5('coto-owner:' || t.code || ':2')::uuid, p.id,
       CASE WHEN btrim(t.cert_no) <> '' THEN md5('coto-cert:' || t.code)::uuid ELSE NULL END,
       'citizen'::party_kind, t.spouse_name, NULLIF(btrim(t.spouse_masked), ''), false, 'matched', now()
  FROM ttc_update t JOIN shared.land_parcel p ON p.parcel_code = t.code
 WHERE btrim(t.spouse_name) <> '';

COMMIT;
"""
    with open(OUT, "w", encoding="utf-8", newline="\n") as fh:
        fh.write(sql)
    print("Đã sinh", OUT, os.path.getsize(OUT), "byte")


if __name__ == "__main__":
    main()
