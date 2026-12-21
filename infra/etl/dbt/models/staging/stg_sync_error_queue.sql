-- land_parcel.sync_error_queue: chỉ đọc các cột được công bố CDC (db/common V007); các cột giá trị theo
-- sàn/hệ thống ngoài, ghi chú và định danh yêu cầu bị loại ở Debezium, không vào Data Lake hay kho báo cáo.
SELECT
  assumeNotNull({{ cdc_str('id') }}) AS sync_error_id,
  {{ cdc_str('parcel_id') }} AS parcel_id,
  assumeNotNull({{ cdc_str('error_code') }}) AS issue_code,
  {{ cdc_str('admin_unit_code') }} AS admin_unit_code,
  assumeNotNull({{ cdc_str('status') }}) AS status,
  toUInt32(JSONExtractUInt(row, 'occurrence_count')) AS occurrence_count,
  ifNull({{ cdc_ts('first_seen_at') }}, toDateTime64(0, 6, 'UTC')) AS detected_at,
  ifNull({{ cdc_ts('last_seen_at') }}, toDateTime64(0, 6, 'UTC')) AS last_seen_at,
  toUInt8({{ cdc_bool('locked_parcel') }}) AS locked_parcel,
  ifNull({{ cdc_ts('updated_at') }}, toDateTime64(0, 6, 'UTC')) AS updated_at
FROM {{ cdc_latest('gddd.land_parcel.sync_error_queue', ['id']) }}
