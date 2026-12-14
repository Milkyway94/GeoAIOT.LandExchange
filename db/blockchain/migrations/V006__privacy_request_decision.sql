-- =============================================================================
-- Sàn giao dịch đất đai thành phố Cần Thơ — PostgreSQL 16 + PostGIS 3.4
-- db/blockchain/migrations/V006__privacy_request_decision.sql
--
-- Task T4.C0 (gom "Cần sửa hợp đồng" của T4.2 identity). ĐỀ XUẤT của tài liệu, không phải bản chốt.
--
-- ledger_record_type thêm 'privacy_request_decision': quyết định trả lời (respond) hoặc từ chối (refuse)
-- một yêu cầu của chủ thể dữ liệu (docs/04 mục 3.21, QT-PR12). Đây là quyết định hành chính có người
-- quyết định, nên phải ghi mốc (CLAUDE.md ràng buộc 6; docs/09 mục 9.6 "Vào thời điểm nào").
-- Giá trị đặt SAU giá trị cũ để số thứ tự trong .proto (gddd.blockchain.v1.LedgerRecordType) không đổi
-- (thêm LEDGER_RECORD_TYPE_PRIVACY_REQUEST_DECISION = 10).
--
-- Cách làm như transaction V009 (lease_rent_cycle): đổi tên kiểu cũ, tạo kiểu mới cùng tên bằng CREATE
-- TYPE, đổi kiểu bốn cột, xoá kiểu cũ. Không dùng ALTER TYPE ... ADD VALUE vì giá trị thêm bằng ADD VALUE
-- không dùng được trong cùng giao dịch nạp và các script kiểm đọc enum từ CREATE TYPE (bản sau thắng).
-- Đổi kiểu cột không chạy trigger hàng (forbid_update_delete của bảng bất biến không bị chạm); chỉ mục
-- trên các cột này được dựng lại tự động.
-- Phụ thuộc: blockchain V001, V003 (audit_log.ledger_record_type), V005 (verification_code).
-- =============================================================================

SET search_path TO blockchain, common, public;

ALTER TYPE ledger_record_type RENAME TO ledger_record_type_v001;
CREATE TYPE ledger_record_type AS ENUM (
  'case_approval', 'case_rejection', 'case_step_change', 'legal_data_change',
  'restriction_add', 'restriction_remove', 'sync_error_resolution',
  'retention_destruction', 'periodic_report_finalize', 'privacy_request_decision');

ALTER TABLE transaction_hash_chain
  ALTER COLUMN record_type TYPE ledger_record_type USING record_type::text::ledger_record_type;
ALTER TABLE anchor_record_link
  ALTER COLUMN record_type TYPE ledger_record_type USING record_type::text::ledger_record_type;
ALTER TABLE verification_code
  ALTER COLUMN record_type TYPE ledger_record_type USING record_type::text::ledger_record_type;
ALTER TABLE audit_log
  ALTER COLUMN ledger_record_type TYPE ledger_record_type USING ledger_record_type::text::ledger_record_type;

DROP TYPE ledger_record_type_v001;

COMMENT ON TYPE ledger_record_type IS
  'Loại bản ghi bắt buộc ghi mốc, danh sách đóng mười giá trị (T4.C0 thêm privacy_request_decision, đề xuất).';

CALL common.transfer_schema_ownership('blockchain');
