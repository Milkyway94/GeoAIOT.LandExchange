#!/usr/bin/env python3
"""Sinh bộ dữ liệu GIẢ LẬP cho giả lập iLIS: parcels.json và admin-units.json.

Chạy: python3 -I infra/mocks/ilis/data/sinh-du-lieu.py
Ghi đè hai tệp JSON cạnh script này. Chỉ dùng thư viện chuẩn.

Mọi tên người, số định danh, địa chỉ, số Giấy chứng nhận đều là giả lập.
Số định danh dạng 999xxxxxxxxx không thuộc dải mã tỉnh nào.
Hình học là hình vuông quanh một điểm, cạnh tính để diện tích hình học xấp xỉ area_m2,
để giả lập không tự gây lệch diện tích khi service so diện tích hình học.
"""
import json
import math
import os

HERE = os.path.dirname(os.path.abspath(__file__))
OFFICE = "Văn phòng Đăng ký đất đai TP Cần Thơ (giả lập)"
LEGACY_SUFFIX = " (giả lập, địa chỉ trước 01/7/2025)"


def square(lon, lat, area):
    side = math.sqrt(area)
    dlat = side / 110574.0
    dlon = side / (111320.0 * math.cos(math.radians(lat)))

    def r(v):
        return round(v, 7)

    ring = [[r(lon), r(lat)], [r(lon + dlon), r(lat)], [r(lon + dlon), r(lat + dlat)],
            [r(lon), r(lat + dlat)], [r(lon), r(lat)]]
    return {"type": "MultiPolygon", "coordinates": [[ring]]}


# Mẫu che số định danh chung (docs/09 mục 9.4, T4.C0): giữ MASK_HEAD chữ số đầu và MASK_TAIL chữ số cuối, mỗi chữ
# số ở giữa thay bằng đúng một "•" (U+2022), độ dài bằng số gốc; số không quá MASK_HEAD + MASK_TAIL chữ số thì che
# toàn bộ. CẦN CHỐT: mẫu che số định danh (docs/09 mục 9.4, 4 đầu 3 cuối là mặc định của tài liệu).
MASK_CHAR = "\u2022"
MASK_HEAD = 4
MASK_TAIL = 3


def mask_national_id(nid):
    if len(nid) <= MASK_HEAD + MASK_TAIL:
        return MASK_CHAR * len(nid)
    return nid[:MASK_HEAD] + MASK_CHAR * (len(nid) - MASK_HEAD - MASK_TAIL) + nid[-MASK_TAIL:]


def owner(n, name, share=None, primary=True, kind="citizen"):
    nid = "999%09d" % n
    return {"owner_kind": kind, "full_name": name, "national_id": nid,
            "national_id_masked": mask_national_id(nid),
            "share_ratio": share, "is_primary": primary}


def cert(no, date, addr, unit, area, term, term_end=None, status="issued"):
    return {"ilis_certificate_id": "ILIS-GCN-" + no.replace(" ", ""), "certificate_no": no,
            "issued_date": date, "issued_by": OFFICE, "status": status,
            "issued_address_text": addr, "issued_admin_unit_code": unit, "area_m2": area,
            "term_type": term, "term_end_date": term_end}


def restriction(doc, rtype, authority, issued, eff_from, eff_to):
    return {"document_no": doc, "restriction_type": rtype, "issuing_authority": authority,
            "issued_date": issued, "effective_from": eff_from, "effective_to": eff_to,
            "status": "active", "impact": "block_all", "source": "ilis_sync"}


PARCELS = []


def parcel(i, sheet, no, unit, addr, legacy, lt, area, term, term_end, form, origin,
           updated, pos, certificate, owners, restrictions, drift_owner):
    legacy_addr, legacy_unit = legacy if legacy else (None, None)
    PARCELS.append({
        "ilis_parcel_id": "ILIS-GL-%06d" % i, "map_sheet_no": sheet, "parcel_no": no,
        "admin_unit_code": unit, "address_text": addr,
        "legacy_address_text": legacy_addr, "legacy_admin_unit_code": legacy_unit,
        "land_type_code": lt, "area_m2": area, "term_type": term, "term_end_date": term_end,
        "ownership_form": form, "use_origin": origin, "source_updated_at": updated,
        "srid": 4326, "geometry": square(pos[0], pos[1], area),
        "certificate": certificate, "land_users": owners, "restrictions": restrictions,
        "drift": {"owner_full_name": drift_owner},
    })


def build():
    a1 = "Số 15 Trần Hưng Đạo, phường Ninh Kiều, TP Cần Thơ"
    parcel(1, "25", "148", "92TA", a1, None, "ODT", 120.5, "indefinite", None, "sole",
           "Nhận chuyển nhượng", "2026-11-20T08:15:00+07:00", (105.7801, 10.0301),
           cert("CT-015901", "2025-09-12", a1, "92TA", 120.5, "indefinite"),
           [owner(1, "Nguyễn Văn Minh")], [], "Nguyễn Văn Bình")
    a2 = "Số 88 Nguyễn Văn Cừ, phường Ninh Kiều, TP Cần Thơ"
    parcel(2, "12", "37", "92NK", a2, None, "ODT", 86.0, "indefinite", None, "co_owned",
           "Nhận tặng cho", "2026-11-25T10:00:00+07:00", (105.7702, 10.0402),
           cert("CT-015902", "2025-10-03", a2, "92NK", 86.0, "indefinite"),
           [owner(2, "Trần Thị Hương", 0.5), owner(3, "Lê Quốc Bảo", 0.5, False)],
           [restriction("HĐTC-2026/0012", "mortgage", "Ngân hàng TMCP Cần Thơ - Chi nhánh Ninh Kiều", "2026-01-10",
                        "2026-01-10", "2031-01-10")],
           "Trần Thị Hồng")
    a3 = "Ấp 2, xã Phong Điền, TP Cần Thơ"
    parcel(3, "7", "512", "92PD", a3, None, "LUA", 2450.0, "fixed_term", "2063-10-15",
           "joint_household", "Được Nhà nước giao đất", "2026-12-01T07:30:00+07:00",
           (105.6601, 10.0101),
           cert("CT-015903", "2025-12-20", a3, "92PD", 2450.0, "fixed_term", "2063-10-15"),
           [owner(4, "Phạm Văn Đức"), owner(5, "Phạm Thị Yến", None, False)], [],
           "Phạm Văn Đông")
    # Địa chỉ cũ, đơn vị cũ sáp nhập trọn vào một phường mới: tự xác định được.
    l4 = "Số 3 hẻm 12, Phường An Cư, TP Cần Thơ" + LEGACY_SUFFIX
    parcel(4, "31", "90", "92TA", "Số 3 hẻm 12, phường Ninh Kiều, TP Cần Thơ",
           (l4, "92L01"), "ODT", 64.3, "indefinite", None, "sole", "Nhận thừa kế",
           "2026-11-28T14:00:00+07:00", (105.7811, 10.0311),
           cert("CT-015904", "2019-05-17", l4, "92L01", 64.3, "indefinite"),
           [owner(6, "Võ Văn Giang")], [], "Võ Văn Giàu")
    # Địa chỉ cũ, đơn vị cũ tách vào hai phường mới: iLIS không trả phường mới -> e_addr_unresolved.
    l5 = "Số 40 đường Nguyễn Văn Linh, Phường Cái Khế, TP Cần Thơ" + LEGACY_SUFFIX
    parcel(5, "18", "221", None, None, (l5, "92L02"), "ODT", 150.0, "indefinite", None, "sole",
           "Nhận chuyển nhượng", "2026-12-02T09:45:00+07:00", (105.7751, 10.0351),
           cert("CT-015905", "2018-03-02", l5, "92L02", 150.0, "indefinite"),
           [owner(7, "Đặng Thị Hạnh")], [], "Đặng Thị Hà")
    l6 = "Ấp 2, Xã Tân Phước Hưng, tỉnh Hậu Giang cũ" + LEGACY_SUFFIX
    parcel(6, "4", "1033", None, None, (l6, "92L04"), "CLN", 1820.75, "fixed_term", "2054-06-30",
           "sole", "Được Nhà nước công nhận quyền sử dụng đất", "2026-12-03T16:20:00+07:00",
           (105.7001, 9.9501),
           cert("CT-015906", "2014-06-30", l6, "92L04", 1820.75, "fixed_term", "2054-06-30"),
           [owner(8, "Huỳnh Văn Khang")], [], "Huỳnh Văn Khoa")
    a7 = "Số 7 đường Trần Chiên, phường Cái Răng, TP Cần Thơ"
    parcel(7, "40", "15", "92CR", a7, None, "ODT", 95.2, "indefinite", None, "sole",
           "Nhận chuyển nhượng", "2026-12-05T11:10:00+07:00", (105.7901, 10.0001),
           cert("CT-015907", None, a7, "92CR", 95.2, "indefinite", None, "processing"),
           [owner(9, "Bùi Thị Lan")], [], "Bùi Thị Lệ")
    a8 = "Số 9 đường Trần Chiên, phường Cái Răng, TP Cần Thơ"
    parcel(8, "41", "16", "92CR", a8, None, "TMD", 310.0, "fixed_term", "2070-12-31", "sole",
           "Được Nhà nước cho thuê đất", "2026-12-06T08:00:00+07:00", (105.7911, 10.0011),
           cert("CT-015908", "2025-08-08", a8, "92CR", 310.0, "fixed_term", "2070-12-31"),
           [owner(10, "Công ty TNHH Thương mại Minh Phát", None, True, "organization")],
           [restriction("QĐ-0123/2026/CTHADS", "seizure", "Chi cục Thi hành án dân sự thành phố Cần Thơ",
                        "2026-11-30", "2026-11-30", None)],
           "Công ty TNHH Thương mại Minh Phát")


UNITS = {
    "_note": ("DỮ LIỆU GIẢ LẬP cho giả lập iLIS, không phải danh mục hành chính thật. Mã 92xx "
              "theo dạng ví dụ ở docs/04 (92TA, 92PD); danh mục thật 103 phường, xã do T1.6 nạp. "
              "Đơn vị cũ 92Lxx là tên giả. Chỉ có cấp thành phố và cấp xã."),
    "current": [
        {"code": "92TA", "name": "Phường Tân An", "level": "ward", "valid_from": "2025-07-01"},
        {"code": "92NK", "name": "Phường Ninh Kiều", "level": "ward", "valid_from": "2025-07-01"},
        {"code": "92CR", "name": "Phường Cái Răng", "level": "ward", "valid_from": "2025-07-01"},
        {"code": "92PD", "name": "Xã Phong Điền", "level": "commune", "valid_from": "2025-07-01"},
    ],
    "legacy": [
        {"code": "92L01", "name": "Phường An Cư", "level": "ward", "status": "merged",
         "valid_from": "2008-01-01", "valid_to": "2025-07-01"},
        {"code": "92L02", "name": "Phường Cái Khế", "level": "ward", "status": "merged",
         "valid_from": "2008-01-01", "valid_to": "2025-07-01"},
        {"code": "92L03", "name": "Phường Hưng Lợi", "level": "ward", "status": "merged",
         "valid_from": "2008-01-01", "valid_to": "2025-07-01"},
        {"code": "92L04", "name": "Xã Tân Phước Hưng, tỉnh Hậu Giang cũ", "level": "commune",
         "status": "merged", "valid_from": "2008-01-01", "valid_to": "2025-07-01"},
    ],
    "mapping": [
        {"old_unit_code": "92L01", "new_unit_code": "92TA", "is_ambiguous": False},
        {"old_unit_code": "92L02", "new_unit_code": "92NK", "is_ambiguous": True},
        {"old_unit_code": "92L02", "new_unit_code": "92TA", "is_ambiguous": True},
        {"old_unit_code": "92L03", "new_unit_code": "92CR", "is_ambiguous": False},
        {"old_unit_code": "92L04", "new_unit_code": "92PD", "is_ambiguous": True},
        {"old_unit_code": "92L04", "new_unit_code": "92CR", "is_ambiguous": True},
    ],
}


# Bản đối chiếu của dev seed infra/compose/gia-lap/du-lieu-gia-lap.sql (task T3.13, V3 G-07): thửa GL-000002 đến
# GL-000007 của Phường Giả Lập Một (mã GL00001, tờ 901), cùng thuộc tính, cùng số Giấy chứng nhận, cùng chủ sử dụng
# giả lập (số định danh giả 999000000001) để đồng bộ iLIS trên cụm dev không sinh lệch, và để giả lập cấp được Giấy
# chứng nhận mới cho các thửa này sau đăng ký biến động. GL-000001 (hồ sơ giả lập đang xử lý) không có ở đây. Đổi
# dev seed thì đổi cùng danh sách này. source_updated_at trước mọi bản ghi khác: không đổi kết quả ilis_delta cũ.
DEV_SEED_UNIT = "GL00001"
DEV_SEED_SHEET = "901"
# Mốc UTC: land-parcel-service ghi source_updated_at vào timestamptz qua Npgsql, chỉ nhận độ lệch 0; mốc +07:00 làm
# sự kiện ilis.parcel_snapshot_synced lỗi lặp vô hạn (báo cáo T3.13). 01:00Z là 08:00 giờ Việt Nam.
DEV_SEED_UPDATED = "2025-09-01T01:00:00Z"
# (số thửa, loại đất, thời hạn, ngày hết hạn, kinh độ góc tây nam): khớp shared.land_parcel, parcel_geometry của dev seed.
DEV_SEED = [
    (2, "ODT", "indefinite", None, 105.7702),
    (3, "CLN", "fixed_term", "2050-12-31", 105.7704),
    (4, "ODT", "indefinite", None, 105.7706),
    (5, "ODT", "indefinite", None, 105.7708),
    (6, "CLN", "fixed_term", "2050-12-31", 105.7710),
    (7, "ODT", "indefinite", None, 105.7712),
]


def envelope(x0):
    """Ô vuông 0,0001 độ, đúng ST_MakeEnvelope của dev seed (vĩ độ 10,0300 đến 10,0301)."""
    ring = [[x0, 10.03], [round(x0 + 0.0001, 7), 10.03], [round(x0 + 0.0001, 7), 10.0301], [x0, 10.0301], [x0, 10.03]]
    return {"type": "MultiPolygon", "coordinates": [[ring]]}


DEV_SEED_ADDR = {
    2: "Số 15 Trần Hưng Đạo, phường Ninh Kiều, TP. Cần Thơ",
    3: "Số 88 Nguyễn Văn Cừ, phường Ninh Kiều, TP. Cần Thơ",
    4: "Số 40 đường 3/2, phường Ninh Kiều, TP. Cần Thơ",
    5: "Số 27 Mậu Thân, phường Ninh Kiều, TP. Cần Thơ",
    6: "Số 104 Võ Văn Kiệt, phường Ninh Kiều, TP. Cần Thơ",
    7: "Số 56 Nguyễn Trãi, phường Ninh Kiều, TP. Cần Thơ",
}
DEV_SEED_CERT = {2: "CT-015842", 3: "CT-015843", 4: "CT-015844", 5: "CT-015845", 6: "CT-015846", 7: "CT-015847"}


def dev_seed_parcels():
    out = []
    for n, lt, term, term_end, x0 in DEV_SEED:
        addr = DEV_SEED_ADDR[n]
        c = cert(DEV_SEED_CERT[n], "2025-09-01", addr, DEV_SEED_UNIT, 100.0, term, term_end)
        out.append({
            "ilis_parcel_id": "ILIS-GL-DEV-%06d" % n, "map_sheet_no": DEV_SEED_SHEET, "parcel_no": str(n),
            "admin_unit_code": DEV_SEED_UNIT, "address_text": addr,
            "legacy_address_text": None, "legacy_admin_unit_code": None,
            "land_type_code": lt, "area_m2": 100.0, "term_type": term, "term_end_date": term_end,
            "ownership_form": "sole", "use_origin": "Dữ liệu giả lập", "source_updated_at": DEV_SEED_UPDATED,
            "srid": 4326, "geometry": envelope(x0), "certificate": c,
            "land_users": [owner(1, "Nguyễn Văn Minh")], "restrictions": [],
        })
    return out


def write(name, obj):
    with open(os.path.join(HERE, name), "w", encoding="utf-8") as fh:
        json.dump(obj, fh, ensure_ascii=False, indent=2)
        fh.write("\n")


if __name__ == "__main__":
    build()
    write("parcels.json", {
        "_note": ("DỮ LIỆU GIẢ LẬP. Không phải dữ liệu địa chính thật, không phải dữ liệu dân cư "
                  "thật. Số định danh dạng 999xxxxxxxxx là số giả. Khối drift chỉ dùng nội bộ "
                  "giả lập để sinh kịch bản lệch dữ liệu, không trả ra API."),
        "parcels": PARCELS,
    })
    write("admin-units.json", UNITS)
    write("dev-seed-parcels.json", {
        "_note": ("DỮ LIỆU GIẢ LẬP. Bản đối chiếu của dev seed infra/compose/gia-lap/du-lieu-gia-lap.sql (thửa "
                  "GL-000002 đến GL-000007, Phường Giả Lập Một). Không phải dữ liệu địa chính thật."),
        "parcels": dev_seed_parcels(),
    })
