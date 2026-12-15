-- =============================================================================
-- Sàn giao dịch đất đai thành phố Cần Thơ — PostgreSQL 16 + PostGIS 3.4
-- db/blockchain/migrations/V008__setting_complaint_ledger.sql
--
-- Task T4.C2 (hợp đồng sau T4.5 transaction-service). ĐỀ XUẤT của tài liệu, không phải bản chốt (CC-233).
--
-- ledger_record_type thêm hai giá trị, đặt SAU giá trị cũ để số thứ tự trong .proto không đổi:
--   'setting_change'     (LEDGER_RECORD_TYPE_SETTING_CHANGE = 12): một lần thay đổi cấu hình hệ thống có hiệu lực
--                        hoặc quyết định của lãnh đạo về đề nghị thay đổi (dòng transaction.system_setting_history có
--                        change_kind applied, approved hoặc rejected; docs/04 QT-S6). Dòng proposed không ghi mốc
--                        (chưa là quyết định).
--   'complaint_response' (LEDGER_RECORD_TYPE_COMPLAINT_RESPONSE = 13): văn bản trả lời cuối cùng của khiếu nại, tố cáo,
--                        phản ánh (transaction.complaint_response, is_final = true; docs/04 QT-K8).
-- Căn cứ: CLAUDE.md ràng buộc 6 "mọi quyết định hành chính phải vào nhật ký kiểm toán kèm người quyết định, và
-- phải ghi mốc lên sổ cái"; docs/09 mục 9.6 (danh sách đóng, sửa ở cùng task). Ghi theo lô, không thêm vào
-- anchor_immediate.
--
-- Cách làm như blockchain V006, V007: đổi tên kiểu cũ, tạo kiểu mới cùng tên, đổi kiểu bốn cột, xoá kiểu cũ.
-- Phụ thuộc: blockchain V007.
-- =============================================================================

SET search_path TO blockchain, common, public;

ALTER TYPE ledger_record_type RENAME TO ledger_record_type_v007;
CREATE TYPE ledger_record_type AS ENUM (
  'case_approval', 'case_rejection', 'case_step_change', 'legal_data_change',
  'restriction_add', 'restriction_remove', 'sync_error_resolution',
  'retention_destruction', 'periodic_report_finalize', 'privacy_request_decision',
  'retention_legal_hold', 'setting_change', 'complaint_response');

ALTER TABLE transaction_hash_chain
  ALTER COLUMN record_type TYPE ledger_record_type USING record_type::text::ledger_record_type;
ALTER TABLE anchor_record_link
  ALTER COLUMN record_type TYPE ledger_record_type USING record_type::text::ledger_record_type;
ALTER TABLE verification_code
  ALTER COLUMN record_type TYPE ledger_record_type USING record_type::text::ledger_record_type;
ALTER TABLE audit_log
  ALTER COLUMN ledger_record_type TYPE ledger_record_type USING ledger_record_type::text::ledger_record_type;

DROP TYPE ledger_record_type_v007;

COMMENT ON TYPE ledger_record_type IS
  'Loại bản ghi bắt buộc ghi mốc, danh sách đóng mười ba giá trị (T4.C2 thêm setting_change, complaint_response, đề xuất).';

CALL common.transfer_schema_ownership('blockchain');
