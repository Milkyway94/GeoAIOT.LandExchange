-- =============================================================================
-- Sàn giao dịch đất đai thành phố Cần Thơ — PostgreSQL 16 + PostGIS 3.4
-- db/document/migrations/V001__init.sql
--
-- Schema document, sở hữu: document-service.
-- Giấy tờ của hồ sơ, loại giấy tờ, biểu mẫu theo phiên bản, thời hạn lưu trữ.
-- Phụ thuộc: common.
-- Quy ước chung (search_path, cột tham chiếu thay khoá ngoại): db/README.md.
-- =============================================================================

CREATE SCHEMA IF NOT EXISTS document;
SET search_path TO document, common, public;

-- -----------------------------------------------------------------------------
-- Enum chỉ schema này dùng
-- -----------------------------------------------------------------------------

CREATE TYPE document_review_status AS ENUM ('pending', 'accepted', 'rejected', 'resubmit_required');

-- Thời hạn lưu trữ. Hệ thống không bao giờ tự tiêu huỷ: đến hạn thì chờ xác nhận.
CREATE TYPE retention_start_event AS ENUM (
  'case_completed', 'decision_issued', 'fiscal_year_end', 'record_created');
CREATE TYPE retention_expiry_action AS ENUM ('archive', 'review', 'destroy');
CREATE TYPE retention_due_status AS ENUM ('due', 'confirmed', 'destroyed', 'on_hold');

-- Biểu mẫu, mẫu thông báo và tin tức. Soạn và phát hành là hai hành vi khác nhau.
CREATE TYPE document_template_kind AS ENUM ('administrative_form', 'notification_template');

-- -----------------------------------------------------------------------------
-- Bảng, chỉ mục, trigger
-- -----------------------------------------------------------------------------

-- 3.9 Loại giấy tờ. Giấy tờ nhân thân không nằm ở đây vì lấy từ VNeID,
-- công dân không phải nộp. Văn bản uỷ quyền công chứng là giấy tờ duy nhất
-- sàn yêu cầu nộp ngoài hồ sơ nghiệp vụ.
CREATE TABLE document_type (
  code                        text PRIMARY KEY,
  name                        text NOT NULL,
  applies_to_case_types       case_type[] NOT NULL DEFAULT '{}',
  is_required                 boolean NOT NULL DEFAULT true,
  requires_digital_signature  boolean NOT NULL DEFAULT false,
  requires_notarization       boolean NOT NULL DEFAULT false,
  max_file_size_mb            integer NOT NULL DEFAULT 10,
  allowed_mime_types          text[] NOT NULL DEFAULT '{application/pdf,image/jpeg,image/png}',
  ocr_enabled                 boolean NOT NULL DEFAULT false,
  legal_basis                 text,
  sort_order                  integer NOT NULL DEFAULT 0,
  is_active                   boolean NOT NULL DEFAULT true,
  created_at                  timestamptz NOT NULL DEFAULT now(),
  updated_at                  timestamptz NOT NULL DEFAULT now(),
  version                     integer NOT NULL DEFAULT 1,
  CONSTRAINT chk_doc_type_size CHECK (max_file_size_mb BETWEEN 1 AND 100)
);
CREATE TRIGGER trg_set_updated_at BEFORE UPDATE ON document_type
  FOR EACH ROW EXECUTE FUNCTION set_updated_at();

-- 6.4 Giấy tờ kèm theo hồ sơ. version_no là phiên bản tài liệu nghiệp vụ (v1, v2),
-- khác với cột version dùng cho khoá lạc quan.
CREATE TABLE case_document (
  id                        uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  case_id                   uuid NOT NULL,  -- tham chiếu shared.transaction_case(id), đồng bộ qua sự kiện, không khoá ngoại
  document_type_code        text NOT NULL REFERENCES document_type(code),
  version_no                integer NOT NULL DEFAULT 1,
  supersedes_id             uuid REFERENCES case_document(id),
  file_name                 text NOT NULL,
  storage_key               text NOT NULL,
  mime_type                 text NOT NULL,
  size_bytes                bigint NOT NULL,
  sha256                    bytea NOT NULL,
  signature_status          document_signature_status NOT NULL DEFAULT 'not_applicable',
  signature_info            jsonb NOT NULL DEFAULT '{}'::jsonb,
  ocr_confidence            numeric(5,2),
  ocr_extracted             jsonb,
  review_status             document_review_status NOT NULL DEFAULT 'pending',
  review_note               text,
  reviewed_by               uuid,  -- tham chiếu identity.officer(id), đồng bộ qua sự kiện, không khoá ngoại
  reviewed_at               timestamptz,
  supplement_request_id     uuid,  -- tham chiếu transaction.supplement_request(id), đồng bộ qua sự kiện, không khoá ngoại
  uploaded_by_citizen_id    uuid,  -- tham chiếu identity.citizen(id), đồng bộ qua sự kiện, không khoá ngoại
  uploaded_by_officer_id    uuid,  -- tham chiếu identity.officer(id), đồng bộ qua sự kiện, không khoá ngoại
  uploaded_at               timestamptz NOT NULL DEFAULT now(),
  created_at                timestamptz NOT NULL DEFAULT now(),
  updated_at                timestamptz NOT NULL DEFAULT now(),
  version                   integer NOT NULL DEFAULT 1,
  CONSTRAINT uq_case_document_version UNIQUE (case_id, document_type_code, version_no),
  CONSTRAINT chk_doc_size CHECK (size_bytes > 0),
  CONSTRAINT chk_doc_ocr CHECK (ocr_confidence IS NULL OR (ocr_confidence >= 0 AND ocr_confidence <= 100))
);
COMMENT ON COLUMN case_document.storage_key IS 'Khoá đối tượng trên MinIO; không trả về client, client dùng presigned URL.';
CREATE INDEX idx_case_doc_latest ON case_document (case_id, document_type_code, version_no DESC);
CREATE TRIGGER trg_set_updated_at BEFORE UPDATE ON case_document
  FOR EACH ROW EXECUTE FUNCTION set_updated_at();

-- 10.14 Danh mục thời hạn lưu trữ theo nhóm tài liệu (chương 04 mục 3.22).
-- Căn cứ pháp lý không được để rỗng. Sửa danh mục chỉ áp cho mục phát sinh sau
-- effective_from; mục đang trong thời hạn giữ nguyên thời hạn đã tính.
CREATE TABLE retention_policy (
  code                text PRIMARY KEY,
  name                text NOT NULL,
  document_group      text NOT NULL,
  retention_months    integer,
  is_permanent        boolean NOT NULL DEFAULT false,
  start_event         retention_start_event NOT NULL DEFAULT 'case_completed',
  action_on_expiry    retention_expiry_action NOT NULL DEFAULT 'review',
  legal_basis         text NOT NULL,
  effective_from      date NOT NULL DEFAULT CURRENT_DATE,
  effective_to        date,
  updated_by          uuid,  -- tham chiếu identity.officer(id), đồng bộ qua sự kiện, không khoá ngoại
  created_at          timestamptz NOT NULL DEFAULT now(),
  updated_at          timestamptz NOT NULL DEFAULT now(),
  version             integer NOT NULL DEFAULT 1,
  CONSTRAINT chk_rp_legal_basis CHECK (btrim(legal_basis) <> ''),
  CONSTRAINT chk_rp_months CHECK (
    (is_permanent = true AND retention_months IS NULL)
    OR (is_permanent = false AND retention_months IS NOT NULL AND retention_months > 0)),
  -- Tài liệu lưu vĩnh viễn không bao giờ chuyển sang hành động tiêu huỷ.
  CONSTRAINT chk_rp_permanent_action CHECK (
    is_permanent = false OR action_on_expiry = 'archive'),
  CONSTRAINT chk_rp_validity CHECK (effective_to IS NULL OR effective_to > effective_from)
);
CREATE TRIGGER trg_set_updated_at BEFORE UPDATE ON retention_policy
  FOR EACH ROW EXECUTE FUNCTION set_updated_at();

-- 10.15 Danh sách tài liệu đã đến hạn lưu trữ. Hệ thống không bao giờ tự tiêu
-- huỷ: đến hạn thì đưa vào bảng này và chờ xác nhận của lãnh đạo đơn vị
-- (retention.destroy.confirm). Không có tác vụ định kỳ nào xoá dữ liệu nghiệp vụ.
-- Tiêu huỷ không áp cho audit_log và case_state_history (AC-072).
CREATE TABLE retention_due_item (
  id                      uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  policy_code             text NOT NULL REFERENCES retention_policy(code),
  target_type             text NOT NULL,
  target_id               uuid NOT NULL,
  target_label            text NOT NULL,
  admin_unit_code         text,  -- tham chiếu land_parcel.admin_unit(code), đồng bộ qua sự kiện, không khoá ngoại
  registry_branch_id      uuid,  -- tham chiếu identity.registry_branch(id), đồng bộ qua sự kiện, không khoá ngoại
  retention_started_at    date NOT NULL,
  retention_expired_at    date NOT NULL,
  status                  retention_due_status NOT NULL DEFAULT 'due',
  legal_hold              boolean NOT NULL DEFAULT false,
  legal_hold_reason       text,
  legal_hold_set_by       uuid,  -- tham chiếu identity.officer(id), đồng bộ qua sự kiện, không khoá ngoại
  legal_hold_set_at       timestamptz,
  legal_hold_released_by  uuid,  -- tham chiếu identity.officer(id), đồng bộ qua sự kiện, không khoá ngoại
  legal_hold_released_at  timestamptz,
  confirmed_by_officer_id uuid,  -- tham chiếu identity.officer(id), đồng bộ qua sự kiện, không khoá ngoại
  confirmed_at            timestamptz,
  decision_document_no    text,
  destruction_reason      text,
  destroyed_at            timestamptz,
  anchor_id               uuid,
  created_at              timestamptz NOT NULL DEFAULT now(),
  updated_at              timestamptz NOT NULL DEFAULT now(),
  version                 integer NOT NULL DEFAULT 1,
  CONSTRAINT chk_rdi_target_type CHECK (target_type IN
    ('case_document', 'listing_media', 'complaint_document', 'export_file',
     'integration_payload', 'notification')),
  CONSTRAINT chk_rdi_expiry CHECK (retention_expired_at >= retention_started_at),
  -- Xác nhận tiêu huỷ bắt buộc có số văn bản quyết định và lý do (QT-RT2).
  CONSTRAINT chk_rdi_confirm CHECK (
    status NOT IN ('confirmed', 'destroyed')
    OR (confirmed_by_officer_id IS NOT NULL AND confirmed_at IS NOT NULL
        AND decision_document_no IS NOT NULL AND btrim(decision_document_no) <> ''
        AND destruction_reason IS NOT NULL AND btrim(destruction_reason) <> '')),
  CONSTRAINT chk_rdi_destroyed CHECK (status <> 'destroyed' OR destroyed_at IS NOT NULL),
  -- Cờ giữ lại vì lý do pháp lý có mức ưu tiên cao hơn mọi chính sách thời hạn.
  CONSTRAINT chk_rdi_legal_hold CHECK (
    legal_hold = false
    OR (status = 'on_hold' AND legal_hold_reason IS NOT NULL
        AND btrim(legal_hold_reason) <> '' AND legal_hold_set_by IS NOT NULL))
);
COMMENT ON COLUMN retention_due_item.anchor_id IS
  'Lo ghi moc cua quyet dinh tieu huy (QT-RT4), tren lop primary cua pha hien tai. Khong dat khoa ngoai de khong chan ghi khi anchor chua xong. Day du cac lop xem anchor_record_link.';
CREATE UNIQUE INDEX uq_rdi_target ON retention_due_item (target_type, target_id, policy_code);
CREATE INDEX idx_rdi_pending ON retention_due_item (retention_expired_at, admin_unit_code)
  WHERE status = 'due';
CREATE TRIGGER trg_set_updated_at BEFORE UPDATE ON retention_due_item
  FOR EACH ROW EXECUTE FUNCTION set_updated_at();

-- 10.16 Biểu mẫu và mẫu thông báo (chương 04 mục 3.19). Bản ghi này là đầu mục;
-- nội dung nằm ở document_template_version. Danh sách biến thay thế được phép là
-- cố định trong mã nguồn, không lưu ở đây (chương 09 mục 9.11).
CREATE TABLE document_template (
  code                  text PRIMARY KEY,
  name                  text NOT NULL,
  kind                  document_template_kind NOT NULL,
  description           text,
  status                publishable_content_status NOT NULL DEFAULT 'draft',
  published_version_no  integer,
  published_at          timestamptz,
  created_at            timestamptz NOT NULL DEFAULT now(),
  updated_at            timestamptz NOT NULL DEFAULT now(),
  version               integer NOT NULL DEFAULT 1,
  CONSTRAINT chk_dt_published CHECK (
    status <> 'published' OR (published_version_no IS NOT NULL AND published_at IS NOT NULL))
);
CREATE TRIGGER trg_set_updated_at BEFORE UPDATE ON document_template
  FOR EACH ROW EXECUTE FUNCTION set_updated_at();

-- 10.17 Phiên bản biểu mẫu. Người soạn không tự phát hành được: hai cột người
-- soạn và người phát hành tách rời, và ràng buộc chk_dtv_no_self_publish chặn
-- hai cột bằng nhau kể cả khi tài khoản có cả hai quyền (AC-006, QT-TP2).
-- Phiên bản đã phát hành không sửa trực tiếp: tạo bản nháp phiên bản mới (AC-007).
CREATE TABLE document_template_version (
  id                      uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  template_code           text NOT NULL REFERENCES document_template(code),
  version_no              integer NOT NULL,
  body                    text NOT NULL,
  placeholders            text[] NOT NULL DEFAULT '{}',
  sample_data             jsonb NOT NULL DEFAULT '{}'::jsonb,
  status                  publishable_content_status NOT NULL DEFAULT 'draft',
  change_note             text,
  drafted_by_officer_id   uuid NOT NULL,  -- tham chiếu identity.officer(id), đồng bộ qua sự kiện, không khoá ngoại
  drafted_at              timestamptz NOT NULL DEFAULT now(),
  published_by_officer_id uuid,  -- tham chiếu identity.officer(id), đồng bộ qua sự kiện, không khoá ngoại
  published_at            timestamptz,
  effective_from          timestamptz,
  withdrawn_by_officer_id uuid,  -- tham chiếu identity.officer(id), đồng bộ qua sự kiện, không khoá ngoại
  withdrawn_at            timestamptz,
  withdraw_reason         text,
  created_at              timestamptz NOT NULL DEFAULT now(),
  updated_at              timestamptz NOT NULL DEFAULT now(),
  version                 integer NOT NULL DEFAULT 1,
  CONSTRAINT uq_dtv_version UNIQUE (template_code, version_no),
  CONSTRAINT chk_dtv_no_self_publish CHECK (
    published_by_officer_id IS NULL
    OR published_by_officer_id <> drafted_by_officer_id),
  CONSTRAINT chk_dtv_published CHECK (
    status <> 'published'
    OR (published_by_officer_id IS NOT NULL AND published_at IS NOT NULL)),
  CONSTRAINT chk_dtv_withdrawn CHECK (
    status <> 'withdrawn'
    OR (withdrawn_by_officer_id IS NOT NULL AND withdrawn_at IS NOT NULL
        AND withdraw_reason IS NOT NULL AND btrim(withdraw_reason) <> ''))
);
-- Mỗi biểu mẫu có tối đa một bản nháp đang mở (QT-TP6).
CREATE UNIQUE INDEX uq_dtv_open_draft
  ON document_template_version (template_code) WHERE status = 'draft';
CREATE TRIGGER trg_set_updated_at BEFORE UPDATE ON document_template_version
  FOR EACH ROW EXECUTE FUNCTION set_updated_at();

-- Hộp thư ra (transactional outbox) của document-service. Service ghi vào đây trong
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

-- 12.7 Loại giấy tờ. Giấy tờ nhân thân không có trong danh mục này vì lấy từ VNeID.
INSERT INTO document_type (code, name, applies_to_case_types, is_required,
                           requires_digital_signature, requires_notarization, ocr_enabled, sort_order) VALUES
  ('certificate_scan', 'Giấy chứng nhận quyền sử dụng đất (bản scan)',
   '{}', true, false, false, true, 1),
  ('change_registration_form', 'Đơn đề nghị đăng ký biến động',
   '{}', true, true, false, false, 2),
  ('cadastral_extract', 'Trích lục bản đồ địa chính',
   '{}', true, true, false, false, 3),
  ('marital_status_cert', 'Giấy xác nhận tình trạng hôn nhân',
   '{transfer,gift}', true, true, false, true, 4),
  ('delegation_deed', 'Văn bản uỷ quyền đã công chứng',
   '{}', false, true, true, false, 5),
  ('notarized_contract', 'Hợp đồng đã công chứng',
   '{transfer,gift,mortgage,lease}', false, true, true, false, 6),
  ('mortgage_release', 'Văn bản giải chấp',
   '{transfer,gift}', false, true, false, false, 7),
  ('inheritance_document', 'Văn bản phân chia di sản thừa kế',
   '{inheritance}', true, true, true, false, 8),
  ('death_certificate', 'Giấy chứng tử của người để lại di sản',
   '{inheritance}', true, false, false, false, 9),
  ('partial_area_sketch', 'Bản vẽ hoặc trích đo phần diện tích thế chấp, cho thuê',
   '{mortgage,lease}', false, false, false, false, 10);
