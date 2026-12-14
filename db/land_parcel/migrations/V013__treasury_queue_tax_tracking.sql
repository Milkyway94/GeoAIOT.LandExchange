-- =============================================================================
-- Sàn giao dịch đất đai thành phố Cần Thơ — PostgreSQL 16 + PostGIS 3.4
-- db/land_parcel/migrations/V013__treasury_queue_tax_tracking.sql
--
-- Task T3.C1 (hợp đồng dòng tiền và tích hợp sau đợt 3a). ĐỀ XUẤT của tài liệu, không phải bản chốt.
--
-- 1. Hàng đợi e_treasury_ref (docs/01 BR-046, docs/05 mục 5.10) cho dòng đối soát không khớp mã hồ sơ,
--    ghi qua RPC TreasuryService.QueueTreasuryRefMismatch (contracts/proto/.../treasury_service.proto).
--    Bút toán không khớp mã thường KHÔNG có payment_transaction_id, nên hai bút toán khác nhau trùng
--    đích của uq_sync_error_target. Thêm cột khoá treasury_reconciliation_id (transaction.treasury_reconciliation.id,
--    không khoá ngoại vì khác schema) làm biểu thức thứ bảy của uq_sync_error_target, và chỉ mục duy
--    nhất riêng uq_sync_error_treasury_recon cho idempotent theo dòng đối soát (kể cả khi đã đóng).
--    PHÁ TƯƠNG THÍCH với mã đã hợp nhất: services-go/integration-gateway/internal/store/syncjob.go
--    (QueueError) phải thêm
--      COALESCE(treasury_reconciliation_id, '00000000-0000-0000-0000-000000000000'::uuid)
--    vào cuối danh sách biểu thức của ON CONFLICT, nếu không PostgreSQL báo "there is no unique or
--    exclusion constraint matching the ON CONFLICT specification". Ghi ở báo cáo T3.C1.
--    chk_seq_treasury_recon: cột này chỉ có ở dòng e_treasury_ref.
-- 2. tax_declaration_tracking: tờ khai đã nộp sang cơ quan thuế mà chưa có kết quả. integration-gateway
--    ghi khi SubmitTaxDeclaration, tác vụ tax_obligation (sync_job_type có sẵn) thăm dò dòng
--    status = processing và phát tax.notice_received khi có kết quả (docs/05 mục 5.6: gọi bất đồng bộ).
--    Không chứa dữ liệu cá nhân (chỉ mã hồ sơ, mã tờ khai); không chính sách hàng, như sync_job.
--    Khoảng thăm dò và số lần tối đa là cấu hình của integration-gateway: CẦN CHỐT CC-17.
-- 3. integration_call_log.case_code: mã hồ sơ của lần gọi (nếu lời gọi gắn một hồ sơ: tạo yêu cầu thanh
--    toán, tờ khai, hồ sơ công chứng, đề nghị chi), để A-14 lọc theo hồ sơ (gom "Cần sửa hợp đồng" T3.3).
--    Mã hồ sơ không phải dữ liệu cá nhân và không phải nội dung hồ sơ, nên quản trị hệ thống thấy được
--    như các cột siêu dữ liệu khác (ràng buộc 9 không bị chạm). Thêm cột vào bảng cha phân vùng: áp cho
--    mọi phân vùng có và sẽ tạo. Dòng cũ để null.
-- Quyền: svc_integration_gateway S I U bảng mới; svc_land_parcel không có quyền (không phải bảng của
-- land-parcel-service). Cột mới của sync_error_queue thuộc quyền bảng đã cấp.
-- Phụ thuộc: land_parcel V001, V003, V008, V011.
-- =============================================================================

SET search_path TO land_parcel, common, public;

-- 1. Khoá dòng đối soát của hàng đợi e_treasury_ref ---------------------------------
ALTER TABLE sync_error_queue ADD COLUMN treasury_reconciliation_id uuid;  -- tham chiếu transaction.treasury_reconciliation(id), không khoá ngoại
COMMENT ON COLUMN sync_error_queue.treasury_reconciliation_id IS
  'Dòng đối soát Kho bạc của mục e_treasury_ref (BR-046, T3.C1). Chỉ có ở dòng error_code = e_treasury_ref.';
ALTER TABLE sync_error_queue
  ADD CONSTRAINT chk_seq_treasury_recon CHECK (
    treasury_reconciliation_id IS NULL OR error_code = 'e_treasury_ref');

CREATE UNIQUE INDEX uq_sync_error_treasury_recon ON sync_error_queue (treasury_reconciliation_id)
  WHERE treasury_reconciliation_id IS NOT NULL;

DROP INDEX uq_sync_error_target;
CREATE UNIQUE INDEX uq_sync_error_target ON sync_error_queue (
  endpoint_code,
  error_code,
  COALESCE(parcel_id, '00000000-0000-0000-0000-000000000000'::uuid),
  COALESCE(payment_transaction_id, '00000000-0000-0000-0000-000000000000'::uuid),
  COALESCE(ilis_parcel_id, ''),
  COALESCE(reconcile_request_id, '00000000-0000-0000-0000-000000000000'::uuid),
  COALESCE(treasury_reconciliation_id, '00000000-0000-0000-0000-000000000000'::uuid))
  WHERE status IN ('open', 'investigating');

-- 3. Mã hồ sơ trong nhật ký gọi kết nối -----------------------------------------
ALTER TABLE integration_call_log ADD COLUMN case_code text;
ALTER TABLE integration_call_log
  ADD CONSTRAINT chk_icl_case_code CHECK (case_code IS NULL OR case_code ~ '^[A-Z]{2}-[A-Z]{2}-[0-9]{3}-[0-9]{3,4}$');
COMMENT ON COLUMN integration_call_log.case_code IS
  'Mã hồ sơ của lần gọi nếu lời gọi gắn một hồ sơ (T3.C1). Không phải dữ liệu cá nhân.';
CREATE INDEX idx_icl_case_code ON integration_call_log (case_code, occurred_at DESC)
  WHERE case_code IS NOT NULL;

-- 2. Theo dõi tờ khai thuế -------------------------------------------------------
CREATE TABLE tax_declaration_tracking (
  id                    uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  declaration_ref       uuid NOT NULL UNIQUE,
  declaration_id        text,
  case_id               uuid NOT NULL,  -- tham chiếu shared.transaction_case(id), không khoá ngoại
  case_code             text NOT NULL,
  status                text NOT NULL DEFAULT 'processing',
  submitted_at          timestamptz NOT NULL DEFAULT now(),
  last_polled_at        timestamptz,
  next_poll_at          timestamptz NOT NULL DEFAULT now(),
  poll_count            integer NOT NULL DEFAULT 0,
  result_at             timestamptz,
  tax_notice_no         text,
  result_event_id       uuid,  -- integration_outbox_event.id của tax.notice_received đã phát
  created_at            timestamptz NOT NULL DEFAULT now(),
  updated_at            timestamptz NOT NULL DEFAULT now(),
  version               integer NOT NULL DEFAULT 1,
  CONSTRAINT chk_tdt_status CHECK (status IN ('processing', 'determined', 'rejected', 'abandoned')),
  CONSTRAINT chk_tdt_poll_count CHECK (poll_count >= 0),
  CONSTRAINT chk_tdt_result CHECK (
    (status = 'processing' AND result_at IS NULL)
    OR (status = 'determined' AND result_at IS NOT NULL AND tax_notice_no IS NOT NULL)
    OR (status IN ('rejected', 'abandoned') AND result_at IS NOT NULL))
);
COMMENT ON TABLE tax_declaration_tracking IS
  'To khai thue cho ket qua; tac vu tax_obligation tham do va phat tax.notice_received (T3.C1, de xuat). Khong chua du lieu ca nhan.';
COMMENT ON COLUMN tax_declaration_tracking.status IS
  'abandoned: quá số lần thăm dò tối đa (cấu hình, CC-17); ghi nhật ký và cảnh báo, không tự quyết thay cơ quan thuế.';
CREATE INDEX idx_tdt_due ON tax_declaration_tracking (next_poll_at) WHERE status = 'processing';
CREATE INDEX idx_tdt_case ON tax_declaration_tracking (case_id, submitted_at DESC);
CREATE TRIGGER trg_set_updated_at BEFORE UPDATE ON tax_declaration_tracking
  FOR EACH ROW EXECUTE FUNCTION set_updated_at();

GRANT SELECT, INSERT, UPDATE ON tax_declaration_tracking TO svc_integration_gateway;

CALL common.transfer_schema_ownership('land_parcel');
