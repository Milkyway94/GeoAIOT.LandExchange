{{ config(engine='ReplacingMergeTree(updated_at)', order_by='(fee_type, admin_unit_code, settled_at, fee_item_id)', partition_by='toYYYYMM(settled_at)') }}
-- Khoản thu đã nộp (fee_status = paid), theo ngày nộp. Tiền là số nguyên đồng.
SELECT
  toUUID(i.id) AS fee_item_id,
  f.case_id AS case_id,
  CAST(i.fee_type AS LowCardinality(String)) AS fee_type,
  f.admin_unit_code AS admin_unit_code,
  assumeNotNull(i.amount_vnd) AS amount_vnd,
  assumeNotNull(i.paid_at) AS settled_at,
  i.updated_at AS updated_at
FROM {{ ref('stg_fee_item') }} AS i
INNER JOIN {{ ref('fact_transaction_case') }} AS f ON f.case_id = toUUID(i.case_id)
WHERE i.status = 'paid' AND i.paid_at IS NOT NULL AND i.amount_vnd IS NOT NULL
