-- =============================================================================
-- Sàn giao dịch đất đai thành phố Cần Thơ — PostgreSQL 16 + PostGIS 3.4
-- db/document/migrations/V005__citizen_signature_verification.sql
--
-- Task T2.C10, từ báo cáo V2 (ghi nhận G2, CẦN CHỐT T2.6-SIGNATURE-VERIFY). ĐỀ XUẤT của tài liệu, không
-- phải bản chốt. POST /api/v1/cases/{id}/submit nhận khối signature của công dân; trước T2.C10 không có
-- đường nào kiểm chữ ký đó (DocumentService.VerifySignature chỉ có officer_id, bảng chỉ có officer_id).
-- Từ T2.C10: VerifySignatureRequest có thêm citizen_id (proto, thêm trường, tương thích ngược), và mỗi lần
-- kiểm chữ ký của công dân có đối tượng được ký cũng ghi một dòng ở bảng này (docs/09 mục 9.4a cột "Lưu").
-- Tên bảng giữ nguyên (đổi tên là thay đổi phá vỡ cho document-service); bảng nay lưu cả chữ ký của công
-- dân. Quy tắc gắn chứng thư với công dân: CẦN CHỐT CC-189 (docs/12).
--
-- Thay đổi:
--   1. officer_id bỏ NOT NULL; thêm citizen_id (identity.citizen(id), khác schema, không khoá ngoại);
--      đúng một trong hai có giá trị (chk_osv_signer).
--   2. Chính sách ghi: thêm nhánh phiên công dân ghi dòng của chính mình. Chính sách đọc không đổi
--      (tiến trình nền, cán bộ được xem nội dung hồ sơ; công dân không đọc bảng này).
-- Phụ thuộc: document V004.
-- =============================================================================

SET search_path TO document, common, public;

ALTER TABLE officer_signature_verification ALTER COLUMN officer_id DROP NOT NULL;
ALTER TABLE officer_signature_verification ADD COLUMN citizen_id uuid;  -- identity.citizen(id), không khoá ngoại
ALTER TABLE officer_signature_verification ADD CONSTRAINT chk_osv_signer CHECK (
  num_nonnulls(officer_id, citizen_id) = 1);
COMMENT ON COLUMN officer_signature_verification.citizen_id IS
  'Cong dan ky (nop ho so, T2.C10). Dung mot trong officer_id, citizen_id co gia tri (chk_osv_signer).';
COMMENT ON TABLE officer_signature_verification IS
  'Moi lan kiem chu ky so ca nhan (can bo, tu T2.C10 ca cong dan) co doi tuong duoc ky (docs/09 muc 9.4a), hop le va khong hop le. Bat bien (T2.C8, T2.C10, de xuat).';

CREATE INDEX idx_osv_citizen ON officer_signature_verification (citizen_id, checked_at DESC)
  WHERE citizen_id IS NOT NULL;

DROP POLICY p_osv_insert ON officer_signature_verification;
CREATE POLICY p_osv_insert ON officer_signature_verification FOR INSERT
  WITH CHECK (common.app_actor_kind() = 'system'
              OR (common.app_actor_kind() = 'officer' AND officer_id = common.app_actor_id() AND citizen_id IS NULL)
              OR (common.app_actor_kind() = 'citizen' AND citizen_id = common.app_actor_id() AND officer_id IS NULL));

CALL common.transfer_schema_ownership('document');
