-- =============================================================================
-- Sàn giao dịch đất đai thành phố Cần Thơ — PostgreSQL 16 + PostGIS 3.4
-- db/land_parcel/migrations/V009__reconcile_request.sql
--
-- Task T2.C5 (gom "Cần sửa hợp đồng" của T2.7c). ĐỀ XUẤT của tài liệu, không phải bản chốt.
--
-- POST /me/parcels/reconcile-request (land-parcel-service) xếp một mục e_cert_not_found vào
-- sync_error_queue qua RPC IlisService.QueueReconcileRequest của integration-gateway (chủ duy nhất
-- ghi bảng này, docs/04 mục 3.2 QT-P5). Yêu cầu của công dân chưa có parcel_id, ilis_parcel_id:
-- theo uq_sync_error_target cũ mọi yêu cầu như vậy gộp thành MỘT bản ghi. Sửa:
--   1. Ba cột: reconcile_request_id (request_id do land-parcel-service cấp, khoá chống lặp của RPC),
--      requested_by_citizen_id, request_payload_sha256 (SHA-256 thân yêu cầu dạng chuẩn, 32 byte;
--      gọi lại cùng request_id mà khác băm thì integration-gateway trả ALREADY_EXISTS).
--   2. uq_sync_error_target thêm biểu thức thứ sáu COALESCE(reconcile_request_id, uuid 0):
--      PHÁ TƯƠNG THÍCH với mệnh đề ON CONFLICT năm biểu thức đang có ở integration-gateway
--      (services-go/integration-gateway/internal/store/syncjob.go) — phải thêm biểu thức thứ sáu.
--   3. uq_sync_error_reconcile_request: một request_id một dòng.
-- Quyền không đổi (svc_integration_gateway S I U, svc_land_parcel S). Chính sách hàng không đổi:
-- integration-gateway ghi dưới phiên system; admin_unit_code lấy từ mã phường xã công dân khai
-- nếu có, rỗng thì chỉ cán bộ toàn thành phố thấy (V008).
-- Phụ thuộc: land_parcel V005, V008.
-- =============================================================================

SET search_path TO land_parcel, common, public;

ALTER TABLE sync_error_queue
  ADD COLUMN reconcile_request_id     uuid,
  ADD COLUMN requested_by_citizen_id  uuid,  -- tham chiếu identity.citizen(id), đồng bộ qua sự kiện, không khoá ngoại
  ADD COLUMN request_payload_sha256   bytea,
  ADD CONSTRAINT chk_seq_reconcile_request CHECK (
    (reconcile_request_id IS NULL AND requested_by_citizen_id IS NULL AND request_payload_sha256 IS NULL)
    OR (reconcile_request_id IS NOT NULL AND requested_by_citizen_id IS NOT NULL
        AND request_payload_sha256 IS NOT NULL AND octet_length(request_payload_sha256) = 32
        AND error_code = 'e_cert_not_found'));
COMMENT ON COLUMN sync_error_queue.reconcile_request_id IS
  'request_id của yêu cầu đối chiếu do công dân gửi (POST /me/parcels/reconcile-request, T2.C5). Rỗng với lỗi do đồng bộ phát hiện.';
COMMENT ON COLUMN sync_error_queue.requested_by_citizen_id IS
  'Công dân gửi yêu cầu đối chiếu (T2.C5).';
COMMENT ON COLUMN sync_error_queue.request_payload_sha256 IS
  'SHA-256 thân yêu cầu đối chiếu dạng chuẩn; khác băm cùng request_id thì từ chối (T2.C5).';

DROP INDEX uq_sync_error_target;
CREATE UNIQUE INDEX uq_sync_error_target ON sync_error_queue (
  endpoint_code,
  error_code,
  COALESCE(parcel_id, '00000000-0000-0000-0000-000000000000'::uuid),
  COALESCE(payment_transaction_id, '00000000-0000-0000-0000-000000000000'::uuid),
  COALESCE(ilis_parcel_id, ''),
  COALESCE(reconcile_request_id, '00000000-0000-0000-0000-000000000000'::uuid));

CREATE UNIQUE INDEX uq_sync_error_reconcile_request ON sync_error_queue (reconcile_request_id)
  WHERE reconcile_request_id IS NOT NULL;
CREATE INDEX idx_sync_error_citizen ON sync_error_queue (requested_by_citizen_id, created_at DESC)
  WHERE requested_by_citizen_id IS NOT NULL;

CALL common.transfer_schema_ownership('land_parcel');
