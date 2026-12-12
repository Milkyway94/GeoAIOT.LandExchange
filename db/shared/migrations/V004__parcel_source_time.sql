-- =============================================================================
-- Sàn giao dịch đất đai thành phố Cần Thơ — PostgreSQL 16 + PostGIS 3.4
-- db/shared/migrations/V004__parcel_source_time.sql
--
-- Task T2.C1, từ báo cáo T1.6b. Cả hai thay đổi là ĐỀ XUẤT của tài liệu.
--
-- 1. Cột land_parcel.source_updated_at: thời điểm VNPT iLIS cập nhật bản ghi thửa. Căn cứ
--    docs/05 mục 5.11 nguyên tắc 4 ("mỗi bản ghi đồng bộ lưu source_updated_at và synced_at;
--    khi so sánh luôn so theo source_updated_at"). Nguồn giá trị: payload.source_updated_at của
--    sự kiện ilis.parcel_snapshot_synced. null khi iLIS không trả trường này (CC-08): bên áp
--    ảnh dữ liệu không được suy đoán thứ tự, không lấy synced_at thay.
--    Không thêm vào view công khai.
--
-- 2. View shared.public_land_parcel thêm cột planning_affected_area_m2 (cuối danh sách cột).
--    planning_status đã công khai; diện tích bị quy hoạch là thông tin quy hoạch cùng loại,
--    không phải dữ liệu cá nhân. Vẫn thuộc CẦN CHỐT: T1.C1-PUBLIC-COLUMNS (Văn phòng Đăng ký
--    đất đai thành phố trả lời danh sách cột công khai).
--    View vẫn không WHERE, không JOIN: không cần security_barrier (T1.C8, T41a kiểm).
--    CREATE OR REPLACE VIEW giữ quyền đã cấp và chủ sở hữu; tuỳ chọn view đặt lại theo câu lệnh
--    (không có security_barrier, đúng như shared V003).
--
-- Phụ thuộc: shared V003, land_parcel V006 (view public_parcel_geometry nối view này).
-- =============================================================================

SET search_path TO shared, common, public;

ALTER TABLE land_parcel ADD COLUMN IF NOT EXISTS source_updated_at timestamptz;
COMMENT ON COLUMN land_parcel.source_updated_at IS
  'Thời điểm VNPT iLIS cập nhật bản ghi (docs/05 mục 5.11 nguyên tắc 4); null khi iLIS không trả (CC-08). So thứ tự theo cột này, không theo synced_at.';

CREATE OR REPLACE VIEW public_land_parcel AS
  SELECT id, parcel_code, map_sheet_no, parcel_no, admin_unit_code, address_text,
         land_type_code, area_m2, term_type, planning_status, trade_status,
         planning_affected_area_m2
    FROM land_parcel;
COMMENT ON VIEW public_land_parcel IS
  'Cột thửa đất công khai cho tra cứu không đăng nhập; đọc dưới vai trò gddd_public_read. Không WHERE: '
  'dòng do chính sách hàng của shared.land_parcel lọc, nên không cần security_barrier (T1.C8). Thêm WHERE thì bật lại security_barrier. '
  'planning_affected_area_m2 thêm ở T2.C1 (CẦN CHỐT: T1.C1-PUBLIC-COLUMNS).';

CALL common.transfer_schema_ownership('shared');
