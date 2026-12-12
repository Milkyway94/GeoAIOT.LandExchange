-- =============================================================================
-- Sàn giao dịch đất đai thành phố Cần Thơ — PostgreSQL 16 + PostGIS 3.4
-- db/blockchain/migrations/V004__security_alert_review.sql
--
-- Task T2.C3, từ báo cáo T2.9 (docs/07 mục 3, bảng "Endpoint màn hình cổng quản trị cần nhưng đặc tả
-- chưa có" mục 4: ghi nhận đã xem một cảnh báo bảo mật, A-10, A-16). ĐỀ XUẤT của tài liệu.
--
-- Cảnh báo bảo mật là bản ghi audit_log có action_code thuộc danh mục cảnh báo (docs/09 mục
-- "Danh mục mã cảnh báo và mã thao tác"). audit_log bất biến nên việc "đã xem, đã xử lý" ghi ở bảng
-- riêng, mỗi cảnh báo nhiều nhất một dòng, bản thân dòng cũng bất biến (một quyết định đã ghi thì
-- không sửa). Ghi nhận đã xem KHÔNG xoá, không ẩn cảnh báo và không đổi audit_log.result.
-- Phụ thuộc: blockchain V001, V002.
-- =============================================================================

SET search_path TO blockchain, common, public;

CREATE TABLE security_alert_review (
  id                    uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  audit_log_id          uuid NOT NULL,
  audit_occurred_at     timestamptz NOT NULL,
  reviewed_by           uuid NOT NULL,  -- tham chiếu identity.officer(id), đồng bộ qua sự kiện, không khoá ngoại
  reviewed_at           timestamptz NOT NULL DEFAULT now(),
  outcome               text NOT NULL,
  note                  text NOT NULL,
  created_at            timestamptz NOT NULL DEFAULT now(),
  CONSTRAINT fk_sar_audit FOREIGN KEY (audit_log_id, audit_occurred_at)
    REFERENCES audit_log (id, occurred_at),
  CONSTRAINT uq_sar_audit UNIQUE (audit_log_id),
  -- false_positive: không phải sự cố; handled: đã xử lý (khoá tài khoản, thu hồi phiên...);
  -- escalated: chuyển bộ phận an toàn thông tin.
  CONSTRAINT chk_sar_outcome CHECK (outcome IN ('false_positive', 'handled', 'escalated')),
  CONSTRAINT chk_sar_note CHECK (length(btrim(note)) > 0)
);
COMMENT ON TABLE security_alert_review IS
  'Ghi nhan can bo da xem, da xu ly mot canh bao bao mat (ban ghi audit_log). Bat bien (T2.C3, de xuat).';
CREATE INDEX idx_sar_reviewed ON security_alert_review (reviewed_at DESC);
CREATE TRIGGER trg_security_alert_review_immutable
  BEFORE UPDATE OR DELETE ON security_alert_review
  FOR EACH ROW EXECUTE FUNCTION forbid_update_delete();

GRANT SELECT, INSERT ON security_alert_review TO svc_blockchain;

CALL common.transfer_schema_ownership('blockchain');
