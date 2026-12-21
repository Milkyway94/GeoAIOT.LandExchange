-- =============================================================================
-- Sàn giao dịch đất đai thành phố Cần Thơ — PostgreSQL 16 + PostGIS 3.4
-- db/identity/migrations/V006__delegation_verify.sql
--
-- Hợp đồng hiện thực luồng uỷ quyền công dân (đề xuất của tài liệu, theo QT-ID7, QT-ID8):
--   * thêm delegation.verified_at (thời điểm cán bộ xác nhận văn bản công chứng), khớp trường
--     verified_at của OpenAPI Delegation và tách khỏi verified_by (người xác nhận);
--   * ràng buộc chk_delegation_verified buộc verified_by và verified_at có mặt cùng nhau;
--   * thêm mã quyền delegation.verify (module identity, is_sensitive = true) để cán bộ xác thực
--     và lãnh đạo đơn vị xác nhận văn bản uỷ quyền trước khi uỷ quyền chuyển pending_verification
--     -> active (QT-ID8, docs/06 AC-047).
-- Phụ thuộc: identity V001, V002 (đã cấp SELECT/INSERT/UPDATE trên delegation, permission,
-- role_permission cho svc_identity).
-- =============================================================================

SET search_path TO identity, common, public;

ALTER TABLE delegation ADD COLUMN verified_at timestamptz;

UPDATE delegation
   SET verified_at = updated_at
 WHERE verified_by IS NOT NULL
   AND verified_at IS NULL;

ALTER TABLE delegation
  ADD CONSTRAINT chk_delegation_verified
  CHECK ((verified_by IS NULL) = (verified_at IS NULL));

COMMENT ON COLUMN delegation.verified_at IS
  'Thoi diem can bo xac nhan van ban cong chung (verified_by); cung co mat voi verified_by.';

INSERT INTO permission (code, name, module, is_sensitive) VALUES
  ('delegation.verify', 'Xác nhận văn bản uỷ quyền công dân', 'identity', true);

INSERT INTO role_permission (role_code, permission_code) VALUES
  ('verification_officer', 'delegation.verify'),
  ('unit_leader', 'delegation.verify');

CALL common.transfer_schema_ownership('identity');
