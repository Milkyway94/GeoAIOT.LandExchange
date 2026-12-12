-- geo-tile: hàm sinh Mapbox Vector Tile cho pg_tileserv (ADR-010, task T1.9). Chạy bằng siêu người
-- dùng sau 010-vai-tro.sql; chủ hàm là geo_tile_owner. Chạy lại an toàn.
--
-- pg_tileserv nhận diện hàm có ba tham số đầu z, x, y kiểu integer, trả bytea; tham số thêm lấy
-- từ chuỗi truy vấn cùng tên. Tuyến gateway: /api/v1/tiles/<lớp>/{z}/{x}/{y}.mvt
-- → /geo_tile.<hàm>/{z}/{x}/{y}.pbf (infra/gateway/apisix/apisix-public.yaml).
--
-- Mọi hàm SECURITY DEFINER, chủ geo_tile_owner, cố định search_path và cố định sáu biến phiên của
-- chính sách hàng ở đường công khai (db/README.md "Chính sách hàng"): kết quả không phụ thuộc
-- biến phiên của người gọi. Chỉ đọc qua đường công khai (T1.9b, T1.9c): view
-- shared.public_land_parcel, transaction.public_listing, land_parcel.public_admin_unit
-- (db/land_parcel/migrations/V004__public_geo.sql) và hàm land_parcel.public_parcel_geometry_in_bbox
-- (V006__public_geo_bbox.sql, T1.C8): hình học thửa lọc theo khung tile trong thân hàm đó nên dùng
-- idx_parcel_geom; view land_parcel.public_parcel_geometry giữ security_barrier nên && đặt ngoài
-- view không đẩy xuống được (quét cả bảng). Không đọc bảng gốc. Không cấp huyện: ranh giới chỉ
-- lấy level ward, commune; public_admin_unit đã bỏ security_barrier nên && dùng thẳng
-- idx_admin_unit_boundary.
--
-- Lớp quy hoạch: db/ chưa có bảng quy hoạch sử dụng đất (chỉ có cột text
-- shared.land_parcel.planning_status). Không sinh hàm. CẦN CHỐT: T1.9-PLANNING-LAYER — nguồn dữ
-- liệu lớp quy hoạch (bảng nào, service nào sở hữu, đồng bộ từ đâu).

\set ON_ERROR_STOP on

-- Hàm tạo bằng siêu người dùng rồi chuyển chủ sang geo_tile_owner ở cuối tệp: PostgreSQL 16 chỉ
-- cho vai trò có quyền đặt mệnh đề SET với biến tự định nghĩa (app.*) lúc tạo hàm. Khi chạy, hàm
-- SECURITY DEFINER mang quyền của geo_tile_owner.

-- Mức thu phóng nhỏ nhất của lớp thửa. Dưới mức này trả tile rỗng; bản đồ dùng cụm gom
-- (/map/clusters, ADR-010). Đề xuất. CẦN CHỐT: T1.9-PARCEL-MIN-ZOOM.
CREATE OR REPLACE FUNCTION geo_tile.parcel_min_zoom() RETURNS integer
LANGUAGE sql IMMUTABLE PARALLEL SAFE AS $$ SELECT 15 $$;

-- ---------------------------------------------------------------------------------------------
-- Lớp thửa đất (/api/v1/tiles/parcels, T1.C6): hình học từ land_parcel.public_parcel_geometry_in_bbox,
-- thuộc tính chỉ từ view công khai shared.public_land_parcel (CẦN CHỐT: T1.C1-PUBLIC-COLUMNS
-- quyết cột nào công khai).
-- ---------------------------------------------------------------------------------------------
CREATE OR REPLACE FUNCTION geo_tile.parcels(z integer, x integer, y integer)
RETURNS bytea
LANGUAGE sql STABLE PARALLEL SAFE SECURITY DEFINER
SET search_path = pg_catalog, public
SET app.actor_kind = 'public'
SET app.actor_id = ''
SET app.roles = '{}'
SET app.admin_unit_codes = '{}'
SET app.city_wide = 'off'
SET app.can_view_case_content = 'off'
AS $fn$
  WITH bounds AS (
    SELECT ST_TileEnvelope(z, x, y) AS env_3857,
           ST_Transform(ST_TileEnvelope(z, x, y), 4326) AS env_4326
  ),
  features AS (
    SELECT ST_AsMVTGeom(ST_Transform(g.geom, 3857), b.env_3857, 4096, 64, true) AS geom,
           p.id::text           AS id,
           p.parcel_code,
           p.map_sheet_no,
           p.parcel_no,
           p.admin_unit_code,
           p.land_type_code,
           p.area_m2::float8    AS area_m2,
           p.planning_status,
           p.trade_status::text AS trade_status
      FROM bounds b
      CROSS JOIN LATERAL land_parcel.public_parcel_geometry_in_bbox(b.env_4326) g
      JOIN shared.public_land_parcel p ON p.id = g.parcel_id
     WHERE z >= geo_tile.parcel_min_zoom()
  )
  SELECT ST_AsMVT(features, 'parcels', 4096, 'geom') FROM features WHERE geom IS NOT NULL;
$fn$;

-- ---------------------------------------------------------------------------------------------
-- Lớp thửa đang rao bán (C-03, /api/v1/tiles/listings): điểm đại diện của thửa (hàm
-- land_parcel.public_parcel_geometry_in_bbox), thuộc tính từ view công khai transaction.public_listing
-- (chỉ tin đã công bố, chưa xoá).
-- Tham số lọc theo contracts/openapi/transaction-service.openapi.yaml: land_type_code (danh sách
-- cách nhau dấu phẩy), price_min, price_max (đồng).
-- ---------------------------------------------------------------------------------------------
CREATE OR REPLACE FUNCTION geo_tile.listings(z integer, x integer, y integer,
                                             land_type_code text DEFAULT NULL,
                                             price_min bigint DEFAULT NULL,
                                             price_max bigint DEFAULT NULL)
RETURNS bytea
LANGUAGE sql STABLE PARALLEL SAFE SECURITY DEFINER
SET search_path = pg_catalog, public
SET app.actor_kind = 'public'
SET app.actor_id = ''
SET app.roles = '{}'
SET app.admin_unit_codes = '{}'
SET app.city_wide = 'off'
SET app.can_view_case_content = 'off'
AS $fn$
  WITH bounds AS (
    SELECT ST_TileEnvelope(z, x, y) AS env_3857,
           ST_Transform(ST_TileEnvelope(z, x, y), 4326) AS env_4326
  ),
  features AS (
    SELECT ST_AsMVTGeom(ST_Transform(COALESCE(g.centroid, ST_PointOnSurface(g.geom)), 3857),
                        b.env_3857, 4096, 64, true) AS geom,
           l.id::text                       AS id,
           l.admin_unit_code,
           l.land_type_code,
           l.area_m2::float8                AS area_m2,
           l.price_vnd::bigint              AS price_vnd,
           l.price_per_m2::bigint           AS price_per_m2,
           l.article55_passed_count::integer AS article55_passed_count,
           l.verified_by_agency
      FROM bounds b
      CROSS JOIN LATERAL land_parcel.public_parcel_geometry_in_bbox(b.env_4326) g
      JOIN "transaction".public_listing l ON l.parcel_id = g.parcel_id
     WHERE ($4 IS NULL OR $4 = '' OR l.land_type_code = ANY (string_to_array($4, ',')))
       AND ($5 IS NULL OR l.price_vnd >= $5)
       AND ($6 IS NULL OR l.price_vnd <= $6)
  )
  SELECT ST_AsMVT(features, 'listings', 4096, 'geom') FROM features WHERE geom IS NOT NULL;
$fn$;

-- ---------------------------------------------------------------------------------------------
-- Ranh giới phường, xã (C-03, /api/v1/tiles/admin-units). Danh mục hành chính có phiên bản
-- (CLAUDE.md ràng buộc 2): lấy phiên bản hiệu lực tại ngày valid_on (YYYY-MM-DD), mặc định ngày
-- hiện tại theo giờ Asia/Ho_Chi_Minh. Giấy chứng nhận trước 01/7/2025 tra bằng valid_on cũ.
-- ---------------------------------------------------------------------------------------------
CREATE OR REPLACE FUNCTION geo_tile.admin_units(z integer, x integer, y integer,
                                                valid_on text DEFAULT NULL)
RETURNS bytea
LANGUAGE sql STABLE PARALLEL SAFE SECURITY DEFINER
SET search_path = pg_catalog, public
SET app.actor_kind = 'public'
SET app.actor_id = ''
SET app.roles = '{}'
SET app.admin_unit_codes = '{}'
SET app.city_wide = 'off'
SET app.can_view_case_content = 'off'
AS $fn$
  WITH params AS (
    SELECT CASE
             WHEN $4 IS NULL OR $4 = '' THEN (now() AT TIME ZONE 'Asia/Ho_Chi_Minh')::date
             WHEN $4 ~ '^[0-9]{4}-[0-9]{2}-[0-9]{2}$' THEN $4::date
             ELSE NULL
           END AS on_date,
           ST_TileEnvelope(z, x, y) AS env_3857,
           ST_Transform(ST_TileEnvelope(z, x, y), 4326) AS env_4326
  ),
  features AS (
    SELECT ST_AsMVTGeom(ST_Transform(a.boundary, 3857), p.env_3857, 4096, 64, true) AS geom,
           a.code,
           a.name,
           a.level::text      AS level,
           a.valid_from::text AS valid_from,
           a.valid_to::text   AS valid_to
      FROM params p
      JOIN land_parcel.public_admin_unit a ON a.boundary && p.env_4326
     WHERE a.level IN ('ward', 'commune')
       AND a.valid_from <= p.on_date
       AND (a.valid_to IS NULL OR a.valid_to > p.on_date)
  )
  SELECT ST_AsMVT(features, 'admin_units', 4096, 'geom') FROM features WHERE geom IS NOT NULL;
$fn$;

ALTER FUNCTION geo_tile.parcel_min_zoom() OWNER TO geo_tile_owner;
ALTER FUNCTION geo_tile.parcels(integer, integer, integer) OWNER TO geo_tile_owner;
ALTER FUNCTION geo_tile.listings(integer, integer, integer, text, bigint, bigint) OWNER TO geo_tile_owner;
ALTER FUNCTION geo_tile.admin_units(integer, integer, integer, text) OWNER TO geo_tile_owner;

-- Chỉ pg_tileserv gọi được. parcel_min_zoom là hàm phụ, không phải lớp tile (không có z, x, y).
REVOKE ALL ON ALL FUNCTIONS IN SCHEMA geo_tile FROM PUBLIC;
GRANT EXECUTE ON FUNCTION geo_tile.parcels(integer, integer, integer) TO geo_tile_reader;
GRANT EXECUTE ON FUNCTION geo_tile.listings(integer, integer, integer, text, bigint, bigint) TO geo_tile_reader;
GRANT EXECUTE ON FUNCTION geo_tile.admin_units(integer, integer, integer, text) TO geo_tile_reader;

COMMENT ON FUNCTION geo_tile.parcels(integer, integer, integer) IS
  'Lớp thửa đất, thuộc tính từ shared.public_land_parcel. Dữ liệu công khai.';
COMMENT ON FUNCTION geo_tile.listings(integer, integer, integer, text, bigint, bigint) IS
  'Lớp thửa đang rao bán, thuộc tính từ transaction.public_listing.';
COMMENT ON FUNCTION geo_tile.admin_units(integer, integer, integer, text) IS
  'Ranh giới phường, xã theo phiên bản hiệu lực tại valid_on (mặc định hôm nay).';
