-- =============================================================================
-- Sàn giao dịch đất đai thành phố Cần Thơ — PostgreSQL 16 + PostGIS 3.4
-- db/identity/migrations/V004__access_review.sql
--
-- Task T2.C3, từ báo cáo T2.9 (docs/07 mục 3, bảng "Endpoint màn hình cổng quản trị cần nhưng đặc tả
-- chưa có" mục 3: danh sách các đợt rà soát quyền đã mở, A-08). ĐỀ XUẤT của tài liệu.
--
-- AC-034 (docs/06): rà soát quyền định kỳ, chu kỳ theo system_setting access_review_months; hệ thống
-- hiển thị số tài khoản chưa được rà soát và cho mở đợt rà soát. Trước đây chỉ có
-- officer.last_access_review_at, không lưu được đợt. Bảng access_review lưu mỗi đợt; tài khoản "đã rà
-- soát trong đợt" là tài khoản trong phạm vi đợt có officer.last_access_review_at >= ngày mở đợt,
-- nên không cần bảng dòng con.
-- Phụ thuộc: identity V001, V002.
-- =============================================================================

SET search_path TO identity, common, public;

CREATE TABLE access_review (
  id                    uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  scope_kind            text NOT NULL,
  registry_branch_id    uuid REFERENCES registry_branch(id),
  opened_by             uuid NOT NULL REFERENCES officer(id),
  opened_at             timestamptz NOT NULL DEFAULT now(),
  due_date              date NOT NULL,
  note                  text,
  status                text NOT NULL DEFAULT 'open',
  closed_by             uuid REFERENCES officer(id),
  closed_at             timestamptz,
  created_at            timestamptz NOT NULL DEFAULT now(),
  updated_at            timestamptz NOT NULL DEFAULT now(),
  version               integer NOT NULL DEFAULT 1,
  CONSTRAINT chk_ar_scope CHECK (scope_kind IN ('city', 'branch')
    AND (scope_kind = 'branch') = (registry_branch_id IS NOT NULL)),
  CONSTRAINT chk_ar_status CHECK (status IN ('open', 'closed')),
  CONSTRAINT chk_ar_closed CHECK ((status = 'closed') = (closed_at IS NOT NULL AND closed_by IS NOT NULL)),
  CONSTRAINT chk_ar_due CHECK (due_date >= (opened_at AT TIME ZONE 'Asia/Ho_Chi_Minh')::date)
);
COMMENT ON TABLE access_review IS
  'Dot ra soat quyen dinh ky (AC-034). Tai khoan da ra soat: last_access_review_at >= ngay mo dot (T2.C3, de xuat).';
-- Mỗi phạm vi chỉ một đợt đang mở.
CREATE UNIQUE INDEX uq_access_review_open
  ON access_review (scope_kind, coalesce(registry_branch_id, '00000000-0000-0000-0000-000000000000'::uuid))
  WHERE status = 'open';
CREATE INDEX idx_access_review_opened ON access_review (opened_at DESC);
CREATE TRIGGER trg_set_updated_at BEFORE UPDATE ON access_review
  FOR EACH ROW EXECUTE FUNCTION set_updated_at();

GRANT SELECT, INSERT, UPDATE ON access_review TO svc_identity;

CALL common.transfer_schema_ownership('identity');
