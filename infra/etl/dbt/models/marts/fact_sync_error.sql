{{ config(engine='ReplacingMergeTree(updated_at)', order_by='(issue_code, detected_at, sync_error_id)', partition_by='toYYYYMM(detected_at)') }}
-- Bản ghi lệch đồng bộ giữa sàn và VNPT iLIS cho màn chất lượng dữ liệu (QT-DQ7). Không có cột giá trị
-- theo sàn/hệ thống ngoài, ghi chú xử lý hay dữ liệu định danh (bị loại ở Debezium/common V007).
-- parcel_code lấy từ shared.land_parcel qua CDC; admin_unit_code có thể null với bản ghi lệch chưa gắn địa bàn.
SELECT
  toUUID(s.sync_error_id) AS sync_error_id,
  CAST(s.issue_code AS LowCardinality(String)) AS issue_code,
  CAST(s.admin_unit_code AS Nullable(String)) AS admin_unit_code,
  CAST(p.parcel_code AS Nullable(String)) AS parcel_code,
  CAST(s.status AS LowCardinality(String)) AS status,
  toUInt32(s.occurrence_count) AS occurrence_count,
  assumeNotNull(s.detected_at) AS detected_at,
  assumeNotNull(s.last_seen_at) AS last_seen_at,
  toUInt8(s.locked_parcel) AS locked_parcel,
  assumeNotNull(s.updated_at) AS updated_at
FROM {{ ref('stg_sync_error_queue') }} AS s
LEFT JOIN {{ ref('stg_land_parcel') }} AS p ON p.id = s.parcel_id
