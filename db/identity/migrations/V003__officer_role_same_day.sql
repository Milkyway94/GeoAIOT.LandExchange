-- =============================================================================
-- Sàn giao dịch đất đai thành phố Cần Thơ — PostgreSQL 16 + PostGIS 3.4
-- db/identity/migrations/V003__officer_role_same_day.sql
--
-- Task T2.C2, từ báo cáo T2.2. Sửa lỗi (CẦN CHỐT T2.2-OFFICER-ROLE-SAME-DAY trong identity-service).
--
-- chk_officer_role_validity đòi valid_to > valid_from. Vai trò gán rồi thu hồi trong cùng ngày
-- (gán nhầm) không đóng được: svc_identity không có DELETE trên officer_role (lịch sử gán vai trò
-- là dữ liệu kiểm toán), còn đặt valid_to = valid_from thì vi phạm CHECK. identity-service đang lùi
-- valid_from một ngày, làm sai lịch sử (vai trò như đã hiệu lực từ hôm qua).
-- Sửa: cho phép valid_to = valid_from. Khoảng [valid_from, valid_to) khi hai ngày bằng nhau là khoảng
-- rỗng: vai trò KHÔNG hiệu lực ngày nào, đúng với định nghĩa "đang hiệu lực" (valid_from <= hôm nay
-- và valid_to trống hoặc sau hôm nay, contracts/proto/gddd/identity/v1/access_service.proto). Dòng
-- vẫn giữ để biết ai đã gán và thu hồi.
-- Phụ thuộc: identity V002.
-- =============================================================================

SET search_path TO identity, common, public;

ALTER TABLE officer_role DROP CONSTRAINT chk_officer_role_validity;
ALTER TABLE officer_role ADD CONSTRAINT chk_officer_role_validity
  CHECK (valid_to IS NULL OR valid_to >= valid_from);
COMMENT ON CONSTRAINT chk_officer_role_validity ON officer_role IS
  'valid_to = valid_from là khoảng rỗng: gán rồi thu hồi trong cùng ngày, vai trò không hiệu lực ngày nào (T2.C2).';
