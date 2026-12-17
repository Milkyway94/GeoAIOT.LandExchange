-- docs/03 mục 14.3: fact_published_price chỉ có địa bàn, loại đất, diện tích, đơn giá, thời điểm. Cột nào khác
-- (mã hồ sơ, mã thửa, khoá người...) xuất hiện là lỗi.
SELECT name
FROM system.columns
WHERE database = '{{ target.schema }}'
  AND table = 'fact_published_price'
  AND name NOT IN ('admin_unit_code', 'land_type_code', 'area_m2', 'price_per_m2_vnd', 'completed_at', 'updated_at')
