-- land_parcel.land_type.
SELECT
  assumeNotNull({{ cdc_str('code') }}) AS code,
  assumeNotNull({{ cdc_str('name') }}) AS name,
  ifNull({{ cdc_ts('updated_at') }}, toDateTime64(0, 6, 'UTC')) AS updated_at
FROM {{ cdc_latest('gddd.land_parcel.land_type', ['code']) }}
