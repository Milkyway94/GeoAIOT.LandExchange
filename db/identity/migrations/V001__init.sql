-- =============================================================================
-- Sàn giao dịch đất đai thành phố Cần Thơ — PostgreSQL 16 + PostGIS 3.4
-- db/identity/migrations/V001__init.sql
--
-- Schema identity, sở hữu: identity-service.
-- Công dân, tổ chức, cán bộ, vai trò, quyền, phạm vi dữ liệu, uỷ quyền, đồng ý,
-- phiên và yếu tố thứ hai của cán bộ, dải IP, chi nhánh và địa bàn chi nhánh,
-- yêu cầu của chủ thể dữ liệu và danh mục trường dữ liệu cá nhân.
-- Phụ thuộc: common.
-- Quy ước chung (search_path, cột tham chiếu thay khoá ngoại): db/README.md.
-- =============================================================================

CREATE SCHEMA IF NOT EXISTS identity;
SET search_path TO identity, common, public;

-- -----------------------------------------------------------------------------
-- Enum chỉ schema này dùng
-- -----------------------------------------------------------------------------

CREATE TYPE identity_level AS ENUM ('level_1', 'level_2');
-- revoked danh cho tai khoan can bo da thu hoi khi chuyen cong tac hoac nghi viec
-- (AC-038). Khoa tai khoan khong xoa tai khoan va khong xoa nhat ky (AC-072).
CREATE TYPE account_status AS ENUM ('active', 'locked', 'suspended', 'revoked');
CREATE TYPE delegation_status AS ENUM ('pending_verification', 'active', 'expired', 'revoked');
CREATE TYPE consent_purpose AS ENUM (
  'case_processing', 'case_notification', 'policy_newsletter', 'price_publication', 'analytics');
CREATE TYPE consent_status AS ENUM ('granted', 'withdrawn');

-- Xác thực cán bộ (QĐ-4 ngày 09/12/2026). Nguồn danh tính đặt sau interface
-- OfficerIdentityProvider (chương 06 mục 5.3); giai đoạn 1 chỉ dùng platform_db.
CREATE TYPE officer_identity_source AS ENUM ('platform_db', 'agency_directory', 'city_sso');
CREATE TYPE second_factor_method AS ENUM ('totp', 'security_key', 'sms');
CREATE TYPE second_factor_status AS ENUM ('pending_enrollment', 'active', 'revoked');
-- Ba giá trị đầu là phiên chưa hoàn tất: chưa gọi được API nghiệp vụ nào.
CREATE TYPE officer_session_state AS ENUM (
  'pending_second_factor', 'pending_second_factor_enrollment',
  'pending_password_change', 'active');
CREATE TYPE officer_session_end_reason AS ENUM (
  'logout', 'revoked_self', 'revoked_by_other', 'idle_timeout', 'absolute_timeout',
  'ip_out_of_range', 'permission_changed', 'account_revoked');

-- Yêu cầu của chủ thể dữ liệu theo Nghị định 13/2023/NĐ-CP.
CREATE TYPE data_subject_request_type AS ENUM (
  'access', 'export', 'correction', 'deletion', 'restriction', 'objection',
  'consent_withdrawal');
CREATE TYPE data_subject_request_status AS ENUM (
  'submitted', 'assigned', 'processing', 'answered', 'refused', 'overdue');
-- Căn cứ thời hạn 72 giờ của từng bản ghi. Không có giá trị nào khác.
CREATE TYPE data_subject_request_due_basis AS ENUM (
  'khoan_5_dieu_16_nd_13_2023', 'khoan_6_dieu_9_nd_13_2023');
CREATE TYPE data_subject_request_action_code AS ENUM (
  'received', 'assigned', 'reassigned', 'personal_data_viewed', 'copy_generated',
  'answered', 'refused', 'reminder_sent', 'overdue_flagged');

-- Danh mục trường dữ liệu cá nhân kèm mục đích.
CREATE TYPE personal_data_category AS ENUM ('basic', 'sensitive');
CREATE TYPE personal_data_processing_basis AS ENUM (
  'consent', 'legal_obligation', 'public_task', 'contract_performance', 'vital_interest');
CREATE TYPE personal_data_storage_form AS ENUM ('plain', 'encrypted', 'not_stored');

-- -----------------------------------------------------------------------------
-- Hàm
-- -----------------------------------------------------------------------------

-- Thời hạn trả lời yêu cầu của chủ thể dữ liệu là 72 giờ liên tục, là thời hạn
-- luật định theo khoản 5 Điều 16 và khoản 6 Điều 9 Nghị định 13/2023/NĐ-CP,
-- không phải tham số của hệ thống. Hai hàm dưới đây đặt thời hạn ở tầng cơ sở
-- dữ liệu để không ai đổi được bằng cấu hình hay bằng câu lệnh ghi trực tiếp.
CREATE OR REPLACE FUNCTION set_data_subject_request_deadline() RETURNS trigger
LANGUAGE plpgsql AS $$
BEGIN
  NEW.deadline_hours := 72;
  NEW.deadline_counts_calendar_hours := true;
  NEW.due_at := NEW.received_at + interval '72 hours';
  RETURN NEW;
END;
$$;

CREATE OR REPLACE FUNCTION forbid_data_subject_deadline_change() RETURNS trigger
LANGUAGE plpgsql AS $$
BEGIN
  IF NEW.received_at <> OLD.received_at
     OR NEW.due_at <> OLD.due_at
     OR NEW.deadline_hours <> OLD.deadline_hours
     OR NEW.deadline_counts_calendar_hours <> OLD.deadline_counts_calendar_hours THEN
    RAISE EXCEPTION
      'Thoi han 72 gio theo khoan 5 Dieu 16 va khoan 6 Dieu 9 Nghi dinh 13/2023/ND-CP: khong duoc sua'
      USING ERRCODE = 'restrict_violation';
  END IF;
  RETURN NEW;
END;
$$;

-- -----------------------------------------------------------------------------
-- Bảng, chỉ mục, trigger
-- -----------------------------------------------------------------------------

-- 3.7 Chi nhánh Văn phòng Đăng ký đất đai. Bản triển khai Cần Thơ có 28 chi nhánh
-- theo khu vực I đến XXVIII, nhưng số lượng là dữ liệu của từng tỉnh, không phải
-- ràng buộc của lược đồ: ràng buộc chỉ kiểm region_no là số dương.
CREATE TABLE registry_branch (
  id            uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  branch_code   text NOT NULL UNIQUE,
  name          text NOT NULL,
  region_no     integer NOT NULL,
  address       text,
  phone         text,
  email         text,
  is_active     boolean NOT NULL DEFAULT true,
  created_at    timestamptz NOT NULL DEFAULT now(),
  updated_at    timestamptz NOT NULL DEFAULT now(),
  version       integer NOT NULL DEFAULT 1,
  CONSTRAINT chk_region_no CHECK (region_no >= 1)
);
CREATE TRIGGER trg_set_updated_at BEFORE UPDATE ON registry_branch
  FOR EACH ROW EXECUTE FUNCTION set_updated_at();

-- 3.8 Địa bàn chi nhánh phụ trách, dùng để phân công hồ sơ tự động.
CREATE TABLE registry_branch_coverage (
  branch_id         uuid NOT NULL REFERENCES registry_branch(id),
  admin_unit_code   text NOT NULL,  -- tham chiếu land_parcel.admin_unit(code), đồng bộ qua sự kiện, không khoá ngoại
  valid_from        date NOT NULL,
  valid_to          date,
  created_at        timestamptz NOT NULL DEFAULT now(),
  PRIMARY KEY (branch_id, admin_unit_code),
  CONSTRAINT chk_rbc_validity CHECK (valid_to IS NULL OR valid_to > valid_from)
);
-- Mỗi phường, xã đang hiệu lực thuộc đúng một chi nhánh tại một thời điểm
CREATE UNIQUE INDEX uq_rbc_current_unit
  ON registry_branch_coverage (admin_unit_code) WHERE valid_to IS NULL;

-- -----------------------------------------------------------------------------
-- 4. Nhóm người dùng, vai trò, uỷ quyền
-- -----------------------------------------------------------------------------

-- 4.1 Tổ chức. Định danh tổ chức trên VNeID bắt buộc từ 01/7/2025.
-- Đầu nối Cơ sở dữ liệu quốc gia về doanh nghiệp chưa kết nối nên hiện phải
-- kiểm tra thủ công giấy đăng ký kinh doanh.
CREATE TABLE organization (
  id                            uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  vneid_org_id                  text,
  name                          text NOT NULL,
  tax_code_enc                  bytea NOT NULL,
  tax_code_hash                 bytea NOT NULL,
  tax_code_masked               text NOT NULL,
  org_identity_level            identity_level NOT NULL DEFAULT 'level_2',
  business_registry_verified    boolean NOT NULL DEFAULT false,
  business_registry_checked_at  timestamptz,
  manual_verification_doc_key   text,
  address_text                  text,
  account_status                account_status NOT NULL DEFAULT 'active',
  created_at                    timestamptz NOT NULL DEFAULT now(),
  updated_at                    timestamptz NOT NULL DEFAULT now(),
  version                       integer NOT NULL DEFAULT 1,
  CONSTRAINT uq_organization_tax_hash UNIQUE (tax_code_hash)
);
CREATE UNIQUE INDEX uq_organization_vneid
  ON organization (vneid_org_id) WHERE vneid_org_id IS NOT NULL;
CREATE TRIGGER trg_set_updated_at BEFORE UPDATE ON organization
  FOR EACH ROW EXECUTE FUNCTION set_updated_at();

-- 4.2 Công dân. Không có mật khẩu, không có luồng đăng ký: danh tính lấy từ
-- VNeID mức 2. Số định danh, điện thoại, thư điện tử lưu mã hoá kèm cột băm
-- để tra cứu và cột che một phần để hiển thị.
CREATE TABLE citizen (
  id                            uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  vneid_subject_id              text NOT NULL UNIQUE,
  full_name                     text NOT NULL,
  national_id_enc               bytea NOT NULL,
  national_id_hash              bytea NOT NULL UNIQUE,
  national_id_masked            text NOT NULL,
  date_of_birth_enc             bytea,
  residence_admin_unit_code     text,  -- tham chiếu land_parcel.admin_unit(code), đồng bộ qua sự kiện, không khoá ngoại
  identity_level                identity_level NOT NULL DEFAULT 'level_2',
  phone_enc                     bytea,
  phone_hash                    bytea,
  phone_masked                  text,
  email_enc                     bytea,
  email_hash                    bytea,
  notification_channels         notification_channel[] NOT NULL DEFAULT '{in_app}',
  notification_topics           text[] NOT NULL DEFAULT '{case_state,supplement,financial}',
  has_personal_signature        boolean NOT NULL DEFAULT false,
  represented_organization_id   uuid REFERENCES organization(id),
  onboarding_completed_at       timestamptz,
  account_status                account_status NOT NULL DEFAULT 'active',
  last_login_at                 timestamptz,
  created_at                    timestamptz NOT NULL DEFAULT now(),
  updated_at                    timestamptz NOT NULL DEFAULT now(),
  version                       integer NOT NULL DEFAULT 1,
  -- Thông báo yêu cầu bổ sung hồ sơ không được tắt vì có thời hạn phản hồi 15 ngày
  CONSTRAINT chk_citizen_supplement_topic CHECK (notification_topics @> ARRAY['supplement'])
);
COMMENT ON TABLE citizen IS 'Công dân. Danh tính từ VNeID mức 2, sàn không làm KYC, không lưu ảnh giấy tờ.';
CREATE INDEX idx_citizen_phone_hash ON citizen (phone_hash);
CREATE TRIGGER trg_set_updated_at BEFORE UPDATE ON citizen
  FOR EACH ROW EXECUTE FUNCTION set_updated_at();

-- 4.3 Vai trò cán bộ. Quản trị hệ thống cấu hình được nhưng không xem nội dung
-- hồ sơ nghiệp vụ (can_view_case_content = false).
CREATE TABLE role (
  code                    text PRIMARY KEY,
  name                    text NOT NULL,
  description             text,
  can_view_case_content   boolean NOT NULL DEFAULT true,
  requires_data_scope     boolean NOT NULL DEFAULT true,
  is_system               boolean NOT NULL DEFAULT true,
  created_at              timestamptz NOT NULL DEFAULT now(),
  updated_at              timestamptz NOT NULL DEFAULT now(),
  version                 integer NOT NULL DEFAULT 1
);
CREATE TRIGGER trg_set_updated_at BEFORE UPDATE ON role
  FOR EACH ROW EXECUTE FUNCTION set_updated_at();

-- 4.4 Quyền theo hành động, dạng <đối tượng>.<hành động>
CREATE TABLE permission (
  code          text PRIMARY KEY,
  name          text NOT NULL,
  module        text NOT NULL,
  is_sensitive  boolean NOT NULL DEFAULT false,
  created_at    timestamptz NOT NULL DEFAULT now(),
  updated_at    timestamptz NOT NULL DEFAULT now(),
  version       integer NOT NULL DEFAULT 1,
  -- Tên module trùng tên dịch vụ ở docs/02-kien-truc.md mục 4: content cho tin tức
  -- và biểu mẫu, privacy cho yêu cầu của chủ thể dữ liệu.
  CONSTRAINT chk_permission_module CHECK (module IN
    ('identity', 'parcel', 'listing', 'case', 'payment', 'audit', 'reporting',
     'settings', 'content', 'privacy'))
);
CREATE TRIGGER trg_set_updated_at BEFORE UPDATE ON permission
  FOR EACH ROW EXECUTE FUNCTION set_updated_at();

-- 4.5 Cán bộ. Xác thực hai lớp bắt buộc; duyệt hồ sơ phải ký số cá nhân.
CREATE TABLE officer (
  id                              uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  username                        text NOT NULL UNIQUE,
  full_name                       text NOT NULL,
  email                           text NOT NULL UNIQUE,
  phone                           text,
  registry_branch_id              uuid REFERENCES registry_branch(id),
  unit_name                       text NOT NULL,
  vneid_subject_id                text,
  external_id                     text,
  identity_source                 officer_identity_source NOT NULL DEFAULT 'platform_db',
  password_hash                   text,
  password_algo                   text,
  password_params                 jsonb,
  password_set_at                 timestamptz,
  password_expires_at             timestamptz,
  must_change_password            boolean NOT NULL DEFAULT true,
  account_valid_to                date,
  mfa_enabled                     boolean NOT NULL DEFAULT true,
  mfa_secret_enc                  bytea,
  signing_certificate_serial      text,
  signing_certificate_valid_to    date,
  allowed_ip_cidrs                cidr[] NOT NULL DEFAULT '{}',
  ui_preferences                  jsonb NOT NULL DEFAULT '{}'::jsonb,
  account_status                  account_status NOT NULL DEFAULT 'active',
  failed_login_count              integer NOT NULL DEFAULT 0,
  locked_until                    timestamptz,
  last_login_at                   timestamptz,
  last_access_review_at           date,
  created_at                      timestamptz NOT NULL DEFAULT now(),
  updated_at                      timestamptz NOT NULL DEFAULT now(),
  version                         integer NOT NULL DEFAULT 1,
  -- QĐ-4: giai đoạn 1 cán bộ đăng nhập bằng tài khoản nội bộ của sàn, nên mọi
  -- tài khoản có identity_source = 'platform_db' BẮT BUỘC có mật khẩu đã băm kèm
  -- tham số băm của chính bản ghi đó. vneid_subject_id một mình KHÔNG còn đủ để
  -- thoả ràng buộc này. Hai nhánh sau để dành cho DirectoryOfficerIdentityProvider
  -- và CitySsoOfficerIdentityProvider: khi đó sàn không giữ mật khẩu và định danh
  -- nằm ở external_id (AC-063).
  CONSTRAINT chk_officer_credential CHECK (
    (identity_source = 'platform_db'
     AND password_hash IS NOT NULL AND password_algo IS NOT NULL
     AND password_params IS NOT NULL)
    OR (identity_source <> 'platform_db' AND external_id IS NOT NULL)),
  CONSTRAINT chk_officer_password_algo CHECK (
    password_algo IS NULL OR password_algo = 'argon2id'),
  -- Mỗi bản ghi mật khẩu lưu kèm tham số đã dùng, để nâng tham số về sau mà không
  -- phải đặt lại mật khẩu toàn bộ (chương 06 mục 5.4).
  CONSTRAINT chk_officer_password_params CHECK (
    password_params IS NULL
    OR (password_params ? 'memory_kib' AND password_params ? 'iterations'
        AND password_params ? 'parallelism' AND password_params ? 'salt_len'
        AND password_params ? 'hash_len')),
  CONSTRAINT chk_officer_mfa CHECK (mfa_enabled = true)
);
COMMENT ON COLUMN officer.ui_preferences IS 'Tuỳ chọn giao diện; table_density nhận compact, default, comfortable.';
CREATE UNIQUE INDEX uq_officer_vneid
  ON officer (vneid_subject_id) WHERE vneid_subject_id IS NOT NULL;
CREATE UNIQUE INDEX uq_officer_external
  ON officer (identity_source, external_id) WHERE external_id IS NOT NULL;
CREATE INDEX idx_officer_expiring ON officer (account_valid_to)
  WHERE account_status = 'active' AND account_valid_to IS NOT NULL;
CREATE INDEX idx_officer_branch_status ON officer (registry_branch_id, account_status);
CREATE TRIGGER trg_set_updated_at BEFORE UPDATE ON officer
  FOR EACH ROW EXECUTE FUNCTION set_updated_at();

-- 4.6 Gán quyền cho vai trò
CREATE TABLE role_permission (
  role_code        text NOT NULL REFERENCES role(code),
  permission_code  text NOT NULL REFERENCES permission(code),
  granted_at       timestamptz NOT NULL DEFAULT now(),
  granted_by       uuid REFERENCES officer(id),
  PRIMARY KEY (role_code, permission_code)
);

-- 4.7 Gán vai trò cho cán bộ
CREATE TABLE officer_role (
  id            uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  officer_id    uuid NOT NULL REFERENCES officer(id),
  role_code     text NOT NULL REFERENCES role(code),
  valid_from    date NOT NULL DEFAULT CURRENT_DATE,
  valid_to      date,
  assigned_by   uuid REFERENCES officer(id),
  created_at    timestamptz NOT NULL DEFAULT now(),
  updated_at    timestamptz NOT NULL DEFAULT now(),
  version       integer NOT NULL DEFAULT 1,
  CONSTRAINT chk_officer_role_validity CHECK (valid_to IS NULL OR valid_to > valid_from)
);
CREATE UNIQUE INDEX uq_officer_role_current
  ON officer_role (officer_id, role_code) WHERE valid_to IS NULL;
CREATE TRIGGER trg_set_updated_at BEFORE UPDATE ON officer_role
  FOR EACH ROW EXECUTE FUNCTION set_updated_at();

-- 4.8 Phạm vi dữ liệu theo đơn vị hành chính. Bắt buộc: không giới hạn thì một
-- cán bộ xem được dữ liệu đất đai của toàn thành phố.
CREATE TABLE officer_data_scope (
  id                    uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  officer_id            uuid NOT NULL REFERENCES officer(id),
  scope_kind            text NOT NULL,
  admin_unit_code       text,  -- tham chiếu land_parcel.admin_unit(code), đồng bộ qua sự kiện, không khoá ngoại
  registry_branch_id    uuid REFERENCES registry_branch(id),
  allow_personal_data   boolean NOT NULL DEFAULT true,
  valid_from            date NOT NULL DEFAULT CURRENT_DATE,
  valid_to              date,
  created_at            timestamptz NOT NULL DEFAULT now(),
  updated_at            timestamptz NOT NULL DEFAULT now(),
  version               integer NOT NULL DEFAULT 1,
  CONSTRAINT chk_scope_kind CHECK (scope_kind IN ('city', 'branch', 'admin_unit', 'self')),
  CONSTRAINT chk_scope_target CHECK (
    (scope_kind = 'admin_unit' AND admin_unit_code IS NOT NULL)
    OR (scope_kind = 'branch' AND registry_branch_id IS NOT NULL)
    OR scope_kind IN ('city', 'self'))
);
CREATE INDEX idx_ods_officer_current
  ON officer_data_scope (officer_id) WHERE valid_to IS NULL;
CREATE TRIGGER trg_set_updated_at BEFORE UPDATE ON officer_data_scope
  FOR EACH ROW EXECUTE FUNCTION set_updated_at();

-- 4.9 Đồng ý xử lý dữ liệu cá nhân theo Nghị định 13/2023/NĐ-CP.
-- Rút lại đồng ý không làm xoá hồ sơ đã nộp: hồ sơ là tài liệu lưu trữ nhà nước.
CREATE TABLE consent (
  id                uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  citizen_id        uuid REFERENCES citizen(id),
  organization_id   uuid REFERENCES organization(id),
  purpose           consent_purpose NOT NULL,
  purpose_text      text NOT NULL,
  is_mandatory      boolean NOT NULL DEFAULT false,
  policy_version    text NOT NULL,
  status            consent_status NOT NULL DEFAULT 'granted',
  granted_at        timestamptz NOT NULL DEFAULT now(),
  withdrawn_at      timestamptz,
  withdraw_reason   text,
  source_ip         inet,
  user_agent        text,
  created_at        timestamptz NOT NULL DEFAULT now(),
  updated_at        timestamptz NOT NULL DEFAULT now(),
  version           integer NOT NULL DEFAULT 1,
  CONSTRAINT chk_consent_subject CHECK
    ((citizen_id IS NOT NULL) <> (organization_id IS NOT NULL)),
  CONSTRAINT chk_consent_withdrawn CHECK
    (status = 'granted' OR withdrawn_at IS NOT NULL)
);
CREATE INDEX idx_consent_citizen ON consent (citizen_id, purpose, status);
CREATE TRIGGER trg_set_updated_at BEFORE UPDATE ON consent
  FOR EACH ROW EXECUTE FUNCTION set_updated_at();

-- 4.10 Uỷ quyền. Phải có văn bản công chứng; không bao giờ uỷ quyền việc ký
-- hợp đồng vì ký hợp đồng cần chữ ký số cá nhân của chính chủ.
-- Lược đồ gốc có khoá ngoại fk_delegation_parcel từ scope_parcel_id tới land_parcel;
-- nay land_parcel thuộc land-parcel-service nên scope_parcel_id là cột tham chiếu.
CREATE TABLE delegation (
  id                        uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  principal_citizen_id      uuid NOT NULL REFERENCES citizen(id),
  agent_citizen_id          uuid NOT NULL REFERENCES citizen(id),
  relationship              text,
  scope_parcel_id           uuid,  -- tham chiếu shared.land_parcel(id), đồng bộ qua sự kiện, không khoá ngoại
  scope_actions             text[] NOT NULL DEFAULT '{submit_case,upload_document,pay_fee}',
  deed_document_key         text NOT NULL,
  deed_notary_org           text,
  deed_signature_status     document_signature_status NOT NULL DEFAULT 'not_applicable',
  valid_from                date NOT NULL,
  valid_to                  date NOT NULL,
  status                    delegation_status NOT NULL DEFAULT 'pending_verification',
  verified_by               uuid REFERENCES officer(id),
  revoked_at                timestamptz,
  revoke_reason             text,
  created_at                timestamptz NOT NULL DEFAULT now(),
  updated_at                timestamptz NOT NULL DEFAULT now(),
  version                   integer NOT NULL DEFAULT 1,
  CONSTRAINT chk_delegation_parties CHECK (principal_citizen_id <> agent_citizen_id),
  CONSTRAINT chk_delegation_validity CHECK (valid_to > valid_from),
  CONSTRAINT chk_delegation_no_sign CHECK (NOT ('sign_contract' = ANY (scope_actions)))
);
CREATE INDEX idx_delegation_agent ON delegation (agent_citizen_id, status);
CREATE INDEX idx_delegation_principal ON delegation (principal_citizen_id, status);
CREATE TRIGGER trg_set_updated_at BEFORE UPDATE ON delegation
  FOR EACH ROW EXECUTE FUNCTION set_updated_at();

-- 4.11 Lịch sử mật khẩu cán bộ (AC-067). Chặn dùng lại mật khẩu trong n lần gần
-- nhất. Lưu cùng thuật toán và cùng tham số như mật khẩu đang dùng; không có
-- đường nào trong hệ thống đọc lại giá trị này, kể cả cho quản trị hệ thống.
CREATE TABLE officer_password_history (
  id                  uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  officer_id          uuid NOT NULL REFERENCES officer(id),
  password_hash       text NOT NULL,
  password_algo       text NOT NULL DEFAULT 'argon2id',
  password_params     jsonb NOT NULL,
  set_at              timestamptz NOT NULL DEFAULT now(),
  replaced_at         timestamptz NOT NULL DEFAULT now(),
  set_by_officer_id   uuid REFERENCES officer(id),
  set_by_self         boolean NOT NULL DEFAULT true,
  CONSTRAINT chk_oph_algo CHECK (password_algo = 'argon2id'),
  CONSTRAINT chk_oph_params CHECK (
    password_params ? 'memory_kib' AND password_params ? 'iterations'
    AND password_params ? 'parallelism' AND password_params ? 'salt_len'
    AND password_params ? 'hash_len')
);
COMMENT ON TABLE officer_password_history IS
  'Lich su mat khau da bam de chan dung lai. Khong co endpoint nao doc bang nay.';
CREATE INDEX idx_oph_officer ON officer_password_history (officer_id, set_at DESC);

-- 4.12 Yếu tố thứ hai đã đăng ký của cán bộ (chương 06 mục 5.5). Bắt buộc với
-- mọi tài khoản, không có cấu hình tắt ở mức tài khoản. Một tài khoản được có
-- nhiều phương án cùng hoạt động (ví dụ ứng dụng sinh mã và thiết bị khoá vật lý).
CREATE TABLE officer_second_factor (
  id                      uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  officer_id              uuid NOT NULL REFERENCES officer(id),
  method                  second_factor_method NOT NULL,
  status                  second_factor_status NOT NULL DEFAULT 'pending_enrollment',
  label                   text,
  secret_enc              bytea,
  credential_public_key   bytea,
  credential_ref          text,
  enrolled_at             timestamptz,
  last_used_at            timestamptz,
  revoked_at              timestamptz,
  revoked_by_officer_id   uuid REFERENCES officer(id),
  revoke_reason           text,
  leader_confirmed_by     uuid REFERENCES officer(id),
  leader_confirmed_at     timestamptz,
  created_at              timestamptz NOT NULL DEFAULT now(),
  updated_at              timestamptz NOT NULL DEFAULT now(),
  version                 integer NOT NULL DEFAULT 1,
  CONSTRAINT chk_osf_material CHECK (
    status = 'pending_enrollment'
    OR (method = 'totp' AND secret_enc IS NOT NULL)
    OR (method = 'security_key' AND credential_public_key IS NOT NULL)
    OR method = 'sms'),
  CONSTRAINT chk_osf_enrolled CHECK (status <> 'active' OR enrolled_at IS NOT NULL),
  CONSTRAINT chk_osf_revoke CHECK (
    status <> 'revoked' OR (revoked_at IS NOT NULL AND revoke_reason IS NOT NULL)),
  -- Đặt lại yếu tố thứ hai khi cán bộ mất thiết bị phải có xác nhận của lãnh đạo
  -- đơn vị: đây là đường đi vòng quanh biện pháp bảo vệ mạnh nhất của hệ thống.
  CONSTRAINT chk_osf_reset_confirmed CHECK (
    revoked_by_officer_id IS NULL
    OR revoked_by_officer_id = officer_id
    OR leader_confirmed_by IS NOT NULL)
);
COMMENT ON COLUMN officer_second_factor.secret_enc IS
  'Khoa TOTP, ma hoa o tang ung dung; khong bao gio tra ve qua API.';
CREATE UNIQUE INDEX uq_osf_active_method
  ON officer_second_factor (officer_id, method) WHERE status = 'active';
CREATE TRIGGER trg_set_updated_at BEFORE UPDATE ON officer_second_factor
  FOR EACH ROW EXECUTE FUNCTION set_updated_at();

-- 4.13 Mã dự phòng dùng một lần (chương 06 mục 5.5). Cấp khi đăng ký yếu tố thứ
-- hai, lưu dạng đã băm, mỗi mã dùng được một lần. Dùng một mã phát sinh cảnh báo
-- bảo mật và buộc đăng ký lại yếu tố thứ hai sau đó.
CREATE TABLE officer_recovery_code (
  id                  uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  officer_id          uuid NOT NULL REFERENCES officer(id),
  second_factor_id    uuid REFERENCES officer_second_factor(id),
  batch_no            integer NOT NULL DEFAULT 1,
  code_hash           text NOT NULL,
  code_algo           text NOT NULL DEFAULT 'argon2id',
  code_params         jsonb NOT NULL,
  issued_at           timestamptz NOT NULL DEFAULT now(),
  used_at             timestamptz,
  used_session_sid    text,
  used_ip_masked      text,
  invalidated_at      timestamptz,
  invalidate_reason   text,
  CONSTRAINT chk_orc_algo CHECK (code_algo = 'argon2id'),
  CONSTRAINT chk_orc_single_use CHECK (used_at IS NULL OR invalidated_at IS NULL)
);
COMMENT ON TABLE officer_recovery_code IS
  'Ma du phong dung mot lan. Gia tri ro chi xuat hien dung mot lan luc cap.';
CREATE UNIQUE INDEX uq_orc_hash ON officer_recovery_code (officer_id, code_hash);
CREATE INDEX idx_orc_unused ON officer_recovery_code (officer_id, batch_no)
  WHERE used_at IS NULL AND invalidated_at IS NULL;

-- 4.14 Phiên và thiết bị của cán bộ (chương 04 mục 3.20). Bảng này **không** lưu
-- giá trị token: danh tính của phiên là sid, danh sách phiên đã thu hồi nằm ở
-- Redis tới khi exp trôi qua. Địa chỉ IP chỉ lưu dạng đã che tám bit cuối.
CREATE TABLE officer_session (
  sid                     text PRIMARY KEY,
  officer_id              uuid NOT NULL REFERENCES officer(id),
  session_state           officer_session_state NOT NULL DEFAULT 'pending_second_factor',
  device_label            text NOT NULL,
  user_agent_hash         bytea,
  client_ip_masked        text NOT NULL,
  client_ip_in_allowlist  boolean NOT NULL DEFAULT true,
  second_factor_method    second_factor_method,
  second_factor_at        timestamptz,
  started_at              timestamptz NOT NULL DEFAULT now(),
  last_seen_at            timestamptz NOT NULL DEFAULT now(),
  idle_expires_at         timestamptz NOT NULL,
  expires_at              timestamptz NOT NULL,
  needs_review            boolean NOT NULL DEFAULT false,
  ended_at                timestamptz,
  end_reason              officer_session_end_reason,
  revoked_by_officer_id   uuid REFERENCES officer(id),
  revoke_reason           text,
  created_at              timestamptz NOT NULL DEFAULT now(),
  updated_at              timestamptz NOT NULL DEFAULT now(),
  version                 integer NOT NULL DEFAULT 1,
  CONSTRAINT chk_os_end CHECK (
    (ended_at IS NULL AND end_reason IS NULL)
    OR (ended_at IS NOT NULL AND end_reason IS NOT NULL)),
  -- Buộc đăng xuất phiên của người khác bắt buộc có lý do viết bằng câu (QT-SS2).
  CONSTRAINT chk_os_revoke_reason CHECK (
    end_reason IS DISTINCT FROM 'revoked_by_other'
    OR (revoked_by_officer_id IS NOT NULL
        AND revoke_reason IS NOT NULL AND btrim(revoke_reason) <> '')),
  CONSTRAINT chk_os_active CHECK (session_state <> 'active' OR second_factor_at IS NOT NULL),
  CONSTRAINT chk_os_expiry CHECK (expires_at > started_at AND idle_expires_at <= expires_at)
);
COMMENT ON TABLE officer_session IS
  'Phien can bo. Khong luu token, khong luu noi dung cong viec dang lam.';
COMMENT ON COLUMN officer_session.client_ip_masked IS
  'IP da che tam bit cuoi, vi du 10.80.12.***. Khong luu IP dang ro.';
CREATE INDEX idx_os_officer_open ON officer_session (officer_id, last_seen_at DESC)
  WHERE ended_at IS NULL;
CREATE INDEX idx_os_expiry ON officer_session (expires_at) WHERE ended_at IS NULL;
CREATE INDEX idx_os_needs_review ON officer_session (officer_id) WHERE needs_review = true;
CREATE TRIGGER trg_set_updated_at BEFORE UPDATE ON officer_session
  FOR EACH ROW EXECUTE FUNCTION set_updated_at();

-- 4.15 Hình thức giao dịch được giao cho từng tài khoản (chương 06 mục 1.4).
-- Chiều giới hạn thứ ba, độc lập với vai trò và với phạm vi dữ liệu. Lãnh đạo
-- đơn vị đặt, không phải quản trị hệ thống. Mặc định khi tạo tài khoản là đủ
-- năm hình thức, nạp bằng năm dòng ở tầng ứng dụng.
CREATE TABLE officer_assigned_case_type (
  officer_id      uuid NOT NULL REFERENCES officer(id),
  case_type       case_type NOT NULL,
  assigned_by     uuid REFERENCES officer(id),
  assigned_at     timestamptz NOT NULL DEFAULT now(),
  note            text,
  PRIMARY KEY (officer_id, case_type)
);
COMMENT ON TABLE officer_assigned_case_type IS
  'Chi ap cho hanh dong quyet dinh; hanh dong doc khong ap gioi han nay.';

-- 4.16 Dải IP mạng cơ quan được vào cổng quản trị (chương 06 mục 5.6). Là dữ
-- liệu cấu hình theo bản triển khai, không viết cứng. Mọi thay đổi cần hai người
-- xác nhận, vì mở rộng dải IP là cách đơn giản nhất để vô hiệu hoá biện pháp này.
-- Khoá system_setting officer_ip_allowlist giữ nguyên cho lớp chặn ở mạng
-- (ingress) lúc dựng bản triển khai; bảng này là nguồn chuẩn cho lớp ứng dụng và
-- là nơi duy nhất có lịch sử thay đổi theo từng dải.
CREATE TABLE admin_ip_allowlist (
  id                        uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  cidr_range                cidr NOT NULL,
  label                     text NOT NULL,
  is_active                 boolean NOT NULL DEFAULT true,
  requested_by_officer_id   uuid NOT NULL REFERENCES officer(id),
  approved_by_officer_id    uuid NOT NULL REFERENCES officer(id),
  effective_from            timestamptz NOT NULL DEFAULT now(),
  effective_to              timestamptz,
  created_at                timestamptz NOT NULL DEFAULT now(),
  updated_at                timestamptz NOT NULL DEFAULT now(),
  version                   integer NOT NULL DEFAULT 1,
  CONSTRAINT chk_aia_two_person CHECK (approved_by_officer_id <> requested_by_officer_id),
  CONSTRAINT chk_aia_validity CHECK (effective_to IS NULL OR effective_to > effective_from)
);
CREATE UNIQUE INDEX uq_aia_active_range ON admin_ip_allowlist (cidr_range) WHERE is_active = true;
CREATE TRIGGER trg_set_updated_at BEFORE UPDATE ON admin_ip_allowlist
  FOR EACH ROW EXECUTE FUNCTION set_updated_at();

-- 4.17 Lịch sử thay đổi dải IP. Bất biến: chỉ INSERT và SELECT.
CREATE TABLE admin_ip_allowlist_history (
  id                        uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  allowlist_id              uuid NOT NULL,
  change_action             text NOT NULL,
  cidr_range_before         cidr,
  cidr_range_after          cidr,
  is_active_before          boolean,
  is_active_after           boolean,
  reason                    text NOT NULL,
  changed_by_officer_id     uuid NOT NULL REFERENCES officer(id),
  approved_by_officer_id    uuid NOT NULL REFERENCES officer(id),
  changed_at                timestamptz NOT NULL DEFAULT now(),
  audit_log_id              uuid,
  CONSTRAINT chk_aiah_action CHECK (
    change_action IN ('add', 'update', 'deactivate', 'reactivate')),
  CONSTRAINT chk_aiah_reason CHECK (btrim(reason) <> ''),
  CONSTRAINT chk_aiah_two_person CHECK (approved_by_officer_id <> changed_by_officer_id)
);
CREATE INDEX idx_aiah_range ON admin_ip_allowlist_history (allowlist_id, changed_at DESC);
CREATE TRIGGER trg_aiah_immutable
  BEFORE UPDATE OR DELETE ON admin_ip_allowlist_history
  FOR EACH ROW EXECUTE FUNCTION forbid_update_delete();

-- 10.11 Yêu cầu của chủ thể dữ liệu theo Nghị định 13/2023/NĐ-CP (chương 04
-- mục 3.21). Thời hạn trả lời là 72 giờ liên tục, là thời hạn luật định theo
-- khoản 5 Điều 16 với yêu cầu xoá dữ liệu và khoản 6 Điều 9 với yêu cầu hạn chế
-- xử lý. Không phải ngày làm việc, không trừ ngày nghỉ, không trừ ngày lễ.
-- Không có khoá system_setting nào đặt được giá trị này: due_at do trigger tính,
-- và mọi lần sửa ba cột thời hạn đều bị chặn ở cơ sở dữ liệu.
CREATE TABLE data_subject_request (
  id                              uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  request_code                    text NOT NULL UNIQUE,
  citizen_id                      uuid REFERENCES citizen(id),
  organization_id                 uuid REFERENCES organization(id),
  request_type                    data_subject_request_type NOT NULL,
  status                          data_subject_request_status NOT NULL DEFAULT 'submitted',
  subject_scope                   text NOT NULL,
  request_text                    text NOT NULL,
  related_case_id                 uuid,  -- tham chiếu shared.transaction_case(id), đồng bộ qua sự kiện, không khoá ngoại
  admin_unit_code                 text,  -- tham chiếu land_parcel.admin_unit(code), đồng bộ qua sự kiện, không khoá ngoại
  received_at                     timestamptz NOT NULL DEFAULT now(),
  due_at                          timestamptz NOT NULL,
  due_basis                       data_subject_request_due_basis NOT NULL,
  deadline_hours                  smallint NOT NULL DEFAULT 72,
  deadline_counts_calendar_hours  boolean NOT NULL DEFAULT true,
  reminder_sent_at                timestamptz,
  assigned_officer_id             uuid REFERENCES officer(id),
  assigned_by_officer_id          uuid REFERENCES officer(id),
  assigned_at                     timestamptz,
  answered_at                     timestamptz,
  answered_by_officer_id          uuid REFERENCES officer(id),
  response_text                   text,
  response_document_key           text,
  refusal_legal_basis             text,
  created_at                      timestamptz NOT NULL DEFAULT now(),
  updated_at                      timestamptz NOT NULL DEFAULT now(),
  version                         integer NOT NULL DEFAULT 1,
  CONSTRAINT chk_dsr_subject CHECK (citizen_id IS NOT NULL OR organization_id IS NOT NULL),
  CONSTRAINT chk_dsr_deadline_hours CHECK (deadline_hours = 72),
  CONSTRAINT chk_dsr_calendar_hours CHECK (deadline_counts_calendar_hours = true),
  CONSTRAINT chk_dsr_due_at CHECK (due_at = received_at + interval '72 hours'),
  CONSTRAINT chk_dsr_answered CHECK (
    status <> 'answered' OR (answered_at IS NOT NULL AND response_text IS NOT NULL)),
  CONSTRAINT chk_dsr_refused CHECK (
    status <> 'refused'
    OR (answered_at IS NOT NULL
        AND refusal_legal_basis IS NOT NULL AND btrim(refusal_legal_basis) <> ''))
);
COMMENT ON COLUMN data_subject_request.deadline_hours IS
  'Luon 72. Thoi han luat dinh, khong phai tham so cau hinh.';
COMMENT ON COLUMN data_subject_request.due_at IS
  'received_at cong dung 72 gio lien tuc. Khong co endpoint nao gia han.';
CREATE INDEX idx_dsr_due ON data_subject_request (due_at)
  WHERE status NOT IN ('answered', 'refused');
CREATE INDEX idx_dsr_subject ON data_subject_request (citizen_id, received_at DESC);
CREATE INDEX idx_dsr_assigned ON data_subject_request (assigned_officer_id, status);
CREATE TRIGGER trg_dsr_set_deadline BEFORE INSERT ON data_subject_request
  FOR EACH ROW EXECUTE FUNCTION set_data_subject_request_deadline();
CREATE TRIGGER trg_dsr_forbid_deadline_change BEFORE UPDATE ON data_subject_request
  FOR EACH ROW EXECUTE FUNCTION forbid_data_subject_deadline_change();
CREATE TRIGGER trg_set_updated_at BEFORE UPDATE ON data_subject_request
  FOR EACH ROW EXECUTE FUNCTION set_updated_at();

-- 10.12 Các lần xử lý một yêu cầu của chủ thể dữ liệu. Bất biến: chỉ INSERT và
-- SELECT. Mỗi lượt cán bộ xem dữ liệu cá nhân của một chủ thể ghi một dòng ở
-- mức bản ghi (AC-009, chương 09 mục 9.11), không chỉ ghi "đã mở màn hình".
CREATE TABLE data_subject_request_action (
  id                  uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  request_id          uuid NOT NULL REFERENCES data_subject_request(id),
  action_code         data_subject_request_action_code NOT NULL,
  occurred_at         timestamptz NOT NULL DEFAULT now(),
  officer_id          uuid REFERENCES officer(id),
  officer_label       text,
  note                text,
  audit_log_id        uuid,
  CONSTRAINT chk_dsra_officer CHECK (
    action_code = 'received' OR officer_id IS NOT NULL OR action_code IN
      ('reminder_sent', 'overdue_flagged'))
);
CREATE INDEX idx_dsra_request ON data_subject_request_action (request_id, occurred_at);
CREATE TRIGGER trg_dsra_immutable
  BEFORE UPDATE OR DELETE ON data_subject_request_action
  FOR EACH ROW EXECUTE FUNCTION forbid_update_delete();

-- 10.13 Danh mục trường dữ liệu cá nhân kèm mục đích xử lý. Phục vụ màn hình
-- "Dữ liệu của tôi" ở cổng công dân và phục vụ việc chứng minh cơ sở pháp lý của
-- từng trường khi kiểm tra tuân thủ Nghị định 13/2023/NĐ-CP.
CREATE TABLE personal_data_field_catalog (
  code                  text PRIMARY KEY,
  table_name            text NOT NULL,
  column_name           text NOT NULL,
  display_name          text NOT NULL,
  data_category         personal_data_category NOT NULL DEFAULT 'basic',
  processing_basis      personal_data_processing_basis NOT NULL,
  purpose_text          text NOT NULL,
  legal_basis           text NOT NULL,
  storage_form          personal_data_storage_form NOT NULL DEFAULT 'plain',
  masking_rule          text,
  retention_policy_code text,
  shown_to_subject      boolean NOT NULL DEFAULT true,
  withdrawable          boolean NOT NULL DEFAULT false,
  source_system         text NOT NULL DEFAULT 'platform',
  sort_order            integer NOT NULL DEFAULT 0,
  created_at            timestamptz NOT NULL DEFAULT now(),
  updated_at            timestamptz NOT NULL DEFAULT now(),
  version               integer NOT NULL DEFAULT 1,
  CONSTRAINT chk_pdfc_purpose CHECK (btrim(purpose_text) <> '' AND btrim(legal_basis) <> ''),
  CONSTRAINT chk_pdfc_source CHECK (source_system IN ('platform', 'vneid', 'ilis', 'tax', 'treasury')),
  CONSTRAINT chk_pdfc_withdrawable CHECK (
    withdrawable = false OR processing_basis = 'consent')
);
COMMENT ON TABLE personal_data_field_catalog IS
  'Rut lai dong y chi ap cho truong co processing_basis = consent.';
CREATE UNIQUE INDEX uq_pdfc_field ON personal_data_field_catalog (table_name, column_name);
CREATE TRIGGER trg_set_updated_at BEFORE UPDATE ON personal_data_field_catalog
  FOR EACH ROW EXECUTE FUNCTION set_updated_at();

-- -----------------------------------------------------------------------------
-- Dữ liệu khởi tạo bắt buộc (chỉ gồm giá trị đã chốt trong tài liệu nghiệp vụ)
-- -----------------------------------------------------------------------------

-- 12.3 Vai trò cán bộ
INSERT INTO role (code, name, description, can_view_case_content, requires_data_scope) VALUES
  ('receiving_officer',   'Cán bộ tiếp nhận',
   'Tiếp nhận hồ sơ tại Ủy ban nhân dân cấp xã, thời hạn 1 ngày làm việc', true,  true),
  ('verification_officer','Cán bộ xác thực',
   'Kiểm 4 điều kiện Điều 55 tại chi nhánh Văn phòng Đăng ký đất đai, thời hạn 3 ngày làm việc', true, true),
  ('unit_leader',         'Lãnh đạo đơn vị',
   'Duyệt hồ sơ vượt ngưỡng giá trị và phê duyệt kết xuất dữ liệu', true, true),
  ('system_admin',        'Quản trị hệ thống',
   'Cấu hình hệ thống và phân quyền; không được xem nội dung hồ sơ nghiệp vụ', false, false);

-- 12.4 Quyền theo hành động.
--      Bộ mã quyền chuẩn duy nhất của hệ thống, khớp một đối một với
--      docs/06-phan-quyen.md mục 2.1 đến 2.8. Dạng mã: <đối tượng>.<hành động>,
--      có mức phạm vi trong chính mã khi cần phân biệt (read_own khác read_any,
--      draft khác publish). Sinh guard và policy từ chương 06 phải tìm thấy đúng
--      mã ở đây, nếu không thì lỗi chỉ phát ra lúc chạy.
--      Mã quyền chỉ của bên dân (case.create, case.withdraw, payment.submit,
--      complaint.create, authorization.manage) không có dòng nào ở mục 12.5 vì
--      bảng role chỉ chứa bốn vai trò cán bộ; quyền của công dân kiểm theo quyền
--      sở hữu bản ghi và theo uỷ quyền, xem chương 06 mục 7.1.
INSERT INTO permission (code, name, module, is_sensitive) VALUES
  -- Hồ sơ giao dịch (chương 06 mục 2.1)
  ('case.list',                   'Xem danh sách hồ sơ',                      'case',      false),
  ('case.read',                   'Xem chi tiết hồ sơ',                       'case',      false),
  ('case.create',                 'Tạo và gửi hồ sơ',                         'case',      false),
  ('case.withdraw',               'Rút hồ sơ',                                'case',      false),
  ('case.intake',                 'Tiếp nhận hồ sơ (bước 2)',                 'case',      true),
  ('case.verify.claim',           'Nhận việc xác thực (bước 3)',              'case',      false),
  ('case.eligibility.decide',     'Kết luận điều kiện Điều 55',               'case',      true),
  ('case.approve',                'Duyệt hồ sơ',                              'case',      true),
  ('case.approve.dual',           'Duyệt hồ sơ vượt ngưỡng giá trị',          'case',      true),
  ('case.reject',                 'Từ chối hồ sơ',                            'case',      true),
  ('case.request_supplement',     'Yêu cầu bổ sung hồ sơ',                    'case',      true),
  ('case.reassign',               'Chuyển cán bộ khác',                       'case',      false),
  ('case.bulk_assign',            'Phân công hàng loạt, cân đối tải',         'case',      false),
  ('case.internal_note',          'Ghi chú nội bộ',                           'case',      false),
  ('case.suspend',                'Tạm dừng và gỡ tạm dừng hồ sơ',            'case',      true),
  ('case.document.download',      'Tải giấy tờ đính kèm của hồ sơ',           'case',      true),
  ('case.print',                  'In hồ sơ',                                 'case',      false),
  ('complaint.create',             'Gửi phản ánh, khiếu nại, tố cáo',          'case',      false),
  ('complaint.handle',             'Xử lý phản ánh, khiếu nại, tố cáo',        'case',      true),
  ('complaint.view_protected',    'Xem danh tính người tố cáo',               'case',      true),
  -- Thửa đất, ngăn chặn, tin rao bán (mục 2.2)
  ('parcel.read',                 'Xem thửa đất và Giấy chứng nhận',          'parcel',    false),
  ('parcel.legal.update',         'Sửa dữ liệu pháp lý thửa đất',             'parcel',    true),
  ('parcel.admin_unit.resolve',   'Xác nhận đơn vị hành chính cho địa chỉ cũ','parcel',    true),
  ('parcel.sync.trigger',         'Chạy đồng bộ iLIS thủ công',               'parcel',    false),
  ('parcel.sync.resolve',         'Xử lý hàng đợi lỗi đồng bộ',               'parcel',    true),
  ('restriction.create',          'Ghi nhận văn bản ngăn chặn',               'parcel',    true),
  ('restriction.release',         'Xác nhận gỡ chặn',                         'parcel',    true),
  ('listing.read_public',         'Xem tin rao bán công khai',                'listing',   false),
  ('listing.delist',              'Gỡ tin rao bán',                           'listing',   true),
  -- Tài chính (mục 2.3)
  ('escrow.read',                 'Xem tiền cọc đang giữ',                    'payment',   false),
  ('escrow.release_order',        'Ra lệnh giải ngân cọc',                    'payment',   true),
  ('escrow.refund_order',         'Ra lệnh hoàn trả cọc',                     'payment',   true),
  ('escrow.manual_match',         'Gán thủ công giao dịch nộp tiền lệch',     'payment',   true),
  ('treasury.reconcile.run',      'Chạy đối soát Kho bạc',                    'payment',   false),
  ('treasury.reconcile.read',     'Xem bảng đối soát',                        'payment',   false),
  ('payment.submit',              'Nộp nghĩa vụ tài chính',                   'payment',   false),
  -- Báo cáo, kết xuất (mục 2.4 và mục 2.7 nhóm báo cáo định kỳ)
  ('report.read',                 'Xem báo cáo thống kê',                     'reporting', false),
  ('export.small',                'Kết xuất tới 500 bản ghi',                 'reporting', false),
  ('export.large',                'Kết xuất trên 500 bản ghi',                'reporting', true),
  ('export.approve',              'Phê duyệt yêu cầu kết xuất lớn',           'reporting', true),
  ('periodic_report.read',        'Xem kỳ báo cáo định kỳ',                   'reporting', false),
  ('periodic_report.prepare',     'Lập và chỉnh số liệu một kỳ',              'reporting', false),
  ('periodic_report.finalize',    'Chốt kỳ và ký phát hành báo cáo',          'reporting', true),
  ('periodic_report.schedule.update', 'Cấu hình kỳ và thời hạn nộp',          'reporting', true),
  -- Nhật ký kiểm toán và cảnh báo bảo mật (mục 2.4)
  ('audit.read',                  'Xem nhật ký kiểm toán',                    'audit',     true),
  ('audit.export',                'Kết xuất nhật ký kiểm toán',               'audit',     true),
  ('audit.read_own',              'Xem nhật ký của chính mình',               'audit',     false),
  ('security.alert.read',         'Xem cảnh báo bảo mật',                     'audit',     false),
  -- Tài khoản, phiên, uỷ quyền (mục 2.5, 2.6 và mục 2.7 nhóm phiên)
  ('user.list',                   'Xem danh sách người dùng',                 'identity',  false),
  ('user.manage',                 'Tạo, sửa, khoá tài khoản cán bộ',          'identity',  true),
  ('user.scope.assign',           'Gán vai trò và phạm vi dữ liệu',           'identity',  true),
  ('user.review.open',            'Mở đợt rà soát quyền định kỳ',             'identity',  false),
  ('account.identity.read',       'Xem thông tin định danh của mình',         'identity',  false),
  ('account.contact.update',      'Sửa thông tin liên hệ của mình',           'identity',  false),
  ('authorization.manage',        'Quản lý uỷ quyền của mình',                'identity',  false),
  ('session.read_own',            'Xem phiên và thiết bị của chính mình',     'identity',  false),
  ('session.revoke_own',          'Đăng xuất từ xa phiên của chính mình',     'identity',  false),
  ('session.read_any',            'Xem phiên của tài khoản cán bộ khác',      'identity',  true),
  ('session.revoke_any',          'Buộc đăng xuất phiên của tài khoản khác',  'identity',  true),
  -- Cấu hình hệ thống (mục 2.5)
  ('config.business_rule',        'Cấu hình SLA và ngưỡng kiểm soát',         'settings',  true),
  ('config.automation',           'Cấu hình quy tắc tự động',                 'settings',  true),
  ('config.admin_unit',           'Nhập phiên bản danh mục hành chính mới',   'settings',  true),
  ('config.land_price',           'Nhập bảng giá đất kỳ mới',                 'settings',  true),
  ('config.template',             'Cấu hình biểu mẫu và văn bản',             'settings',  true),
  ('config.integration',          'Cấu hình đầu nối và lịch đồng bộ',         'settings',  true),
  -- Bản đồ chuyển đổi địa chỉ (mục 2.7 nhóm 1)
  ('admin_unit_mapping.read',     'Xem bản đồ chuyển đổi địa chỉ',            'settings',  false),
  ('admin_unit_mapping.update',   'Thêm, sửa một dòng ánh xạ địa chỉ',        'settings',  true),
  ('admin_unit_mapping.import',   'Nhập phiên bản bản đồ chuyển đổi theo lô', 'settings',  true),
  -- Nhật ký gọi kết nối (mục 2.7 nhóm 2)
  ('integration.log.read',        'Xem nhật ký gọi kết nối',                  'settings',  false),
  ('integration.log.verbose_enable', 'Bật ghi tạm nội dung thông điệp',       'settings',  true),
  ('integration.log.export',      'Kết xuất nhật ký gọi kết nối',             'settings',  true),
  -- Thời hạn lưu trữ (mục 2.7 nhóm 6)
  ('retention.read',              'Xem danh mục thời hạn và tài liệu đến hạn','settings',  false),
  ('retention.policy.update',     'Sửa danh mục thời hạn lưu trữ',            'settings',  true),
  ('retention.destroy.confirm',   'Xác nhận tiêu huỷ tài liệu đến hạn',       'settings',  true),
  -- Chất lượng dữ liệu (mục 2.7 nhóm 7)
  ('data_quality.read',           'Xem màn hình chất lượng dữ liệu',          'settings',  false),
  ('data_quality.resolve',        'Xử lý một bản ghi lệch dữ liệu',           'settings',  true),
  ('data_quality.threshold.update','Cấu hình ngưỡng gắn cờ lệch dữ liệu',     'settings',  true),
  -- Biểu mẫu và tin tức (mục 2.7 nhóm 3 và nhóm 8). Soạn tách khỏi phát hành.
  ('template.read',               'Xem biểu mẫu và mẫu thông báo',            'content',   false),
  ('template.draft',              'Soạn và sửa bản nháp biểu mẫu',            'content',   false),
  ('template.publish',            'Phát hành phiên bản biểu mẫu',             'content',   true),
  ('news.read_public',            'Xem tin đã phát hành',                     'content',   false),
  ('news.draft',                  'Soạn và sửa bản nháp tin',                 'content',   false),
  ('news.publish',                'Phát hành, thu hồi, gỡ tin',               'content',   true),
  -- Dữ liệu cá nhân của bên dân và yêu cầu của chủ thể dữ liệu (mục 2.6 và 2.7 nhóm 5)
  ('privacy.data.read',           'Xem dữ liệu hệ thống đang lưu về mình',    'privacy',   false),
  ('privacy.data.export',         'Yêu cầu bản sao dữ liệu của mình',         'privacy',   true),
  ('privacy.consent.withdraw',    'Rút lại sự đồng ý không bắt buộc',         'privacy',   false),
  ('privacy.data.erase_request',  'Gửi yêu cầu xoá dữ liệu',                  'privacy',   false),
  ('privacy.request.list',        'Xem danh sách yêu cầu của chủ thể dữ liệu','privacy',   true),
  ('privacy.request.handle',      'Xử lý và trả lời một yêu cầu',             'privacy',   true),
  ('privacy.request.refuse',      'Từ chối yêu cầu xoá vì diện lưu trữ',      'privacy',   true);

-- 12.5 Gán quyền cho vai trò.
--      Dẫn trực tiếp từ bốn ma trận quyền ở docs/06-phan-quyen.md mục 2.1 đến 2.7.
--      Ô "Có", "Phạm vi", "Duyệt" đều thành một dòng ở đây; phạm vi địa bàn và
--      bước phê duyệt kiểm ở chặng sau, không kiểm bằng sự có mặt của dòng này.
--      Ô "Không" không có dòng. Vai trò thứ năm statistics_officer chưa chốt nên
--      chưa có dòng nào (xem docs/03-mo-hinh-du-lieu.md mục 5.4).
INSERT INTO role_permission (role_code, permission_code) VALUES
  -- receiving_officer: Cán bộ tiếp nhận cấp xã: tiếp nhận, từ chối, yêu cầu bổ sung trong địa bàn
  ('receiving_officer', 'case.list'),
  ('receiving_officer', 'case.read'),
  ('receiving_officer', 'case.intake'),
  ('receiving_officer', 'case.reject'),
  ('receiving_officer', 'case.request_supplement'),
  ('receiving_officer', 'case.internal_note'),
  ('receiving_officer', 'case.document.download'),
  ('receiving_officer', 'case.print'),
  ('receiving_officer', 'parcel.read'),
  ('receiving_officer', 'listing.read_public'),
  ('receiving_officer', 'report.read'),
  ('receiving_officer', 'export.small'),
  ('receiving_officer', 'export.large'),
  ('receiving_officer', 'audit.read_own'),
  ('receiving_officer', 'account.identity.read'),
  ('receiving_officer', 'account.contact.update'),
  ('receiving_officer', 'privacy.data.read'),
  ('receiving_officer', 'privacy.data.export'),
  ('receiving_officer', 'privacy.consent.withdraw'),
  ('receiving_officer', 'privacy.data.erase_request'),
  ('receiving_officer', 'complaint.handle'),
  ('receiving_officer', 'admin_unit_mapping.read'),
  ('receiving_officer', 'data_quality.read'),
  ('receiving_officer', 'session.read_own'),
  ('receiving_officer', 'session.revoke_own'),
  ('receiving_officer', 'periodic_report.read'),
  ('receiving_officer', 'template.read'),
  ('receiving_officer', 'news.read_public'),
  -- verification_officer: Cán bộ xác thực: kiểm điều kiện Điều 55, duyệt, sửa dữ liệu pháp lý
  ('verification_officer', 'case.list'),
  ('verification_officer', 'case.read'),
  ('verification_officer', 'case.verify.claim'),
  ('verification_officer', 'case.eligibility.decide'),
  ('verification_officer', 'case.approve'),
  ('verification_officer', 'case.reject'),
  ('verification_officer', 'case.request_supplement'),
  ('verification_officer', 'case.reassign'),
  ('verification_officer', 'case.internal_note'),
  ('verification_officer', 'case.suspend'),
  ('verification_officer', 'case.document.download'),
  ('verification_officer', 'case.print'),
  ('verification_officer', 'parcel.read'),
  ('verification_officer', 'parcel.legal.update'),
  ('verification_officer', 'parcel.admin_unit.resolve'),
  ('verification_officer', 'parcel.sync.trigger'),
  ('verification_officer', 'parcel.sync.resolve'),
  ('verification_officer', 'restriction.create'),
  ('verification_officer', 'restriction.release'),
  ('verification_officer', 'listing.read_public'),
  ('verification_officer', 'listing.delist'),
  ('verification_officer', 'escrow.read'),
  ('verification_officer', 'escrow.release_order'),
  ('verification_officer', 'escrow.refund_order'),
  ('verification_officer', 'escrow.manual_match'),
  ('verification_officer', 'treasury.reconcile.read'),
  ('verification_officer', 'report.read'),
  ('verification_officer', 'export.small'),
  ('verification_officer', 'export.large'),
  ('verification_officer', 'audit.read_own'),
  ('verification_officer', 'account.identity.read'),
  ('verification_officer', 'account.contact.update'),
  ('verification_officer', 'privacy.data.read'),
  ('verification_officer', 'privacy.data.export'),
  ('verification_officer', 'privacy.consent.withdraw'),
  ('verification_officer', 'privacy.data.erase_request'),
  ('verification_officer', 'complaint.handle'),
  ('verification_officer', 'admin_unit_mapping.read'),
  ('verification_officer', 'admin_unit_mapping.update'),
  ('verification_officer', 'template.read'),
  ('verification_officer', 'session.read_own'),
  ('verification_officer', 'session.revoke_own'),
  ('verification_officer', 'privacy.request.handle'),
  ('verification_officer', 'retention.read'),
  ('verification_officer', 'data_quality.read'),
  ('verification_officer', 'data_quality.resolve'),
  ('verification_officer', 'news.read_public'),
  ('verification_officer', 'periodic_report.read'),
  ('verification_officer', 'periodic_report.prepare'),
  -- unit_leader: Lãnh đạo đơn vị: duyệt cấp hai, phê duyệt kết xuất, phát hành nội dung
  ('unit_leader', 'case.list'),
  ('unit_leader', 'case.read'),
  ('unit_leader', 'case.intake'),
  ('unit_leader', 'case.verify.claim'),
  ('unit_leader', 'case.eligibility.decide'),
  ('unit_leader', 'case.approve'),
  ('unit_leader', 'case.approve.dual'),
  ('unit_leader', 'case.reject'),
  ('unit_leader', 'case.request_supplement'),
  ('unit_leader', 'case.reassign'),
  ('unit_leader', 'case.bulk_assign'),
  ('unit_leader', 'case.internal_note'),
  ('unit_leader', 'case.suspend'),
  ('unit_leader', 'case.document.download'),
  ('unit_leader', 'case.print'),
  ('unit_leader', 'parcel.read'),
  ('unit_leader', 'parcel.legal.update'),
  ('unit_leader', 'parcel.admin_unit.resolve'),
  ('unit_leader', 'parcel.sync.trigger'),
  ('unit_leader', 'parcel.sync.resolve'),
  ('unit_leader', 'restriction.create'),
  ('unit_leader', 'restriction.release'),
  ('unit_leader', 'listing.read_public'),
  ('unit_leader', 'listing.delist'),
  ('unit_leader', 'escrow.read'),
  ('unit_leader', 'escrow.release_order'),
  ('unit_leader', 'escrow.refund_order'),
  ('unit_leader', 'escrow.manual_match'),
  ('unit_leader', 'treasury.reconcile.run'),
  ('unit_leader', 'treasury.reconcile.read'),
  ('unit_leader', 'report.read'),
  ('unit_leader', 'export.small'),
  ('unit_leader', 'export.large'),
  ('unit_leader', 'export.approve'),
  ('unit_leader', 'audit.read'),
  ('unit_leader', 'audit.export'),
  ('unit_leader', 'audit.read_own'),
  ('unit_leader', 'security.alert.read'),
  ('unit_leader', 'user.list'),
  ('unit_leader', 'account.identity.read'),
  ('unit_leader', 'account.contact.update'),
  ('unit_leader', 'privacy.data.read'),
  ('unit_leader', 'privacy.data.export'),
  ('unit_leader', 'privacy.consent.withdraw'),
  ('unit_leader', 'privacy.data.erase_request'),
  ('unit_leader', 'complaint.handle'),
  ('unit_leader', 'complaint.view_protected'),
  ('unit_leader', 'admin_unit_mapping.read'),
  ('unit_leader', 'admin_unit_mapping.update'),
  ('unit_leader', 'integration.log.read'),
  ('unit_leader', 'integration.log.verbose_enable'),
  ('unit_leader', 'integration.log.export'),
  ('unit_leader', 'template.read'),
  ('unit_leader', 'template.publish'),
  ('unit_leader', 'session.read_own'),
  ('unit_leader', 'session.revoke_own'),
  ('unit_leader', 'session.read_any'),
  ('unit_leader', 'session.revoke_any'),
  ('unit_leader', 'privacy.request.list'),
  ('unit_leader', 'privacy.request.handle'),
  ('unit_leader', 'privacy.request.refuse'),
  ('unit_leader', 'retention.read'),
  ('unit_leader', 'retention.destroy.confirm'),
  ('unit_leader', 'data_quality.read'),
  ('unit_leader', 'data_quality.resolve'),
  ('unit_leader', 'news.read_public'),
  ('unit_leader', 'news.draft'),
  ('unit_leader', 'news.publish'),
  ('unit_leader', 'periodic_report.read'),
  ('unit_leader', 'periodic_report.prepare'),
  ('unit_leader', 'periodic_report.finalize'),
  -- system_admin: Quản trị hệ thống: cấu hình và phân quyền, không xem nội dung hồ sơ
  ('system_admin', 'parcel.sync.trigger'),
  ('system_admin', 'listing.read_public'),
  ('system_admin', 'treasury.reconcile.run'),
  ('system_admin', 'audit.read'),
  ('system_admin', 'audit.export'),
  ('system_admin', 'audit.read_own'),
  ('system_admin', 'security.alert.read'),
  ('system_admin', 'user.list'),
  ('system_admin', 'user.manage'),
  ('system_admin', 'user.scope.assign'),
  ('system_admin', 'user.review.open'),
  ('system_admin', 'config.business_rule'),
  ('system_admin', 'config.automation'),
  ('system_admin', 'config.admin_unit'),
  ('system_admin', 'config.land_price'),
  ('system_admin', 'config.template'),
  ('system_admin', 'config.integration'),
  ('system_admin', 'account.identity.read'),
  ('system_admin', 'account.contact.update'),
  ('system_admin', 'privacy.data.read'),
  ('system_admin', 'privacy.data.export'),
  ('system_admin', 'privacy.consent.withdraw'),
  ('system_admin', 'privacy.data.erase_request'),
  ('system_admin', 'admin_unit_mapping.read'),
  ('system_admin', 'admin_unit_mapping.import'),
  ('system_admin', 'integration.log.read'),
  ('system_admin', 'integration.log.verbose_enable'),
  ('system_admin', 'integration.log.export'),
  ('system_admin', 'template.read'),
  ('system_admin', 'template.draft'),
  ('system_admin', 'session.read_own'),
  ('system_admin', 'session.revoke_own'),
  ('system_admin', 'session.read_any'),
  ('system_admin', 'session.revoke_any'),
  ('system_admin', 'retention.read'),
  ('system_admin', 'retention.policy.update'),
  ('system_admin', 'data_quality.read'),
  ('system_admin', 'data_quality.threshold.update'),
  ('system_admin', 'news.read_public'),
  ('system_admin', 'news.draft'),
  ('system_admin', 'periodic_report.read'),
  ('system_admin', 'periodic_report.schedule.update');

-- 12.11 Danh mục trường dữ liệu cá nhân kèm mục đích xử lý.
--       Dẫn từ docs/03-mo-hinh-du-lieu.md mục 2.6 và docs/09-bao-mat.md mục 9.4.
--       retention_policy_code để rỗng vì thời hạn lưu trữ từng nhóm tài liệu còn
--       [CẦN CHỐT] (Sở Nông nghiệp và Môi trường, bộ phận hành chính và lưu trữ).
INSERT INTO personal_data_field_catalog
  (code, table_name, column_name, display_name, data_category, processing_basis,
   purpose_text, legal_basis, storage_form, masking_rule, shown_to_subject,
   withdrawable, source_system, sort_order) VALUES
  ('citizen_national_id', 'citizen', 'national_id_enc', 'Số định danh cá nhân',
   'basic', 'legal_obligation',
   'Khớp công dân với chủ sử dụng trên hồ sơ địa chính và xác định đúng người trong hồ sơ giao dịch',
   'Luật Đất đai 2024 và Luật Kinh doanh bất động sản 2023 về chủ thể giao dịch',
   'encrypted', 'Hiện 4 chữ số đầu và 3 chữ số cuối', true, false, 'vneid', 1),
  ('citizen_full_name', 'citizen', 'full_name', 'Họ và tên',
   'basic', 'legal_obligation',
   'Ghi tên các bên trên hồ sơ và văn bản hành chính',
   'Luật Đất đai 2024 về thành phần hồ sơ',
   'plain', NULL, true, false, 'vneid', 2),
  ('citizen_date_of_birth', 'citizen', 'date_of_birth_enc', 'Ngày sinh',
   'basic', 'legal_obligation',
   'Phân biệt người trùng họ tên khi khớp chủ sử dụng',
   'Luật Đất đai 2024 về thành phần hồ sơ',
   'encrypted', 'Chỉ hiện năm', true, false, 'vneid', 3),
  ('citizen_phone', 'citizen', 'phone_enc', 'Số điện thoại',
   'basic', 'consent',
   'Gửi thông báo về tiến trình hồ sơ và yêu cầu bổ sung',
   'Khoản 1 Điều 11 Nghị định 13/2023/NĐ-CP',
   'encrypted', 'Hiện 4 số cuối', true, true, 'platform', 4),
  ('citizen_email', 'citizen', 'email_enc', 'Thư điện tử',
   'basic', 'consent',
   'Gửi thông báo và biên lai điện tử',
   'Khoản 1 Điều 11 Nghị định 13/2023/NĐ-CP',
   'encrypted', 'Hiện 2 ký tự đầu và toàn bộ miền', true, true, 'platform', 5),
  ('citizen_residence_unit', 'citizen', 'residence_admin_unit_code', 'Nơi thường trú',
   'basic', 'legal_obligation',
   'Xác định thẩm quyền xử lý theo địa bàn',
   'Luật Đất đai 2024 về thẩm quyền đăng ký đất đai',
   'plain', 'Chỉ hiện đến mức phường, xã', true, false, 'vneid', 6),
  ('case_party_national_id', 'case_party', 'national_id_enc',
   'Số định danh của bên tham gia hồ sơ',
   'basic', 'legal_obligation',
   'Xác định các bên trong hồ sơ giao dịch và kiểm điều kiện Điều 55',
   'Điều 55 Luật Kinh doanh bất động sản 2023',
   'encrypted', 'Hiện 4 chữ số đầu và 3 chữ số cuối', true, false, 'platform', 7),
  ('parcel_owner_national_id', 'parcel_owner', 'national_id_enc',
   'Số định danh của chủ sử dụng thửa đất',
   'basic', 'legal_obligation',
   'Khớp thửa đất với công dân đang đứng tên, bản sao đọc từ hồ sơ địa chính',
   'Luật Đất đai 2024 về hồ sơ địa chính',
   'encrypted', 'Hiện 4 chữ số đầu và 3 chữ số cuối', true, false, 'ilis', 8),
  ('organization_tax_code', 'organization', 'tax_code_enc', 'Mã số thuế tổ chức',
   'basic', 'legal_obligation',
   'Xác định tổ chức tham gia giao dịch và nghĩa vụ tài chính',
   'Luật Quản lý thuế 2019 về mã số thuế',
   'encrypted', 'Hiện 4 ký tự đầu và 4 ký tự cuối', true, false, 'vneid', 9),
  ('complaint_reporter_phone', 'complaint', 'reporter_phone_enc',
   'Số điện thoại người gửi tố cáo',
   'sensitive', 'legal_obligation',
   'Liên hệ xác minh nội dung tố cáo; danh tính được bảo vệ',
   'Luật Tố cáo 2018 về bảo vệ người tố cáo',
   'encrypted', 'Hiện 4 số cuối', false, false, 'platform', 10),
  ('delegation_content', 'delegation', 'scope_actions', 'Phạm vi và quan hệ uỷ quyền',
   'sensitive', 'contract_performance',
   'Xác định phạm vi người được uỷ quyền thay mặt công dân',
   'Bộ luật Dân sự 2015 về uỷ quyền',
   'plain', NULL, true, false, 'platform', 11),
  ('case_document_content', 'case_document', 'file_key', 'Nội dung tệp giấy tờ đã nộp',
   'sensitive', 'legal_obligation',
   'Thành phần hồ sơ bắt buộc của thủ tục hành chính',
   'Luật Đất đai 2024 về thành phần hồ sơ',
   'encrypted', 'Chỉ truy cập qua liên kết có thời hạn ngắn', true, false, 'platform', 12);
