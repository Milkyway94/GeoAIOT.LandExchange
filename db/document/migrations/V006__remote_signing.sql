-- =============================================================================
-- Sàn giao dịch đất đai thành phố Cần Thơ — PostgreSQL 16 + PostGIS 3.4
-- db/document/migrations/V006__remote_signing.sql
--
-- Task T2.C11, từ báo cáo V2 lần 2 (lỗi chặn L4, L5). ĐỀ XUẤT của tài liệu, không phải bản chốt:
-- CC-169 (hình thức ký, đường lấy signature_id), CC-176 (gắn chứng thư với cán bộ), CC-189 (chữ ký của công
-- dân) vẫn mở; tài liệu đang áp đề xuất mặc định "ký từ xa qua nhà cung cấp dịch vụ chứng thực" (docs/05 mục
-- 5.16, docs/04 mục 3.6a, docs/09 mục 9.3).
--
-- Hai bảng:
--   1. signer_certificate_binding — gắn tài khoản cán bộ (identity.officer.id) với một chứng thư cá nhân ở nhà
--      cung cấp ký từ xa (định danh người ký ở nhà cung cấp, số sê-ri, tổ chức cấp, chủ thể, hiệu lực). Quản
--      trị hệ thống khai (quyền user.manage), có nhật ký kiểm toán; không khai cho chính mình. Thay cách gắn cũ
--      của T2.5b (UID trong chứng thư bằng officer.id, hoặc cấu hình Signatures:SignerBindings), cách đó không
--      dùng được trên Compose (báo cáo V2 lần 2, L4) và không để lại dấu vết ai gắn. Một chứng thư chỉ gắn với
--      một cán bộ tại một thời điểm. Chỉ một chuyển trạng thái: active -> revoked; không xoá.
--   2. signing_request — một yêu cầu ký từ xa: đối tượng được ký dạng JCS (docs/09 mục 9.4a), mã băm, mã yêu
--      cầu ở nhà cung cấp, trạng thái (pending, signed, rejected, expired), signature_id và số sê-ri khi đã ký.
--      Bất biến sau khi kết thúc: chỉ một chuyển pending -> trạng thái cuối. Một người ký chỉ có một yêu cầu
--      pending cho cùng một mã băm (gửi lại trả yêu cầu đang chờ, không đẩy hai lời mời ký xuống thiết bị).
--
-- Ràng buộc 9: hai bảng không chứa nội dung hồ sơ có thể đọc bởi quản trị hệ thống, trừ bảng gắn chứng thư
-- (dữ liệu tài khoản cán bộ, không phải hồ sơ nghiệp vụ). signing_request.canonical_json có thể chứa thân yêu
-- cầu nghiệp vụ, nên chỉ chính người ký và tiến trình nền đọc được.
-- Thời hạn lưu hai bảng: như CC-188 (docs/12); tới khi chốt không tiêu huỷ tự động.
-- Trigger tách theo sự kiện (UPDATE riêng, DELETE riêng).
-- Phụ thuộc: common V001 (forbid_update_delete), V002 (hàm ngữ cảnh phiên), document V002.
-- =============================================================================

SET search_path TO document, common, public;

-- -----------------------------------------------------------------------------
-- 1. Gắn chứng thư cá nhân với tài khoản cán bộ
-- -----------------------------------------------------------------------------
CREATE TABLE signer_certificate_binding (
  id                      uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  officer_id              uuid NOT NULL,   -- identity.officer(id), khác schema, không khoá ngoại
  provider_code           text NOT NULL,
  provider_signer_ref     text NOT NULL,
  certificate_serial      text NOT NULL,
  certificate_issuer      text NOT NULL,
  certificate_subject     text NOT NULL,
  certificate_valid_from  timestamptz NOT NULL,
  certificate_valid_to    timestamptz NOT NULL,
  status                  text NOT NULL DEFAULT 'active',
  declared_by             uuid NOT NULL,   -- identity.officer(id) của quản trị hệ thống khai
  declared_at             timestamptz NOT NULL DEFAULT now(),
  declare_reason          text NOT NULL,
  revoked_by              uuid,
  revoked_at              timestamptz,
  revoke_reason           text,
  version                 integer NOT NULL DEFAULT 1,
  CONSTRAINT chk_scb_provider_code CHECK (provider_code ~ '^[a-z][a-z0-9_]*$'),
  CONSTRAINT chk_scb_refs CHECK (
    length(btrim(provider_signer_ref)) > 0 AND length(btrim(certificate_issuer)) > 0
    AND length(btrim(certificate_subject)) > 0 AND length(btrim(declare_reason)) > 0),
  -- Số sê-ri dạng chuẩn: chữ thường hệ 16, không dấu ':', không số 0 đứng đầu (cùng cách so của document-service).
  CONSTRAINT chk_scb_serial CHECK (certificate_serial ~ '^(0|[1-9a-f][0-9a-f]*)$'),
  CONSTRAINT chk_scb_validity CHECK (certificate_valid_to > certificate_valid_from),
  CONSTRAINT chk_scb_status CHECK (status IN ('active', 'revoked')),
  CONSTRAINT chk_scb_revocation CHECK (
    (status = 'active' AND revoked_by IS NULL AND revoked_at IS NULL AND revoke_reason IS NULL)
    OR (status = 'revoked' AND revoked_by IS NOT NULL AND revoked_at IS NOT NULL
        AND revoke_reason IS NOT NULL AND length(btrim(revoke_reason)) > 0)),
  -- Không tự gắn chứng thư cho chính mình (tách người khai và người dùng chứng thư, như AC-006).
  CONSTRAINT chk_scb_not_self_declared CHECK (declared_by <> officer_id),
  CONSTRAINT chk_scb_version CHECK (version >= 1)
);
COMMENT ON TABLE signer_certificate_binding IS
  'Gan tai khoan can bo voi chung thu ca nhan o nha cung cap ky tu xa (T2.C11, de xuat; CC-176 con mo). Chi active -> revoked, khong xoa.';
COMMENT ON COLUMN signer_certificate_binding.provider_signer_ref IS
  'Dinh danh nguoi ky o nha cung cap (tai khoan ky tu xa; gia lap infra/mocks/ca: key_id). Khong phai bi mat.';
COMMENT ON COLUMN signer_certificate_binding.certificate_serial IS
  'So se-ri chung thu dang chuan: chu thuong he 16, khong dau hai cham, khong so 0 dung dau.';

-- Một chứng thư (theo tổ chức cấp và số sê-ri) chỉ gắn với một cán bộ tại một thời điểm.
CREATE UNIQUE INDEX uq_scb_active_certificate
  ON signer_certificate_binding (certificate_issuer, certificate_serial) WHERE status = 'active';
-- Một tài khoản ký ở nhà cung cấp chỉ gắn với một cán bộ tại một thời điểm.
CREATE UNIQUE INDEX uq_scb_active_provider_ref
  ON signer_certificate_binding (provider_code, provider_signer_ref) WHERE status = 'active';
CREATE INDEX idx_scb_officer ON signer_certificate_binding (officer_id, status);

-- Chỉ một chuyển trạng thái: active -> revoked, tăng version đúng 1, mọi cột khác giữ nguyên.
CREATE OR REPLACE FUNCTION guard_signer_binding_update() RETURNS trigger
LANGUAGE plpgsql AS $$
DECLARE
  mutable constant text[] := ARRAY['status', 'revoked_by', 'revoked_at', 'revoke_reason', 'version'];
BEGIN
  IF OLD.status <> 'active' OR NEW.status <> 'revoked' THEN
    RAISE EXCEPTION 'signer_certificate_binding: chi cho chuyen active -> revoked'
      USING ERRCODE = 'restrict_violation';
  END IF;
  IF NEW.version <> OLD.version + 1 THEN
    RAISE EXCEPTION 'signer_certificate_binding: version phai tang dung 1'
      USING ERRCODE = 'restrict_violation';
  END IF;
  IF (to_jsonb(OLD) - mutable) IS DISTINCT FROM (to_jsonb(NEW) - mutable) THEN
    RAISE EXCEPTION 'signer_certificate_binding: chi sua duoc cot thu hoi'
      USING ERRCODE = 'restrict_violation';
  END IF;
  RETURN NEW;
END;
$$;

CREATE TRIGGER trg_scb_update
  BEFORE UPDATE ON signer_certificate_binding
  FOR EACH ROW EXECUTE FUNCTION guard_signer_binding_update();
CREATE TRIGGER trg_scb_no_delete
  BEFORE DELETE ON signer_certificate_binding
  FOR EACH ROW EXECUTE FUNCTION forbid_update_delete();

-- -----------------------------------------------------------------------------
-- 2. Yêu cầu ký từ xa
-- -----------------------------------------------------------------------------
CREATE TABLE signing_request (
  id                        uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  officer_id                uuid,   -- identity.officer(id), khác schema, không khoá ngoại
  citizen_id                uuid,   -- identity.citizen(id), khác schema, không khoá ngoại
  binding_id                uuid REFERENCES signer_certificate_binding(id),
  provider_code             text NOT NULL,
  provider_request_ref      text NOT NULL,
  action_code               text NOT NULL,
  target_type               text NOT NULL,
  target_id                 text NOT NULL,
  target_version            text,
  canonical_json            bytea NOT NULL,
  signed_digest             bytea NOT NULL,
  canonicalization_version  text NOT NULL DEFAULT 'jcs-v1',
  display_text              text,
  status                    text NOT NULL DEFAULT 'pending',
  status_reason             text,
  signature_id              text,
  certificate_serial        text,
  signed_at                 timestamptz,
  expires_at                timestamptz NOT NULL,
  created_at                timestamptz NOT NULL DEFAULT now(),
  completed_at              timestamptz,
  version                   integer NOT NULL DEFAULT 1,
  CONSTRAINT chk_sr_signer CHECK (num_nonnulls(officer_id, citizen_id) = 1),
  -- Cán bộ ký bằng chứng thư đã gắn; công dân không có bảng gắn (CC-189: đối chiếu số định danh).
  CONSTRAINT chk_sr_binding CHECK ((officer_id IS NOT NULL) = (binding_id IS NOT NULL)),
  CONSTRAINT chk_sr_provider_code CHECK (provider_code ~ '^[a-z][a-z0-9_]*$'),
  CONSTRAINT chk_sr_refs CHECK (
    length(btrim(provider_request_ref)) > 0 AND length(btrim(action_code)) > 0
    AND length(btrim(target_type)) > 0 AND length(btrim(target_id)) > 0),
  CONSTRAINT chk_sr_target_version CHECK (target_version IS NULL OR target_version ~ '^(0|[1-9][0-9]*)$'),
  CONSTRAINT chk_sr_digest CHECK (octet_length(signed_digest) = 32 AND signed_digest = sha256(canonical_json)),
  CONSTRAINT chk_sr_canonicalization CHECK (canonicalization_version IN ('jcs-v1')),
  CONSTRAINT chk_sr_display_text CHECK (display_text IS NULL OR char_length(btrim(display_text)) BETWEEN 1 AND 200),
  CONSTRAINT chk_sr_status CHECK (status IN ('pending', 'signed', 'rejected', 'expired')),
  CONSTRAINT chk_sr_status_reason CHECK (status_reason IS NULL OR status_reason ~ '^[a-z][a-z0-9_]*$'),
  CONSTRAINT chk_sr_serial CHECK (certificate_serial IS NULL OR certificate_serial ~ '^(0|[1-9a-f][0-9a-f]*)$'),
  CONSTRAINT chk_sr_outcome CHECK (
    (status = 'pending' AND signature_id IS NULL AND certificate_serial IS NULL AND signed_at IS NULL
       AND completed_at IS NULL AND status_reason IS NULL)
    OR (status = 'signed' AND signature_id IS NOT NULL AND length(btrim(signature_id)) > 0
       AND certificate_serial IS NOT NULL AND completed_at IS NOT NULL AND status_reason IS NULL)
    OR (status IN ('rejected', 'expired') AND signature_id IS NULL AND certificate_serial IS NULL
       AND signed_at IS NULL AND completed_at IS NOT NULL AND status_reason IS NOT NULL)),
  CONSTRAINT chk_sr_expiry CHECK (expires_at > created_at),
  CONSTRAINT chk_sr_version CHECK (version >= 1)
);
COMMENT ON TABLE signing_request IS
  'Yeu cau ky tu xa qua nha cung cap (T2.C11, de xuat; CC-169 con mo). Bat bien sau khi ket thuc: chi pending -> signed, rejected, expired.';
COMMENT ON COLUMN signing_request.canonical_json IS
  'Chuoi byte JCS (RFC 8785) cua doi tuong duoc ky (docs/09 muc 9.4a); co the chua du lieu ca nhan cua than yeu cau.';
COMMENT ON COLUMN signing_request.display_text IS
  'Cau ngan hien tren thiet bi cua nguoi ky (toi da 200 ky tu); khong chua du lieu ca nhan.';

CREATE UNIQUE INDEX uq_sr_provider_request ON signing_request (provider_code, provider_request_ref);
-- Một người ký chỉ có một yêu cầu đang chờ cho cùng một mã băm.
CREATE UNIQUE INDEX uq_sr_pending_digest
  ON signing_request ((coalesce(officer_id, citizen_id)), signed_digest) WHERE status = 'pending';
CREATE INDEX idx_sr_officer ON signing_request (officer_id, created_at DESC) WHERE officer_id IS NOT NULL;
CREATE INDEX idx_sr_citizen ON signing_request (citizen_id, created_at DESC) WHERE citizen_id IS NOT NULL;
CREATE INDEX idx_sr_signature ON signing_request (signature_id) WHERE signature_id IS NOT NULL;
CREATE INDEX idx_sr_pending_expiry ON signing_request (expires_at) WHERE status = 'pending';

-- Chỉ một chuyển: pending -> trạng thái cuối; chỉ sửa cột kết quả, version tăng đúng 1.
CREATE OR REPLACE FUNCTION guard_signing_request_update() RETURNS trigger
LANGUAGE plpgsql AS $$
DECLARE
  mutable constant text[] := ARRAY['status', 'status_reason', 'signature_id', 'certificate_serial',
                                   'signed_at', 'completed_at', 'version'];
BEGIN
  IF OLD.status <> 'pending' OR NEW.status = 'pending' THEN
    RAISE EXCEPTION 'signing_request: chi cho chuyen pending -> signed, rejected, expired'
      USING ERRCODE = 'restrict_violation';
  END IF;
  IF NEW.version <> OLD.version + 1 THEN
    RAISE EXCEPTION 'signing_request: version phai tang dung 1'
      USING ERRCODE = 'restrict_violation';
  END IF;
  IF (to_jsonb(OLD) - mutable) IS DISTINCT FROM (to_jsonb(NEW) - mutable) THEN
    RAISE EXCEPTION 'signing_request: chi sua duoc cot ket qua'
      USING ERRCODE = 'restrict_violation';
  END IF;
  RETURN NEW;
END;
$$;

CREATE TRIGGER trg_sr_update
  BEFORE UPDATE ON signing_request
  FOR EACH ROW EXECUTE FUNCTION guard_signing_request_update();
CREATE TRIGGER trg_sr_no_delete
  BEFORE DELETE ON signing_request
  FOR EACH ROW EXECUTE FUNCTION forbid_update_delete();

-- -----------------------------------------------------------------------------
-- 3. Quyền và chính sách hàng
-- -----------------------------------------------------------------------------
GRANT SELECT, INSERT, UPDATE ON signer_certificate_binding, signing_request TO svc_document;

ALTER TABLE signer_certificate_binding ENABLE ROW LEVEL SECURITY;
ALTER TABLE signer_certificate_binding FORCE ROW LEVEL SECURITY;

-- Đọc: tiến trình nền; cán bộ đọc gắn của chính mình (kiểm chữ ký chạy dưới phiên người ký); quản trị hệ
-- thống đọc mọi dòng (dữ liệu tài khoản cán bộ, không phải hồ sơ nghiệp vụ; service kiểm user.manage).
CREATE POLICY p_scb_read ON signer_certificate_binding FOR SELECT
  USING (common.app_actor_kind() = 'system'
         OR (common.app_actor_kind() = 'officer'
             AND (officer_id = common.app_actor_id() OR 'system_admin' = ANY (common.app_roles()))));

-- Khai: chỉ phiên quản trị hệ thống, người khai là chính phiên đó. Tiến trình nền không khai được.
CREATE POLICY p_scb_insert ON signer_certificate_binding FOR INSERT
  WITH CHECK (common.app_actor_kind() = 'officer' AND 'system_admin' = ANY (common.app_roles())
              AND declared_by = common.app_actor_id());

-- Thu hồi: quản trị hệ thống (người thu hồi là chính phiên đó), hoặc tiến trình nền (ví dụ tài khoản cán bộ
-- bị thu hồi; revoked_by là người thu hồi tài khoản).
CREATE POLICY p_scb_update ON signer_certificate_binding FOR UPDATE
  USING (common.app_actor_kind() = 'system'
         OR (common.app_actor_kind() = 'officer' AND 'system_admin' = ANY (common.app_roles())))
  WITH CHECK (common.app_actor_kind() = 'system'
              OR (common.app_actor_kind() = 'officer' AND 'system_admin' = ANY (common.app_roles())
                  AND revoked_by = common.app_actor_id()));

ALTER TABLE signing_request ENABLE ROW LEVEL SECURITY;
ALTER TABLE signing_request FORCE ROW LEVEL SECURITY;

-- Đọc, tạo, cập nhật kết quả: tiến trình nền, hoặc chính người ký (cán bộ hay công dân). Quản trị hệ thống
-- không đọc yêu cầu ký của người khác (ràng buộc 9: canonical_json là nội dung thao tác nghiệp vụ).
CREATE POLICY p_sr_read ON signing_request FOR SELECT
  USING (common.app_actor_kind() = 'system'
         OR (common.app_actor_kind() = 'officer' AND officer_id = common.app_actor_id())
         OR (common.app_actor_kind() = 'citizen' AND citizen_id = common.app_actor_id()));
CREATE POLICY p_sr_insert ON signing_request FOR INSERT
  WITH CHECK (common.app_actor_kind() = 'system'
              OR (common.app_actor_kind() = 'officer' AND officer_id = common.app_actor_id() AND citizen_id IS NULL)
              OR (common.app_actor_kind() = 'citizen' AND citizen_id = common.app_actor_id() AND officer_id IS NULL));
CREATE POLICY p_sr_update ON signing_request FOR UPDATE
  USING (common.app_actor_kind() = 'system'
         OR (common.app_actor_kind() = 'officer' AND officer_id = common.app_actor_id())
         OR (common.app_actor_kind() = 'citizen' AND citizen_id = common.app_actor_id()))
  WITH CHECK (common.app_actor_kind() = 'system'
              OR (common.app_actor_kind() = 'officer' AND officer_id = common.app_actor_id())
              OR (common.app_actor_kind() = 'citizen' AND citizen_id = common.app_actor_id()));

CALL common.transfer_schema_ownership('document');
