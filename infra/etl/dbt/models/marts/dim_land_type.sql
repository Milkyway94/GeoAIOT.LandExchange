{{ config(engine='ReplacingMergeTree(updated_at)', order_by='(code)') }}
-- Bảng chiều loại đất.
SELECT code, name, updated_at FROM {{ ref('stg_land_type') }}
