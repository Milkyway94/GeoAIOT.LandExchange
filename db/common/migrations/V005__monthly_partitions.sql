-- =============================================================================
-- Sàn giao dịch đất đai thành phố Cần Thơ — PostgreSQL 16 + PostGIS 3.4
-- db/common/migrations/V005__monthly_partitions.sql
--
-- Task T2.C2 (gom "Cần sửa hợp đồng" của đợt 2a). ĐỀ XUẤT của tài liệu, không phải bản chốt.
--
-- Bốn bảng phân vùng theo tháng (blockchain.audit_log, notification.notification,
-- land_parcel.integration_call_log, "transaction".listing_view) chỉ có hai, ba phân vùng tạo sẵn
-- trong V001. Hết tháng cuối thì câu INSERT lỗi "no partition of relation found for row" và mất
-- ghi (với audit_log là mất nhật ký kiểm toán, trái ràng buộc 6). Cơ chế đề xuất:
--   1. Mỗi bảng có một phân vùng DEFAULT (tạo ở migration của schema sở hữu): dòng ngoài mọi
--      phân vùng tháng vẫn ghi được, không mất.
--   2. Hàm tạo phân vùng tháng ở đây, chạy dưới quyền gddd_owner (chủ bảng). Service sở hữu bảng
--      gọi hàm bọc của schema mình (ensure_<bảng>_partitions) theo lịch, mặc định tạo trước ba
--      tháng. Không dùng pg_partman: bảng 13.3 không có phần mở rộng này, ảnh postgis/postgis:16
--      không cài sẵn; nếu hạ tầng cài thì thay được mà không đổi tên phân vùng.
--   3. Phân vùng DEFAULT có dòng trong khoảng của tháng cần tạo thì PostgreSQL từ chối tạo
--      phân vùng đó (ràng buộc phân vùng của DEFAULT bị vi phạm). Hàm báo lỗi rõ, KHÔNG tự chuyển
--      dòng (audit_log bất biến, chuyển dòng cần xoá khỏi DEFAULT). Giám sát phải cảnh báo khi
--      DEFAULT có dòng: docs/10 mục "Phân vùng theo tháng".
--
-- Tên phân vùng giữ quy ước của V001: <bảng>_<yyyy>m<mm>; ranh giới tháng theo giờ
-- Asia/Ho_Chi_Minh (+07), giống các phân vùng tạo sẵn.
-- Hai hàm ở đây không cấp cho tài khoản ứng dụng nào: chỉ hàm bọc SECURITY DEFINER của từng
-- schema (chủ gddd_owner) gọi được.
-- Phụ thuộc: common V002 (vai trò gddd_owner, transfer_schema_ownership).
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
  EXCEPTION WHEN check_violation THEN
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
  'Lỗi check_violation khi DEFAULT có dòng trong khoảng (T2.C2, đề xuất).';

CREATE OR REPLACE FUNCTION ensure_monthly_partitions(p_parent regclass, p_months_ahead integer)
RETURNS integer
LANGUAGE plpgsql
SECURITY DEFINER
SET search_path = pg_catalog
AS $$
DECLARE
  v_month   date;
  v_created integer := 0;
  i         integer;
BEGIN
  IF p_months_ahead IS NULL OR p_months_ahead < 0 OR p_months_ahead > 24 THEN
    RAISE EXCEPTION 'ensure_monthly_partitions: p_months_ahead phải từ 0 đến 24, nhận %', p_months_ahead;
  END IF;
  v_month := date_trunc('month', (now() AT TIME ZONE 'Asia/Ho_Chi_Minh'))::date;
  FOR i IN 0 .. p_months_ahead LOOP
    IF common.create_monthly_partition(p_parent, (v_month + make_interval(months => i))::date) IS NOT NULL THEN
      v_created := v_created + 1;
    END IF;
  END LOOP;
  RETURN v_created;
END;
$$;
COMMENT ON FUNCTION ensure_monthly_partitions(regclass, integer) IS
  'Bảo đảm có phân vùng cho tháng hiện tại (giờ +07) và p_months_ahead tháng kế. Trả số phân vùng vừa tạo (T2.C2, đề xuất).';

REVOKE ALL ON FUNCTION create_monthly_partition(regclass, date) FROM PUBLIC;
REVOKE ALL ON FUNCTION ensure_monthly_partitions(regclass, integer) FROM PUBLIC;

CALL transfer_schema_ownership('common');
