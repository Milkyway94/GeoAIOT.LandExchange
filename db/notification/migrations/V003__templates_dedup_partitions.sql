-- =============================================================================
-- Sàn giao dịch đất đai thành phố Cần Thơ — PostgreSQL 16 + PostGIS 3.4
-- db/notification/migrations/V003__templates_dedup_partitions.sql
--
-- Task T2.C2, từ báo cáo T2.4. Mục 2 sửa lỗi; mục 1, 3, 4 là ĐỀ XUẤT của tài liệu, không phải
-- bản chốt.
--
-- 1. Mẫu thông báo theo phiên bản do notification-service sở hữu (CẦN CHỐT T2.4-TEMPLATE-STORE,
--    CC-152): notification_template, notification_template_version. Lý do: /admin/templates/** định
--    tuyến tới notification-service (docs/04 mục 1.9) nhưng bảng mẫu ở schema document, svc_notification
--    không đọc được (ADR-001 hệ quả 1); và document_template_version chỉ có một cột body, thiếu tiêu
--    đề và bản ngắn cho SMS, Zalo. Quy tắc giữ như biểu mẫu (AC-006, AC-007, QT-TP2, QT-TP6): người
--    soạn không tự phát hành; mỗi mẫu tối đa một bản nháp mở; phiên bản đã phát hành không sửa nội
--    dung (trigger trg_ntv_content_frozen, chặt hơn document_template_version).
--    Ghi nhật ký phát hành vào content_publication_log: enum content_kind chưa có giá trị cho mẫu
--    thông báo; thêm giá trị là việc của CC-152 (không tự đặt).
-- 2. Sửa lỗi khử trùng: uq_notification_dedup là (dedup_key, created_at) vì khoá duy nhất của bảng
--    phân vùng phải chứa khoá phân vùng; hai lần nhận cùng sự kiện ở hai thời điểm khác nhau có
--    created_at khác nhau nên KHÔNG bị chặn. Bảng notification_dedup_key không phân vùng, khoá chính
--    là dedup_key; service ghi vào đây cùng giao dịch với dòng notification (INSERT ... ON CONFLICT
--    DO NOTHING, không có dòng thì bỏ qua). Không cấp DELETE: dọn khoá cũ đi theo chính sách lưu
--    trữ của notification (retention_due_item target_type notification), làm sau.
-- 3. notification.template_version_no: phiên bản mẫu đã dựng nội dung, để tái lập thông báo đã gửi
--    (ContentTemplateVersion, docs/04 mục 3.19). Rỗng với dòng tạo trước T2.C2.
-- 4. Phân vùng DEFAULT và hàm bọc ensure_notification_partitions (common V005).
-- Phụ thuộc: common V005, notification V002.
-- =============================================================================

SET search_path TO notification, common, public;

-- 1. Mẫu thông báo ---------------------------------------------------------------
-- 10.27 Mẫu thông báo. Đầu mục; nội dung ở notification_template_version.
CREATE TABLE notification_template (
  code                  text PRIMARY KEY,
  name                  text NOT NULL,
  topic                 text NOT NULL,
  channels              notification_channel[] NOT NULL DEFAULT '{in_app}',
  description           text,
  status                publishable_content_status NOT NULL DEFAULT 'draft',
  published_version_no  integer,
  published_at          timestamptz,
  created_at            timestamptz NOT NULL DEFAULT now(),
  updated_at            timestamptz NOT NULL DEFAULT now(),
  version               integer NOT NULL DEFAULT 1,
  CONSTRAINT chk_nt_code CHECK (code ~ '^[a-z][a-z0-9_]*$'),
  CONSTRAINT chk_nt_topic CHECK (topic IN ('case_state', 'supplement', 'financial', 'area_news')),
  CONSTRAINT chk_nt_channels CHECK (cardinality(channels) > 0),
  CONSTRAINT chk_nt_published CHECK (
    status <> 'published' OR (published_version_no IS NOT NULL AND published_at IS NOT NULL))
);
COMMENT ON TABLE notification_template IS
  'Mẫu thông báo do notification-service sở hữu (T2.C2, đề xuất; CC-152). Biểu mẫu hành chính vẫn ở document.document_template.';
CREATE TRIGGER trg_set_updated_at BEFORE UPDATE ON notification_template
  FOR EACH ROW EXECUTE FUNCTION set_updated_at();

-- 10.28 Phiên bản mẫu thông báo. title, body dùng cho in_app, email; short_body cho sms, zalo.
CREATE TABLE notification_template_version (
  id                      uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  template_code           text NOT NULL REFERENCES notification_template(code),
  version_no              integer NOT NULL,
  title                   text NOT NULL,
  body                    text NOT NULL,
  short_body              text,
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
  CONSTRAINT uq_ntv_version UNIQUE (template_code, version_no),
  CONSTRAINT chk_ntv_version_no CHECK (version_no >= 1),
  CONSTRAINT chk_ntv_title CHECK (btrim(title) <> ''),
  CONSTRAINT chk_ntv_body CHECK (btrim(body) <> ''),
  CONSTRAINT chk_ntv_short_body CHECK (short_body IS NULL OR btrim(short_body) <> ''),
  CONSTRAINT chk_ntv_no_self_publish CHECK (
    published_by_officer_id IS NULL
    OR published_by_officer_id <> drafted_by_officer_id),
  CONSTRAINT chk_ntv_published CHECK (
    status <> 'published'
    OR (published_by_officer_id IS NOT NULL AND published_at IS NOT NULL)),
  CONSTRAINT chk_ntv_withdrawn CHECK (
    status <> 'withdrawn'
    OR (withdrawn_by_officer_id IS NOT NULL AND withdrawn_at IS NOT NULL
        AND withdraw_reason IS NOT NULL AND btrim(withdraw_reason) <> ''))
);
CREATE UNIQUE INDEX uq_ntv_open_draft
  ON notification_template_version (template_code) WHERE status = 'draft';
CREATE TRIGGER trg_set_updated_at BEFORE UPDATE ON notification_template_version
  FOR EACH ROW EXECUTE FUNCTION set_updated_at();

-- Phiên bản đã rời trạng thái nháp: nội dung không đổi được (AC-007).
CREATE OR REPLACE FUNCTION guard_notification_template_version() RETURNS trigger
LANGUAGE plpgsql AS $$
BEGIN
  IF OLD.status <> 'draft'
     AND (NEW.title IS DISTINCT FROM OLD.title
          OR NEW.body IS DISTINCT FROM OLD.body
          OR NEW.short_body IS DISTINCT FROM OLD.short_body
          OR NEW.placeholders IS DISTINCT FROM OLD.placeholders
          OR NEW.version_no IS DISTINCT FROM OLD.version_no
          OR NEW.template_code IS DISTINCT FROM OLD.template_code) THEN
    RAISE EXCEPTION 'Phiên bản mẫu %@v% đã phát hành hoặc thu hồi: không sửa nội dung, tạo bản nháp mới',
      OLD.template_code, OLD.version_no USING ERRCODE = 'check_violation';
  END IF;
  IF OLD.status = 'withdrawn' AND NEW.status <> 'withdrawn' THEN
    RAISE EXCEPTION 'Phiên bản mẫu %@v% đã thu hồi: không phát hành lại', OLD.template_code, OLD.version_no
      USING ERRCODE = 'check_violation';
  END IF;
  RETURN NEW;
END;
$$;
CREATE TRIGGER trg_ntv_content_frozen BEFORE UPDATE ON notification_template_version
  FOR EACH ROW EXECUTE FUNCTION guard_notification_template_version();

-- 2. Khoá khử trùng không phân vùng ---------------------------------------------
-- 10.29 Khoá khử trùng thông báo.
CREATE TABLE notification_dedup_key (
  dedup_key                 text PRIMARY KEY,
  notification_id           uuid NOT NULL,
  notification_created_at   timestamptz NOT NULL,
  created_at                timestamptz NOT NULL DEFAULT now(),
  CONSTRAINT chk_ndk_key CHECK (btrim(dedup_key) <> '')
);
COMMENT ON TABLE notification_dedup_key IS
  'Khoá khử trùng của notification, không phân vùng: một dedup_key sinh tối đa một thông báo dù sự kiện giao lại lúc nào (T2.C2).';
COMMENT ON COLUMN notification_dedup_key.notification_id IS
  'notification.id; cùng notification_created_at là khoá chính của dòng notification (bảng phân vùng, không khoá ngoại).';
CREATE INDEX idx_ndk_created ON notification_dedup_key (created_at);

-- 3. Phiên bản mẫu đã dựng --------------------------------------------------------
ALTER TABLE notification ADD COLUMN IF NOT EXISTS template_version_no integer;
ALTER TABLE notification ADD CONSTRAINT chk_notif_template_version CHECK (
  template_version_no IS NULL OR template_version_no >= 1);
COMMENT ON COLUMN notification.template_version_no IS
  'Phiên bản mẫu (notification_template_version.version_no) đã dựng title, body; rỗng với dòng trước T2.C2.';

-- 4. Phân vùng DEFAULT và hàm bọc --------------------------------------------------
CREATE TABLE notification_default PARTITION OF notification DEFAULT;
COMMENT ON TABLE notification_default IS
  'Phân vùng DEFAULT: nhận dòng ngoài mọi phân vùng tháng. Phải rỗng khi vận hành bình thường (docs/10).';

CREATE OR REPLACE FUNCTION ensure_notification_partitions(p_months_ahead integer DEFAULT 3)
RETURNS integer
LANGUAGE sql
SECURITY DEFINER
SET search_path = pg_catalog
AS $$
  SELECT common.ensure_monthly_partitions('notification.notification'::regclass, p_months_ahead)
$$;
COMMENT ON FUNCTION ensure_notification_partitions(integer) IS
  'notification-service gọi định kỳ: tạo phân vùng tháng hiện tại và p_months_ahead tháng kế (T2.C2).';
REVOKE ALL ON FUNCTION ensure_notification_partitions(integer) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION ensure_notification_partitions(integer) TO svc_notification;

-- Quyền ---------------------------------------------------------------------------
GRANT SELECT, INSERT, UPDATE ON notification_template, notification_template_version TO svc_notification;
GRANT SELECT, INSERT ON notification_dedup_key TO svc_notification;

CALL common.transfer_schema_ownership('notification');
