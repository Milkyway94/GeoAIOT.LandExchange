{{ config(engine='ReplacingMergeTree(updated_at)', order_by='(status, deposited_at, escrow_id)', partition_by='toYYYYMM(deposited_at)') }}
-- Tiền đặt cọc theo trạng thái (đang giữ, đã giải ngân, đã hoàn trả, quá hạn, tranh chấp).
SELECT
  toUUID(d.id) AS escrow_id,
  f.case_id AS case_id,
  f.admin_unit_code AS admin_unit_code,
  CAST(d.status AS LowCardinality(String)) AS status,
  assumeNotNull(d.amount_vnd) AS amount_vnd,
  assumeNotNull(d.deposited_at) AS deposited_at,
  d.updated_at AS updated_at
FROM {{ ref('stg_escrow_deposit') }} AS d
INNER JOIN {{ ref('fact_transaction_case') }} AS f ON f.case_id = toUUID(d.case_id)
WHERE d.deposited_at IS NOT NULL AND d.amount_vnd IS NOT NULL
