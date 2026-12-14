{{ config(engine='ReplacingMergeTree(updated_at)', order_by='(code)') }}
-- Bảng chiều phường, xã (docs/03 mục 14.2): admin_unit, chi nhánh phụ trách hiện hành (registry_branch_coverage),
-- địa bàn trước sắp xếp. Giữ cả đơn vị đã sáp nhập, giải thể (is_current = 0) để tra địa chỉ cũ (ràng buộc 2).
WITH coverage AS (
  SELECT admin_unit_code, any(branch_id) AS branch_id
  FROM {{ ref('stg_registry_branch_coverage') }}
  WHERE valid_to IS NULL OR valid_to >= today()
  GROUP BY admin_unit_code
)
SELECT
  u.code AS code,
  u.name AS name,
  CAST(u.level AS LowCardinality(String)) AS level,
  u.parent_code AS parent_code,
  CAST(u.status AS LowCardinality(String)) AS status,
  u.legacy_province_code AS legacy_province_code,
  CAST(c.branch_id AS Nullable(UUID)) AS registry_branch_id,
  toUInt8(ifNull(u.status = 'active' AND (u.valid_to IS NULL OR u.valid_to >= today()), 0)) AS is_current,
  u.updated_at AS updated_at
FROM {{ ref('stg_admin_unit') }} AS u
LEFT JOIN coverage AS c ON c.admin_unit_code = u.code
