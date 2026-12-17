-- transaction.verification_check.
SELECT
  assumeNotNull({{ cdc_str('id') }}) AS id,
  assumeNotNull({{ cdc_str('case_id') }}) AS case_id,
  assumeNotNull({{ cdc_str('condition_code') }}) AS condition_code,
  assumeNotNull({{ cdc_str('result') }}) AS result,
  {{ cdc_bool('is_preliminary') }} AS is_preliminary,
  {{ cdc_ts('checked_at') }} AS checked_at,
  ifNull({{ cdc_ts('updated_at') }}, toDateTime64(0, 6, 'UTC')) AS updated_at
FROM {{ cdc_latest('gddd.transaction.verification_check', ['id']) }}
