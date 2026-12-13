-- =============================================================================
-- Sàn giao dịch đất đai thành phố Cần Thơ — PostgreSQL 16 + PostGIS 3.4
-- db/document/migrations/V004__officer_signature_verification.sql
--
-- Task T2.C8 (gom "Cần sửa hợp đồng" của T2.5d). ĐỀ XUẤT của tài liệu, không phải bản chốt.
--
-- Chỗ lưu chuỗi JCS của đối tượng được ký (docs/09 mục 9.4a cột "Lưu", mục 9.3 nguyên tắc 2; proto
-- DocumentService.VerifySignature, VerifySignatureRequest.signed_object). Trước T2.C8 schema document không có
-- bảng hay cột cho bản ghi kiểm chữ ký số cá nhân của cán bộ, nên document-service không lưu bền được chuỗi
-- JCS (CẦN CHỐT: T2.5d-JCS-STORAGE). Không ghi vào audit_log.details vì thân yêu cầu có thể chứa dữ liệu cá
-- nhân (docs/09 mục 9.4).
--
-- Chọn bảng trong CSDL (phương án a), không chọn kho đối tượng (phương án b): bản ghi nhỏ (vài KB), phải tra
-- được theo signature_id, người ký và đối tượng; giữ được tính bất biến và chính sách hàng ở tầng CSDL như các
-- bảng nhật ký khác; kho đối tượng phải thêm khoá, siêu dữ liệu và lịch tiêu huỷ riêng.
--
-- Lưu MỌI lần kiểm có đối tượng được ký và đi tới kết luận, hợp lệ và không hợp lệ (kể cả digest_mismatch):
-- lần kiểm không hợp lệ là dấu vết của chữ ký giả hoặc client tính sai, cần cho điều tra an toàn thông tin.
-- Không lưu: yêu cầu sai đầu vào (INVALID_ARGUMENT, chưa kiểm), lần kiểm không có kết luận (UNAVAILABLE khi
-- OCSP, CRL không phản hồi), và yêu cầu không gửi signed_object (không có chuỗi JCS để lưu).
-- Bảng bất biến (forbid_update_delete); svc_document chỉ SELECT, INSERT. Thời hạn lưu: CẦN CHỐT CC-188
-- (docs/12); tới khi chốt không tiêu huỷ tự động.
-- Phụ thuộc: common V001 (forbid_update_delete), V002 (hàm ngữ cảnh phiên), document V002.
-- =============================================================================

SET search_path TO document, common, public;

CREATE TABLE officer_signature_verification (
  id                        uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  signature_id              text NOT NULL,
  certificate_serial        text NOT NULL,
  officer_id                uuid NOT NULL,   -- identity.officer(id), khác schema, không khoá ngoại
  action_code               text NOT NULL,
  target_type               text NOT NULL,
  target_id                 text NOT NULL,
  target_version            text,
  signed_digest             bytea NOT NULL,
  canonical_json            bytea NOT NULL,
  canonical_sha256          bytea NOT NULL,
  canonicalization_version  text NOT NULL DEFAULT 'jcs-v1',
  is_valid                  boolean NOT NULL,
  failure_reason            text,
  evidence                  jsonb NOT NULL DEFAULT '{}'::jsonb,
  signed_at                 timestamptz,
  checked_at                timestamptz NOT NULL DEFAULT now(),
  CONSTRAINT chk_osv_refs CHECK (
    length(btrim(signature_id)) > 0 AND length(btrim(certificate_serial)) > 0
    AND length(btrim(action_code)) > 0 AND length(btrim(target_type)) > 0 AND length(btrim(target_id)) > 0),
  CONSTRAINT chk_osv_target_version CHECK (target_version IS NULL OR target_version ~ '^(0|[1-9][0-9]*)$'),
  CONSTRAINT chk_osv_digest CHECK (octet_length(signed_digest) = 32 AND octet_length(canonical_sha256) = 32),
  CONSTRAINT chk_osv_canonical_hash CHECK (canonical_sha256 = sha256(canonical_json)),
  CONSTRAINT chk_osv_version CHECK (canonicalization_version IN ('jcs-v1')),
  CONSTRAINT chk_osv_result CHECK (
    (is_valid AND failure_reason IS NULL AND canonical_sha256 = signed_digest)
    OR (NOT is_valid AND failure_reason IS NOT NULL AND length(btrim(failure_reason)) > 0)),
  CONSTRAINT chk_osv_evidence CHECK (jsonb_typeof(evidence) = 'object')
);
COMMENT ON TABLE officer_signature_verification IS
  'Moi lan kiem chu ky so ca nhan cua can bo co doi tuong duoc ky (docs/09 muc 9.4a), hop le va khong hop le. Bat bien (T2.C8, de xuat).';
COMMENT ON COLUMN officer_signature_verification.canonical_json IS
  'Chuoi byte JCS (RFC 8785) cua doi tuong duoc ky; co the chua du lieu ca nhan cua than yeu cau.';
COMMENT ON COLUMN officer_signature_verification.evidence IS
  'Bang chung kiem: chuoi chung thu, phan hoi OCSP hoac CRL, ket qua tung buoc (docs/05 muc 5.16).';

CREATE INDEX idx_osv_signature ON officer_signature_verification (signature_id);
CREATE INDEX idx_osv_officer ON officer_signature_verification (officer_id, checked_at DESC);
CREATE INDEX idx_osv_target ON officer_signature_verification (target_type, target_id, checked_at DESC);

CREATE TRIGGER trg_osv_immutable
  BEFORE UPDATE OR DELETE ON officer_signature_verification
  FOR EACH ROW EXECUTE FUNCTION forbid_update_delete();

GRANT SELECT, INSERT ON officer_signature_verification TO svc_document;

-- Chính sách hàng: chuỗi JCS là nội dung thao tác nghiệp vụ (ràng buộc 9: quản trị hệ thống không đọc).
ALTER TABLE officer_signature_verification ENABLE ROW LEVEL SECURITY;
ALTER TABLE officer_signature_verification FORCE ROW LEVEL SECURITY;

-- Ghi: tiến trình nền, hoặc phiên của chính cán bộ ký (không ghi thay người khác).
CREATE POLICY p_osv_insert ON officer_signature_verification FOR INSERT
  WITH CHECK (common.app_actor_kind() = 'system'
              OR (common.app_actor_kind() = 'officer' AND officer_id = common.app_actor_id()));

-- Đọc: tiến trình nền và cán bộ được xem nội dung hồ sơ (loại system_admin qua app_scope_reader).
CREATE POLICY p_osv_read ON officer_signature_verification FOR SELECT
  USING (common.app_actor_kind() = 'system' OR common.app_content_reader());

CALL common.transfer_schema_ownership('document');
