-- transaction.escrow_deposit (số tài khoản Kho bạc đầy đủ đã loại ở Debezium).
SELECT
  assumeNotNull({{ cdc_str('id') }}) AS id,
  assumeNotNull({{ cdc_str('case_id') }}) AS case_id,
  {{ cdc_int64('amount_vnd') }} AS amount_vnd,
  assumeNotNull({{ cdc_str('status') }}) AS status,
  {{ cdc_ts('deposited_at') }} AS deposited_at,
  ifNull({{ cdc_ts('updated_at') }}, toDateTime64(0, 6, 'UTC')) AS updated_at
FROM {{ cdc_latest('gddd.transaction.escrow_deposit', ['id']) }}
