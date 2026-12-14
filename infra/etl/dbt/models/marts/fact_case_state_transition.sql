{{ config(engine='MergeTree', order_by='(case_id, occurred_at)', partition_by='toYYYYMM(occurred_at)') }}
-- Mốc chuyển trạng thái (docs/03 mục 14.2): nền cho thời gian xử lý theo bước khi chốt cách đo
-- (CẦN CHỐT: T4.1-AVG-PROCESSING). Chỉ trạng thái và mốc giờ.
SELECT
  toUUID(h.case_id) AS case_id,
  CAST(h.from_state AS Nullable(String)) AS from_state,
  CAST(h.to_state AS LowCardinality(String)) AS to_state,
  CAST(h.action_code AS LowCardinality(String)) AS action_code,
  h.occurred_at AS occurred_at
FROM {{ ref('stg_case_state_history') }} AS h
