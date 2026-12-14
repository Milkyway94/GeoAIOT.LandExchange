-- land_parcel.admin_unit (danh mục có phiên bản; không có cấp huyện: level chỉ city, ward, commune).
SELECT
  assumeNotNull({{ cdc_str('code') }}) AS code,
  assumeNotNull({{ cdc_str('name') }}) AS name,
  assumeNotNull({{ cdc_str('level') }}) AS level,
  {{ cdc_str('parent_code') }} AS parent_code,
  assumeNotNull({{ cdc_str('status') }}) AS status,
  {{ cdc_date('valid_from') }} AS valid_from,
  {{ cdc_date('valid_to') }} AS valid_to,
  {{ cdc_str('legacy_province_code') }} AS legacy_province_code,
  ifNull({{ cdc_ts('updated_at') }}, toDateTime64(0, 6, 'UTC')) AS updated_at
FROM {{ cdc_latest('gddd.land_parcel.admin_unit', ['code']) }}
