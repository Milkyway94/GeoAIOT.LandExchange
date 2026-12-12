-- =============================================================================
-- Sàn giao dịch đất đai thành phố Cần Thơ — PostgreSQL 16 + PostGIS 3.4
-- db/land_parcel/migrations/V006__public_geo_bbox.sql
--
-- Đường công khai cho hình học dùng được chỉ mục GiST (task T1.C8, từ báo cáo T1.9b). T1.9b
-- đo dưới geo_tile_owner (enable_seqscan = off): điều kiện `geom && <khung tile>` không đẩy
-- được vào view có security_barrier vì toán tử && của PostGIS không leakproof, nên mỗi tile
-- quét cả bảng. Cách chọn (đề xuất của tài liệu; phân tích ở db/README.md mục "View công khai
-- và security_barrier"):
--
-- 1. public_admin_unit: BỎ security_barrier. View không WHERE, không JOIN, bảng nền
--    land_parcel.admin_unit không bật chính sách hàng: mọi dòng của bảng đều là dòng của view,
--    hàm rò rỉ của người gọi không thấy thêm được dòng nào, và chỉ nhận cột của view.
--
-- 2. public_parcel_geometry: GIỮ security_barrier. View tự lọc dòng bằng JOIN với
--    shared.public_land_parcel; bảng nền parcel_geometry KHÔNG có chính sách hàng. Bỏ barrier
--    thì điều kiện không leakproof của người gọi trên geom bị đẩy xuống lần quét
--    parcel_geometry, chạy trên cả hình học của thửa mà chính sách của shared.land_parcel che
--    (vai trò gddd_public_read tạo được hàm rò rỉ: mặc định PUBLIC có quyền TEMP trên cơ sở dữ
--    liệu, nên CREATE FUNCTION pg_temp.<hàm> làm được, plpgsql là ngôn ngữ tin cậy).
--    Thay vào đó thêm hàm public_parcel_geometry_in_bbox(bbox): SECURITY DEFINER, chủ
--    gddd_owner (chủ view), điều kiện && nằm TRONG câu truy vấn của hàm nên dùng
--    idx_parcel_geom; người gọi chỉ truyền một giá trị hình học, không đưa được hàm nào vào
--    trong. Dòng ra đúng bằng dòng view public_parcel_geometry cho thấy với cùng biến phiên
--    (nối shared.public_land_parcel, chính sách hàng của shared.land_parcel áp cho chủ hàm vì
--    FORCE); cột ra đúng ba cột của view (kiểu trả về là kiểu dòng của view).
--    Hàm KHÔNG cố định app.actor_kind: như view, kết quả theo biến phiên của người gọi
--    (geo-tile tự cố định app.* = public trong hàm MVT của nó).
--
-- Không có hàm cho ranh giới: sau bước 1, `boundary && <khung>` đẩy thẳng vào view và dùng
-- idx_admin_unit_boundary.
--
-- Phụ thuộc: land_parcel V004; shared V003 (public_land_parcel không còn security_barrier để
-- phép nối theo id trong hàm dùng land_parcel_pkey).
-- =============================================================================

SET search_path TO land_parcel, common, public;

-- 1. Ranh giới: view không lọc dòng -----------------------------------------------
ALTER VIEW public_admin_unit RESET (security_barrier);
COMMENT ON VIEW public_admin_unit IS
  'Ranh giới đơn vị hành chính mọi phiên bản (valid_from, valid_to); đọc dưới vai trò gddd_public_read. '
  'Không WHERE, bảng nền không có chính sách hàng: không cần security_barrier, && dùng idx_admin_unit_boundary (T1.C8).';

-- 2. Hình học thửa: giữ barrier ở view, thêm hàm theo khung --------------------------
COMMENT ON VIEW public_parcel_geometry IS
  'Hình học thửa công khai (chỉ thửa có trong shared.public_land_parcel); đọc dưới vai trò gddd_public_read. '
  'Giữ security_barrier (view tự lọc dòng bằng JOIN). Lọc theo khung dùng public_parcel_geometry_in_bbox (T1.C8).';

CREATE FUNCTION public_parcel_geometry_in_bbox(bbox geometry)
RETURNS SETOF land_parcel.public_parcel_geometry
LANGUAGE sql STABLE PARALLEL SAFE SECURITY DEFINER
SET search_path = pg_catalog, public
AS $fn$
  SELECT g.parcel_id, g.geom, g.centroid
    FROM land_parcel.parcel_geometry g
    JOIN shared.public_land_parcel p ON p.id = g.parcel_id
   WHERE g.geom && $1
$fn$;
COMMENT ON FUNCTION public_parcel_geometry_in_bbox(geometry) IS
  'Dòng của view public_parcel_geometry có geom giao khung bbox (EPSG:4326), dùng idx_parcel_geom. '
  'SECURITY DEFINER chủ gddd_owner; chính sách hàng của shared.land_parcel theo biến phiên của người gọi (T1.C8).';

REVOKE ALL ON FUNCTION public_parcel_geometry_in_bbox(geometry) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION public_parcel_geometry_in_bbox(geometry) TO gddd_public_read;

CALL common.transfer_schema_ownership('land_parcel');
