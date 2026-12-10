-- DỮ LIỆU GIẢ LẬP cho máy phát triển (task T1.9). KHÔNG phải dữ liệu nghiệp vụ thật.
-- Mã, tên, hình học, diện tích, giá dưới đây do task tự đặt để kiểm tile và chính sách hàng;
-- không tương ứng đơn vị hành chính, thửa đất hay tin rao bán nào có thật. Mọi mã bắt đầu "GL"
-- (giả lập), mọi tên kèm "(giả lập)". Danh mục 103 phường, xã thật nạp bằng tệp dữ liệu riêng
-- (db/README.md "Dữ liệu không nằm trong migration"), không nạp ở đây.
--
-- Chạy bằng siêu người dùng sau db-init. Chạy lại an toàn (ON CONFLICT DO NOTHING; không sửa
-- bản ghi admin_unit đã có, đúng ràng buộc 2).
\set ON_ERROR_STOP on

BEGIN;

-- Ba đơn vị hành chính giả lập: một phường đã hết hiệu lực trước 01/7/2025 (để kiểm valid_on),
-- một phường và một xã hiệu lực từ 01/7/2025. Không có cấp huyện. Cha là thành phố '92' (nạp sẵn
-- trong migration). Hình học là ô vuông tự đặt quanh kinh độ 105,77, vĩ độ 10,03.
INSERT INTO land_parcel.admin_unit
  (code, name, level, parent_code, status, valid_from, valid_to, legal_basis, centroid, boundary)
VALUES
  ('GL00000', 'Phường Giả Lập Cũ (giả lập)', 'ward', '92', 'merged', '2020-01-01', '2025-07-01',
   'Dữ liệu giả lập',
   ST_SetSRID(ST_MakePoint(105.78, 10.03), 4326),
   ST_Multi(ST_MakeEnvelope(105.76, 10.02, 105.80, 10.04, 4326))),
  ('GL00001', 'Phường Giả Lập Một (giả lập)', 'ward', '92', 'active', '2025-07-01', NULL,
   'Dữ liệu giả lập',
   ST_SetSRID(ST_MakePoint(105.77, 10.03), 4326),
   ST_Multi(ST_MakeEnvelope(105.76, 10.02, 105.78, 10.04, 4326))),
  ('GL00002', 'Xã Giả Lập Hai (giả lập)', 'commune', '92', 'active', '2025-07-01', NULL,
   'Dữ liệu giả lập',
   ST_SetSRID(ST_MakePoint(105.79, 10.03), 4326),
   ST_Multi(ST_MakeEnvelope(105.78, 10.02, 105.80, 10.04, 4326)))
ON CONFLICT (code) DO NOTHING;

-- Ba thửa đất giả lập trong Phường Giả Lập Một. Thời hạn sử dụng của thửa 3 là giá trị giả lập.
INSERT INTO shared.land_parcel
  (id, parcel_code, map_sheet_no, parcel_no, admin_unit_code, address_text, land_type_code,
   area_m2, term_type, term_end_date, trade_status, sync_status, is_digitized)
VALUES
  ('00000000-0000-4000-8000-00000000a001', 'GL-000001', 'GL01', '1', 'GL00001',
   'Thửa giả lập số 1, Phường Giả Lập Một (giả lập)', 'ODT', 100.00, 'indefinite', NULL, 'in_case', 'matched', true),
  ('00000000-0000-4000-8000-00000000a002', 'GL-000002', 'GL01', '2', 'GL00001',
   'Thửa giả lập số 2, Phường Giả Lập Một (giả lập)', 'ODT', 100.00, 'indefinite', NULL, 'tradable', 'matched', true),
  ('00000000-0000-4000-8000-00000000a003', 'GL-000003', 'GL01', '3', 'GL00001',
   'Thửa giả lập số 3, Phường Giả Lập Một (giả lập)', 'CLN', 100.00, 'fixed_term', '2050-12-31', 'tradable', 'matched', true)
ON CONFLICT (id) DO NOTHING;

INSERT INTO land_parcel.parcel_geometry (parcel_id, geom, centroid, source_srid)
SELECT v.id::uuid, ST_Multi(ST_MakeEnvelope(v.x0, 10.0300, v.x0 + 0.0001, 10.0301, 4326)),
       ST_SetSRID(ST_MakePoint(v.x0 + 0.00005, 10.03005), 4326), 4326
  FROM (VALUES ('00000000-0000-4000-8000-00000000a001', 105.7700),
               ('00000000-0000-4000-8000-00000000a002', 105.7702),
               ('00000000-0000-4000-8000-00000000a003', 105.7704)) AS v(id, x0)
ON CONFLICT (parcel_id) DO NOTHING;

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
