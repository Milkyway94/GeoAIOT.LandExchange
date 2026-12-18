#!/usr/bin/env python3
"""Sinh coto-du-lieu.sql cho bản demo Cô Tô từ docs/geo_coto/CoTo_BanDo_data.js (bản chụp GeoJSON
của lớp coto:CoTo1, 7.967 thửa, đã chiếu WGS84). Chạy: python3 -I tao-coto-sql.py
KHÔNG sửa tay tệp SQL sinh ra. Dữ liệu gốc thuộc hồ sơ địa chính Cô Tô do người dùng cung cấp.
"""
import json
import os
import re
import sys
import collections

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.abspath(os.path.join(HERE, "..", "..", ".."))
SRC = os.path.join(ROOT, "docs", "geo_coto", "CoTo_BanDo_data.js")
OUT = os.path.join(HERE, "coto-du-lieu.sql")
UNIT_CODE = "7192"
CITY_CODE = "QN"

# Quy đổi mã loại đất gốc (mã Thông tư 27, có thể ghép "A+B") về 7 mã land_type của lược đồ demo.
# Đây là quy đổi của bản demo, không phải chuẩn ánh xạ chính thức. Ưu tiên: đất ở > thương mại > sản xuất
# kinh doanh/công trình > lúa > cây lâu năm > nông nghiệp/khác.
BUILT = {"SKC", "SKX", "TSC", "DGT", "DTL", "DNL", "DGD", "DYT", "DVH", "DTT", "DKV", "DCH", "DCP",
         "DCK", "DCS", "DSH", "DSK", "DDT", "DTS", "DBV", "TIN", "TON", "NTD", "CQP", "CAN", "PNK",
         "QPN", "OTC", "CHN", "NCS"}
LUA = {"LUC", "LUK", "LUA"}
PERENNIAL = {"CLN", "LNC", "LNK", "LNQ", "LMU"}
AGRI_OTHER = {"BHK", "HNK", "NHK", "NTS", "TSN", "NKH", "RPN", "RPH", "RPM", "RPK", "RPT", "RSM",
              "RSN", "RST", "RSK", "RSX", "RDR", "BCS", "COC", "SON", "MNC", "DRA", "LDT"}
assert not (BUILT & LUA) and not (BUILT & PERENNIAL) and not (LUA & PERENNIAL)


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
    unknown = tokens - AGRI_OTHER
    if unknown:
        raise ValueError("mã loại đất chưa phân nhóm: %r (từ %r)" % (unknown, raw))
    return "NNP"


def load_geojson():
    text = open(SRC, encoding="utf-8").read()
    m = re.match(r"\s*window\.COTO_GEOJSON\s*=\s*(\{.*\})\s*;?\s*$", text, re.S)
    if not m:
        sys.exit("Không đọc được window.COTO_GEOJSON trong " + SRC)
    return json.loads(m.group(1))


def wkt_ring(ring):
    return "(" + ",".join("%s %s" % (repr(float(x)), repr(float(y))) for x, y in ring) + ")"


def wkt_multipolygon(coords):
    polys = []
    for poly in coords:
        rings = [wkt_ring(ring) for ring in poly]
        polys.append("(" + ",".join(rings) + ")")
    return "MULTIPOLYGON(" + ",".join(polys) + ")"


def clean_token(value, fallback):
    if value is None:
        return fallback
    s = re.sub(r"\s+", " ", str(value)).strip()
    return s if s else fallback


def main():
    data = load_geojson()
    features = data.get("features", [])
    rows = []
    seen_codes = set()
    mapped = collections.Counter()
    raw_unmapped = []
    for f in features:
        p = f["properties"]
        sheet = clean_token(p.get("soHieuToBa"), "")
        parcel_no = clean_token(p.get("soThuTuThu"), "")
        raw_type = clean_token(p.get("loaiDat"), "")
        if not sheet or not parcel_no or not raw_type:
            sys.exit("Thiếu thuộc tính bắt buộc: %r" % (p,))
        code = "CT-%s-%s" % (sheet.replace(" ", "-"), parcel_no.replace(" ", "-"))
        if code in seen_codes:
            sys.exit("Trùng mã thửa sinh ra: " + code)
        seen_codes.add(code)
        try:
            area = float(p.get("dienTich"))
        except (TypeError, ValueError):
            sys.exit("Diện tích sai: %r" % (p,))
        if area <= 0:
            sys.exit("Diện tích không dương: %r" % (p,))
        lt = map_land_type(raw_type)
        mapped[lt] += 1
        raw_unmapped.append(raw_type)
        geom = f.get("geometry") or {}
        if geom.get("type") != "MultiPolygon":
            sys.exit("Hình học không phải MultiPolygon: %r" % (p,))
        wkt = wkt_multipolygon(geom["coordinates"])
        term = "indefinite" if lt in ("ODT", "ONT") else "fixed_term"
        ttdk = int(p.get("TTDangKy") or 0)
        rows.append((code, sheet, parcel_no, "%.2f" % area, raw_type, lt, term, str(ttdk), wkt))
    if len(rows) != 7967:
        print("Cảnh báo: số thửa = %d (mong đợi 7967 theo dữ liệu gốc)" % len(rows), file=sys.stderr)

    header = """-- =============================================================================
-- DỮ LIỆU DEMO CÔ TÔ — sinh tự động bởi infra/compose/gia-lap/tao-coto-sql.py
-- Nguồn: docs/geo_coto/CoTo_BanDo_data.js (lớp coto:CoTo1, %d thửa, toạ độ WGS84 do hồ sơ
-- nguồn cung cấp) — KHÔNG sửa tay tệp này, sửa script sinh rồi chạy lại.
-- Đơn vị cấp xã: Đặc khu Cô Tô (mã 7192, trực thuộc Thành phố Quảng Ninh) — Cô Tô là đặc khu
-- cùng cấp xã/phường theo sắp xếp 2025; lược đồ demo lưu level='commune' vì enum chỉ có
-- ward/commune. Đây là dữ liệu DEMO, không phải bản ghi địa chính chính thức.
-- Quy đổi mã loại đất gốc (mã TT27, có thể ghép) về 7 land_type của lược đồ được ghi trong
-- script sinh; hạn sử dụng fixed_term đặt mốc mẫu 2050-12-31; chưa có chủ sử dụng/GCN/giá.
-- =============================================================================
BEGIN;
SET LOCAL search_path = shared, land_parcel, common, identity, "transaction", public;

CREATE TEMP TABLE coto_raw (
  code text, sheet text, parcel_no text, area numeric(14,2), raw_type text,
  land_type_code text, term_type land_use_term_type, ttdk integer, geom_wkt text
) ON COMMIT DROP;

COPY coto_raw (code, sheet, parcel_no, area, raw_type, land_type_code, term_type, ttdk, geom_wkt) FROM STDIN;
""" % len(rows)

    # Sinh dữ liệu COPY: mỗi dòng các cột cách nhau bởi tab; WKT không chứa tab/newline.
    lines = []
    for code, sheet, parcel_no, area, raw_type, lt, term, ttdk, wkt in rows:
        for v in (code, sheet, parcel_no, raw_type, lt, term):
            if "\t" in v or "\n" in v or "\r" in v:
                sys.exit("Giá trị chứa ký tự điều khiển: %r" % v)
        lines.append("\t".join((code, sheet, parcel_no, area, raw_type, lt, term, ttdk, wkt)))

    footer = r"""\.
CREATE TEMP TABLE coto_clean ON COMMIT DROP AS
SELECT code, sheet, parcel_no, area, raw_type, land_type_code, term_type, ttdk,
       ST_Multi(ST_CollectionExtract(ST_MakeValid(ST_SetSRID(ST_GeomFromText(geom_wkt), 4326)), 3)) AS geom
  FROM coto_raw;
DELETE FROM coto_clean WHERE geom IS NULL OR ST_IsEmpty(geom) OR NOT ST_IsValid(geom);

-- Hai đơn vị hành chính mẫu: thành phố và đặc khu (ranh giới = hợp các thửa, tâm = điểm trong hợp).
WITH u AS (
  SELECT ST_Multi(ST_CollectionExtract(ST_Union(geom), 3)) AS g FROM coto_clean
)
INSERT INTO land_parcel.admin_unit
  (code, name, short_code, level, parent_code, status, valid_from, legal_basis, legacy_province_code, centroid, boundary)
SELECT 'QN', 'Thành phố Quảng Ninh', NULL, 'city'::admin_unit_level, NULL, 'active'::admin_unit_status,
       DATE '2025-07-01', 'Dữ liệu mẫu cho bản demo Cô Tô', 'QN', ST_Centroid(ST_Envelope(g)), NULL
  FROM u
UNION ALL
SELECT '7192', 'Đặc khu Cô Tô', 'CT', 'commune'::admin_unit_level, 'QN', 'active'::admin_unit_status,
       DATE '2025-07-01', 'Dữ liệu mẫu cho bản demo Cô Tô', 'QN', ST_Centroid(ST_Envelope(g)), g
  FROM u
ON CONFLICT (code) DO NOTHING;

INSERT INTO shared.land_parcel
  (id, parcel_code, map_sheet_no, parcel_no, admin_unit_code, address_text, land_type_code,
   area_m2, term_type, term_end_date, planning_status, trade_status, address_resolution_status,
   sync_status, synced_at, is_digitized)
SELECT md5('coto:' || code)::uuid, code, sheet, parcel_no, '7192',
       'Tờ bản đồ số ' || sheet || ', thửa số ' || parcel_no || ', Đặc khu Cô Tô, TP. Quảng Ninh',
       land_type_code, area, term_type,
       CASE WHEN term_type = 'fixed_term' THEN DATE '2050-12-31' ELSE NULL END,
       NULL, 'tradable', 'confirmed', 'matched', now(), true
  FROM coto_clean
ON CONFLICT (id) DO NOTHING;

INSERT INTO land_parcel.parcel_geometry (parcel_id, geom, centroid, computed_area_m2, source_srid, synced_at)
SELECT md5('coto:' || code)::uuid, geom, ST_PointOnSurface(geom),
       round(ST_Area(geom::geography)::numeric, 2), 4326, now()
  FROM coto_clean
ON CONFLICT (parcel_id) DO NOTHING;

-- Cán bộ demo (một tài khoản lãnh đạo đơn vị, phạm vi Đặc khu Cô Tô; tài khoản Keycloak tạo/liên kết sau deploy).
INSERT INTO identity.officer (id, username, full_name, email, unit_name, external_id)
VALUES ('00000000-0000-4000-8000-0000000c0001', 'dang.thi.lan', 'Đặng Thị Lan', 'lan.dt@example.com',
        'Chi nhánh Văn phòng Đăng ký đất đai khu vực Cô Tô', 'chua-gan-keycloak-coto')
ON CONFLICT (id) DO NOTHING;

INSERT INTO identity.officer_role (id, officer_id, role_code, valid_from)
VALUES ('00000000-0000-4000-8000-0000000c0101', '00000000-0000-4000-8000-0000000c0001', 'unit_leader', DATE '2026-01-01')
ON CONFLICT (id) DO NOTHING;

INSERT INTO identity.officer_data_scope (id, officer_id, scope_kind, admin_unit_code, allow_personal_data, valid_from)
VALUES ('00000000-0000-4000-8000-0000000c0201', '00000000-0000-4000-8000-0000000c0001', 'admin_unit', '7192', true, DATE '2026-01-01')
ON CONFLICT (id) DO NOTHING;

INSERT INTO identity.officer_assigned_case_type (officer_id, case_type, note)
SELECT '00000000-0000-4000-8000-0000000c0001'::uuid, t.case_type::common.case_type, 'Dữ liệu mẫu Cô Tô'
  FROM (VALUES ('transfer'), ('gift'), ('mortgage'), ('inheritance'), ('lease')) AS t(case_type)
ON CONFLICT (officer_id, case_type) DO NOTHING;

-- Ngưỡng duyệt hai cấp mẫu cho bản demo (5.000.000.000 đồng) nếu khoá còn null (QT-S10).
UPDATE "transaction".system_setting
   SET value = '5000000000'::jsonb
 WHERE key = 'two_level_approval_vnd' AND value = 'null'::jsonb;

COMMIT;
"""

    with open(OUT, "w", encoding="utf-8", newline="\n") as fh:
        fh.write(header)
        fh.write("\n".join(lines))
        fh.write("\n")
        fh.write(footer)
    print("Đã sinh %s: %d thửa, %d byte" % (OUT, len(rows), os.path.getsize(OUT)))
    print("Phân bố land_type_code:", dict(mapped))


if __name__ == "__main__":
    main()
