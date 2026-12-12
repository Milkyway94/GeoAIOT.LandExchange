-- =============================================================================
-- Sàn giao dịch đất đai thành phố Cần Thơ — PostgreSQL 16 + PostGIS 3.4
-- db/document/migrations/V003__version_head_withdraw.sql
--
-- Task T2.C2, từ báo cáo T2.5. Mục 1 sửa lỗi; mục 2 là ĐỀ XUẤT của tài liệu, không phải bản chốt.
--
-- 1. Sửa lỗi: chính sách p_case_document_citizen chỉ cho công dân thấy tệp chính mình tải. Khi hai
--    bên của cùng hồ sơ tải cùng loại giấy tờ, bên sau không thấy bản của bên trước, tính
--    version_no = 1 và vấp uq_case_document_version (409 mãi mãi, QT-C10 không chạy được).
--    Hai cách đã cân nhắc:
--      (a) chính sách đọc thêm cho mọi bên của hồ sơ: phải biết ai là bên của hồ sơ, mà bảng bên
--          (transaction.case_party) thuộc schema khác, document-service không được đọc (ADR-001
--          hệ quả 1); và chính sách đọc theo dòng mở cả nội dung (file_name, sha256, storage_key,
--          signature_info) của bản bên kia tải, rộng hơn mức cần.
--      (b) hàm SECURITY DEFINER chỉ trả "đầu" của chuỗi phiên bản theo (case_id, document_type_code):
--          mã và số phiên bản của bản mới nhất, số phiên bản kế tiếp. Không trả cột nội dung nào.
--    Chọn (b). Hàm chủ là gddd_integrity (BYPASSRLS, như các hàm kiểm ràng buộc liên dòng), được
--    SELECT đúng bốn cột id, case_id, document_type_code, version_no; chỉ svc_document được EXECUTE;
--    phiên phải có ngữ cảnh (app.actor_kind là officer, citizen hoặc system), không có thì lỗi.
--    Điều lộ ra cho công dân: một loại giấy tờ của hồ sơ mình đã có bao nhiêu phiên bản và mã bản
--    mới nhất (để đặt supersedes_id). Quyền tải lên hồ sơ (là bên của hồ sơ) vẫn do
--    document-service kiểm qua transaction-service trước khi gọi hàm.
--    Bản đã rút (mục 2) vẫn tính vào chuỗi phiên bản: số phiên bản không bao giờ dùng lại.
-- 2. Rút giấy tờ (DELETE /cases/{id}/documents/{doc_id}): không xoá dòng (svc_document không có
--    DELETE; giấy tờ đã tải là dữ liệu hồ sơ có thời hạn lưu trữ), mà đặt withdrawn_at,
--    withdrawn_by_citizen_id. Đã rút thì không bỏ rút, không đổi người rút (trigger). Tệp trên
--    MinIO giữ nguyên tới khi tiêu huỷ theo retention_due_item. svc_document đã có UPDATE mức bảng
--    trên case_document từ V002, không cấp thêm; chính sách p_case_document_citizen cho công dân
--    chỉ rút được tệp của chính mình.
-- Cột admin_unit_code cho lọc địa bàn ở tầng cơ sở dữ liệu KHÔNG thêm: CẦN CHỐT T1.C1-DOC-SCOPE,
-- CC-151 (docs/12).
-- Phụ thuộc: common V002, document V002.
-- =============================================================================

SET search_path TO document, common, public;

-- 1. Đầu chuỗi phiên bản --------------------------------------------------------
GRANT USAGE ON SCHEMA document TO gddd_integrity;
GRANT SELECT (id, case_id, document_type_code, version_no) ON case_document TO gddd_integrity;

CREATE OR REPLACE FUNCTION case_document_version_head(p_case_id uuid, p_document_type_code text)
RETURNS TABLE (latest_id uuid, latest_version_no integer, next_version_no integer)
LANGUAGE plpgsql
STABLE
SECURITY DEFINER
SET search_path = document, common, pg_catalog
AS $$
BEGIN
  IF common.app_actor_kind() IS NULL OR common.app_actor_kind() = 'public' THEN
    RAISE EXCEPTION 'case_document_version_head: phiên không có ngữ cảnh người gọi'
      USING ERRCODE = 'insufficient_privilege';
  END IF;
  IF p_case_id IS NULL OR p_document_type_code IS NULL THEN
    RAISE EXCEPTION 'case_document_version_head: thiếu case_id hoặc document_type_code';
  END IF;
  RETURN QUERY
    SELECT h.id, h.version_no, coalesce(h.version_no, 0) + 1
      FROM (SELECT NULL::uuid AS id, NULL::integer AS version_no) z
      LEFT JOIN LATERAL (
        SELECT d.id, d.version_no
          FROM case_document d
         WHERE d.case_id = p_case_id AND d.document_type_code = p_document_type_code
         ORDER BY d.version_no DESC
         LIMIT 1) h ON true;
END;
$$;
COMMENT ON FUNCTION case_document_version_head(uuid, text) IS
  'Đầu chuỗi phiên bản giấy tờ theo (case_id, document_type_code), không lọc theo người tải: mã, số phiên bản bản mới nhất '
  '(NULL khi chưa có) và số phiên bản kế tiếp. Không trả cột nội dung. Chủ gddd_integrity, chỉ svc_document gọi (T2.C2).';
ALTER FUNCTION case_document_version_head(uuid, text) OWNER TO gddd_integrity;
REVOKE ALL ON FUNCTION case_document_version_head(uuid, text) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION case_document_version_head(uuid, text) TO svc_document;

-- 2. Rút giấy tờ ------------------------------------------------------------------
ALTER TABLE case_document ADD COLUMN IF NOT EXISTS withdrawn_at timestamptz;
ALTER TABLE case_document ADD COLUMN IF NOT EXISTS withdrawn_by_citizen_id uuid;  -- tham chiếu identity.citizen(id), đồng bộ qua sự kiện, không khoá ngoại
ALTER TABLE case_document ADD CONSTRAINT chk_doc_withdrawn CHECK (
  (withdrawn_at IS NULL) = (withdrawn_by_citizen_id IS NULL));
COMMENT ON COLUMN case_document.withdrawn_at IS
  'Thời điểm công dân rút giấy tờ (DELETE /cases/{id}/documents/{doc_id}); dòng và tệp giữ lại (T2.C2, đề xuất).';
COMMENT ON COLUMN case_document.withdrawn_by_citizen_id IS
  'Công dân rút giấy tờ; trigger trg_case_document_withdrawn chặn bỏ rút và đổi người rút.';

CREATE OR REPLACE FUNCTION guard_case_document_withdrawn() RETURNS trigger
LANGUAGE plpgsql AS $$
BEGIN
  IF OLD.withdrawn_at IS NOT NULL
     AND (NEW.withdrawn_at IS DISTINCT FROM OLD.withdrawn_at
          OR NEW.withdrawn_by_citizen_id IS DISTINCT FROM OLD.withdrawn_by_citizen_id) THEN
    RAISE EXCEPTION 'Giấy tờ % đã rút: không bỏ rút, không đổi người rút', OLD.id
      USING ERRCODE = 'check_violation';
  END IF;
  RETURN NEW;
END;
$$;
CREATE TRIGGER trg_case_document_withdrawn BEFORE UPDATE OF withdrawn_at, withdrawn_by_citizen_id
  ON case_document FOR EACH ROW EXECUTE FUNCTION guard_case_document_withdrawn();

CREATE INDEX IF NOT EXISTS idx_case_doc_active ON case_document (case_id, document_type_code, version_no DESC)
  WHERE withdrawn_at IS NULL;

CALL common.transfer_schema_ownership('document');
