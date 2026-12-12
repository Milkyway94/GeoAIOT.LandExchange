-- =============================================================================
-- Sàn giao dịch đất đai thành phố Cần Thơ — PostgreSQL 16 + PostGIS 3.4
-- db/transaction/migrations/V004__anchor_immediate_restriction.sql
--
-- Task T2.C2, từ báo cáo T2.7 (CẦN CHỐT T2.7-RESTRICTION-ANCHOR-MODE). docs/04 QT-R5 đòi ghi nhận
-- văn bản ngăn chặn ghi mốc NGAY (anchor_mode immediate), nhưng giá trị mặc định của khoá
-- anchor_immediate chỉ có ba quyết định pháp lý. Sửa:
--   1. Thêm restriction_add vào giá trị (theo QT-R5) và vào tập tối thiểu mà trigger
--      guard_system_setting giữ: từ nay không bớt được restriction_add, như ba loại trước.
--   2. Thêm restriction_remove vào giá trị: ĐỀ XUẤT của tài liệu (gỡ chặn mở lại khả năng giao dịch
--      của thửa, cùng mức hệ quả với ghi nhận). Chưa đưa vào tập tối thiểu: CẦN CHỐT CC-160.
-- Đây là thêm loại vào lớp tức thời, không phải cờ bật tắt ghi mốc: mọi loại vẫn được ghi mốc, chỉ
-- khác ghi ngay hay theo lô (CLAUDE.md ràng buộc 6).
-- Phụ thuộc: transaction V001.
-- =============================================================================

SET search_path TO transaction, common, public;

CREATE OR REPLACE FUNCTION guard_system_setting() RETURNS trigger
LANGUAGE plpgsql AS $$
BEGIN
  IF TG_OP IN ('DELETE', 'TRUNCATE') THEN
    RAISE EXCEPTION
      'system_setting: khong duoc xoa khoa cau hinh (%)', TG_OP
      USING ERRCODE = 'restrict_violation';
  END IF;
  IF TG_OP = 'UPDATE' THEN
    IF NEW.key IS DISTINCT FROM OLD.key THEN
      RAISE EXCEPTION 'system_setting %: khong duoc doi key', OLD.key
        USING ERRCODE = 'restrict_violation';
    END IF;
    IF OLD.is_editable = false AND NEW.is_editable = true THEN
      RAISE EXCEPTION 'system_setting %: is_editable = false khong chuyen lai thanh true', OLD.key
        USING ERRCODE = 'restrict_violation';
    END IF;
    IF OLD.key = 'anchor_immediate' AND NEW.is_editable IS DISTINCT FROM OLD.is_editable THEN
      RAISE EXCEPTION 'system_setting anchor_immediate: khong duoc doi is_editable'
        USING ERRCODE = 'restrict_violation';
    END IF;
  END IF;
  -- Tập tối thiểu: ba quyết định pháp lý (ràng buộc 6) cộng restriction_add (QT-R5, T2.C2).
  IF NEW.key = 'anchor_immediate'
     AND NOT (jsonb_typeof(NEW.value) = 'array'
              AND NEW.value @> '["case_approval", "case_rejection", "legal_data_change", "restriction_add"]'::jsonb) THEN
    RAISE EXCEPTION
      'system_setting anchor_immediate phai chua du case_approval, case_rejection, legal_data_change, restriction_add: chi duoc them loai, khong duoc bot (CLAUDE.md rang buoc 6, QT-R5)'
      USING ERRCODE = 'check_violation';
  END IF;
  RETURN NEW;
END;
$$;

-- Thêm hai loại vào giá trị hiện hành, giữ mọi loại đã có (kể cả loại cấu hình đã thêm).
WITH cur AS (
  SELECT value AS old_value FROM system_setting WHERE key = 'anchor_immediate'
), upd AS (
  UPDATE system_setting s
     SET value = (SELECT jsonb_agg(DISTINCT e ORDER BY e)
                    FROM jsonb_array_elements_text(s.value || '["restriction_add","restriction_remove"]'::jsonb) AS e)
   WHERE s.key = 'anchor_immediate'
     AND NOT s.value @> '["restriction_add","restriction_remove"]'::jsonb
  RETURNING s.value AS new_value
)
INSERT INTO system_setting_history (setting_key, old_value, new_value, change_note, changed_by_label)
SELECT 'anchor_immediate', cur.old_value, upd.new_value,
       'Migration transaction V004 (T2.C2): thêm restriction_add theo QT-R5 và restriction_remove (đề xuất, CC-160).',
       'migration'
  FROM cur, upd;
