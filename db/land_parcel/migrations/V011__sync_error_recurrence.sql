-- =============================================================================
-- Sàn giao dịch đất đai thành phố Cần Thơ — PostgreSQL 16 + PostGIS 3.4
-- db/land_parcel/migrations/V011__sync_error_recurrence.sql
--
-- Task T2.C7 (gom "Cần sửa hợp đồng" của T2.10d). ĐỀ XUẤT của tài liệu, không phải bản chốt.
--
-- 1. Lệch tái phát sau khi bản ghi lỗi đã đóng (docs/03 mục 10.5 "Lệch tái phát", docs/04 QT-I10).
--    uq_sync_error_target (V009) không phân biệt trạng thái: một khoá đối tượng chỉ có MỘT dòng trong
--    cả vòng đời, nên khi dòng đã resolved hoặc ignored thì mọi lần lệch sau của cùng đối tượng va
--    vào dòng đã đóng, mệnh đề ON CONFLICT ... DO UPDATE ... WHERE status IN ('open','investigating')
--    của integration-gateway bỏ qua lặng lẽ: lệch mới không vào hàng đợi, thửa không bị khoá (trái
--    CLAUDE.md ràng buộc 3). Sửa: uq_sync_error_target thành chỉ mục duy nhất MỘT PHẦN trên dòng mở
--    (open, investigating). Cùng một đối tượng có nhiều nhất một dòng mở, và có thể có nhiều dòng đã
--    đóng (lịch sử quyết định). Lệch tái phát mở dòng mới, trừ trường hợp ngoại lệ do integration-gateway
--    xét (quyết định đóng gần nhất là confirm_platform hoặc ignored và cặp platform_value,
--    external_value không đổi: không mở dòng mới; CẦN CHỐT CC-186). idx_sync_error_target_closed
--    phục vụ câu tra quyết định đóng gần nhất đó.
--    PHÁ TƯƠNG THÍCH với hai câu INSERT của integration-gateway:
--      a. bộ đồng bộ (internal/store/syncjob.go): ON CONFLICT phải kèm vị từ chỉ mục
--         "WHERE status IN ('open', 'investigating')" sau danh sách sáu biểu thức, nếu không
--         PostgreSQL báo "there is no unique or exclusion constraint matching the ON CONFLICT
--         specification".
--      b. yêu cầu đối chiếu của công dân (internal/store/reconcile.go): đích xung đột đổi thành
--         "ON CONFLICT (reconcile_request_id) WHERE reconcile_request_id IS NOT NULL DO NOTHING"
--         (uq_sync_error_reconcile_request, V009), vì dòng của request_id đó có thể đã đóng.
-- 2. Nội dung công dân khai trong yêu cầu đối chiếu (docs/03 mục 10.5, docs/04 QT-P5). Ghi vào
--    platform_value dạng
--      {"source": "citizen_reconcile_request", "certificate_no": ..., "map_sheet_no"?, "parcel_no"?,
--       "admin_unit_code"?, "note"?}
--    (khoá tuỳ chọn vắng mặt khi công dân không khai, không ghi chuỗi rỗng); external_value rỗng vì
--    RPC không gọi iLIS. chk_seq_reconcile_value áp hình dạng này cho dòng có reconcile_request_id và
--    cấm khoá source = citizen_reconcile_request ở dòng do đồng bộ phát hiện. NOT VALID để không chặn
--    nạp trên CSDL đã có dòng trước T2.C7; vẫn áp cho mọi dòng chèn hoặc sửa từ nay. Khớp hiện thực
--    T2.10d (CẦN CHỐT T2.10d-RECONCILE-VALUE gỡ được).
-- Quyền không đổi (svc_integration_gateway S I U, svc_land_parcel S). Chính sách hàng không đổi.
-- Phụ thuộc: land_parcel V009, V010.
-- =============================================================================

SET search_path TO land_parcel, common, public;

-- 1. Lệch tái phát -------------------------------------------------------------
DROP INDEX uq_sync_error_target;
-- Nhiều nhất một dòng MỞ cho mỗi đối tượng; dòng đã đóng giữ làm lịch sử quyết định.
CREATE UNIQUE INDEX uq_sync_error_target ON sync_error_queue (
  endpoint_code,
  error_code,
  COALESCE(parcel_id, '00000000-0000-0000-0000-000000000000'::uuid),
  COALESCE(payment_transaction_id, '00000000-0000-0000-0000-000000000000'::uuid),
  COALESCE(ilis_parcel_id, ''),
  COALESCE(reconcile_request_id, '00000000-0000-0000-0000-000000000000'::uuid))
  WHERE status IN ('open', 'investigating');

-- Tra quyết định đóng gần nhất của cùng đối tượng (ngoại lệ lệch tái phát, QT-I10).
CREATE INDEX idx_sync_error_target_closed ON sync_error_queue (
  endpoint_code,
  error_code,
  COALESCE(parcel_id, '00000000-0000-0000-0000-000000000000'::uuid),
  COALESCE(payment_transaction_id, '00000000-0000-0000-0000-000000000000'::uuid),
  COALESCE(ilis_parcel_id, ''),
  resolved_at DESC)
  WHERE status IN ('resolved', 'ignored');

-- 2. Nội dung công dân khai ----------------------------------------------------------
ALTER TABLE sync_error_queue
  ADD CONSTRAINT chk_seq_reconcile_value CHECK (
    CASE WHEN reconcile_request_id IS NULL THEN
      platform_value IS NULL
      OR jsonb_typeof(platform_value) <> 'object'
      OR platform_value->>'source' IS DISTINCT FROM 'citizen_reconcile_request'
    ELSE
      -- COALESCE: biểu thức NULL (thiếu khoá, platform_value rỗng) phải là vi phạm, không phải "qua".
      COALESCE(
        external_value IS NULL
        AND jsonb_typeof(platform_value) = 'object'
        AND platform_value->>'source' = 'citizen_reconcile_request'
        AND jsonb_typeof(platform_value->'certificate_no') = 'string'
        AND btrim(platform_value->>'certificate_no') <> ''
        AND (platform_value - ARRAY['source', 'certificate_no', 'map_sheet_no', 'parcel_no',
                                    'admin_unit_code', 'note']) = '{}'::jsonb,
        false)
    END) NOT VALID;

COMMENT ON COLUMN sync_error_queue.platform_value IS
  'Giá trị theo sàn. Với dòng có reconcile_request_id: nội dung công dân khai, khoá source = citizen_reconcile_request (chk_seq_reconcile_value, T2.C7).';
COMMENT ON COLUMN sync_error_queue.external_value IS
  'Giá trị theo hệ thống ngoài. Rỗng với dòng có reconcile_request_id (RPC không gọi iLIS, T2.C7).';

CALL common.transfer_schema_ownership('land_parcel');
