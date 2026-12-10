-- =============================================================================
-- Sàn giao dịch đất đai thành phố Cần Thơ — PostgreSQL 16 + PostGIS 3.4
-- db/blockchain/migrations/V002__access.sql
--
-- Quyền của svc_blockchain trên schema blockchain (task T1.C1, ADR-001 hệ quả 1).
-- Ba bảng bất biến (audit_log, transaction_hash_chain, anchor_record_link) chỉ cấp SELECT,
-- INSERT: tài khoản ứng dụng không có cả quyền UPDATE lẫn DELETE, ngoài trigger
-- forbid_update_delete. Không cấp TRUNCATE ở đâu cả. Tài khoản này không phải chủ bảng
-- nên không gỡ được trigger, không ALTER TABLE, không đặt session_replication_role
-- (CLAUDE.md ràng buộc 6; giới hạn ghi ở docs/13 mục 13.14).
-- Phụ thuộc: common V002, blockchain V001.
-- =============================================================================

SET search_path TO blockchain, common, public;

GRANT USAGE ON SCHEMA blockchain TO svc_blockchain;
GRANT SELECT, INSERT, UPDATE ON blockchain_anchor, outbox_event TO svc_blockchain;
GRANT SELECT, INSERT ON audit_log, transaction_hash_chain, anchor_record_link TO svc_blockchain;

CALL common.transfer_schema_ownership('blockchain');
