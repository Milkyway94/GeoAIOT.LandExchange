{{ config(engine='ReplacingMergeTree(updated_at)', order_by='(admin_unit_code, case_type, submitted_at, case_id)', partition_by='toYYYYMM(submitted_at)') }}
-- Hồ sơ đã gửi (submitted_at có giá trị; bản nháp không vào thống kê). Không có cột nhận dạng bên giao dịch.
-- declared_price_vnd là giá khai: nguồn của tổng giá trị (CẦN CHỐT: T4.1-CASE-VALUE).
SELECT
  toUUID(c.id) AS case_id,
  CAST(c.case_type AS LowCardinality(String)) AS case_type,
  CAST(c.state AS LowCardinality(String)) AS state,
  c.step_no AS step_no,
  c.admin_unit_code AS admin_unit_code,
  u.legacy_province_code AS legacy_province_code,
  CAST(coalesce(c.registry_branch_id, u.registry_branch_id) AS Nullable(UUID)) AS registry_branch_id,
  CAST(p.land_type_code AS Nullable(String)) AS land_type_code,
  c.declared_price_vnd AS declared_price_vnd,
  assumeNotNull(c.submitted_at) AS submitted_at,
  c.completed_at AS completed_at,
  toUInt8(c.sla_breached) AS sla_breached,
  c.updated_at AS updated_at
FROM {{ ref('stg_transaction_case') }} AS c
LEFT JOIN {{ ref('stg_land_parcel') }} AS p ON p.id = c.parcel_id
LEFT JOIN {{ ref('dim_admin_unit') }} AS u ON u.code = c.admin_unit_code
WHERE c.submitted_at IS NOT NULL
