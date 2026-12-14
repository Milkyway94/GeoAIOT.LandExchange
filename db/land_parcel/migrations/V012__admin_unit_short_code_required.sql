-- =============================================================================
-- Sàn giao dịch đất đai thành phố Cần Thơ — PostgreSQL 16 + PostGIS 3.4
-- db/land_parcel/migrations/V012__admin_unit_short_code_required.sql
--
-- Task T2.C10, từ báo cáo V2 (ghi nhận G3, CẦN CHỐT T2.6-MAP-SHEET-FORMAT). ĐỀ XUẤT của tài liệu,
-- không phải bản chốt. docs/03 mục 3.1: short_code "chỉ đơn vị đang hiệu lực mới cần" — nay thành
-- ràng buộc: phường, xã đang hiệu lực (level ward hoặc commune, status active) phải có short_code.
--
-- Lý do chặn ngay lúc nạp chứ không chờ lúc tạo hồ sơ: admin_unit có phiên bản (ràng buộc 2), trigger
-- guard_admin_unit_version chặn UPDATE short_code. Nạp một phường, xã đang hiệu lực thiếu short_code thì
-- không bao giờ bổ sung được nữa (trừ tạo phiên bản mới, CC-107), và mọi hồ sơ của đơn vị đó không sinh
-- được mã (docs/03 mục 2.2). Cấp thành phố không dùng trong mã hồ sơ nên không bắt buộc.
--
-- NOT VALID: dữ liệu đã nạp trước migration này (dữ liệu giả lập của máy phát triển) có thể vi phạm;
-- ràng buộc chỉ áp cho dòng ghi mới và dòng được UPDATE. Đóng hiệu lực một dòng cũ thiếu short_code
-- (status sang merged, dissolved) vẫn được vì dòng mới không còn active. Muốn VALIDATE thì phải nạp
-- lại đơn vị đó dưới phiên bản mới có short_code.
-- Hồ sơ của đơn vị còn thiếu short_code (dữ liệu cũ): transaction-service trả 422 PARCEL_NOT_TRADABLE
-- theo docs/04 QT-C4a, không trả 500.
-- Phụ thuộc: land_parcel V001.
-- =============================================================================

SET search_path TO land_parcel, common, public;

ALTER TABLE admin_unit ADD CONSTRAINT chk_admin_unit_active_short_code CHECK (
  level = 'city' OR status <> 'active' OR short_code IS NOT NULL) NOT VALID;
COMMENT ON CONSTRAINT chk_admin_unit_active_short_code ON admin_unit IS
  'Phuong, xa dang hieu luc phai co short_code de sinh ma ho so (docs/03 muc 2.2, 3.1; T2.C10, de xuat). NOT VALID.';

CALL common.transfer_schema_ownership('land_parcel');
