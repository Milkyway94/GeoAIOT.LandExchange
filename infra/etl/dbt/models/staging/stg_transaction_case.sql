-- shared.transaction_case: không đọc cột nhận dạng bên giao dịch (đã loại ở Debezium).
SELECT
  assumeNotNull({{ cdc_str('id') }}) AS id,
  assumeNotNull({{ cdc_str('case_type') }}) AS case_type,
  assumeNotNull({{ cdc_str('state') }}) AS state,
  toUInt8(JSONExtractUInt(row, 'step_no')) AS step_no,
  assumeNotNull({{ cdc_str('parcel_id') }}) AS parcel_id,
  assumeNotNull({{ cdc_str('admin_unit_code') }}) AS admin_unit_code,
  toUUIDOrNull({{ cdc_str('registry_branch_id') }}) AS registry_branch_id,
  {{ cdc_int64('declared_price_vnd') }} AS declared_price_vnd,
  {{ cdc_int64('declared_price_per_m2') }} AS declared_price_per_m2,
  {{ cdc_bool('allow_price_publication') }} AS allow_price_publication,
  {{ cdc_bool('is_partial') }} AS is_partial,
  {{ cdc_decimal('partial_area_m2', 2) }} AS partial_area_m2,
  {{ cdc_ts('submitted_at') }} AS submitted_at,
  {{ cdc_ts('completed_at') }} AS completed_at,
  {{ cdc_bool('sla_breached') }} AS sla_breached,
  ifNull({{ cdc_ts('updated_at') }}, toDateTime64(0, 6, 'UTC')) AS updated_at
FROM {{ cdc_latest('gddd.shared.transaction_case', ['id']) }}
