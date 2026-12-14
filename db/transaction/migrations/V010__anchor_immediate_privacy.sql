-- =============================================================================
-- Sàn giao dịch đất đai thành phố Cần Thơ — PostgreSQL 16 + PostGIS 3.4
-- db/transaction/migrations/V010__anchor_immediate_privacy.sql
--
-- Task T4.C0 (gom "Cần sửa hợp đồng" của T4.2 identity). ĐỀ XUẤT của tài liệu, không phải bản chốt.
-- Thêm 'privacy_request_decision' (blockchain V006) vào GIÁ TRỊ của khoá anchor_immediate: quyết định trả
-- lời hoặc từ chối yêu cầu của chủ thể dữ liệu ghi mốc ngay, không chờ lô, vì thời hạn 72 giờ là luật
-- định và công dân cần mã xác minh của chính quyết định đó.
-- CHƯA đưa vào tập tối thiểu mà guard_system_setting giữ: tập đó phải khớp năm nơi (docs/09 mục 9.6,
-- kiem-tra-ghi-moc-tuc-thoi.py), trong đó hai nơi là mã service (services-go/blockchain MandatoryImmediate,
-- libs/dotnet/Gddd.Outbox MandatoryImmediateTypes). Đưa vào tập tối thiểu ở task sau khi hai nơi đó đã sửa.
-- Đây là thêm loại vào lớp tức thời, không phải cờ bật tắt ghi mốc (CLAUDE.md ràng buộc 6).
-- Phụ thuộc: transaction V004, blockchain V006.
-- =============================================================================

SET search_path TO transaction, common, public;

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
       'Migration transaction V010 (T4.C0): thêm privacy_request_decision (quyết định trả lời, từ chối yêu cầu của chủ thể dữ liệu), đề xuất.',
       'migration'
  FROM cur, upd;
