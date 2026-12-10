-- =============================================================================
-- Sàn giao dịch đất đai thành phố Cần Thơ — PostgreSQL 16 + PostGIS 3.4
-- db/shared/migrations/V001__init.sql
--
-- Schema shared: VÙNG DÙNG CHUNG giữa transaction-service và land-parcel-service.
-- Đây là ngoại lệ duy nhất của nguyên tắc mỗi service một schema, theo ADR-001
-- hệ quả 2 và kết quả D-03 (docs/13 mục 13.2): ma trận tương thích 25 cặp phải
-- chặn ở tầng cơ sở dữ liệu, không ở tầng ứng dụng.
--
-- Nội dung, và chỉ nội dung này:
--   land_parcel                     chủ: land-parcel-service
--   transaction_case                chủ: transaction-service
--   transaction_type_compatibility  chủ: transaction-service
--   chỉ mục uq_case_exclusive_open, hàm và trigger check_case_type_compatibility,
--   hàm và trigger check_case_submit_requirements (trigger nằm trên
--   transaction_case nên khai ở đây; hàm đọc bảng chi tiết của schema transaction
--   lúc chạy), ba enum chỉ bảng land_parcel dùng (ownership_form,
--   parcel_sync_status, parcel_trade_status), 25 cặp dữ liệu của ma trận.
-- Khoá ngoại transaction_case.parcel_id -> land_parcel(id) được giữ vì ràng buộc
-- tương thích cần nó. Khoá ngoại khác sang service khác đã đổi thành cột tham chiếu.
--
-- Mọi thay đổi chạm vùng này phải phát hành đồng thời hai service.
-- Phụ thuộc: common, land_parcel V001.
-- Quy ước chung (search_path, cột tham chiếu thay khoá ngoại): db/README.md.
-- =============================================================================

CREATE SCHEMA IF NOT EXISTS shared;
SET search_path TO shared, common, public;

-- -----------------------------------------------------------------------------
-- Enum chỉ schema này dùng
-- -----------------------------------------------------------------------------

CREATE TYPE ownership_form AS ENUM ('sole', 'joint_household', 'co_owned');

CREATE TYPE parcel_sync_status AS ENUM (
  'matched', 'syncing', 'mismatched_owner', 'mismatched_area', 'mismatched_address', 'not_found');
CREATE TYPE parcel_trade_status AS ENUM (
  'tradable', 'restricted', 'in_case', 'locked', 'not_digitized');

-- -----------------------------------------------------------------------------
-- Bảng, chỉ mục, trigger
-- -----------------------------------------------------------------------------

-- 3.11 Ma trận tương thích giữa các hình thức giao dịch trên cùng một thửa đất.
-- Thay quy tắc cũ "một thửa một hồ sơ mở". Bảng là dữ liệu cấu hình do Văn phòng
-- Đăng ký đất đai duyệt; trigger ở mục 6 đọc bảng này để chặn ở mức cơ sở dữ liệu.
-- Bảng phải đối xứng: nạp đủ cả 25 cặp có thứ tự, ô (A,B) bằng ô (B,A).
CREATE TABLE transaction_type_compatibility (
  type_a                  case_type NOT NULL,
  type_b                  case_type NOT NULL,
  is_compatible           boolean NOT NULL,
  requires_disjoint_area  boolean NOT NULL DEFAULT false,
  reason                  text NOT NULL,
  legal_basis             text,
  approved_by_label       text,
  approved_at             date,
  created_at              timestamptz NOT NULL DEFAULT now(),
  updated_at              timestamptz NOT NULL DEFAULT now(),
  version                 integer NOT NULL DEFAULT 1,
  PRIMARY KEY (type_a, type_b),
  CONSTRAINT chk_ttc_reason CHECK (length(btrim(reason)) > 0),
  CONSTRAINT chk_ttc_disjoint CHECK (is_compatible = true OR requires_disjoint_area = false)
);
COMMENT ON TABLE transaction_type_compatibility IS 'Ma trận 5x5: hai hình thức nào mở được cùng lúc trên một thửa đất.';
COMMENT ON COLUMN transaction_type_compatibility.requires_disjoint_area IS 'true: cả hai hồ sơ phải là hồ sơ một phần và hai phần diện tích không chồng lấn.';
CREATE TRIGGER trg_set_updated_at BEFORE UPDATE ON transaction_type_compatibility
  FOR EACH ROW EXECUTE FUNCTION set_updated_at();

-- -----------------------------------------------------------------------------
-- 5. Nhóm thửa đất
--    Toàn bộ nhóm này là bản sao đọc từ VNPT iLIS, trừ các cột trạng thái do
--    sàn tính ra. Sàn không ghi về iLIS; khi lệch dữ liệu thì tạm khoá giao dịch
--    thửa đất (trade_status = 'locked'), không tự ghi đè.
-- -----------------------------------------------------------------------------

-- 5.1 Thửa đất
CREATE TABLE land_parcel (
  id                            uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  parcel_code                   text NOT NULL UNIQUE,
  ilis_parcel_id                text,
  map_sheet_no                  text NOT NULL,
  parcel_no                     text NOT NULL,
  admin_unit_code               text NOT NULL REFERENCES land_parcel.admin_unit(code),
  address_text                  text,
  legacy_address_text           text,
  legacy_admin_unit_code        text REFERENCES land_parcel.admin_unit(code),
  address_resolution_status     text NOT NULL DEFAULT 'pending',
  address_confirmed_by          uuid,  -- tham chiếu identity.officer(id), đồng bộ qua sự kiện, không khoá ngoại
  address_confirmed_at          timestamptz,
  land_type_code                text NOT NULL REFERENCES land_parcel.land_type(code),
  area_m2                       numeric(14,2) NOT NULL,
  area_m2_cadastral             numeric(14,2),
  ownership_form                ownership_form,
  use_origin                    text,
  term_type                     land_use_term_type NOT NULL,
  term_end_date                 date,
  planning_status               text,
  planning_affected_area_m2     numeric(14,2),
  trade_status                  parcel_trade_status NOT NULL DEFAULT 'not_digitized',
  trade_status_reason           text,
  sync_status                   parcel_sync_status NOT NULL DEFAULT 'syncing',
  synced_at                     timestamptz,
  is_digitized                  boolean NOT NULL DEFAULT false,
  created_at                    timestamptz NOT NULL DEFAULT now(),
  updated_at                    timestamptz NOT NULL DEFAULT now(),
  version                       integer NOT NULL DEFAULT 1,
  CONSTRAINT uq_land_parcel_location UNIQUE (map_sheet_no, parcel_no, admin_unit_code),
  CONSTRAINT chk_parcel_area CHECK (area_m2 > 0),
  CONSTRAINT chk_parcel_term CHECK (term_type = 'indefinite' OR term_end_date IS NOT NULL),
  CONSTRAINT chk_parcel_addr_status CHECK (address_resolution_status IN
    ('pending', 'auto_matched', 'needs_manual', 'unresolved', 'confirmed'))
);
COMMENT ON COLUMN land_parcel.admin_unit_code IS 'Phường, xã hiện hành; sàn xác định qua admin_unit_mapping.';
COMMENT ON COLUMN land_parcel.legacy_address_text IS 'Địa chỉ theo đơn vị hành chính cũ như ghi trên Giấy chứng nhận cấp trước 01/7/2025.';
COMMENT ON COLUMN land_parcel.trade_status IS 'Sàn tính ra, không sao từ iLIS.';

CREATE UNIQUE INDEX uq_land_parcel_ilis
  ON land_parcel (ilis_parcel_id) WHERE ilis_parcel_id IS NOT NULL;
CREATE INDEX idx_parcel_filter ON land_parcel (admin_unit_code, land_type_code, trade_status);
CREATE INDEX idx_parcel_sync_problem ON land_parcel (sync_status) WHERE sync_status <> 'matched';
CREATE INDEX idx_parcel_addr_pending ON land_parcel (address_resolution_status)
  WHERE address_resolution_status <> 'confirmed';
CREATE INDEX idx_parcel_address_trgm ON land_parcel USING GIN (address_text gin_trgm_ops);
CREATE TRIGGER trg_set_updated_at BEFORE UPDATE ON land_parcel
  FOR EACH ROW EXECUTE FUNCTION set_updated_at();

-- 6.1 Hồ sơ giao dịch. Mã hồ sơ dạng CT-NK-025-148:
-- CT tiền tố tỉnh (system_setting.case_code_province_prefix, bản Cần Thơ là CT),
-- NK mã viết tắt phường xã, 025 số tờ bản đồ, 148 số thứ tự.
-- Ràng buộc chỉ kiểm hình dạng hai chữ cái, không viết cứng CT, để nhân bản được
-- sang tỉnh khác mà không phải sửa lược đồ.
CREATE TABLE transaction_case (
  id                            uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  case_code                     text NOT NULL UNIQUE,
  case_type                     case_type NOT NULL,
  state                         case_state NOT NULL DEFAULT 'draft',
  step_no                       smallint NOT NULL DEFAULT 1,
  parcel_id                     uuid NOT NULL REFERENCES land_parcel(id),
  admin_unit_code               text NOT NULL,  -- tham chiếu land_parcel.admin_unit(code), đồng bộ qua sự kiện, không khoá ngoại
  admin_unit_provisional        boolean NOT NULL DEFAULT false,
  admin_unit_candidate_codes    text[],  -- tham chiếu land_parcel.admin_unit(code), đồng bộ qua sự kiện, không khoá ngoại
  registry_branch_id            uuid,  -- tham chiếu identity.registry_branch(id), đồng bộ qua sự kiện, không khoá ngoại
  declared_price_vnd           numeric(18,0),
  declared_price_per_m2         numeric(18,0),
  reference_price_vnd           numeric(18,0),
  reference_price_period_id     uuid,
  price_deviation_pct           numeric(7,2),
  payment_mode                  text,
  publish_listing               boolean NOT NULL DEFAULT true,
  allow_price_publication       boolean NOT NULL DEFAULT false,
  show_phone_on_listing         boolean NOT NULL DEFAULT false,
  submitted_at                  timestamptz,
  received_at                   timestamptz,
  verified_at                   timestamptz,
  published_at                  timestamptz,
  completed_at                  timestamptz,
  rejected_at                   timestamptz,
  current_step_due_at           timestamptz,
  sla_paused_seconds            bigint NOT NULL DEFAULT 0,
  sla_breached                  boolean NOT NULL DEFAULT false,
  sla_breach_days               integer,
  total_elapsed_days            integer,
  requires_two_level_approval   boolean NOT NULL DEFAULT false,
  leader_approved_by            uuid,  -- tham chiếu identity.officer(id), đồng bộ qua sự kiện, không khoá ngoại
  leader_approved_at            timestamptz,
  notary_organization_name      text,
  notarized_contract_no         text,
  notarized_at                  timestamptz,
  new_certificate_id            uuid,  -- tham chiếu land_parcel.certificate(id), đồng bộ qua sự kiện, không khoá ngoại
  is_partial                    boolean NOT NULL DEFAULT false,
  partial_area_m2               numeric(14,2),
  partial_description           text,
  created_by_citizen_id         uuid,  -- tham chiếu identity.citizen(id), đồng bộ qua sự kiện, không khoá ngoại
  created_via_delegation_id     uuid,  -- tham chiếu identity.delegation(id), đồng bộ qua sự kiện, không khoá ngoại
  created_at                    timestamptz NOT NULL DEFAULT now(),
  updated_at                    timestamptz NOT NULL DEFAULT now(),
  version                       integer NOT NULL DEFAULT 1,
  CONSTRAINT chk_case_code_format CHECK (case_code ~ '^[A-Z]{2}-[A-Z]{2}-[0-9]{3}-[0-9]{3,4}$'),
  CONSTRAINT chk_case_step CHECK (step_no BETWEEN 1 AND 8),
  -- Địa bàn tạm (docs/06 AC-002): thửa đất chưa xác định được phường, xã mới. Hồ sơ gắn tạm
  -- admin_unit_code suy từ bản đồ chuyển đổi, kèm danh sách mọi đơn vị ứng viên (ít nhất hai
  -- phần tử, không phần tử rỗng, chứa admin_unit_code). Hết tạm thì bỏ danh sách. Chính sách
  -- hàng (V002__access.sql) cho cán bộ của mọi đơn vị ứng viên thấy hồ sơ.
  CONSTRAINT chk_case_provisional_unit CHECK (
    (admin_unit_provisional = false AND admin_unit_candidate_codes IS NULL)
    OR (admin_unit_provisional = true
        AND cardinality(admin_unit_candidate_codes) >= 2
        AND array_position(admin_unit_candidate_codes, NULL) IS NULL
        AND admin_unit_code = ANY (admin_unit_candidate_codes))),
  CONSTRAINT chk_case_price CHECK (declared_price_vnd IS NULL OR declared_price_vnd > 0),
  CONSTRAINT chk_case_draft_not_submitted CHECK (state <> 'draft' OR submitted_at IS NULL),
  CONSTRAINT chk_case_rejected_at CHECK (state <> 'rejected' OR rejected_at IS NOT NULL),
  CONSTRAINT chk_case_payment_mode CHECK (payment_mode IS NULL OR payment_mode IN
    ('through_platform', 'direct_transfer', 'other_agreement')),
  -- Hồ sơ một phần phải xác định được phần nào: diện tích và mô tả vị trí (BR-083)
  CONSTRAINT chk_case_partial CHECK (
    is_partial = false
    OR (partial_area_m2 IS NOT NULL AND partial_area_m2 > 0
        AND partial_description IS NOT NULL AND length(btrim(partial_description)) > 0)),
  -- Giai đoạn 1 chỉ thế chấp và cho thuê có hồ sơ một phần
  CONSTRAINT chk_case_partial_type CHECK (
    is_partial = false OR case_type IN ('mortgage', 'lease')),
  -- Bỏ bước đặt cọc và bỏ bước công bố tin với bốn hình thức ngoài chuyển nhượng (BR-088)
  CONSTRAINT chk_case_publish_listing CHECK (
    publish_listing = false OR case_type = 'transfer')
);
COMMENT ON COLUMN transaction_case.reference_price_vnd IS 'Giá bảng nhân hệ số K nhân diện tích, chốt tại thời điểm nộp.';
COMMENT ON COLUMN transaction_case.sla_paused_seconds IS 'Thời gian ở awaiting_supplement và suspended, không tính vào thời hạn xử lý.';
COMMENT ON COLUMN transaction_case.is_partial IS 'Thế chấp hoặc cho thuê một phần thửa đất. Trigger tương thích đọc cột này nên để ở đây, không để trong bảng chi tiết.';
COMMENT ON COLUMN transaction_case.case_type IS 'Hình thức giao dịch. Cả năm giá trị đều thuộc giai đoạn 1; đường đi qua các trạng thái khác nhau theo giá trị này.';

CREATE INDEX idx_case_state_due ON transaction_case (state, current_step_due_at);
CREATE INDEX idx_case_unit_state ON transaction_case (admin_unit_code, state);
CREATE INDEX idx_case_branch_state ON transaction_case (registry_branch_id, state);
CREATE INDEX idx_case_provisional_units ON transaction_case USING GIN (admin_unit_candidate_codes)
  WHERE admin_unit_provisional = true;
CREATE INDEX idx_case_parcel_history ON transaction_case (parcel_id, created_at DESC);
CREATE INDEX idx_case_citizen ON transaction_case (created_by_citizen_id, created_at DESC);
CREATE INDEX idx_case_sla_breached ON transaction_case (sla_breached, state) WHERE sla_breached = true;
CREATE TRIGGER trg_set_updated_at BEFORE UPDATE ON transaction_case
  FOR EACH ROW EXECUTE FUNCTION set_updated_at();

-- 6.14 Thực thi ma trận tương thích ở mức cơ sở dữ liệu.
--
-- Vì sao không dùng EXCLUDE constraint: điều kiện tương thích là một bảng tra do
-- cơ quan duyệt (transaction_type_compatibility), không phải một toán tử so sánh
-- trên cùng một bảng, nên EXCLUDE không biểu diễn được.
-- Vì sao vẫn có thêm một chỉ mục duy nhất một phần: trigger đọc bảng tra nên đúng
-- với mọi cấu hình, nhưng chỉ mục cho một bảo đảm cứng mà tranh chấp đồng thời
-- không phá được, cho nhóm hình thức loại trừ lẫn nhau. Nếu cơ quan đổi ma trận
-- cho bốn hình thức trong nhóm này thì phải di trú lại chỉ mục, không chỉ sửa bảng.
--
-- Hồ sơ "mở" ở đây là hồ sơ không ở draft và không ở trạng thái đóng. Hồ sơ nháp
-- không chặn thửa đất, nếu không một bản nháp bỏ quên sẽ khoá thửa vô thời hạn.
CREATE UNIQUE INDEX uq_case_exclusive_open
  ON transaction_case (parcel_id)
  WHERE case_type IN ('transfer', 'gift', 'inheritance', 'mortgage')
    AND state NOT IN ('draft', 'completed', 'rejected', 'returned', 'cancelled');

CREATE OR REPLACE FUNCTION check_case_type_compatibility() RETURNS trigger
LANGUAGE plpgsql
SET search_path = shared, common, public
AS $$
DECLARE
  other         record;
  compat        record;
  parcel_area   numeric(14,2);
  committed_area numeric(14,2);
BEGIN
  IF NEW.state IN ('draft', 'completed', 'rejected', 'returned', 'cancelled') THEN
    RETURN NEW;
  END IF;

  -- Khoá dòng thửa đất để hai hồ sơ nộp đồng thời không cùng vượt qua phép kiểm
  SELECT area_m2 INTO parcel_area FROM land_parcel WHERE id = NEW.parcel_id FOR UPDATE;

  FOR other IN
    SELECT id, case_code, case_type, is_partial, partial_area_m2
    FROM transaction_case
    WHERE parcel_id = NEW.parcel_id
      AND id <> NEW.id
      AND state NOT IN ('draft', 'completed', 'rejected', 'returned', 'cancelled')
  LOOP
    SELECT * INTO compat FROM transaction_type_compatibility
      WHERE type_a = NEW.case_type AND type_b = other.case_type;

    IF NOT FOUND THEN
      RAISE EXCEPTION 'Chua nap ma tran tuong thich cho cap hinh thuc % va %',
        NEW.case_type, other.case_type
        USING ERRCODE = 'integrity_constraint_violation';
    END IF;

    IF compat.is_compatible = false THEN
      RAISE EXCEPTION 'Thua dat dang co ho so % hinh thuc %, khong mo duoc ho so hinh thuc %: %',
        other.case_code, other.case_type, NEW.case_type, compat.reason
        USING ERRCODE = 'integrity_constraint_violation';
    END IF;

    IF compat.requires_disjoint_area
       AND (NEW.is_partial = false OR other.is_partial = false) THEN
      RAISE EXCEPTION 'Hai ho so cung ton tai tren thua dat nay phai la ho so mot phan: % va %',
        other.case_code, NEW.case_code
        USING ERRCODE = 'integrity_constraint_violation';
    END IF;
  END LOOP;

  -- Tổng diện tích các phần đang bị ràng buộc không vượt diện tích thửa (BR-084)
  SELECT COALESCE(sum(partial_area_m2), 0) INTO committed_area
  FROM transaction_case
  WHERE parcel_id = NEW.parcel_id
    AND id <> NEW.id
    AND is_partial = true
    AND state NOT IN ('draft', 'completed', 'rejected', 'returned', 'cancelled');

  IF NEW.is_partial = true
     AND committed_area + NEW.partial_area_m2 > parcel_area THEN
    RAISE EXCEPTION 'Tong dien tich cac phan dang bi rang buoc (%) vuot dien tich thua (%)',
      committed_area + NEW.partial_area_m2, parcel_area
      USING ERRCODE = 'integrity_constraint_violation';
  END IF;

  RETURN NEW;
END;
$$;

CREATE TRIGGER trg_case_type_compatibility
  BEFORE INSERT OR UPDATE OF state, case_type, parcel_id, is_partial, partial_area_m2
  ON transaction_case
  FOR EACH ROW EXECUTE FUNCTION check_case_type_compatibility();

-- Kiểm tính đủ của hồ sơ tại thời điểm gửi: cặp vai bắt buộc theo hình thức, bảng
-- chi tiết tương ứng đã có, và tổng phần nhận của thừa kế đã đủ (BR-081, BR-087).
-- Trigger trên case_party chỉ chạy khi có thay đổi bên tham gia, nên lần kiểm ở
-- bước gửi hồ sơ phải nằm ở đây.
CREATE OR REPLACE FUNCTION check_case_submit_requirements() RETURNS trigger
LANGUAGE plpgsql
SET search_path = shared, "transaction", common, public
AS $$
DECLARE
  required_roles  case_party_role[];
  r               case_party_role;
  total_pct       numeric;
  heir_count      integer;
BEGIN
  required_roles := CASE NEW.case_type
    WHEN 'transfer'    THEN ARRAY['transferor', 'transferee']::case_party_role[]
    WHEN 'gift'        THEN ARRAY['donor', 'donee']::case_party_role[]
    WHEN 'inheritance' THEN ARRAY['decedent', 'heir']::case_party_role[]
    WHEN 'mortgage'    THEN ARRAY['mortgagor', 'mortgagee']::case_party_role[]
    WHEN 'lease'       THEN ARRAY['lessor', 'lessee']::case_party_role[]
  END;

  FOREACH r IN ARRAY required_roles LOOP
    IF NOT EXISTS (SELECT 1 FROM case_party WHERE case_id = NEW.id AND role = r) THEN
      RAISE EXCEPTION 'Ho so hinh thuc % thieu ben tham gia vai %', NEW.case_type, r
        USING ERRCODE = 'integrity_constraint_violation';
    END IF;
  END LOOP;

  IF NEW.case_type = 'mortgage'
     AND NOT EXISTS (SELECT 1 FROM case_mortgage_detail WHERE case_id = NEW.id) THEN
    RAISE EXCEPTION 'Ho so the chap thieu dieu khoan the chap (case_mortgage_detail)'
      USING ERRCODE = 'integrity_constraint_violation';
  END IF;

  IF NEW.case_type = 'lease'
     AND NOT EXISTS (SELECT 1 FROM case_lease_detail WHERE case_id = NEW.id) THEN
    RAISE EXCEPTION 'Ho so cho thue thieu dieu khoan cho thue (case_lease_detail)'
      USING ERRCODE = 'integrity_constraint_violation';
  END IF;

  IF NEW.case_type = 'inheritance' THEN
    IF NOT EXISTS (SELECT 1 FROM case_inheritance_detail WHERE case_id = NEW.id) THEN
      RAISE EXCEPTION 'Ho so thua ke thieu can cu thua ke (case_inheritance_detail)'
        USING ERRCODE = 'integrity_constraint_violation';
    END IF;
    SELECT count(*), COALESCE(sum(share_pct), 0) INTO heir_count, total_pct
      FROM case_party WHERE case_id = NEW.id AND role = 'heir';
    IF (SELECT share_mode FROM case_inheritance_detail WHERE case_id = NEW.id) = 'percentage'
       AND total_pct <> 100 THEN
      RAISE EXCEPTION 'Ho so thua ke co % nguoi nhan, tong ty le phan nhan la %, phai bang 100',
        heir_count, total_pct
        USING ERRCODE = 'integrity_constraint_violation';
    END IF;
  END IF;

  RETURN NEW;
END;
$$;

CREATE TRIGGER trg_case_submit_requirements
  BEFORE UPDATE OF state ON transaction_case
  FOR EACH ROW
  WHEN (OLD.state = 'draft' AND NEW.state = 'submitted')
  EXECUTE FUNCTION check_case_submit_requirements();

-- -----------------------------------------------------------------------------
-- REPLICA IDENTITY FULL cho bảng nguồn CDC đẩy sang ClickHouse
-- -----------------------------------------------------------------------------

ALTER TABLE transaction_case     REPLICA IDENTITY FULL;

-- -----------------------------------------------------------------------------
-- Dữ liệu khởi tạo bắt buộc (chỉ gồm giá trị đã chốt trong tài liệu nghiệp vụ)
-- -----------------------------------------------------------------------------

-- 12.10 Ma trận tương thích giữa các hình thức giao dịch trên cùng một thửa đất.
-- Nạp đủ 25 cặp có thứ tự để trigger không bao giờ gặp cặp thiếu. Bảng đối xứng.
-- approved_by_label và approved_at còn rỗng: ma trận đang chờ Văn phòng Đăng ký
-- đất đai duyệt, xem [CẦN CHỐT] tại docs/01-nghiep-vu.md mục 3.4.
INSERT INTO transaction_type_compatibility (type_a, type_b, is_compatible,
                                            requires_disjoint_area, reason) VALUES
  ('transfer', 'transfer', false, false,
   'Hai hồ sơ chuyển nhượng cùng thửa thì không xác định được bên chuyển nhượng hợp pháp ở thời điểm đăng bộ'),
  ('transfer', 'gift', false, false, 'Tặng cho loại trừ mọi hình thức khác'),
  ('transfer', 'inheritance', false, false, 'Thừa kế loại trừ mọi hình thức khác'),
  ('transfer', 'mortgage', false, false, 'Phải giải chấp trước khi chuyển nhượng'),
  ('transfer', 'lease', false, false,
   'Hai hồ sơ cùng làm biến động trên một thửa, thứ tự đăng bộ không xác định'),
  ('gift', 'transfer', false, false, 'Tặng cho loại trừ mọi hình thức khác'),
  ('gift', 'gift', false, false, 'Một thửa chỉ tặng cho một lần tại một thời điểm'),
  ('gift', 'inheritance', false, false, 'Thừa kế loại trừ mọi hình thức khác'),
  ('gift', 'mortgage', false, false, 'Phải giải chấp trước khi tặng cho'),
  ('gift', 'lease', false, false, 'Tặng cho loại trừ mọi hình thức khác'),
  ('inheritance', 'transfer', false, false, 'Thừa kế loại trừ mọi hình thức khác'),
  ('inheritance', 'gift', false, false, 'Thừa kế loại trừ mọi hình thức khác'),
  ('inheritance', 'inheritance', false, false,
   'Di sản của một người để lại chỉ phân chia một lần'),
  ('inheritance', 'mortgage', false, false, 'Thừa kế loại trừ mọi hình thức khác'),
  ('inheritance', 'lease', false, false, 'Thừa kế loại trừ mọi hình thức khác'),
  ('mortgage', 'transfer', false, false, 'Phải giải chấp trước khi chuyển nhượng'),
  ('mortgage', 'gift', false, false, 'Phải giải chấp trước khi tặng cho'),
  ('mortgage', 'inheritance', false, false, 'Thừa kế loại trừ mọi hình thức khác'),
  ('mortgage', 'mortgage', false, false,
   'Giai đoạn 1 chưa mô hình hoá thứ tự ưu tiên giữa nhiều bên nhận thế chấp'),
  ('mortgage', 'lease', true, true,
   'Thế chấp một phần và cho thuê một phần, hai phần diện tích không chồng lấn'),
  ('lease', 'transfer', false, false,
   'Hai hồ sơ cùng làm biến động trên một thửa, thứ tự đăng bộ không xác định'),
  ('lease', 'gift', false, false, 'Tặng cho loại trừ mọi hình thức khác'),
  ('lease', 'inheritance', false, false, 'Thừa kế loại trừ mọi hình thức khác'),
  ('lease', 'mortgage', true, true,
   'Thế chấp một phần và cho thuê một phần, hai phần diện tích không chồng lấn'),
  ('lease', 'lease', true, true,
   'Nhiều hợp đồng thuê trên các phần diện tích khác nhau, các phần không chồng lấn');
