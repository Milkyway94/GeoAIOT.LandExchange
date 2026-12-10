-- =============================================================================
-- Sàn giao dịch đất đai thành phố Cần Thơ — PostgreSQL 16 + PostGIS 3.4
-- db/notification/migrations/V001__init.sql
--
-- Schema notification, sở hữu: notification-service.
-- Thông báo, tin tức và thông báo chính thức, nhật ký phát hành nội dung.
-- Phụ thuộc: common.
-- Quy ước chung (search_path, cột tham chiếu thay khoá ngoại): db/README.md.
-- =============================================================================

CREATE SCHEMA IF NOT EXISTS notification;
SET search_path TO notification, common, public;

-- -----------------------------------------------------------------------------
-- Enum chỉ schema này dùng
-- -----------------------------------------------------------------------------

CREATE TYPE notification_status AS ENUM ('queued', 'sent', 'delivered', 'failed', 'read');
CREATE TYPE news_category AS ENUM ('policy', 'guide', 'announcement', 'price_notice');
CREATE TYPE content_kind AS ENUM ('news_article', 'document_template');
CREATE TYPE content_publication_action AS ENUM (
  'draft_created', 'draft_updated', 'published', 'withdrawn');

-- -----------------------------------------------------------------------------
-- Bảng, chỉ mục, trigger
-- -----------------------------------------------------------------------------

-- 10.8 Thông báo. Chủ đề supplement luôn được gửi vì có thời hạn phản hồi 15 ngày.
CREATE TABLE notification (
  id                      uuid NOT NULL DEFAULT gen_random_uuid(),
  recipient_kind          text NOT NULL,
  recipient_citizen_id    uuid,  -- tham chiếu identity.citizen(id), đồng bộ qua sự kiện, không khoá ngoại
  recipient_officer_id    uuid,  -- tham chiếu identity.officer(id), đồng bộ qua sự kiện, không khoá ngoại
  template_code           text NOT NULL,
  channel                 notification_channel NOT NULL,
  topic                   text NOT NULL,
  title                   text NOT NULL,
  body                    text NOT NULL,
  case_id                 uuid,  -- tham chiếu shared.transaction_case(id), đồng bộ qua sự kiện, không khoá ngoại
  deep_link               text,
  status                  notification_status NOT NULL DEFAULT 'queued',
  dedup_key               text NOT NULL,
  sent_at                 timestamptz,
  delivered_at            timestamptz,
  read_at                 timestamptz,
  failure_message         text,
  retry_count             smallint NOT NULL DEFAULT 0,
  deleted_at              timestamptz,
  created_at              timestamptz NOT NULL DEFAULT now(),
  updated_at              timestamptz NOT NULL DEFAULT now(),
  version                 integer NOT NULL DEFAULT 1,
  PRIMARY KEY (id, created_at),
  CONSTRAINT chk_notif_recipient_kind CHECK (recipient_kind IN ('citizen', 'officer')),
  CONSTRAINT chk_notif_recipient CHECK (
    (recipient_citizen_id IS NOT NULL) <> (recipient_officer_id IS NOT NULL)),
  CONSTRAINT chk_notif_topic CHECK (topic IN
    ('case_state', 'supplement', 'financial', 'area_news'))
) PARTITION BY RANGE (created_at);

CREATE TABLE notification_2026m12 PARTITION OF notification
  FOR VALUES FROM ('2026-12-01 00:00:00+07') TO ('2027-01-01 00:00:00+07');
CREATE TABLE notification_2027m01 PARTITION OF notification
  FOR VALUES FROM ('2027-01-01 00:00:00+07') TO ('2027-02-01 00:00:00+07');

CREATE UNIQUE INDEX uq_notification_dedup ON notification (dedup_key, created_at);
CREATE INDEX idx_notification_citizen ON notification (recipient_citizen_id, created_at DESC)
  WHERE deleted_at IS NULL;
CREATE TRIGGER trg_set_updated_at BEFORE UPDATE ON notification
  FOR EACH ROW EXECUTE FUNCTION set_updated_at();

-- 10.18 Tin tức và thông báo chính thức (chương 04 mục 3.24). Vùng công khai của
-- bảng này không chứa mã hồ sơ, tên công dân hay số định danh: tin tức là nội
-- dung chính sách và hướng dẫn. Thông báo về một hồ sơ đi qua notification.
CREATE TABLE news_article (
  id                    uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  slug                  text NOT NULL UNIQUE,
  category              news_category NOT NULL,
  status                publishable_content_status NOT NULL DEFAULT 'draft',
  current_version_no    integer,
  published_version_no  integer,
  published_at          timestamptz,
  withdrawn_at          timestamptz,
  is_pinned             boolean NOT NULL DEFAULT false,
  created_at            timestamptz NOT NULL DEFAULT now(),
  updated_at            timestamptz NOT NULL DEFAULT now(),
  version               integer NOT NULL DEFAULT 1,
  CONSTRAINT chk_na_published CHECK (
    status <> 'published' OR (published_version_no IS NOT NULL AND published_at IS NOT NULL)),
  -- Thu hồi tin không xoá bản ghi: giữ nguyên nội dung và lịch sử (QT-NW7).
  CONSTRAINT chk_na_withdrawn CHECK (status <> 'withdrawn' OR withdrawn_at IS NOT NULL)
);
COMMENT ON TABLE news_article IS
  'Tin da phat hanh tren cong co quan nha nuoc la van ban da cong bo: khong xoa.';
CREATE INDEX idx_na_published ON news_article (category, published_at DESC)
  WHERE status = 'published';
CREATE TRIGGER trg_set_updated_at BEFORE UPDATE ON news_article
  FOR EACH ROW EXECUTE FUNCTION set_updated_at();

-- 10.19 Phiên bản tin. Cùng quy tắc tách người soạn và người phát hành như biểu
-- mẫu: chk_nav_no_self_publish chặn người phát hành là chính người soạn bản nháp
-- đó (AC-006). Quản trị hệ thống soạn được nhưng không phát hành được (AC-008),
-- điều này thực thi bằng mã quyền news.publish, không bằng ràng buộc bảng.
CREATE TABLE news_article_version (
  id                      uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  article_id              uuid NOT NULL REFERENCES news_article(id),
  version_no              integer NOT NULL,
  title                   text NOT NULL,
  summary                 text NOT NULL,
  body                    text NOT NULL,
  attachment_keys         text[] NOT NULL DEFAULT '{}',
  status                  publishable_content_status NOT NULL DEFAULT 'draft',
  drafted_by_officer_id   uuid NOT NULL,  -- tham chiếu identity.officer(id), đồng bộ qua sự kiện, không khoá ngoại
  drafted_at              timestamptz NOT NULL DEFAULT now(),
  published_by_officer_id uuid,  -- tham chiếu identity.officer(id), đồng bộ qua sự kiện, không khoá ngoại
  published_at            timestamptz,
  withdrawn_by_officer_id uuid,  -- tham chiếu identity.officer(id), đồng bộ qua sự kiện, không khoá ngoại
  withdrawn_at            timestamptz,
  withdraw_reason         text,
  created_at              timestamptz NOT NULL DEFAULT now(),
  updated_at              timestamptz NOT NULL DEFAULT now(),
  version                 integer NOT NULL DEFAULT 1,
  CONSTRAINT uq_nav_version UNIQUE (article_id, version_no),
  CONSTRAINT chk_nav_no_self_publish CHECK (
    published_by_officer_id IS NULL
    OR published_by_officer_id <> drafted_by_officer_id),
  CONSTRAINT chk_nav_published CHECK (
    status <> 'published'
    OR (published_by_officer_id IS NOT NULL AND published_at IS NOT NULL)),
  CONSTRAINT chk_nav_withdrawn CHECK (
    status <> 'withdrawn'
    OR (withdrawn_by_officer_id IS NOT NULL AND withdrawn_at IS NOT NULL
        AND withdraw_reason IS NOT NULL AND btrim(withdraw_reason) <> ''))
);
CREATE UNIQUE INDEX uq_nav_open_draft
  ON news_article_version (article_id) WHERE status = 'draft';
CREATE TRIGGER trg_set_updated_at BEFORE UPDATE ON news_article_version
  FOR EACH ROW EXECUTE FUNCTION set_updated_at();

-- 10.20 Nhật ký phát hành nội dung. Bất biến: chỉ INSERT và SELECT. Mỗi lần phát
-- hành hoặc thu hồi ghi cả hai người: người soạn và người phát hành (AC-007,
-- QT-TP5, QT-NW5).
CREATE TABLE content_publication_log (
  id                      uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  content_kind            content_kind NOT NULL,
  content_ref             text NOT NULL,
  content_version_no      integer NOT NULL,
  action                  content_publication_action NOT NULL,
  drafted_by_officer_id   uuid,  -- tham chiếu identity.officer(id), đồng bộ qua sự kiện, không khoá ngoại
  published_by_officer_id uuid,  -- tham chiếu identity.officer(id), đồng bộ qua sự kiện, không khoá ngoại
  acted_by_officer_id     uuid NOT NULL,  -- tham chiếu identity.officer(id), đồng bộ qua sự kiện, không khoá ngoại
  acted_at                timestamptz NOT NULL DEFAULT now(),
  reason                  text,
  audit_log_id            uuid,
  CONSTRAINT chk_cpl_publish_pair CHECK (
    action <> 'published'
    OR (drafted_by_officer_id IS NOT NULL AND published_by_officer_id IS NOT NULL
        AND drafted_by_officer_id <> published_by_officer_id)),
  CONSTRAINT chk_cpl_withdraw_reason CHECK (
    action <> 'withdrawn' OR (reason IS NOT NULL AND btrim(reason) <> ''))
);
CREATE INDEX idx_cpl_content ON content_publication_log (content_kind, content_ref, acted_at DESC);
CREATE TRIGGER trg_cpl_immutable
  BEFORE UPDATE OR DELETE ON content_publication_log
  FOR EACH ROW EXECUTE FUNCTION forbid_update_delete();
