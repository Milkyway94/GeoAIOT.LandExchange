-- transaction.fee_item.
SELECT
  assumeNotNull({{ cdc_str('id') }}) AS id,
  assumeNotNull({{ cdc_str('case_id') }}) AS case_id,
  assumeNotNull({{ cdc_str('fee_type') }}) AS fee_type,
  {{ cdc_int64('amount_vnd') }} AS amount_vnd,
  assumeNotNull({{ cdc_str('status') }}) AS status,
  {{ cdc_ts('paid_at') }} AS paid_at,
  ifNull({{ cdc_ts('updated_at') }}, toDateTime64(0, 6, 'UTC')) AS updated_at
FROM {{ cdc_latest('gddd.transaction.fee_item', ['id']) }}
