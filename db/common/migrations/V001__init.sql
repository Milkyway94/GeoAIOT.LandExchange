-- =============================================================================
-- Sàn giao dịch đất đai thành phố Cần Thơ — PostgreSQL 16 + PostGIS 3.4
-- db/common/migrations/V001__init.sql
--
-- Schema common: phần nền nạp trước mọi schema khác. Không có bảng.
--   - Extension postgis, pgcrypto, pg_trgm, btree_gin, cài vào schema public.
--   - Enum mà bảng hoặc hàm của từ hai schema trở lên dùng. Enum chỉ một schema
--     dùng thì nằm ở schema đó.
--   - Hai hàm trigger dùng chung: set_updated_at, forbid_update_delete.
-- Mọi tài khoản service được quyền USAGE trên schema common.
--
-- Quy ước chung cho mọi tệp migration trong db/ (xem db/README.md):
--   - Câu lệnh tạo đối tượng không ghi tiền tố schema; schema đích do dòng
--     SET search_path ở đầu tệp quyết định. Tham chiếu sang schema khác thì ghi
--     tiền tố tường minh.
--   - Khoá ngoại sang bảng của service khác đã đổi thành cột tham chiếu: giữ kiểu
--     và NOT NULL, ghi chú "tham chiếu <schema>.<bảng>(<cột>), đồng bộ qua sự kiện".
--   - Enum, CHECK, trigger, hàm, chỉ mục, dữ liệu nạp sẵn giữ nguyên như lược đồ
--     gốc specs/schema.sql trước task T0.3.
--   - Hàm đọc bảng tự đặt search_path riêng, vì phiên của mỗi service chỉ có
--     schema của service đó trong search_path.
-- =============================================================================

CREATE SCHEMA IF NOT EXISTS common;

CREATE EXTENSION IF NOT EXISTS postgis WITH SCHEMA public;     -- dữ liệu không gian: thửa đất, ranh giới, vùng giá
CREATE EXTENSION IF NOT EXISTS pgcrypto WITH SCHEMA public;    -- mã hoá mức cột dữ liệu cá nhân, gen_random_uuid()
CREATE EXTENSION IF NOT EXISTS pg_trgm WITH SCHEMA public;     -- tra cứu địa chỉ theo chuỗi gần đúng
CREATE EXTENSION IF NOT EXISTS btree_gin WITH SCHEMA public;   -- chỉ mục GIN trên jsonb details của audit_log

SET search_path TO common, public;

-- -----------------------------------------------------------------------------
-- Enum dùng chung: kiểu mà bảng hoặc hàm của từ hai schema trở lên dùng
-- -----------------------------------------------------------------------------

CREATE TYPE land_use_term_type AS ENUM ('indefinite', 'fixed_term');

CREATE TYPE party_kind AS ENUM ('citizen', 'organization');

CREATE TYPE case_type AS ENUM ('transfer', 'gift', 'mortgage', 'inheritance', 'lease');
CREATE TYPE case_state AS ENUM (
  'draft', 'submitted', 'received', 'verifying', 'pending_leader_approval',
  'published', 'deposit_held', 'contract_signing', 'registering', 'completed',
  'awaiting_supplement', 'suspended', 'rejected', 'returned', 'cancelled');
-- Vai các bên tham gia hồ sơ. Năm hình thức giao dịch dùng chung bảng case_party,
-- mỗi hình thức có cặp vai riêng; co_owner, delegate, notary_office dùng cho mọi hình thức.
CREATE TYPE case_party_role AS ENUM (
  'transferor', 'transferee', 'co_owner', 'delegate', 'notary_office',
  'donor', 'donee', 'decedent', 'heir',
  'mortgagor', 'mortgagee', 'lessor', 'lessee');

-- Bốn điều kiện tại Điều 55 Luật Kinh doanh bất động sản 2023
CREATE TYPE verification_condition_code AS ENUM (
  'has_certificate', 'no_dispute', 'no_seizure', 'within_term');

CREATE TYPE document_signature_status AS ENUM ('valid', 'invalid', 'expired', 'not_applicable');
CREATE TYPE sync_error_code AS ENUM (
  'e_mismatch_owner', 'e_area_diff', 'e_addr_unresolved',
  'e_treasury_ref', 'e_cert_not_found', 'e_other');

CREATE TYPE notification_channel AS ENUM ('zalo', 'sms', 'email', 'in_app');
CREATE TYPE publishable_content_status AS ENUM ('draft', 'published', 'withdrawn');

-- -----------------------------------------------------------------------------
-- Hàm trigger dùng chung cho mọi schema
-- -----------------------------------------------------------------------------

-- Tự cập nhật updated_at trên mọi bảng nghiệp vụ
CREATE OR REPLACE FUNCTION set_updated_at() RETURNS trigger
LANGUAGE plpgsql AS $$
BEGIN
  NEW.updated_at := now();
  RETURN NEW;
END;
$$;

-- Chặn UPDATE và DELETE trên các bảng bất biến (nhật ký kiểm toán, lịch sử quyết định)
CREATE OR REPLACE FUNCTION forbid_update_delete() RETURNS trigger
LANGUAGE plpgsql AS $$
BEGIN
  RAISE EXCEPTION 'Bang % la bat bien: khong cho phep UPDATE hoac DELETE', TG_TABLE_NAME
    USING ERRCODE = 'restrict_violation';
END;
$$;
