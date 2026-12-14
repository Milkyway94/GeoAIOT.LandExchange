-- =============================================================================
-- Sàn giao dịch đất đai thành phố Cần Thơ — PostgreSQL 16 + PostGIS 3.4
-- db/transaction/migrations/V009__party_unique_fee_roles.sql
--
-- Task T3.C2 (hợp đồng sau đợt 3a'/3b, gom "Cần sửa hợp đồng" của T3.4, T3.2b, T3.1b, T3.3b, T3.6).
-- Mọi mục dưới đây là ĐỀ XUẤT của tài liệu, không phải bản chốt; mã CC ở docs/12.
--
-- 1. uq_case_party (V001) tính khoá (case_id, role, COALESCE(citizen_id, <uuid 0>)): mọi dòng chưa gắn công
--    dân cùng vai trong một hồ sơ bị gộp một khoá, nên hai người thừa kế (hai bên nhận tặng cho...) chưa
--    đăng nhập sàn không ghi được cùng lúc (T3.4-PARTY-UNIQUE). Thay bằng bốn chỉ mục duy nhất một phần,
--    giữ chống trùng thật:
--      uq_case_party_citizen    (case_id, role, citizen_id)        khi citizen_id có giá trị
--      uq_case_party_nid        (case_id, role, national_id_hash)  khi national_id_hash có giá trị, KỂ CẢ dòng
--                               đã gắn công dân: cùng một người (cùng băm số định danh) không đứng hai dòng cùng
--                               vai, dù một dòng đã gắn và một dòng chưa.
--      uq_case_party_org        (case_id, role, organization_id)   dòng tổ chức chưa có băm số định danh
--      uq_case_party_unknown    (case_id, role)                    dòng không có citizen_id, băm số định danh và
--                               organization_id: giữ đúng hành vi cũ (một dòng như vậy mỗi vai).
-- 2. fee_payer_role thêm vai của bốn hình thức ngoài chuyển nhượng, đúng tên vai case_party_role:
--    donor, donee, heir, mortgagor, mortgagee, lessor, lessee. transfer giữ transferor, transferee. Quy tắc:
--    fee_item.payer_role trùng vai (case_party.role) của payer_party_id (trg_fee_item_payer_role, chỉ kiểm khi
--    ghi). fee_type thêm mortgage_registration_fee (phí đăng ký thế chấp, docs/01 mục 1). Giá trị mới đặt SAU
--    giá trị cũ để số thứ tự trong .proto (gddd.transaction.v1) không đổi.
--    Cách làm: đổi tên kiểu cũ, tạo kiểu mới cùng tên bằng CREATE TYPE, đổi kiểu cột, xoá kiểu cũ. Không dùng
--    ALTER TYPE ... ADD VALUE: (a) giá trị thêm bằng ADD VALUE không dùng được trong cùng giao dịch nạp;
--    (b) các script kiểm (kiem-tra-ten.py, kiem-tra-doi-chieu.py, contracts/proto/kiem-tra-enum.py) đọc định
--    nghĩa enum từ CREATE TYPE, bản sau thắng bản trước.
--    Dòng fee_item đã ghi của hồ sơ không phải chuyển nhượng được đổi payer_role theo vai của payer_party_id
--    (hiện thực T3.4 ghi transferor/transferee cho mọi hình thức).
-- 3. Khoá cấu hình fee_schedule_hdnd thêm mức mortgage_registration_fee_vnd = null (chờ CC-51, không tự đặt số).
-- 4. payment_order.order_kind: 'fee' (đơn nộp nghĩa vụ tài chính) hoặc 'escrow_deposit' (đơn nộp tiền cọc).
--    Trước đây phân biệt bằng tài khoản thụ hưởng. Dòng đã có: đơn có khoản fee_item trỏ tới là 'fee', còn lại
--    là 'escrow_deposit' nếu tài khoản thụ hưởng trùng tài khoản của một escrow_deposit, không thì 'fee'
--    (chỉ dữ liệu máy phát triển; chưa có môi trường vận hành).
-- 5. case_mortgage_detail: đã ghi registered_at thì phải có registration_no (chk_mortgage_registration_no,
--    NOT VALID: dòng ghi trước migration này không bị kiểm lại). complete-registration của thế chấp nhận
--    registration_no (docs/04 QT-F15).
-- 6. Trường của artboard SubmitMortgage, SubmitLease, SubmitInheritance chưa có cột (báo cáo T3.5; docs/04
--    QT-MD7, QT-LD5, QT-ID6b):
--    case_mortgage_detail.credit_institution_branch (chi nhánh, phòng giao dịch nơi ký hợp đồng),
--      loan_purpose (mục đích vay, thông tin thống kê: business, housing, consumption, other);
--    case_lease_detail.land_use_purpose (mục đích sử dụng đất trong thời gian thuê, chữ tự do);
--    lease_rent_cycle thêm semiannual (sáu tháng một lần), đặt giữa quarterly và yearly (enum không có trong
--      .proto nên đổi thứ tự không phá số thứ tự nào);
--    case_inheritance_detail.decedent_died_on, decedent_last_residence_text (ngày mất, nơi thường trú cuối của
--      người để lại di sản; công dân khai theo giấy chứng tử, cán bộ đối chiếu ở bước 3; CC-207);
--    case_party.is_minor, resides_abroad (người nhận chưa thành niên, đang ở nước ngoài: cờ để cán bộ xét
--      riêng; is_minor suy từ ngày sinh trong dữ liệu dân cư, resides_abroad do công dân khai; null là chưa biết), tax_code, representative_name,
--      head_office_address (bên là tổ chức: mã số doanh nghiệp, người đại diện theo pháp luật, địa chỉ trụ sở;
--      đối chiếu Cơ sở dữ liệu quốc gia về đăng ký doanh nghiệp khi có đầu nối, CC-20).
-- Quyền: không thêm bảng; cột mới thuộc bảng đã cấp cho svc_transaction. Chính sách hàng không đổi.
-- Phụ thuộc: transaction V001, V002, V008.
-- =============================================================================

SET search_path TO "transaction", common, public;

-- 1. Chỉ mục duy nhất của case_party -------------------------------------------------
DROP INDEX uq_case_party;
CREATE UNIQUE INDEX uq_case_party_citizen ON case_party (case_id, role, citizen_id)
  WHERE citizen_id IS NOT NULL;
CREATE UNIQUE INDEX uq_case_party_nid ON case_party (case_id, role, national_id_hash)
  WHERE national_id_hash IS NOT NULL;
CREATE UNIQUE INDEX uq_case_party_org ON case_party (case_id, role, organization_id)
  WHERE citizen_id IS NULL AND national_id_hash IS NULL AND organization_id IS NOT NULL;
CREATE UNIQUE INDEX uq_case_party_unknown ON case_party (case_id, role)
  WHERE citizen_id IS NULL AND national_id_hash IS NULL AND organization_id IS NULL;
COMMENT ON INDEX uq_case_party_nid IS
  'Một người (băm số định danh) không đứng hai dòng cùng vai trong một hồ sơ, đã gắn công dân hay chưa. T3.C2, đề xuất.';

-- 2. fee_payer_role, fee_type -------------------------------------------------------
ALTER TYPE fee_payer_role RENAME TO fee_payer_role_v001;
CREATE TYPE fee_payer_role AS ENUM (
  'transferor', 'transferee',
  'donor', 'donee', 'heir', 'mortgagor', 'mortgagee', 'lessor', 'lessee');
ALTER TABLE fee_item
  ALTER COLUMN payer_role TYPE fee_payer_role USING payer_role::text::fee_payer_role;
DROP TYPE fee_payer_role_v001;

ALTER TYPE fee_type RENAME TO fee_type_v001;
CREATE TYPE fee_type AS ENUM (
  'personal_income_tax', 'registration_fee', 'appraisal_fee',
  'change_registration_fee', 'notary_fee', 'other',
  'mortgage_registration_fee');
ALTER TABLE fee_item
  ALTER COLUMN fee_type TYPE fee_type USING fee_type::text::fee_type;
DROP TYPE fee_type_v001;

-- Dòng đã ghi: payer_role theo vai thật của bên nộp (hồ sơ không phải chuyển nhượng).
UPDATE fee_item f
   SET payer_role = cp.role::text::fee_payer_role
  FROM case_party cp, shared.transaction_case c
 WHERE cp.id = f.payer_party_id
   AND c.id = f.case_id
   AND c.case_type <> 'transfer'
   AND cp.role::text IN ('donor', 'donee', 'heir', 'mortgagor', 'mortgagee', 'lessor', 'lessee')
   AND f.payer_role::text <> cp.role::text;

CREATE OR REPLACE FUNCTION check_fee_item_payer_role() RETURNS trigger
LANGUAGE plpgsql AS $$
DECLARE
  v_role text;
BEGIN
  SELECT role::text INTO v_role FROM "transaction".case_party WHERE id = NEW.payer_party_id;
  IF v_role IS DISTINCT FROM NEW.payer_role::text THEN
    RAISE EXCEPTION
      'fee_item: payer_role % khong trung vai % cua ben nop (payer_party_id %)',
      NEW.payer_role, coalesce(v_role, '<khong co>'), NEW.payer_party_id
      USING ERRCODE = 'check_violation';
  END IF;
  RETURN NEW;
END;
$$;
COMMENT ON FUNCTION check_fee_item_payer_role() IS
  'fee_item.payer_role phải trùng case_party.role của payer_party_id (T3.C2, đề xuất).';
CREATE TRIGGER trg_fee_item_payer_role_ins BEFORE INSERT ON fee_item
  FOR EACH ROW EXECUTE FUNCTION check_fee_item_payer_role();
CREATE TRIGGER trg_fee_item_payer_role_upd BEFORE UPDATE OF payer_role, payer_party_id ON fee_item
  FOR EACH ROW EXECUTE FUNCTION check_fee_item_payer_role();

-- 3. Mức phí đăng ký thế chấp --------------------------------------------------------
UPDATE system_setting
   SET value = value || '{"mortgage_registration_fee_vnd": null}'::jsonb,
       description = 'Phí đăng ký biến động đất đai, phí đăng ký thế chấp và phí thẩm định hồ sơ. Chưa có số liệu: chờ CC-51; không tự đặt số'
 WHERE key = 'fee_schedule_hdnd';

-- 4. Loại đơn nộp tiền ---------------------------------------------------------------
ALTER TABLE payment_order ADD COLUMN order_kind text NOT NULL DEFAULT 'fee';
ALTER TABLE payment_order
  ADD CONSTRAINT chk_order_kind CHECK (order_kind IN ('fee', 'escrow_deposit'));
UPDATE payment_order o
   SET order_kind = 'escrow_deposit'
 WHERE NOT EXISTS (SELECT 1 FROM fee_item f WHERE f.payment_order_id = o.id)
   AND EXISTS (SELECT 1 FROM escrow_deposit d
                WHERE d.case_id = o.case_id AND d.treasury_account = o.beneficiary_account);
COMMENT ON COLUMN payment_order.order_kind IS
  'fee: đơn nộp nghĩa vụ tài chính (gom fee_item). escrow_deposit: đơn nộp tiền cọc vào tài khoản tạm giữ tại Kho bạc (chỉ chuyển nhượng, BR-089). T3.C2, đề xuất.';
CREATE INDEX idx_order_case_kind ON payment_order (case_id, order_kind, status);

-- 5. Số đăng ký thế chấp ---------------------------------------------------------------
ALTER TABLE case_mortgage_detail
  ADD CONSTRAINT chk_mortgage_registration_no CHECK (registered_at IS NULL
    OR (registration_no IS NOT NULL AND btrim(registration_no) <> '')) NOT VALID;

-- 6. Trường của artboard ---------------------------------------------------------------
ALTER TABLE case_mortgage_detail
  ADD COLUMN credit_institution_branch text,
  ADD COLUMN loan_purpose text;
ALTER TABLE case_mortgage_detail
  ADD CONSTRAINT chk_mortgage_loan_purpose CHECK (loan_purpose IS NULL
    OR loan_purpose IN ('business', 'housing', 'consumption', 'other'));
COMMENT ON COLUMN case_mortgage_detail.loan_purpose IS
  'Mục đích vay, thông tin thống kê, không ảnh hưởng điều kiện (artboard SubmitMortgage). T3.C2, đề xuất.';

ALTER TABLE case_lease_detail ADD COLUMN land_use_purpose text;
ALTER TYPE lease_rent_cycle RENAME TO lease_rent_cycle_v001;
CREATE TYPE lease_rent_cycle AS ENUM ('monthly', 'quarterly', 'semiannual', 'yearly', 'lump_sum');
ALTER TABLE case_lease_detail
  ALTER COLUMN rent_cycle TYPE lease_rent_cycle USING rent_cycle::text::lease_rent_cycle;
DROP TYPE lease_rent_cycle_v001;

ALTER TABLE case_inheritance_detail
  ADD COLUMN decedent_died_on date,
  ADD COLUMN decedent_last_residence_text text;
COMMENT ON COLUMN case_inheritance_detail.decedent_died_on IS
  'Ngày mất của người để lại di sản. Công dân khai theo giấy chứng tử, cán bộ đối chiếu ở bước 3 (CC-207); có đầu nối Cơ sở dữ liệu quốc gia về dân cư thì hệ thống điền.';

ALTER TABLE case_party
  ADD COLUMN is_minor             boolean,
  ADD COLUMN resides_abroad       boolean,
  ADD COLUMN tax_code             text,
  ADD COLUMN representative_name  text,
  ADD COLUMN head_office_address  text;
ALTER TABLE case_party
  ADD CONSTRAINT chk_party_org_fields CHECK (party_kind = 'organization'
    OR (tax_code IS NULL AND representative_name IS NULL AND head_office_address IS NULL));
COMMENT ON COLUMN case_party.is_minor IS
  'Người chưa đủ 18 tuổi tại thời điểm lập hồ sơ (nguồn VNeID). Null là chưa biết. Cờ để cán bộ xét riêng, không chặn gửi. T3.C2, đề xuất.';
COMMENT ON COLUMN case_party.tax_code IS
  'Mã số doanh nghiệp của bên là tổ chức. Đối chiếu Cơ sở dữ liệu quốc gia về đăng ký doanh nghiệp khi có đầu nối (CC-20). T3.C2, đề xuất.';

CALL common.transfer_schema_ownership('transaction');
