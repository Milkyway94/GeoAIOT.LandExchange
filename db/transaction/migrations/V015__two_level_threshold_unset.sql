-- =============================================================================
-- Sàn giao dịch đất đai thành phố Cần Thơ — PostgreSQL 16 + PostGIS 3.4
-- db/transaction/migrations/V015__two_level_threshold_unset.sql
--
-- Task T4.C6 (xử lý G-03 của báo cáo V4 lần 2). ĐỀ XUẤT của tài liệu, không phải bản chốt.
-- Căn cứ: NB-04 (docs/10 mục 10.8.4: "ngưỡng 10 tỷ" là giá trị riêng của Cần Thơ, không được
-- để trong mã nguồn/giá trị mặc định), docs/02 mục 6.4 (quy tắc không giá trị tỉnh cụ thể
-- trong mã nguồn, kể cả mặc định) và QT-09 (ngưỡng đọc từ system_setting.two_level_approval_vnd).
--
-- 1. Bỏ giá trị khởi tạo 10000000000 khỏi two_level_approval_vnd: giá trị còn bằng đúng mặc
--    định cũ thì đặt thành JSON null (chưa đặt), giữ nguyên dòng để bản triển khai đặt ngưỡng
--    qua PUT /admin/settings/two_level_approval_vnd; bản triển khai đã đổi ngưỡng khác thì
--    KHÔNG bị ghi đè. Ghi một dòng system_setting_history (change_kind 'applied',
--    changed_by_label 'migration') theo quy ước V004, V010, V011.
--    Không xoá dòng: system_setting không xoá được (guard_system_setting) và không có đường tạo
--    khoá cấu hình mới; dòng giữ chỗ bảo đảm PUT vẫn đặt được ngưỡng.
-- 2. Cho phép JSON null đúng một khoá: chk_setting_value_matches_type nhận thêm
--    (key = 'two_level_approval_vnd' AND value = 'null'::jsonb). Cột value vẫn NOT NULL.
--    Các service đọc khoá này (transaction-service T4.31) đã chịu thiếu giá trị: duyệt trả
--    503 INTEGRATION_NOT_CONNECTED, cờ high_value không đánh giá, cảnh báo lúc khởi động.
--    Khoá khác vẫn phải khớp value_type như cũ.
-- Phụ thuộc: transaction V001, V012, V014.
-- =============================================================================

SET search_path TO "transaction", common, public;

-- 1. Chặt lại ràng buộc kiểu: chỉ hai_level_approval_vnd được mang JSON null (chưa đặt).
ALTER TABLE system_setting DROP CONSTRAINT chk_setting_value_matches_type;
ALTER TABLE system_setting ADD CONSTRAINT chk_setting_value_matches_type CHECK (
  (key = 'two_level_approval_vnd' AND value = 'null'::jsonb)
  OR CASE value_type
    WHEN 'boolean' THEN jsonb_typeof(value) = 'boolean'
    WHEN 'integer' THEN CASE WHEN jsonb_typeof(value) = 'number'
                             THEN (value #>> '{}')::numeric % 1 = 0
                             ELSE false END
    WHEN 'decimal' THEN jsonb_typeof(value) = 'number'
    WHEN 'string'  THEN jsonb_typeof(value) = 'string'
    WHEN 'enum'    THEN jsonb_typeof(value) = 'string'
    WHEN 'array'   THEN jsonb_typeof(value) = 'array'
    WHEN 'object'  THEN jsonb_typeof(value) = 'object'
    ELSE false
  END);

COMMENT ON COLUMN system_setting.value IS
  'Giá trị jsonb (NOT NULL). JSON null chỉ dùng cho two_level_approval_vnd khi chưa đặt ngưỡng (chk_setting_value_matches_type, T4.C6).';

-- 2. Bỏ đúng giá trị khởi tạo cũ; không đụng bản triển khai đã đặt ngưỡng khác.
WITH old AS (
  SELECT key, value
    FROM system_setting
   WHERE key = 'two_level_approval_vnd'
     AND value = '10000000000'::jsonb
), upd AS (
  UPDATE system_setting s
     SET value = 'null'::jsonb
    FROM old
   WHERE s.key = old.key
  RETURNING s.key
)
INSERT INTO system_setting_history
  (setting_key, old_value, new_value, change_note, changed_by_label, change_kind)
SELECT old.key, old.value, 'null'::jsonb,
       'Migration transaction V015 (T4.C6, G-03): bỏ giá trị khởi tạo 10000000000 của two_level_approval_vnd (NB-04); bản triển khai đặt ngưỡng qua Cài đặt.',
       'migration', 'applied'
  FROM old
  JOIN upd ON upd.key = old.key;

CALL common.transfer_schema_ownership('transaction');
