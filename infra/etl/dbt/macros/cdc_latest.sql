{#
  Trạng thái mới nhất của mỗi bản ghi một bảng nguồn, dựng từ dòng thay đổi CDC trong Data Lake.

  Mỗi dòng tệp NDJSON do reporting-service ghi (Lake/CdcLakeWriter.cs):
    {"topic", "partition", "offset", "kafka_ts", "key": <khoá Debezium>, "value": <giá trị Debezium>}
  value là JSON của Debezium JsonConverter, có hoặc không có vỏ {"schema", "payload"}.

  Giao nhận at-least-once: một thay đổi có thể có mặt nhiều lần. Khử trùng theo (bảng, khoá chính, lsn) như
  docs/05 mục 5.15: với mỗi khoá chính lấy sự kiện có (lsn, phân vùng, offset) lớn nhất; sự kiện đó là xoá ('d')
  thì bản ghi không còn. Tombstone (value null) bỏ qua.

  Trả một cột row: JSON của bản ghi (trường after của Debezium).
#}
{% macro cdc_latest(topic, key_columns) -%}
(
  SELECT row
  FROM (
    SELECT
      {%- if key_columns | length == 1 %}
      JSONExtractString(img, '{{ key_columns[0] }}') AS pk,
      {%- else %}
      concat({% for k in key_columns %}JSONExtractRaw(img, '{{ k }}'){% if not loop.last %}, '|', {% endif %}{% endfor %}) AS pk,
      {%- endif %}
      argMax(img, (lsn, kpart, koffset)) AS row,
      argMax(op, (lsn, kpart, koffset)) AS last_op
    FROM (
      SELECT
        JSONExtractRaw(line, 'value') AS v,
        if(JSONHas(v, 'payload'), JSONExtractRaw(v, 'payload'), v) AS p,
        JSONExtractString(p, 'op') AS op,
        JSONExtractUInt(p, 'source', 'lsn') AS lsn,
        JSONExtractUInt(line, 'partition') AS kpart,
        JSONExtractUInt(line, 'offset') AS koffset,
        if(op = 'd', JSONExtractRaw(p, 'before'), JSONExtractRaw(p, 'after')) AS img
      FROM s3(
        '{{ var("lake_url") }}/cdc/{{ topic }}/**/*.ndjson',
        '{{ env_var("LAKE_ACCESS_KEY") }}',
        '{{ env_var("LAKE_SECRET_KEY") }}',
        'JSONAsString',
        'line String')
      WHERE JSONType(line, 'value') = 'Object' AND op IN ('r', 'c', 'u', 'd')
    )
    GROUP BY pk
  )
  WHERE last_op != 'd'
)
{%- endmacro %}

{# Mốc thời gian timestamptz của Debezium (ZonedTimestamp, chuỗi ISO 8601) sang DateTime64 UTC; null giữ null. #}
{% macro cdc_ts(column) -%}
parseDateTime64BestEffortOrNull(JSONExtract(row, '{{ column }}', 'Nullable(String)'), 6, 'UTC')
{%- endmacro %}

{# Kiểu date của Debezium (io.debezium.time.Date: số ngày từ 1970-01-01). #}
{% macro cdc_date(column) -%}
if(JSONExtract(row, '{{ column }}', 'Nullable(Int32)') IS NULL, NULL, toDate32(JSONExtract(row, '{{ column }}', 'Nullable(Int32)')))
{%- endmacro %}

{# numeric của Debezium với decimal.handling.mode = string. #}
{% macro cdc_int64(column) -%}
toInt64OrNull(JSONExtract(row, '{{ column }}', 'Nullable(String)'))
{%- endmacro %}

{% macro cdc_decimal(column, scale) -%}
toDecimal64OrNull(JSONExtract(row, '{{ column }}', 'Nullable(String)'), {{ scale }})
{%- endmacro %}

{% macro cdc_str(column) -%}
JSONExtract(row, '{{ column }}', 'Nullable(String)')
{%- endmacro %}

{% macro cdc_bool(column) -%}
JSONExtract(row, '{{ column }}', 'Bool')
{%- endmacro %}
