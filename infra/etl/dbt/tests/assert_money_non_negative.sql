-- Tiền lưu bằng số nguyên đồng, không âm.
SELECT 'fact_revenue' AS source, fee_item_id AS id FROM {{ ref('fact_revenue') }} WHERE amount_vnd < 0
UNION ALL
SELECT 'fact_escrow', escrow_id FROM {{ ref('fact_escrow') }} WHERE amount_vnd < 0
UNION ALL
SELECT 'fact_published_price', generateUUIDv4() FROM {{ ref('fact_published_price') }} WHERE price_per_m2_vnd <= 0
