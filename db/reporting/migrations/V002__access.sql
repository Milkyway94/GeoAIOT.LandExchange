-- =============================================================================
-- Sàn giao dịch đất đai thành phố Cần Thơ — PostgreSQL 16 + PostGIS 3.4
-- db/reporting/migrations/V002__access.sql
--
-- Quyền của svc_reporting trên schema reporting (task T1.C1, ADR-001 hệ quả 1).
-- reporting-service lấy số liệu từ ClickHouse (docs/03 mục 14), không đọc schema của
-- service khác.
-- Phụ thuộc: common V002, reporting V001.
-- =============================================================================

SET search_path TO reporting, common, public;

GRANT USAGE ON SCHEMA reporting TO svc_reporting;
GRANT SELECT, INSERT, UPDATE ON report_export_request, periodic_report_schedule, periodic_report,
  data_quality_threshold, outbox_event
  TO svc_reporting;

CALL common.transfer_schema_ownership('reporting');
