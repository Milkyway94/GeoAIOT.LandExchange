-- =============================================================================
-- Sàn giao dịch đất đai thành phố Cần Thơ — PostgreSQL 16 + PostGIS 3.4
-- db/pricing/migrations/V002__access.sql
--
-- Quyền của svc_pricing trên schema pricing (task T1.C1, ADR-001 hệ quả 1). Bảng giá,
-- hệ số K là dữ liệu công khai theo kỳ, không có chính sách hàng.
-- Phụ thuộc: common V002, pricing V001.
-- =============================================================================

SET search_path TO pricing, common, public;

GRANT USAGE ON SCHEMA pricing TO svc_pricing;
GRANT SELECT, INSERT, UPDATE ON land_price_zone, land_price_table, k_coefficient, outbox_event
  TO svc_pricing;

CALL common.transfer_schema_ownership('pricing');
