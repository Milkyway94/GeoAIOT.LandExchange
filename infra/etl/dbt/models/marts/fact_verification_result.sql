{{ config(engine='ReplacingMergeTree(updated_at)', order_by='(condition_code, result, checked_at, case_id)', partition_by='toYYYYMM(checked_at)') }}
-- Kết quả chính thức cuối cùng (is_preliminary = false) của bốn điều kiện Điều 55 mỗi hồ sơ. Kiểm bổ sung
-- "không bị hạn chế quyền" không nằm trong verification_check nên không có ở đây.
WITH official AS (
  SELECT
    v.case_id AS case_id,
    v.condition_code AS condition_code,
    argMax(v.result, (coalesce(v.checked_at, v.updated_at), v.updated_at)) AS last_result,
    max(coalesce(v.checked_at, v.updated_at)) AS last_checked_at,
    max(v.updated_at) AS last_updated_at
  FROM {{ ref('stg_verification_check') }} AS v
  WHERE NOT v.is_preliminary
  GROUP BY v.case_id, v.condition_code
)
SELECT
  f.case_id AS case_id,
  CAST(o.condition_code AS LowCardinality(String)) AS condition_code,
  CAST(o.last_result AS LowCardinality(String)) AS result,
  f.case_type AS case_type,
  CAST(f.state AS LowCardinality(String)) AS case_state,
  f.admin_unit_code AS admin_unit_code,
  f.legacy_province_code AS legacy_province_code,
  f.registry_branch_id AS registry_branch_id,
  f.submitted_at AS submitted_at,
  o.last_checked_at AS checked_at,
  o.last_updated_at AS updated_at
FROM official AS o
INNER JOIN {{ ref('fact_transaction_case') }} AS f ON f.case_id = toUUID(o.case_id)
