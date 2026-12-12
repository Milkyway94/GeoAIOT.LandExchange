-- geo-tile: vai trò và schema cho pg_tileserv (task T1.9, sửa ở T1.9b). Chạy bằng siêu người
-- dùng, sau khi db/ đã nạp (cần gddd_public_read và bốn view công khai: shared.public_land_parcel,
-- transaction.public_listing, land_parcel.public_parcel_geometry, land_parcel.public_admin_unit
-- của db/land_parcel/migrations/V004__public_geo.sql; từ T1.9c cần thêm hàm
-- land_parcel.public_parcel_geometry_in_bbox của V006__public_geo_bbox.sql, EXECUTE cấp cho
-- gddd_public_read). Chạy lại an toàn.
--
-- Không phải migration của db/: đây là cấu hình hạ tầng của dịch vụ geo-tile.
--
-- Vai trò:
--   geo_tile_owner   NOLOGIN. Chủ schema geo_tile và các hàm MVT SECURITY DEFINER. Chỉ đọc qua
--                    bốn view công khai và hàm public_parcel_geometry_in_bbox, bằng tư cách thành
--                    viên gddd_public_read. Không có quyền
--                    nào trên bảng gốc (T1.9b bỏ hai quyền đọc cột trên land_parcel.parcel_geometry
--                    và land_parcel.admin_unit của T1.9).
--   geo_tile_reader  Tài khoản đăng nhập của pg_tileserv. Chỉ USAGE geo_tile và EXECUTE hàm MVT.
--                    KHÔNG là thành viên gddd_public_read (T1.9b): hai view hình học mới có cột
--                    geometry, pg_tileserv tự lộ mọi bảng, view có cột geometry mà tài khoản đọc
--                    được thành lớp bảng, đi vòng hàm MVT. Mật khẩu đặt bằng init.sh (chuỗi SCRAM).

\set ON_ERROR_STOP on

DO $$
BEGIN
  IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'geo_tile_owner') THEN
    CREATE ROLE geo_tile_owner NOLOGIN;
  END IF;
  -- Tạo NOLOGIN; init.sh chuyển sang LOGIN cùng lúc đặt mật khẩu.
  IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'geo_tile_reader') THEN
    CREATE ROLE geo_tile_reader NOLOGIN;
  END IF;
END
$$;

ALTER ROLE geo_tile_owner  NOLOGIN NOSUPERUSER NOBYPASSRLS NOCREATEDB NOCREATEROLE NOREPLICATION;
ALTER ROLE geo_tile_reader NOSUPERUSER NOBYPASSRLS NOCREATEDB NOCREATEROLE NOREPLICATION;

CREATE SCHEMA IF NOT EXISTS geo_tile AUTHORIZATION geo_tile_owner;
ALTER SCHEMA geo_tile OWNER TO geo_tile_owner;
REVOKE ALL ON SCHEMA geo_tile FROM PUBLIC;
GRANT USAGE ON SCHEMA geo_tile TO geo_tile_reader;

-- Chủ hàm: chỉ bốn view công khai, qua gddd_public_read (thừa hưởng quyền: USAGE schema
-- land_parcel, shared, transaction và SELECT trên view).
GRANT gddd_public_read TO geo_tile_owner;

-- Dọn quyền của bản T1.9 trên CSDL đã nạp trước (REVOKE quyền không có thì chỉ cảnh báo).
REVOKE SELECT (parcel_id, geom, centroid) ON land_parcel.parcel_geometry FROM geo_tile_owner;
REVOKE SELECT (code, name, level, valid_from, valid_to, boundary) ON land_parcel.admin_unit FROM geo_tile_owner;
REVOKE USAGE ON SCHEMA land_parcel FROM geo_tile_owner;
DO $$
BEGIN
  IF pg_has_role('geo_tile_reader', 'gddd_public_read', 'MEMBER') THEN
    REVOKE gddd_public_read FROM geo_tile_reader;
  END IF;
END
$$;
ALTER ROLE geo_tile_reader RESET app.actor_kind;
