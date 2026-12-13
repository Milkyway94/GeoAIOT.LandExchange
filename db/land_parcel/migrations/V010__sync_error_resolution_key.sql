-- =============================================================================
-- Sàn giao dịch đất đai thành phố Cần Thơ — PostgreSQL 16 + PostGIS 3.4
-- db/land_parcel/migrations/V010__sync_error_resolution_key.sql
--
-- Task T2.C6 (gom "Cần sửa hợp đồng" của T2.10c). ĐỀ XUẤT của tài liệu, không phải bản chốt.
--
-- Khoá ghi mốc của quyết định xử lý lỗi đồng bộ (ledger_record_type sync_error_resolution). Trước
-- T2.C6, ledger_record.record_id = sync_error_queue.id. blockchain-service coi (record_type,
-- record_id) là khoá của một bản ghi quyết định: cùng khoá mà khác record_hash thì không nối chuỗi
-- lần hai (AnchorService trả ALREADY_EXISTS; đường sự kiện ghi audit_log nhưng không ghi mốc, coi là
-- sự cố toàn vẹn). Một bản ghi lỗi có quyết định thứ hai (kể cả dòng có reconcile_request_id) sẽ
-- không bao giờ được ghi mốc: trái ràng buộc 6. Sửa (docs/09 mục 9.6 "Khoá ghi mốc", docs/04 QT-I9):
--   1. Cột resolution_audit_log_id: id dòng nhật ký kiểm toán của quyết định (aggregate_id của
--      audit.entry_recorded = blockchain.audit_log.id), cũng là ledger_record.record_id. Mỗi quyết
--      định một id mới, nên khoá ghi mốc không bao giờ trùng giữa hai quyết định. Ghi trong CÙNG câu
--      UPDATE với phán quyết.
--   2. chk_seq_resolution_audit: dòng đã đóng (resolved, ignored) phải có id này; id này chỉ có khi
--      có resolution_action. NOT VALID để không chặn nạp trên CSDL đã có dòng đóng trước T2.C6;
--      vẫn áp cho mọi dòng chèn hoặc sửa từ nay. PHÁ TƯƠNG THÍCH với câu UPDATE phán quyết hiện tại
--      của integration-gateway (services-go/integration-gateway/internal/store/admin.go): phải đặt
--      resolution_audit_log_id.
--   3. uq_sync_error_resolution_audit: một dòng nhật ký quyết định ứng với một dòng lỗi.
-- Quyền không đổi (svc_integration_gateway S I U, svc_land_parcel S). Chính sách hàng không đổi.
-- Phụ thuộc: land_parcel V001, V009.
-- =============================================================================

SET search_path TO land_parcel, common, public;

ALTER TABLE sync_error_queue
  ADD COLUMN resolution_audit_log_id uuid;  -- tham chiếu blockchain.audit_log(id), khác schema, không khoá ngoại
COMMENT ON COLUMN sync_error_queue.resolution_audit_log_id IS
  'Id dòng nhật ký kiểm toán của quyết định xử lý (aggregate_id của audit.entry_recorded), cũng là ledger_record.record_id của sync_error_resolution (T2.C6).';

ALTER TABLE sync_error_queue
  ADD CONSTRAINT chk_seq_resolution_audit CHECK (
    (status NOT IN ('resolved', 'ignored') OR resolution_audit_log_id IS NOT NULL)
    AND (resolution_audit_log_id IS NULL OR resolution_action IS NOT NULL)) NOT VALID;

CREATE UNIQUE INDEX uq_sync_error_resolution_audit ON sync_error_queue (resolution_audit_log_id)
  WHERE resolution_audit_log_id IS NOT NULL;

CALL common.transfer_schema_ownership('land_parcel');
