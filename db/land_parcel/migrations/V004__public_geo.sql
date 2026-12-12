-- =============================================================================
-- Sàn giao dịch đất đai thành phố Cần Thơ — PostgreSQL 16 + PostGIS 3.4
-- db/land_parcel/migrations/V004__public_geo.sql
--
-- Hai view công khai cho hình học (task T1.C5, từ báo cáo T1.9): pg_tileserv và mọi đường
-- công khai đọc hình học qua đây dưới vai trò gddd_public_read, không cần quyền đọc cột
-- trên bảng gốc land_parcel.parcel_geometry, land_parcel.admin_unit nữa (ADR-010; docs/06
-- AC-004; CLAUDE.md ràng buộc 1, 2).
--
--   public_parcel_geometry   hình học của đúng những thửa view shared.public_land_parcel
--                            cho thấy. Chỉ parcel_id, geom, centroid; thuộc tính công khai
--                            lấy từ shared.public_land_parcel (cùng danh sách cột, cùng mã
--                            CẦN CHỐT: T1.C1-PUBLIC-COLUMNS). Không có geom_3405,
--                            computed_area_m2, source_srid, synced_at.
--   public_admin_unit        ranh giới phường, xã MỌI phiên bản (valid_from, valid_to), để
--                            tra được địa chỉ ghi trên Giấy chứng nhận cấp trước 01/7/2025.
--                            Người đọc tự lọc theo ngày hiệu lực. Chỉ cấp city, ward,
--                            commune (enum admin_unit_level không có cấp huyện).
--
-- View chạy bằng quyền chủ view (gddd_owner). shared.land_parcel bật FORCE ROW LEVEL
-- SECURITY nên chủ view cũng chịu chính sách: public_parcel_geometry chỉ ra dòng khi phiên
-- đặt app.actor_kind = public hoặc citizen (chính sách p_land_parcel_public), giống
-- shared.public_land_parcel. admin_unit không có chính sách hàng (danh mục công khai).
-- security_barrier: điều kiện của người gọi không chạy trước điều kiện của view.
--
-- Phụ thuộc: land_parcel V001, V002, V003; shared V002 (view public_land_parcel).
-- =============================================================================

SET search_path TO land_parcel, common, public;

CREATE VIEW public_parcel_geometry WITH (security_barrier = true) AS
  SELECT g.parcel_id, g.geom, g.centroid
    FROM shared.public_land_parcel p
    JOIN parcel_geometry g ON g.parcel_id = p.id;
COMMENT ON VIEW public_parcel_geometry IS
  'Hình học thửa công khai (chỉ thửa có trong shared.public_land_parcel); đọc dưới vai trò gddd_public_read.';

CREATE VIEW public_admin_unit WITH (security_barrier = true) AS
  SELECT code, name, level, parent_code, status, valid_from, valid_to, centroid, boundary
    FROM admin_unit;
COMMENT ON VIEW public_admin_unit IS
  'Ranh giới đơn vị hành chính mọi phiên bản (valid_from, valid_to); đọc dưới vai trò gddd_public_read.';

GRANT USAGE ON SCHEMA land_parcel TO gddd_public_read;
GRANT SELECT ON public_parcel_geometry, public_admin_unit TO gddd_public_read;

CALL common.transfer_schema_ownership('land_parcel');
