-- =============================================================================
-- Sàn giao dịch đất đai thành phố Cần Thơ — PostgreSQL 16 + PostGIS 3.4
-- db/land_parcel/migrations/V005__integration_sync.sql
--
-- Bảng của integration-gateway (đặt ở schema land_parcel, CẦN CHỐT:
-- T0.3-INTEGRATION-SCHEMA). Task T1.C5, từ báo cáo T1.7:
--
-- 1. sync_error_queue.ilis_parcel_id: mã thửa phía iLIS. Lỗi đồng bộ của thửa CHƯA có bản
--    sao trên sàn (parcel_id rỗng) trước đây gộp chung một bản ghi theo uq_sync_error_target
--    (mọi parcel_id rỗng COALESCE về cùng một giá trị), nên lệch của hai thửa khác nhau bị
--    đếm thành một. Chỉ mục duy nhất thêm ilis_parcel_id. integration-gateway ghi cột này cho
--    mọi lỗi của đầu nối ilis khi biết mã thửa phía iLIS, kể cả khi đã có parcel_id, để khoá
--    gộp ổn định. Mệnh đề ON CONFLICT của service phải liệt kê đúng năm biểu thức dưới.
-- 2. integration_webhook_receipt: biên nhận webhook vào (docs/04 mục 4.1 QT-W2, QT-W4;
--    docs/09 mục 9.11). UNIQUE (endpoint_code, webhook_ref) để lần đến trùng bị bỏ qua về
--    mặt nghiệp vụ; nội dung lưu jsonb ĐÃ CHE trước khi ghi (masking_applied = true), không
--    lưu dữ liệu cá nhân nguyên bản, cùng nguyên tắc với integration_call_log. Chỉ lưu
--    webhook đã xác minh (QT-W1: xác minh sai trả 401, ghi audit_log, không lưu nội dung).
--    CẦN CHỐT: T1.C5-INTEGRATION-PAYLOAD-STORE (docs/12 CC-124) — thời hạn giữ nội dung
--    payload_masked; cùng mục với vùng lưu riêng của integration_verbose_window.
--
-- Phụ thuộc: land_parcel V001, V003.
-- =============================================================================

SET search_path TO land_parcel, common, public;

-- 1. sync_error_queue ----------------------------------------------------------
ALTER TABLE sync_error_queue
  ADD COLUMN ilis_parcel_id text,
  ADD CONSTRAINT chk_seq_ilis_parcel_id CHECK (ilis_parcel_id IS NULL OR btrim(ilis_parcel_id) <> '');
COMMENT ON COLUMN sync_error_queue.ilis_parcel_id IS
  'Mã thửa phía iLIS (đầu nối ilis). Phân biệt lỗi của các thửa chưa có bản sao trên sàn.';

DROP INDEX uq_sync_error_target;
-- Gom các lần lặp cùng loại lỗi trên cùng đối tượng thành một bản ghi; thửa chưa có trên sàn
-- phân biệt bằng ilis_parcel_id.
CREATE UNIQUE INDEX uq_sync_error_target ON sync_error_queue (
  endpoint_code,
  error_code,
  COALESCE(parcel_id, '00000000-0000-0000-0000-000000000000'::uuid),
  COALESCE(payment_transaction_id, '00000000-0000-0000-0000-000000000000'::uuid),
  COALESCE(ilis_parcel_id, ''));

-- 2. integration_webhook_receipt --------------------------------------------------
CREATE TABLE integration_webhook_receipt (
  id                uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  endpoint_code     text NOT NULL REFERENCES integration_endpoint(code),
  webhook_ref       text NOT NULL,
  received_at       timestamptz NOT NULL DEFAULT now(),
  payload_masked    jsonb NOT NULL,
  masking_applied   boolean NOT NULL DEFAULT true,
  request_id        text,
  processed_at      timestamptz,
  process_error     text,
  created_at        timestamptz NOT NULL DEFAULT now(),
  updated_at        timestamptz NOT NULL DEFAULT now(),
  version           integer NOT NULL DEFAULT 1,
  CONSTRAINT chk_iwr_ref CHECK (btrim(webhook_ref) <> ''),
  CONSTRAINT chk_iwr_masking CHECK (masking_applied = true)
);
CREATE UNIQUE INDEX uq_webhook_receipt_ref ON integration_webhook_receipt (endpoint_code, webhook_ref);
CREATE INDEX idx_webhook_receipt_pending ON integration_webhook_receipt (received_at)
  WHERE processed_at IS NULL;
CREATE TRIGGER trg_set_updated_at BEFORE UPDATE ON integration_webhook_receipt
  FOR EACH ROW EXECUTE FUNCTION set_updated_at();
COMMENT ON TABLE integration_webhook_receipt IS
  'Biên nhận webhook vào đã xác minh (QT-W2, QT-W4). Nội dung đã che trước khi ghi.';
COMMENT ON COLUMN integration_webhook_receipt.webhook_ref IS
  'Tham chiếu duy nhất do hệ thống gửi cấp (mã giao dịch, mã thông báo). iLIS chưa có tài liệu: CẦN CHỐT CC-08.';

GRANT SELECT, INSERT, UPDATE ON integration_webhook_receipt TO svc_integration_gateway;

CALL common.transfer_schema_ownership('land_parcel');
