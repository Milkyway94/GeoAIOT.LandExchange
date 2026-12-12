-- =============================================================================
-- Sàn giao dịch đất đai thành phố Cần Thơ — PostgreSQL 16 + PostGIS 3.4
-- db/document/migrations/V002__access.sql
--
-- Quyền của svc_document trên schema document và chính sách hàng cho case_document
-- (task T1.C1; docs/06 mục 3.2 lớp 2, mục 4; CLAUDE.md ràng buộc 9).
--
-- case_document là nội dung hồ sơ nhưng không mang mã phường, xã và không có khoá ngoại
-- sang shared.transaction_case (document-service không được đọc schema khác). Nên chính
-- sách ở đây chỉ chặn được: phiên không có ngữ cảnh, quản trị hệ thống, vai trò không xem
-- nội dung hồ sơ; chưa lọc theo địa bàn.
-- CẦN CHỐT: T1.C1-DOC-SCOPE — thêm cột admin_unit_code (chép từ hồ sơ khi tạo) để lọc theo
-- địa bàn ở tầng cơ sở dữ liệu, hay giữ lọc địa bàn ở lớp 1. Người trả lời: kiến trúc trưởng.
-- Phụ thuộc: common V002, document V001.
-- =============================================================================

SET search_path TO document, common, public;

GRANT USAGE ON SCHEMA document TO svc_document;
GRANT SELECT, INSERT, UPDATE ON document_type, case_document, retention_policy, retention_due_item,
  document_template, document_template_version, outbox_event
  TO svc_document;

ALTER TABLE case_document ENABLE ROW LEVEL SECURITY;
ALTER TABLE case_document FORCE ROW LEVEL SECURITY;

-- Cán bộ được xem nội dung hồ sơ, và tiến trình nền.
CREATE POLICY p_case_document_content ON case_document
  USING (common.app_content_reader())
  WITH CHECK (common.app_content_reader());

-- Công dân: tệp chính mình tải lên.
CREATE POLICY p_case_document_citizen ON case_document
  USING (uploaded_by_citizen_id = common.app_citizen_id())
  WITH CHECK (uploaded_by_citizen_id = common.app_citizen_id());

CALL common.transfer_schema_ownership('document');
