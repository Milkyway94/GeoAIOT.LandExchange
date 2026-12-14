-- =============================================================================
-- Sàn giao dịch đất đai thành phố Cần Thơ — PostgreSQL 16 + PostGIS 3.4
-- db/blockchain/migrations/V007__retention_legal_hold.sql
--
-- Task T4.C1 (hợp đồng sau T4.3 document-service). ĐỀ XUẤT của tài liệu, không phải bản chốt.
--
-- ledger_record_type thêm 'retention_legal_hold': quyết định đặt hoặc gỡ cờ giữ lại vì lý do pháp lý của một
-- hồ sơ (document.retention_legal_hold, docs/04 mục 3.22 QT-RT9). Cờ quyết định tài liệu có bị tiêu huỷ hay
-- không, có người quyết định (lãnh đạo đơn vị), nên phải ghi mốc (CLAUDE.md ràng buộc 6; docs/09 mục 9.6).
-- Giá trị đặt SAU giá trị cũ để số thứ tự trong .proto không đổi (LEDGER_RECORD_TYPE_RETENTION_LEGAL_HOLD = 11).
-- Ghi theo lô (không thêm vào anchor_immediate).
--
-- Cách làm như blockchain V006: đổi tên kiểu cũ, tạo kiểu mới cùng tên, đổi kiểu bốn cột, xoá kiểu cũ.
-- Phụ thuộc: blockchain V006.
-- =============================================================================

SET search_path TO blockchain, common, public;

ALTER TYPE ledger_record_type RENAME TO ledger_record_type_v006;
CREATE TYPE ledger_record_type AS ENUM (
  'case_approval', 'case_rejection', 'case_step_change', 'legal_data_change',
  'restriction_add', 'restriction_remove', 'sync_error_resolution',
  'retention_destruction', 'periodic_report_finalize', 'privacy_request_decision',
  'retention_legal_hold');

ALTER TABLE transaction_hash_chain
  ALTER COLUMN record_type TYPE ledger_record_type USING record_type::text::ledger_record_type;
ALTER TABLE anchor_record_link
  ALTER COLUMN record_type TYPE ledger_record_type USING record_type::text::ledger_record_type;
ALTER TABLE verification_code
  ALTER COLUMN record_type TYPE ledger_record_type USING record_type::text::ledger_record_type;
ALTER TABLE audit_log
  ALTER COLUMN ledger_record_type TYPE ledger_record_type USING ledger_record_type::text::ledger_record_type;

DROP TYPE ledger_record_type_v006;

COMMENT ON TYPE ledger_record_type IS
  'Loại bản ghi bắt buộc ghi mốc, danh sách đóng mười một giá trị (T4.C1 thêm retention_legal_hold, đề xuất).';

CALL common.transfer_schema_ownership('blockchain');
