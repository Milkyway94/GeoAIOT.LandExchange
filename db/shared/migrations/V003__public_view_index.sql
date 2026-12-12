-- =============================================================================
-- Sàn giao dịch đất đai thành phố Cần Thơ — PostgreSQL 16 + PostGIS 3.4
-- db/shared/migrations/V003__public_view_index.sql
--
-- Bỏ security_barrier ở view shared.public_land_parcel (task T1.C8, từ báo cáo T1.9b) để câu
-- truy vấn công khai nối theo id (geo-tile: public_parcel_geometry JOIN public_land_parcel
-- ON p.id = g.parcel_id) dùng được khoá chính land_parcel_pkey thay vì quét cả bảng.
--
-- Vì sao an toàn (đề xuất của tài liệu, phân tích đầy đủ ở db/README.md mục "View công khai
-- và security_barrier"):
--   - View không có WHERE, không nối bảng khác: không tự loại dòng nào. Dòng lộ ra do chính
--     sách hàng của shared.land_parcel quyết (FORCE ROW LEVEL SECURITY, p_land_parcel_public).
--   - PostgreSQL luôn chạy điều kiện của chính sách hàng trước mọi điều kiện không leakproof
--     của người gọi (security qual), có hay không có security_barrier ở view phía trên. Hàm
--     "rò rỉ" của người gọi (vd hàm tạm pg_temp RAISE NOTICE) chỉ nhận dòng chính sách cho
--     qua, và chỉ nhận cột của view.
--   - Không đổi danh sách cột (CẦN CHỐT: T1.C1-PUBLIC-COLUMNS giữ nguyên).
-- Luật giữ từ nay: view công khai nào tự lọc dòng bằng WHERE hoặc JOIN thì PHẢI giữ
-- security_barrier. Thêm WHERE vào view này thì phải bật lại security_barrier cùng lúc.
-- specs/kiem-thu-rang-buoc.sql T41 kiểm cả hai điều.
--
-- Phụ thuộc: shared V002.
-- =============================================================================

SET search_path TO shared, common, public;

ALTER VIEW public_land_parcel RESET (security_barrier);
COMMENT ON VIEW public_land_parcel IS
  'Cột thửa đất công khai cho tra cứu không đăng nhập; đọc dưới vai trò gddd_public_read. Không WHERE: '
  'dòng do chính sách hàng của shared.land_parcel lọc, nên không cần security_barrier (T1.C8). Thêm WHERE thì bật lại security_barrier.';

CALL common.transfer_schema_ownership('shared');
