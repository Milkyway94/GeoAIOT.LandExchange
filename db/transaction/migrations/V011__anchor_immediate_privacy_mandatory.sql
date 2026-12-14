-- =============================================================================
-- Sàn giao dịch đất đai thành phố Cần Thơ — PostgreSQL 16 + PostGIS 3.4
-- db/transaction/migrations/V011__anchor_immediate_privacy_mandatory.sql
--
-- Task T4.C1 (bổ sung từ báo cáo T4.9). ĐỀ XUẤT của tài liệu, không phải bản chốt.
-- Đưa 'privacy_request_decision' vào TẬP TỐI THIỂU mà guard_system_setting giữ cho khoá anchor_immediate
-- (transaction V010 mới thêm vào giá trị). Thời hạn 72 giờ là luật định và công dân cần mã xác minh của chính
-- quyết định, nên không để cấu hình bớt loại này khỏi lớp ghi tức thời. Tập bắt buộc phải khớp năm nơi
-- (docs/09 mục 9.6, docs/03 mục 10.x dấu máy đọc, kiem-tra-ghi-moc-tuc-thoi.py, services-go/blockchain
-- MandatoryImmediate và GDDD_ANCHOR_IMMEDIATE_TYPES, libs/dotnet/Gddd.Outbox AuditRecorder.MandatoryImmediateTypes).
-- Hai nơi mã nguồn cập nhật ở task sau; tới khi đó kiem-tra-ghi-moc-tuc-thoi.py ghi [CHO] cho loại này.
-- Đây là thêm loại vào lớp tức thời, không phải cờ bật tắt ghi mốc (CLAUDE.md ràng buộc 6).
-- Giá trị hiện hành đã có loại này từ V010; câu UPDATE dưới chỉ để cơ sở dữ liệu đã sửa tay vẫn đạt.
-- Phụ thuộc: transaction V004, V010.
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
  -- Tập tối thiểu: ba quyết định pháp lý (ràng buộc 6), restriction_add (QT-R5, T2.C2), privacy_request_decision
  -- (QT-PR12, T4.C1).
  IF NEW.key = 'anchor_immediate'
     AND NOT (jsonb_typeof(NEW.value) = 'array'
              AND NEW.value @> '["case_approval", "case_rejection", "legal_data_change", "restriction_add", "privacy_request_decision"]'::jsonb) THEN
    RAISE EXCEPTION
      'system_setting anchor_immediate phai chua du case_approval, case_rejection, legal_data_change, restriction_add, privacy_request_decision: chi duoc them loai, khong duoc bot (CLAUDE.md rang buoc 6, QT-R5, QT-PR12)'
      USING ERRCODE = 'check_violation';
  END IF;
  RETURN NEW;
END;
$$;

WITH cur AS (
  SELECT value AS old_value FROM system_setting WHERE key = 'anchor_immediate'
), upd AS (
  UPDATE system_setting s
     SET value = (SELECT jsonb_agg(DISTINCT e ORDER BY e)
                    FROM jsonb_array_elements_text(s.value || '["privacy_request_decision"]'::jsonb) AS e)
   WHERE s.key = 'anchor_immediate'
     AND NOT s.value @> '["privacy_request_decision"]'::jsonb
  RETURNING s.value AS new_value
)
INSERT INTO system_setting_history (setting_key, old_value, new_value, change_note, changed_by_label)
SELECT 'anchor_immediate', cur.old_value, upd.new_value,
       'Migration transaction V011 (T4.C1): privacy_request_decision vào tập bắt buộc ghi mốc tức thời, đề xuất.',
       'migration'
  FROM cur, upd;
