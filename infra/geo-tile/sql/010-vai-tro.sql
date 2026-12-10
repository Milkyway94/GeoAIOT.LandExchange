-- geo-tile: vai trò và schema cho pg_tileserv (task T1.9). Chạy bằng siêu người dùng, sau khi
-- db/ đã nạp (cần gddd_public_read, land_parcel.admin_unit, land_parcel.parcel_geometry).
-- Chạy lại an toàn.
--
-- Không phải migration của db/: đây là cấu hình hạ tầng của dịch vụ geo-tile. Hai quyền đọc cột
-- trên bảng của land_parcel dưới đây là chỗ hở của hợp đồng (chưa có view công khai cho hình học
-- thửa và ranh giới đơn vị hành chính), ghi ở mục "Cần sửa hợp đồng" của báo cáo T1.9.
--
-- Vai trò:
--   geo_tile_owner   NOLOGIN. Chủ schema geo_tile và các hàm MVT SECURITY DEFINER. Chỉ đọc đúng
--                    các cột hình học công khai và hai view công khai (qua gddd_public_read).
--   geo_tile_reader  Tài khoản đăng nhập của pg_tileserv. Chỉ USAGE geo_tile, EXECUTE hàm MVT, và
--                    thành viên gddd_public_read. Mật khẩu đặt bằng init.sh (chuỗi SCRAM).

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

-- Chủ hàm: hai view công khai qua gddd_public_read (thừa hưởng quyền), cộng cột hình học.
GRANT gddd_public_read TO geo_tile_owner;
GRANT USAGE ON SCHEMA land_parcel TO geo_tile_owner;
GRANT SELECT (parcel_id, geom, centroid) ON land_parcel.parcel_geometry TO geo_tile_owner;
GRANT SELECT (code, name, level, valid_from, valid_to, boundary) ON land_parcel.admin_unit TO geo_tile_owner;

-- pg_tileserv: theo lời giao task, thành viên gddd_public_read và đường công khai.
GRANT gddd_public_read TO geo_tile_reader;
ALTER ROLE geo_tile_reader SET app.actor_kind = 'public';
