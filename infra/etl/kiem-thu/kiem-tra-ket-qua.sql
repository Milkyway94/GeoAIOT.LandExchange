-- Kiểm kết quả dbt trên dữ liệu giả lập của tao-du-lieu-gia-lap.py. Mỗi dòng trả về là một lỗi.
SELECT 'fact_transaction_case: cần 4 hồ sơ đã gửi (bỏ nháp, bỏ bản ghi đã xoá)' AS loi
WHERE (SELECT count() FROM reporting.fact_transaction_case) != 4
UNION ALL
SELECT 'fact_transaction_case: hồ sơ cập nhật hai lần phải lấy trạng thái mới nhất (verifying, bước 3, quá hạn)'
WHERE (SELECT count() FROM reporting.fact_transaction_case
       WHERE case_id = toUUID('00000000-0000-4000-8000-0000000c0005') AND state = 'verifying' AND step_no = 3 AND sla_breached = 1) != 1
UNION ALL
SELECT 'fact_transaction_case: rejected và returned phải giữ riêng'
WHERE (SELECT countIf(state = 'rejected') FROM reporting.fact_transaction_case) != 1
   OR (SELECT countIf(state = 'returned') FROM reporting.fact_transaction_case) != 1
UNION ALL
SELECT 'fact_transaction_case: thiếu địa bàn cũ hoặc chi nhánh từ dim_admin_unit'
WHERE (SELECT count() FROM reporting.fact_transaction_case WHERE legacy_province_code IS NULL OR registry_branch_id IS NULL) != 0
UNION ALL
SELECT 'fact_published_price: cần đúng 1 giao dịch, đơn giá 10000000 đồng/m2'
WHERE (SELECT count() FROM reporting.fact_published_price) != 1
   OR (SELECT any(price_per_m2_vnd) FROM reporting.fact_published_price) != 10000000
UNION ALL
SELECT 'fact_verification_result: cần 5 dòng chính thức (bỏ kết quả sơ bộ)'
WHERE (SELECT count() FROM reporting.fact_verification_result) != 5
   OR (SELECT countIf(result = 'fail') FROM reporting.fact_verification_result) != 1
UNION ALL
SELECT 'fact_revenue: cần 1 khoản đã nộp 5000000 đồng'
WHERE (SELECT count() FROM reporting.fact_revenue) != 1 OR (SELECT sum(amount_vnd) FROM reporting.fact_revenue) != 5000000
UNION ALL
SELECT 'fact_escrow: cần 1 khoản đang giữ'
WHERE (SELECT countIf(status = 'holding') FROM reporting.fact_escrow) != 1
UNION ALL
SELECT 'agg_digitization_by_unit: GL001 cần 2 thửa đã số hoá, GL002 không có dòng'
WHERE (SELECT sum(digitized_parcel_count) FROM reporting.agg_digitization_by_unit WHERE admin_unit_code = 'GL001') != 2
   OR (SELECT count() FROM reporting.agg_digitization_by_unit WHERE admin_unit_code = 'GL002') != 0
UNION ALL
SELECT 'dim_admin_unit: cần 4 đơn vị, 3 đang hiệu lực, đơn vị cũ còn tra được'
WHERE (SELECT count() FROM reporting.dim_admin_unit) != 4
   OR (SELECT sum(is_current) FROM reporting.dim_admin_unit) != 3
UNION ALL
SELECT 'etl_run: lần build đạt phải ghi mốc tổng hợp'
WHERE (SELECT count() FROM reporting.etl_run) < 1
UNION ALL
SELECT 'fact_sync_error: cần 3 bản ghi lệch, 2 đang mở, 1 đã xử lý; giữ mã thửa và đơn vị'
WHERE (SELECT count() FROM reporting.fact_sync_error) != 3
   OR (SELECT countIf(status IN ('open', 'investigating')) FROM reporting.fact_sync_error) != 2
   OR (SELECT countIf(locked_parcel = 1) FROM reporting.fact_sync_error) != 1
   OR (SELECT countIf(parcel_code IS NULL OR admin_unit_code IS NULL) FROM reporting.fact_sync_error) != 0
   OR (SELECT countIf(issue_code = 'e_area_diff' AND parcel_code = 'GL-0001' AND admin_unit_code = 'GL001') FROM reporting.fact_sync_error) != 1
