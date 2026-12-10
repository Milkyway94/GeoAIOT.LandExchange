-- =============================================================================
-- Sàn giao dịch đất đai thành phố Cần Thơ — PostgreSQL 16 + PostGIS 3.4
-- db/transaction/migrations/V001__init.sql
--
-- Schema transaction, sở hữu: transaction-service.
-- Các bên và chi tiết hồ sơ, lịch sử trạng thái, phân công, kiểm Điều 55, cờ rủi
-- ro, yêu cầu bổ sung, mẫu lý do từ chối, tin rao bán, tài chính và tiền cọc,
-- khiếu nại, outbox, cấu hình hệ thống. Bảng transaction_case nằm ở shared.
-- Phụ thuộc: common, shared.
-- Quy ước chung (search_path, cột tham chiếu thay khoá ngoại): db/README.md.
-- =============================================================================

CREATE SCHEMA IF NOT EXISTS "transaction";
SET search_path TO "transaction", common, public;

-- -----------------------------------------------------------------------------
-- Enum chỉ schema này dùng
-- -----------------------------------------------------------------------------

-- Căn cứ thừa kế: theo di chúc hoặc theo pháp luật.
CREATE TYPE inheritance_basis AS ENUM ('will', 'law');
-- Kỳ trả tiền thuê.
CREATE TYPE lease_rent_cycle AS ENUM ('monthly', 'quarterly', 'yearly', 'lump_sum');
CREATE TYPE verification_result AS ENUM ('pass', 'fail', 'pending', 'manual_check');
CREATE TYPE verification_data_source AS ENUM (
  'ilis', 'national_population_db', 'ward_committee', 'enforcement_agency',
  'court', 'planning_db', 'officer_manual');
CREATE TYPE supplement_status AS ENUM ('open', 'fulfilled', 'expired', 'cancelled');

CREATE TYPE risk_flag_code AS ENUM (
  'low_price', 'quick_resale', 'land_accumulation', 'high_value',
  'owner_mismatch', 'area_mismatch');
CREATE TYPE risk_flag_status AS ENUM ('open', 'reviewed', 'dismissed');

CREATE TYPE listing_status AS ENUM (
  'pending_verification', 'published', 'deposited', 'completed',
  'delisted', 'expired', 'restricted');
CREATE TYPE listing_media_type AS ENUM ('image', 'document', 'floor_plan');

CREATE TYPE fee_type AS ENUM (
  'personal_income_tax', 'registration_fee', 'appraisal_fee',
  'change_registration_fee', 'notary_fee', 'other');
CREATE TYPE fee_payer_role AS ENUM ('transferor', 'transferee');
CREATE TYPE fee_status AS ENUM ('unpaid', 'pending_settlement', 'paid', 'waived', 'cancelled');

CREATE TYPE payment_method AS ENUM ('online_gateway', 'bank_transfer', 'counter');
CREATE TYPE payment_order_status AS ENUM (
  'created', 'pending', 'partially_paid', 'paid', 'expired', 'cancelled');
CREATE TYPE payment_txn_status AS ENUM (
  'created', 'pending', 'succeeded', 'failed', 'expired', 'refunded');

CREATE TYPE escrow_status AS ENUM ('holding', 'released', 'refunded', 'overdue', 'disputed');
CREATE TYPE escrow_movement_type AS ENUM ('deposit_in', 'release_out', 'refund_out', 'adjustment');
CREATE TYPE reconciliation_status AS ENUM (
  'matched', 'unmatched_reference', 'amount_mismatch',
  'missing_in_treasury', 'missing_in_platform', 'resolved');

CREATE TYPE complaint_type AS ENUM ('feedback', 'appeal', 'denunciation');
CREATE TYPE complaint_status AS ENUM (
  'draft', 'submitted', 'processing', 'answered', 'closed', 'rejected');

-- -----------------------------------------------------------------------------
-- Bảng, chỉ mục, trigger
-- -----------------------------------------------------------------------------

-- 3.10 Mẫu lý do từ chối. Căn cứ pháp lý là bắt buộc; công dân có quyền khiếu nại 30 ngày.
CREATE TABLE reject_reason (
  code                text PRIMARY KEY,
  name                text NOT NULL,
  description         text NOT NULL,
  legal_basis         text NOT NULL,
  related_condition   verification_condition_code,
  is_appealable       boolean NOT NULL DEFAULT true,
  appeal_days         integer NOT NULL DEFAULT 30,
  remediation_hint    text,
  sort_order          integer NOT NULL DEFAULT 0,
  is_active           boolean NOT NULL DEFAULT true,
  created_at          timestamptz NOT NULL DEFAULT now(),
  updated_at          timestamptz NOT NULL DEFAULT now(),
  version             integer NOT NULL DEFAULT 1,
  CONSTRAINT chk_reject_legal_basis CHECK (length(btrim(legal_basis)) > 0),
  CONSTRAINT chk_reject_appeal_days CHECK (appeal_days > 0)
);
CREATE TRIGGER trg_set_updated_at BEFORE UPDATE ON reject_reason
  FOR EACH ROW EXECUTE FUNCTION set_updated_at();

-- -----------------------------------------------------------------------------
-- 6. Nhóm hồ sơ giao dịch
-- -----------------------------------------------------------------------------

-- 6.0 Bộ đếm sinh mã hồ sơ. Lấy số bằng UPDATE ... RETURNING trong cùng giao
-- dịch với việc tạo hồ sơ để không nhảy số khi rollback.
CREATE TABLE case_code_sequence (
  admin_unit_code   text NOT NULL,  -- tham chiếu land_parcel.admin_unit(code), đồng bộ qua sự kiện, không khoá ngoại
  map_sheet_no      text NOT NULL,
  next_value        integer NOT NULL DEFAULT 1,
  updated_at        timestamptz NOT NULL DEFAULT now(),
  PRIMARY KEY (admin_unit_code, map_sheet_no),
  CONSTRAINT chk_case_seq_positive CHECK (next_value > 0)
);

-- 6.2 Các bên tham gia hồ sơ. Giấy tờ nhân thân lấy từ VNeID, công dân không phải nộp.
CREATE TABLE case_party (
  id                            uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  case_id                       uuid NOT NULL REFERENCES shared.transaction_case(id),
  role                          case_party_role NOT NULL,
  party_kind                    party_kind NOT NULL DEFAULT 'citizen',
  citizen_id                    uuid,  -- tham chiếu identity.citizen(id), đồng bộ qua sự kiện, không khoá ngoại
  organization_id               uuid,  -- tham chiếu identity.organization(id), đồng bộ qua sự kiện, không khoá ngoại
  full_name                     text NOT NULL,
  national_id_enc               bytea,
  national_id_hash              bytea,
  national_id_masked            text,
  residence_admin_unit_code     text,  -- tham chiếu land_parcel.admin_unit(code), đồng bộ qua sự kiện, không khoá ngoại
  phone_masked                  text,
  vneid_verified                boolean NOT NULL DEFAULT false,
  vneid_verified_at             timestamptz,
  vneid_session_ref             text,
  owner_match_status            text NOT NULL DEFAULT 'pending',
  marital_status_note           text,
  share_pct                     numeric(7,4),
  share_area_m2                 numeric(14,2),
  relation_to_subject           text,
  delegation_id                 uuid,  -- tham chiếu identity.delegation(id), đồng bộ qua sự kiện, không khoá ngoại
  signed_at                     timestamptz,
  created_at                    timestamptz NOT NULL DEFAULT now(),
  updated_at                    timestamptz NOT NULL DEFAULT now(),
  version                       integer NOT NULL DEFAULT 1,
  CONSTRAINT chk_party_owner_match CHECK (owner_match_status IN
    ('pending', 'matched', 'name_mismatch', 'not_owner')),
  CONSTRAINT chk_party_identity CHECK (
    party_kind = 'organization' OR citizen_id IS NOT NULL OR full_name IS NOT NULL),
  CONSTRAINT chk_party_share_pct CHECK (
    share_pct IS NULL OR (share_pct > 0 AND share_pct <= 100)),
  CONSTRAINT chk_party_share_area CHECK (share_area_m2 IS NULL OR share_area_m2 > 0)
);
COMMENT ON COLUMN case_party.share_pct IS 'Tỷ lệ phần nhận, dùng cho thừa kế nhiều người nhận và tặng cho một phần. Tổng các dòng vai heir phải bằng 100 (BR-081).';
COMMENT ON COLUMN case_party.share_area_m2 IS 'Phần nhận tính bằng diện tích, khi các bên chia theo diện tích thay vì theo tỷ lệ.';
COMMENT ON COLUMN case_party.relation_to_subject IS 'Quan hệ với người để lại di sản hoặc với bên tặng cho, phục vụ xét miễn thuế. Danh mục quan hệ chờ cơ quan thuế chốt.';
COMMENT ON COLUMN case_party.vneid_session_ref IS 'Mã phiên xác thực VNeID; không lưu dữ liệu sinh trắc.';
CREATE UNIQUE INDEX uq_case_party
  ON case_party (case_id, role, COALESCE(citizen_id, '00000000-0000-0000-0000-000000000000'::uuid));
CREATE INDEX idx_case_party_case ON case_party (case_id, role);
-- Phục vụ cờ rủi ro gom đất: đếm số thửa một cá nhân nhận chuyển nhượng trong 12 tháng
CREATE INDEX idx_case_party_nid_role ON case_party (national_id_hash, role, created_at DESC);
CREATE TRIGGER trg_set_updated_at BEFORE UPDATE ON case_party
  FOR EACH ROW EXECUTE FUNCTION set_updated_at();

-- 6.11 Điều khoản thế chấp. Một dòng cho một hồ sơ case_type = 'mortgage'.
-- Tách bảng riêng thay vì nhồi cột vào transaction_case: các cột này chỉ có nghĩa
-- với một hình thức, để chung sẽ là cột rỗng trên phần lớn số dòng và không đặt
-- được NOT NULL ở đâu cả.
CREATE TABLE case_mortgage_detail (
  id                          uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  case_id                     uuid NOT NULL UNIQUE REFERENCES shared.transaction_case(id),
  mortgagee_party_id          uuid NOT NULL REFERENCES case_party(id),
  credit_institution_name     text NOT NULL,
  credit_institution_code     text,
  secured_amount_vnd          numeric(18,0) NOT NULL,
  term_from                   date NOT NULL,
  term_to                     date,
  term_note                   text,
  registration_no             text,
  registered_at               timestamptz,
  release_document_no         text,
  released_at                 timestamptz,
  created_at                  timestamptz NOT NULL DEFAULT now(),
  updated_at                  timestamptz NOT NULL DEFAULT now(),
  version                     integer NOT NULL DEFAULT 1,
  CONSTRAINT chk_mortgage_amount CHECK (secured_amount_vnd > 0),
  CONSTRAINT chk_mortgage_term CHECK (term_to IS NULL OR term_to > term_from)
);
COMMENT ON TABLE case_mortgage_detail IS 'Điều khoản hợp đồng thế chấp. Bên nhận thế chấp là một dòng case_party vai mortgagee, không lưu trùng ở đây.';
COMMENT ON COLUMN case_mortgage_detail.credit_institution_name IS 'Tên tổ chức tín dụng chốt tại thời điểm nộp hồ sơ, không đổi khi tổ chức đổi tên về sau.';
COMMENT ON COLUMN case_mortgage_detail.term_to IS 'Rỗng khi hợp đồng ghi thời hạn theo nghĩa vụ được bảo đảm; khi đó ghi rõ ở term_note.';
COMMENT ON COLUMN case_mortgage_detail.registration_no IS 'Số đăng ký thế chấp do cơ quan đăng ký đất đai cấp ở bước 7.';
CREATE INDEX idx_mortgage_party ON case_mortgage_detail (mortgagee_party_id);
CREATE TRIGGER trg_set_updated_at BEFORE UPDATE ON case_mortgage_detail
  FOR EACH ROW EXECUTE FUNCTION set_updated_at();

-- 6.12 Điều khoản cho thuê. Một dòng cho một hồ sơ case_type = 'lease'.
CREATE TABLE case_lease_detail (
  id                      uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  case_id                 uuid NOT NULL UNIQUE REFERENCES shared.transaction_case(id),
  lessee_party_id         uuid NOT NULL REFERENCES case_party(id),
  lease_from              date NOT NULL,
  lease_to                date NOT NULL,
  rent_amount_vnd         numeric(18,0) NOT NULL,
  rent_cycle              lease_rent_cycle NOT NULL,
  rent_note               text,
  sublease_allowed        boolean NOT NULL DEFAULT false,
  created_at              timestamptz NOT NULL DEFAULT now(),
  updated_at              timestamptz NOT NULL DEFAULT now(),
  version                 integer NOT NULL DEFAULT 1,
  CONSTRAINT chk_lease_period CHECK (lease_to > lease_from),
  CONSTRAINT chk_lease_rent CHECK (rent_amount_vnd > 0)
);
COMMENT ON TABLE case_lease_detail IS 'Điều khoản hợp đồng thuê quyền sử dụng đất.';
COMMENT ON COLUMN case_lease_detail.lease_to IS 'Không được vượt land_parcel.term_end_date khi thửa có thời hạn (BR-082), kiểm bằng trigger trg_lease_within_parcel_term.';
CREATE INDEX idx_lease_party ON case_lease_detail (lessee_party_id);
CREATE INDEX idx_lease_expiry ON case_lease_detail (lease_to);
CREATE TRIGGER trg_set_updated_at BEFORE UPDATE ON case_lease_detail
  FOR EACH ROW EXECUTE FUNCTION set_updated_at();

-- 6.13 Căn cứ thừa kế. Một dòng cho một hồ sơ case_type = 'inheritance'.
-- Người nhận và tỷ lệ phần nhận nằm ở case_party (nhiều dòng vai heir).
CREATE TABLE case_inheritance_detail (
  id                          uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  case_id                     uuid NOT NULL UNIQUE REFERENCES shared.transaction_case(id),
  decedent_party_id           uuid NOT NULL REFERENCES case_party(id),
  basis                       inheritance_basis NOT NULL,
  will_document_no            text,
  will_notary_organization    text,
  declaration_document_no     text,
  declaration_notarized_at    timestamptz,
  share_mode                  text NOT NULL DEFAULT 'percentage',
  created_at                  timestamptz NOT NULL DEFAULT now(),
  updated_at                  timestamptz NOT NULL DEFAULT now(),
  version                     integer NOT NULL DEFAULT 1,
  CONSTRAINT chk_inheritance_will CHECK (basis <> 'will' OR will_document_no IS NOT NULL),
  CONSTRAINT chk_inheritance_share_mode CHECK (share_mode IN ('percentage', 'area'))
);
COMMENT ON TABLE case_inheritance_detail IS 'Căn cứ thừa kế: theo di chúc hoặc theo pháp luật.';
COMMENT ON COLUMN case_inheritance_detail.share_mode IS 'percentage: chia theo tỷ lệ, dùng case_party.share_pct. area: chia theo diện tích, dùng case_party.share_area_m2.';
CREATE TRIGGER trg_set_updated_at BEFORE UPDATE ON case_inheritance_detail
  FOR EACH ROW EXECUTE FUNCTION set_updated_at();

-- Thời hạn thuê phải nằm trong thời hạn sử dụng đất còn lại (BR-082).
-- Không đặt được thành CHECK vì phải đọc bảng khác.
CREATE OR REPLACE FUNCTION check_lease_within_parcel_term() RETURNS trigger
LANGUAGE plpgsql
SET search_path = "transaction", shared, common, public
AS $$
DECLARE
  p record;
BEGIN
  SELECT lp.term_type, lp.term_end_date INTO p
  FROM transaction_case tc JOIN land_parcel lp ON lp.id = tc.parcel_id
  WHERE tc.id = NEW.case_id;

  IF p.term_type = 'fixed_term' AND NEW.lease_to > p.term_end_date THEN
    RAISE EXCEPTION 'Thoi han thue den % vuot thoi han su dung dat den %',
      NEW.lease_to, p.term_end_date
      USING ERRCODE = 'integrity_constraint_violation';
  END IF;
  RETURN NEW;
END;
$$;

CREATE TRIGGER trg_lease_within_parcel_term
  BEFORE INSERT OR UPDATE OF lease_to ON case_lease_detail
  FOR EACH ROW EXECUTE FUNCTION check_lease_within_parcel_term();

-- Tổng tỷ lệ phần nhận của những người nhận thừa kế phải bằng đúng 100% (BR-081).
-- Kiểm ở mức câu lệnh, không ở mức dòng, vì chỉ đủ 100% sau khi đã chèn hết các dòng.
CREATE OR REPLACE FUNCTION check_heir_share_total() RETURNS trigger
LANGUAGE plpgsql
SET search_path = "transaction", shared, common, public
AS $$
DECLARE
  r record;
BEGIN
  FOR r IN
    SELECT tc.id, tc.case_code, cid.share_mode,
           COALESCE(sum(cp.share_pct), 0)    AS total_pct,
           COALESCE(sum(cp.share_area_m2), 0) AS total_area,
           lp.area_m2
    FROM transaction_case tc
    JOIN case_inheritance_detail cid ON cid.case_id = tc.id
    JOIN land_parcel lp ON lp.id = tc.parcel_id
    LEFT JOIN case_party cp ON cp.case_id = tc.id AND cp.role = 'heir'
    WHERE tc.case_type = 'inheritance'
      AND tc.state NOT IN ('draft', 'rejected', 'returned', 'cancelled')
      AND tc.id IN (SELECT case_id FROM new_rows)
    GROUP BY tc.id, tc.case_code, cid.share_mode, lp.area_m2
  LOOP
    IF r.share_mode = 'percentage' AND r.total_pct <> 100 THEN
      RAISE EXCEPTION 'Ho so thua ke %: tong ty le phan nhan la %, phai bang 100',
        r.case_code, r.total_pct
        USING ERRCODE = 'integrity_constraint_violation';
    END IF;
    IF r.share_mode = 'area' AND r.total_area <> r.area_m2 THEN
      RAISE EXCEPTION 'Ho so thua ke %: tong dien tich phan nhan la %, phai bang dien tich thua %',
        r.case_code, r.total_area, r.area_m2
        USING ERRCODE = 'integrity_constraint_violation';
    END IF;
  END LOOP;
  RETURN NULL;
END;
$$;

-- PostgreSQL không cho khai bảng chuyển tiếp (REFERENCING) trên trigger có nhiều hơn
-- một sự kiện, nên phải tách thành ba trigger riêng. Phải có cả nhánh DELETE: xoá bớt
-- một người nhận cũng làm tổng phần nhận khác 100%.
CREATE TRIGGER trg_heir_share_total_ins
  AFTER INSERT ON case_party
  REFERENCING NEW TABLE AS new_rows
  FOR EACH STATEMENT EXECUTE FUNCTION check_heir_share_total();

CREATE TRIGGER trg_heir_share_total_upd
  AFTER UPDATE ON case_party
  REFERENCING NEW TABLE AS new_rows
  FOR EACH STATEMENT EXECUTE FUNCTION check_heir_share_total();

CREATE TRIGGER trg_heir_share_total_del
  AFTER DELETE ON case_party
  REFERENCING OLD TABLE AS new_rows
  FOR EACH STATEMENT EXECUTE FUNCTION check_heir_share_total();

-- 6.3 Yêu cầu bổ sung hồ sơ. Hạn 15 ngày, quá hạn thì hồ sơ bị trả lại.
-- Thời gian chờ bổ sung không tính vào thời hạn xử lý.
CREATE TABLE supplement_request (
  id                          uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  case_id                     uuid NOT NULL REFERENCES shared.transaction_case(id),
  requested_by                uuid NOT NULL,  -- tham chiếu identity.officer(id), đồng bộ qua sự kiện, không khoá ngoại
  requested_document_types    text[] NOT NULL,
  reason_text                 text NOT NULL,
  requested_at                timestamptz NOT NULL DEFAULT now(),
  due_at                      timestamptz NOT NULL,
  status                      supplement_status NOT NULL DEFAULT 'open',
  fulfilled_at                timestamptz,
  reminder_sent_count         smallint NOT NULL DEFAULT 0,
  last_reminder_at            timestamptz,
  sla_pause_started_at        timestamptz,
  sla_pause_seconds           bigint,
  created_at                  timestamptz NOT NULL DEFAULT now(),
  updated_at                  timestamptz NOT NULL DEFAULT now(),
  version                     integer NOT NULL DEFAULT 1,
  CONSTRAINT chk_supplement_due CHECK (due_at > requested_at),
  CONSTRAINT chk_supplement_types CHECK (array_length(requested_document_types, 1) >= 1)
);
CREATE INDEX idx_supplement_open_due ON supplement_request (due_at) WHERE status = 'open';
CREATE INDEX idx_supplement_case ON supplement_request (case_id, status);
CREATE TRIGGER trg_set_updated_at BEFORE UPDATE ON supplement_request
  FOR EACH ROW EXECUTE FUNCTION set_updated_at();

-- 6.5 Lịch sử trạng thái và quyết định. Bảng bất biến: chỉ INSERT và SELECT.
-- Duyệt và từ chối bắt buộc có chữ ký số cá nhân (signature_id).
CREATE TABLE case_state_history (
  id                        uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  case_id                   uuid NOT NULL REFERENCES shared.transaction_case(id),
  from_state                case_state,
  to_state                  case_state NOT NULL,
  action_code               text NOT NULL,
  actor_kind                text NOT NULL,
  actor_officer_id          uuid,  -- tham chiếu identity.officer(id), đồng bộ qua sự kiện, không khoá ngoại
  actor_citizen_id          uuid,  -- tham chiếu identity.citizen(id), đồng bộ qua sự kiện, không khoá ngoại
  actor_role_code           text,  -- tham chiếu identity.role(code), đồng bộ qua sự kiện, không khoá ngoại
  reject_reason_code        text REFERENCES reject_reason(code),
  reason_text               text,
  legal_basis_snapshot      text,
  signature_id              text,
  signed_document_key       text,
  changed_fields            jsonb,
  is_internal_note          boolean NOT NULL DEFAULT false,
  visible_to_citizen        boolean NOT NULL DEFAULT true,
  client_ip                 inet,
  occurred_at               timestamptz NOT NULL DEFAULT now(),
  created_at                timestamptz NOT NULL DEFAULT now(),
  CONSTRAINT chk_csh_actor_kind CHECK (actor_kind IN ('citizen', 'officer', 'system')),
  CONSTRAINT chk_csh_action CHECK (action_code IN
    ('submit', 'receive', 'assign', 'approve', 'reject', 'request_supplement',
     'fulfil_supplement', 'suspend', 'resume', 'return', 'cancel', 'publish',
     'deposit', 'notarize', 'register', 'complete', 'leader_approve', 'data_edit')),
  CONSTRAINT chk_csh_reject_reason CHECK (action_code <> 'reject' OR reject_reason_code IS NOT NULL),
  CONSTRAINT chk_csh_signature CHECK (action_code NOT IN ('approve', 'reject') OR signature_id IS NOT NULL),
  CONSTRAINT chk_csh_officer CHECK (actor_kind <> 'officer' OR actor_officer_id IS NOT NULL)
);
COMMENT ON TABLE case_state_history IS 'Bản ghi gốc của mọi quyết định trên hồ sơ. Bất biến.';
CREATE INDEX idx_csh_case ON case_state_history (case_id, occurred_at DESC);
CREATE INDEX idx_csh_officer ON case_state_history (actor_officer_id, occurred_at DESC);
CREATE TRIGGER trg_case_state_history_immutable
  BEFORE UPDATE OR DELETE ON case_state_history
  FOR EACH ROW EXECUTE FUNCTION forbid_update_delete();

-- 6.6 Phân công cán bộ. Tự phân công theo địa bàn; tự cân đối tải khi một cán bộ
-- vượt ngưỡng officer_case_load_limit.
CREATE TABLE case_assignment (
  id                  uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  case_id             uuid NOT NULL REFERENCES shared.transaction_case(id),
  officer_id          uuid NOT NULL,  -- tham chiếu identity.officer(id), đồng bộ qua sự kiện, không khoá ngoại
  role_code           text NOT NULL,  -- tham chiếu identity.role(code), đồng bộ qua sự kiện, không khoá ngoại
  assignment_reason   text NOT NULL DEFAULT 'auto_by_area',
  assigned_by         uuid,  -- tham chiếu identity.officer(id), đồng bộ qua sự kiện, không khoá ngoại
  assigned_at         timestamptz NOT NULL DEFAULT now(),
  released_at         timestamptz,
  note                text,
  created_at          timestamptz NOT NULL DEFAULT now(),
  updated_at          timestamptz NOT NULL DEFAULT now(),
  version             integer NOT NULL DEFAULT 1,
  CONSTRAINT chk_assignment_reason CHECK (assignment_reason IN
    ('auto_by_area', 'auto_rebalance', 'manual', 'reassign'))
);
CREATE UNIQUE INDEX uq_assignment_active
  ON case_assignment (case_id, role_code) WHERE released_at IS NULL;
CREATE INDEX idx_assignment_officer_active
  ON case_assignment (officer_id) WHERE released_at IS NULL;
CREATE TRIGGER trg_set_updated_at BEFORE UPDATE ON case_assignment
  FOR EACH ROW EXECUTE FUNCTION set_updated_at();

-- 6.7 Kiểm 4 điều kiện Điều 55 Luật Kinh doanh bất động sản 2023. Mỗi điều kiện
-- một dòng. is_preliminary = true là tiền kiểm tự động lúc công dân khai;
-- false là kết quả chính thức do cán bộ xác thực ghi.
CREATE TABLE verification_check (
  id                        uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  case_id                   uuid NOT NULL REFERENCES shared.transaction_case(id),
  condition_code            verification_condition_code NOT NULL,
  legal_clause              text NOT NULL,
  result                    verification_result NOT NULL DEFAULT 'pending',
  is_preliminary            boolean NOT NULL DEFAULT true,
  data_source               verification_data_source NOT NULL,
  source_reference          text,
  source_snapshot           jsonb,
  evidence_note             text,
  related_restriction_id    uuid,  -- tham chiếu land_parcel.parcel_restriction(id), đồng bộ qua sự kiện, không khoá ngoại
  checked_by                uuid,  -- tham chiếu identity.officer(id), đồng bộ qua sự kiện, không khoá ngoại
  checked_at                timestamptz,
  created_at                timestamptz NOT NULL DEFAULT now(),
  updated_at                timestamptz NOT NULL DEFAULT now(),
  version                   integer NOT NULL DEFAULT 1,
  CONSTRAINT uq_verification_check UNIQUE (case_id, condition_code, is_preliminary),
  CONSTRAINT chk_verification_official CHECK (is_preliminary = true OR checked_by IS NOT NULL)
);
COMMENT ON COLUMN verification_check.source_snapshot IS 'Ảnh dữ liệu đọc trực tiếp tại thời điểm kiểm, để chứng minh cán bộ quyết định trên dữ liệu nào.';
CREATE INDEX idx_verification_case ON verification_check (case_id, condition_code);
CREATE TRIGGER trg_set_updated_at BEFORE UPDATE ON verification_check
  FOR EACH ROW EXECUTE FUNCTION set_updated_at();

-- 6.8 Cờ rủi ro sinh tự động theo ngưỡng kiểm soát trong system_setting
CREATE TABLE case_risk_flag (
  id              uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  case_id         uuid NOT NULL REFERENCES shared.transaction_case(id),
  flag_code       risk_flag_code NOT NULL,
  severity        text NOT NULL DEFAULT 'warning',
  detected_value  jsonb NOT NULL DEFAULT '{}'::jsonb,
  threshold_value jsonb NOT NULL DEFAULT '{}'::jsonb,
  message         text NOT NULL,
  status          risk_flag_status NOT NULL DEFAULT 'open',
  reviewed_by     uuid,  -- tham chiếu identity.officer(id), đồng bộ qua sự kiện, không khoá ngoại
  reviewed_at     timestamptz,
  review_note     text,
  detected_at     timestamptz NOT NULL DEFAULT now(),
  created_at      timestamptz NOT NULL DEFAULT now(),
  updated_at      timestamptz NOT NULL DEFAULT now(),
  version         integer NOT NULL DEFAULT 1,
  CONSTRAINT uq_risk_flag UNIQUE (case_id, flag_code),
  CONSTRAINT chk_risk_severity CHECK (severity IN ('info', 'warning', 'critical')),
  CONSTRAINT chk_risk_dismissed CHECK (status <> 'dismissed' OR review_note IS NOT NULL)
);
CREATE INDEX idx_risk_open ON case_risk_flag (status, flag_code) WHERE status = 'open';
CREATE TRIGGER trg_set_updated_at BEFORE UPDATE ON case_risk_flag
  FOR EACH ROW EXECUTE FUNCTION set_updated_at();

-- -----------------------------------------------------------------------------
-- 7. Nhóm tin rao bán. Tin chỉ sinh ra từ hồ sơ giao dịch ở bước công bố.
-- -----------------------------------------------------------------------------

CREATE TABLE listing (
  id                        uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  case_id                   uuid NOT NULL UNIQUE REFERENCES shared.transaction_case(id),
  parcel_id                 uuid NOT NULL,  -- tham chiếu shared.land_parcel(id), đồng bộ qua sự kiện, không khoá ngoại
  admin_unit_code           text NOT NULL,  -- tham chiếu land_parcel.admin_unit(code), đồng bộ qua sự kiện, không khoá ngoại
  land_type_code            text NOT NULL,  -- tham chiếu land_parcel.land_type(code), đồng bộ qua sự kiện, không khoá ngoại
  title                     text NOT NULL,
  description               text,
  address_display           text NOT NULL,
  area_m2                   numeric(14,2) NOT NULL,
  price_vnd                 numeric(18,0) NOT NULL,
  price_per_m2              numeric(18,0) NOT NULL,
  status                    listing_status NOT NULL DEFAULT 'pending_verification',
  article55_passed_count    smallint NOT NULL DEFAULT 0,
  verified_by_agency        text,
  verified_at               timestamptz,
  show_contact_phone        boolean NOT NULL DEFAULT false,
  contact_phone_masked      text,
  view_count                integer NOT NULL DEFAULT 0,
  saved_count               integer NOT NULL DEFAULT 0,
  published_at              timestamptz,
  expires_at                timestamptz,
  delisted_at               timestamptz,
  delist_reason             text,
  deleted_at                timestamptz,
  created_at                timestamptz NOT NULL DEFAULT now(),
  updated_at                timestamptz NOT NULL DEFAULT now(),
  version                   integer NOT NULL DEFAULT 1,
  CONSTRAINT chk_listing_price CHECK (price_vnd > 0 AND price_per_m2 > 0),
  CONSTRAINT chk_listing_article55 CHECK (article55_passed_count BETWEEN 0 AND 4)
);
CREATE INDEX idx_listing_search ON listing (status, admin_unit_code, land_type_code)
  WHERE deleted_at IS NULL;
CREATE INDEX idx_listing_price ON listing (status, price_vnd)
  WHERE deleted_at IS NULL AND status = 'published';
CREATE INDEX idx_listing_recent ON listing (published_at DESC) WHERE deleted_at IS NULL;
CREATE INDEX idx_listing_address_trgm ON listing USING GIN (address_display gin_trgm_ops);
CREATE TRIGGER trg_set_updated_at BEFORE UPDATE ON listing
  FOR EACH ROW EXECUTE FUNCTION set_updated_at();

-- Ảnh tin rao bán không được chứa ảnh Giấy chứng nhận hay giấy tờ nhân thân;
-- quy tắc này kiểm ở tầng ứng dụng khi tải lên.
CREATE TABLE listing_media (
  id              uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  listing_id      uuid NOT NULL REFERENCES listing(id),
  media_type      listing_media_type NOT NULL DEFAULT 'image',
  storage_key     text NOT NULL,
  thumbnail_key   text,
  caption         text,
  sort_order      integer NOT NULL DEFAULT 0,
  is_cover        boolean NOT NULL DEFAULT false,
  size_bytes      bigint NOT NULL,
  mime_type       text NOT NULL,
  deleted_at      timestamptz,
  created_at      timestamptz NOT NULL DEFAULT now(),
  updated_at      timestamptz NOT NULL DEFAULT now(),
  version         integer NOT NULL DEFAULT 1,
  CONSTRAINT chk_media_size CHECK (size_bytes > 0)
);
CREATE UNIQUE INDEX uq_listing_cover
  ON listing_media (listing_id) WHERE is_cover = true AND deleted_at IS NULL;
CREATE INDEX idx_listing_media ON listing_media (listing_id, sort_order)
  WHERE deleted_at IS NULL;
CREATE TRIGGER trg_set_updated_at BEFORE UPDATE ON listing_media
  FOR EACH ROW EXECUTE FUNCTION set_updated_at();

-- Lượt xem tin, phân vùng theo tháng, giữ 24 tháng.
-- Không lưu địa chỉ IP của người xem không đăng nhập.
CREATE TABLE listing_view (
  id              uuid NOT NULL DEFAULT gen_random_uuid(),
  listing_id      uuid NOT NULL REFERENCES listing(id),
  citizen_id      uuid,  -- tham chiếu identity.citizen(id), đồng bộ qua sự kiện, không khoá ngoại
  session_hash    bytea,
  source          text,
  viewed_at       timestamptz NOT NULL DEFAULT now(),
  PRIMARY KEY (id, viewed_at),
  CONSTRAINT chk_view_source CHECK (source IS NULL OR source IN ('search', 'map', 'direct', 'saved'))
) PARTITION BY RANGE (viewed_at);

CREATE TABLE listing_view_2026m12 PARTITION OF listing_view
  FOR VALUES FROM ('2026-12-01 00:00:00+07') TO ('2027-01-01 00:00:00+07');
CREATE TABLE listing_view_2027m01 PARTITION OF listing_view
  FOR VALUES FROM ('2027-01-01 00:00:00+07') TO ('2027-02-01 00:00:00+07');
CREATE INDEX idx_listing_view_listing ON listing_view (listing_id, viewed_at DESC);

CREATE TABLE saved_listing (
  citizen_id            uuid NOT NULL,  -- tham chiếu identity.citizen(id), đồng bộ qua sự kiện, không khoá ngoại
  listing_id            uuid NOT NULL REFERENCES listing(id),
  notify_price_change   boolean NOT NULL DEFAULT true,
  notify_delisted       boolean NOT NULL DEFAULT true,
  price_at_save_vnd     numeric(18,0),
  note                  text,
  deleted_at            timestamptz,
  created_at            timestamptz NOT NULL DEFAULT now(),
  updated_at            timestamptz NOT NULL DEFAULT now(),
  PRIMARY KEY (citizen_id, listing_id)
);
CREATE INDEX idx_saved_listing_citizen ON saved_listing (citizen_id) WHERE deleted_at IS NULL;
CREATE TRIGGER trg_set_updated_at BEFORE UPDATE ON saved_listing
  FOR EACH ROW EXECUTE FUNCTION set_updated_at();

-- -----------------------------------------------------------------------------
-- 8. Nhóm tài chính
--    Sàn không giữ tiền. Các bảng này ghi nhận trạng thái nghĩa vụ và biến động
--    đã xảy ra ở tài khoản Kho bạc Nhà nước, không phải sổ quỹ của sàn.
-- -----------------------------------------------------------------------------

-- 8.1 Đơn nộp tiền (tạo trước fee_item vì fee_item tham chiếu tới đơn)
CREATE TABLE payment_order (
  id                    uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  order_code            text NOT NULL UNIQUE,
  case_id               uuid NOT NULL REFERENCES shared.transaction_case(id),
  payer_party_id        uuid NOT NULL,
  payer_citizen_id      uuid,  -- tham chiếu identity.citizen(id), đồng bộ qua sự kiện, không khoá ngoại
  total_amount_vnd      numeric(18,0) NOT NULL,
  method                payment_method NOT NULL,
  status                payment_order_status NOT NULL DEFAULT 'created',
  transfer_memo         text,
  beneficiary_name      text NOT NULL,
  beneficiary_account   text NOT NULL,
  idempotency_key       text NOT NULL UNIQUE,
  expires_at            timestamptz,
  paid_at               timestamptz,
  created_at            timestamptz NOT NULL DEFAULT now(),
  updated_at            timestamptz NOT NULL DEFAULT now(),
  version               integer NOT NULL DEFAULT 1,
  CONSTRAINT chk_order_amount CHECK (total_amount_vnd > 0),
  CONSTRAINT fk_order_party FOREIGN KEY (payer_party_id) REFERENCES case_party(id)
);
COMMENT ON COLUMN payment_order.transfer_memo IS 'Nội dung chuyển khoản phải ghi để đối soát tự động khớp mã hồ sơ.';
CREATE INDEX idx_order_case ON payment_order (case_id, status);
CREATE TRIGGER trg_set_updated_at BEFORE UPDATE ON payment_order
  FOR EACH ROW EXECUTE FUNCTION set_updated_at();

-- 8.2 Khoản phải nộp. Số tiền thuế và lệ phí do Chi cục Thuế xác định;
-- sàn không tự tính lại.
CREATE TABLE fee_item (
  id                  uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  case_id             uuid NOT NULL REFERENCES shared.transaction_case(id),
  fee_type            fee_type NOT NULL,
  name                text NOT NULL,
  rate_desc           text,
  budget_sub_item     text,
  amount_vnd          numeric(18,0) NOT NULL,
  payer_role          fee_payer_role NOT NULL,
  payer_party_id      uuid NOT NULL REFERENCES case_party(id),
  status              fee_status NOT NULL DEFAULT 'unpaid',
  determined_by       text,
  determined_at       timestamptz,
  tax_notice_no       text,
  due_at              timestamptz,
  payment_order_id    uuid REFERENCES payment_order(id),
  paid_at             timestamptz,
  waive_reason        text,
  created_at          timestamptz NOT NULL DEFAULT now(),
  updated_at          timestamptz NOT NULL DEFAULT now(),
  version             integer NOT NULL DEFAULT 1,
  CONSTRAINT uq_fee_item UNIQUE (case_id, fee_type, payer_role),
  CONSTRAINT chk_fee_amount CHECK (amount_vnd >= 0),
  CONSTRAINT chk_fee_waived CHECK (status <> 'waived' OR waive_reason IS NOT NULL),
  CONSTRAINT chk_fee_determined_by CHECK (determined_by IS NULL OR determined_by IN
    ('tax_office', 'platform_schedule', 'officer_manual'))
);
COMMENT ON COLUMN fee_item.budget_sub_item IS 'Tiểu mục mục lục ngân sách để Kho bạc hạch toán đúng.';
CREATE INDEX idx_fee_case_status ON fee_item (case_id, status);
CREATE INDEX idx_fee_unpaid_due ON fee_item (status, due_at) WHERE status = 'unpaid';
CREATE TRIGGER trg_set_updated_at BEFORE UPDATE ON fee_item
  FOR EACH ROW EXECUTE FUNCTION set_updated_at();

-- 8.3 Lần nộp tiền. Trạng thái chỉ chuyển một chiều; succeeded là trạng thái cuối.
-- Webhook đến sau khi đã succeeded được lưu vào raw_callback và bỏ qua về nghiệp vụ.
CREATE TABLE payment_transaction (
  id                          uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  payment_order_id            uuid NOT NULL REFERENCES payment_order(id),
  receipt_no                  text,
  amount_vnd                  numeric(18,0) NOT NULL,
  method                      payment_method NOT NULL,
  channel_name                text,
  status                      payment_txn_status NOT NULL DEFAULT 'created',
  provider_code               text,
  provider_txn_ref            text,
  idempotency_key             text NOT NULL UNIQUE,
  raw_callback                jsonb,
  callback_signature_valid    boolean,
  receipt_document_key        text,
  initiated_at                timestamptz NOT NULL DEFAULT now(),
  settled_at                  timestamptz,
  failure_code                text,
  failure_message             text,
  created_at                  timestamptz NOT NULL DEFAULT now(),
  updated_at                  timestamptz NOT NULL DEFAULT now(),
  version                     integer NOT NULL DEFAULT 1,
  CONSTRAINT chk_txn_amount CHECK (amount_vnd > 0),
  CONSTRAINT chk_txn_channel CHECK (channel_name IS NULL OR channel_name IN
    ('atm_card', 'internet_banking', 'qr_code', 'e_wallet', 'bank_counter', 'treasury_counter'))
);
CREATE UNIQUE INDEX uq_txn_provider_ref
  ON payment_transaction (provider_txn_ref) WHERE provider_txn_ref IS NOT NULL;
CREATE UNIQUE INDEX uq_txn_receipt_no
  ON payment_transaction (receipt_no) WHERE receipt_no IS NOT NULL;
CREATE INDEX idx_txn_status ON payment_transaction (status, initiated_at DESC);
CREATE TRIGGER trg_set_updated_at BEFORE UPDATE ON payment_transaction
  FOR EACH ROW EXECUTE FUNCTION set_updated_at();

-- 8.4 Tiền đặt cọc giữ tại tài khoản Kho bạc Nhà nước. Giữ 30 ngày.
-- Tiền cọc tranh chấp giữ nguyên tại Kho bạc đến khi hai bên thoả thuận hoặc
-- có phán quyết của toà; sàn không phán quyết.
CREATE TABLE escrow_deposit (
  id                        uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  case_id                   uuid NOT NULL UNIQUE REFERENCES shared.transaction_case(id),
  depositor_party_id        uuid NOT NULL REFERENCES case_party(id),
  amount_vnd                numeric(18,0) NOT NULL,
  treasury_account          text NOT NULL,
  treasury_account_masked   text NOT NULL,
  status                    escrow_status NOT NULL DEFAULT 'holding',
  deposited_at              timestamptz,
  hold_until                timestamptz,
  released_at               timestamptz,
  refunded_at               timestamptz,
  dispute_opened_at         timestamptz,
  dispute_note              text,
  resolution_basis          text,
  created_at                timestamptz NOT NULL DEFAULT now(),
  updated_at                timestamptz NOT NULL DEFAULT now(),
  version                   integer NOT NULL DEFAULT 1,
  CONSTRAINT chk_escrow_amount CHECK (amount_vnd > 0),
  CONSTRAINT chk_escrow_disputed CHECK (status <> 'disputed' OR dispute_opened_at IS NOT NULL)
);
CREATE INDEX idx_escrow_holding ON escrow_deposit (status, hold_until) WHERE status = 'holding';
CREATE TRIGGER trg_set_updated_at BEFORE UPDATE ON escrow_deposit
  FOR EACH ROW EXECUTE FUNCTION set_updated_at();

-- 8.6 Đối soát Kho bạc, chạy 06:00 và 18:00 hằng ngày.
-- Khi lệch thì không tự sửa số tiền; tạo bản ghi trong sync_error_queue.
-- (tạo trước escrow_movement vì escrow_movement tham chiếu tới đối soát)
CREATE TABLE treasury_reconciliation (
  id                        uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  sync_job_id               uuid,  -- tham chiếu land_parcel.sync_job(id) của integration-gateway, đồng bộ qua sự kiện, không khoá ngoại (lược đồ gốc: fk_recon_sync_job)
  reconciled_at             timestamptz NOT NULL DEFAULT now(),
  treasury_ref              text,
  treasury_amount_vnd       numeric(18,0),
  treasury_memo             text,
  treasury_value_date       date,
  payment_transaction_id    uuid REFERENCES payment_transaction(id),
  case_id                   uuid REFERENCES shared.transaction_case(id),
  platform_amount_vnd       numeric(18,0),
  status                    reconciliation_status NOT NULL,
  difference_vnd            numeric(18,0),
  resolved_by               uuid,  -- tham chiếu identity.officer(id), đồng bộ qua sự kiện, không khoá ngoại
  resolved_at               timestamptz,
  resolution_note           text,
  created_at                timestamptz NOT NULL DEFAULT now(),
  updated_at                timestamptz NOT NULL DEFAULT now(),
  version                   integer NOT NULL DEFAULT 1,
  CONSTRAINT chk_recon_resolved CHECK (
    status <> 'resolved' OR (resolved_by IS NOT NULL AND resolution_note IS NOT NULL))
);
CREATE INDEX idx_recon_problem ON treasury_reconciliation (status, reconciled_at DESC)
  WHERE status <> 'matched';
CREATE TRIGGER trg_set_updated_at BEFORE UPDATE ON treasury_reconciliation
  FOR EACH ROW EXECUTE FUNCTION set_updated_at();

-- 8.5 Biến động tiền cọc. Chỉ INSERT: mỗi bản ghi phải có mã giao dịch Kho bạc.
-- Sàn không có quyền rút tiền; bảng này chỉ ghi nhận biến động đã xảy ra.
CREATE TABLE escrow_movement (
  id                      uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  escrow_deposit_id       uuid NOT NULL REFERENCES escrow_deposit(id),
  movement_type           escrow_movement_type NOT NULL,
  amount_vnd              numeric(18,0) NOT NULL,
  treasury_ref            text NOT NULL UNIQUE,
  occurred_at             timestamptz NOT NULL,
  ordered_by_officer_id   uuid,  -- tham chiếu identity.officer(id), đồng bộ qua sự kiện, không khoá ngoại
  legal_basis             text,
  reconciliation_id       uuid REFERENCES treasury_reconciliation(id),
  note                    text,
  created_at              timestamptz NOT NULL DEFAULT now(),
  CONSTRAINT chk_movement_amount CHECK (amount_vnd > 0),
  CONSTRAINT chk_movement_order CHECK (
    movement_type NOT IN ('release_out', 'refund_out') OR ordered_by_officer_id IS NOT NULL)
);
CREATE INDEX idx_movement_deposit ON escrow_movement (escrow_deposit_id, occurred_at);
CREATE TRIGGER trg_escrow_movement_immutable
  BEFORE UPDATE OR DELETE ON escrow_movement
  FOR EACH ROW EXECUTE FUNCTION forbid_update_delete();

-- -----------------------------------------------------------------------------
-- 9. Nhóm phản ánh, kiến nghị, khiếu nại, tố cáo
--    Thời hạn trả lời: phản ánh và kiến nghị 15 ngày; khiếu nại 30 ngày;
--    tố cáo 30 ngày. Danh tính người tố cáo được bảo vệ.
-- -----------------------------------------------------------------------------

CREATE TABLE complaint (
  id                                    uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  complaint_code                        text NOT NULL UNIQUE,
  complaint_type                        complaint_type NOT NULL,
  case_id                               uuid REFERENCES shared.transaction_case(id),
  reporter_citizen_id                   uuid NOT NULL,  -- tham chiếu identity.citizen(id), đồng bộ qua sự kiện, không khoá ngoại
  reporter_phone_enc                    bytea,
  is_identity_protected                 boolean NOT NULL DEFAULT false,
  title                                 text NOT NULL,
  content                               text NOT NULL,
  declaration_confirmed                 boolean NOT NULL DEFAULT false,
  status                                complaint_status NOT NULL DEFAULT 'draft',
  submitted_at                          timestamptz,
  due_at                                timestamptz,
  assigned_unit                         text,
  assigned_officer_id                   uuid,  -- tham chiếu identity.officer(id), đồng bộ qua sự kiện, không khoá ngoại
  receipt_no                            text,
  appeal_round                          smallint NOT NULL DEFAULT 1,
  related_decision_state_history_id     uuid REFERENCES case_state_history(id),
  appeal_deadline_at                    timestamptz,
  answered_at                           timestamptz,
  closed_at                             timestamptz,
  attachment_keys                       text[] NOT NULL DEFAULT '{}',
  created_at                            timestamptz NOT NULL DEFAULT now(),
  updated_at                            timestamptz NOT NULL DEFAULT now(),
  version                               integer NOT NULL DEFAULT 1,
  CONSTRAINT chk_complaint_code CHECK (complaint_code ~ '^(PA|KN|TC)-[0-9]{4}-[0-9]{5}$'),
  CONSTRAINT chk_complaint_declaration CHECK (status = 'draft' OR declaration_confirmed = true),
  CONSTRAINT chk_complaint_protected CHECK (
    complaint_type <> 'denunciation' OR is_identity_protected = true),
  CONSTRAINT chk_complaint_round CHECK (appeal_round IN (1, 2))
);
CREATE INDEX idx_complaint_due ON complaint (status, due_at)
  WHERE status IN ('submitted', 'processing');
CREATE INDEX idx_complaint_reporter ON complaint (reporter_citizen_id, created_at DESC);
CREATE INDEX idx_complaint_case ON complaint (case_id);
CREATE TRIGGER trg_set_updated_at BEFORE UPDATE ON complaint
  FOR EACH ROW EXECUTE FUNCTION set_updated_at();

CREATE TABLE complaint_response (
  id                        uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  complaint_id              uuid NOT NULL REFERENCES complaint(id),
  response_no               text,
  content                   text NOT NULL,
  legal_basis               text NOT NULL,
  conclusion                text NOT NULL,
  document_key              text,
  responded_by_officer_id   uuid NOT NULL,  -- tham chiếu identity.officer(id), đồng bộ qua sự kiện, không khoá ngoại
  responded_by_unit         text NOT NULL,
  signature_id              text,
  responded_at              timestamptz NOT NULL DEFAULT now(),
  is_final                  boolean NOT NULL DEFAULT true,
  created_at                timestamptz NOT NULL DEFAULT now(),
  updated_at                timestamptz NOT NULL DEFAULT now(),
  version                   integer NOT NULL DEFAULT 1,
  CONSTRAINT chk_response_legal_basis CHECK (length(btrim(legal_basis)) > 0),
  CONSTRAINT chk_response_conclusion CHECK (conclusion IN
    ('upheld', 'partially_accepted', 'accepted', 'transferred', 'not_eligible'))
);
CREATE INDEX idx_response_complaint ON complaint_response (complaint_id, responded_at DESC);
CREATE TRIGGER trg_set_updated_at BEFORE UPDATE ON complaint_response
  FOR EACH ROW EXECUTE FUNCTION set_updated_at();

-- 10.6 Cấu hình hệ thống
CREATE TABLE system_setting (
  key                       text PRIMARY KEY,
  value                     jsonb NOT NULL,
  value_type                text NOT NULL,
  group_code                text NOT NULL,
  name                      text NOT NULL,
  description               text,
  unit                      text,
  min_value                 numeric,
  max_value                 numeric,
  requires_leader_approval  boolean NOT NULL DEFAULT false,
  is_editable               boolean NOT NULL DEFAULT true,
  created_at                timestamptz NOT NULL DEFAULT now(),
  updated_at                timestamptz NOT NULL DEFAULT now(),
  version                   integer NOT NULL DEFAULT 1,
  -- Tên khoá là định danh snake_case ASCII (CLAUDE.md, quy ước mã nguồn). Chặn khoá giả
  -- dạng bằng chữ Kirin, chữ toàn khổ, ký tự vô hình hay dấu cách chen giữa, vốn lọt qua
  -- danh sách cho phép theo tên bên dưới (T1.C1, V0 lần 3, G1). Áp cho mọi dòng.
  CONSTRAINT chk_setting_key_format CHECK (key ~ '^[a-z][a-z0-9_]*$'),
  CONSTRAINT chk_setting_value_type CHECK (value_type IN
    ('integer', 'decimal', 'boolean', 'string', 'array', 'object', 'enum')),
  CONSTRAINT chk_setting_group CHECK (group_code IN
    ('sla', 'control_threshold', 'automation', 'admin_catalog',
     'land_price', 'template', 'notification', 'security')),
  -- Khoá chọn lớp sổ cái primary và secondary chỉ nhận đúng giá trị của enum
  -- anchor_network, kiểm ở tầng cơ sở dữ liệu để cấu hình không lệch khỏi lược đồ.
  -- ledger_secondary_network nhận thêm 'none' cho pha không ghi kép.
  CONSTRAINT chk_setting_ledger_primary CHECK (
    key <> 'ledger_primary_network'
    OR value #>> '{}' IN ('local_hash_chain', 'besu', 'ndachain')),
  CONSTRAINT chk_setting_ledger_secondary CHECK (
    key <> 'ledger_secondary_network'
    OR value #>> '{}' IN ('none', 'local_hash_chain', 'besu', 'ndachain')),
  -- value_type phải khớp kiểu thật của value (jsonb_typeof), áp cho mọi dòng: không
  -- khai một nhãn rồi chứa giá trị kiểu khác. integer phải là số nguyên. CASE lồng để
  -- không ép kiểu số khi value không phải số.
  CONSTRAINT chk_setting_value_matches_type CHECK (
    CASE value_type
      WHEN 'boolean' THEN jsonb_typeof(value) = 'boolean'
      WHEN 'integer' THEN CASE WHEN jsonb_typeof(value) = 'number'
                               THEN (value #>> '{}')::numeric % 1 = 0
                               ELSE false END
      WHEN 'decimal' THEN jsonb_typeof(value) = 'number'
      WHEN 'string'  THEN jsonb_typeof(value) = 'string'
      WHEN 'enum'    THEN jsonb_typeof(value) = 'string'
      WHEN 'array'   THEN jsonb_typeof(value) = 'array'
      WHEN 'object'  THEN jsonb_typeof(value) = 'object'
      ELSE false
    END),
  -- Không có khoá bật tắt việc ghi mốc (CLAUDE.md ràng buộc 6). Danh sách CHO PHÉP, không
  -- phải danh sách cấm: khoá có tên thuộc nhóm ghi mốc, sổ cái chỉ được là một trong bốn
  -- khoá nạp sẵn dưới đây, mỗi khoá đúng một value_type. Thêm khoá mới thuộc nhóm này phải
  -- sửa migration (qua duyệt hợp đồng), không INSERT được lúc chạy.
  -- tsa, timestamp thêm ở T1.C1 (V0 lần 3, G2): lớp một của sổ cái gồm cả dấu thời gian
  -- TSA. Không thêm sign vì trùng khoá nạp sẵn auto_assign_by_area.
  CONSTRAINT chk_setting_ledger_keys_allowlist CHECK (
    key !~* '(anchor|ledger|blockchain|chain|besu|ndachain|merkle|notar|tsa|timestamp)'
    OR (key, value_type) IN (('anchor_batch_interval_seconds', 'integer'),
                             ('anchor_immediate', 'array'),
                             ('ledger_primary_network', 'enum'),
                             ('ledger_secondary_network', 'enum'))),
  -- Chu kỳ gom lô ghi mốc phải dương. Tài liệu (docs/03 mục 10.6, docs/02) không ghi
  -- khoảng; min_value 60 và max_value 3600 của dòng nạp sẵn chỉ kiểm ở API (QT-S1).
  -- CẦN CHỐT: T0.8-ANCHOR-INTERVAL-MAX — cận trên của anchor_batch_interval_seconds ở tầng
  -- cơ sở dữ liệu (gắn với D-06). Người trả lời: chủ đầu tư.
  CONSTRAINT chk_setting_anchor_interval CHECK (
    key <> 'anchor_batch_interval_seconds'
    OR CASE WHEN jsonb_typeof(value) = 'number'
            THEN (value #>> '{}')::numeric > 0
            ELSE false END)
);
CREATE TRIGGER trg_set_updated_at BEFORE UPDATE ON system_setting
  FOR EACH ROW EXECUTE FUNCTION set_updated_at();

-- Bảo vệ cấu hình ở tầng cơ sở dữ liệu, không chỉ ở API (QT-S2; CLAUDE.md ràng buộc 6;
-- docs/03 mục 2.4 "không xoá" và mục 10.6):
--   - không xoá dòng nào (DELETE, TRUNCATE); khoá hết dùng thì để nguyên;
--   - không đổi key của dòng đã có (đổi key tương đương xoá dòng cũ);
--   - dòng is_editable = false không được chuyển sang true;
--   - khoá anchor_immediate: không đổi is_editable, giá trị luôn là mảng chứa đủ ba
--     loại case_approval, case_rejection, legal_data_change (chỉ được thêm loại).
-- Một hàm, trigger tách theo INSERT, UPDATE, DELETE, TRUNCATE (quy ước db/README.md).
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
  IF NEW.key = 'anchor_immediate'
     AND NOT (jsonb_typeof(NEW.value) = 'array'
              AND NEW.value @> '["case_approval", "case_rejection", "legal_data_change"]'::jsonb) THEN
    RAISE EXCEPTION
      'system_setting anchor_immediate phai chua du case_approval, case_rejection, legal_data_change: chi duoc them loai, khong duoc bot (CLAUDE.md rang buoc 6)'
      USING ERRCODE = 'check_violation';
  END IF;
  RETURN NEW;
END;
$$;
CREATE TRIGGER trg_system_setting_guard_ins BEFORE INSERT ON system_setting
  FOR EACH ROW EXECUTE FUNCTION guard_system_setting();
CREATE TRIGGER trg_system_setting_guard_upd BEFORE UPDATE ON system_setting
  FOR EACH ROW EXECUTE FUNCTION guard_system_setting();
CREATE TRIGGER trg_system_setting_guard_del BEFORE DELETE ON system_setting
  FOR EACH ROW EXECUTE FUNCTION guard_system_setting();
CREATE TRIGGER trg_system_setting_no_truncate BEFORE TRUNCATE ON system_setting
  FOR EACH STATEMENT EXECUTE FUNCTION guard_system_setting();

-- 10.7 Lịch sử thay đổi cấu hình. Chỉ INSERT.
CREATE TABLE system_setting_history (
  id                        uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  setting_key               text NOT NULL REFERENCES system_setting(key),
  old_value                 jsonb,
  new_value                 jsonb NOT NULL,
  change_note               text,
  changed_by_officer_id     uuid,  -- tham chiếu identity.officer(id), đồng bộ qua sự kiện, không khoá ngoại
  changed_by_label          text NOT NULL,
  approved_by_officer_id    uuid,  -- tham chiếu identity.officer(id), đồng bộ qua sự kiện, không khoá ngoại
  effective_from            timestamptz NOT NULL DEFAULT now(),
  audit_log_id              uuid,
  created_at                timestamptz NOT NULL DEFAULT now()
);
CREATE INDEX idx_setting_history ON system_setting_history (setting_key, effective_from DESC);
CREATE TRIGGER trg_setting_history_immutable
  BEFORE UPDATE OR DELETE ON system_setting_history
  FOR EACH ROW EXECUTE FUNCTION forbid_update_delete();

-- 10.9 Hộp thư ra (transactional outbox) của transaction-service. Service ghi vào đây trong
-- cùng giao dịch cơ sở dữ liệu với hành động nghiệp vụ; một job của chính service đọc
-- và phát lên Kafka (sự kiện nghiệp vụ, kể cả sự kiện audit.entry_recorded mang bản ghi
-- kiểm toán cho blockchain-service, docs/13 mục 13.2). Cột khớp vỏ chung
-- contracts/events/common/envelope.v1.schema.json: id = event_id; actor_kind,
-- actor_id, actor_label = actor. aggregate_id là text (EV-06): uuid ghi ở dạng chuẩn
-- 36 ký tự, bản ghi gốc khoá text (integration_endpoint.code, system_setting.key) ghi
-- nguyên khoá. Không có cột, cờ hay trạng thái nào bỏ qua việc phát.
CREATE TABLE outbox_event (
  id                uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  event_name        text NOT NULL,
  event_version     smallint NOT NULL DEFAULT 1,
  aggregate_type    text NOT NULL,
  aggregate_id      text NOT NULL,
  occurred_at       timestamptz NOT NULL,
  actor_kind        text NOT NULL,
  actor_id          uuid,
  actor_label       text NOT NULL,
  request_id        text,
  traceparent       text,  -- ngữ cảnh truy vết W3C của yêu cầu gốc (docs/10 mục 10.6); rỗng khi do tác vụ nền không có ngữ cảnh
  payload           jsonb NOT NULL,
  published_at      timestamptz,
  publish_attempts  smallint NOT NULL DEFAULT 0,
  last_error        text,
  created_at        timestamptz NOT NULL DEFAULT now(),
  CONSTRAINT chk_outbox_event_version CHECK (event_version >= 1),
  CONSTRAINT chk_outbox_traceparent CHECK (traceparent IS NULL OR traceparent ~ '^[0-9a-f]{2}-[0-9a-f]{32}-[0-9a-f]{16}-[0-9a-f]{2}(-.*)?$'),
  CONSTRAINT chk_outbox_aggregate_id CHECK (btrim(aggregate_id) <> ''),
  CONSTRAINT chk_outbox_actor_kind CHECK (actor_kind IN ('officer', 'citizen', 'system', 'unknown')),
  CONSTRAINT chk_outbox_actor_id CHECK (actor_kind IN ('officer', 'citizen') OR actor_id IS NULL)
);
CREATE INDEX idx_outbox_unpublished ON outbox_event (created_at) WHERE published_at IS NULL;
CREATE INDEX idx_outbox_aggregate ON outbox_event (aggregate_type, aggregate_id);

-- -----------------------------------------------------------------------------
-- REPLICA IDENTITY FULL cho bảng nguồn CDC đẩy sang ClickHouse
-- -----------------------------------------------------------------------------

ALTER TABLE case_state_history   REPLICA IDENTITY FULL;
ALTER TABLE fee_item             REPLICA IDENTITY FULL;
ALTER TABLE payment_transaction  REPLICA IDENTITY FULL;
ALTER TABLE escrow_deposit       REPLICA IDENTITY FULL;
ALTER TABLE escrow_movement      REPLICA IDENTITY FULL;
ALTER TABLE listing              REPLICA IDENTITY FULL;
ALTER TABLE verification_check   REPLICA IDENTITY FULL;
ALTER TABLE case_risk_flag       REPLICA IDENTITY FULL;

-- -----------------------------------------------------------------------------
-- Dữ liệu khởi tạo bắt buộc (chỉ gồm giá trị đã chốt trong tài liệu nghiệp vụ)
-- -----------------------------------------------------------------------------

-- 12.6 Mẫu lý do từ chối. Căn cứ pháp lý bắt buộc.
INSERT INTO reject_reason (code, name, description, legal_basis, related_condition, sort_order) VALUES
  ('no_certificate', 'Chưa có Giấy chứng nhận quyền sử dụng đất',
   'Thửa đất chưa được cấp Giấy chứng nhận quyền sử dụng đất nên chưa đủ điều kiện đưa vào giao dịch',
   'Khoản 1 Điều 55 Luật Kinh doanh bất động sản 2023', 'has_certificate', 1),
  ('under_dispute', 'Đất đang có tranh chấp',
   'Thửa đất đang có tranh chấp được cơ quan có thẩm quyền thụ lý',
   'Khoản 2 Điều 55 Luật Kinh doanh bất động sản 2023', 'no_dispute', 2),
  ('seized_for_enforcement', 'Quyền sử dụng đất bị kê biên',
   'Quyền sử dụng đất đang bị kê biên hoặc bị áp dụng biện pháp khác để bảo đảm thi hành án',
   'Khoản 3 Điều 55 Luật Kinh doanh bất động sản 2023', 'no_seizure', 3),
  ('term_expired', 'Hết thời hạn sử dụng đất',
   'Thời hạn sử dụng đất đã hết, cần làm thủ tục gia hạn trước khi giao dịch',
   'Khoản 4 Điều 55 Luật Kinh doanh bất động sản 2023', 'within_term', 4),
  ('restricted_by_planning', 'Bị hạn chế quyền do quy hoạch',
   'Thửa đất thuộc quy hoạch thu hồi hoặc hành lang công trình nên quyền chuyển nhượng bị hạn chế',
   'Luật Đất đai 2024. Kiểm bổ sung thứ năm, không thuộc Điều 55 Luật Kinh doanh bất động sản 2023', NULL, 5),
  ('owner_mismatch', 'Người nộp không phải chủ sử dụng đất',
   'Thông tin người nộp không khớp chủ sử dụng trên Giấy chứng nhận và Cơ sở dữ liệu quốc gia về dân cư',
   'Luật Đất đai 2024', NULL, 6),
  ('document_invalid', 'Giấy tờ kèm theo không hợp lệ',
   'Giấy tờ kèm theo không đúng mẫu, hết hiệu lực hoặc chữ ký số không hợp lệ',
   'Luật Đất đai 2024; quy định về thủ tục hành chính lĩnh vực đất đai', NULL, 7),
  ('supplement_expired', 'Quá hạn bổ sung hồ sơ',
   'Quá 15 ngày kể từ ngày yêu cầu mà không nhận được hồ sơ bổ sung',
   'Quy định về thủ tục hành chính lĩnh vực đất đai', NULL, 8),
  ('price_declaration_invalid', 'Khai giá không đúng quy định',
   'Giá khai báo không phù hợp quy định về xác định giá chuyển nhượng phục vụ tính thuế',
   'Luật Đất đai 2024; quy định về quản lý thuế', NULL, 9);

-- 12.9 Cấu hình hệ thống bắt buộc
INSERT INTO system_setting (key, value, value_type, group_code, name, description, unit,
                            min_value, max_value, requires_leader_approval, is_editable) VALUES
  ('sla_step2_receive_days', '1', 'integer', 'sla',
   'Thời hạn tiếp nhận hồ sơ', 'Từ lúc công dân gửi đến khi cơ quan tiếp nhận',
   'ngày làm việc', 1, 10, false, true),
  ('sla_step3_verify_days', '3', 'integer', 'sla',
   'Thời hạn xác thực pháp lý', 'Kiểm 4 điều kiện Điều 55 và giấy tờ kèm theo',
   'ngày làm việc', 1, 30, false, true),
  ('sla_step4_publish_days', '1', 'integer', 'sla',
   'Thời hạn công bố trên sàn', 'Đăng tin sau khi đã xác thực',
   'ngày làm việc', 1, 10, false, true),
  ('sla_step7_register_days', '10', 'integer', 'sla',
   'Thời hạn đăng bộ, sang tên', 'Cập nhật biến động và cấp Giấy chứng nhận mới',
   'ngày làm việc', 1, 60, false, true),
  ('supplement_response_days', '15', 'integer', 'sla',
   'Thời hạn công dân bổ sung hồ sơ', 'Quá hạn không phản hồi thì hồ sơ bị trả lại',
   'ngày', 1, 60, false, true),
  ('escrow_hold_days', '30', 'integer', 'sla',
   'Thời hạn giữ tiền đặt cọc', 'Quá hạn chưa ký hợp đồng thì hệ thống cảnh báo',
   'ngày', 1, 180, false, true),
  ('complaint_feedback_days', '15', 'integer', 'sla',
   'Thời hạn trả lời phản ánh, kiến nghị', NULL, 'ngày', 1, 60, false, true),
  ('complaint_appeal_days', '30', 'integer', 'sla',
   'Thời hạn trả lời khiếu nại', NULL, 'ngày', 1, 90, false, true),
  ('complaint_denunciation_days', '30', 'integer', 'sla',
   'Thời hạn trả lời tố cáo', NULL, 'ngày', 1, 90, false, true),
  ('appeal_window_days', '30', 'integer', 'sla',
   'Thời hạn công dân khiếu nại', 'Tính từ ngày nhận quyết định hành chính',
   'ngày', 1, 90, false, true),
  ('working_calendar', '{"weekend":[6,7],"holidays":[]}', 'object', 'sla',
   'Lịch ngày làm việc', 'Dùng để tính thời hạn theo ngày làm việc',
   NULL, NULL, NULL, false, true),
  ('privacy_request_reminder_hours', '12', 'integer', 'sla',
   'Mốc nhắc trước hạn trả lời yêu cầu của chủ thể dữ liệu',
   'Tham số DUY NHẤT của nhóm thời hạn 72 giờ. Mốc nhắc không làm thay đổi due_at. Thời hạn 72 giờ là thời hạn luật định, không có khoá cấu hình nào đặt được.',
   'giờ', 1, 48, false, true),
  ('two_level_approval_vnd', '10000000000', 'integer', 'control_threshold',
   'Giá trị cần duyệt hai cấp', 'Giao dịch vượt ngưỡng phải có lãnh đạo đơn vị duyệt thêm',
   'đồng', 0, NULL, true, true),
  ('price_underreport_pct', '10', 'decimal', 'control_threshold',
   'Cảnh báo khai giá thấp', 'Giá khai thấp hơn bảng giá quá tỷ lệ này thì gắn cờ rủi ro',
   '%', 0, 100, true, true),
  ('quick_resale_months', '6', 'integer', 'control_threshold',
   'Cảnh báo sang tay nhanh', 'Cùng thửa đất giao dịch lại trong thời gian ngắn hơn mốc này',
   'tháng', 1, 60, true, true),
  ('land_accumulation_parcels_12m', '5', 'integer', 'control_threshold',
   'Cảnh báo gom nhiều thửa', 'Một cá nhân nhận chuyển nhượng vượt số thửa này trong 12 tháng',
   'thửa', 1, 100, true, true),
  ('export_approval_records', '500', 'integer', 'control_threshold',
   'Duyệt trước khi kết xuất', 'Kết xuất vượt số bản ghi này cần lãnh đạo phê duyệt',
   'bản ghi', 1, NULL, true, true),
  ('officer_case_load_limit', '120', 'integer', 'control_threshold',
   'Ngưỡng tải của một cán bộ', 'Vượt mốc này thì tự cân đối sang cán bộ ít việc hơn',
   'hồ sơ', 1, 1000, false, true),
  ('article55_enabled_conditions',
   '["has_certificate","no_dispute","no_seizure","within_term"]', 'array', 'automation',
   'Điều kiện Điều 55 đang áp dụng', 'Bật hoặc tắt điều kiện khi hệ thống tự kiểm hồ sơ',
   NULL, NULL, NULL, true, true),
  ('block_submit_when_article55_failed', 'true', 'boolean', 'automation',
   'Chặn hồ sơ không đủ điều kiện ngay từ bước nộp',
   'Giảm số hồ sơ bị trả về sau', NULL, NULL, NULL, true, true),
  ('auto_suspend_on_restriction', 'true', 'boolean', 'automation',
   'Tự tạm dừng hồ sơ khi thửa đất bị ngăn chặn',
   'Khi có văn bản kê biên, thế chấp hoặc quy hoạch mới ảnh hưởng tới thửa đất',
   NULL, NULL, NULL, true, true),
  ('auto_assign_by_area', 'true', 'boolean', 'automation',
   'Tự phân công cán bộ theo địa bàn',
   'Hồ sơ được giao cho chi nhánh phụ trách phường, xã nơi có đất',
   NULL, NULL, NULL, false, true),
  ('auto_rebalance_load', 'true', 'boolean', 'automation',
   'Tự cân đối tải giữa cán bộ cùng khu vực', NULL, NULL, NULL, NULL, false, true),
  -- Không có khoá bật tắt việc ghi mốc (CLAUDE.md ràng buộc 6): ghi mốc thao tác duyệt,
  -- từ chối và sửa dữ liệu pháp lý là hành vi cố định của mã, không phải cấu hình.
  -- Loại bản ghi ghi mốc ngay, không chờ lô (lớp tức thời, ADR-005). Giá trị là tập con
  -- của enum ledger_record_type. Chỉ được thêm loại, không được bớt ba quyết định pháp lý:
  -- trigger trg_system_setting_guard_* chặn ở tầng cơ sở dữ liệu.
  ('anchor_immediate', '["case_approval","case_rejection","legal_data_change"]', 'array', 'automation',
   'Loại bản ghi ghi mốc ngay, không chờ lô',
   'Quyết định duyệt, từ chối và sửa dữ liệu pháp lý ghi riêng một giao dịch lên sổ cái',
   NULL, NULL, NULL, true, true),
  -- Hai khoá dưới đây chọn LỚP sổ cái, không bật tắt việc ghi mốc. Đổi lớp là việc
  -- hợp lệ khi chuyển pha (Phase 2a bật ghi kép, Phase 2b cutover sang Besu,
  -- Phase 3+ sang NDAChain), nên is_editable = true, nhưng cần lãnh đạo phê duyệt.
  -- Không có khoá nào tắt được việc ghi mốc.
  ('ledger_primary_network', '"local_hash_chain"', 'enum', 'automation',
   'Lớp sổ cái primary của pha hiện tại',
   'Nhận local_hash_chain, besu hoặc ndachain. Mã xác minh hiển thị cho công dân là mã trên lớp này',
   NULL, NULL, NULL, true, true),
  ('ledger_secondary_network', '"none"', 'enum', 'automation',
   'Lớp sổ cái secondary khi ghi kép',
   'none là không ghi kép. Phase 2a đặt besu để ghi kép local primary và Besu secondary',
   NULL, NULL, NULL, true, true),
  ('anchor_batch_interval_seconds', '600', 'integer', 'automation',
   'Chu kỳ gom lô ghi mốc', NULL, 'giây', 60, 3600, false, true),
  ('admin_catalog_version', '"NQ-1668-2025-07-01"', 'string', 'admin_catalog',
   'Phiên bản danh mục hành chính',
   'Nghị quyết 1668/NQ-UBTVQH15, hiệu lực 01/7/2025, 103 phường và xã',
   NULL, NULL, NULL, true, true),
  ('officer_ip_allowlist', '[]', 'array', 'security',
   'Dải IP được đăng nhập cổng quản trị', 'Chỉ cho đăng nhập từ mạng cơ quan',
   NULL, NULL, NULL, true, true),
  ('officer_session_idle_minutes', '30', 'integer', 'security',
   'Thời gian hết phiên khi không hoạt động', NULL, 'phút', 5, 480, false, true),
  ('access_review_months', '6', 'integer', 'security',
   'Kỳ rà soát quyền định kỳ', NULL, 'tháng', 1, 24, false, true),
  -- Ba khoá dưới đây là tham số của địa phương triển khai, phải đổi khi nhân bản
  -- sang tỉnh khác. Không được viết cứng ở bất kỳ chỗ nào trong mã nguồn.
  ('province_code', '"92"', 'string', 'admin_catalog',
   'Mã địa bàn triển khai', 'Mã đơn vị hành chính cấp tỉnh của bản triển khai này',
   NULL, NULL, NULL, true, true),
  ('province_name', '"Thành phố Cần Thơ"', 'string', 'admin_catalog',
   'Tên địa bàn triển khai', 'Dùng trong tiêu đề, biểu mẫu và văn bản kết xuất',
   NULL, NULL, NULL, true, true),
  ('case_code_province_prefix', '"CT"', 'string', 'admin_catalog',
   'Tiền tố mã hồ sơ', 'Hai chữ cái đầu của mã hồ sơ, theo địa bàn triển khai',
   NULL, NULL, NULL, true, false);
