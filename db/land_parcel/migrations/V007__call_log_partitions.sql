-- =============================================================================
-- Sàn giao dịch đất đai thành phố Cần Thơ — PostgreSQL 16 + PostGIS 3.4
-- db/land_parcel/migrations/V007__call_log_partitions.sql
--
-- Task T2.C2. ĐỀ XUẤT của tài liệu, không phải bản chốt. integration_call_log (bảng của
-- integration-gateway trong schema land_parcel) có phân vùng DEFAULT để không mất nhật ký kết nối
-- khi chưa có phân vùng tháng, và hàm bọc ensure_integration_call_log_partitions để
-- integration-gateway tạo trước phân vùng tháng theo lịch. Cơ chế chung: common V005,
-- docs/10 mục "Phân vùng theo tháng".
-- Phụ thuộc: common V005, land_parcel V003.
-- =============================================================================

SET search_path TO land_parcel, common, public;

CREATE TABLE integration_call_log_default PARTITION OF integration_call_log DEFAULT;
COMMENT ON TABLE integration_call_log_default IS
  'Phân vùng DEFAULT: nhận dòng ngoài mọi phân vùng tháng. Phải rỗng khi vận hành bình thường (docs/10).';

CREATE OR REPLACE FUNCTION ensure_integration_call_log_partitions(p_months_ahead integer DEFAULT 3)
RETURNS integer
LANGUAGE sql
SECURITY DEFINER
SET search_path = pg_catalog
AS $$
  SELECT common.ensure_monthly_partitions('land_parcel.integration_call_log'::regclass, p_months_ahead)
$$;
COMMENT ON FUNCTION ensure_integration_call_log_partitions(integer) IS
  'integration-gateway gọi định kỳ: tạo phân vùng tháng hiện tại và p_months_ahead tháng kế (T2.C2).';
REVOKE ALL ON FUNCTION ensure_integration_call_log_partitions(integer) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION ensure_integration_call_log_partitions(integer) TO svc_integration_gateway;

CALL common.transfer_schema_ownership('land_parcel');
