{{ config(engine='SummingMergeTree', order_by='(admin_unit_code)') }}
-- Số thửa đã số hoá theo phường, xã (DigitizationCoverage, GET /digitization-coverage). Mẫu số (tổng số thửa) chưa
-- có nguồn: CẦN CHỐT D-07, CC-39. Bảng này là đề xuất của service, chưa có trong docs/03 mục 14.2.
SELECT
  admin_unit_code,
  toUInt64(count()) AS digitized_parcel_count
FROM {{ ref('stg_land_parcel') }}
WHERE is_digitized
GROUP BY admin_unit_code
