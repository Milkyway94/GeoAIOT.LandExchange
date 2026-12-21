-- shared.land_parcel: chỉ cột phục vụ thống kê. Địa chỉ (address_text, legacy_address_text) đã loại ở
-- column.exclude.list của Debezium (infra/etl/debezium) và không đọc ở đây.
SELECT
  assumeNotNull({{ cdc_str('id') }}) AS id,
  {{ cdc_str('parcel_code') }} AS parcel_code,
  assumeNotNull({{ cdc_str('admin_unit_code') }}) AS admin_unit_code,
  assumeNotNull({{ cdc_str('land_type_code') }}) AS land_type_code,
  {{ cdc_decimal('area_m2', 2) }} AS area_m2,
  {{ cdc_bool('is_digitized') }} AS is_digitized
FROM {{ cdc_latest('gddd.shared.land_parcel', ['id']) }}
