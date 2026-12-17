-- =============================================================================
-- Sàn giao dịch đất đai — PostgreSQL 16 + PostGIS 3.4
-- db/transaction/migrations/V014__history_write_seq.sql
--
-- Task T4.C4 (từ T4.23, T4.24 và báo cáo V4 lần 1). ĐỀ XUẤT của tài liệu, không phải bản chốt.
-- Bốn bảng lịch sử có suy luận "dòng mới nhất" (trạng thái hiện tại của hồ sơ, đề nghị cấu hình đang chờ,
-- phân công hiện hành, văn bản trả lời sau cùng) trước đây sắp xếp theo mốc giờ treo tường (occurred_at,
-- created_at, assigned_at, responded_at). Đồng hồ máy chủ có thể bước lùi (NTP; WSL2 lùi khoảng 2 giây mỗi
-- chu kỳ), nên dòng ghi sau có thể mang mốc sớm hơn dòng ghi trước. T4.23, T4.24 vá ở tầng ứng dụng
-- (WriteOrderClock: mốc mới = max(giờ hiện tại, mốc dòng mới nhất + 1 micro giây)). Migration này thêm khoá
-- thứ tự do CSDL cấp:
--   seq bigint GENERATED ALWAYS AS IDENTITY, NOT NULL, UNIQUE.
-- Quy tắc (docs/03 mục 2.8): "mới nhất" của một khoá (hồ sơ, khoá cấu hình, hồ sơ và vai trò, khiếu nại) là
-- dòng có seq lớn nhất; mốc giờ chỉ để hiển thị. seq cấp lúc INSERT (nextval), không lúc COMMIT, nên service
-- phải khoá dòng cha (transaction_case, system_setting, complaint) bằng SELECT ... FOR UPDATE hoặc khoá lạc
-- quan trên version trước khi INSERT dòng lịch sử, để thứ tự seq trong một khoá trùng thứ tự commit. Giữa các
-- khoá khác nhau seq không phản ánh thứ tự commit; không dùng seq làm con trỏ đọc tăng dần toàn bảng.
-- Dòng có sẵn được đánh seq theo thứ tự mốc giờ cũ (cộng id làm khoá phụ). Cập nhật dòng cũ phải tạm tắt
-- trigger chỉ-INSERT, trigger updated_at, và FORCE ROW LEVEL SECURITY (chủ bảng chịu chính sách khi FORCE)
-- trong giao dịch của migration; bật lại ngay sau đó.
-- Tương thích ngược: service chưa đọc seq vẫn chạy; INSERT không được gửi giá trị cho seq (GENERATED ALWAYS).
-- Phụ thuộc: transaction V001, V002, V005, V007, V012.
-- =============================================================================

SET search_path TO "transaction", common, public;

-- 1. Thêm cột, đánh số dòng có sẵn theo thứ tự cũ ----------------------------------
ALTER TABLE case_state_history     ADD COLUMN seq bigint;
ALTER TABLE system_setting_history ADD COLUMN seq bigint;
ALTER TABLE case_assignment        ADD COLUMN seq bigint;
ALTER TABLE complaint_response     ADD COLUMN seq bigint;

ALTER TABLE case_state_history NO FORCE ROW LEVEL SECURITY;
ALTER TABLE case_assignment    NO FORCE ROW LEVEL SECURITY;
ALTER TABLE complaint_response NO FORCE ROW LEVEL SECURITY;
ALTER TABLE case_state_history     DISABLE TRIGGER trg_case_state_history_immutable;
ALTER TABLE system_setting_history DISABLE TRIGGER trg_setting_history_immutable;
ALTER TABLE case_assignment        DISABLE TRIGGER trg_set_updated_at;
ALTER TABLE complaint_response     DISABLE TRIGGER trg_set_updated_at;

UPDATE case_state_history h SET seq = o.rn
  FROM (SELECT id, row_number() OVER (ORDER BY occurred_at, created_at, id) AS rn FROM case_state_history) o
 WHERE o.id = h.id;
UPDATE system_setting_history h SET seq = o.rn
  FROM (SELECT id, row_number() OVER (ORDER BY created_at, id) AS rn FROM system_setting_history) o
 WHERE o.id = h.id;
UPDATE case_assignment h SET seq = o.rn
  FROM (SELECT id, row_number() OVER (ORDER BY assigned_at, created_at, id) AS rn FROM case_assignment) o
 WHERE o.id = h.id;
UPDATE complaint_response h SET seq = o.rn
  FROM (SELECT id, row_number() OVER (ORDER BY responded_at, created_at, id) AS rn FROM complaint_response) o
 WHERE o.id = h.id;

ALTER TABLE case_state_history     ENABLE TRIGGER trg_case_state_history_immutable;
ALTER TABLE system_setting_history ENABLE TRIGGER trg_setting_history_immutable;
ALTER TABLE case_assignment        ENABLE TRIGGER trg_set_updated_at;
ALTER TABLE complaint_response     ENABLE TRIGGER trg_set_updated_at;
ALTER TABLE case_state_history FORCE ROW LEVEL SECURITY;
ALTER TABLE case_assignment    FORCE ROW LEVEL SECURITY;
ALTER TABLE complaint_response FORCE ROW LEVEL SECURITY;

-- 2. Chuyển thành cột định danh do CSDL cấp, tiếp số sau dòng lớn nhất ----------------
DO $$
DECLARE
  t text;
  top bigint;
BEGIN
  FOREACH t IN ARRAY ARRAY['case_state_history', 'system_setting_history', 'case_assignment', 'complaint_response']
  LOOP
    EXECUTE format('ALTER TABLE "transaction".%I ALTER COLUMN seq SET NOT NULL', t);
    EXECUTE format('ALTER TABLE "transaction".%I ALTER COLUMN seq ADD GENERATED ALWAYS AS IDENTITY', t);
    EXECUTE format('SELECT max(seq) FROM "transaction".%I', t) INTO top;
    IF top IS NULL THEN
      PERFORM setval(pg_get_serial_sequence(format('"transaction".%I', t), 'seq'), 1, false);
    ELSE
      PERFORM setval(pg_get_serial_sequence(format('"transaction".%I', t), 'seq'), top, true);
    END IF;
  END LOOP;
END;
$$;

ALTER TABLE case_state_history     ADD CONSTRAINT uq_csh_seq UNIQUE (seq);
ALTER TABLE system_setting_history ADD CONSTRAINT uq_ssh_seq UNIQUE (seq);
ALTER TABLE case_assignment        ADD CONSTRAINT uq_ca_seq  UNIQUE (seq);
ALTER TABLE complaint_response     ADD CONSTRAINT uq_cr_seq  UNIQUE (seq);

-- Chỉ mục cho "dòng mới nhất của một khoá".
CREATE INDEX idx_csh_case_seq     ON case_state_history (case_id, seq DESC);
CREATE INDEX idx_ssh_key_seq      ON system_setting_history (setting_key, seq DESC);
CREATE INDEX idx_ca_case_role_seq ON case_assignment (case_id, role_code, seq DESC);
CREATE INDEX idx_cr_complaint_seq ON complaint_response (complaint_id, seq DESC);

COMMENT ON COLUMN case_state_history.seq IS
  'Thứ tự ghi do CSDL cấp (T4.C4, đề xuất). Dòng mới nhất của hồ sơ là seq lớn nhất; occurred_at chỉ để hiển thị.';
COMMENT ON COLUMN system_setting_history.seq IS
  'Thứ tự ghi do CSDL cấp (T4.C4, đề xuất). Đề nghị đang chờ, giá trị mới nhất của khoá xét theo seq, không theo created_at.';
COMMENT ON COLUMN case_assignment.seq IS
  'Thứ tự ghi do CSDL cấp (T4.C4, đề xuất). Phân công mới nhất của (case_id, role_code) là seq lớn nhất.';
COMMENT ON COLUMN complaint_response.seq IS
  'Thứ tự ghi do CSDL cấp (T4.C4, đề xuất). Văn bản trả lời sau cùng của khiếu nại là seq lớn nhất.';

CALL common.transfer_schema_ownership('transaction');
