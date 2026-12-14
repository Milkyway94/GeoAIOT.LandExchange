{{ config(engine='ReplacingMergeTree(updated_at)', order_by='(admin_unit_code, land_type_code, completed_at)', partition_by='toYYYYMM(completed_at)') }}
-- Giá giao dịch đã công bố (docs/03 mục 14.2, 14.3): hồ sơ hoàn tất mà các bên cho phép công bố giá. Tuyệt đối
-- không có khoá người, mã hồ sơ, mã thửa: chỉ địa bàn, loại đất, diện tích, đơn giá, thời điểm.
-- Đơn giá: declared_price_per_m2 nếu có, không thì giá khai chia diện tích giao dịch (làm tròn tới đồng).
WITH src AS (
  SELECT
    c.admin_unit_code AS admin_unit_code,
    p.land_type_code AS land_type_code,
    if(c.is_partial, c.partial_area_m2, p.area_m2) AS area,
    c.declared_price_per_m2 AS per_m2,
    c.declared_price_vnd AS total,
    c.completed_at AS completed_at,
    c.updated_at AS updated_at
  FROM {{ ref('stg_transaction_case') }} AS c
  INNER JOIN {{ ref('stg_land_parcel') }} AS p ON p.id = c.parcel_id
  WHERE c.state = 'completed' AND c.allow_price_publication AND c.completed_at IS NOT NULL
)
SELECT
  admin_unit_code,
  land_type_code,
  CAST(assumeNotNull(area) AS Decimal(14, 2)) AS area_m2,
  toInt64(coalesce(per_m2, toInt64(round(toDecimal128(assumeNotNull(total), 4) / toDecimal128(assumeNotNull(area), 2), 0)))) AS price_per_m2_vnd,
  assumeNotNull(completed_at) AS completed_at,
  updated_at
FROM src
WHERE area IS NOT NULL AND area > 0 AND (per_m2 IS NOT NULL OR total IS NOT NULL)
