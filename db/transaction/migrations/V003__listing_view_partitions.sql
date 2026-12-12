-- =============================================================================
-- Sàn giao dịch đất đai thành phố Cần Thơ — PostgreSQL 16 + PostGIS 3.4
-- db/transaction/migrations/V003__listing_view_partitions.sql
--
-- Task T2.C2. ĐỀ XUẤT của tài liệu, không phải bản chốt. listing_view có phân vùng DEFAULT để
-- không mất lượt xem khi chưa có phân vùng tháng, và hàm bọc ensure_listing_view_partitions để
-- transaction-service tạo trước phân vùng tháng theo lịch. Cơ chế chung: common V005,
-- docs/10 mục "Phân vùng theo tháng".
-- Phụ thuộc: common V005, transaction V002.
-- =============================================================================

SET search_path TO "transaction", common, public;

CREATE TABLE listing_view_default PARTITION OF listing_view DEFAULT;
COMMENT ON TABLE listing_view_default IS
  'Phân vùng DEFAULT: nhận dòng ngoài mọi phân vùng tháng. Phải rỗng khi vận hành bình thường (docs/10).';

CREATE OR REPLACE FUNCTION ensure_listing_view_partitions(p_months_ahead integer DEFAULT 3)
RETURNS integer
LANGUAGE sql
SECURITY DEFINER
SET search_path = pg_catalog
AS $$
  SELECT common.ensure_monthly_partitions('"transaction".listing_view'::regclass, p_months_ahead)
$$;
COMMENT ON FUNCTION ensure_listing_view_partitions(integer) IS
  'transaction-service gọi định kỳ: tạo phân vùng tháng hiện tại và p_months_ahead tháng kế (T2.C2).';
REVOKE ALL ON FUNCTION ensure_listing_view_partitions(integer) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION ensure_listing_view_partitions(integer) TO svc_transaction;

CALL common.transfer_schema_ownership('transaction');
