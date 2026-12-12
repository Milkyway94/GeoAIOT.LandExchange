-- =============================================================================
-- Sàn giao dịch đất đai thành phố Cần Thơ — PostgreSQL 16 + PostGIS 3.4
-- db/land_parcel/migrations/V001__init.sql
--
-- Schema land_parcel, phần 1, sở hữu: land-parcel-service.
-- Danh mục hành chính theo phiên bản, ánh xạ đơn vị cũ sang mới, loại đất.
--
-- Cùng schema này còn chứa sáu bảng của integration-gateway (đầu nối, phiên đồng
-- bộ, hàng đợi lỗi đồng bộ, cửa sổ gỡ lỗi, nhật ký gọi kết nối kèm phân vùng).
-- integration-gateway không có schema riêng trong 8 schema của bản Technical
-- Design mục 3.1; đặt ở đây vì phần lớn lỗi đồng bộ là lỗi iLIS trên thửa đất.
-- Tài khoản của integration-gateway chỉ được quyền trên sáu bảng đó.
-- CẦN CHỐT: T0.3-INTEGRATION-SCHEMA — giữ ở land_parcel hay thêm schema
-- integration riêng. Người trả lời: chủ đầu tư.
--
-- Phần 2 (V002__parcel.sql) chứa các bảng trỏ tới shared.land_parcel, nên nạp
-- sau db/shared. Phụ thuộc: common.
-- Quy ước chung (search_path, cột tham chiếu thay khoá ngoại): db/README.md.
-- =============================================================================

CREATE SCHEMA IF NOT EXISTS land_parcel;
SET search_path TO land_parcel, common, public;

-- -----------------------------------------------------------------------------
-- Enum chỉ schema này dùng
-- -----------------------------------------------------------------------------

-- Đơn vị hành chính: cấp huyện đã bỏ từ 01/7/2025 theo Nghị quyết 1668/NQ-UBTVQH15,
-- nên chỉ còn ba cấp giá trị: thành phố, phường, xã.
CREATE TYPE admin_unit_level AS ENUM ('city', 'ward', 'commune');
CREATE TYPE admin_unit_status AS ENUM ('active', 'merged', 'dissolved');
CREATE TYPE certificate_status AS ENUM ('issued', 'processing', 'not_issued', 'revoked', 'replaced');

CREATE TYPE restriction_type AS ENUM (
  'seizure', 'mortgage', 'planning_recovery', 'court_order', 'other');
CREATE TYPE restriction_status AS ENUM (
  'active', 'expiring', 'expired', 'released', 'pending_review');
CREATE TYPE restriction_source AS ENUM (
  'ilis_sync', 'enforcement_agency', 'planning_db', 'court_manual', 'bank_manual', 'officer_manual');
CREATE TYPE restriction_impact AS ENUM ('block_all', 'partial_limit', 'informational');

CREATE TYPE integration_status AS ENUM ('healthy', 'degraded', 'down', 'not_connected');
CREATE TYPE sync_job_type AS ENUM (
  'ilis_full', 'ilis_delta', 'treasury_reconcile', 'planning_layer',
  'tax_obligation', 'notary_contract', 'population_check');
CREATE TYPE sync_job_status AS ENUM ('queued', 'running', 'succeeded', 'failed', 'partial');
CREATE TYPE sync_error_status AS ENUM ('open', 'investigating', 'resolved', 'ignored');

-- Nhật ký từng lần gọi kết nối. Mặc định không lưu nội dung thông điệp.
CREATE TYPE integration_call_direction AS ENUM ('outbound', 'inbound');
CREATE TYPE integration_payload_capture AS ENUM ('none', 'verbose_window');

-- -----------------------------------------------------------------------------
-- Bảng, chỉ mục, trigger
-- -----------------------------------------------------------------------------

-- 3.1 Đơn vị hành chính, lưu theo phiên bản.
-- Từ 01/7/2025 Cần Thơ còn 103 đơn vị cấp xã: 31 phường và 72 xã.
-- Bản ghi của đơn vị đã hết hiệu lực được giữ lại để tra địa chỉ cũ ghi trên
-- Giấy chứng nhận cấp trước 01/7/2025.
CREATE TABLE admin_unit (
  code                  text PRIMARY KEY,
  name                  text NOT NULL,
  short_code            text,
  level                 admin_unit_level NOT NULL,
  parent_code           text REFERENCES admin_unit(code),
  status                admin_unit_status NOT NULL DEFAULT 'active',
  valid_from            date NOT NULL,
  valid_to              date,
  previous_code         text REFERENCES admin_unit(code),
  legal_basis           text,
  legacy_province_code  text,
  centroid              geometry(Point, 4326),
  boundary              geometry(MultiPolygon, 4326),
  created_at            timestamptz NOT NULL DEFAULT now(),
  updated_at            timestamptz NOT NULL DEFAULT now(),
  version               integer NOT NULL DEFAULT 1,
  CONSTRAINT chk_admin_unit_validity CHECK (valid_to IS NULL OR valid_to > valid_from),
  CONSTRAINT chk_admin_unit_short_code CHECK (short_code IS NULL OR short_code ~ '^[A-Z]{2}$')
);
COMMENT ON TABLE  admin_unit IS 'Đơn vị hành chính lưu theo phiên bản. Cấp huyện đã bỏ từ 01/7/2025.';
COMMENT ON COLUMN admin_unit.short_code IS 'Mã viết tắt 2 chữ cái dùng trong mã hồ sơ, ví dụ NK, TA.';
COMMENT ON COLUMN admin_unit.previous_code IS 'Đơn vị tiền nhiệm khi quan hệ một đối một; nhiều đối nhiều dùng admin_unit_mapping.';
COMMENT ON COLUMN admin_unit.legacy_province_code IS 'Địa bàn trước sắp xếp: Cần Thơ cũ, Hậu Giang cũ, Sóc Trăng cũ.';

CREATE UNIQUE INDEX uq_admin_unit_short_code_active
  ON admin_unit (short_code) WHERE status = 'active' AND short_code IS NOT NULL;
CREATE INDEX idx_admin_unit_status_level ON admin_unit (status, level);
CREATE INDEX idx_admin_unit_previous ON admin_unit (previous_code);
CREATE INDEX idx_admin_unit_boundary ON admin_unit USING GIST (boundary);
CREATE TRIGGER trg_set_updated_at BEFORE UPDATE ON admin_unit
  FOR EACH ROW EXECUTE FUNCTION set_updated_at();

-- Danh mục hành chính có phiên bản (CLAUDE.md ràng buộc 2; docs/03 mục 2.4 và 3.1):
-- không sửa trực tiếp, không xoá. Đổi tên, mã, cấp, đơn vị cha, ranh giới... là tạo
-- bản ghi mới (previous_code, admin_unit_mapping) và đóng hiệu lực bản ghi cũ.
-- Cột duy nhất được UPDATE là cột vòng đời của việc đóng hiệu lực:
--   valid_to  chỉ đặt một lần, từ NULL sang một ngày (không mở lại, không dời);
--   status    chỉ đi từ active sang merged hoặc dissolved (không quay lại);
-- cộng updated_at, version do quy ước chung (docs/03 mục 2.3, 2.5).
-- CẦN CHỐT: T0.8-ADMIN-UNIT-GEOMETRY — chỉnh centroid, boundary hoặc short_code
-- không kèm thay đổi pháp lý có phải tạo phiên bản mới không. Mặc định ở đây: có
-- (chặn UPDATE). Người trả lời: Văn phòng Đăng ký đất đai.
CREATE OR REPLACE FUNCTION guard_admin_unit_version() RETURNS trigger
LANGUAGE plpgsql
SET search_path = land_parcel, common, public  -- ST_OrderingEquals nằm ở public
AS $$
BEGIN
  IF TG_OP IN ('DELETE', 'TRUNCATE') THEN
    RAISE EXCEPTION
      'admin_unit co phien ban: khong duoc xoa (%), dong hieu luc bang valid_to va status', TG_OP
      USING ERRCODE = 'restrict_violation';
  END IF;
  IF NEW.code IS DISTINCT FROM OLD.code
     OR NEW.name IS DISTINCT FROM OLD.name
     OR NEW.short_code IS DISTINCT FROM OLD.short_code
     OR NEW.level IS DISTINCT FROM OLD.level
     OR NEW.parent_code IS DISTINCT FROM OLD.parent_code
     OR NEW.valid_from IS DISTINCT FROM OLD.valid_from
     OR NEW.previous_code IS DISTINCT FROM OLD.previous_code
     OR NEW.legal_basis IS DISTINCT FROM OLD.legal_basis
     OR NEW.legacy_province_code IS DISTINCT FROM OLD.legacy_province_code
     OR NOT ST_OrderingEquals(NEW.centroid, OLD.centroid)
     OR (NEW.centroid IS NULL) <> (OLD.centroid IS NULL)
     OR NOT ST_OrderingEquals(NEW.boundary, OLD.boundary)
     OR (NEW.boundary IS NULL) <> (OLD.boundary IS NULL)
     OR NEW.created_at IS DISTINCT FROM OLD.created_at THEN
    RAISE EXCEPTION
      'admin_unit % co phien ban: khong sua truc tiep ma, ten, cap, don vi cha, ranh gioi; tao ban ghi moi', OLD.code
      USING ERRCODE = 'restrict_violation';
  END IF;
  IF NEW.valid_to IS DISTINCT FROM OLD.valid_to AND OLD.valid_to IS NOT NULL THEN
    RAISE EXCEPTION
      'admin_unit % da dong hieu luc ngay %: khong mo lai, khong doi ngay', OLD.code, OLD.valid_to
      USING ERRCODE = 'restrict_violation';
  END IF;
  IF NEW.status IS DISTINCT FROM OLD.status
     AND NOT (OLD.status = 'active' AND NEW.status IN ('merged', 'dissolved')) THEN
    RAISE EXCEPTION
      'admin_unit %: trang thai chi di tu active sang merged hoac dissolved (dang %, yeu cau %)',
      OLD.code, OLD.status, NEW.status
      USING ERRCODE = 'restrict_violation';
  END IF;
  RETURN NEW;
END;
$$;
CREATE TRIGGER trg_admin_unit_versioned
  BEFORE UPDATE OR DELETE ON admin_unit
  FOR EACH ROW EXECUTE FUNCTION guard_admin_unit_version();
CREATE TRIGGER trg_admin_unit_no_truncate
  BEFORE TRUNCATE ON admin_unit
  FOR EACH STATEMENT EXECUTE FUNCTION guard_admin_unit_version();

-- 3.2 Ánh xạ đơn vị hành chính cũ sang đơn vị hiện hành.
-- Một đơn vị cũ có thể tách vào nhiều đơn vị mới: khi đó is_ambiguous = true và
-- cán bộ địa chính phải chọn đơn vị đúng cho từng thửa đất.
CREATE TABLE admin_unit_mapping (
  id                uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  old_unit_code     text NOT NULL REFERENCES admin_unit(code),
  new_unit_code     text NOT NULL REFERENCES admin_unit(code),
  is_ambiguous      boolean NOT NULL DEFAULT false,
  resolution_hint   text,
  effective_date    date NOT NULL,
  legal_basis       text,
  created_at        timestamptz NOT NULL DEFAULT now(),
  updated_at        timestamptz NOT NULL DEFAULT now(),
  version           integer NOT NULL DEFAULT 1,
  CONSTRAINT uq_admin_unit_mapping UNIQUE (old_unit_code, new_unit_code),
  CONSTRAINT chk_admin_unit_mapping_distinct CHECK (old_unit_code <> new_unit_code)
);
COMMENT ON TABLE admin_unit_mapping IS 'Bản đồ chuyển đổi địa chỉ sau sắp xếp đơn vị hành chính.';

CREATE INDEX idx_aum_old ON admin_unit_mapping (old_unit_code);
CREATE INDEX idx_aum_new ON admin_unit_mapping (new_unit_code);
CREATE TRIGGER trg_set_updated_at BEFORE UPDATE ON admin_unit_mapping
  FOR EACH ROW EXECUTE FUNCTION set_updated_at();

-- 3.3 Loại đất theo Luật Đất đai 2024
CREATE TABLE land_type (
  code               text PRIMARY KEY,
  name               text NOT NULL,
  group_code         text NOT NULL,
  default_term_type  land_use_term_type NOT NULL,
  is_tradable        boolean NOT NULL DEFAULT true,
  sort_order         integer NOT NULL DEFAULT 0,
  is_active          boolean NOT NULL DEFAULT true,
  created_at         timestamptz NOT NULL DEFAULT now(),
  updated_at         timestamptz NOT NULL DEFAULT now(),
  version            integer NOT NULL DEFAULT 1,
  CONSTRAINT chk_land_type_group CHECK (group_code IN
    ('residential', 'agricultural', 'commercial', 'production', 'public', 'other'))
);
COMMENT ON TABLE land_type IS 'Danh mục loại đất, ví dụ ODT đất ở tại đô thị.';
CREATE TRIGGER trg_set_updated_at BEFORE UPDATE ON land_type
  FOR EACH ROW EXECUTE FUNCTION set_updated_at();

-- 10.3 Đầu nối hệ thống ngoài: 8 đầu nối, trong đó Toà án nhân dân và
-- Cơ sở dữ liệu quốc gia về doanh nghiệp chưa kết nối.
CREATE TABLE integration_endpoint (
  code                  text PRIMARY KEY,
  name                  text NOT NULL,
  owner_agency          text NOT NULL,
  purpose               text NOT NULL,
  status                integration_status NOT NULL DEFAULT 'not_connected',
  base_url              text,
  auth_method           text,
  sync_mode             text NOT NULL DEFAULT 'manual_entry',
  sync_schedule_cron    text,
  avg_latency_ms        integer,
  latency_warning_ms    integer NOT NULL DEFAULT 1000,
  last_sync_at          timestamptz,
  last_success_at       timestamptz,
  pending_error_count   integer NOT NULL DEFAULT 0,
  call_count_24h        integer NOT NULL DEFAULT 0,
  success_rate_24h      numeric(5,2),
  circuit_state         text NOT NULL DEFAULT 'closed',
  risk_note             text,
  is_active             boolean NOT NULL DEFAULT true,
  created_at            timestamptz NOT NULL DEFAULT now(),
  updated_at            timestamptz NOT NULL DEFAULT now(),
  version               integer NOT NULL DEFAULT 1,
  CONSTRAINT chk_endpoint_sync_mode CHECK (sync_mode IN ('realtime', 'scheduled', 'manual_entry')),
  CONSTRAINT chk_endpoint_circuit CHECK (circuit_state IN ('closed', 'open', 'half_open')),
  CONSTRAINT chk_endpoint_auth CHECK (auth_method IS NULL OR auth_method IN
    ('mtls', 'oauth2_client_credentials', 'api_key_signed', 'manual_entry'))
);
CREATE TRIGGER trg_set_updated_at BEFORE UPDATE ON integration_endpoint
  FOR EACH ROW EXECUTE FUNCTION set_updated_at();

-- 10.4 Phiên đồng bộ
CREATE TABLE sync_job (
  id                uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  endpoint_code     text NOT NULL REFERENCES integration_endpoint(code),
  job_type          sync_job_type NOT NULL,
  trigger_kind      text NOT NULL DEFAULT 'schedule',
  triggered_by      uuid,  -- tham chiếu identity.officer(id), đồng bộ qua sự kiện, không khoá ngoại
  status            sync_job_status NOT NULL DEFAULT 'queued',
  started_at        timestamptz,
  finished_at       timestamptz,
  records_read      integer NOT NULL DEFAULT 0,
  records_matched   integer NOT NULL DEFAULT 0,
  records_updated   integer NOT NULL DEFAULT 0,
  records_error     integer NOT NULL DEFAULT 0,
  cursor_from       text,
  cursor_to         text,
  error_summary     text,
  created_at        timestamptz NOT NULL DEFAULT now(),
  updated_at        timestamptz NOT NULL DEFAULT now(),
  version           integer NOT NULL DEFAULT 1,
  CONSTRAINT chk_sync_trigger_kind CHECK (trigger_kind IN ('schedule', 'manual', 'event')),
  CONSTRAINT chk_sync_manual_actor CHECK (trigger_kind <> 'manual' OR triggered_by IS NOT NULL)
);
CREATE INDEX idx_sync_job_endpoint ON sync_job (endpoint_code, created_at DESC);
CREATE TRIGGER trg_set_updated_at BEFORE UPDATE ON sync_job
  FOR EACH ROW EXECUTE FUNCTION set_updated_at();

-- 10.5 Hàng đợi lỗi đồng bộ. Hệ thống không tự ghi đè dữ liệu gốc: cán bộ địa
-- chính quyết định cách xử lý, và thửa đất bị tạm khoá giao dịch trong lúc chờ.
CREATE TABLE sync_error_queue (
  id                        uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  endpoint_code             text NOT NULL REFERENCES integration_endpoint(code),
  sync_job_id               uuid REFERENCES sync_job(id),
  error_code                sync_error_code NOT NULL,
  error_message             text NOT NULL,
  parcel_id                 uuid,  -- tham chiếu shared.land_parcel(id), đồng bộ qua sự kiện, không khoá ngoại
  case_id                   uuid,  -- tham chiếu shared.transaction_case(id), đồng bộ qua sự kiện, không khoá ngoại
  payment_transaction_id    uuid,  -- tham chiếu transaction.payment_transaction(id), đồng bộ qua sự kiện, không khoá ngoại
  platform_value            jsonb,
  external_value            jsonb,
  occurrence_count          integer NOT NULL DEFAULT 1,
  first_seen_at             timestamptz NOT NULL DEFAULT now(),
  last_seen_at              timestamptz NOT NULL DEFAULT now(),
  status                    sync_error_status NOT NULL DEFAULT 'open',
  resolution_action         text,
  resolved_by               uuid,  -- tham chiếu identity.officer(id), đồng bộ qua sự kiện, không khoá ngoại
  resolved_at               timestamptz,
  resolution_note           text,
  locked_parcel             boolean NOT NULL DEFAULT false,
  created_at                timestamptz NOT NULL DEFAULT now(),
  updated_at                timestamptz NOT NULL DEFAULT now(),
  version                   integer NOT NULL DEFAULT 1,
  CONSTRAINT chk_seq_resolution CHECK (
    status NOT IN ('resolved', 'ignored') OR resolution_note IS NOT NULL),
  CONSTRAINT chk_seq_action CHECK (resolution_action IS NULL OR resolution_action IN
    ('confirm_external', 'confirm_platform', 'select_admin_unit', 'manual_assign', 'no_action'))
);
-- Gom các lần lặp cùng loại lỗi trên cùng đối tượng thành một bản ghi
CREATE UNIQUE INDEX uq_sync_error_target ON sync_error_queue (
  endpoint_code,
  error_code,
  COALESCE(parcel_id, '00000000-0000-0000-0000-000000000000'::uuid),
  COALESCE(payment_transaction_id, '00000000-0000-0000-0000-000000000000'::uuid));
CREATE INDEX idx_sync_error_open ON sync_error_queue (status, endpoint_code, error_code)
  WHERE status = 'open';
CREATE TRIGGER trg_set_updated_at BEFORE UPDATE ON sync_error_queue
  FOR EACH ROW EXECUTE FUNCTION set_updated_at();

-- 10.24 Cửa sổ bật ghi tạm nội dung thông điệp để gỡ lỗi (QT-IL2, QT-IL3).
-- Tối đa 60 phút, luôn có expires_at, tự tắt khi hết hạn. Không có cách bật vô
-- thời hạn. Người phê duyệt phải khác người thực hiện.
CREATE TABLE integration_verbose_window (
  id                      uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  endpoint_code           text NOT NULL REFERENCES integration_endpoint(code),
  enabled_by_officer_id   uuid NOT NULL,  -- tham chiếu identity.officer(id), đồng bộ qua sự kiện, không khoá ngoại
  approved_by_officer_id  uuid NOT NULL,  -- tham chiếu identity.officer(id), đồng bộ qua sự kiện, không khoá ngoại
  reason                  text NOT NULL,
  duration_minutes        smallint NOT NULL,
  started_at              timestamptz NOT NULL DEFAULT now(),
  expires_at              timestamptz NOT NULL,
  disabled_at             timestamptz,
  disabled_by_officer_id  uuid,  -- tham chiếu identity.officer(id), đồng bộ qua sự kiện, không khoá ngoại
  payload_retention_days  smallint NOT NULL DEFAULT 7,
  created_at              timestamptz NOT NULL DEFAULT now(),
  updated_at              timestamptz NOT NULL DEFAULT now(),
  version                 integer NOT NULL DEFAULT 1,
  CONSTRAINT chk_ivw_duration CHECK (duration_minutes BETWEEN 1 AND 60),
  CONSTRAINT chk_ivw_reason CHECK (btrim(reason) <> ''),
  CONSTRAINT chk_ivw_two_person CHECK (approved_by_officer_id <> enabled_by_officer_id),
  CONSTRAINT chk_ivw_expiry CHECK (expires_at > started_at),
  CONSTRAINT chk_ivw_retention CHECK (payload_retention_days = 7)
);
CREATE UNIQUE INDEX uq_ivw_open ON integration_verbose_window (endpoint_code)
  WHERE disabled_at IS NULL;
CREATE TRIGGER trg_set_updated_at BEFORE UPDATE ON integration_verbose_window
  FOR EACH ROW EXECUTE FUNCTION set_updated_at();

-- 10.25 Nhật ký từng lần gọi kết nối tới hệ thống ngoài (chương 04 mục 3.18).
-- Phân vùng theo tháng như audit_log vì đây là bảng tăng nhanh thứ hai.
-- **Tuyệt đối không lưu dữ liệu cá nhân nguyên bản** (chương 09 mục 9.11): bảng
-- chỉ lưu siêu dữ liệu lời gọi, và đường dẫn lưu ở dạng đã che trước khi ghi,
-- không ghi rồi che khi hiển thị. Nội dung thông điệp không bao giờ nằm trong
-- bảng này: khi đang bật cửa sổ gỡ lỗi thì nội dung lưu ở vùng riêng và bảng chỉ
-- giữ khoá tham chiếu payload_ref cùng thời điểm tự xoá.
CREATE TABLE integration_call_log (
  id                    uuid NOT NULL DEFAULT gen_random_uuid(),
  occurred_at           timestamptz NOT NULL DEFAULT now(),
  endpoint_code         text NOT NULL,
  operation             text NOT NULL,
  direction             integration_call_direction NOT NULL DEFAULT 'outbound',
  http_method           text,
  request_path_masked   text NOT NULL,
  http_status           integer,
  result_code           text NOT NULL,
  error_class           text,
  latency_ms            integer NOT NULL,
  retry_count           smallint NOT NULL DEFAULT 0,
  record_count          integer,
  trace_id              text NOT NULL,
  request_id            text,
  correlated_sync_job_id  uuid,
  masking_applied       boolean NOT NULL DEFAULT true,
  payload_capture       integration_payload_capture NOT NULL DEFAULT 'none',
  verbose_window_id     uuid,
  payload_ref           text,
  payload_expires_at    timestamptz,
  PRIMARY KEY (id, occurred_at),
  CONSTRAINT chk_icl_masked CHECK (masking_applied = true),
  CONSTRAINT chk_icl_latency CHECK (latency_ms >= 0),
  CONSTRAINT chk_icl_error_class CHECK (error_class IS NULL OR error_class IN
    ('timeout', 'unavailable', 'auth', 'rate_limit', 'data_conflict', 'bad_request', 'other')),
  -- Mặc định không có nội dung thông điệp; có payload_ref thì phải thuộc một cửa
  -- sổ gỡ lỗi và phải có thời điểm tự xoá (QT-IL1, QT-IL4).
  CONSTRAINT chk_icl_payload CHECK (
    (payload_capture = 'none' AND payload_ref IS NULL AND verbose_window_id IS NULL
     AND payload_expires_at IS NULL)
    OR (payload_capture = 'verbose_window' AND payload_ref IS NOT NULL
        AND verbose_window_id IS NOT NULL AND payload_expires_at IS NOT NULL))
) PARTITION BY RANGE (occurred_at);
COMMENT ON TABLE integration_call_log IS
  'Sieu du lieu loi goi ket noi. Khong chua du lieu ca nhan nguyen ban.';
COMMENT ON COLUMN integration_call_log.request_path_masked IS
  'Duong dan da che truoc khi ghi: so dinh danh, so Giay chung nhan, so dien thoai.';
COMMENT ON COLUMN integration_call_log.payload_ref IS
  'Khoa tro toi vung luu rieng cua cua so go loi. Noi dung khong nam trong bang nay.';

CREATE TABLE integration_call_log_2026m12 PARTITION OF integration_call_log
  FOR VALUES FROM ('2026-12-01 00:00:00+07') TO ('2027-01-01 00:00:00+07');
CREATE TABLE integration_call_log_2027m01 PARTITION OF integration_call_log
  FOR VALUES FROM ('2027-01-01 00:00:00+07') TO ('2027-02-01 00:00:00+07');
CREATE TABLE integration_call_log_2027m02 PARTITION OF integration_call_log
  FOR VALUES FROM ('2027-02-01 00:00:00+07') TO ('2027-03-01 00:00:00+07');

CREATE INDEX idx_icl_occurred ON integration_call_log (occurred_at DESC);
CREATE INDEX idx_icl_endpoint ON integration_call_log (endpoint_code, occurred_at DESC);
CREATE INDEX idx_icl_result ON integration_call_log (endpoint_code, result_code, occurred_at DESC);
CREATE INDEX idx_icl_trace ON integration_call_log (trace_id);
CREATE INDEX idx_icl_payload_expiry ON integration_call_log (payload_expires_at)
  WHERE payload_ref IS NOT NULL;

-- Hộp thư ra (transactional outbox) của land-parcel-service. Service ghi vào đây trong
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

-- Hộp thư ra (transactional outbox) của integration-gateway. Đặt ở schema land_parcel
-- cùng sáu bảng tích hợp (CẦN CHỐT: T0.3-INTEGRATION-SCHEMA), tên riêng vì hai service
-- không dùng chung một hộp thư ra. Service ghi vào đây trong
-- cùng giao dịch cơ sở dữ liệu với hành động nghiệp vụ; một job của chính service đọc
-- và phát lên Kafka (sự kiện nghiệp vụ, kể cả sự kiện audit.entry_recorded mang bản ghi
-- kiểm toán cho blockchain-service, docs/13 mục 13.2). Cột khớp vỏ chung
-- contracts/events/common/envelope.v1.schema.json: id = event_id; actor_kind,
-- actor_id, actor_label = actor. aggregate_id là text (EV-06): uuid ghi ở dạng chuẩn
-- 36 ký tự, bản ghi gốc khoá text (integration_endpoint.code, system_setting.key) ghi
-- nguyên khoá. Không có cột, cờ hay trạng thái nào bỏ qua việc phát.
CREATE TABLE integration_outbox_event (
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
  CONSTRAINT chk_ioutbox_event_version CHECK (event_version >= 1),
  CONSTRAINT chk_ioutbox_traceparent CHECK (traceparent IS NULL OR traceparent ~ '^[0-9a-f]{2}-[0-9a-f]{32}-[0-9a-f]{16}-[0-9a-f]{2}(-.*)?$'),
  CONSTRAINT chk_ioutbox_aggregate_id CHECK (btrim(aggregate_id) <> ''),
  CONSTRAINT chk_ioutbox_actor_kind CHECK (actor_kind IN ('officer', 'citizen', 'system', 'unknown')),
  CONSTRAINT chk_ioutbox_actor_id CHECK (actor_kind IN ('officer', 'citizen') OR actor_id IS NULL)
);
CREATE INDEX idx_ioutbox_unpublished ON integration_outbox_event (created_at) WHERE published_at IS NULL;
CREATE INDEX idx_ioutbox_aggregate ON integration_outbox_event (aggregate_type, aggregate_id);

-- -----------------------------------------------------------------------------
-- Dữ liệu khởi tạo bắt buộc (chỉ gồm giá trị đã chốt trong tài liệu nghiệp vụ)
-- -----------------------------------------------------------------------------

-- 12.1 Đơn vị hành chính cấp thành phố (phiên bản sau 01/7/2025)
INSERT INTO admin_unit (code, name, level, status, valid_from, legal_basis) VALUES
  ('92', 'Thành phố Cần Thơ', 'city', 'active', '2025-07-01', 'Nghị quyết 1668/NQ-UBTVQH15');

-- 12.2 Loại đất
INSERT INTO land_type (code, name, group_code, default_term_type, sort_order) VALUES
  ('ODT', 'Đất ở tại đô thị',            'residential',  'indefinite', 1),
  ('ONT', 'Đất ở tại nông thôn',         'residential',  'indefinite', 2),
  ('TMD', 'Đất thương mại, dịch vụ',     'commercial',   'fixed_term', 3),
  ('SKC', 'Đất sản xuất, kinh doanh',    'production',   'fixed_term', 4),
  ('CLN', 'Đất trồng cây lâu năm',       'agricultural', 'fixed_term', 5),
  ('LUA', 'Đất trồng lúa',               'agricultural', 'fixed_term', 6),
  ('NNP', 'Đất nông nghiệp khác',        'agricultural', 'fixed_term', 7);
-- Danh mục thành phần hồ sơ đầy đủ của tặng cho, thừa kế, thế chấp, cho thuê là dữ
-- liệu nạp theo danh mục thủ tục hành chính đã công bố của tỉnh, không viết ở đây.
-- Xem [CẦN CHỐT] tại docs/01-nghiep-vu.md mục 1.
-- partial_area_sketch là bắt buộc trên thực tế khi hồ sơ là hồ sơ một phần (BR-083);
-- is_required để false vì cột này áp theo hình thức, chưa áp theo điều kiện.

-- 12.8 Tám đầu nối hệ thống ngoài
INSERT INTO integration_endpoint (code, name, owner_agency, purpose, status, sync_mode,
                                  sync_schedule_cron, auth_method, risk_note) VALUES
  ('ilis', 'VNPT iLIS', 'Văn phòng Đăng ký đất đai TP Cần Thơ',
   'Hệ thống đăng ký đất đai, nguồn dữ liệu gốc về hồ sơ địa chính',
   'not_connected', 'scheduled', '0 2 * * *', 'mtls',
   'Sàn không ghi đè iLIS. Khi lệch dữ liệu thì tạm khoá giao dịch thửa đất.'),
  ('vneid', 'VNeID và Cơ sở dữ liệu quốc gia về dân cư', 'Bộ Công an',
   'Định danh và xác thực công dân, tổ chức ở mức 2',
   'not_connected', 'realtime', NULL, 'oauth2_client_credentials',
   'Sàn chỉ nhận kết quả xác thực, không lưu ảnh giấy tờ hay dữ liệu sinh trắc.'),
  ('payment_gateway', 'Cổng thanh toán Dịch vụ công quốc gia', 'Văn phòng Chính phủ',
   'Thanh toán trực tuyến nghĩa vụ tài chính và tiền đặt cọc',
   'not_connected', 'realtime', NULL, 'api_key_signed',
   'Webhook có thể đến trùng hoặc đến muộn; nguồn sự thật cuối cùng là đối soát Kho bạc.'),
  ('treasury', 'Kho bạc Nhà nước', 'Kho bạc Nhà nước TP Cần Thơ',
   'Đối soát thu ngân sách và tài khoản tạm giữ tiền đặt cọc',
   'not_connected', 'scheduled', '0 6,18 * * *', 'mtls',
   'Sàn không có quyền rút tiền. Giải ngân và hoàn trả đều do Kho bạc thực hiện.'),
  ('tax', 'Chi cục Thuế', 'Chi cục Thuế khu vực',
   'Xác định nghĩa vụ tài chính: thuế thu nhập cá nhân và lệ phí trước bạ',
   'not_connected', 'scheduled', NULL, 'mtls',
   'Sàn không tự tính lại số tiền do cơ quan thuế xác định.'),
  ('notary', 'Tổ chức công chứng', 'Sở Tư pháp',
   'Liên thông hợp đồng công chứng',
   'not_connected', 'scheduled', NULL, 'api_key_signed', NULL),
  ('court', 'Toà án nhân dân', 'Toà án nhân dân TP Cần Thơ',
   'Văn bản ngăn chặn, quyết định áp dụng biện pháp khẩn cấp tạm thời, bản án',
   'not_connected', 'manual_entry', NULL, 'manual_entry',
   'Chưa liên thông, đang nhập tay. Rủi ro lớn nhất: quyết định có thể đến sau khi hồ sơ đã sang bước công chứng.'),
  ('business_registry', 'Cơ sở dữ liệu quốc gia về doanh nghiệp', 'Bộ Tài chính',
   'Xác thực tổ chức tham gia giao dịch',
   'not_connected', 'manual_entry', NULL, 'manual_entry',
   'Chưa kết nối. Hiện phải kiểm tra thủ công giấy đăng ký kinh doanh.');
