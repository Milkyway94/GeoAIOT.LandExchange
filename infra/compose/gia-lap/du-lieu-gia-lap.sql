-- DỮ LIỆU GIẢ LẬP cho máy phát triển (task T1.9). KHÔNG phải dữ liệu nghiệp vụ thật.
-- Mã, tên, hình học, diện tích, giá dưới đây do task tự đặt để kiểm tile và chính sách hàng;
-- không tương ứng đơn vị hành chính, thửa đất hay tin rao bán nào có thật. Mọi mã bắt đầu "GL"
-- (giả lập), mọi tên kèm "(giả lập)". Danh mục 103 phường, xã thật nạp bằng tệp dữ liệu riêng
-- (db/README.md "Dữ liệu không nằm trong migration"), không nạp ở đây.
--
-- Chạy bằng siêu người dùng sau db-init. Chạy lại an toàn (ON CONFLICT DO NOTHING; không sửa
-- bản ghi admin_unit đã có, đúng ràng buộc 2).
--
-- Task T2.18 (V2 G6): bổ sung để `make up-v2` nguyên bản tạo được hồ sơ:
--   - mã viết tắt (short_code) cho đơn vị đang hiệu lực, số tờ bản đồ dạng số (mã hồ sơ CT-GL-901-001,
--     docs/03 mục 2.2; CẦN CHỐT: T2.6-MAP-SHEET-FORMAT chỉ nhận số tối đa 3 chữ số). Tờ 901 là số giả lập;
--   - giấy chứng nhận và chủ sử dụng giả lập của thửa GL-000002, trùng công dân giả lập vneid-gl-0001 của
--     infra/mocks/vneid (Nguyễn Văn A (giả lập), số định danh giả 999000000001). Cột citizen_id để trống:
--     identity.citizen.id chỉ có khi công dân đăng nhập lần đầu; make smoke-v2 gắn sau bước đăng nhập;
--   - một kỳ bảng giá giả lập (vùng GL-Z01, đất ODT vị trí 1, hệ số K 1,0000). Vùng của thửa khai ở
--     Pricing__ZoneDeclarations của pricing-service trong docker-compose.yml (CẦN CHỐT: CC-104).
-- admin_unit không sửa được sau khi nạp (trigger, CC-107): volume cũ nạp trước T2.18 phải xoá
-- (make down-v2 hoặc make db-reset) để có short_code.
\set ON_ERROR_STOP on

BEGIN;

-- Ba đơn vị hành chính giả lập: một phường đã hết hiệu lực trước 01/7/2025 (để kiểm valid_on),
-- một phường và một xã hiệu lực từ 01/7/2025. Không có cấp huyện. Cha là thành phố '92' (nạp sẵn
-- trong migration). Hình học là ô vuông tự đặt quanh kinh độ 105,77, vĩ độ 10,03.
INSERT INTO land_parcel.admin_unit
  (code, name, short_code, level, parent_code, status, valid_from, valid_to, legal_basis, centroid, boundary)
VALUES
  ('GL00000', 'Phường Giả Lập Cũ (giả lập)', NULL, 'ward', '92', 'merged', '2020-01-01', '2025-07-01',
   'Dữ liệu giả lập',
   ST_SetSRID(ST_MakePoint(105.78, 10.03), 4326),
   ST_Multi(ST_MakeEnvelope(105.76, 10.02, 105.80, 10.04, 4326))),
  ('GL00001', 'Phường Giả Lập Một (giả lập)', 'GL', 'ward', '92', 'active', '2025-07-01', NULL,
   'Dữ liệu giả lập',
   ST_SetSRID(ST_MakePoint(105.77, 10.03), 4326),
   ST_Multi(ST_MakeEnvelope(105.76, 10.02, 105.78, 10.04, 4326))),
  ('GL00002', 'Xã Giả Lập Hai (giả lập)', 'GH', 'commune', '92', 'active', '2025-07-01', NULL,
   'Dữ liệu giả lập',
   ST_SetSRID(ST_MakePoint(105.79, 10.03), 4326),
   ST_Multi(ST_MakeEnvelope(105.78, 10.02, 105.80, 10.04, 4326)))
ON CONFLICT (code) DO NOTHING;

-- Ba thửa đất giả lập trong Phường Giả Lập Một. Thời hạn sử dụng của thửa 3 là giá trị giả lập.
INSERT INTO shared.land_parcel
  (id, parcel_code, map_sheet_no, parcel_no, admin_unit_code, address_text, land_type_code,
   area_m2, term_type, term_end_date, trade_status, sync_status, is_digitized)
VALUES
  ('00000000-0000-4000-8000-00000000a001', 'GL-000001', '901', '1', 'GL00001',
   'Thửa giả lập số 1, Phường Giả Lập Một (giả lập)', 'ODT', 100.00, 'indefinite', NULL, 'in_case', 'matched', true),
  ('00000000-0000-4000-8000-00000000a002', 'GL-000002', '901', '2', 'GL00001',
   'Thửa giả lập số 2, Phường Giả Lập Một (giả lập)', 'ODT', 100.00, 'indefinite', NULL, 'tradable', 'matched', true),
  ('00000000-0000-4000-8000-00000000a003', 'GL-000003', '901', '3', 'GL00001',
   'Thửa giả lập số 3, Phường Giả Lập Một (giả lập)', 'CLN', 100.00, 'fixed_term', '2050-12-31', 'tradable', 'matched', true)
ON CONFLICT (id) DO NOTHING;

INSERT INTO land_parcel.parcel_geometry (parcel_id, geom, centroid, source_srid)
SELECT v.id::uuid, ST_Multi(ST_MakeEnvelope(v.x0, 10.0300, v.x0 + 0.0001, 10.0301, 4326)),
       ST_SetSRID(ST_MakePoint(v.x0 + 0.00005, 10.03005), 4326), 4326
  FROM (VALUES ('00000000-0000-4000-8000-00000000a001', 105.7700),
               ('00000000-0000-4000-8000-00000000a002', 105.7702),
               ('00000000-0000-4000-8000-00000000a003', 105.7704)) AS v(id, x0)
ON CONFLICT (parcel_id) DO NOTHING;

-- Giấy chứng nhận và chủ sử dụng giả lập của thửa GL-000002 (T2.18). Số giấy chứng nhận, số định danh che là
-- giá trị giả. national_id_hash để trống: băm có muối do service tính, không tính trong SQL.
INSERT INTO land_parcel.certificate
  (id, parcel_id, certificate_no, issued_date, status, area_m2, term_type)
VALUES
  ('00000000-0000-4000-8000-0000000ce002', '00000000-0000-4000-8000-00000000a002', 'GL 000002',
   '2025-09-01', 'issued', 100.00, 'indefinite')
ON CONFLICT (id) DO NOTHING;

INSERT INTO land_parcel.parcel_owner
  (id, parcel_id, certificate_id, owner_kind, full_name, national_id_masked, is_primary, valid_from)
VALUES
  ('00000000-0000-4000-8000-0000000e0002', '00000000-0000-4000-8000-00000000a002',
   '00000000-0000-4000-8000-0000000ce002', 'citizen', 'Nguyễn Văn A (giả lập)', '999******001', true,
   '2025-09-01')
ON CONFLICT (id) DO NOTHING;

-- Kỳ bảng giá giả lập (T2.18): một vùng trong Phường Giả Lập Một, một dòng giá đất ODT vị trí 1, hệ số K
-- toàn thành phố cho ODT. Mọi con số là GIẢ LẬP, không phải bảng giá đất hay hệ số K thật của thành phố.
INSERT INTO pricing.land_price_zone
  (id, zone_code, name, admin_unit_code, segment_desc, price_period_id)
VALUES
  ('00000000-0000-4000-8000-0000000f0001', 'GL-Z01', 'Vùng giá giả lập 01 (giả lập)', 'GL00001',
   'Đoạn giả lập (giả lập)', '00000000-0000-4000-8000-0000000f0100')
ON CONFLICT (id) DO NOTHING;

INSERT INTO pricing.land_price_table
  (id, period_id, period_name, zone_id, land_type_code, position_code, position_desc, price_per_m2,
   valid_from, legal_basis)
VALUES
  ('00000000-0000-4000-8000-0000000f0002', '00000000-0000-4000-8000-0000000f0100',
   'Bảng giá giả lập (giả lập)', '00000000-0000-4000-8000-0000000f0001', 'ODT', 'position_1',
   'Vị trí 1 (giả lập)', 10000000, '2026-01-01', 'Dữ liệu giả lập')
ON CONFLICT (id) DO NOTHING;

INSERT INTO pricing.k_coefficient
  (id, land_type_code, admin_unit_code, coefficient, valid_from, legal_basis)
VALUES
  ('00000000-0000-4000-8000-0000000f0003', 'ODT', NULL, 1.0000, '2026-01-01', 'Dữ liệu giả lập')
ON CONFLICT (id) DO NOTHING;

-- Một hồ sơ chuyển nhượng giả lập đã công bố tin, và tin rao bán giả lập của nó. Dùng để kiểm
-- lớp tile tin rao bán và kiểm svc_transaction không thấy hồ sơ khi chưa đặt biến phiên.
INSERT INTO shared.transaction_case
  (id, case_code, case_type, state, step_no, parcel_id, admin_unit_code, published_at)
VALUES
  ('00000000-0000-4000-8000-00000000c001', 'GL-GL-000-0001', 'transfer', 'published', 5,
   '00000000-0000-4000-8000-00000000a001', 'GL00001', now())
ON CONFLICT (id) DO NOTHING;

INSERT INTO "transaction".listing
  (id, case_id, parcel_id, admin_unit_code, land_type_code, title, address_display, area_m2,
   price_vnd, price_per_m2, status, article55_passed_count, published_at)
VALUES
  ('00000000-0000-4000-8000-00000000d001', '00000000-0000-4000-8000-00000000c001',
   '00000000-0000-4000-8000-00000000a001', 'GL00001', 'ODT',
   'Tin rao bán giả lập (giả lập)', 'Thửa giả lập số 1, Phường Giả Lập Một (giả lập)', 100.00,
   1000000, 10000, 'published', 4, now())
ON CONFLICT (id) DO NOTHING;

COMMIT;
