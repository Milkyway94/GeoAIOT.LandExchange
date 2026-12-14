{#
  Mốc tổng hợp (meta.aggregated_at của reporting-service, QT-RP2): mỗi lần "dbt build" đạt trọn vẹn ghi một dòng.
  Lần có model hoặc test lỗi không ghi, nên báo cáo không bao giờ báo mốc của một lần nạp hỏng.
#}
{% macro create_etl_run_table() -%}
CREATE TABLE IF NOT EXISTS {{ target.schema }}.etl_run
(
  run_id String,
  aggregated_at DateTime64(6, 'UTC')
)
ENGINE = MergeTree
ORDER BY aggregated_at
{%- endmacro %}

{% macro record_etl_run(results) -%}
{%- set failed = results | selectattr('status', 'in', ['error', 'fail', 'runtime error', 'skipped']) | list -%}
{%- set built = results | selectattr('node.resource_type', 'equalto', 'model') | list -%}
{%- if execute and failed | length == 0 and built | length > 0 -%}
INSERT INTO {{ target.schema }}.etl_run (run_id, aggregated_at) VALUES ('{{ invocation_id }}', now64(6, 'UTC'))
{%- else -%}
SELECT 1
{%- endif -%}
{%- endmacro %}
