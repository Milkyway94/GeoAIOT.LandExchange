-- =============================================================================
-- Sàn giao dịch đất đai thành phố Cần Thơ — PostgreSQL 16 + PostGIS 3.4
-- db/notification/migrations/V002__access.sql
--
-- Quyền của svc_notification trên schema notification (task T1.C1, ADR-001 hệ quả 1).
-- content_publication_log bất biến: chỉ SELECT, INSERT.
-- Phụ thuộc: common V002, notification V001.
-- =============================================================================

SET search_path TO notification, common, public;

GRANT USAGE ON SCHEMA notification TO svc_notification;
GRANT SELECT, INSERT, UPDATE ON notification, news_article, news_article_version, outbox_event
  TO svc_notification;
GRANT SELECT, INSERT ON content_publication_log TO svc_notification;

CALL common.transfer_schema_ownership('notification');
