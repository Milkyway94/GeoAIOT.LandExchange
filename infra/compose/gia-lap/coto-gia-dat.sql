-- =============================================================================
-- DỮ LIỆU GIÁ ĐẤT MẪU CHO BẢN DEMO CÔ TÔ (infra/compose/gia-lap/coto-gia-dat.sql)
--
-- MỌI CON SỐ TRONG TỆP NÀY LÀ DỮ LIỆU MẪU PHỤC VỤ TRÌNH DIỄN, KHÔNG PHẢI BẢNG GIÁ
-- ĐẤT, VÙNG GIÁ HAY HỆ SỐ K DO CƠ QUAN NHÀ NƯỚC BAN HÀNH. Khi có bảng giá đất chính
-- thức của Đặc khu Cô Tô (TP. Quảng Ninh), thay toàn bộ bằng dữ liệu nguồn.
--
-- Kỳ áp dụng: 01/01/2026 (đang hiệu lực, chưa có ngày kết thúc). Vùng giá gắn đơn vị
-- hành chính Đặc khu Cô Tô (mã 7192) theo tên các khu, thôn xuất hiện trong địa chỉ thửa
-- đất của bản demo. Bảng giá dùng bảng pricing.land_price_zone / land_price_table /
-- k_coefficient do pricing-service đọc; không cần khởi động lại service.
-- Chạy một lần sau coto-du-lieu.sql; an toàn khi chạy lại (ON CONFLICT DO NOTHING).
-- =============================================================================
BEGIN;
SET LOCAL search_path = pricing, common, public;

CREATE TEMP TABLE coto_price_base (
  zone_code      text PRIMARY KEY,
  zone_name      text NOT NULL,
  street_name    text,
  segment_desc   text,
  base_price     bigint[] NOT NULL  -- theo thứ tự land_type_codes: ODT, ONT, TMD, SKC, CLN, LUA, NNP (đ/m² vị trí 1)
) ON COMMIT DROP;

INSERT INTO coto_price_base (zone_code, zone_name, street_name, segment_desc, base_price) VALUES
  ('CT-K01', 'Khu 1', 'Khu 1', 'Khu trung tâm Đặc khu Cô Tô', ARRAY[18000000, 12000000, 15000000, 8000000, 1500000, 1200000, 1000000]::bigint[]),
  ('CT-K02', 'Khu 2', 'Khu 2', 'Khu vực Khu 2', ARRAY[15000000, 10000000, 12000000, 7000000, 1300000, 1000000, 900000]::bigint[]),
  ('CT-K03', 'Khu 3', 'Khu 3', 'Khu vực Khu 3', ARRAY[12000000, 8000000, 10000000, 6000000, 1100000, 900000, 800000]::bigint[]),
  ('CT-K04', 'Khu 4', 'Khu 4', 'Khu vực Khu 4', ARRAY[12000000, 8000000, 10000000, 6000000, 1100000, 900000, 800000]::bigint[]),
  ('CT-HTI', 'Thôn Hải Tiến', 'Thôn Hải Tiến', 'Khu vực thôn Hải Tiến', ARRAY[10000000, 7000000, 8000000, 5000000, 900000, 800000, 700000]::bigint[]),
  ('CT-DTI', 'Thôn Đồng Tiến', 'Thôn Đồng Tiến', 'Khu vực thôn Đồng Tiến', ARRAY[10000000, 7000000, 8000000, 5000000, 900000, 800000, 700000]::bigint[]),
  ('CT-TLA', 'Thôn Thanh Lân', 'Thôn Thanh Lân', 'Khu vực thôn Thanh Lân', ARRAY[9000000, 6000000, 7000000, 4500000, 800000, 700000, 600000]::bigint[]);

CREATE TEMP TABLE coto_price_types (ord int PRIMARY KEY, land_type_code text NOT NULL) ON COMMIT DROP;
INSERT INTO coto_price_types VALUES
  (1, 'ODT'), (2, 'ONT'), (3, 'TMD'), (4, 'SKC'), (5, 'CLN'), (6, 'LUA'), (7, 'NNP');

CREATE TEMP TABLE coto_price_positions (position_code pricing.land_price_position PRIMARY KEY, position_desc text NOT NULL, factor int NOT NULL) ON COMMIT DROP;
INSERT INTO coto_price_positions VALUES
  ('position_1', 'Vị trí 1 - mặt tiền tuyến đường', 10),
  ('position_2', 'Vị trí 2 - trong ngõ, hẻm cấp 1', 8),
  ('position_3', 'Vị trí 3 - trong ngõ, hẻm cấp 2', 6),
  ('position_4', 'Vị trí 4 - vị trí còn lại', 4);

INSERT INTO pricing.land_price_zone
  (id, zone_code, name, admin_unit_code, street_name, segment_desc, price_period_id, is_active)
SELECT md5('coto-price-zone:' || zone_code)::uuid, zone_code, zone_name, '7192', street_name, segment_desc,
       '00000000-0000-4000-8000-0000000c9000'::uuid, true
  FROM coto_price_base
ON CONFLICT DO NOTHING;

INSERT INTO pricing.land_price_table
  (id, period_id, period_name, zone_id, land_type_code, position_code, position_desc,
   price_per_m2, valid_from, valid_to, legal_basis)
SELECT md5('coto-price-row:' || b.zone_code || ':' || t.land_type_code || ':' || p.position_code)::uuid,
       '00000000-0000-4000-8000-0000000c9000'::uuid,
       'Bảng giá đất Đặc khu Cô Tô (dữ liệu mẫu)',
       z.id, t.land_type_code, p.position_code, p.position_desc,
       (b.base_price[t.ord] * p.factor) / 10,
       DATE '2026-01-01', NULL,
       'Dữ liệu mẫu phục vụ trình diễn — không phải bảng giá đất chính thức.'
  FROM coto_price_base b
  JOIN pricing.land_price_zone z
    ON z.zone_code = b.zone_code AND z.price_period_id = '00000000-0000-4000-8000-0000000c9000'::uuid
  CROSS JOIN coto_price_types t
  CROSS JOIN coto_price_positions p
ON CONFLICT DO NOTHING;

-- Hệ số K mẫu toàn địa bàn Cô Tô theo loại đất (ODT 1,15; nông nghiệp 1,00).
INSERT INTO pricing.k_coefficient
  (id, land_type_code, admin_unit_code, coefficient, valid_from, valid_to, legal_basis)
VALUES
  (md5('coto-price-k:ODT')::uuid, 'ODT', NULL, 1.1500, DATE '2026-01-01', NULL, 'Dữ liệu mẫu phục vụ trình diễn — không phải hệ số K chính thức.'),
  (md5('coto-price-k:ONT')::uuid, 'ONT', NULL, 1.0000, DATE '2026-01-01', NULL, 'Dữ liệu mẫu phục vụ trình diễn — không phải hệ số K chính thức.'),
  (md5('coto-price-k:TMD')::uuid, 'TMD', NULL, 1.1000, DATE '2026-01-01', NULL, 'Dữ liệu mẫu phục vụ trình diễn — không phải hệ số K chính thức.'),
  (md5('coto-price-k:SKC')::uuid, 'SKC', NULL, 1.0500, DATE '2026-01-01', NULL, 'Dữ liệu mẫu phục vụ trình diễn — không phải hệ số K chính thức.'),
  (md5('coto-price-k:CLN')::uuid, 'CLN', NULL, 1.0000, DATE '2026-01-01', NULL, 'Dữ liệu mẫu phục vụ trình diễn — không phải hệ số K chính thức.'),
  (md5('coto-price-k:LUA')::uuid, 'LUA', NULL, 1.0000, DATE '2026-01-01', NULL, 'Dữ liệu mẫu phục vụ trình diễn — không phải hệ số K chính thức.'),
  (md5('coto-price-k:NNP')::uuid, 'NNP', NULL, 1.0000, DATE '2026-01-01', NULL, 'Dữ liệu mẫu phục vụ trình diễn — không phải hệ số K chính thức.')
ON CONFLICT DO NOTHING;

COMMIT;
