-- transaction.case_state_history: chỉ mốc chuyển trạng thái (lý do, IP, người thao tác đã loại ở Debezium).
SELECT
  assumeNotNull({{ cdc_str('id') }}) AS id,
  assumeNotNull({{ cdc_str('case_id') }}) AS case_id,
  {{ cdc_str('from_state') }} AS from_state,
  assumeNotNull({{ cdc_str('to_state') }}) AS to_state,
  assumeNotNull({{ cdc_str('action_code') }}) AS action_code,
  assumeNotNull({{ cdc_ts('occurred_at') }}) AS occurred_at
FROM {{ cdc_latest('gddd.transaction.case_state_history', ['id']) }}
