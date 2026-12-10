-- =============================================================================
-- Sàn giao dịch đất đai thành phố Cần Thơ — PostgreSQL 16 + PostGIS 3.4
-- db/reporting/migrations/V001__init.sql
--
-- Schema reporting, sở hữu: reporting-service.
-- Yêu cầu kết xuất, lịch và kỳ báo cáo định kỳ, ngưỡng gắn cờ lệch dữ liệu.
-- Phụ thuộc: common.
-- Quy ước chung (search_path, cột tham chiếu thay khoá ngoại): db/README.md.
-- =============================================================================

CREATE SCHEMA IF NOT EXISTS reporting;
SET search_path TO reporting, common, public;

-- -----------------------------------------------------------------------------
-- Enum chỉ schema này dùng
-- -----------------------------------------------------------------------------

CREATE TYPE export_request_status AS ENUM (
  'pending_approval', 'approved', 'rejected', 'completed', 'failed');

-- Báo cáo định kỳ: có hạn nộp, có người lập, có người chốt.
CREATE TYPE report_frequency AS ENUM ('monthly', 'quarterly', 'semiannual', 'annual');
CREATE TYPE periodic_report_status AS ENUM (
  'not_started', 'preparing', 'finalized', 'overdue', 'adjusted');

-- Ngưỡng gắn cờ lệch dữ liệu giữa bản sao của sàn và VNPT iLIS.
CREATE TYPE data_quality_value_type AS ENUM ('integer', 'decimal', 'percent');
CREATE TYPE data_quality_severity AS ENUM ('low', 'medium', 'high');

-- -----------------------------------------------------------------------------
-- Bảng, chỉ mục, trigger
-- -----------------------------------------------------------------------------

-- 10.10 Yêu cầu kết xuất dữ liệu. Vượt 500 bản ghi cần lãnh đạo phê duyệt.
CREATE TABLE report_export_request (
  id                        uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  export_code               text NOT NULL UNIQUE,
  requested_by              uuid NOT NULL,  -- tham chiếu identity.officer(id), đồng bộ qua sự kiện, không khoá ngoại
  report_code               text NOT NULL,
  filters                   jsonb NOT NULL DEFAULT '{}'::jsonb,
  format                    text NOT NULL,
  estimated_record_count    integer,
  includes_personal_data    boolean NOT NULL DEFAULT false,
  status                    export_request_status NOT NULL DEFAULT 'pending_approval',
  approved_by               uuid,  -- tham chiếu identity.officer(id), đồng bộ qua sự kiện, không khoá ngoại
  approved_at               timestamptz,
  reject_note               text,
  file_key                  text,
  actual_record_count       integer,
  download_count            smallint NOT NULL DEFAULT 0,
  expires_at                timestamptz,
  completed_at              timestamptz,
  created_at                timestamptz NOT NULL DEFAULT now(),
  updated_at                timestamptz NOT NULL DEFAULT now(),
  version                   integer NOT NULL DEFAULT 1,
  CONSTRAINT chk_export_format CHECK (format IN ('xlsx', 'pdf', 'csv')),
  CONSTRAINT chk_export_approved CHECK (status <> 'approved' OR approved_by IS NOT NULL),
  CONSTRAINT chk_export_report_code CHECK (report_code IN
    ('case_volume', 'case_by_admin_unit', 'case_by_type', 'article55_pass_rate',
     'revenue_by_fee_type', 'escrow_balance', 'audit_trail'))
);
CREATE INDEX idx_export_status ON report_export_request (status, created_at DESC);
CREATE TRIGGER trg_set_updated_at BEFORE UPDATE ON report_export_request
  FOR EACH ROW EXECUTE FUNCTION set_updated_at();

-- 10.21 Cấu hình kỳ báo cáo định kỳ và thời hạn nộp (chương 04 mục 3.25).
-- [CẦN CHỐT] danh sách kỳ phải nộp, biểu mẫu từng kỳ, nơi nhận và thời hạn nộp:
-- Sở Nông nghiệp và Môi trường cùng Văn phòng Đăng ký đất đai thành phố trả lời.
-- Vì vậy bảng này không có dữ liệu khởi tạo ở mục 12.
CREATE TABLE periodic_report_schedule (
  code                  text PRIMARY KEY,
  name                  text NOT NULL,
  frequency             report_frequency NOT NULL,
  due_offset_days       integer NOT NULL,
  reminder_before_days  integer NOT NULL DEFAULT 3,
  recipient_label       text NOT NULL,
  template_code         text,  -- tham chiếu document.document_template(code), đồng bộ qua sự kiện, không khoá ngoại
  scope_kind            text NOT NULL DEFAULT 'city',
  requires_signature    boolean NOT NULL DEFAULT true,
  is_active             boolean NOT NULL DEFAULT true,
  legal_basis           text,
  created_at            timestamptz NOT NULL DEFAULT now(),
  updated_at            timestamptz NOT NULL DEFAULT now(),
  version               integer NOT NULL DEFAULT 1,
  CONSTRAINT chk_prs_offset CHECK (due_offset_days >= 0 AND due_offset_days <= 180),
  CONSTRAINT chk_prs_reminder CHECK (reminder_before_days >= 0),
  CONSTRAINT chk_prs_scope CHECK (scope_kind IN ('city', 'branch', 'admin_unit'))
);
CREATE TRIGGER trg_set_updated_at BEFORE UPDATE ON periodic_report_schedule
  FOR EACH ROW EXECUTE FUNCTION set_updated_at();

-- 10.22 Kỳ báo cáo định kỳ. Người lập không tự chốt kỳ: chk_pr_no_self_finalize
-- chặn hai cột bằng nhau (QT-PP1). Số liệu chốt tại thời điểm finalize và lưu
-- thành bản ghi trong figures, không tính lại mỗi lần đọc (QT-PP4). Kỳ đã chốt
-- không sửa được; sửa nghĩa là lập bản điều chỉnh trỏ về kỳ cũ qua adjusts_report_id.
CREATE TABLE periodic_report (
  id                      uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  schedule_code           text NOT NULL REFERENCES periodic_report_schedule(code),
  period_label            text NOT NULL,
  period_from             date NOT NULL,
  period_to               date NOT NULL,
  due_at                  timestamptz NOT NULL,
  status                  periodic_report_status NOT NULL DEFAULT 'not_started',
  admin_unit_code         text,  -- tham chiếu land_parcel.admin_unit(code), đồng bộ qua sự kiện, không khoá ngoại
  registry_branch_id      uuid,  -- tham chiếu identity.registry_branch(id), đồng bộ qua sự kiện, không khoá ngoại
  figures                 jsonb NOT NULL DEFAULT '{}'::jsonb,
  figures_frozen_at       timestamptz,
  prepared_by_officer_id  uuid,  -- tham chiếu identity.officer(id), đồng bộ qua sự kiện, không khoá ngoại
  prepared_at             timestamptz,
  finalized_by_officer_id uuid,  -- tham chiếu identity.officer(id), đồng bộ qua sự kiện, không khoá ngoại
  finalized_at            timestamptz,
  signature_info          jsonb,
  signed_document_key     text,
  adjusts_report_id       uuid REFERENCES periodic_report(id),
  adjust_reason           text,
  anchor_id               uuid,
  created_at              timestamptz NOT NULL DEFAULT now(),
  updated_at              timestamptz NOT NULL DEFAULT now(),
  version                 integer NOT NULL DEFAULT 1,
  CONSTRAINT chk_pr_period CHECK (period_to >= period_from),
  CONSTRAINT chk_pr_no_self_finalize CHECK (
    finalized_by_officer_id IS NULL
    OR prepared_by_officer_id IS NULL
    OR finalized_by_officer_id <> prepared_by_officer_id),
  -- Chốt kỳ bắt buộc có chữ ký số cá nhân và số liệu đã đóng băng (AC-031, QT-PP2).
  CONSTRAINT chk_pr_finalized CHECK (
    status NOT IN ('finalized', 'adjusted')
    OR (finalized_by_officer_id IS NOT NULL AND finalized_at IS NOT NULL
        AND figures_frozen_at IS NOT NULL AND signature_info IS NOT NULL)),
  CONSTRAINT chk_pr_adjust CHECK (
    adjusts_report_id IS NULL
    OR (adjust_reason IS NOT NULL AND btrim(adjust_reason) <> ''))
);
COMMENT ON COLUMN periodic_report.figures IS
  'So lieu da chot tai thoi diem finalize. Khong tinh lai moi lan doc.';
COMMENT ON COLUMN periodic_report.anchor_id IS
  'Lo ghi moc cua ky bao cao da chot (QT-PP6), tren lop primary cua pha hien tai. Khong dat khoa ngoai. Day du cac lop xem anchor_record_link.';
-- Một kỳ gốc cho mỗi cặp lịch và phạm vi; bản điều chỉnh không tính vào ràng buộc.
CREATE UNIQUE INDEX uq_pr_period ON periodic_report (
  schedule_code,
  period_label,
  COALESCE(registry_branch_id, '00000000-0000-0000-0000-000000000000'::uuid),
  COALESCE(admin_unit_code, '-'))
  WHERE adjusts_report_id IS NULL;
CREATE INDEX idx_pr_due ON periodic_report (due_at)
  WHERE status IN ('not_started', 'preparing', 'overdue');
CREATE TRIGGER trg_set_updated_at BEFORE UPDATE ON periodic_report
  FOR EACH ROW EXECUTE FUNCTION set_updated_at();

-- 10.23 Ngưỡng gắn cờ lệch dữ liệu giữa bản sao của sàn và VNPT iLIS (chương 04
-- mục 3.23). Đổi ngưỡng không đánh giá lại bản ghi lệch đã mở: ngưỡng áp cho lần
-- đối chiếu sau, vì vậy có effective_from (QT-DQ5).
CREATE TABLE data_quality_threshold (
  code              text PRIMARY KEY,
  name              text NOT NULL,
  value_type        data_quality_value_type NOT NULL,
  value             numeric(14,4) NOT NULL,
  min_value         numeric(14,4),
  max_value         numeric(14,4),
  severity          data_quality_severity NOT NULL DEFAULT 'medium',
  flag_error_code   sync_error_code NOT NULL,
  blocks_transaction  boolean NOT NULL DEFAULT true,
  is_active         boolean NOT NULL DEFAULT true,
  basis_note        text,
  effective_from    timestamptz NOT NULL DEFAULT now(),
  updated_by        uuid,  -- tham chiếu identity.officer(id), đồng bộ qua sự kiện, không khoá ngoại
  created_at        timestamptz NOT NULL DEFAULT now(),
  updated_at        timestamptz NOT NULL DEFAULT now(),
  version           integer NOT NULL DEFAULT 1,
  CONSTRAINT chk_dqt_bounds CHECK (
    (min_value IS NULL OR value >= min_value)
    AND (max_value IS NULL OR value <= max_value))
);
CREATE TRIGGER trg_set_updated_at BEFORE UPDATE ON data_quality_threshold
  FOR EACH ROW EXECUTE FUNCTION set_updated_at();

-- Hộp thư ra (transactional outbox) của reporting-service. Service ghi vào đây trong
-- cùng giao dịch cơ sở dữ liệu với hành động nghiệp vụ; một job của chính service đọc
-- và phát lên Kafka (sự kiện nghiệp vụ, kể cả sự kiện audit.entry_recorded mang bản ghi
-- kiểm toán cho blockchain-service, docs/13 mục 13.2). Cột khớp vỏ chung
-- contracts/events/common/envelope.v1.schema.json: id = event_id; actor_kind,
-- actor_id, actor_label = actor. aggregate_id là text (EV-06): uuid ghi ở dạng chuẩn
-- 36 ký tự, bản ghi gốc khoá text (integration_endpoint.code, system_setting.key) ghi
-- nguyên khoá. Không có cột, cờ hay trạng thái nào bỏ qua việc phát.
CREATE TABLE outbox_event (
  id                uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  event_name        text NOT NULL,
  event_version     smallint NOT NULL DEFAULT 1,
  aggregate_type    text NOT NULL,
  aggregate_id      text NOT NULL,
  occurred_at       timestamptz NOT NULL,
  actor_kind        text NOT NULL,
  actor_id          uuid,
  actor_label       text NOT NULL,
  request_id        text,
  traceparent       text,  -- ngữ cảnh truy vết W3C của yêu cầu gốc (docs/10 mục 10.6); rỗng khi do tác vụ nền không có ngữ cảnh
  payload           jsonb NOT NULL,
  published_at      timestamptz,
  publish_attempts  smallint NOT NULL DEFAULT 0,
  last_error        text,
  created_at        timestamptz NOT NULL DEFAULT now(),
  CONSTRAINT chk_outbox_event_version CHECK (event_version >= 1),
  CONSTRAINT chk_outbox_traceparent CHECK (traceparent IS NULL OR traceparent ~ '^[0-9a-f]{2}-[0-9a-f]{32}-[0-9a-f]{16}-[0-9a-f]{2}(-.*)?$'),
  CONSTRAINT chk_outbox_aggregate_id CHECK (btrim(aggregate_id) <> ''),
  CONSTRAINT chk_outbox_actor_kind CHECK (actor_kind IN ('officer', 'citizen', 'system', 'unknown')),
  CONSTRAINT chk_outbox_actor_id CHECK (actor_kind IN ('officer', 'citizen') OR actor_id IS NULL)
);
CREATE INDEX idx_outbox_unpublished ON outbox_event (created_at) WHERE published_at IS NULL;
CREATE INDEX idx_outbox_aggregate ON outbox_event (aggregate_type, aggregate_id);

-- -----------------------------------------------------------------------------
-- Dữ liệu khởi tạo bắt buộc (chỉ gồm giá trị đã chốt trong tài liệu nghiệp vụ)
-- -----------------------------------------------------------------------------

-- 12.12 Ngưỡng gắn cờ lệch dữ liệu.
--       Chỉ nạp ngưỡng đã có căn cứ trong tài liệu: mức lệch diện tích 0,5% đã
--       chốt ở nghĩa của sync_error_code e_area_diff. Các ngưỡng còn lại
--       [CẦN CHỐT] — Văn phòng Đăng ký đất đai thành phố trả lời mức lệch nào
--       đủ để tạm khoá giao dịch thửa đất với từng loại lệch.
INSERT INTO data_quality_threshold
  (code, name, value_type, value, min_value, max_value, severity, flag_error_code,
   blocks_transaction, basis_note) VALUES
  ('area_diff_pct', 'Mức lệch diện tích giữa trích lục bản đồ và Giấy chứng nhận',
   'percent', 0.5, 0.1, 5.0, 'high', 'e_area_diff', true,
   'Theo nghĩa của sync_error_code e_area_diff trong lược đồ chuẩn');
