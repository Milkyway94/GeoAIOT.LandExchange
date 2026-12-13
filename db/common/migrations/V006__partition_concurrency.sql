-- =============================================================================
-- Sàn giao dịch đất đai thành phố Cần Thơ — PostgreSQL 16 + PostGIS 3.4
-- db/common/migrations/V006__partition_concurrency.sql
--
-- Task T2.C5 (gom "Cần sửa hợp đồng" của T2.6d). ĐỀ XUẤT của tài liệu, không phải bản chốt.
--
-- Lỗi: hai phiên gọi cùng lúc một hàm ensure_*_partitions (hai bản transaction-service chạy lịch
-- cùng giờ) cùng thấy phân vùng tháng chưa có ở bước kiểm tồn tại, cùng chạy CREATE TABLE ...
-- PARTITION OF; phiên sau chờ khoá rồi nhận 42P07 (duplicate_table) hoặc 23505 (trùng
-- pg_type_typname_nsp_index) và cả lần gọi định kỳ của nó lỗi.
--
-- Sửa ở một chỗ cho cả bốn hàm bọc (blockchain.ensure_audit_log_partitions,
-- notification.ensure_notification_partitions, land_parcel.ensure_integration_call_log_partitions,
-- "transaction".ensure_listing_view_partitions), vì cả bốn đều gọi common.ensure_monthly_partitions
-- rồi common.create_monthly_partition:
--   1. Khoá tư vấn mức giao dịch theo bảng cha (pg_advisory_xact_lock với khoá là oid bảng cha,
--      không gian khoá riêng 0x47444450 'GDDP') trước bước kiểm tồn tại: phiên thứ hai chờ phiên đầu
--      kết thúc giao dịch rồi mới kiểm, thấy phân vùng đã có thì trả NULL.
--   2. Lưới an toàn: vẫn bắt duplicate_table và unique_violation của câu CREATE (bên gọi chạy ở
--      REPEATABLE READ thì ảnh chụp cũ không thấy phân vùng phiên kia vừa tạo) và trả NULL như
--      "đã có". Không nuốt lỗi nào khác.
-- Chữ ký, quyền và chủ sở hữu hai hàm không đổi (CREATE OR REPLACE giữ GRANT, REVOKE của V005).
-- Phụ thuộc: common V005.
-- =============================================================================

SET search_path TO common, public;

CREATE OR REPLACE FUNCTION create_monthly_partition(p_parent regclass, p_month date)
RETURNS text
LANGUAGE plpgsql
SECURITY DEFINER
SET search_path = pg_catalog
AS $$
DECLARE
  v_schema name;
  v_table  name;
  v_name   text;
  v_from   timestamptz;
  v_to     timestamptz;
  v_first  date;
  v_next   date;
BEGIN
  IF p_parent IS NULL OR p_month IS NULL THEN
    RAISE EXCEPTION 'create_monthly_partition: thiếu bảng cha hoặc tháng';
  END IF;
  SELECT n.nspname, c.relname INTO v_schema, v_table
    FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace
   WHERE c.oid = p_parent AND c.relkind = 'p';
  IF NOT FOUND THEN
    RAISE EXCEPTION 'create_monthly_partition: % không phải bảng phân vùng', p_parent;
  END IF;

  -- Tuần tự hoá mọi lần tạo phân vùng của cùng một bảng cha tới hết giao dịch (T2.C5).
  PERFORM pg_advisory_xact_lock(1195656272, p_parent::oid::integer);

  -- Tính bằng ngày (không múi giờ) rồi mới gắn +07, để không phụ thuộc TimeZone của phiên.
  v_first := make_date(extract(year FROM p_month)::int, extract(month FROM p_month)::int, 1);
  v_next  := (v_first + interval '1 month')::date;
  v_from  := make_timestamptz(extract(year FROM v_first)::int, extract(month FROM v_first)::int, 1,
                              0, 0, 0, 'Asia/Ho_Chi_Minh');
  v_to    := make_timestamptz(extract(year FROM v_next)::int, extract(month FROM v_next)::int, 1,
                              0, 0, 0, 'Asia/Ho_Chi_Minh');
  v_name := v_table || '_' || to_char(p_month, 'YYYY"m"MM');

  IF EXISTS (SELECT 1 FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace
              WHERE n.nspname = v_schema AND c.relname = v_name) THEN
    RETURN NULL;  -- đã có
  END IF;

  BEGIN
    EXECUTE format('CREATE TABLE %I.%I PARTITION OF %I.%I FOR VALUES FROM (%L) TO (%L)',
                   v_schema, v_name, v_schema, v_table, v_from, v_to);
  EXCEPTION
    WHEN duplicate_table OR unique_violation THEN
      RETURN NULL;  -- phiên khác vừa tạo (ảnh chụp REPEATABLE READ không thấy): coi như đã có
    WHEN check_violation THEN
      RAISE EXCEPTION 'Phân vùng DEFAULT của %.% đang có dòng trong khoảng [%, %): không tạo được phân vùng %',
        v_schema, v_table, v_from, v_to, v_name
        USING ERRCODE = 'check_violation',
              HINT = 'Không tự chuyển dòng. Xử lý theo docs/10 mục "Phân vùng theo tháng" (người quản trị cụm, có biên bản).';
  END;
  RETURN v_name;
END;
$$;
COMMENT ON FUNCTION create_monthly_partition(regclass, date) IS
  'Tạo phân vùng tháng <bảng>_<yyyy>m<mm> (ranh giới +07). Trả tên phân vùng vừa tạo, NULL khi đã có. '
  'Khoá tư vấn theo bảng cha, gọi đồng thời an toàn (T2.C5). '
  'Lỗi check_violation khi DEFAULT có dòng trong khoảng (T2.C2, đề xuất).';

REVOKE ALL ON FUNCTION create_monthly_partition(regclass, date) FROM PUBLIC;

CALL transfer_schema_ownership('common');
