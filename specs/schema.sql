-- =============================================================================
-- Sàn giao dịch đất đai thành phố Cần Thơ
-- Lược đồ cơ sở dữ liệu PostgreSQL 16 + PostGIS 3.4 — BẢN GỘP, SINH TỰ ĐỘNG
--
-- KHÔNG SỬA TAY TỆP NÀY. Nguồn chuẩn của lược đồ là các migration trong db/,
-- mỗi service một schema (task T0.3, ADR-001, D-03). Tệp này là các migration
-- nối lại theo thứ tự nạp ở db/thu-tu-nap.txt, sinh bằng db/gop-schema.sh.
-- Nạp tệp này vào một cơ sở dữ liệu trống cho cùng kết quả với db/nap-thu.sh.
--
-- Khớp với docs/03-mo-hinh-du-lieu.md. Tên bảng, tên trường tiếng Anh
-- snake_case; mô tả tiếng Việt. Khoá chính uuid sinh theo UUID v7 ở tầng ứng
-- dụng; gen_random_uuid() chỉ là mặc định dự phòng cho bản ghi do job nền hoặc
-- câu SQL thủ công tạo.
-- =============================================================================

-- >>>>>>>>>>>>>>>>>>>> nguồn: db/common/migrations/V001__init.sql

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

-- >>>>>>>>>>>>>>>>>>>> nguồn: db/common/migrations/V002__roles.sql

-- =============================================================================
-- Sàn giao dịch đất đai thành phố Cần Thơ — PostgreSQL 16 + PostGIS 3.4
-- db/common/migrations/V002__roles.sql
--
-- Tài khoản cơ sở dữ liệu và hàm đọc ngữ cảnh phiên cho chính sách hàng (task T1.C1).
-- Căn cứ: docs/02 ADR-001 hệ quả 1 (mỗi service một tài khoản, chỉ quyền trên schema
-- của mình; ngoại lệ vùng shared ở hệ quả 2); docs/06 mục 3.2 lớp 2, mục 4 (AC-010,
-- AC-011); CLAUDE.md ràng buộc 6, 9, 10.
--
-- PHẢI CHẠY BẰNG SIÊU NGƯỜI DÙNG: tạo vai trò BYPASSRLS chỉ siêu người dùng làm được.
-- Vai trò là đối tượng của cả cụm, nên câu tạo viết lặp lại được (nạp cơ sở dữ liệu thứ
-- hai trên cùng cụm không lỗi) và luôn đặt lại thuộc tính cho đúng, kể cả khi vai trò
-- đã có từ trước với thuộc tính khác.
--
-- Không có mật khẩu nào trong tệp này. Chín vai trò đăng nhập tạo với PASSWORD NULL
-- (không đăng nhập bằng mật khẩu được cho tới khi đặt); mật khẩu đặt lúc triển khai từ
-- kho bí mật, cách làm ở db/README.md mục "Tài khoản cơ sở dữ liệu".
--
-- Vai trò:
--   gddd_owner        NOLOGIN. Chủ mọi schema, bảng, hàm của sàn. Công cụ di trú đăng
--                     nhập bằng một vai trò thành viên của gddd_owner rồi SET ROLE.
--                     Không BYPASSRLS: bảng bật FORCE ROW LEVEL SECURITY nên chủ bảng
--                     cũng chịu chính sách hàng.
--   gddd_integrity    NOLOGIN, BYPASSRLS. Chỉ làm chủ các hàm SECURITY DEFINER kiểm ràng
--                     buộc liên dòng (ma trận tương thích, đủ bên tham gia, phần nhận
--                     thừa kế, thời hạn thuê) và hàm is_case_party. Các hàm này phải thấy
--                     mọi dòng, không phụ thuộc phạm vi của phiên gọi; nếu chịu chính sách
--                     hàng thì phép kiểm trở thành rỗng và bị lách. Chỉ được SELECT trên
--                     đúng các bảng các hàm đọc.
--   gddd_public_read  NOLOGIN. Chỉ SELECT trên hai view công khai (shared.public_land_parcel,
--                     transaction.public_listing). Service phục vụ đường công khai
--                     SET LOCAL ROLE sang vai trò này trước câu truy vấn công khai.
--   gddd_cdc          NOLOGIN khi nạp, REPLICATION, BYPASSRLS (task T1.C5). Tài khoản của
--                     Debezium (CDC sang Kafka, docs/05 mục 5.15). Thuộc tính vai trò
--                     (REPLICATION, BYPASSRLS) KHÔNG thừa hưởng qua thành viên, nên Debezium
--                     phải đăng nhập bằng chính gddd_cdc: lúc triển khai hạ tầng chuyển
--                     LOGIN và đặt mật khẩu SCRAM (cách làm như svc_*, db/README.md). Quyền
--                     đọc bảng và publication ở common/migrations/V003__cdc.sql.
--   svc_<service>     LOGIN, chín vai trò ứng dụng, một cho mỗi service. NOSUPERUSER,
--                     NOBYPASSRLS, NOCREATEDB, NOCREATEROLE, NOREPLICATION, không là chủ
--                     bảng nào, không là thành viên của gddd_owner hay gddd_integrity.
--                     Quyền trên bảng cấp ở tệp V<n>__access.sql của từng schema.
-- =============================================================================

SET search_path TO common, public;

-- -----------------------------------------------------------------------------
-- 1. Vai trò
-- -----------------------------------------------------------------------------

DO $$
DECLARE
  r text;
BEGIN
  FOREACH r IN ARRAY ARRAY['gddd_owner', 'gddd_integrity', 'gddd_public_read'] LOOP
    IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = r) THEN
      EXECUTE format('CREATE ROLE %I NOLOGIN', r);
    END IF;
  END LOOP;

  FOREACH r IN ARRAY ARRAY['svc_identity', 'svc_land_parcel', 'svc_transaction', 'svc_pricing',
                           'svc_blockchain', 'svc_notification', 'svc_reporting', 'svc_document',
                           'svc_integration_gateway'] LOOP
    IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = r) THEN
      EXECUTE format('CREATE ROLE %I LOGIN PASSWORD NULL', r);
    END IF;
    -- Đặt lại thuộc tính mỗi lần nạp: vai trò ứng dụng không bao giờ là siêu người dùng,
    -- không bỏ qua chính sách hàng, không sao chép (session_replication_role, slot).
    EXECUTE format('ALTER ROLE %I LOGIN NOSUPERUSER NOBYPASSRLS NOCREATEDB NOCREATEROLE '
                   'NOREPLICATION INHERIT', r);
  END LOOP;
END;
$$;

ALTER ROLE gddd_owner       NOLOGIN NOSUPERUSER NOBYPASSRLS NOCREATEDB NOCREATEROLE NOREPLICATION;
ALTER ROLE gddd_integrity   NOLOGIN NOSUPERUSER BYPASSRLS   NOCREATEDB NOCREATEROLE NOREPLICATION;
ALTER ROLE gddd_public_read NOLOGIN NOSUPERUSER NOBYPASSRLS NOCREATEDB NOCREATEROLE NOREPLICATION;

-- Debezium (T1.C5). Tạo NOLOGIN; câu ALTER dưới KHÔNG đặt LOGIN/NOLOGIN để chạy lại tệp này
-- không tắt đăng nhập mà hạ tầng đã mở. BYPASSRLS cần cho lần chụp đầu (snapshot): câu SELECT
-- của lần chụp chịu chính sách hàng như mọi câu đọc khác (26 bảng FORCE ROW LEVEL SECURITY),
-- không đặt biến phiên app.* thì đọc ra 0 dòng và bản sao ClickHouse thiếu dữ liệu mà không
-- báo lỗi. Đọc WAL logic (pgoutput) không chịu chính sách hàng. Giới hạn bù lại: chỉ SELECT
-- đúng danh sách bảng trong V003__cdc.sql, không quyền ghi, không là thành viên vai trò nào.
DO $$
BEGIN
  IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'gddd_cdc') THEN
    CREATE ROLE gddd_cdc NOLOGIN PASSWORD NULL;
  END IF;
END;
$$;
ALTER ROLE gddd_cdc NOSUPERUSER BYPASSRLS NOCREATEDB NOCREATEROLE REPLICATION NOINHERIT;

-- Chủ schema cần quyền CREATE trên cơ sở dữ liệu để công cụ di trú chạy được
-- CREATE SCHEMA IF NOT EXISTS ở đầu mỗi tệp khi đã SET ROLE gddd_owner.
DO $$
BEGIN
  EXECUTE format('GRANT CREATE ON DATABASE %I TO gddd_owner', current_database());
END;
$$;

-- Đường công khai: hai service có tuyến công khai được SET ROLE sang gddd_public_read,
-- nhưng không thừa hưởng quyền của nó (INHERIT FALSE).
GRANT gddd_public_read TO svc_transaction WITH INHERIT FALSE, SET TRUE;
GRANT gddd_public_read TO svc_land_parcel WITH INHERIT FALSE, SET TRUE;

-- Mọi vai trò dùng enum và hàm dùng chung ở common.
GRANT USAGE ON SCHEMA common TO
  svc_identity, svc_land_parcel, svc_transaction, svc_pricing, svc_blockchain,
  svc_notification, svc_reporting, svc_document, svc_integration_gateway,
  gddd_integrity, gddd_public_read;

-- -----------------------------------------------------------------------------
-- 2. Ngữ cảnh phiên cho chính sách hàng (docs/06 mục 3.2 lớp 2)
--
-- Service đặt sáu biến bằng set_config(<tên>, <giá trị>, true) — tương đương SET LOCAL —
-- ở đầu MỖI giao dịch, từ cùng ngữ cảnh phạm vi mà tầng truy cập dữ liệu dùng (lớp 1):
--   app.actor_kind             officer | citizen | system | public
--   app.actor_id               uuid của cán bộ (identity.officer.id) hoặc công dân
--                              (identity.citizen.id); rỗng với system, public
--   app.roles                  mảng mã vai trò, cú pháp mảng PostgreSQL: {receiving_officer}
--   app.admin_unit_codes       mảng mã phường, xã được phép (đã giải từ chi nhánh): {31117,31120}
--   app.city_wide              on | off  (phạm vi toàn thành phố)
--   app.can_view_case_content  on | off  (role.can_view_case_content)
-- Biến thiếu hoặc rỗng: hàm dưới trả giá trị đóng (không thấy gì). Mảng sai cú pháp: câu
-- truy vấn lỗi, cũng là đóng. Biến đặt bằng SET LOCAL hết hiệu lực khi giao dịch kết thúc,
-- nên dùng được với PgBouncer chế độ giao dịch.
-- -----------------------------------------------------------------------------

CREATE OR REPLACE FUNCTION app_setting(p_name text) RETURNS text
LANGUAGE sql STABLE PARALLEL SAFE AS $$
  SELECT nullif(btrim(current_setting(p_name, true)), '')
$$;
COMMENT ON FUNCTION app_setting(text) IS 'Biến phiên app.*; NULL khi chưa đặt hoặc rỗng (SET LOCAL hết hạn để lại chuỗi rỗng).';

CREATE OR REPLACE FUNCTION app_flag(p_name text) RETURNS boolean
LANGUAGE sql STABLE PARALLEL SAFE AS $$
  SELECT coalesce(lower(common.app_setting(p_name)) IN ('on', 'true'), false)
$$;

CREATE OR REPLACE FUNCTION app_actor_kind() RETURNS text
LANGUAGE sql STABLE PARALLEL SAFE AS $$
  SELECT CASE WHEN common.app_setting('app.actor_kind') IN ('officer', 'citizen', 'system', 'public')
              THEN common.app_setting('app.actor_kind') END
$$;

CREATE OR REPLACE FUNCTION app_actor_id() RETURNS uuid
LANGUAGE sql STABLE PARALLEL SAFE AS $$
  SELECT common.app_setting('app.actor_id')::uuid
$$;

CREATE OR REPLACE FUNCTION app_roles() RETURNS text[]
LANGUAGE sql STABLE PARALLEL SAFE AS $$
  SELECT coalesce(common.app_setting('app.roles')::text[], '{}'::text[])
$$;

CREATE OR REPLACE FUNCTION app_admin_unit_codes() RETURNS text[]
LANGUAGE sql STABLE PARALLEL SAFE AS $$
  SELECT coalesce(common.app_setting('app.admin_unit_codes')::text[], '{}'::text[])
$$;

-- Công dân đang đăng nhập; NULL với mọi loại khác.
CREATE OR REPLACE FUNCTION app_citizen_id() RETURNS uuid
LANGUAGE sql STABLE PARALLEL SAFE AS $$
  SELECT CASE WHEN common.app_actor_kind() = 'citizen' THEN common.app_actor_id() END
$$;

-- Có ngữ cảnh địa bàn nghiệp vụ: tiến trình nền, hoặc cán bộ có mã, có vai trò và KHÔNG
-- mang vai trò system_admin (CLAUDE.md ràng buộc 9, docs/06 AC-010). Cán bộ mang
-- system_admin không đọc được dữ liệu nghiệp vụ kể cả khi phạm vi ghi toàn thành phố.
CREATE OR REPLACE FUNCTION app_scope_reader() RETURNS boolean
LANGUAGE sql STABLE PARALLEL SAFE AS $$
  SELECT CASE common.app_actor_kind()
           WHEN 'system'  THEN true
           WHEN 'officer' THEN common.app_actor_id() IS NOT NULL
                               AND cardinality(common.app_roles()) > 0
                               AND NOT ('system_admin' = ANY (common.app_roles()))
           ELSE false
         END
$$;

-- Được đọc nội dung hồ sơ nghiệp vụ (dữ liệu cá nhân của các bên).
CREATE OR REPLACE FUNCTION app_content_reader() RETURNS boolean
LANGUAGE sql STABLE PARALLEL SAFE AS $$
  SELECT common.app_scope_reader() AND common.app_flag('app.can_view_case_content')
$$;

CREATE OR REPLACE FUNCTION app_is_city_wide() RETURNS boolean
LANGUAGE sql STABLE PARALLEL SAFE AS $$
  SELECT common.app_scope_reader() AND common.app_flag('app.city_wide')
$$;

-- Mã phường, xã thuộc phạm vi của phiên (docs/06 mục 3.2, CLAUDE.md ràng buộc 10).
CREATE OR REPLACE FUNCTION app_unit_in_scope(p_code text) RETURNS boolean
LANGUAGE sql STABLE PARALLEL SAFE AS $$
  SELECT common.app_scope_reader()
         AND (common.app_flag('app.city_wide') OR p_code = ANY (common.app_admin_unit_codes()))
$$;

-- Hồ sơ thuộc phạm vi, kể cả hồ sơ có địa bàn tạm: cán bộ của MỌI đơn vị ứng viên đều
-- thấy (docs/06 AC-002).
CREATE OR REPLACE FUNCTION app_case_unit_in_scope(p_code text, p_provisional boolean, p_candidates text[])
RETURNS boolean
LANGUAGE sql STABLE PARALLEL SAFE AS $$
  SELECT common.app_unit_in_scope(p_code)
         OR (p_provisional IS TRUE
             AND common.app_scope_reader()
             AND p_candidates && common.app_admin_unit_codes())
$$;

-- -----------------------------------------------------------------------------
-- 3. Chuyển quyền chủ sở hữu một schema sang gddd_owner
--
-- Gọi ở cuối tệp V<n>__access.sql của từng schema. Đổi chủ schema, bảng (kể cả phân
-- vùng), view, chuỗi số độc lập, hàm, kiểu enum. Bỏ qua đối tượng đã thuộc gddd_owner
-- hoặc gddd_integrity. Chỉ chủ hiện tại hoặc siêu người dùng chạy được.
-- -----------------------------------------------------------------------------
CREATE OR REPLACE PROCEDURE transfer_schema_ownership(p_schema name)
LANGUAGE plpgsql AS $$
DECLARE
  o record;
BEGIN
  EXECUTE format('ALTER SCHEMA %I OWNER TO gddd_owner', p_schema);

  FOR o IN
    SELECT c.relname, c.relkind
      FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace
     WHERE n.nspname = p_schema
       AND c.relkind IN ('r', 'p', 'v', 'm', 'f', 'S')
       AND pg_get_userbyid(c.relowner) NOT IN ('gddd_owner', 'gddd_integrity')
       AND NOT (c.relkind = 'S' AND EXISTS (
             SELECT 1 FROM pg_depend d
              WHERE d.objid = c.oid AND d.classid = 'pg_class'::regclass AND d.deptype IN ('a', 'i')))
  LOOP
    EXECUTE format('ALTER %s %I.%I OWNER TO gddd_owner',
                   CASE o.relkind WHEN 'v' THEN 'VIEW' WHEN 'm' THEN 'MATERIALIZED VIEW'
                                  WHEN 'f' THEN 'FOREIGN TABLE' WHEN 'S' THEN 'SEQUENCE'
                                  ELSE 'TABLE' END,
                   p_schema, o.relname);
  END LOOP;

  FOR o IN
    SELECT p.oid::regprocedure AS sig, p.prokind
      FROM pg_proc p JOIN pg_namespace n ON n.oid = p.pronamespace
     WHERE n.nspname = p_schema
       AND pg_get_userbyid(p.proowner) NOT IN ('gddd_owner', 'gddd_integrity')
  LOOP
    EXECUTE format('ALTER %s %s OWNER TO gddd_owner',
                   CASE o.prokind WHEN 'p' THEN 'PROCEDURE' ELSE 'FUNCTION' END, o.sig);
  END LOOP;

  FOR o IN
    SELECT t.typname
      FROM pg_type t JOIN pg_namespace n ON n.oid = t.typnamespace
     WHERE n.nspname = p_schema
       AND t.typtype IN ('e', 'd')
       AND pg_get_userbyid(t.typowner) NOT IN ('gddd_owner', 'gddd_integrity')
  LOOP
    EXECUTE format('ALTER TYPE %I.%I OWNER TO gddd_owner', p_schema, o.typname);
  END LOOP;
END;
$$;
REVOKE ALL ON PROCEDURE transfer_schema_ownership(name) FROM PUBLIC;

CALL transfer_schema_ownership('common');

-- >>>>>>>>>>>>>>>>>>>> nguồn: db/identity/migrations/V001__init.sql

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

-- Xác thực cán bộ theo D-08 (chủ đầu tư chốt 10/12/2026, docs/13 mục 13.2): cán bộ
-- đăng nhập qua Keycloak tự host, realm cán bộ. Sàn không giữ mật khẩu, khoá yếu tố
-- thứ hai hay mã dự phòng. 'keycloak' là giá trị mặc định và là giá trị duy nhất
-- dùng được ở giai đoạn 1. Ba giá trị còn lại giữ từ thiết kế theo QĐ-4:
-- 'platform_db' bị chk_officer_credential cấm (không còn cột mật khẩu);
-- 'agency_directory', 'city_sso' chưa dùng, vì liên kết thư mục hay SSO thành phố nay
-- làm trong Keycloak (docs/06 mục 5.3). CẦN CHỐT: T0.7-OFFICER-SOURCE (bỏ hẳn ba giá trị).
CREATE TYPE officer_identity_source AS ENUM ('keycloak', 'platform_db', 'agency_directory', 'city_sso');
CREATE TYPE second_factor_method AS ENUM ('totp', 'security_key', 'sms');
CREATE TYPE second_factor_status AS ENUM ('pending_enrollment', 'active', 'revoked');
-- Enum officer_session_state (phiên chưa hoàn tất) đã bỏ theo D-08: các bước chưa
-- hoàn tất (chờ yếu tố thứ hai, đăng ký yếu tố thứ hai, đổi mật khẩu) diễn ra trên
-- trang của Keycloak trước khi có token; sàn chỉ thấy phiên khi đã có token hợp lệ.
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

-- 4.5 Cán bộ. Xác thực hai lớp bắt buộc (thực thi ở realm cán bộ của Keycloak);
-- duyệt hồ sơ phải ký số cá nhân. Không có cột mật khẩu nào (D-08).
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
  identity_source                 officer_identity_source NOT NULL DEFAULT 'keycloak',
  account_valid_to                date,
  mfa_enabled                     boolean NOT NULL DEFAULT true,
  signing_certificate_serial      text,
  signing_certificate_valid_to    date,
  allowed_ip_cidrs                cidr[] NOT NULL DEFAULT '{}',
  ui_preferences                  jsonb NOT NULL DEFAULT '{}'::jsonb,
  account_status                  account_status NOT NULL DEFAULT 'active',
  last_login_at                   timestamptz,
  last_access_review_at           date,
  created_at                      timestamptz NOT NULL DEFAULT now(),
  updated_at                      timestamptz NOT NULL DEFAULT now(),
  version                         integer NOT NULL DEFAULT 1,
  -- D-08: mọi tài khoản cán bộ có external_id. Với nguồn 'keycloak', external_id là
  -- định danh người dùng của Keycloak (claim sub của token realm cán bộ), khoá nối
  -- giữa token và bản ghi officer (AC-063). 'platform_db' bị cấm vì sàn không còn
  -- giữ mật khẩu: không còn đường nào xác thực được một tài khoản nguồn đó.
  CONSTRAINT chk_officer_credential CHECK (
    identity_source <> 'platform_db' AND external_id IS NOT NULL),
  -- Khẳng định, không phải cấu hình: không tài khoản cán bộ nào được miễn yếu tố
  -- thứ hai (AC-030). Keycloak thực thi; cột này để sàn không có bản ghi nói khác.
  CONSTRAINT chk_officer_mfa CHECK (mfa_enabled = true)
);
COMMENT ON COLUMN officer.external_id IS
  'Nguon keycloak: claim sub cua token realm can bo. Bat buoc (chk_officer_credential).';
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

-- 4.11 (đã bỏ theo D-08) Lịch sử mật khẩu cán bộ: chặn dùng lại mật khẩu (AC-067)
-- nay là chính sách lịch sử mật khẩu của realm cán bộ trong Keycloak.

-- 4.12 Yếu tố thứ hai đã đăng ký của cán bộ (chương 06 mục 5.5). Theo D-08, khoá
-- TOTP, khoá công khai thiết bị và mã dự phòng nằm trong Keycloak, không nằm ở đây.
-- Bảng này giữ: (1) siêu dữ liệu các yếu tố đã đăng ký, đồng bộ từ sự kiện quản trị
-- của Keycloak, credential_ref là mã credential trong Keycloak; (2) dấu vết đặt lại
-- yếu tố thứ hai kèm xác nhận của lãnh đạo đơn vị. identity-service chỉ gọi Keycloak
-- xoá credential sau khi đã ghi được dòng thoả chk_osf_reset_confirmed.
CREATE TABLE officer_second_factor (
  id                      uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  officer_id              uuid NOT NULL REFERENCES officer(id),
  method                  second_factor_method NOT NULL,
  status                  second_factor_status NOT NULL DEFAULT 'pending_enrollment',
  label                   text,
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
  -- Yếu tố đã đăng ký xong phải trỏ được tới credential trong Keycloak.
  CONSTRAINT chk_osf_material CHECK (
    status = 'pending_enrollment' OR credential_ref IS NOT NULL),
  CONSTRAINT chk_osf_enrolled CHECK (status <> 'active' OR enrolled_at IS NOT NULL),
  CONSTRAINT chk_osf_revoke CHECK (
    status <> 'revoked' OR (revoked_at IS NOT NULL AND revoke_reason IS NOT NULL)),
  -- Đặt lại yếu tố thứ hai khi cán bộ mất thiết bị phải có xác nhận của lãnh đạo
  -- đơn vị: đây là đường đi vòng quanh biện pháp bảo vệ mạnh nhất của hệ thống.
  -- Lãnh đạo xác nhận phải khác người đặt lại.
  CONSTRAINT chk_osf_reset_confirmed CHECK (
    revoked_by_officer_id IS NULL
    OR revoked_by_officer_id = officer_id
    OR (leader_confirmed_by IS NOT NULL AND leader_confirmed_at IS NOT NULL
        AND leader_confirmed_by <> revoked_by_officer_id))
);
COMMENT ON COLUMN officer_second_factor.credential_ref IS
  'Ma credential trong Keycloak. Khong chua khoa, khong chua du lieu ca nhan.';
CREATE UNIQUE INDEX uq_osf_active_method
  ON officer_second_factor (officer_id, method) WHERE status = 'active';
CREATE TRIGGER trg_set_updated_at BEFORE UPDATE ON officer_second_factor
  FOR EACH ROW EXECUTE FUNCTION set_updated_at();

-- 4.13 (đã bỏ theo D-08) Mã dự phòng dùng một lần: nếu dùng thì là mã dự phòng của
-- Keycloak; sàn không lưu giá trị băm nào của mã.

-- 4.14 Phiên và thiết bị của cán bộ (chương 04 mục 3.20). Bảng này **không** lưu
-- giá trị token: danh tính của phiên là sid, trùng claim sid của phiên Keycloak
-- (docs/06 KC-03); danh sách phiên đã thu hồi nằm ở Redis tới khi exp trôi qua.
-- Dòng chỉ được tạo khi sàn nhận token hợp lệ đã qua hai yếu tố, nên không còn trạng
-- thái phiên chưa hoàn tất (D-08). Địa chỉ IP chỉ lưu dạng đã che tám bit cuối.
CREATE TABLE officer_session (
  sid                     text PRIMARY KEY,
  officer_id              uuid NOT NULL REFERENCES officer(id),
  device_label            text NOT NULL,
  user_agent_hash         bytea,
  client_ip_masked        text NOT NULL,
  client_ip_in_allowlist  boolean NOT NULL DEFAULT true,
  second_factor_method    second_factor_method,
  second_factor_at        timestamptz NOT NULL,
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

-- Hộp thư ra (transactional outbox) của identity-service. Service ghi vào đây trong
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

-- >>>>>>>>>>>>>>>>>>>> nguồn: db/land_parcel/migrations/V001__init.sql

-- =============================================================================
-- Sàn giao dịch đất đai thành phố Cần Thơ — PostgreSQL 16 + PostGIS 3.4
-- db/land_parcel/migrations/V001__init.sql
--
-- Schema land_parcel, phần 1, sở hữu: land-parcel-service.
-- Danh mục hành chính theo phiên bản, ánh xạ đơn vị cũ sang mới, loại đất.
--
-- Cùng schema này còn chứa sáu bảng của integration-gateway (đầu nối, phiên đồng
-- bộ, hàng đợi lỗi đồng bộ, cửa sổ gỡ lỗi, nhật ký gọi kết nối kèm phân vùng).
-- integration-gateway không có schema riêng trong 8 schema của bản Technical
-- Design mục 3.1; đặt ở đây vì phần lớn lỗi đồng bộ là lỗi iLIS trên thửa đất.
-- Tài khoản của integration-gateway chỉ được quyền trên sáu bảng đó.
-- CẦN CHỐT: T0.3-INTEGRATION-SCHEMA — giữ ở land_parcel hay thêm schema
-- integration riêng. Người trả lời: chủ đầu tư.
--
-- Phần 2 (V002__parcel.sql) chứa các bảng trỏ tới shared.land_parcel, nên nạp
-- sau db/shared. Phụ thuộc: common.
-- Quy ước chung (search_path, cột tham chiếu thay khoá ngoại): db/README.md.
-- =============================================================================

CREATE SCHEMA IF NOT EXISTS land_parcel;
SET search_path TO land_parcel, common, public;

-- -----------------------------------------------------------------------------
-- Enum chỉ schema này dùng
-- -----------------------------------------------------------------------------

-- Đơn vị hành chính: cấp huyện đã bỏ từ 01/7/2025 theo Nghị quyết 1668/NQ-UBTVQH15,
-- nên chỉ còn ba cấp giá trị: thành phố, phường, xã.
CREATE TYPE admin_unit_level AS ENUM ('city', 'ward', 'commune');
CREATE TYPE admin_unit_status AS ENUM ('active', 'merged', 'dissolved');
CREATE TYPE certificate_status AS ENUM ('issued', 'processing', 'not_issued', 'revoked', 'replaced');

CREATE TYPE restriction_type AS ENUM (
  'seizure', 'mortgage', 'planning_recovery', 'court_order', 'other');
CREATE TYPE restriction_status AS ENUM (
  'active', 'expiring', 'expired', 'released', 'pending_review');
CREATE TYPE restriction_source AS ENUM (
  'ilis_sync', 'enforcement_agency', 'planning_db', 'court_manual', 'bank_manual', 'officer_manual');
CREATE TYPE restriction_impact AS ENUM ('block_all', 'partial_limit', 'informational');

CREATE TYPE integration_status AS ENUM ('healthy', 'degraded', 'down', 'not_connected');
CREATE TYPE sync_job_type AS ENUM (
  'ilis_full', 'ilis_delta', 'treasury_reconcile', 'planning_layer',
  'tax_obligation', 'notary_contract', 'population_check');
CREATE TYPE sync_job_status AS ENUM ('queued', 'running', 'succeeded', 'failed', 'partial');
CREATE TYPE sync_error_status AS ENUM ('open', 'investigating', 'resolved', 'ignored');

-- Nhật ký từng lần gọi kết nối. Mặc định không lưu nội dung thông điệp.
CREATE TYPE integration_call_direction AS ENUM ('outbound', 'inbound');
CREATE TYPE integration_payload_capture AS ENUM ('none', 'verbose_window');

-- -----------------------------------------------------------------------------
-- Bảng, chỉ mục, trigger
-- -----------------------------------------------------------------------------

-- 3.1 Đơn vị hành chính, lưu theo phiên bản.
-- Từ 01/7/2025 Cần Thơ còn 103 đơn vị cấp xã: 31 phường và 72 xã.
-- Bản ghi của đơn vị đã hết hiệu lực được giữ lại để tra địa chỉ cũ ghi trên
-- Giấy chứng nhận cấp trước 01/7/2025.
CREATE TABLE admin_unit (
  code                  text PRIMARY KEY,
  name                  text NOT NULL,
  short_code            text,
  level                 admin_unit_level NOT NULL,
  parent_code           text REFERENCES admin_unit(code),
  status                admin_unit_status NOT NULL DEFAULT 'active',
  valid_from            date NOT NULL,
  valid_to              date,
  previous_code         text REFERENCES admin_unit(code),
  legal_basis           text,
  legacy_province_code  text,
  centroid              geometry(Point, 4326),
  boundary              geometry(MultiPolygon, 4326),
  created_at            timestamptz NOT NULL DEFAULT now(),
  updated_at            timestamptz NOT NULL DEFAULT now(),
  version               integer NOT NULL DEFAULT 1,
  CONSTRAINT chk_admin_unit_validity CHECK (valid_to IS NULL OR valid_to > valid_from),
  CONSTRAINT chk_admin_unit_short_code CHECK (short_code IS NULL OR short_code ~ '^[A-Z]{2}$')
);
COMMENT ON TABLE  admin_unit IS 'Đơn vị hành chính lưu theo phiên bản. Cấp huyện đã bỏ từ 01/7/2025.';
COMMENT ON COLUMN admin_unit.short_code IS 'Mã viết tắt 2 chữ cái dùng trong mã hồ sơ, ví dụ NK, TA.';
COMMENT ON COLUMN admin_unit.previous_code IS 'Đơn vị tiền nhiệm khi quan hệ một đối một; nhiều đối nhiều dùng admin_unit_mapping.';
COMMENT ON COLUMN admin_unit.legacy_province_code IS 'Địa bàn trước sắp xếp: Cần Thơ cũ, Hậu Giang cũ, Sóc Trăng cũ.';

CREATE UNIQUE INDEX uq_admin_unit_short_code_active
  ON admin_unit (short_code) WHERE status = 'active' AND short_code IS NOT NULL;
CREATE INDEX idx_admin_unit_status_level ON admin_unit (status, level);
CREATE INDEX idx_admin_unit_previous ON admin_unit (previous_code);
CREATE INDEX idx_admin_unit_boundary ON admin_unit USING GIST (boundary);
CREATE TRIGGER trg_set_updated_at BEFORE UPDATE ON admin_unit
  FOR EACH ROW EXECUTE FUNCTION set_updated_at();

-- Danh mục hành chính có phiên bản (CLAUDE.md ràng buộc 2; docs/03 mục 2.4 và 3.1):
-- không sửa trực tiếp, không xoá. Đổi tên, mã, cấp, đơn vị cha, ranh giới... là tạo
-- bản ghi mới (previous_code, admin_unit_mapping) và đóng hiệu lực bản ghi cũ.
-- Cột duy nhất được UPDATE là cột vòng đời của việc đóng hiệu lực:
--   valid_to  chỉ đặt một lần, từ NULL sang một ngày (không mở lại, không dời);
--   status    chỉ đi từ active sang merged hoặc dissolved (không quay lại);
-- cộng updated_at, version do quy ước chung (docs/03 mục 2.3, 2.5).
-- CẦN CHỐT: T0.8-ADMIN-UNIT-GEOMETRY — chỉnh centroid, boundary hoặc short_code
-- không kèm thay đổi pháp lý có phải tạo phiên bản mới không. Mặc định ở đây: có
-- (chặn UPDATE). Người trả lời: Văn phòng Đăng ký đất đai.
CREATE OR REPLACE FUNCTION guard_admin_unit_version() RETURNS trigger
LANGUAGE plpgsql
SET search_path = land_parcel, common, public  -- ST_OrderingEquals nằm ở public
AS $$
BEGIN
  IF TG_OP IN ('DELETE', 'TRUNCATE') THEN
    RAISE EXCEPTION
      'admin_unit co phien ban: khong duoc xoa (%), dong hieu luc bang valid_to va status', TG_OP
      USING ERRCODE = 'restrict_violation';
  END IF;
  IF NEW.code IS DISTINCT FROM OLD.code
     OR NEW.name IS DISTINCT FROM OLD.name
     OR NEW.short_code IS DISTINCT FROM OLD.short_code
     OR NEW.level IS DISTINCT FROM OLD.level
     OR NEW.parent_code IS DISTINCT FROM OLD.parent_code
     OR NEW.valid_from IS DISTINCT FROM OLD.valid_from
     OR NEW.previous_code IS DISTINCT FROM OLD.previous_code
     OR NEW.legal_basis IS DISTINCT FROM OLD.legal_basis
     OR NEW.legacy_province_code IS DISTINCT FROM OLD.legacy_province_code
     OR NOT ST_OrderingEquals(NEW.centroid, OLD.centroid)
     OR (NEW.centroid IS NULL) <> (OLD.centroid IS NULL)
     OR NOT ST_OrderingEquals(NEW.boundary, OLD.boundary)
     OR (NEW.boundary IS NULL) <> (OLD.boundary IS NULL)
     OR NEW.created_at IS DISTINCT FROM OLD.created_at THEN
    RAISE EXCEPTION
      'admin_unit % co phien ban: khong sua truc tiep ma, ten, cap, don vi cha, ranh gioi; tao ban ghi moi', OLD.code
      USING ERRCODE = 'restrict_violation';
  END IF;
  IF NEW.valid_to IS DISTINCT FROM OLD.valid_to AND OLD.valid_to IS NOT NULL THEN
    RAISE EXCEPTION
      'admin_unit % da dong hieu luc ngay %: khong mo lai, khong doi ngay', OLD.code, OLD.valid_to
      USING ERRCODE = 'restrict_violation';
  END IF;
  IF NEW.status IS DISTINCT FROM OLD.status
     AND NOT (OLD.status = 'active' AND NEW.status IN ('merged', 'dissolved')) THEN
    RAISE EXCEPTION
      'admin_unit %: trang thai chi di tu active sang merged hoac dissolved (dang %, yeu cau %)',
      OLD.code, OLD.status, NEW.status
      USING ERRCODE = 'restrict_violation';
  END IF;
  RETURN NEW;
END;
$$;
CREATE TRIGGER trg_admin_unit_versioned
  BEFORE UPDATE OR DELETE ON admin_unit
  FOR EACH ROW EXECUTE FUNCTION guard_admin_unit_version();
CREATE TRIGGER trg_admin_unit_no_truncate
  BEFORE TRUNCATE ON admin_unit
  FOR EACH STATEMENT EXECUTE FUNCTION guard_admin_unit_version();

-- 3.2 Ánh xạ đơn vị hành chính cũ sang đơn vị hiện hành.
-- Một đơn vị cũ có thể tách vào nhiều đơn vị mới: khi đó is_ambiguous = true và
-- cán bộ địa chính phải chọn đơn vị đúng cho từng thửa đất.
CREATE TABLE admin_unit_mapping (
  id                uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  old_unit_code     text NOT NULL REFERENCES admin_unit(code),
  new_unit_code     text NOT NULL REFERENCES admin_unit(code),
  is_ambiguous      boolean NOT NULL DEFAULT false,
  resolution_hint   text,
  effective_date    date NOT NULL,
  legal_basis       text,
  created_at        timestamptz NOT NULL DEFAULT now(),
  updated_at        timestamptz NOT NULL DEFAULT now(),
  version           integer NOT NULL DEFAULT 1,
  CONSTRAINT uq_admin_unit_mapping UNIQUE (old_unit_code, new_unit_code),
  CONSTRAINT chk_admin_unit_mapping_distinct CHECK (old_unit_code <> new_unit_code)
);
COMMENT ON TABLE admin_unit_mapping IS 'Bản đồ chuyển đổi địa chỉ sau sắp xếp đơn vị hành chính.';

CREATE INDEX idx_aum_old ON admin_unit_mapping (old_unit_code);
CREATE INDEX idx_aum_new ON admin_unit_mapping (new_unit_code);
CREATE TRIGGER trg_set_updated_at BEFORE UPDATE ON admin_unit_mapping
  FOR EACH ROW EXECUTE FUNCTION set_updated_at();

-- 3.3 Loại đất theo Luật Đất đai 2024
CREATE TABLE land_type (
  code               text PRIMARY KEY,
  name               text NOT NULL,
  group_code         text NOT NULL,
  default_term_type  land_use_term_type NOT NULL,
  is_tradable        boolean NOT NULL DEFAULT true,
  sort_order         integer NOT NULL DEFAULT 0,
  is_active          boolean NOT NULL DEFAULT true,
  created_at         timestamptz NOT NULL DEFAULT now(),
  updated_at         timestamptz NOT NULL DEFAULT now(),
  version            integer NOT NULL DEFAULT 1,
  CONSTRAINT chk_land_type_group CHECK (group_code IN
    ('residential', 'agricultural', 'commercial', 'production', 'public', 'other'))
);
COMMENT ON TABLE land_type IS 'Danh mục loại đất, ví dụ ODT đất ở tại đô thị.';
CREATE TRIGGER trg_set_updated_at BEFORE UPDATE ON land_type
  FOR EACH ROW EXECUTE FUNCTION set_updated_at();

-- 10.3 Đầu nối hệ thống ngoài: 8 đầu nối, trong đó Toà án nhân dân và
-- Cơ sở dữ liệu quốc gia về doanh nghiệp chưa kết nối.
CREATE TABLE integration_endpoint (
  code                  text PRIMARY KEY,
  name                  text NOT NULL,
  owner_agency          text NOT NULL,
  purpose               text NOT NULL,
  status                integration_status NOT NULL DEFAULT 'not_connected',
  base_url              text,
  auth_method           text,
  sync_mode             text NOT NULL DEFAULT 'manual_entry',
  sync_schedule_cron    text,
  avg_latency_ms        integer,
  latency_warning_ms    integer NOT NULL DEFAULT 1000,
  last_sync_at          timestamptz,
  last_success_at       timestamptz,
  pending_error_count   integer NOT NULL DEFAULT 0,
  call_count_24h        integer NOT NULL DEFAULT 0,
  success_rate_24h      numeric(5,2),
  circuit_state         text NOT NULL DEFAULT 'closed',
  risk_note             text,
  is_active             boolean NOT NULL DEFAULT true,
  created_at            timestamptz NOT NULL DEFAULT now(),
  updated_at            timestamptz NOT NULL DEFAULT now(),
  version               integer NOT NULL DEFAULT 1,
  CONSTRAINT chk_endpoint_sync_mode CHECK (sync_mode IN ('realtime', 'scheduled', 'manual_entry')),
  CONSTRAINT chk_endpoint_circuit CHECK (circuit_state IN ('closed', 'open', 'half_open')),
  CONSTRAINT chk_endpoint_auth CHECK (auth_method IS NULL OR auth_method IN
    ('mtls', 'oauth2_client_credentials', 'api_key_signed', 'manual_entry'))
);
CREATE TRIGGER trg_set_updated_at BEFORE UPDATE ON integration_endpoint
  FOR EACH ROW EXECUTE FUNCTION set_updated_at();

-- 10.4 Phiên đồng bộ
CREATE TABLE sync_job (
  id                uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  endpoint_code     text NOT NULL REFERENCES integration_endpoint(code),
  job_type          sync_job_type NOT NULL,
  trigger_kind      text NOT NULL DEFAULT 'schedule',
  triggered_by      uuid,  -- tham chiếu identity.officer(id), đồng bộ qua sự kiện, không khoá ngoại
  status            sync_job_status NOT NULL DEFAULT 'queued',
  started_at        timestamptz,
  finished_at       timestamptz,
  records_read      integer NOT NULL DEFAULT 0,
  records_matched   integer NOT NULL DEFAULT 0,
  records_updated   integer NOT NULL DEFAULT 0,
  records_error     integer NOT NULL DEFAULT 0,
  cursor_from       text,
  cursor_to         text,
  error_summary     text,
  created_at        timestamptz NOT NULL DEFAULT now(),
  updated_at        timestamptz NOT NULL DEFAULT now(),
  version           integer NOT NULL DEFAULT 1,
  CONSTRAINT chk_sync_trigger_kind CHECK (trigger_kind IN ('schedule', 'manual', 'event')),
  CONSTRAINT chk_sync_manual_actor CHECK (trigger_kind <> 'manual' OR triggered_by IS NOT NULL)
);
CREATE INDEX idx_sync_job_endpoint ON sync_job (endpoint_code, created_at DESC);
CREATE TRIGGER trg_set_updated_at BEFORE UPDATE ON sync_job
  FOR EACH ROW EXECUTE FUNCTION set_updated_at();

-- 10.5 Hàng đợi lỗi đồng bộ. Hệ thống không tự ghi đè dữ liệu gốc: cán bộ địa
-- chính quyết định cách xử lý, và thửa đất bị tạm khoá giao dịch trong lúc chờ.
CREATE TABLE sync_error_queue (
  id                        uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  endpoint_code             text NOT NULL REFERENCES integration_endpoint(code),
  sync_job_id               uuid REFERENCES sync_job(id),
  error_code                sync_error_code NOT NULL,
  error_message             text NOT NULL,
  parcel_id                 uuid,  -- tham chiếu shared.land_parcel(id), đồng bộ qua sự kiện, không khoá ngoại
  case_id                   uuid,  -- tham chiếu shared.transaction_case(id), đồng bộ qua sự kiện, không khoá ngoại
  payment_transaction_id    uuid,  -- tham chiếu transaction.payment_transaction(id), đồng bộ qua sự kiện, không khoá ngoại
  platform_value            jsonb,
  external_value            jsonb,
  occurrence_count          integer NOT NULL DEFAULT 1,
  first_seen_at             timestamptz NOT NULL DEFAULT now(),
  last_seen_at              timestamptz NOT NULL DEFAULT now(),
  status                    sync_error_status NOT NULL DEFAULT 'open',
  resolution_action         text,
  resolved_by               uuid,  -- tham chiếu identity.officer(id), đồng bộ qua sự kiện, không khoá ngoại
  resolved_at               timestamptz,
  resolution_note           text,
  locked_parcel             boolean NOT NULL DEFAULT false,
  created_at                timestamptz NOT NULL DEFAULT now(),
  updated_at                timestamptz NOT NULL DEFAULT now(),
  version                   integer NOT NULL DEFAULT 1,
  CONSTRAINT chk_seq_resolution CHECK (
    status NOT IN ('resolved', 'ignored') OR resolution_note IS NOT NULL),
  CONSTRAINT chk_seq_action CHECK (resolution_action IS NULL OR resolution_action IN
    ('confirm_external', 'confirm_platform', 'select_admin_unit', 'manual_assign', 'no_action'))
);
-- Gom các lần lặp cùng loại lỗi trên cùng đối tượng thành một bản ghi
CREATE UNIQUE INDEX uq_sync_error_target ON sync_error_queue (
  endpoint_code,
  error_code,
  COALESCE(parcel_id, '00000000-0000-0000-0000-000000000000'::uuid),
  COALESCE(payment_transaction_id, '00000000-0000-0000-0000-000000000000'::uuid));
CREATE INDEX idx_sync_error_open ON sync_error_queue (status, endpoint_code, error_code)
  WHERE status = 'open';
CREATE TRIGGER trg_set_updated_at BEFORE UPDATE ON sync_error_queue
  FOR EACH ROW EXECUTE FUNCTION set_updated_at();

-- 10.24 Cửa sổ bật ghi tạm nội dung thông điệp để gỡ lỗi (QT-IL2, QT-IL3).
-- Tối đa 60 phút, luôn có expires_at, tự tắt khi hết hạn. Không có cách bật vô
-- thời hạn. Người phê duyệt phải khác người thực hiện.
CREATE TABLE integration_verbose_window (
  id                      uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  endpoint_code           text NOT NULL REFERENCES integration_endpoint(code),
  enabled_by_officer_id   uuid NOT NULL,  -- tham chiếu identity.officer(id), đồng bộ qua sự kiện, không khoá ngoại
  approved_by_officer_id  uuid NOT NULL,  -- tham chiếu identity.officer(id), đồng bộ qua sự kiện, không khoá ngoại
  reason                  text NOT NULL,
  duration_minutes        smallint NOT NULL,
  started_at              timestamptz NOT NULL DEFAULT now(),
  expires_at              timestamptz NOT NULL,
  disabled_at             timestamptz,
  disabled_by_officer_id  uuid,  -- tham chiếu identity.officer(id), đồng bộ qua sự kiện, không khoá ngoại
  payload_retention_days  smallint NOT NULL DEFAULT 7,
  created_at              timestamptz NOT NULL DEFAULT now(),
  updated_at              timestamptz NOT NULL DEFAULT now(),
  version                 integer NOT NULL DEFAULT 1,
  CONSTRAINT chk_ivw_duration CHECK (duration_minutes BETWEEN 1 AND 60),
  CONSTRAINT chk_ivw_reason CHECK (btrim(reason) <> ''),
  CONSTRAINT chk_ivw_two_person CHECK (approved_by_officer_id <> enabled_by_officer_id),
  CONSTRAINT chk_ivw_expiry CHECK (expires_at > started_at),
  CONSTRAINT chk_ivw_retention CHECK (payload_retention_days = 7)
);
CREATE UNIQUE INDEX uq_ivw_open ON integration_verbose_window (endpoint_code)
  WHERE disabled_at IS NULL;
CREATE TRIGGER trg_set_updated_at BEFORE UPDATE ON integration_verbose_window
  FOR EACH ROW EXECUTE FUNCTION set_updated_at();

-- 10.25 Nhật ký từng lần gọi kết nối tới hệ thống ngoài (chương 04 mục 3.18).
-- Phân vùng theo tháng như audit_log vì đây là bảng tăng nhanh thứ hai.
-- **Tuyệt đối không lưu dữ liệu cá nhân nguyên bản** (chương 09 mục 9.11): bảng
-- chỉ lưu siêu dữ liệu lời gọi, và đường dẫn lưu ở dạng đã che trước khi ghi,
-- không ghi rồi che khi hiển thị. Nội dung thông điệp không bao giờ nằm trong
-- bảng này: khi đang bật cửa sổ gỡ lỗi thì nội dung lưu ở vùng riêng và bảng chỉ
-- giữ khoá tham chiếu payload_ref cùng thời điểm tự xoá.
CREATE TABLE integration_call_log (
  id                    uuid NOT NULL DEFAULT gen_random_uuid(),
  occurred_at           timestamptz NOT NULL DEFAULT now(),
  endpoint_code         text NOT NULL,
  operation             text NOT NULL,
  direction             integration_call_direction NOT NULL DEFAULT 'outbound',
  http_method           text,
  request_path_masked   text NOT NULL,
  http_status           integer,
  result_code           text NOT NULL,
  error_class           text,
  latency_ms            integer NOT NULL,
  retry_count           smallint NOT NULL DEFAULT 0,
  record_count          integer,
  trace_id              text NOT NULL,
  request_id            text,
  correlated_sync_job_id  uuid,
  masking_applied       boolean NOT NULL DEFAULT true,
  payload_capture       integration_payload_capture NOT NULL DEFAULT 'none',
  verbose_window_id     uuid,
  payload_ref           text,
  payload_expires_at    timestamptz,
  PRIMARY KEY (id, occurred_at),
  CONSTRAINT chk_icl_masked CHECK (masking_applied = true),
  CONSTRAINT chk_icl_latency CHECK (latency_ms >= 0),
  CONSTRAINT chk_icl_error_class CHECK (error_class IS NULL OR error_class IN
    ('timeout', 'unavailable', 'auth', 'rate_limit', 'data_conflict', 'bad_request', 'other')),
  -- Mặc định không có nội dung thông điệp; có payload_ref thì phải thuộc một cửa
  -- sổ gỡ lỗi và phải có thời điểm tự xoá (QT-IL1, QT-IL4).
  CONSTRAINT chk_icl_payload CHECK (
    (payload_capture = 'none' AND payload_ref IS NULL AND verbose_window_id IS NULL
     AND payload_expires_at IS NULL)
    OR (payload_capture = 'verbose_window' AND payload_ref IS NOT NULL
        AND verbose_window_id IS NOT NULL AND payload_expires_at IS NOT NULL))
) PARTITION BY RANGE (occurred_at);
COMMENT ON TABLE integration_call_log IS
  'Sieu du lieu loi goi ket noi. Khong chua du lieu ca nhan nguyen ban.';
COMMENT ON COLUMN integration_call_log.request_path_masked IS
  'Duong dan da che truoc khi ghi: so dinh danh, so Giay chung nhan, so dien thoai.';
COMMENT ON COLUMN integration_call_log.payload_ref IS
  'Khoa tro toi vung luu rieng cua cua so go loi. Noi dung khong nam trong bang nay.';

CREATE TABLE integration_call_log_2026m12 PARTITION OF integration_call_log
  FOR VALUES FROM ('2026-12-01 00:00:00+07') TO ('2027-01-01 00:00:00+07');
CREATE TABLE integration_call_log_2027m01 PARTITION OF integration_call_log
  FOR VALUES FROM ('2027-01-01 00:00:00+07') TO ('2027-02-01 00:00:00+07');
CREATE TABLE integration_call_log_2027m02 PARTITION OF integration_call_log
  FOR VALUES FROM ('2027-02-01 00:00:00+07') TO ('2027-03-01 00:00:00+07');

CREATE INDEX idx_icl_occurred ON integration_call_log (occurred_at DESC);
CREATE INDEX idx_icl_endpoint ON integration_call_log (endpoint_code, occurred_at DESC);
CREATE INDEX idx_icl_result ON integration_call_log (endpoint_code, result_code, occurred_at DESC);
CREATE INDEX idx_icl_trace ON integration_call_log (trace_id);
CREATE INDEX idx_icl_payload_expiry ON integration_call_log (payload_expires_at)
  WHERE payload_ref IS NOT NULL;

-- Hộp thư ra (transactional outbox) của land-parcel-service. Service ghi vào đây trong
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

-- Hộp thư ra (transactional outbox) của integration-gateway. Đặt ở schema land_parcel
-- cùng sáu bảng tích hợp (CẦN CHỐT: T0.3-INTEGRATION-SCHEMA), tên riêng vì hai service
-- không dùng chung một hộp thư ra. Service ghi vào đây trong
-- cùng giao dịch cơ sở dữ liệu với hành động nghiệp vụ; một job của chính service đọc
-- và phát lên Kafka (sự kiện nghiệp vụ, kể cả sự kiện audit.entry_recorded mang bản ghi
-- kiểm toán cho blockchain-service, docs/13 mục 13.2). Cột khớp vỏ chung
-- contracts/events/common/envelope.v1.schema.json: id = event_id; actor_kind,
-- actor_id, actor_label = actor. aggregate_id là text (EV-06): uuid ghi ở dạng chuẩn
-- 36 ký tự, bản ghi gốc khoá text (integration_endpoint.code, system_setting.key) ghi
-- nguyên khoá. Không có cột, cờ hay trạng thái nào bỏ qua việc phát.
CREATE TABLE integration_outbox_event (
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
  CONSTRAINT chk_ioutbox_event_version CHECK (event_version >= 1),
  CONSTRAINT chk_ioutbox_traceparent CHECK (traceparent IS NULL OR traceparent ~ '^[0-9a-f]{2}-[0-9a-f]{32}-[0-9a-f]{16}-[0-9a-f]{2}(-.*)?$'),
  CONSTRAINT chk_ioutbox_aggregate_id CHECK (btrim(aggregate_id) <> ''),
  CONSTRAINT chk_ioutbox_actor_kind CHECK (actor_kind IN ('officer', 'citizen', 'system', 'unknown')),
  CONSTRAINT chk_ioutbox_actor_id CHECK (actor_kind IN ('officer', 'citizen') OR actor_id IS NULL)
);
CREATE INDEX idx_ioutbox_unpublished ON integration_outbox_event (created_at) WHERE published_at IS NULL;
CREATE INDEX idx_ioutbox_aggregate ON integration_outbox_event (aggregate_type, aggregate_id);

-- -----------------------------------------------------------------------------
-- Dữ liệu khởi tạo bắt buộc (chỉ gồm giá trị đã chốt trong tài liệu nghiệp vụ)
-- -----------------------------------------------------------------------------

-- 12.1 Đơn vị hành chính cấp thành phố (phiên bản sau 01/7/2025)
INSERT INTO admin_unit (code, name, level, status, valid_from, legal_basis) VALUES
  ('92', 'Thành phố Cần Thơ', 'city', 'active', '2025-07-01', 'Nghị quyết 1668/NQ-UBTVQH15');

-- 12.2 Loại đất
INSERT INTO land_type (code, name, group_code, default_term_type, sort_order) VALUES
  ('ODT', 'Đất ở tại đô thị',            'residential',  'indefinite', 1),
  ('ONT', 'Đất ở tại nông thôn',         'residential',  'indefinite', 2),
  ('TMD', 'Đất thương mại, dịch vụ',     'commercial',   'fixed_term', 3),
  ('SKC', 'Đất sản xuất, kinh doanh',    'production',   'fixed_term', 4),
  ('CLN', 'Đất trồng cây lâu năm',       'agricultural', 'fixed_term', 5),
  ('LUA', 'Đất trồng lúa',               'agricultural', 'fixed_term', 6),
  ('NNP', 'Đất nông nghiệp khác',        'agricultural', 'fixed_term', 7);
-- Danh mục thành phần hồ sơ đầy đủ của tặng cho, thừa kế, thế chấp, cho thuê là dữ
-- liệu nạp theo danh mục thủ tục hành chính đã công bố của tỉnh, không viết ở đây.
-- Xem [CẦN CHỐT] tại docs/01-nghiep-vu.md mục 1.
-- partial_area_sketch là bắt buộc trên thực tế khi hồ sơ là hồ sơ một phần (BR-083);
-- is_required để false vì cột này áp theo hình thức, chưa áp theo điều kiện.

-- 12.8 Tám đầu nối hệ thống ngoài
INSERT INTO integration_endpoint (code, name, owner_agency, purpose, status, sync_mode,
                                  sync_schedule_cron, auth_method, risk_note) VALUES
  ('ilis', 'VNPT iLIS', 'Văn phòng Đăng ký đất đai TP Cần Thơ',
   'Hệ thống đăng ký đất đai, nguồn dữ liệu gốc về hồ sơ địa chính',
   'not_connected', 'scheduled', '0 2 * * *', 'mtls',
   'Sàn không ghi đè iLIS. Khi lệch dữ liệu thì tạm khoá giao dịch thửa đất.'),
  ('vneid', 'VNeID và Cơ sở dữ liệu quốc gia về dân cư', 'Bộ Công an',
   'Định danh và xác thực công dân, tổ chức ở mức 2',
   'not_connected', 'realtime', NULL, 'oauth2_client_credentials',
   'Sàn chỉ nhận kết quả xác thực, không lưu ảnh giấy tờ hay dữ liệu sinh trắc.'),
  ('payment_gateway', 'Cổng thanh toán Dịch vụ công quốc gia', 'Văn phòng Chính phủ',
   'Thanh toán trực tuyến nghĩa vụ tài chính và tiền đặt cọc',
   'not_connected', 'realtime', NULL, 'api_key_signed',
   'Webhook có thể đến trùng hoặc đến muộn; nguồn sự thật cuối cùng là đối soát Kho bạc.'),
  ('treasury', 'Kho bạc Nhà nước', 'Kho bạc Nhà nước TP Cần Thơ',
   'Đối soát thu ngân sách và tài khoản tạm giữ tiền đặt cọc',
   'not_connected', 'scheduled', '0 6,18 * * *', 'mtls',
   'Sàn không có quyền rút tiền. Giải ngân và hoàn trả đều do Kho bạc thực hiện.'),
  ('tax', 'Chi cục Thuế', 'Chi cục Thuế khu vực',
   'Xác định nghĩa vụ tài chính: thuế thu nhập cá nhân và lệ phí trước bạ',
   'not_connected', 'scheduled', NULL, 'mtls',
   'Sàn không tự tính lại số tiền do cơ quan thuế xác định.'),
  ('notary', 'Tổ chức công chứng', 'Sở Tư pháp',
   'Liên thông hợp đồng công chứng',
   'not_connected', 'scheduled', NULL, 'api_key_signed', NULL),
  ('court', 'Toà án nhân dân', 'Toà án nhân dân TP Cần Thơ',
   'Văn bản ngăn chặn, quyết định áp dụng biện pháp khẩn cấp tạm thời, bản án',
   'not_connected', 'manual_entry', NULL, 'manual_entry',
   'Chưa liên thông, đang nhập tay. Rủi ro lớn nhất: quyết định có thể đến sau khi hồ sơ đã sang bước công chứng.'),
  ('business_registry', 'Cơ sở dữ liệu quốc gia về doanh nghiệp', 'Bộ Tài chính',
   'Xác thực tổ chức tham gia giao dịch',
   'not_connected', 'manual_entry', NULL, 'manual_entry',
   'Chưa kết nối. Hiện phải kiểm tra thủ công giấy đăng ký kinh doanh.');

-- >>>>>>>>>>>>>>>>>>>> nguồn: db/pricing/migrations/V001__init.sql

-- =============================================================================
-- Sàn giao dịch đất đai thành phố Cần Thơ — PostgreSQL 16 + PostGIS 3.4
-- db/pricing/migrations/V001__init.sql
--
-- Schema pricing, sở hữu: pricing-service.
-- Vùng giá trị, bảng giá đất, hệ số K. Phụ thuộc: common.
-- Quy ước chung (search_path, cột tham chiếu thay khoá ngoại): db/README.md.
-- =============================================================================

CREATE SCHEMA IF NOT EXISTS pricing;
SET search_path TO pricing, common, public;

-- -----------------------------------------------------------------------------
-- Enum chỉ schema này dùng
-- -----------------------------------------------------------------------------

CREATE TYPE land_price_position AS ENUM ('position_1', 'position_2', 'position_3', 'position_4');

-- -----------------------------------------------------------------------------
-- Bảng, chỉ mục, trigger
-- -----------------------------------------------------------------------------

-- 3.4 Vùng giá trị. Bảng giá hiện hành có 486 vùng.
CREATE TABLE land_price_zone (
  id                uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  zone_code         text NOT NULL,
  name              text NOT NULL,
  admin_unit_code   text NOT NULL,  -- tham chiếu land_parcel.admin_unit(code), đồng bộ qua sự kiện, không khoá ngoại
  street_name       text,
  segment_desc      text,
  geom              geometry(MultiPolygon, 4326),
  price_period_id   uuid NOT NULL,
  is_active         boolean NOT NULL DEFAULT true,
  created_at        timestamptz NOT NULL DEFAULT now(),
  updated_at        timestamptz NOT NULL DEFAULT now(),
  version           integer NOT NULL DEFAULT 1,
  CONSTRAINT uq_land_price_zone UNIQUE (zone_code, price_period_id)
);
COMMENT ON TABLE land_price_zone IS 'Vùng giá trị của bảng giá đất, dùng cho lớp bản đồ giá theo vùng.';
CREATE INDEX idx_lpz_admin_unit ON land_price_zone (admin_unit_code);
CREATE INDEX idx_lpz_geom ON land_price_zone USING GIST (geom);
CREATE TRIGGER trg_set_updated_at BEFORE UPDATE ON land_price_zone
  FOR EACH ROW EXECUTE FUNCTION set_updated_at();

-- 3.5 Bảng giá đất. Kỳ hiện hành áp dụng từ 01/01/2026.
-- Giá bảng là căn cứ tính thuế, lệ phí và tiền sử dụng đất, không phải giá thị trường.
CREATE TABLE land_price_table (
  id                uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  period_id         uuid NOT NULL,
  period_name       text NOT NULL,
  zone_id           uuid NOT NULL REFERENCES land_price_zone(id),
  land_type_code    text NOT NULL,  -- tham chiếu land_parcel.land_type(code), đồng bộ qua sự kiện, không khoá ngoại
  position_code     land_price_position NOT NULL,
  position_desc     text,
  price_per_m2      numeric(18,0) NOT NULL,
  valid_from        date NOT NULL,
  valid_to          date,
  legal_basis       text,
  created_at        timestamptz NOT NULL DEFAULT now(),
  updated_at        timestamptz NOT NULL DEFAULT now(),
  version           integer NOT NULL DEFAULT 1,
  CONSTRAINT uq_land_price_table UNIQUE (zone_id, land_type_code, position_code, valid_from),
  CONSTRAINT chk_land_price_positive CHECK (price_per_m2 > 0),
  CONSTRAINT chk_land_price_validity CHECK (valid_to IS NULL OR valid_to > valid_from)
);
COMMENT ON COLUMN land_price_table.price_per_m2 IS 'Giá bảng, đồng trên mét vuông.';
CREATE INDEX idx_lpt_lookup ON land_price_table (zone_id, land_type_code, valid_from DESC);
CREATE TRIGGER trg_set_updated_at BEFORE UPDATE ON land_price_table
  FOR EACH ROW EXECUTE FUNCTION set_updated_at();

-- 3.6 Hệ số điều chỉnh giá đất. Hiện hành: đất ở tại đô thị 1,15; đất nông nghiệp 1,00.
CREATE TABLE k_coefficient (
  id                uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  land_type_code    text NOT NULL,  -- tham chiếu land_parcel.land_type(code), đồng bộ qua sự kiện, không khoá ngoại
  admin_unit_code   text,  -- tham chiếu land_parcel.admin_unit(code), đồng bộ qua sự kiện, không khoá ngoại
  coefficient       numeric(6,4) NOT NULL,
  valid_from        date NOT NULL,
  valid_to          date,
  legal_basis       text,
  created_at        timestamptz NOT NULL DEFAULT now(),
  updated_at        timestamptz NOT NULL DEFAULT now(),
  version           integer NOT NULL DEFAULT 1,
  CONSTRAINT chk_k_positive CHECK (coefficient > 0),
  CONSTRAINT chk_k_validity CHECK (valid_to IS NULL OR valid_to > valid_from)
);
COMMENT ON COLUMN k_coefficient.admin_unit_code IS 'NULL nghĩa là áp dụng toàn thành phố.';
CREATE UNIQUE INDEX uq_k_coefficient
  ON k_coefficient (land_type_code, COALESCE(admin_unit_code, ''), valid_from);
CREATE TRIGGER trg_set_updated_at BEFORE UPDATE ON k_coefficient
  FOR EACH ROW EXECUTE FUNCTION set_updated_at();

-- Hộp thư ra (transactional outbox) của pricing-service. Service ghi vào đây trong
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

-- >>>>>>>>>>>>>>>>>>>> nguồn: db/shared/migrations/V001__init.sql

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

-- >>>>>>>>>>>>>>>>>>>> nguồn: db/land_parcel/migrations/V002__parcel.sql

-- =============================================================================
-- Sàn giao dịch đất đai thành phố Cần Thơ — PostgreSQL 16 + PostGIS 3.4
-- db/land_parcel/migrations/V002__parcel.sql
--
-- Schema land_parcel, phần 2, sở hữu: land-parcel-service.
-- Bản sao đọc từ VNPT iLIS: hình học thửa, Giấy chứng nhận, chủ sử dụng, văn bản
-- ngăn chặn. Sàn không ghi về iLIS; khi lệch dữ liệu thì tạm khoá giao dịch thửa
-- đất (shared.land_parcel.trade_status = 'locked'), không tự ghi đè.
-- Phụ thuộc: common, shared (khoá ngoại tới shared.land_parcel).
-- Quy ước chung (search_path, cột tham chiếu thay khoá ngoại): db/README.md.
-- =============================================================================

CREATE SCHEMA IF NOT EXISTS land_parcel;
SET search_path TO land_parcel, common, public;

-- -----------------------------------------------------------------------------
-- Bảng, chỉ mục, trigger
-- -----------------------------------------------------------------------------

-- 5.2 Hình học thửa đất. Tách bảng vì hình học nặng và được geo-tile đọc trên replica.
CREATE TABLE parcel_geometry (
  parcel_id           uuid PRIMARY KEY REFERENCES shared.land_parcel(id) ON DELETE CASCADE,
  geom                geometry(MultiPolygon, 4326) NOT NULL,
  geom_3405           geometry(MultiPolygon, 3405),
  centroid            geometry(Point, 4326),
  computed_area_m2    numeric(14,2),
  source_srid         integer,
  synced_at           timestamptz,
  created_at          timestamptz NOT NULL DEFAULT now(),
  updated_at          timestamptz NOT NULL DEFAULT now(),
  version             integer NOT NULL DEFAULT 1,
  CONSTRAINT chk_parcel_geom_valid CHECK (ST_IsValid(geom))
);
COMMENT ON COLUMN parcel_geometry.geom_3405 IS 'Bản chiếu VN-2000 dùng để tính diện tích và khoảng cách.';
CREATE INDEX idx_parcel_geom ON parcel_geometry USING GIST (geom);
CREATE INDEX idx_parcel_centroid ON parcel_geometry USING GIST (centroid);
CREATE TRIGGER trg_set_updated_at BEFORE UPDATE ON parcel_geometry
  FOR EACH ROW EXECUTE FUNCTION set_updated_at();

-- 5.3 Giấy chứng nhận quyền sử dụng đất
CREATE TABLE certificate (
  id                        uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  parcel_id                 uuid NOT NULL REFERENCES shared.land_parcel(id),
  certificate_no            text NOT NULL,
  issued_date               date,
  issued_by                 text,
  status                    certificate_status NOT NULL DEFAULT 'issued',
  issued_address_text       text,
  issued_admin_unit_code    text REFERENCES admin_unit(code),
  area_m2                   numeric(14,2),
  term_type                 land_use_term_type,
  term_end_date             date,
  replaced_by_id            uuid REFERENCES certificate(id),
  ilis_certificate_id       text,
  synced_at                 timestamptz,
  created_at                timestamptz NOT NULL DEFAULT now(),
  updated_at                timestamptz NOT NULL DEFAULT now(),
  version                   integer NOT NULL DEFAULT 1,
  CONSTRAINT uq_certificate_no_parcel UNIQUE (certificate_no, parcel_id)
);
COMMENT ON COLUMN certificate.issued_address_text IS 'Địa chỉ đúng như ghi trên Giấy chứng nhận, giữ nguyên văn, không chuẩn hoá.';
CREATE INDEX idx_certificate_parcel ON certificate (parcel_id, status);
CREATE INDEX idx_certificate_no ON certificate (certificate_no);
CREATE TRIGGER trg_set_updated_at BEFORE UPDATE ON certificate
  FOR EACH ROW EXECUTE FUNCTION set_updated_at();

-- 5.4 Chủ sử dụng thửa đất
CREATE TABLE parcel_owner (
  id                    uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  parcel_id             uuid NOT NULL REFERENCES shared.land_parcel(id),
  certificate_id        uuid REFERENCES certificate(id),
  owner_kind            party_kind NOT NULL DEFAULT 'citizen',
  full_name             text NOT NULL,
  national_id_enc       bytea,
  national_id_hash      bytea,
  national_id_masked    text,
  tax_code_enc          bytea,
  citizen_id            uuid,  -- tham chiếu identity.citizen(id), đồng bộ qua sự kiện, không khoá ngoại
  organization_id       uuid,  -- tham chiếu identity.organization(id), đồng bộ qua sự kiện, không khoá ngoại
  share_ratio           numeric(6,4),
  is_primary            boolean NOT NULL DEFAULT true,
  valid_from            date,
  valid_to              date,
  match_status          text NOT NULL DEFAULT 'matched',
  synced_at             timestamptz,
  created_at            timestamptz NOT NULL DEFAULT now(),
  updated_at            timestamptz NOT NULL DEFAULT now(),
  version               integer NOT NULL DEFAULT 1,
  CONSTRAINT chk_owner_match_status CHECK (match_status IN
    ('matched', 'name_mismatch', 'not_in_population_db')),
  CONSTRAINT chk_owner_share CHECK (share_ratio IS NULL OR (share_ratio > 0 AND share_ratio <= 1))
);
CREATE INDEX idx_owner_nid_current
  ON parcel_owner (national_id_hash) WHERE valid_to IS NULL;
CREATE INDEX idx_owner_citizen_current
  ON parcel_owner (citizen_id) WHERE valid_to IS NULL;
CREATE INDEX idx_owner_parcel ON parcel_owner (parcel_id, is_primary);
CREATE TRIGGER trg_set_updated_at BEFORE UPDATE ON parcel_owner
  FOR EACH ROW EXECUTE FUNCTION set_updated_at();

-- 5.5 Văn bản ngăn chặn và hạn chế quyền.
-- Căn cứ xác định điều kiện 3 và 4 theo Điều 55. Nguồn Toà án nhân dân chưa
-- liên thông nên phải nhập tay kèm bản scan văn bản giấy.
-- Hết hiệu lực KHÔNG tự gỡ chặn: cán bộ phải xác nhận (released_by).
CREATE TABLE parcel_restriction (
  id                      uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  parcel_id               uuid NOT NULL REFERENCES shared.land_parcel(id),
  document_no             text NOT NULL,
  restriction_type        restriction_type NOT NULL,
  issuing_authority       text NOT NULL,
  issued_date             date,
  effective_from          date NOT NULL,
  effective_to            date,
  effective_to_note       text,
  status                  restriction_status NOT NULL DEFAULT 'active',
  impact                  restriction_impact NOT NULL DEFAULT 'block_all',
  affected_area_m2        numeric(14,2),
  affects_condition       verification_condition_code[] NOT NULL DEFAULT '{}',
  source                  restriction_source NOT NULL,
  entered_by              uuid,  -- tham chiếu identity.officer(id), đồng bộ qua sự kiện, không khoá ngoại
  scanned_document_key    text,
  released_by             uuid,  -- tham chiếu identity.officer(id), đồng bộ qua sự kiện, không khoá ngoại
  released_at             timestamptz,
  release_note            text,
  last_checked_at         timestamptz,
  synced_at               timestamptz,
  created_at              timestamptz NOT NULL DEFAULT now(),
  updated_at              timestamptz NOT NULL DEFAULT now(),
  version                 integer NOT NULL DEFAULT 1,
  CONSTRAINT uq_restriction_doc_parcel UNIQUE (document_no, parcel_id),
  CONSTRAINT chk_restriction_effective CHECK (effective_to IS NULL OR effective_to >= effective_from),
  CONSTRAINT chk_restriction_manual_entry CHECK (
    source NOT IN ('court_manual', 'bank_manual', 'officer_manual')
    OR (entered_by IS NOT NULL AND scanned_document_key IS NOT NULL)),
  CONSTRAINT chk_restriction_released CHECK (
    status <> 'released' OR (released_by IS NOT NULL AND released_at IS NOT NULL)),
  CONSTRAINT chk_restriction_partial CHECK (
    impact <> 'partial_limit' OR affected_area_m2 IS NOT NULL)
);
CREATE INDEX idx_restriction_active
  ON parcel_restriction (parcel_id, status) WHERE status = 'active';
CREATE INDEX idx_restriction_expiring
  ON parcel_restriction (effective_to) WHERE status IN ('active', 'expiring');
CREATE INDEX idx_restriction_type_authority
  ON parcel_restriction (restriction_type, issuing_authority);
CREATE TRIGGER trg_set_updated_at BEFORE UPDATE ON parcel_restriction
  FOR EACH ROW EXECUTE FUNCTION set_updated_at();

-- -----------------------------------------------------------------------------
-- REPLICA IDENTITY FULL cho bảng nguồn CDC đẩy sang ClickHouse
-- -----------------------------------------------------------------------------

ALTER TABLE parcel_restriction   REPLICA IDENTITY FULL;

-- >>>>>>>>>>>>>>>>>>>> nguồn: db/transaction/migrations/V001__init.sql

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

-- >>>>>>>>>>>>>>>>>>>> nguồn: db/document/migrations/V001__init.sql

-- =============================================================================
-- Sàn giao dịch đất đai thành phố Cần Thơ — PostgreSQL 16 + PostGIS 3.4
-- db/document/migrations/V001__init.sql
--
-- Schema document, sở hữu: document-service.
-- Giấy tờ của hồ sơ, loại giấy tờ, biểu mẫu theo phiên bản, thời hạn lưu trữ.
-- Phụ thuộc: common.
-- Quy ước chung (search_path, cột tham chiếu thay khoá ngoại): db/README.md.
-- =============================================================================

CREATE SCHEMA IF NOT EXISTS document;
SET search_path TO document, common, public;

-- -----------------------------------------------------------------------------
-- Enum chỉ schema này dùng
-- -----------------------------------------------------------------------------

CREATE TYPE document_review_status AS ENUM ('pending', 'accepted', 'rejected', 'resubmit_required');

-- Thời hạn lưu trữ. Hệ thống không bao giờ tự tiêu huỷ: đến hạn thì chờ xác nhận.
CREATE TYPE retention_start_event AS ENUM (
  'case_completed', 'decision_issued', 'fiscal_year_end', 'record_created');
CREATE TYPE retention_expiry_action AS ENUM ('archive', 'review', 'destroy');
CREATE TYPE retention_due_status AS ENUM ('due', 'confirmed', 'destroyed', 'on_hold');

-- Biểu mẫu, mẫu thông báo và tin tức. Soạn và phát hành là hai hành vi khác nhau.
CREATE TYPE document_template_kind AS ENUM ('administrative_form', 'notification_template');

-- -----------------------------------------------------------------------------
-- Bảng, chỉ mục, trigger
-- -----------------------------------------------------------------------------

-- 3.9 Loại giấy tờ. Giấy tờ nhân thân không nằm ở đây vì lấy từ VNeID,
-- công dân không phải nộp. Văn bản uỷ quyền công chứng là giấy tờ duy nhất
-- sàn yêu cầu nộp ngoài hồ sơ nghiệp vụ.
CREATE TABLE document_type (
  code                        text PRIMARY KEY,
  name                        text NOT NULL,
  applies_to_case_types       case_type[] NOT NULL DEFAULT '{}',
  is_required                 boolean NOT NULL DEFAULT true,
  requires_digital_signature  boolean NOT NULL DEFAULT false,
  requires_notarization       boolean NOT NULL DEFAULT false,
  max_file_size_mb            integer NOT NULL DEFAULT 10,
  allowed_mime_types          text[] NOT NULL DEFAULT '{application/pdf,image/jpeg,image/png}',
  ocr_enabled                 boolean NOT NULL DEFAULT false,
  legal_basis                 text,
  sort_order                  integer NOT NULL DEFAULT 0,
  is_active                   boolean NOT NULL DEFAULT true,
  created_at                  timestamptz NOT NULL DEFAULT now(),
  updated_at                  timestamptz NOT NULL DEFAULT now(),
  version                     integer NOT NULL DEFAULT 1,
  CONSTRAINT chk_doc_type_size CHECK (max_file_size_mb BETWEEN 1 AND 100)
);
CREATE TRIGGER trg_set_updated_at BEFORE UPDATE ON document_type
  FOR EACH ROW EXECUTE FUNCTION set_updated_at();

-- 6.4 Giấy tờ kèm theo hồ sơ. version_no là phiên bản tài liệu nghiệp vụ (v1, v2),
-- khác với cột version dùng cho khoá lạc quan.
CREATE TABLE case_document (
  id                        uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  case_id                   uuid NOT NULL,  -- tham chiếu shared.transaction_case(id), đồng bộ qua sự kiện, không khoá ngoại
  document_type_code        text NOT NULL REFERENCES document_type(code),
  version_no                integer NOT NULL DEFAULT 1,
  supersedes_id             uuid REFERENCES case_document(id),
  file_name                 text NOT NULL,
  storage_key               text NOT NULL,
  mime_type                 text NOT NULL,
  size_bytes                bigint NOT NULL,
  sha256                    bytea NOT NULL,
  signature_status          document_signature_status NOT NULL DEFAULT 'not_applicable',
  signature_info            jsonb NOT NULL DEFAULT '{}'::jsonb,
  ocr_confidence            numeric(5,2),
  ocr_extracted             jsonb,
  review_status             document_review_status NOT NULL DEFAULT 'pending',
  review_note               text,
  reviewed_by               uuid,  -- tham chiếu identity.officer(id), đồng bộ qua sự kiện, không khoá ngoại
  reviewed_at               timestamptz,
  supplement_request_id     uuid,  -- tham chiếu transaction.supplement_request(id), đồng bộ qua sự kiện, không khoá ngoại
  uploaded_by_citizen_id    uuid,  -- tham chiếu identity.citizen(id), đồng bộ qua sự kiện, không khoá ngoại
  uploaded_by_officer_id    uuid,  -- tham chiếu identity.officer(id), đồng bộ qua sự kiện, không khoá ngoại
  uploaded_at               timestamptz NOT NULL DEFAULT now(),
  created_at                timestamptz NOT NULL DEFAULT now(),
  updated_at                timestamptz NOT NULL DEFAULT now(),
  version                   integer NOT NULL DEFAULT 1,
  CONSTRAINT uq_case_document_version UNIQUE (case_id, document_type_code, version_no),
  CONSTRAINT chk_doc_size CHECK (size_bytes > 0),
  CONSTRAINT chk_doc_ocr CHECK (ocr_confidence IS NULL OR (ocr_confidence >= 0 AND ocr_confidence <= 100))
);
COMMENT ON COLUMN case_document.storage_key IS 'Khoá đối tượng trên MinIO; không trả về client, client dùng presigned URL.';
CREATE INDEX idx_case_doc_latest ON case_document (case_id, document_type_code, version_no DESC);
CREATE TRIGGER trg_set_updated_at BEFORE UPDATE ON case_document
  FOR EACH ROW EXECUTE FUNCTION set_updated_at();

-- 10.14 Danh mục thời hạn lưu trữ theo nhóm tài liệu (chương 04 mục 3.22).
-- Căn cứ pháp lý không được để rỗng. Sửa danh mục chỉ áp cho mục phát sinh sau
-- effective_from; mục đang trong thời hạn giữ nguyên thời hạn đã tính.
CREATE TABLE retention_policy (
  code                text PRIMARY KEY,
  name                text NOT NULL,
  document_group      text NOT NULL,
  retention_months    integer,
  is_permanent        boolean NOT NULL DEFAULT false,
  start_event         retention_start_event NOT NULL DEFAULT 'case_completed',
  action_on_expiry    retention_expiry_action NOT NULL DEFAULT 'review',
  legal_basis         text NOT NULL,
  effective_from      date NOT NULL DEFAULT CURRENT_DATE,
  effective_to        date,
  updated_by          uuid,  -- tham chiếu identity.officer(id), đồng bộ qua sự kiện, không khoá ngoại
  created_at          timestamptz NOT NULL DEFAULT now(),
  updated_at          timestamptz NOT NULL DEFAULT now(),
  version             integer NOT NULL DEFAULT 1,
  CONSTRAINT chk_rp_legal_basis CHECK (btrim(legal_basis) <> ''),
  CONSTRAINT chk_rp_months CHECK (
    (is_permanent = true AND retention_months IS NULL)
    OR (is_permanent = false AND retention_months IS NOT NULL AND retention_months > 0)),
  -- Tài liệu lưu vĩnh viễn không bao giờ chuyển sang hành động tiêu huỷ.
  CONSTRAINT chk_rp_permanent_action CHECK (
    is_permanent = false OR action_on_expiry = 'archive'),
  CONSTRAINT chk_rp_validity CHECK (effective_to IS NULL OR effective_to > effective_from)
);
CREATE TRIGGER trg_set_updated_at BEFORE UPDATE ON retention_policy
  FOR EACH ROW EXECUTE FUNCTION set_updated_at();

-- 10.15 Danh sách tài liệu đã đến hạn lưu trữ. Hệ thống không bao giờ tự tiêu
-- huỷ: đến hạn thì đưa vào bảng này và chờ xác nhận của lãnh đạo đơn vị
-- (retention.destroy.confirm). Không có tác vụ định kỳ nào xoá dữ liệu nghiệp vụ.
-- Tiêu huỷ không áp cho audit_log và case_state_history (AC-072).
CREATE TABLE retention_due_item (
  id                      uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  policy_code             text NOT NULL REFERENCES retention_policy(code),
  target_type             text NOT NULL,
  target_id               uuid NOT NULL,
  target_label            text NOT NULL,
  admin_unit_code         text,  -- tham chiếu land_parcel.admin_unit(code), đồng bộ qua sự kiện, không khoá ngoại
  registry_branch_id      uuid,  -- tham chiếu identity.registry_branch(id), đồng bộ qua sự kiện, không khoá ngoại
  retention_started_at    date NOT NULL,
  retention_expired_at    date NOT NULL,
  status                  retention_due_status NOT NULL DEFAULT 'due',
  legal_hold              boolean NOT NULL DEFAULT false,
  legal_hold_reason       text,
  legal_hold_set_by       uuid,  -- tham chiếu identity.officer(id), đồng bộ qua sự kiện, không khoá ngoại
  legal_hold_set_at       timestamptz,
  legal_hold_released_by  uuid,  -- tham chiếu identity.officer(id), đồng bộ qua sự kiện, không khoá ngoại
  legal_hold_released_at  timestamptz,
  confirmed_by_officer_id uuid,  -- tham chiếu identity.officer(id), đồng bộ qua sự kiện, không khoá ngoại
  confirmed_at            timestamptz,
  decision_document_no    text,
  destruction_reason      text,
  destroyed_at            timestamptz,
  anchor_id               uuid,
  created_at              timestamptz NOT NULL DEFAULT now(),
  updated_at              timestamptz NOT NULL DEFAULT now(),
  version                 integer NOT NULL DEFAULT 1,
  CONSTRAINT chk_rdi_target_type CHECK (target_type IN
    ('case_document', 'listing_media', 'complaint_document', 'export_file',
     'integration_payload', 'notification')),
  CONSTRAINT chk_rdi_expiry CHECK (retention_expired_at >= retention_started_at),
  -- Xác nhận tiêu huỷ bắt buộc có số văn bản quyết định và lý do (QT-RT2).
  CONSTRAINT chk_rdi_confirm CHECK (
    status NOT IN ('confirmed', 'destroyed')
    OR (confirmed_by_officer_id IS NOT NULL AND confirmed_at IS NOT NULL
        AND decision_document_no IS NOT NULL AND btrim(decision_document_no) <> ''
        AND destruction_reason IS NOT NULL AND btrim(destruction_reason) <> '')),
  CONSTRAINT chk_rdi_destroyed CHECK (status <> 'destroyed' OR destroyed_at IS NOT NULL),
  -- Cờ giữ lại vì lý do pháp lý có mức ưu tiên cao hơn mọi chính sách thời hạn.
  CONSTRAINT chk_rdi_legal_hold CHECK (
    legal_hold = false
    OR (status = 'on_hold' AND legal_hold_reason IS NOT NULL
        AND btrim(legal_hold_reason) <> '' AND legal_hold_set_by IS NOT NULL))
);
COMMENT ON COLUMN retention_due_item.anchor_id IS
  'Lo ghi moc cua quyet dinh tieu huy (QT-RT4), tren lop primary cua pha hien tai. Khong dat khoa ngoai de khong chan ghi khi anchor chua xong. Day du cac lop xem anchor_record_link.';
CREATE UNIQUE INDEX uq_rdi_target ON retention_due_item (target_type, target_id, policy_code);
CREATE INDEX idx_rdi_pending ON retention_due_item (retention_expired_at, admin_unit_code)
  WHERE status = 'due';
CREATE TRIGGER trg_set_updated_at BEFORE UPDATE ON retention_due_item
  FOR EACH ROW EXECUTE FUNCTION set_updated_at();

-- 10.16 Biểu mẫu và mẫu thông báo (chương 04 mục 3.19). Bản ghi này là đầu mục;
-- nội dung nằm ở document_template_version. Danh sách biến thay thế được phép là
-- cố định trong mã nguồn, không lưu ở đây (chương 09 mục 9.11).
CREATE TABLE document_template (
  code                  text PRIMARY KEY,
  name                  text NOT NULL,
  kind                  document_template_kind NOT NULL,
  description           text,
  status                publishable_content_status NOT NULL DEFAULT 'draft',
  published_version_no  integer,
  published_at          timestamptz,
  created_at            timestamptz NOT NULL DEFAULT now(),
  updated_at            timestamptz NOT NULL DEFAULT now(),
  version               integer NOT NULL DEFAULT 1,
  CONSTRAINT chk_dt_published CHECK (
    status <> 'published' OR (published_version_no IS NOT NULL AND published_at IS NOT NULL))
);
CREATE TRIGGER trg_set_updated_at BEFORE UPDATE ON document_template
  FOR EACH ROW EXECUTE FUNCTION set_updated_at();

-- 10.17 Phiên bản biểu mẫu. Người soạn không tự phát hành được: hai cột người
-- soạn và người phát hành tách rời, và ràng buộc chk_dtv_no_self_publish chặn
-- hai cột bằng nhau kể cả khi tài khoản có cả hai quyền (AC-006, QT-TP2).
-- Phiên bản đã phát hành không sửa trực tiếp: tạo bản nháp phiên bản mới (AC-007).
CREATE TABLE document_template_version (
  id                      uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  template_code           text NOT NULL REFERENCES document_template(code),
  version_no              integer NOT NULL,
  body                    text NOT NULL,
  placeholders            text[] NOT NULL DEFAULT '{}',
  sample_data             jsonb NOT NULL DEFAULT '{}'::jsonb,
  status                  publishable_content_status NOT NULL DEFAULT 'draft',
  change_note             text,
  drafted_by_officer_id   uuid NOT NULL,  -- tham chiếu identity.officer(id), đồng bộ qua sự kiện, không khoá ngoại
  drafted_at              timestamptz NOT NULL DEFAULT now(),
  published_by_officer_id uuid,  -- tham chiếu identity.officer(id), đồng bộ qua sự kiện, không khoá ngoại
  published_at            timestamptz,
  effective_from          timestamptz,
  withdrawn_by_officer_id uuid,  -- tham chiếu identity.officer(id), đồng bộ qua sự kiện, không khoá ngoại
  withdrawn_at            timestamptz,
  withdraw_reason         text,
  created_at              timestamptz NOT NULL DEFAULT now(),
  updated_at              timestamptz NOT NULL DEFAULT now(),
  version                 integer NOT NULL DEFAULT 1,
  CONSTRAINT uq_dtv_version UNIQUE (template_code, version_no),
  CONSTRAINT chk_dtv_no_self_publish CHECK (
    published_by_officer_id IS NULL
    OR published_by_officer_id <> drafted_by_officer_id),
  CONSTRAINT chk_dtv_published CHECK (
    status <> 'published'
    OR (published_by_officer_id IS NOT NULL AND published_at IS NOT NULL)),
  CONSTRAINT chk_dtv_withdrawn CHECK (
    status <> 'withdrawn'
    OR (withdrawn_by_officer_id IS NOT NULL AND withdrawn_at IS NOT NULL
        AND withdraw_reason IS NOT NULL AND btrim(withdraw_reason) <> ''))
);
-- Mỗi biểu mẫu có tối đa một bản nháp đang mở (QT-TP6).
CREATE UNIQUE INDEX uq_dtv_open_draft
  ON document_template_version (template_code) WHERE status = 'draft';
CREATE TRIGGER trg_set_updated_at BEFORE UPDATE ON document_template_version
  FOR EACH ROW EXECUTE FUNCTION set_updated_at();

-- Hộp thư ra (transactional outbox) của document-service. Service ghi vào đây trong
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
-- Dữ liệu khởi tạo bắt buộc (chỉ gồm giá trị đã chốt trong tài liệu nghiệp vụ)
-- -----------------------------------------------------------------------------

-- 12.7 Loại giấy tờ. Giấy tờ nhân thân không có trong danh mục này vì lấy từ VNeID.
INSERT INTO document_type (code, name, applies_to_case_types, is_required,
                           requires_digital_signature, requires_notarization, ocr_enabled, sort_order) VALUES
  ('certificate_scan', 'Giấy chứng nhận quyền sử dụng đất (bản scan)',
   '{}', true, false, false, true, 1),
  ('change_registration_form', 'Đơn đề nghị đăng ký biến động',
   '{}', true, true, false, false, 2),
  ('cadastral_extract', 'Trích lục bản đồ địa chính',
   '{}', true, true, false, false, 3),
  ('marital_status_cert', 'Giấy xác nhận tình trạng hôn nhân',
   '{transfer,gift}', true, true, false, true, 4),
  ('delegation_deed', 'Văn bản uỷ quyền đã công chứng',
   '{}', false, true, true, false, 5),
  ('notarized_contract', 'Hợp đồng đã công chứng',
   '{transfer,gift,mortgage,lease}', false, true, true, false, 6),
  ('mortgage_release', 'Văn bản giải chấp',
   '{transfer,gift}', false, true, false, false, 7),
  ('inheritance_document', 'Văn bản phân chia di sản thừa kế',
   '{inheritance}', true, true, true, false, 8),
  ('death_certificate', 'Giấy chứng tử của người để lại di sản',
   '{inheritance}', true, false, false, false, 9),
  ('partial_area_sketch', 'Bản vẽ hoặc trích đo phần diện tích thế chấp, cho thuê',
   '{mortgage,lease}', false, false, false, false, 10);

-- >>>>>>>>>>>>>>>>>>>> nguồn: db/blockchain/migrations/V001__init.sql

-- =============================================================================
-- Sàn giao dịch đất đai thành phố Cần Thơ — PostgreSQL 16 + PostGIS 3.4
-- db/blockchain/migrations/V001__init.sql
--
-- Schema blockchain, sở hữu: blockchain-service.
-- Lớp 1 của sổ cái (chuỗi băm nội bộ), lô ghi mốc, liên kết bản ghi với lô,
-- nhật ký kiểm toán bất biến. Không có cờ nào tắt được việc ghi mốc.
-- Phụ thuộc: common.
-- Quy ước chung (search_path, cột tham chiếu thay khoá ngoại): db/README.md.
-- =============================================================================

CREATE SCHEMA IF NOT EXISTS blockchain;
SET search_path TO blockchain, common, public;

-- -----------------------------------------------------------------------------
-- Enum chỉ schema này dùng
-- -----------------------------------------------------------------------------

CREATE TYPE audit_action_category AS ENUM (
  'auth', 'case_decision', 'data_edit', 'export',
  'config_change', 'permission_change', 'integration', 'data_access');
CREATE TYPE audit_result AS ENUM ('success', 'failure', 'needs_review');

CREATE TYPE anchor_mode AS ENUM ('batch', 'immediate');
CREATE TYPE anchor_status AS ENUM ('pending', 'submitted', 'confirmed', 'failed');

-- Sổ cái ghi mốc có ba lớp theo một lộ trình, không phải hai lớp (QĐ-7, xem
-- docs/09-bao-mat.md mục 9.6):
--   local_hash_chain  lớp 1, chuỗi băm nội bộ trong PostgreSQL (transaction_hash_chain),
--                     primary ở Phase 1 và Phase 2a, backup từ Phase 2b;
--   besu              lớp 2, mạng Hyperledger Besu riêng cấp tỉnh, 4 validator, IBFT 2.0,
--                     secondary ở Phase 2a, primary từ Phase 2b, archive từ Phase 3+;
--   ndachain          lớp 3, blockchain quốc gia, primary từ Phase 3+.
-- Mặc định là local_hash_chain vì đó là lớp primary của pha hiện tại.
CREATE TYPE anchor_network AS ENUM ('local_hash_chain', 'besu', 'ndachain');

-- Vai trò của một lớp trong một lô ghi mốc. Giai đoạn 2a ghi kép (dual-write):
-- cùng một anchor_group_id có một bản ghi primary và một bản ghi secondary.
CREATE TYPE anchor_role AS ENUM ('primary', 'secondary', 'archive');

-- Kết quả đối chiếu giữa lớp secondary và lớp primary của cùng một lô ghi mốc.
-- not_applicable dùng cho bản ghi primary và archive: không có gì để đối chiếu.
CREATE TYPE anchor_cross_check_status AS ENUM (
  'not_applicable', 'pending', 'matched', 'mismatched');

-- Loại bản ghi được ghi lên sổ cái. Danh sách đóng, đúng bằng danh sách hành vi
-- bắt buộc ghi mốc ở docs/09-bao-mat.md mục 9.6. Không có cấu hình nào tắt được
-- việc ghi mốc các loại này.
CREATE TYPE ledger_record_type AS ENUM (
  'case_approval', 'case_rejection', 'case_step_change', 'legal_data_change',
  'restriction_add', 'restriction_remove', 'sync_error_resolution',
  'retention_destruction', 'periodic_report_finalize');

-- -----------------------------------------------------------------------------
-- Bảng, chỉ mục, trigger
-- -----------------------------------------------------------------------------

-- 10.1a Chuỗi băm nội bộ — lớp 1 của sổ cái (QĐ-7, docs/09-bao-mat.md mục 9.6).
-- Đây là sổ cái primary của Phase 1 và Phase 2a, rồi thành backup từ Phase 2b.
-- Mỗi bản ghi chứa băm của bản ghi trước, nên sửa một bản ghi giữa chuỗi làm vỡ
-- toàn bộ phần chuỗi sau nó. Bảng bất biến: chỉ INSERT.
--
-- Bảo đảm chống sửa gồm bốn thứ, dùng đồng thời:
--   1. trigger trg_thc_immutable chặn UPDATE và DELETE;
--   2. trigger trg_thc_chain_link tự tính prev_chain_hash và chain_hash, ứng dụng
--      không đặt được hai giá trị này;
--   3. UNIQUE (prev_chain_hash) chặn chuỗi phân nhánh (hai bản ghi cùng nhận một
--      bản ghi trước);
--   4. WAL của PostgreSQL và tác vụ cron kiểm toàn vẹn định kỳ chạy lại toàn chuỗi.
-- Kết quả kiểm toàn vẹn của cron KHÔNG ghi lại vào bảng này (bảng bất biến), mà ghi
-- vào nhật ký giám sát.
CREATE TABLE transaction_hash_chain (
  id                       uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  seq                      bigint GENERATED ALWAYS AS IDENTITY,
  record_type              ledger_record_type NOT NULL,
  record_id                uuid NOT NULL,
  source_table             text NOT NULL,
  record_hash              bytea NOT NULL,
  prev_chain_hash          bytea NOT NULL,
  chain_hash               bytea NOT NULL,
  canonicalization_version smallint NOT NULL DEFAULT 1,
  decided_by_ref           text,
  occurred_at              timestamptz NOT NULL,
  pki_signature            bytea,
  pki_signature_info       jsonb,
  tsa_token                bytea,
  tsa_authority            text,
  tsa_timestamp            timestamptz,
  created_at               timestamptz NOT NULL DEFAULT now(),
  CONSTRAINT uq_thc_seq         UNIQUE (seq),
  CONSTRAINT uq_thc_chain_hash  UNIQUE (chain_hash),
  CONSTRAINT uq_thc_prev_hash   UNIQUE (prev_chain_hash),
  CONSTRAINT chk_thc_record_hash CHECK (octet_length(record_hash) = 32),
  CONSTRAINT chk_thc_prev_hash   CHECK (octet_length(prev_chain_hash) = 32),
  CONSTRAINT chk_thc_chain_hash  CHECK (octet_length(chain_hash) = 32),
  -- RFC 3161: có dấu thời gian thì phải biết tổ chức cấp và thời điểm trên dấu.
  CONSTRAINT chk_thc_tsa CHECK (
    tsa_token IS NULL
    OR (tsa_authority IS NOT NULL AND tsa_timestamp IS NOT NULL))
);
COMMENT ON TABLE transaction_hash_chain IS
  'Lớp 1 của sổ cái: chuỗi băm nội bộ trong PostgreSQL. Bất biến, chỉ INSERT.';
COMMENT ON COLUMN transaction_hash_chain.record_hash IS
  'sha256 của bản tuần tự hoá chuẩn của bản ghi nguồn. Là lá của cây Merkle khi gom lô.';
COMMENT ON COLUMN transaction_hash_chain.prev_chain_hash IS
  'chain_hash của bản ghi liền trước. Bản ghi đầu chuỗi dùng 32 byte 0x00.';
COMMENT ON COLUMN transaction_hash_chain.chain_hash IS
  'sha256(prev_chain_hash || record_hash || int8send(seq)). Trigger tính, ứng dụng không đặt.';
COMMENT ON COLUMN transaction_hash_chain.decided_by_ref IS
  'Mã người quyết định dạng không nhận dạng được từ bên ngoài: băm của officer.id kèm muối hệ thống.';

CREATE INDEX idx_thc_record    ON transaction_hash_chain (record_type, record_id);
CREATE INDEX idx_thc_occurred  ON transaction_hash_chain (occurred_at DESC);
CREATE INDEX idx_thc_seq_desc  ON transaction_hash_chain (seq DESC);

-- Tự nối chuỗi. Khoá khuyến nghị theo giao dịch để hai lần ghi đồng thời không cùng
-- nhận một bản ghi trước; UNIQUE (prev_chain_hash) là lớp chặn cuối cùng.
CREATE OR REPLACE FUNCTION enforce_hash_chain_link() RETURNS trigger
LANGUAGE plpgsql
SET search_path = blockchain, common, public
AS $$
DECLARE
  last_chain_hash bytea;
BEGIN
  PERFORM pg_advisory_xact_lock(761001);
  SELECT chain_hash INTO last_chain_hash
    FROM transaction_hash_chain
    ORDER BY seq DESC
    LIMIT 1;
  NEW.prev_chain_hash := COALESCE(last_chain_hash,
    '\x0000000000000000000000000000000000000000000000000000000000000000'::bytea);
  NEW.chain_hash := sha256(NEW.prev_chain_hash || NEW.record_hash || int8send(NEW.seq));
  RETURN NEW;
END;
$$;

CREATE TRIGGER trg_thc_chain_link
  BEFORE INSERT ON transaction_hash_chain
  FOR EACH ROW EXECUTE FUNCTION enforce_hash_chain_link();

CREATE TRIGGER trg_thc_immutable
  BEFORE UPDATE OR DELETE ON transaction_hash_chain
  FOR EACH ROW EXECUTE FUNCTION forbid_update_delete();

-- 10.2 Ghi mốc lên sổ cái. Một bản ghi là một lô ghi mốc TRÊN MỘT LỚP.
-- Cùng một lô logic ghi lên nhiều lớp thì có nhiều bản ghi cùng anchor_group_id,
-- khác network, khác anchor_role. Đó là cách biểu diễn dual-write của Phase 2a:
-- local_hash_chain là primary, besu là secondary, đối chiếu bằng cross_check_status.
-- Cutover ở Phase 2b chỉ là đổi anchor_role và khoá cấu hình ledger_primary_network,
-- không phải sửa lược đồ.
-- Hành động nghiệp vụ không chờ anchor thành công.
CREATE TABLE blockchain_anchor (
  id                 uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  anchor_group_id    uuid NOT NULL DEFAULT gen_random_uuid(),
  anchor_mode        anchor_mode NOT NULL,
  network            anchor_network NOT NULL DEFAULT 'local_hash_chain',
  anchor_role        anchor_role NOT NULL DEFAULT 'primary',
  merkle_root        bytea NOT NULL,
  event_count        integer NOT NULL,
  window_from        timestamptz,
  window_to          timestamptz,
  chain_id           text,
  tx_hash            text,
  block_number       bigint,
  status             anchor_status NOT NULL DEFAULT 'pending',
  cross_check_status anchor_cross_check_status NOT NULL DEFAULT 'not_applicable',
  cross_checked_at   timestamptz,
  cross_check_note   text,
  submitted_at       timestamptz,
  confirmed_at       timestamptz,
  retry_count        smallint NOT NULL DEFAULT 0,
  last_error         text,
  created_at         timestamptz NOT NULL DEFAULT now(),
  updated_at         timestamptz NOT NULL DEFAULT now(),
  version            integer NOT NULL DEFAULT 1,
  CONSTRAINT chk_anchor_event_count CHECK (event_count > 0),
  -- Chuỗi băm nội bộ không có số khối và không có chain ID: hai cột đó chỉ thuộc
  -- hai lớp EVM (besu, ndachain).
  CONSTRAINT chk_anchor_local_no_block CHECK (
    network <> 'local_hash_chain' OR (block_number IS NULL AND chain_id IS NULL)),
  -- Chỉ bản ghi secondary mới có gì để đối chiếu với lớp primary.
  CONSTRAINT chk_anchor_cross_check CHECK (
    anchor_role = 'secondary' OR cross_check_status = 'not_applicable'),
  CONSTRAINT chk_anchor_cross_checked_at CHECK (
    cross_check_status IN ('not_applicable', 'pending') OR cross_checked_at IS NOT NULL)
);
COMMENT ON TABLE blockchain_anchor IS
  'Một lô ghi mốc trên một lớp sổ cái. Ba lớp: local_hash_chain, besu, ndachain.';
COMMENT ON COLUMN blockchain_anchor.anchor_group_id IS
  'Mã lô logic. Các bản ghi của cùng một lô trên các lớp khác nhau dùng chung giá trị này.';
COMMENT ON COLUMN blockchain_anchor.anchor_role IS
  'Vai trò của lớp trong lô: primary là sổ cái đối chiếu của pha hiện tại.';
COMMENT ON COLUMN blockchain_anchor.chain_id IS
  'Chain ID của mạng EVM. Phase 3+ migrate Besu sang NDAChain chỉ đổi RPC endpoint và chain ID.';

-- Mã giao dịch chỉ duy nhất trong phạm vi một lớp, nên khoá duy nhất gồm cả network.
CREATE UNIQUE INDEX uq_anchor_tx_hash ON blockchain_anchor (network, tx_hash)
  WHERE tx_hash IS NOT NULL;
-- Một lô logic có nhiều nhất một bản ghi trên mỗi lớp.
CREATE UNIQUE INDEX uq_anchor_group_network ON blockchain_anchor (anchor_group_id, network);
-- Một lô logic có đúng một lớp primary. Đây là ràng buộc giữ cho "mã xác minh của
-- công dân" luôn giải được về một lớp duy nhất ở pha hiện tại.
CREATE UNIQUE INDEX uq_anchor_group_primary ON blockchain_anchor (anchor_group_id)
  WHERE anchor_role = 'primary';
CREATE INDEX idx_anchor_pending ON blockchain_anchor (status, created_at)
  WHERE status <> 'confirmed';
CREATE INDEX idx_anchor_cross_check ON blockchain_anchor (cross_check_status, created_at)
  WHERE cross_check_status IN ('pending', 'mismatched');
CREATE TRIGGER trg_set_updated_at BEFORE UPDATE ON blockchain_anchor
  FOR EACH ROW EXECUTE FUNCTION set_updated_at();

-- 10.2a Liên kết bản ghi nguồn với lô ghi mốc.
-- Cần một bảng riêng vì audit_log là bảng bất biến: trigger trg_audit_log_immutable
-- chặn UPDATE, nên hai cột audit_log.anchor_id và audit_log.merkle_proof chỉ đặt được
-- tại thời điểm INSERT. Ghi mốc là tác vụ bất đồng bộ sau commit, và dual-write cần
-- một bản ghi trỏ tới NHIỀU lô (một lô cho mỗi lớp), nên một cột vô hướng không đủ.
-- Bảng này là nguồn chuẩn để trả lời: bản ghi X đã ghi mốc ở lô nào, trên lớp nào.
-- Bảng bất biến: chỉ INSERT.
CREATE TABLE anchor_record_link (
  id             uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  anchor_id      uuid NOT NULL REFERENCES blockchain_anchor(id),
  record_type    ledger_record_type NOT NULL,
  record_id      uuid NOT NULL,
  record_hash    bytea NOT NULL,
  hash_chain_seq bigint REFERENCES transaction_hash_chain(seq),
  leaf_index     integer,
  merkle_proof   jsonb,
  created_at     timestamptz NOT NULL DEFAULT now(),
  CONSTRAINT uq_arl_anchor_record UNIQUE (anchor_id, record_type, record_id),
  CONSTRAINT chk_arl_record_hash CHECK (octet_length(record_hash) = 32),
  CONSTRAINT chk_arl_leaf_index CHECK (leaf_index IS NULL OR leaf_index >= 0)
);
COMMENT ON TABLE anchor_record_link IS
  'Bản ghi nguồn thuộc lô ghi mốc nào, trên lớp nào. Một bản ghi có một dòng cho mỗi lớp.';
COMMENT ON COLUMN anchor_record_link.hash_chain_seq IS
  'Vị trí trong chuỗi băm nội bộ, để đối chiếu được ba lớp với nhau.';

CREATE INDEX idx_arl_record ON anchor_record_link (record_type, record_id);
CREATE INDEX idx_arl_anchor ON anchor_record_link (anchor_id);

CREATE TRIGGER trg_arl_immutable
  BEFORE UPDATE OR DELETE ON anchor_record_link
  FOR EACH ROW EXECUTE FUNCTION forbid_update_delete();

-- 10.1 Nhật ký kiểm toán. Bất biến, phân vùng theo tháng.
-- Một audit_log cho toàn hệ thống, chỉ blockchain-service ghi (quyết định 10/12/2026,
-- docs/13 mục 13.2). Service khác ghi bản ghi kiểm toán vào outbox_event của mình
-- trong cùng giao dịch với hành động nghiệp vụ, phát sự kiện audit.entry_recorded;
-- blockchain-service tiêu thụ, ghi dòng ở đây và, nếu sự kiện mang ledger_record
-- (loại bắt buộc ghi mốc), nối transaction_hash_chain trong cùng một giao dịch. Không cấp quyền ghi chéo schema. source_event_id khử trùng
-- khi nhận lại cùng sự kiện (QT-E1); rỗng với bản ghi blockchain-service tự ghi.
-- actor_officer_id và anchor_id không đặt khoá ngoài để bảng vẫn ghi được khi
-- tài khoản không tồn tại (đăng nhập thất bại) hoặc khi anchor chưa xong.
--
-- Lưu ý khi lập trình: bảng này bất biến, nên anchor_id và merkle_proof chỉ đặt
-- được tại thời điểm INSERT, tức chỉ dùng được với anchor_mode = 'immediate', khi
-- bản ghi blockchain_anchor đã tạo trước ở trạng thái pending. Với anchor_mode =
-- 'batch' hai cột này để rỗng và liên kết nằm ở anchor_record_link (mục 10.2a).
-- anchor_record_link là nguồn chuẩn cho câu hỏi "bản ghi này đã ghi mốc ở đâu",
-- vì chỉ nó biểu diễn được một bản ghi ghi lên nhiều lớp (dual-write Phase 2a).
CREATE TABLE audit_log (
  id                uuid NOT NULL DEFAULT gen_random_uuid(),
  occurred_at       timestamptz NOT NULL DEFAULT now(),
  category          audit_action_category NOT NULL,
  action_code       text NOT NULL,
  action_label      text NOT NULL,
  actor_kind        text NOT NULL,
  actor_officer_id  uuid,
  actor_citizen_id  uuid,
  actor_label       text NOT NULL,
  actor_role_code   text,
  target_type       text,
  target_id         uuid,
  target_label      text,
  result            audit_result NOT NULL DEFAULT 'success',
  admin_unit_code   text,
  client_ip         inet,
  user_agent        text,
  session_id        text,
  request_id        text,
  source_service    text NOT NULL DEFAULT 'blockchain-service',
  source_event_id   uuid,
  details           jsonb NOT NULL DEFAULT '{}'::jsonb,
  is_sensitive      boolean NOT NULL DEFAULT false,
  anchor_mode       anchor_mode NOT NULL DEFAULT 'batch',
  anchor_id         uuid,
  merkle_proof      jsonb,
  record_hash       bytea NOT NULL,
  PRIMARY KEY (id, occurred_at),
  CONSTRAINT chk_audit_actor_kind CHECK (actor_kind IN ('officer', 'citizen', 'system', 'unknown'))
) PARTITION BY RANGE (occurred_at);
COMMENT ON TABLE audit_log IS 'Nhật ký kiểm toán bất biến. Không có cấu hình tắt.';
COMMENT ON COLUMN audit_log.details IS 'Chi tiết sự kiện; dữ liệu cá nhân trong đây lưu dạng che một phần.';

CREATE TABLE audit_log_2026m12 PARTITION OF audit_log
  FOR VALUES FROM ('2026-12-01 00:00:00+07') TO ('2027-01-01 00:00:00+07');
CREATE TABLE audit_log_2027m01 PARTITION OF audit_log
  FOR VALUES FROM ('2027-01-01 00:00:00+07') TO ('2027-02-01 00:00:00+07');
CREATE TABLE audit_log_2027m02 PARTITION OF audit_log
  FOR VALUES FROM ('2027-02-01 00:00:00+07') TO ('2027-03-01 00:00:00+07');

CREATE INDEX idx_audit_occurred ON audit_log (occurred_at DESC);
CREATE INDEX idx_audit_officer ON audit_log (actor_officer_id, occurred_at DESC);
CREATE INDEX idx_audit_action ON audit_log (category, action_code, occurred_at DESC);
CREATE INDEX idx_audit_target ON audit_log (target_type, target_id, occurred_at DESC);
-- Hàng chờ ghi mốc của riêng nhánh immediate. Hàng chờ của nhánh batch lấy từ
-- transaction_hash_chain đối chiếu với anchor_record_link, không lấy từ chỉ mục này.
CREATE INDEX idx_audit_unanchored ON audit_log (occurred_at) WHERE anchor_id IS NULL;
CREATE INDEX idx_audit_details ON audit_log USING GIN (details);
-- Một sự kiện audit.entry_recorded sinh đúng một dòng, dù Kafka giao lại bao nhiêu lần.
-- occurred_at lấy từ vỏ sự kiện nên lần giao lại có cùng giá trị.
CREATE UNIQUE INDEX uq_audit_source_event ON audit_log (source_event_id, occurred_at);
CREATE TRIGGER trg_audit_log_immutable
  BEFORE UPDATE OR DELETE ON audit_log
  FOR EACH ROW EXECUTE FUNCTION forbid_update_delete();

-- Hộp thư ra (transactional outbox) của blockchain-service. Service ghi vào đây trong
-- cùng giao dịch cơ sở dữ liệu với hành động nghiệp vụ; một job của chính service đọc
-- và phát lên Kafka (audit.anchor_confirmed, audit.anchor_failed, security.alert_raised).
-- Bản ghi kiểm toán của chính blockchain-service ghi thẳng vào audit_log, không qua
-- đây. Cột khớp vỏ chung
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

-- >>>>>>>>>>>>>>>>>>>> nguồn: db/notification/migrations/V001__init.sql

-- =============================================================================
-- Sàn giao dịch đất đai thành phố Cần Thơ — PostgreSQL 16 + PostGIS 3.4
-- db/notification/migrations/V001__init.sql
--
-- Schema notification, sở hữu: notification-service.
-- Thông báo, tin tức và thông báo chính thức, nhật ký phát hành nội dung.
-- Phụ thuộc: common.
-- Quy ước chung (search_path, cột tham chiếu thay khoá ngoại): db/README.md.
-- =============================================================================

CREATE SCHEMA IF NOT EXISTS notification;
SET search_path TO notification, common, public;

-- -----------------------------------------------------------------------------
-- Enum chỉ schema này dùng
-- -----------------------------------------------------------------------------

CREATE TYPE notification_status AS ENUM ('queued', 'sent', 'delivered', 'failed', 'read');
CREATE TYPE news_category AS ENUM ('policy', 'guide', 'announcement', 'price_notice');
CREATE TYPE content_kind AS ENUM ('news_article', 'document_template');
CREATE TYPE content_publication_action AS ENUM (
  'draft_created', 'draft_updated', 'published', 'withdrawn');

-- -----------------------------------------------------------------------------
-- Bảng, chỉ mục, trigger
-- -----------------------------------------------------------------------------

-- 10.8 Thông báo. Chủ đề supplement luôn được gửi vì có thời hạn phản hồi 15 ngày.
CREATE TABLE notification (
  id                      uuid NOT NULL DEFAULT gen_random_uuid(),
  recipient_kind          text NOT NULL,
  recipient_citizen_id    uuid,  -- tham chiếu identity.citizen(id), đồng bộ qua sự kiện, không khoá ngoại
  recipient_officer_id    uuid,  -- tham chiếu identity.officer(id), đồng bộ qua sự kiện, không khoá ngoại
  template_code           text NOT NULL,
  channel                 notification_channel NOT NULL,
  topic                   text NOT NULL,
  title                   text NOT NULL,
  body                    text NOT NULL,
  case_id                 uuid,  -- tham chiếu shared.transaction_case(id), đồng bộ qua sự kiện, không khoá ngoại
  deep_link               text,
  status                  notification_status NOT NULL DEFAULT 'queued',
  dedup_key               text NOT NULL,
  sent_at                 timestamptz,
  delivered_at            timestamptz,
  read_at                 timestamptz,
  failure_message         text,
  retry_count             smallint NOT NULL DEFAULT 0,
  deleted_at              timestamptz,
  created_at              timestamptz NOT NULL DEFAULT now(),
  updated_at              timestamptz NOT NULL DEFAULT now(),
  version                 integer NOT NULL DEFAULT 1,
  PRIMARY KEY (id, created_at),
  CONSTRAINT chk_notif_recipient_kind CHECK (recipient_kind IN ('citizen', 'officer')),
  CONSTRAINT chk_notif_recipient CHECK (
    (recipient_citizen_id IS NOT NULL) <> (recipient_officer_id IS NOT NULL)),
  CONSTRAINT chk_notif_topic CHECK (topic IN
    ('case_state', 'supplement', 'financial', 'area_news'))
) PARTITION BY RANGE (created_at);

CREATE TABLE notification_2026m12 PARTITION OF notification
  FOR VALUES FROM ('2026-12-01 00:00:00+07') TO ('2027-01-01 00:00:00+07');
CREATE TABLE notification_2027m01 PARTITION OF notification
  FOR VALUES FROM ('2027-01-01 00:00:00+07') TO ('2027-02-01 00:00:00+07');

CREATE UNIQUE INDEX uq_notification_dedup ON notification (dedup_key, created_at);
CREATE INDEX idx_notification_citizen ON notification (recipient_citizen_id, created_at DESC)
  WHERE deleted_at IS NULL;
CREATE TRIGGER trg_set_updated_at BEFORE UPDATE ON notification
  FOR EACH ROW EXECUTE FUNCTION set_updated_at();

-- 10.18 Tin tức và thông báo chính thức (chương 04 mục 3.24). Vùng công khai của
-- bảng này không chứa mã hồ sơ, tên công dân hay số định danh: tin tức là nội
-- dung chính sách và hướng dẫn. Thông báo về một hồ sơ đi qua notification.
CREATE TABLE news_article (
  id                    uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  slug                  text NOT NULL UNIQUE,
  category              news_category NOT NULL,
  status                publishable_content_status NOT NULL DEFAULT 'draft',
  current_version_no    integer,
  published_version_no  integer,
  published_at          timestamptz,
  withdrawn_at          timestamptz,
  is_pinned             boolean NOT NULL DEFAULT false,
  created_at            timestamptz NOT NULL DEFAULT now(),
  updated_at            timestamptz NOT NULL DEFAULT now(),
  version               integer NOT NULL DEFAULT 1,
  CONSTRAINT chk_na_published CHECK (
    status <> 'published' OR (published_version_no IS NOT NULL AND published_at IS NOT NULL)),
  -- Thu hồi tin không xoá bản ghi: giữ nguyên nội dung và lịch sử (QT-NW7).
  CONSTRAINT chk_na_withdrawn CHECK (status <> 'withdrawn' OR withdrawn_at IS NOT NULL)
);
COMMENT ON TABLE news_article IS
  'Tin da phat hanh tren cong co quan nha nuoc la van ban da cong bo: khong xoa.';
CREATE INDEX idx_na_published ON news_article (category, published_at DESC)
  WHERE status = 'published';
CREATE TRIGGER trg_set_updated_at BEFORE UPDATE ON news_article
  FOR EACH ROW EXECUTE FUNCTION set_updated_at();

-- 10.19 Phiên bản tin. Cùng quy tắc tách người soạn và người phát hành như biểu
-- mẫu: chk_nav_no_self_publish chặn người phát hành là chính người soạn bản nháp
-- đó (AC-006). Quản trị hệ thống soạn được nhưng không phát hành được (AC-008),
-- điều này thực thi bằng mã quyền news.publish, không bằng ràng buộc bảng.
CREATE TABLE news_article_version (
  id                      uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  article_id              uuid NOT NULL REFERENCES news_article(id),
  version_no              integer NOT NULL,
  title                   text NOT NULL,
  summary                 text NOT NULL,
  body                    text NOT NULL,
  attachment_keys         text[] NOT NULL DEFAULT '{}',
  status                  publishable_content_status NOT NULL DEFAULT 'draft',
  drafted_by_officer_id   uuid NOT NULL,  -- tham chiếu identity.officer(id), đồng bộ qua sự kiện, không khoá ngoại
  drafted_at              timestamptz NOT NULL DEFAULT now(),
  published_by_officer_id uuid,  -- tham chiếu identity.officer(id), đồng bộ qua sự kiện, không khoá ngoại
  published_at            timestamptz,
  withdrawn_by_officer_id uuid,  -- tham chiếu identity.officer(id), đồng bộ qua sự kiện, không khoá ngoại
  withdrawn_at            timestamptz,
  withdraw_reason         text,
  created_at              timestamptz NOT NULL DEFAULT now(),
  updated_at              timestamptz NOT NULL DEFAULT now(),
  version                 integer NOT NULL DEFAULT 1,
  CONSTRAINT uq_nav_version UNIQUE (article_id, version_no),
  CONSTRAINT chk_nav_no_self_publish CHECK (
    published_by_officer_id IS NULL
    OR published_by_officer_id <> drafted_by_officer_id),
  CONSTRAINT chk_nav_published CHECK (
    status <> 'published'
    OR (published_by_officer_id IS NOT NULL AND published_at IS NOT NULL)),
  CONSTRAINT chk_nav_withdrawn CHECK (
    status <> 'withdrawn'
    OR (withdrawn_by_officer_id IS NOT NULL AND withdrawn_at IS NOT NULL
        AND withdraw_reason IS NOT NULL AND btrim(withdraw_reason) <> ''))
);
CREATE UNIQUE INDEX uq_nav_open_draft
  ON news_article_version (article_id) WHERE status = 'draft';
CREATE TRIGGER trg_set_updated_at BEFORE UPDATE ON news_article_version
  FOR EACH ROW EXECUTE FUNCTION set_updated_at();

-- 10.20 Nhật ký phát hành nội dung. Bất biến: chỉ INSERT và SELECT. Mỗi lần phát
-- hành hoặc thu hồi ghi cả hai người: người soạn và người phát hành (AC-007,
-- QT-TP5, QT-NW5).
CREATE TABLE content_publication_log (
  id                      uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  content_kind            content_kind NOT NULL,
  content_ref             text NOT NULL,
  content_version_no      integer NOT NULL,
  action                  content_publication_action NOT NULL,
  drafted_by_officer_id   uuid,  -- tham chiếu identity.officer(id), đồng bộ qua sự kiện, không khoá ngoại
  published_by_officer_id uuid,  -- tham chiếu identity.officer(id), đồng bộ qua sự kiện, không khoá ngoại
  acted_by_officer_id     uuid NOT NULL,  -- tham chiếu identity.officer(id), đồng bộ qua sự kiện, không khoá ngoại
  acted_at                timestamptz NOT NULL DEFAULT now(),
  reason                  text,
  audit_log_id            uuid,
  CONSTRAINT chk_cpl_publish_pair CHECK (
    action <> 'published'
    OR (drafted_by_officer_id IS NOT NULL AND published_by_officer_id IS NOT NULL
        AND drafted_by_officer_id <> published_by_officer_id)),
  CONSTRAINT chk_cpl_withdraw_reason CHECK (
    action <> 'withdrawn' OR (reason IS NOT NULL AND btrim(reason) <> ''))
);
CREATE INDEX idx_cpl_content ON content_publication_log (content_kind, content_ref, acted_at DESC);
CREATE TRIGGER trg_cpl_immutable
  BEFORE UPDATE OR DELETE ON content_publication_log
  FOR EACH ROW EXECUTE FUNCTION forbid_update_delete();

-- Hộp thư ra (transactional outbox) của notification-service. Service ghi vào đây trong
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

-- >>>>>>>>>>>>>>>>>>>> nguồn: db/reporting/migrations/V001__init.sql

-- =============================================================================
-- Sàn giao dịch đất đai thành phố Cần Thơ — PostgreSQL 16 + PostGIS 3.4
-- db/reporting/migrations/V001__init.sql
--
-- Schema reporting, sở hữu: reporting-service.
-- Yêu cầu kết xuất, lịch và kỳ báo cáo định kỳ, ngưỡng gắn cờ lệch dữ liệu.
-- Phụ thuộc: common.
-- Quy ước chung (search_path, cột tham chiếu thay khoá ngoại): db/README.md.
-- =============================================================================

CREATE SCHEMA IF NOT EXISTS reporting;
SET search_path TO reporting, common, public;

-- -----------------------------------------------------------------------------
-- Enum chỉ schema này dùng
-- -----------------------------------------------------------------------------

CREATE TYPE export_request_status AS ENUM (
  'pending_approval', 'approved', 'rejected', 'completed', 'failed');

-- Báo cáo định kỳ: có hạn nộp, có người lập, có người chốt.
CREATE TYPE report_frequency AS ENUM ('monthly', 'quarterly', 'semiannual', 'annual');
CREATE TYPE periodic_report_status AS ENUM (
  'not_started', 'preparing', 'finalized', 'overdue', 'adjusted');

-- Ngưỡng gắn cờ lệch dữ liệu giữa bản sao của sàn và VNPT iLIS.
CREATE TYPE data_quality_value_type AS ENUM ('integer', 'decimal', 'percent');
CREATE TYPE data_quality_severity AS ENUM ('low', 'medium', 'high');

-- -----------------------------------------------------------------------------
-- Bảng, chỉ mục, trigger
-- -----------------------------------------------------------------------------

-- 10.10 Yêu cầu kết xuất dữ liệu. Vượt 500 bản ghi cần lãnh đạo phê duyệt.
CREATE TABLE report_export_request (
  id                        uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  export_code               text NOT NULL UNIQUE,
  requested_by              uuid NOT NULL,  -- tham chiếu identity.officer(id), đồng bộ qua sự kiện, không khoá ngoại
  report_code               text NOT NULL,
  filters                   jsonb NOT NULL DEFAULT '{}'::jsonb,
  format                    text NOT NULL,
  estimated_record_count    integer,
  includes_personal_data    boolean NOT NULL DEFAULT false,
  status                    export_request_status NOT NULL DEFAULT 'pending_approval',
  approved_by               uuid,  -- tham chiếu identity.officer(id), đồng bộ qua sự kiện, không khoá ngoại
  approved_at               timestamptz,
  reject_note               text,
  file_key                  text,
  actual_record_count       integer,
  download_count            smallint NOT NULL DEFAULT 0,
  expires_at                timestamptz,
  completed_at              timestamptz,
  created_at                timestamptz NOT NULL DEFAULT now(),
  updated_at                timestamptz NOT NULL DEFAULT now(),
  version                   integer NOT NULL DEFAULT 1,
  CONSTRAINT chk_export_format CHECK (format IN ('xlsx', 'pdf', 'csv')),
  CONSTRAINT chk_export_approved CHECK (status <> 'approved' OR approved_by IS NOT NULL),
  CONSTRAINT chk_export_report_code CHECK (report_code IN
    ('case_volume', 'case_by_admin_unit', 'case_by_type', 'article55_pass_rate',
     'revenue_by_fee_type', 'escrow_balance', 'audit_trail'))
);
CREATE INDEX idx_export_status ON report_export_request (status, created_at DESC);
CREATE TRIGGER trg_set_updated_at BEFORE UPDATE ON report_export_request
  FOR EACH ROW EXECUTE FUNCTION set_updated_at();

-- 10.21 Cấu hình kỳ báo cáo định kỳ và thời hạn nộp (chương 04 mục 3.25).
-- [CẦN CHỐT] danh sách kỳ phải nộp, biểu mẫu từng kỳ, nơi nhận và thời hạn nộp:
-- Sở Nông nghiệp và Môi trường cùng Văn phòng Đăng ký đất đai thành phố trả lời.
-- Vì vậy bảng này không có dữ liệu khởi tạo ở mục 12.
CREATE TABLE periodic_report_schedule (
  code                  text PRIMARY KEY,
  name                  text NOT NULL,
  frequency             report_frequency NOT NULL,
  due_offset_days       integer NOT NULL,
  reminder_before_days  integer NOT NULL DEFAULT 3,
  recipient_label       text NOT NULL,
  template_code         text,  -- tham chiếu document.document_template(code), đồng bộ qua sự kiện, không khoá ngoại
  scope_kind            text NOT NULL DEFAULT 'city',
  requires_signature    boolean NOT NULL DEFAULT true,
  is_active             boolean NOT NULL DEFAULT true,
  legal_basis           text,
  created_at            timestamptz NOT NULL DEFAULT now(),
  updated_at            timestamptz NOT NULL DEFAULT now(),
  version               integer NOT NULL DEFAULT 1,
  CONSTRAINT chk_prs_offset CHECK (due_offset_days >= 0 AND due_offset_days <= 180),
  CONSTRAINT chk_prs_reminder CHECK (reminder_before_days >= 0),
  CONSTRAINT chk_prs_scope CHECK (scope_kind IN ('city', 'branch', 'admin_unit'))
);
CREATE TRIGGER trg_set_updated_at BEFORE UPDATE ON periodic_report_schedule
  FOR EACH ROW EXECUTE FUNCTION set_updated_at();

-- 10.22 Kỳ báo cáo định kỳ. Người lập không tự chốt kỳ: chk_pr_no_self_finalize
-- chặn hai cột bằng nhau (QT-PP1). Số liệu chốt tại thời điểm finalize và lưu
-- thành bản ghi trong figures, không tính lại mỗi lần đọc (QT-PP4). Kỳ đã chốt
-- không sửa được; sửa nghĩa là lập bản điều chỉnh trỏ về kỳ cũ qua adjusts_report_id.
CREATE TABLE periodic_report (
  id                      uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  schedule_code           text NOT NULL REFERENCES periodic_report_schedule(code),
  period_label            text NOT NULL,
  period_from             date NOT NULL,
  period_to               date NOT NULL,
  due_at                  timestamptz NOT NULL,
  status                  periodic_report_status NOT NULL DEFAULT 'not_started',
  admin_unit_code         text,  -- tham chiếu land_parcel.admin_unit(code), đồng bộ qua sự kiện, không khoá ngoại
  registry_branch_id      uuid,  -- tham chiếu identity.registry_branch(id), đồng bộ qua sự kiện, không khoá ngoại
  figures                 jsonb NOT NULL DEFAULT '{}'::jsonb,
  figures_frozen_at       timestamptz,
  prepared_by_officer_id  uuid,  -- tham chiếu identity.officer(id), đồng bộ qua sự kiện, không khoá ngoại
  prepared_at             timestamptz,
  finalized_by_officer_id uuid,  -- tham chiếu identity.officer(id), đồng bộ qua sự kiện, không khoá ngoại
  finalized_at            timestamptz,
  signature_info          jsonb,
  signed_document_key     text,
  adjusts_report_id       uuid REFERENCES periodic_report(id),
  adjust_reason           text,
  anchor_id               uuid,
  created_at              timestamptz NOT NULL DEFAULT now(),
  updated_at              timestamptz NOT NULL DEFAULT now(),
  version                 integer NOT NULL DEFAULT 1,
  CONSTRAINT chk_pr_period CHECK (period_to >= period_from),
  CONSTRAINT chk_pr_no_self_finalize CHECK (
    finalized_by_officer_id IS NULL
    OR prepared_by_officer_id IS NULL
    OR finalized_by_officer_id <> prepared_by_officer_id),
  -- Chốt kỳ bắt buộc có chữ ký số cá nhân và số liệu đã đóng băng (AC-031, QT-PP2).
  CONSTRAINT chk_pr_finalized CHECK (
    status NOT IN ('finalized', 'adjusted')
    OR (finalized_by_officer_id IS NOT NULL AND finalized_at IS NOT NULL
        AND figures_frozen_at IS NOT NULL AND signature_info IS NOT NULL)),
  CONSTRAINT chk_pr_adjust CHECK (
    adjusts_report_id IS NULL
    OR (adjust_reason IS NOT NULL AND btrim(adjust_reason) <> ''))
);
COMMENT ON COLUMN periodic_report.figures IS
  'So lieu da chot tai thoi diem finalize. Khong tinh lai moi lan doc.';
COMMENT ON COLUMN periodic_report.anchor_id IS
  'Lo ghi moc cua ky bao cao da chot (QT-PP6), tren lop primary cua pha hien tai. Khong dat khoa ngoai. Day du cac lop xem anchor_record_link.';
-- Một kỳ gốc cho mỗi cặp lịch và phạm vi; bản điều chỉnh không tính vào ràng buộc.
CREATE UNIQUE INDEX uq_pr_period ON periodic_report (
  schedule_code,
  period_label,
  COALESCE(registry_branch_id, '00000000-0000-0000-0000-000000000000'::uuid),
  COALESCE(admin_unit_code, '-'))
  WHERE adjusts_report_id IS NULL;
CREATE INDEX idx_pr_due ON periodic_report (due_at)
  WHERE status IN ('not_started', 'preparing', 'overdue');
CREATE TRIGGER trg_set_updated_at BEFORE UPDATE ON periodic_report
  FOR EACH ROW EXECUTE FUNCTION set_updated_at();

-- 10.23 Ngưỡng gắn cờ lệch dữ liệu giữa bản sao của sàn và VNPT iLIS (chương 04
-- mục 3.23). Đổi ngưỡng không đánh giá lại bản ghi lệch đã mở: ngưỡng áp cho lần
-- đối chiếu sau, vì vậy có effective_from (QT-DQ5).
CREATE TABLE data_quality_threshold (
  code              text PRIMARY KEY,
  name              text NOT NULL,
  value_type        data_quality_value_type NOT NULL,
  value             numeric(14,4) NOT NULL,
  min_value         numeric(14,4),
  max_value         numeric(14,4),
  severity          data_quality_severity NOT NULL DEFAULT 'medium',
  flag_error_code   sync_error_code NOT NULL,
  blocks_transaction  boolean NOT NULL DEFAULT true,
  is_active         boolean NOT NULL DEFAULT true,
  basis_note        text,
  effective_from    timestamptz NOT NULL DEFAULT now(),
  updated_by        uuid,  -- tham chiếu identity.officer(id), đồng bộ qua sự kiện, không khoá ngoại
  created_at        timestamptz NOT NULL DEFAULT now(),
  updated_at        timestamptz NOT NULL DEFAULT now(),
  version           integer NOT NULL DEFAULT 1,
  CONSTRAINT chk_dqt_bounds CHECK (
    (min_value IS NULL OR value >= min_value)
    AND (max_value IS NULL OR value <= max_value))
);
CREATE TRIGGER trg_set_updated_at BEFORE UPDATE ON data_quality_threshold
  FOR EACH ROW EXECUTE FUNCTION set_updated_at();

-- Hộp thư ra (transactional outbox) của reporting-service. Service ghi vào đây trong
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
-- Dữ liệu khởi tạo bắt buộc (chỉ gồm giá trị đã chốt trong tài liệu nghiệp vụ)
-- -----------------------------------------------------------------------------

-- 12.12 Ngưỡng gắn cờ lệch dữ liệu.
--       Chỉ nạp ngưỡng đã có căn cứ trong tài liệu: mức lệch diện tích 0,5% đã
--       chốt ở nghĩa của sync_error_code e_area_diff. Các ngưỡng còn lại
--       [CẦN CHỐT] — Văn phòng Đăng ký đất đai thành phố trả lời mức lệch nào
--       đủ để tạm khoá giao dịch thửa đất với từng loại lệch.
INSERT INTO data_quality_threshold
  (code, name, value_type, value, min_value, max_value, severity, flag_error_code,
   blocks_transaction, basis_note) VALUES
  ('area_diff_pct', 'Mức lệch diện tích giữa trích lục bản đồ và Giấy chứng nhận',
   'percent', 0.5, 0.1, 5.0, 'high', 'e_area_diff', true,
   'Theo nghĩa của sync_error_code e_area_diff trong lược đồ chuẩn');

-- >>>>>>>>>>>>>>>>>>>> nguồn: db/identity/migrations/V002__access.sql

-- =============================================================================
-- Sàn giao dịch đất đai thành phố Cần Thơ — PostgreSQL 16 + PostGIS 3.4
-- db/identity/migrations/V002__access.sql
--
-- Quyền của tài khoản svc_identity trên schema identity (task T1.C1, ADR-001 hệ quả 1).
-- Không service nào khác có quyền trên schema này: dữ liệu cán bộ, công dân, phạm vi
-- đọc qua gRPC AccessService, không đọc thẳng bảng.
-- Chưa bật chính sách hàng ở schema này (docs/06 mục 3.2 không nêu bảng nào của
-- identity); xem db/README.md mục "Chính sách hàng".
-- Phụ thuộc: common V002 (vai trò), identity V001.
-- =============================================================================

SET search_path TO identity, common, public;

GRANT USAGE ON SCHEMA identity TO svc_identity;

GRANT SELECT, INSERT, UPDATE ON
  registry_branch, registry_branch_coverage, organization, citizen, role, permission,
  officer, role_permission, officer_role, officer_data_scope, consent, delegation,
  officer_second_factor, officer_session, officer_assigned_case_type, admin_ip_allowlist,
  data_subject_request, personal_data_field_catalog, outbox_event
  TO svc_identity;

-- Bảng bất biến (trigger forbid_update_delete): chỉ đọc và thêm.
GRANT SELECT, INSERT ON admin_ip_allowlist_history, data_subject_request_action TO svc_identity;

-- DELETE chỉ nơi nghiệp vụ cần: bỏ quyền khỏi vai trò, bỏ một dòng phạm vi dữ liệu,
-- bỏ một hình thức giao dịch được giao (docs/06 mục 1.4), bỏ một xã khỏi địa bàn chi nhánh.
GRANT DELETE ON role_permission, officer_data_scope, officer_assigned_case_type,
  registry_branch_coverage TO svc_identity;

CALL common.transfer_schema_ownership('identity');

-- >>>>>>>>>>>>>>>>>>>> nguồn: db/land_parcel/migrations/V003__access.sql

-- =============================================================================
-- Sàn giao dịch đất đai thành phố Cần Thơ — PostgreSQL 16 + PostGIS 3.4
-- db/land_parcel/migrations/V003__access.sql
--
-- Quyền trên schema land_parcel và chính sách hàng cho certificate, parcel_owner,
-- parcel_restriction (task T1.C1; docs/06 mục 3.2 lớp 2; CLAUDE.md ràng buộc 9, 10).
--
-- Hai tài khoản dùng schema này (db/README.md mục "Bảng của integration-gateway"):
--   svc_land_parcel           bảng của land-parcel-service; chỉ ĐỌC sync_error_queue (màn
--                             hình chất lượng dữ liệu).
--   svc_integration_gateway   đúng sáu bảng tích hợp và integration_outbox_event, cấp theo
--                             bảng; không bảng nào khác.
--
-- Chính sách hàng: ba bảng con của thửa đất thừa hưởng phạm vi của shared.land_parcel qua
-- EXISTS (câu con chịu chính sách của shared.land_parcel), cộng điều kiện loại phiên:
-- chính sách công khai của shared.land_parcel KHÔNG mở ba bảng này.
-- Phụ thuộc: common V002, land_parcel V001, V002, shared V001.
-- =============================================================================

SET search_path TO land_parcel, common, public;

GRANT USAGE ON SCHEMA land_parcel TO svc_land_parcel, svc_integration_gateway;

GRANT SELECT, INSERT, UPDATE ON admin_unit, admin_unit_mapping, land_type, parcel_geometry,
  certificate, parcel_owner, parcel_restriction, outbox_event
  TO svc_land_parcel;
GRANT SELECT ON sync_error_queue TO svc_land_parcel;

GRANT SELECT, INSERT, UPDATE ON integration_endpoint, sync_job, sync_error_queue,
  integration_verbose_window, integration_outbox_event
  TO svc_integration_gateway;
-- Nhật ký gọi kết nối chỉ thêm, không sửa.
GRANT SELECT, INSERT ON integration_call_log TO svc_integration_gateway;

-- -----------------------------------------------------------------------------
-- Chính sách hàng
-- -----------------------------------------------------------------------------

ALTER TABLE certificate        ENABLE ROW LEVEL SECURITY;
ALTER TABLE certificate        FORCE ROW LEVEL SECURITY;
ALTER TABLE parcel_owner       ENABLE ROW LEVEL SECURITY;
ALTER TABLE parcel_owner       FORCE ROW LEVEL SECURITY;
ALTER TABLE parcel_restriction ENABLE ROW LEVEL SECURITY;
ALTER TABLE parcel_restriction FORCE ROW LEVEL SECURITY;

-- Chủ sử dụng là dữ liệu cá nhân: cán bộ phải được xem nội dung hồ sơ (docs/06 AC-003).
CREATE POLICY p_parcel_owner_scope ON parcel_owner
  USING (common.app_content_reader()
         AND EXISTS (SELECT 1 FROM shared.land_parcel p WHERE p.id = parcel_owner.parcel_id))
  WITH CHECK (common.app_content_reader()
              AND EXISTS (SELECT 1 FROM shared.land_parcel p WHERE p.id = parcel_owner.parcel_id));
-- Công dân đọc dòng chủ sử dụng của chính mình.
CREATE POLICY p_parcel_owner_citizen ON parcel_owner FOR SELECT
  USING (citizen_id = common.app_citizen_id());

CREATE POLICY p_certificate_scope ON certificate
  USING (common.app_scope_reader()
         AND EXISTS (SELECT 1 FROM shared.land_parcel p WHERE p.id = certificate.parcel_id))
  WITH CHECK (common.app_scope_reader()
              AND EXISTS (SELECT 1 FROM shared.land_parcel p WHERE p.id = certificate.parcel_id));
CREATE POLICY p_certificate_citizen ON certificate FOR SELECT
  USING (EXISTS (SELECT 1 FROM parcel_owner o
                  WHERE o.parcel_id = certificate.parcel_id
                    AND o.citizen_id = common.app_citizen_id()
                    AND o.valid_to IS NULL));

CREATE POLICY p_parcel_restriction_scope ON parcel_restriction
  USING (common.app_scope_reader()
         AND EXISTS (SELECT 1 FROM shared.land_parcel p WHERE p.id = parcel_restriction.parcel_id))
  WITH CHECK (common.app_scope_reader()
              AND EXISTS (SELECT 1 FROM shared.land_parcel p WHERE p.id = parcel_restriction.parcel_id));
CREATE POLICY p_parcel_restriction_citizen ON parcel_restriction FOR SELECT
  USING (EXISTS (SELECT 1 FROM parcel_owner o
                  WHERE o.parcel_id = parcel_restriction.parcel_id
                    AND o.citizen_id = common.app_citizen_id()
                    AND o.valid_to IS NULL));

CALL common.transfer_schema_ownership('land_parcel');

-- >>>>>>>>>>>>>>>>>>>> nguồn: db/pricing/migrations/V002__access.sql

-- =============================================================================
-- Sàn giao dịch đất đai thành phố Cần Thơ — PostgreSQL 16 + PostGIS 3.4
-- db/pricing/migrations/V002__access.sql
--
-- Quyền của svc_pricing trên schema pricing (task T1.C1, ADR-001 hệ quả 1). Bảng giá,
-- hệ số K là dữ liệu công khai theo kỳ, không có chính sách hàng.
-- Phụ thuộc: common V002, pricing V001.
-- =============================================================================

SET search_path TO pricing, common, public;

GRANT USAGE ON SCHEMA pricing TO svc_pricing;
GRANT SELECT, INSERT, UPDATE ON land_price_zone, land_price_table, k_coefficient, outbox_event
  TO svc_pricing;

CALL common.transfer_schema_ownership('pricing');

-- >>>>>>>>>>>>>>>>>>>> nguồn: db/shared/migrations/V002__access.sql

-- =============================================================================
-- Sàn giao dịch đất đai thành phố Cần Thơ — PostgreSQL 16 + PostGIS 3.4
-- db/shared/migrations/V002__access.sql
--
-- Quyền trên vùng dùng chung shared, chính sách hàng cho land_parcel và transaction_case,
-- view công khai, hàm kiểm ràng buộc chạy bằng quyền gddd_integrity (task T1.C1;
-- ADR-001 hệ quả 1 và 2; docs/06 mục 3.2 lớp 2, AC-002, AC-004, mục 4; CLAUDE.md ràng
-- buộc 9, 10).
--
-- Chỉ svc_transaction và svc_land_parcel có quyền trên shared (ADR-001 hệ quả 2):
--   svc_land_parcel   ghi land_parcel; không đọc hồ sơ.
--   svc_transaction   ghi transaction_case, transaction_type_compatibility; ĐỌC land_parcel
--                     (thửa của hồ sơ, cùng vùng dùng chung).
-- Phụ thuộc: common V002, shared V001, transaction V001 (hàm đọc transaction.case_party).
-- =============================================================================

SET search_path TO shared, common, public;

GRANT USAGE ON SCHEMA shared TO svc_transaction, svc_land_parcel, gddd_integrity, gddd_public_read;

GRANT SELECT, INSERT, UPDATE ON land_parcel TO svc_land_parcel;
GRANT SELECT ON land_parcel TO svc_transaction;
GRANT SELECT, INSERT, UPDATE ON transaction_case, transaction_type_compatibility TO svc_transaction;

-- -----------------------------------------------------------------------------
-- Hàm kiểm ràng buộc liên dòng: SECURITY DEFINER, chủ là gddd_integrity (BYPASSRLS).
-- Ma trận tương thích phải thấy MỌI hồ sơ mở trên cùng thửa, kể cả hồ sơ ngoài phạm vi
-- của phiên đang ghi (ví dụ phiên công dân chỉ thấy hồ sơ của mình). Nếu hàm chạy với
-- quyền phiên gọi thì chính sách hàng làm câu đọc rỗng và ma trận bị lách.
-- -----------------------------------------------------------------------------
GRANT SELECT ON land_parcel, transaction_case, transaction_type_compatibility TO gddd_integrity;
-- check_case_type_compatibility khoá dòng thửa bằng FOR UPDATE: cần quyền UPDATE trên ít nhất
-- một cột. Hàm không ghi gì.
GRANT UPDATE (version) ON land_parcel TO gddd_integrity;

ALTER FUNCTION check_case_type_compatibility() SECURITY DEFINER;
ALTER FUNCTION check_case_type_compatibility() OWNER TO gddd_integrity;
ALTER FUNCTION check_case_submit_requirements() SECURITY DEFINER;
ALTER FUNCTION check_case_submit_requirements() OWNER TO gddd_integrity;
REVOKE ALL ON FUNCTION check_case_type_compatibility() FROM PUBLIC;
REVOKE ALL ON FUNCTION check_case_submit_requirements() FROM PUBLIC;

-- Công dân có là một bên của hồ sơ không. Chính sách của transaction_case gọi hàm này;
-- đọc thẳng transaction.case_party trong chính sách sẽ đệ quy vì chính sách của
-- case_party lại đọc transaction_case.
CREATE OR REPLACE FUNCTION is_case_party(p_case_id uuid, p_citizen_id uuid) RETURNS boolean
LANGUAGE sql STABLE SECURITY DEFINER
SET search_path = "transaction", common, public
AS $$
  SELECT p_citizen_id IS NOT NULL
         AND EXISTS (SELECT 1 FROM case_party WHERE case_id = p_case_id AND citizen_id = p_citizen_id)
$$;
ALTER FUNCTION is_case_party(uuid, uuid) OWNER TO gddd_integrity;
REVOKE ALL ON FUNCTION is_case_party(uuid, uuid) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION is_case_party(uuid, uuid) TO svc_transaction;

-- -----------------------------------------------------------------------------
-- Chính sách hàng
-- -----------------------------------------------------------------------------

ALTER TABLE land_parcel      ENABLE ROW LEVEL SECURITY;
ALTER TABLE land_parcel      FORCE ROW LEVEL SECURITY;
ALTER TABLE transaction_case ENABLE ROW LEVEL SECURITY;
ALTER TABLE transaction_case FORCE ROW LEVEL SECURITY;

-- Thửa đất: cán bộ và tiến trình nền theo phạm vi địa bàn (giống bộ lọc lớp 1 của
-- Gddd.DataScope: thửa không phải nội dung hồ sơ).
CREATE POLICY p_land_parcel_scope ON land_parcel
  USING (common.app_unit_in_scope(admin_unit_code))
  WITH CHECK (common.app_unit_in_scope(admin_unit_code));
-- Tra cứu công khai và công dân: chỉ đọc. Cột công khai lấy qua view public_land_parcel
-- dưới vai trò gddd_public_read (đề xuất, CẦN CHỐT: T1.C1-PUBLIC-COLUMNS).
CREATE POLICY p_land_parcel_public ON land_parcel FOR SELECT
  USING (common.app_actor_kind() IN ('public', 'citizen'));

-- Hồ sơ: nội dung hồ sơ, theo phạm vi, kể cả địa bàn tạm (AC-002).
CREATE POLICY p_transaction_case_scope ON transaction_case
  USING (common.app_content_reader()
         AND common.app_case_unit_in_scope(admin_unit_code, admin_unit_provisional, admin_unit_candidate_codes))
  WITH CHECK (common.app_content_reader()
              AND common.app_case_unit_in_scope(admin_unit_code, admin_unit_provisional, admin_unit_candidate_codes));
-- Công dân: hồ sơ mình lập (kể cả lập thay theo uỷ quyền) hoặc mình là một bên. Chỉ áp cho
-- svc_transaction: đường công khai (view, quyền chủ view) không cần và không được gọi
-- is_case_party (hàm chỉ cấp EXECUTE cho svc_transaction).
CREATE POLICY p_transaction_case_citizen ON transaction_case TO svc_transaction
  USING (created_by_citizen_id = common.app_citizen_id()
         OR is_case_party(id, common.app_citizen_id()))
  WITH CHECK (created_by_citizen_id = common.app_citizen_id()
              OR is_case_party(id, common.app_citizen_id()));

-- -----------------------------------------------------------------------------
-- View công khai (docs/06 AC-004). Chạy bằng quyền chủ view (gddd_owner), chủ bảng cũng
-- chịu chính sách hàng (FORCE), nên dòng lộ ra là dòng chính sách p_land_parcel_public cho
-- phép với app.actor_kind = public. security_barrier: điều kiện của người gọi không chạy
-- trước điều kiện của view.
-- Danh sách cột là đề xuất tối thiểu của tài liệu. CẦN CHỐT: T1.C1-PUBLIC-COLUMNS — những
-- cột thửa đất nào được công khai cho tra cứu không đăng nhập. Người trả lời: Văn phòng
-- Đăng ký đất đai thành phố.
-- -----------------------------------------------------------------------------
CREATE VIEW public_land_parcel WITH (security_barrier = true) AS
  SELECT id, parcel_code, map_sheet_no, parcel_no, admin_unit_code, address_text,
         land_type_code, area_m2, term_type, planning_status, trade_status
    FROM land_parcel;
COMMENT ON VIEW public_land_parcel IS 'Cột thửa đất công khai cho tra cứu không đăng nhập; đọc dưới vai trò gddd_public_read.';
GRANT SELECT ON public_land_parcel TO gddd_public_read;

CALL common.transfer_schema_ownership('shared');

-- >>>>>>>>>>>>>>>>>>>> nguồn: db/transaction/migrations/V002__access.sql

-- =============================================================================
-- Sàn giao dịch đất đai thành phố Cần Thơ — PostgreSQL 16 + PostGIS 3.4
-- db/transaction/migrations/V002__access.sql
--
-- Quyền của svc_transaction trên schema transaction, chính sách hàng cho nội dung hồ sơ,
-- tin rao bán, tài chính, khiếu nại, view tin rao bán công khai (task T1.C1; ADR-001 hệ
-- quả 1; docs/06 mục 3.2 lớp 2, AC-004, mục 4; CLAUDE.md ràng buộc 6, 9, 10).
--
-- Bảng con của hồ sơ thừa hưởng phạm vi của shared.transaction_case qua EXISTS: câu con
-- chịu chính sách của transaction_case (cán bộ theo địa bàn, công dân theo hồ sơ của
-- mình), nên không phải lặp điều kiện địa bàn ở từng bảng.
-- Phụ thuộc: common V002, shared V001, V002, transaction V001.
-- =============================================================================

SET search_path TO "transaction", common, public;

GRANT USAGE ON SCHEMA "transaction" TO svc_transaction, gddd_integrity, gddd_public_read;

GRANT SELECT, INSERT, UPDATE ON
  reject_reason, case_code_sequence, case_party, case_mortgage_detail, case_lease_detail,
  case_inheritance_detail, supplement_request, case_assignment, verification_check,
  case_risk_flag, listing, listing_media, saved_listing, payment_order, fee_item,
  payment_transaction, escrow_deposit, treasury_reconciliation, complaint, complaint_response,
  system_setting, outbox_event
  TO svc_transaction;
-- Bảng bất biến (trigger forbid_update_delete) và nhật ký lượt xem: chỉ đọc và thêm.
GRANT SELECT, INSERT ON case_state_history, escrow_movement, system_setting_history, listing_view
  TO svc_transaction;
-- DELETE chỉ nơi nghiệp vụ cần: bỏ một bên khỏi hồ sơ nháp (trigger trg_heir_share_total_del
-- kiểm lại tổng phần nhận). Không cấp TRUNCATE ở đâu cả; system_setting không DELETE được.
GRANT DELETE ON case_party TO svc_transaction;

-- Hàm kiểm ràng buộc liên dòng chạy bằng quyền gddd_integrity (xem shared V002).
GRANT SELECT ON case_party, case_mortgage_detail, case_lease_detail, case_inheritance_detail
  TO gddd_integrity;
ALTER FUNCTION check_lease_within_parcel_term() SECURITY DEFINER;
ALTER FUNCTION check_lease_within_parcel_term() OWNER TO gddd_integrity;
ALTER FUNCTION check_heir_share_total() SECURITY DEFINER;
ALTER FUNCTION check_heir_share_total() OWNER TO gddd_integrity;
REVOKE ALL ON FUNCTION check_lease_within_parcel_term() FROM PUBLIC;
REVOKE ALL ON FUNCTION check_heir_share_total() FROM PUBLIC;

-- -----------------------------------------------------------------------------
-- Chính sách hàng
-- -----------------------------------------------------------------------------

DO $$
DECLARE
  t text;
BEGIN
  FOREACH t IN ARRAY ARRAY[
    'case_party', 'case_mortgage_detail', 'case_lease_detail', 'case_inheritance_detail',
    'supplement_request', 'case_state_history', 'case_assignment', 'verification_check',
    'case_risk_flag', 'listing', 'listing_media', 'saved_listing', 'payment_order', 'fee_item',
    'payment_transaction', 'escrow_deposit', 'escrow_movement', 'treasury_reconciliation',
    'complaint', 'complaint_response']
  LOOP
    EXECUTE format('ALTER TABLE "transaction".%I ENABLE ROW LEVEL SECURITY', t);
    EXECUTE format('ALTER TABLE "transaction".%I FORCE ROW LEVEL SECURITY', t);
  END LOOP;
END;
$$;

-- Nhóm 1: bảng con của hồ sơ, ai thấy hồ sơ thì thấy (cán bộ theo phạm vi, công dân của hồ sơ).
CREATE POLICY p_case_party_case ON case_party
  USING (EXISTS (SELECT 1 FROM shared.transaction_case c WHERE c.id = case_party.case_id))
  WITH CHECK (EXISTS (SELECT 1 FROM shared.transaction_case c WHERE c.id = case_party.case_id));
CREATE POLICY p_case_mortgage_detail_case ON case_mortgage_detail
  USING (EXISTS (SELECT 1 FROM shared.transaction_case c WHERE c.id = case_mortgage_detail.case_id))
  WITH CHECK (EXISTS (SELECT 1 FROM shared.transaction_case c WHERE c.id = case_mortgage_detail.case_id));
CREATE POLICY p_case_lease_detail_case ON case_lease_detail
  USING (EXISTS (SELECT 1 FROM shared.transaction_case c WHERE c.id = case_lease_detail.case_id))
  WITH CHECK (EXISTS (SELECT 1 FROM shared.transaction_case c WHERE c.id = case_lease_detail.case_id));
CREATE POLICY p_case_inheritance_detail_case ON case_inheritance_detail
  USING (EXISTS (SELECT 1 FROM shared.transaction_case c WHERE c.id = case_inheritance_detail.case_id))
  WITH CHECK (EXISTS (SELECT 1 FROM shared.transaction_case c WHERE c.id = case_inheritance_detail.case_id));
CREATE POLICY p_supplement_request_case ON supplement_request
  USING (EXISTS (SELECT 1 FROM shared.transaction_case c WHERE c.id = supplement_request.case_id))
  WITH CHECK (EXISTS (SELECT 1 FROM shared.transaction_case c WHERE c.id = supplement_request.case_id));
CREATE POLICY p_case_state_history_case ON case_state_history
  USING (EXISTS (SELECT 1 FROM shared.transaction_case c WHERE c.id = case_state_history.case_id))
  WITH CHECK (EXISTS (SELECT 1 FROM shared.transaction_case c WHERE c.id = case_state_history.case_id));
CREATE POLICY p_verification_check_case ON verification_check
  USING (EXISTS (SELECT 1 FROM shared.transaction_case c WHERE c.id = verification_check.case_id))
  WITH CHECK (EXISTS (SELECT 1 FROM shared.transaction_case c WHERE c.id = verification_check.case_id));
CREATE POLICY p_payment_order_case ON payment_order
  USING (EXISTS (SELECT 1 FROM shared.transaction_case c WHERE c.id = payment_order.case_id))
  WITH CHECK (EXISTS (SELECT 1 FROM shared.transaction_case c WHERE c.id = payment_order.case_id));
CREATE POLICY p_fee_item_case ON fee_item
  USING (EXISTS (SELECT 1 FROM shared.transaction_case c WHERE c.id = fee_item.case_id))
  WITH CHECK (EXISTS (SELECT 1 FROM shared.transaction_case c WHERE c.id = fee_item.case_id));
CREATE POLICY p_escrow_deposit_case ON escrow_deposit
  USING (EXISTS (SELECT 1 FROM shared.transaction_case c WHERE c.id = escrow_deposit.case_id))
  WITH CHECK (EXISTS (SELECT 1 FROM shared.transaction_case c WHERE c.id = escrow_deposit.case_id));
CREATE POLICY p_payment_transaction_order ON payment_transaction
  USING (EXISTS (SELECT 1 FROM payment_order o WHERE o.id = payment_transaction.payment_order_id))
  WITH CHECK (EXISTS (SELECT 1 FROM payment_order o WHERE o.id = payment_transaction.payment_order_id));
CREATE POLICY p_escrow_movement_deposit ON escrow_movement
  USING (EXISTS (SELECT 1 FROM escrow_deposit d WHERE d.id = escrow_movement.escrow_deposit_id))
  WITH CHECK (EXISTS (SELECT 1 FROM escrow_deposit d WHERE d.id = escrow_movement.escrow_deposit_id));

-- Nhóm 2: việc nội bộ của cơ quan, chỉ cán bộ được xem nội dung hồ sơ và tiến trình nền.
CREATE POLICY p_case_assignment_officer ON case_assignment
  USING (common.app_content_reader()
         AND EXISTS (SELECT 1 FROM shared.transaction_case c WHERE c.id = case_assignment.case_id))
  WITH CHECK (common.app_content_reader()
              AND EXISTS (SELECT 1 FROM shared.transaction_case c WHERE c.id = case_assignment.case_id));
CREATE POLICY p_case_risk_flag_officer ON case_risk_flag
  USING (common.app_content_reader()
         AND EXISTS (SELECT 1 FROM shared.transaction_case c WHERE c.id = case_risk_flag.case_id))
  WITH CHECK (common.app_content_reader()
              AND EXISTS (SELECT 1 FROM shared.transaction_case c WHERE c.id = case_risk_flag.case_id));
-- Đối soát Kho bạc: dòng gắn hồ sơ theo hồ sơ; dòng chưa gắn hồ sơ chỉ phạm vi toàn thành phố.
CREATE POLICY p_treasury_reconciliation_officer ON treasury_reconciliation
  USING (common.app_content_reader()
         AND ((case_id IS NULL AND common.app_is_city_wide())
              OR EXISTS (SELECT 1 FROM shared.transaction_case c WHERE c.id = treasury_reconciliation.case_id)))
  WITH CHECK (common.app_content_reader()
              AND ((case_id IS NULL AND common.app_is_city_wide())
                   OR EXISTS (SELECT 1 FROM shared.transaction_case c WHERE c.id = treasury_reconciliation.case_id)));

-- Nhóm 3: khiếu nại. Cán bộ: theo hồ sơ; khiếu nại không gắn hồ sơ chỉ phạm vi toàn thành
-- phố. Công dân: khiếu nại mình gửi.
CREATE POLICY p_complaint_officer ON complaint
  USING (common.app_content_reader()
         AND ((case_id IS NULL AND common.app_is_city_wide())
              OR EXISTS (SELECT 1 FROM shared.transaction_case c WHERE c.id = complaint.case_id)))
  WITH CHECK (common.app_content_reader()
              AND ((case_id IS NULL AND common.app_is_city_wide())
                   OR EXISTS (SELECT 1 FROM shared.transaction_case c WHERE c.id = complaint.case_id)));
CREATE POLICY p_complaint_citizen ON complaint
  USING (reporter_citizen_id = common.app_citizen_id())
  WITH CHECK (reporter_citizen_id = common.app_citizen_id());
CREATE POLICY p_complaint_response_complaint ON complaint_response
  USING (EXISTS (SELECT 1 FROM complaint k WHERE k.id = complaint_response.complaint_id))
  WITH CHECK (EXISTS (SELECT 1 FROM complaint k WHERE k.id = complaint_response.complaint_id));

-- Nhóm 4: tin rao bán. Ghi theo hồ sơ; đọc thêm tin đã công bố với mọi phiên có ngữ cảnh
-- (AC-004: danh sách tin công khai không áp phạm vi dữ liệu). Phiên không đặt
-- app.actor_kind vẫn không thấy gì.
CREATE POLICY p_listing_case ON listing
  USING (EXISTS (SELECT 1 FROM shared.transaction_case c WHERE c.id = listing.case_id))
  WITH CHECK (EXISTS (SELECT 1 FROM shared.transaction_case c WHERE c.id = listing.case_id));
CREATE POLICY p_listing_published ON listing FOR SELECT
  USING (status = 'published' AND deleted_at IS NULL AND common.app_actor_kind() IS NOT NULL);
CREATE POLICY p_listing_media_case ON listing_media
  USING (EXISTS (SELECT 1 FROM listing l JOIN shared.transaction_case c ON c.id = l.case_id
                  WHERE l.id = listing_media.listing_id))
  WITH CHECK (EXISTS (SELECT 1 FROM listing l JOIN shared.transaction_case c ON c.id = l.case_id
                       WHERE l.id = listing_media.listing_id));
CREATE POLICY p_listing_media_published ON listing_media FOR SELECT
  USING (deleted_at IS NULL AND EXISTS (SELECT 1 FROM listing l WHERE l.id = listing_media.listing_id));
CREATE POLICY p_saved_listing_citizen ON saved_listing
  USING (citizen_id = common.app_citizen_id())
  WITH CHECK (citizen_id = common.app_citizen_id());

-- -----------------------------------------------------------------------------
-- View tin rao bán công khai (AC-004): không có case_id, không có dữ liệu người đăng; số
-- điện thoại đã che chỉ hiện khi người đăng cho phép. Đề xuất tối thiểu,
-- CẦN CHỐT: T1.C1-PUBLIC-COLUMNS (cùng mã với shared.public_land_parcel).
-- -----------------------------------------------------------------------------
CREATE VIEW public_listing WITH (security_barrier = true) AS
  SELECT id, parcel_id, admin_unit_code, land_type_code, title, description, address_display,
         area_m2, price_vnd, price_per_m2, article55_passed_count, verified_by_agency, verified_at,
         CASE WHEN show_contact_phone THEN contact_phone_masked END AS contact_phone_masked,
         view_count, saved_count, published_at, expires_at
    FROM listing
   WHERE status = 'published' AND deleted_at IS NULL;
COMMENT ON VIEW public_listing IS 'Tin rao bán đã công bố, cột công khai; đọc dưới vai trò gddd_public_read.';
GRANT SELECT ON public_listing TO gddd_public_read;

CALL common.transfer_schema_ownership('transaction');

-- >>>>>>>>>>>>>>>>>>>> nguồn: db/document/migrations/V002__access.sql

-- =============================================================================
-- Sàn giao dịch đất đai thành phố Cần Thơ — PostgreSQL 16 + PostGIS 3.4
-- db/document/migrations/V002__access.sql
--
-- Quyền của svc_document trên schema document và chính sách hàng cho case_document
-- (task T1.C1; docs/06 mục 3.2 lớp 2, mục 4; CLAUDE.md ràng buộc 9).
--
-- case_document là nội dung hồ sơ nhưng không mang mã phường, xã và không có khoá ngoại
-- sang shared.transaction_case (document-service không được đọc schema khác). Nên chính
-- sách ở đây chỉ chặn được: phiên không có ngữ cảnh, quản trị hệ thống, vai trò không xem
-- nội dung hồ sơ; chưa lọc theo địa bàn.
-- CẦN CHỐT: T1.C1-DOC-SCOPE — thêm cột admin_unit_code (chép từ hồ sơ khi tạo) để lọc theo
-- địa bàn ở tầng cơ sở dữ liệu, hay giữ lọc địa bàn ở lớp 1. Người trả lời: kiến trúc trưởng.
-- Phụ thuộc: common V002, document V001.
-- =============================================================================

SET search_path TO document, common, public;

GRANT USAGE ON SCHEMA document TO svc_document;
GRANT SELECT, INSERT, UPDATE ON document_type, case_document, retention_policy, retention_due_item,
  document_template, document_template_version, outbox_event
  TO svc_document;

ALTER TABLE case_document ENABLE ROW LEVEL SECURITY;
ALTER TABLE case_document FORCE ROW LEVEL SECURITY;

-- Cán bộ được xem nội dung hồ sơ, và tiến trình nền.
CREATE POLICY p_case_document_content ON case_document
  USING (common.app_content_reader())
  WITH CHECK (common.app_content_reader());

-- Công dân: tệp chính mình tải lên.
CREATE POLICY p_case_document_citizen ON case_document
  USING (uploaded_by_citizen_id = common.app_citizen_id())
  WITH CHECK (uploaded_by_citizen_id = common.app_citizen_id());

CALL common.transfer_schema_ownership('document');

-- >>>>>>>>>>>>>>>>>>>> nguồn: db/blockchain/migrations/V002__access.sql

-- =============================================================================
-- Sàn giao dịch đất đai thành phố Cần Thơ — PostgreSQL 16 + PostGIS 3.4
-- db/blockchain/migrations/V002__access.sql
--
-- Quyền của svc_blockchain trên schema blockchain (task T1.C1, ADR-001 hệ quả 1).
-- Ba bảng bất biến (audit_log, transaction_hash_chain, anchor_record_link) chỉ cấp SELECT,
-- INSERT: tài khoản ứng dụng không có cả quyền UPDATE lẫn DELETE, ngoài trigger
-- forbid_update_delete. Không cấp TRUNCATE ở đâu cả. Tài khoản này không phải chủ bảng
-- nên không gỡ được trigger, không ALTER TABLE, không đặt session_replication_role
-- (CLAUDE.md ràng buộc 6; giới hạn ghi ở docs/13 mục 13.14).
-- Phụ thuộc: common V002, blockchain V001.
-- =============================================================================

SET search_path TO blockchain, common, public;

GRANT USAGE ON SCHEMA blockchain TO svc_blockchain;
GRANT SELECT, INSERT, UPDATE ON blockchain_anchor, outbox_event TO svc_blockchain;
GRANT SELECT, INSERT ON audit_log, transaction_hash_chain, anchor_record_link TO svc_blockchain;

CALL common.transfer_schema_ownership('blockchain');

-- >>>>>>>>>>>>>>>>>>>> nguồn: db/notification/migrations/V002__access.sql

-- =============================================================================
-- Sàn giao dịch đất đai thành phố Cần Thơ — PostgreSQL 16 + PostGIS 3.4
-- db/notification/migrations/V002__access.sql
--
-- Quyền của svc_notification trên schema notification (task T1.C1, ADR-001 hệ quả 1).
-- content_publication_log bất biến: chỉ SELECT, INSERT.
-- Phụ thuộc: common V002, notification V001.
-- =============================================================================

SET search_path TO notification, common, public;

GRANT USAGE ON SCHEMA notification TO svc_notification;
GRANT SELECT, INSERT, UPDATE ON notification, news_article, news_article_version, outbox_event
  TO svc_notification;
GRANT SELECT, INSERT ON content_publication_log TO svc_notification;

CALL common.transfer_schema_ownership('notification');

-- >>>>>>>>>>>>>>>>>>>> nguồn: db/reporting/migrations/V002__access.sql

-- =============================================================================
-- Sàn giao dịch đất đai thành phố Cần Thơ — PostgreSQL 16 + PostGIS 3.4
-- db/reporting/migrations/V002__access.sql
--
-- Quyền của svc_reporting trên schema reporting (task T1.C1, ADR-001 hệ quả 1).
-- reporting-service lấy số liệu từ ClickHouse (docs/03 mục 14), không đọc schema của
-- service khác.
-- Phụ thuộc: common V002, reporting V001.
-- =============================================================================

SET search_path TO reporting, common, public;

GRANT USAGE ON SCHEMA reporting TO svc_reporting;
GRANT SELECT, INSERT, UPDATE ON report_export_request, periodic_report_schedule, periodic_report,
  data_quality_threshold, outbox_event
  TO svc_reporting;

CALL common.transfer_schema_ownership('reporting');

-- >>>>>>>>>>>>>>>>>>>> nguồn: db/land_parcel/migrations/V004__public_geo.sql

-- =============================================================================
-- Sàn giao dịch đất đai thành phố Cần Thơ — PostgreSQL 16 + PostGIS 3.4
-- db/land_parcel/migrations/V004__public_geo.sql
--
-- Hai view công khai cho hình học (task T1.C5, từ báo cáo T1.9): pg_tileserv và mọi đường
-- công khai đọc hình học qua đây dưới vai trò gddd_public_read, không cần quyền đọc cột
-- trên bảng gốc land_parcel.parcel_geometry, land_parcel.admin_unit nữa (ADR-010; docs/06
-- AC-004; CLAUDE.md ràng buộc 1, 2).
--
--   public_parcel_geometry   hình học của đúng những thửa view shared.public_land_parcel
--                            cho thấy. Chỉ parcel_id, geom, centroid; thuộc tính công khai
--                            lấy từ shared.public_land_parcel (cùng danh sách cột, cùng mã
--                            CẦN CHỐT: T1.C1-PUBLIC-COLUMNS). Không có geom_3405,
--                            computed_area_m2, source_srid, synced_at.
--   public_admin_unit        ranh giới phường, xã MỌI phiên bản (valid_from, valid_to), để
--                            tra được địa chỉ ghi trên Giấy chứng nhận cấp trước 01/7/2025.
--                            Người đọc tự lọc theo ngày hiệu lực. Chỉ cấp city, ward,
--                            commune (enum admin_unit_level không có cấp huyện).
--
-- View chạy bằng quyền chủ view (gddd_owner). shared.land_parcel bật FORCE ROW LEVEL
-- SECURITY nên chủ view cũng chịu chính sách: public_parcel_geometry chỉ ra dòng khi phiên
-- đặt app.actor_kind = public hoặc citizen (chính sách p_land_parcel_public), giống
-- shared.public_land_parcel. admin_unit không có chính sách hàng (danh mục công khai).
-- security_barrier: điều kiện của người gọi không chạy trước điều kiện của view.
--
-- Phụ thuộc: land_parcel V001, V002, V003; shared V002 (view public_land_parcel).
-- =============================================================================

SET search_path TO land_parcel, common, public;

CREATE VIEW public_parcel_geometry WITH (security_barrier = true) AS
  SELECT g.parcel_id, g.geom, g.centroid
    FROM shared.public_land_parcel p
    JOIN parcel_geometry g ON g.parcel_id = p.id;
COMMENT ON VIEW public_parcel_geometry IS
  'Hình học thửa công khai (chỉ thửa có trong shared.public_land_parcel); đọc dưới vai trò gddd_public_read.';

CREATE VIEW public_admin_unit WITH (security_barrier = true) AS
  SELECT code, name, level, parent_code, status, valid_from, valid_to, centroid, boundary
    FROM admin_unit;
COMMENT ON VIEW public_admin_unit IS
  'Ranh giới đơn vị hành chính mọi phiên bản (valid_from, valid_to); đọc dưới vai trò gddd_public_read.';

GRANT USAGE ON SCHEMA land_parcel TO gddd_public_read;
GRANT SELECT ON public_parcel_geometry, public_admin_unit TO gddd_public_read;

CALL common.transfer_schema_ownership('land_parcel');

-- >>>>>>>>>>>>>>>>>>>> nguồn: db/land_parcel/migrations/V005__integration_sync.sql

-- =============================================================================
-- Sàn giao dịch đất đai thành phố Cần Thơ — PostgreSQL 16 + PostGIS 3.4
-- db/land_parcel/migrations/V005__integration_sync.sql
--
-- Bảng của integration-gateway (đặt ở schema land_parcel, CẦN CHỐT:
-- T0.3-INTEGRATION-SCHEMA). Task T1.C5, từ báo cáo T1.7:
--
-- 1. sync_error_queue.ilis_parcel_id: mã thửa phía iLIS. Lỗi đồng bộ của thửa CHƯA có bản
--    sao trên sàn (parcel_id rỗng) trước đây gộp chung một bản ghi theo uq_sync_error_target
--    (mọi parcel_id rỗng COALESCE về cùng một giá trị), nên lệch của hai thửa khác nhau bị
--    đếm thành một. Chỉ mục duy nhất thêm ilis_parcel_id. integration-gateway ghi cột này cho
--    mọi lỗi của đầu nối ilis khi biết mã thửa phía iLIS, kể cả khi đã có parcel_id, để khoá
--    gộp ổn định. Mệnh đề ON CONFLICT của service phải liệt kê đúng năm biểu thức dưới.
-- 2. integration_webhook_receipt: biên nhận webhook vào (docs/04 mục 4.1 QT-W2, QT-W4;
--    docs/09 mục 9.11). UNIQUE (endpoint_code, webhook_ref) để lần đến trùng bị bỏ qua về
--    mặt nghiệp vụ; nội dung lưu jsonb ĐÃ CHE trước khi ghi (masking_applied = true), không
--    lưu dữ liệu cá nhân nguyên bản, cùng nguyên tắc với integration_call_log. Chỉ lưu
--    webhook đã xác minh (QT-W1: xác minh sai trả 401, ghi audit_log, không lưu nội dung).
--    CẦN CHỐT: T1.C5-INTEGRATION-PAYLOAD-STORE (docs/12 CC-124) — thời hạn giữ nội dung
--    payload_masked; cùng mục với vùng lưu riêng của integration_verbose_window.
--
-- Phụ thuộc: land_parcel V001, V003.
-- =============================================================================

SET search_path TO land_parcel, common, public;

-- 1. sync_error_queue ----------------------------------------------------------
ALTER TABLE sync_error_queue
  ADD COLUMN ilis_parcel_id text,
  ADD CONSTRAINT chk_seq_ilis_parcel_id CHECK (ilis_parcel_id IS NULL OR btrim(ilis_parcel_id) <> '');
COMMENT ON COLUMN sync_error_queue.ilis_parcel_id IS
  'Mã thửa phía iLIS (đầu nối ilis). Phân biệt lỗi của các thửa chưa có bản sao trên sàn.';

DROP INDEX uq_sync_error_target;
-- Gom các lần lặp cùng loại lỗi trên cùng đối tượng thành một bản ghi; thửa chưa có trên sàn
-- phân biệt bằng ilis_parcel_id.
CREATE UNIQUE INDEX uq_sync_error_target ON sync_error_queue (
  endpoint_code,
  error_code,
  COALESCE(parcel_id, '00000000-0000-0000-0000-000000000000'::uuid),
  COALESCE(payment_transaction_id, '00000000-0000-0000-0000-000000000000'::uuid),
  COALESCE(ilis_parcel_id, ''));

-- 2. integration_webhook_receipt --------------------------------------------------
CREATE TABLE integration_webhook_receipt (
  id                uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  endpoint_code     text NOT NULL REFERENCES integration_endpoint(code),
  webhook_ref       text NOT NULL,
  received_at       timestamptz NOT NULL DEFAULT now(),
  payload_masked    jsonb NOT NULL,
  masking_applied   boolean NOT NULL DEFAULT true,
  request_id        text,
  processed_at      timestamptz,
  process_error     text,
  created_at        timestamptz NOT NULL DEFAULT now(),
  updated_at        timestamptz NOT NULL DEFAULT now(),
  version           integer NOT NULL DEFAULT 1,
  CONSTRAINT chk_iwr_ref CHECK (btrim(webhook_ref) <> ''),
  CONSTRAINT chk_iwr_masking CHECK (masking_applied = true)
);
CREATE UNIQUE INDEX uq_webhook_receipt_ref ON integration_webhook_receipt (endpoint_code, webhook_ref);
CREATE INDEX idx_webhook_receipt_pending ON integration_webhook_receipt (received_at)
  WHERE processed_at IS NULL;
CREATE TRIGGER trg_set_updated_at BEFORE UPDATE ON integration_webhook_receipt
  FOR EACH ROW EXECUTE FUNCTION set_updated_at();
COMMENT ON TABLE integration_webhook_receipt IS
  'Biên nhận webhook vào đã xác minh (QT-W2, QT-W4). Nội dung đã che trước khi ghi.';
COMMENT ON COLUMN integration_webhook_receipt.webhook_ref IS
  'Tham chiếu duy nhất do hệ thống gửi cấp (mã giao dịch, mã thông báo). iLIS chưa có tài liệu: CẦN CHỐT CC-08.';

GRANT SELECT, INSERT, UPDATE ON integration_webhook_receipt TO svc_integration_gateway;

CALL common.transfer_schema_ownership('land_parcel');

-- >>>>>>>>>>>>>>>>>>>> nguồn: db/shared/migrations/V003__public_view_index.sql

-- =============================================================================
-- Sàn giao dịch đất đai thành phố Cần Thơ — PostgreSQL 16 + PostGIS 3.4
-- db/shared/migrations/V003__public_view_index.sql
--
-- Bỏ security_barrier ở view shared.public_land_parcel (task T1.C8, từ báo cáo T1.9b) để câu
-- truy vấn công khai nối theo id (geo-tile: public_parcel_geometry JOIN public_land_parcel
-- ON p.id = g.parcel_id) dùng được khoá chính land_parcel_pkey thay vì quét cả bảng.
--
-- Vì sao an toàn (đề xuất của tài liệu, phân tích đầy đủ ở db/README.md mục "View công khai
-- và security_barrier"):
--   - View không có WHERE, không nối bảng khác: không tự loại dòng nào. Dòng lộ ra do chính
--     sách hàng của shared.land_parcel quyết (FORCE ROW LEVEL SECURITY, p_land_parcel_public).
--   - PostgreSQL luôn chạy điều kiện của chính sách hàng trước mọi điều kiện không leakproof
--     của người gọi (security qual), có hay không có security_barrier ở view phía trên. Hàm
--     "rò rỉ" của người gọi (vd hàm tạm pg_temp RAISE NOTICE) chỉ nhận dòng chính sách cho
--     qua, và chỉ nhận cột của view.
--   - Không đổi danh sách cột (CẦN CHỐT: T1.C1-PUBLIC-COLUMNS giữ nguyên).
-- Luật giữ từ nay: view công khai nào tự lọc dòng bằng WHERE hoặc JOIN thì PHẢI giữ
-- security_barrier. Thêm WHERE vào view này thì phải bật lại security_barrier cùng lúc.
-- specs/kiem-thu-rang-buoc.sql T41 kiểm cả hai điều.
--
-- Phụ thuộc: shared V002.
-- =============================================================================

SET search_path TO shared, common, public;

ALTER VIEW public_land_parcel RESET (security_barrier);
COMMENT ON VIEW public_land_parcel IS
  'Cột thửa đất công khai cho tra cứu không đăng nhập; đọc dưới vai trò gddd_public_read. Không WHERE: '
  'dòng do chính sách hàng của shared.land_parcel lọc, nên không cần security_barrier (T1.C8). Thêm WHERE thì bật lại security_barrier.';

CALL common.transfer_schema_ownership('shared');

-- >>>>>>>>>>>>>>>>>>>> nguồn: db/land_parcel/migrations/V006__public_geo_bbox.sql

-- =============================================================================
-- Sàn giao dịch đất đai thành phố Cần Thơ — PostgreSQL 16 + PostGIS 3.4
-- db/land_parcel/migrations/V006__public_geo_bbox.sql
--
-- Đường công khai cho hình học dùng được chỉ mục GiST (task T1.C8, từ báo cáo T1.9b). T1.9b
-- đo dưới geo_tile_owner (enable_seqscan = off): điều kiện `geom && <khung tile>` không đẩy
-- được vào view có security_barrier vì toán tử && của PostGIS không leakproof, nên mỗi tile
-- quét cả bảng. Cách chọn (đề xuất của tài liệu; phân tích ở db/README.md mục "View công khai
-- và security_barrier"):
--
-- 1. public_admin_unit: BỎ security_barrier. View không WHERE, không JOIN, bảng nền
--    land_parcel.admin_unit không bật chính sách hàng: mọi dòng của bảng đều là dòng của view,
--    hàm rò rỉ của người gọi không thấy thêm được dòng nào, và chỉ nhận cột của view.
--
-- 2. public_parcel_geometry: GIỮ security_barrier. View tự lọc dòng bằng JOIN với
--    shared.public_land_parcel; bảng nền parcel_geometry KHÔNG có chính sách hàng. Bỏ barrier
--    thì điều kiện không leakproof của người gọi trên geom bị đẩy xuống lần quét
--    parcel_geometry, chạy trên cả hình học của thửa mà chính sách của shared.land_parcel che
--    (vai trò gddd_public_read tạo được hàm rò rỉ: mặc định PUBLIC có quyền TEMP trên cơ sở dữ
--    liệu, nên CREATE FUNCTION pg_temp.<hàm> làm được, plpgsql là ngôn ngữ tin cậy).
--    Thay vào đó thêm hàm public_parcel_geometry_in_bbox(bbox): SECURITY DEFINER, chủ
--    gddd_owner (chủ view), điều kiện && nằm TRONG câu truy vấn của hàm nên dùng
--    idx_parcel_geom; người gọi chỉ truyền một giá trị hình học, không đưa được hàm nào vào
--    trong. Dòng ra đúng bằng dòng view public_parcel_geometry cho thấy với cùng biến phiên
--    (nối shared.public_land_parcel, chính sách hàng của shared.land_parcel áp cho chủ hàm vì
--    FORCE); cột ra đúng ba cột của view (kiểu trả về là kiểu dòng của view).
--    Hàm KHÔNG cố định app.actor_kind: như view, kết quả theo biến phiên của người gọi
--    (geo-tile tự cố định app.* = public trong hàm MVT của nó).
--
-- Không có hàm cho ranh giới: sau bước 1, `boundary && <khung>` đẩy thẳng vào view và dùng
-- idx_admin_unit_boundary.
--
-- Phụ thuộc: land_parcel V004; shared V003 (public_land_parcel không còn security_barrier để
-- phép nối theo id trong hàm dùng land_parcel_pkey).
-- =============================================================================

SET search_path TO land_parcel, common, public;

-- 1. Ranh giới: view không lọc dòng -----------------------------------------------
ALTER VIEW public_admin_unit RESET (security_barrier);
COMMENT ON VIEW public_admin_unit IS
  'Ranh giới đơn vị hành chính mọi phiên bản (valid_from, valid_to); đọc dưới vai trò gddd_public_read. '
  'Không WHERE, bảng nền không có chính sách hàng: không cần security_barrier, && dùng idx_admin_unit_boundary (T1.C8).';

-- 2. Hình học thửa: giữ barrier ở view, thêm hàm theo khung --------------------------
COMMENT ON VIEW public_parcel_geometry IS
  'Hình học thửa công khai (chỉ thửa có trong shared.public_land_parcel); đọc dưới vai trò gddd_public_read. '
  'Giữ security_barrier (view tự lọc dòng bằng JOIN). Lọc theo khung dùng public_parcel_geometry_in_bbox (T1.C8).';

CREATE FUNCTION public_parcel_geometry_in_bbox(bbox geometry)
RETURNS SETOF land_parcel.public_parcel_geometry
LANGUAGE sql STABLE PARALLEL SAFE SECURITY DEFINER
SET search_path = pg_catalog, public
AS $fn$
  SELECT g.parcel_id, g.geom, g.centroid
    FROM land_parcel.parcel_geometry g
    JOIN shared.public_land_parcel p ON p.id = g.parcel_id
   WHERE g.geom && $1
$fn$;
COMMENT ON FUNCTION public_parcel_geometry_in_bbox(geometry) IS
  'Dòng của view public_parcel_geometry có geom giao khung bbox (EPSG:4326), dùng idx_parcel_geom. '
  'SECURITY DEFINER chủ gddd_owner; chính sách hàng của shared.land_parcel theo biến phiên của người gọi (T1.C8).';

REVOKE ALL ON FUNCTION public_parcel_geometry_in_bbox(geometry) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION public_parcel_geometry_in_bbox(geometry) TO gddd_public_read;

CALL common.transfer_schema_ownership('land_parcel');

-- >>>>>>>>>>>>>>>>>>>> nguồn: db/shared/migrations/V004__parcel_source_time.sql

-- =============================================================================
-- Sàn giao dịch đất đai thành phố Cần Thơ — PostgreSQL 16 + PostGIS 3.4
-- db/shared/migrations/V004__parcel_source_time.sql
--
-- Task T2.C1, từ báo cáo T1.6b. Cả hai thay đổi là ĐỀ XUẤT của tài liệu.
--
-- 1. Cột land_parcel.source_updated_at: thời điểm VNPT iLIS cập nhật bản ghi thửa. Căn cứ
--    docs/05 mục 5.11 nguyên tắc 4 ("mỗi bản ghi đồng bộ lưu source_updated_at và synced_at;
--    khi so sánh luôn so theo source_updated_at"). Nguồn giá trị: payload.source_updated_at của
--    sự kiện ilis.parcel_snapshot_synced. null khi iLIS không trả trường này (CC-08): bên áp
--    ảnh dữ liệu không được suy đoán thứ tự, không lấy synced_at thay.
--    Không thêm vào view công khai.
--
-- 2. View shared.public_land_parcel thêm cột planning_affected_area_m2 (cuối danh sách cột).
--    planning_status đã công khai; diện tích bị quy hoạch là thông tin quy hoạch cùng loại,
--    không phải dữ liệu cá nhân. Vẫn thuộc CẦN CHỐT: T1.C1-PUBLIC-COLUMNS (Văn phòng Đăng ký
--    đất đai thành phố trả lời danh sách cột công khai).
--    View vẫn không WHERE, không JOIN: không cần security_barrier (T1.C8, T41a kiểm).
--    CREATE OR REPLACE VIEW giữ quyền đã cấp và chủ sở hữu; tuỳ chọn view đặt lại theo câu lệnh
--    (không có security_barrier, đúng như shared V003).
--
-- Phụ thuộc: shared V003, land_parcel V006 (view public_parcel_geometry nối view này).
-- =============================================================================

SET search_path TO shared, common, public;

ALTER TABLE land_parcel ADD COLUMN IF NOT EXISTS source_updated_at timestamptz;
COMMENT ON COLUMN land_parcel.source_updated_at IS
  'Thời điểm VNPT iLIS cập nhật bản ghi (docs/05 mục 5.11 nguyên tắc 4); null khi iLIS không trả (CC-08). So thứ tự theo cột này, không theo synced_at.';

CREATE OR REPLACE VIEW public_land_parcel AS
  SELECT id, parcel_code, map_sheet_no, parcel_no, admin_unit_code, address_text,
         land_type_code, area_m2, term_type, planning_status, trade_status,
         planning_affected_area_m2
    FROM land_parcel;
COMMENT ON VIEW public_land_parcel IS
  'Cột thửa đất công khai cho tra cứu không đăng nhập; đọc dưới vai trò gddd_public_read. Không WHERE: '
  'dòng do chính sách hàng của shared.land_parcel lọc, nên không cần security_barrier (T1.C8). Thêm WHERE thì bật lại security_barrier. '
  'planning_affected_area_m2 thêm ở T2.C1 (CẦN CHỐT: T1.C1-PUBLIC-COLUMNS).';

CALL common.transfer_schema_ownership('shared');

-- >>>>>>>>>>>>>>>>>>>> nguồn: db/common/migrations/V003__cdc.sql

-- =============================================================================
-- Sàn giao dịch đất đai thành phố Cần Thơ — PostgreSQL 16 + PostGIS 3.4
-- db/common/migrations/V003__cdc.sql
--
-- Quyền đọc và publication cho Debezium (CDC sang Kafka; task T1.C5). Căn cứ: docs/02
-- ADR-004 (theo bản chốt: Debezium đọc WAL → Kafka → Data Lake → ClickHouse); docs/05 mục
-- 5.15 (pgoutput, bốn quy tắc cdc_*); docs/03 mục 14.1–14.2 (bảng nguồn của ClickHouse).
--
-- PHẢI CHẠY BẰNG SIÊU NGƯỜI DÙNG, sau mọi tệp V<n>__access.sql (cần đủ bảng và chủ sở hữu
-- gddd_owner). Chạy lại không lỗi.
--
-- Danh sách bảng là ĐỀ XUẤT của tài liệu: đúng các bảng nguồn docs/03 mục 14.1–14.2 nêu tên,
-- trừ bảng có số định danh hoặc dữ liệu nhân thân nguyên bản (quy tắc cdc_no_pii_topics:
-- citizen, case_party, parcel_owner...) và mọi outbox_event (docs/05 mục 5.15: theo dõi
-- outbox bằng CDC là phát sự kiện hai lần). audit_log, blockchain_anchor chưa đưa vào (quy
-- tắc cdc_audit_read_only cho phép nhưng chưa có bảng ClickHouse nào đọc).
-- CẦN CHỐT: T1.C5-CDC-TABLES — danh sách bảng theo dõi bằng CDC. Người trả lời: kiến trúc
-- trưởng cùng người phụ trách bảo vệ dữ liệu cá nhân (docs/12 CC-125).
--
-- Thêm bảng: thêm vào CẢ câu GRANT lẫn câu publication dưới đây, trong một migration mới.
-- =============================================================================

SET search_path TO common, public;

GRANT USAGE ON SCHEMA land_parcel, shared, "transaction", identity TO gddd_cdc;

GRANT SELECT ON
  shared.land_parcel, shared.transaction_case,
  land_parcel.admin_unit, land_parcel.admin_unit_mapping, land_parcel.land_type,
  land_parcel.parcel_restriction,
  identity.registry_branch_coverage,
  "transaction".case_state_history, "transaction".verification_check,
  "transaction".case_risk_flag, "transaction".case_assignment, "transaction".listing,
  "transaction".fee_item, "transaction".payment_transaction,
  "transaction".escrow_deposit, "transaction".escrow_movement
  TO gddd_cdc;

-- Debezium cấu hình publication.name = gddd_cdc_publication và publication.autocreate.mode =
-- disabled: gddd_cdc không là chủ bảng nên không tự tạo được publication.
DO $$
DECLARE
  tables text := 'shared.land_parcel, shared.transaction_case, '
    'land_parcel.admin_unit, land_parcel.admin_unit_mapping, land_parcel.land_type, '
    'land_parcel.parcel_restriction, identity.registry_branch_coverage, '
    '"transaction".case_state_history, "transaction".verification_check, '
    '"transaction".case_risk_flag, "transaction".case_assignment, "transaction".listing, '
    '"transaction".fee_item, "transaction".payment_transaction, '
    '"transaction".escrow_deposit, "transaction".escrow_movement';
BEGIN
  IF EXISTS (SELECT 1 FROM pg_publication WHERE pubname = 'gddd_cdc_publication') THEN
    EXECUTE 'ALTER PUBLICATION gddd_cdc_publication SET TABLE ' || tables;
  ELSE
    -- wal_level = logical là cấu hình của cụm (docs/10); thiếu thì PostgreSQL chỉ cảnh báo.
    EXECUTE 'CREATE PUBLICATION gddd_cdc_publication FOR TABLE ' || tables;
  END IF;
END;
$$;
ALTER PUBLICATION gddd_cdc_publication OWNER TO gddd_owner;

-- >>>>>>>>>>>>>>>>>>>> nguồn: db/common/migrations/V004__temp_privilege.sql

-- =============================================================================
-- Sàn giao dịch đất đai thành phố Cần Thơ — PostgreSQL 16 + PostGIS 3.4
-- db/common/migrations/V004__temp_privilege.sql
--
-- Thu quyền TEMP (tạo bảng tạm, schema pg_temp) của PUBLIC trên cơ sở dữ liệu hiện tại
-- (task T2.C1, mã QD-TEMP-01). Đề xuất của task T1.C8 (db/README.md mục "Thay đổi ở T1.C8"),
-- người điều hành dự án đồng ý ngày 12/12/2026 (docs/13 mục 13.2, bảng quyết định của người
-- điều hành dự án). Đây KHÔNG phải quyết định của chủ đầu tư.
--
-- Vì sao: mặc định PUBLIC có TEMP, nên mọi tài khoản (kể cả svc_land_parcel, svc_transaction
-- sau SET ROLE gddd_public_read) tạo được hàm pg_temp.<tên> bằng plpgsql để ghi lại mọi giá
-- trị nó nhận (hàm "rò rỉ" đưa vào điều kiện WHERE). Thu TEMP bớt một đường tạo hàm rò rỉ;
-- KHÔNG thay được security_barrier: luật "view công khai tự lọc dòng phải giữ barrier" giữ
-- nguyên (T41 kiểm cả hai).
--
-- Cấp lại TEMP cho ai: không ai. Đã tìm trong services/, services-go/, libs/, infra/ (CREATE
-- TEMP, CREATE TEMPORARY, pg_temp, ON COMMIT DROP): không có mã nào dùng bảng tạm. Service nào
-- về sau cần bảng tạm thì thêm migration mới GRANT TEMP đúng tài khoản đó, kèm lý do.
-- Siêu người dùng (công cụ di trú lần đầu, quản trị cụm) không bị ảnh hưởng.
--
-- Quyền trên cơ sở dữ liệu không đi theo bản sao lược đồ: dựng cơ sở dữ liệu mới (bản triển
-- khai tỉnh khác, M-22) phải chạy lại tệp này trên chính cơ sở dữ liệu đó; tên lấy bằng
-- current_database(), không viết cứng.
--
-- PHẢI CHẠY BẰNG SIÊU NGƯỜI DÙNG hoặc chủ cơ sở dữ liệu. Chạy lại không lỗi.
-- Phép thử: specs/kiem-thu-rang-buoc.sql T42 (và T41d dùng hàm rò rỉ do siêu người dùng tạo).
-- =============================================================================

DO $$
BEGIN
  EXECUTE format('REVOKE TEMPORARY ON DATABASE %I FROM PUBLIC', current_database());
END $$;

-- >>>>>>>>>>>>>>>>>>>> nguồn: db/common/migrations/V005__monthly_partitions.sql

-- =============================================================================
-- Sàn giao dịch đất đai thành phố Cần Thơ — PostgreSQL 16 + PostGIS 3.4
-- db/common/migrations/V005__monthly_partitions.sql
--
-- Task T2.C2 (gom "Cần sửa hợp đồng" của đợt 2a). ĐỀ XUẤT của tài liệu, không phải bản chốt.
--
-- Bốn bảng phân vùng theo tháng (blockchain.audit_log, notification.notification,
-- land_parcel.integration_call_log, "transaction".listing_view) chỉ có hai, ba phân vùng tạo sẵn
-- trong V001. Hết tháng cuối thì câu INSERT lỗi "no partition of relation found for row" và mất
-- ghi (với audit_log là mất nhật ký kiểm toán, trái ràng buộc 6). Cơ chế đề xuất:
--   1. Mỗi bảng có một phân vùng DEFAULT (tạo ở migration của schema sở hữu): dòng ngoài mọi
--      phân vùng tháng vẫn ghi được, không mất.
--   2. Hàm tạo phân vùng tháng ở đây, chạy dưới quyền gddd_owner (chủ bảng). Service sở hữu bảng
--      gọi hàm bọc của schema mình (ensure_<bảng>_partitions) theo lịch, mặc định tạo trước ba
--      tháng. Không dùng pg_partman: bảng 13.3 không có phần mở rộng này, ảnh postgis/postgis:16
--      không cài sẵn; nếu hạ tầng cài thì thay được mà không đổi tên phân vùng.
--   3. Phân vùng DEFAULT có dòng trong khoảng của tháng cần tạo thì PostgreSQL từ chối tạo
--      phân vùng đó (ràng buộc phân vùng của DEFAULT bị vi phạm). Hàm báo lỗi rõ, KHÔNG tự chuyển
--      dòng (audit_log bất biến, chuyển dòng cần xoá khỏi DEFAULT). Giám sát phải cảnh báo khi
--      DEFAULT có dòng: docs/10 mục "Phân vùng theo tháng".
--
-- Tên phân vùng giữ quy ước của V001: <bảng>_<yyyy>m<mm>; ranh giới tháng theo giờ
-- Asia/Ho_Chi_Minh (+07), giống các phân vùng tạo sẵn.
-- Hai hàm ở đây không cấp cho tài khoản ứng dụng nào: chỉ hàm bọc SECURITY DEFINER của từng
-- schema (chủ gddd_owner) gọi được.
-- Phụ thuộc: common V002 (vai trò gddd_owner, transfer_schema_ownership).
-- =============================================================================

SET search_path TO common, public;

CREATE OR REPLACE FUNCTION create_monthly_partition(p_parent regclass, p_month date)
RETURNS text
LANGUAGE plpgsql
SECURITY DEFINER
SET search_path = pg_catalog
AS $$
DECLARE
  v_schema name;
  v_table  name;
  v_name   text;
  v_from   timestamptz;
  v_to     timestamptz;
  v_first  date;
  v_next   date;
BEGIN
  IF p_parent IS NULL OR p_month IS NULL THEN
    RAISE EXCEPTION 'create_monthly_partition: thiếu bảng cha hoặc tháng';
  END IF;
  SELECT n.nspname, c.relname INTO v_schema, v_table
    FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace
   WHERE c.oid = p_parent AND c.relkind = 'p';
  IF NOT FOUND THEN
    RAISE EXCEPTION 'create_monthly_partition: % không phải bảng phân vùng', p_parent;
  END IF;

  -- Tính bằng ngày (không múi giờ) rồi mới gắn +07, để không phụ thuộc TimeZone của phiên.
  v_first := make_date(extract(year FROM p_month)::int, extract(month FROM p_month)::int, 1);
  v_next  := (v_first + interval '1 month')::date;
  v_from  := make_timestamptz(extract(year FROM v_first)::int, extract(month FROM v_first)::int, 1,
                              0, 0, 0, 'Asia/Ho_Chi_Minh');
  v_to    := make_timestamptz(extract(year FROM v_next)::int, extract(month FROM v_next)::int, 1,
                              0, 0, 0, 'Asia/Ho_Chi_Minh');
  v_name := v_table || '_' || to_char(p_month, 'YYYY"m"MM');

  IF EXISTS (SELECT 1 FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace
              WHERE n.nspname = v_schema AND c.relname = v_name) THEN
    RETURN NULL;  -- đã có
  END IF;

  BEGIN
    EXECUTE format('CREATE TABLE %I.%I PARTITION OF %I.%I FOR VALUES FROM (%L) TO (%L)',
                   v_schema, v_name, v_schema, v_table, v_from, v_to);
  EXCEPTION WHEN check_violation THEN
    RAISE EXCEPTION 'Phân vùng DEFAULT của %.% đang có dòng trong khoảng [%, %): không tạo được phân vùng %',
      v_schema, v_table, v_from, v_to, v_name
      USING ERRCODE = 'check_violation',
            HINT = 'Không tự chuyển dòng. Xử lý theo docs/10 mục "Phân vùng theo tháng" (người quản trị cụm, có biên bản).';
  END;
  RETURN v_name;
END;
$$;
COMMENT ON FUNCTION create_monthly_partition(regclass, date) IS
  'Tạo phân vùng tháng <bảng>_<yyyy>m<mm> (ranh giới +07). Trả tên phân vùng vừa tạo, NULL khi đã có. '
  'Lỗi check_violation khi DEFAULT có dòng trong khoảng (T2.C2, đề xuất).';

CREATE OR REPLACE FUNCTION ensure_monthly_partitions(p_parent regclass, p_months_ahead integer)
RETURNS integer
LANGUAGE plpgsql
SECURITY DEFINER
SET search_path = pg_catalog
AS $$
DECLARE
  v_month   date;
  v_created integer := 0;
  i         integer;
BEGIN
  IF p_months_ahead IS NULL OR p_months_ahead < 0 OR p_months_ahead > 24 THEN
    RAISE EXCEPTION 'ensure_monthly_partitions: p_months_ahead phải từ 0 đến 24, nhận %', p_months_ahead;
  END IF;
  v_month := date_trunc('month', (now() AT TIME ZONE 'Asia/Ho_Chi_Minh'))::date;
  FOR i IN 0 .. p_months_ahead LOOP
    IF common.create_monthly_partition(p_parent, (v_month + make_interval(months => i))::date) IS NOT NULL THEN
      v_created := v_created + 1;
    END IF;
  END LOOP;
  RETURN v_created;
END;
$$;
COMMENT ON FUNCTION ensure_monthly_partitions(regclass, integer) IS
  'Bảo đảm có phân vùng cho tháng hiện tại (giờ +07) và p_months_ahead tháng kế. Trả số phân vùng vừa tạo (T2.C2, đề xuất).';

REVOKE ALL ON FUNCTION create_monthly_partition(regclass, date) FROM PUBLIC;
REVOKE ALL ON FUNCTION ensure_monthly_partitions(regclass, integer) FROM PUBLIC;

CALL transfer_schema_ownership('common');

-- >>>>>>>>>>>>>>>>>>>> nguồn: db/identity/migrations/V003__officer_role_same_day.sql

-- =============================================================================
-- Sàn giao dịch đất đai thành phố Cần Thơ — PostgreSQL 16 + PostGIS 3.4
-- db/identity/migrations/V003__officer_role_same_day.sql
--
-- Task T2.C2, từ báo cáo T2.2. Sửa lỗi (CẦN CHỐT T2.2-OFFICER-ROLE-SAME-DAY trong identity-service).
--
-- chk_officer_role_validity đòi valid_to > valid_from. Vai trò gán rồi thu hồi trong cùng ngày
-- (gán nhầm) không đóng được: svc_identity không có DELETE trên officer_role (lịch sử gán vai trò
-- là dữ liệu kiểm toán), còn đặt valid_to = valid_from thì vi phạm CHECK. identity-service đang lùi
-- valid_from một ngày, làm sai lịch sử (vai trò như đã hiệu lực từ hôm qua).
-- Sửa: cho phép valid_to = valid_from. Khoảng [valid_from, valid_to) khi hai ngày bằng nhau là khoảng
-- rỗng: vai trò KHÔNG hiệu lực ngày nào, đúng với định nghĩa "đang hiệu lực" (valid_from <= hôm nay
-- và valid_to trống hoặc sau hôm nay, contracts/proto/gddd/identity/v1/access_service.proto). Dòng
-- vẫn giữ để biết ai đã gán và thu hồi.
-- Phụ thuộc: identity V002.
-- =============================================================================

SET search_path TO identity, common, public;

ALTER TABLE officer_role DROP CONSTRAINT chk_officer_role_validity;
ALTER TABLE officer_role ADD CONSTRAINT chk_officer_role_validity
  CHECK (valid_to IS NULL OR valid_to >= valid_from);
COMMENT ON CONSTRAINT chk_officer_role_validity ON officer_role IS
  'valid_to = valid_from là khoảng rỗng: gán rồi thu hồi trong cùng ngày, vai trò không hiệu lực ngày nào (T2.C2).';

-- >>>>>>>>>>>>>>>>>>>> nguồn: db/document/migrations/V003__version_head_withdraw.sql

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

-- >>>>>>>>>>>>>>>>>>>> nguồn: db/blockchain/migrations/V003__chain_seq_audit_ledger.sql

-- =============================================================================
-- Sàn giao dịch đất đai thành phố Cần Thơ — PostgreSQL 16 + PostGIS 3.4
-- db/blockchain/migrations/V003__chain_seq_audit_ledger.sql
--
-- Task T2.C2, từ báo cáo T2.3. Mục 1 sửa lỗi; mục 2–5 là ĐỀ XUẤT của tài liệu, không phải bản chốt.
--
-- 1. Sửa lỗi: transaction_hash_chain.seq (IDENTITY) được cấp khi PostgreSQL tính giá trị mặc định,
--    TRƯỚC trigger BEFORE INSERT, tức trước khi trigger lấy khoá khuyến nghị 761001. Hai giao dịch
--    đồng thời có thể nhận seq theo một thứ tự rồi nối chuỗi theo thứ tự ngược lại: mắt có seq nhỏ
--    hơn lại trỏ prev_chain_hash vào mắt có seq lớn hơn, bộ kiểm toàn vẹn duyệt theo seq báo vỡ chuỗi.
--    Sửa: trigger cấp lại seq bằng nextval() SAU khi lấy khoá. Giá trị cấp trước trigger bị bỏ, để
--    lại khoảng trống trong seq (như khi giao dịch rollback); thứ tự seq và thứ tự nối chuỗi trùng
--    nhau vì khoá giữ tới hết giao dịch. Bên gọi đang tự lấy khoá 761001 trước INSERT
--    (blockchain-service, store.chainLockKey) vẫn đúng: khoá khuyến nghị cùng giao dịch lấy lại được.
--    svc_blockchain cần USAGE trên sequence để trigger (chạy bằng quyền người gọi) gọi nextval();
--    quyền này chỉ cho phép tạo khoảng trống, không đặt lại được giá trị (setval cần UPDATE).
-- 2. audit_log thêm ledger_record_type, ledger_record_id: bản ghi kiểm toán mang ledger_record nào
--    (khi có), để tra hai chiều giữa nhật ký và chuỗi băm mà không phải đọc details. Rỗng cả hai
--    hoặc có cả hai. Bảng bất biến: chỉ đặt lúc INSERT.
-- 3. blockchain_anchor thêm dấu thời gian RFC 3161 mức lô (tsa_token, tsa_authority, tsa_timestamp)
--    cho merkle_root của lô, cùng ràng buộc như transaction_hash_chain.chk_thc_tsa.
-- 4. audit_log có phân vùng DEFAULT và hàm bọc ensure_audit_log_partitions (common V005).
-- 5. Chỉ mục anchor_record_link (record_type, record_id) báo cáo T2.3 đề nghị: ĐÃ CÓ từ V001
--    (idx_arl_record), không thêm.
-- Cột lưu mã xác minh (băm) KHÔNG thêm: CC-103 chưa chốt nguồn của mã xác minh.
-- Phụ thuộc: common V005, blockchain V002.
-- =============================================================================

SET search_path TO blockchain, common, public;

-- 1. Cấp seq sau khi lấy khoá -------------------------------------------------
CREATE OR REPLACE FUNCTION enforce_hash_chain_link() RETURNS trigger
LANGUAGE plpgsql
SET search_path = blockchain, common, public
AS $$
DECLARE
  last_chain_hash bytea;
BEGIN
  PERFORM pg_advisory_xact_lock(761001);
  -- seq cấp trước trigger có thể nhỏ hơn seq của giao dịch vừa nối xong: cấp lại sau khoá.
  NEW.seq := nextval(pg_get_serial_sequence('blockchain.transaction_hash_chain', 'seq'));
  SELECT chain_hash INTO last_chain_hash
    FROM transaction_hash_chain
    ORDER BY seq DESC
    LIMIT 1;
  NEW.prev_chain_hash := COALESCE(last_chain_hash,
    '\x0000000000000000000000000000000000000000000000000000000000000000'::bytea);
  NEW.chain_hash := sha256(NEW.prev_chain_hash || NEW.record_hash || int8send(NEW.seq));
  RETURN NEW;
END;
$$;
COMMENT ON FUNCTION enforce_hash_chain_link() IS
  'Nối chuỗi băm: lấy khoá khuyến nghị 761001, cấp seq bằng nextval() sau khoá (T2.C2), tính prev_chain_hash, chain_hash.';

DO $$
BEGIN
  EXECUTE format('GRANT USAGE ON SEQUENCE %s TO svc_blockchain',
                 pg_get_serial_sequence('blockchain.transaction_hash_chain', 'seq'));
END;
$$;

-- 2. audit_log: bản ghi sổ cái đi kèm ------------------------------------------
ALTER TABLE audit_log ADD COLUMN IF NOT EXISTS ledger_record_type ledger_record_type;
ALTER TABLE audit_log ADD COLUMN IF NOT EXISTS ledger_record_id uuid;
ALTER TABLE audit_log ADD CONSTRAINT chk_audit_ledger_record CHECK (
  (ledger_record_type IS NULL) = (ledger_record_id IS NULL));
COMMENT ON COLUMN audit_log.ledger_record_type IS
  'ledger_record.record_type của sự kiện audit.entry_recorded; rỗng khi hành động không thuộc loại bắt buộc ghi mốc (T2.C2).';
COMMENT ON COLUMN audit_log.ledger_record_id IS
  'ledger_record.record_id; cùng ledger_record_type trỏ tới transaction_hash_chain (record_type, record_id) (T2.C2).';
CREATE INDEX IF NOT EXISTS idx_audit_ledger_record ON audit_log (ledger_record_type, ledger_record_id)
  WHERE ledger_record_id IS NOT NULL;

-- 3. Dấu thời gian TSA mức lô ---------------------------------------------------
ALTER TABLE blockchain_anchor ADD COLUMN IF NOT EXISTS tsa_token bytea;
ALTER TABLE blockchain_anchor ADD COLUMN IF NOT EXISTS tsa_authority text;
ALTER TABLE blockchain_anchor ADD COLUMN IF NOT EXISTS tsa_timestamp timestamptz;
ALTER TABLE blockchain_anchor ADD CONSTRAINT chk_anchor_tsa CHECK (
  tsa_token IS NULL OR (tsa_authority IS NOT NULL AND tsa_timestamp IS NOT NULL));
COMMENT ON COLUMN blockchain_anchor.tsa_token IS
  'Token RFC 3161 (TimeStampToken, DER) trên merkle_root của lô; rỗng khi chưa đóng dấu được (T2.C2, đề xuất).';

-- 4. Phân vùng DEFAULT và hàm bọc ------------------------------------------------
CREATE TABLE audit_log_default PARTITION OF audit_log DEFAULT;
COMMENT ON TABLE audit_log_default IS
  'Phân vùng DEFAULT: nhận dòng ngoài mọi phân vùng tháng để không mất nhật ký. Phải rỗng khi vận hành bình thường (docs/10).';

CREATE OR REPLACE FUNCTION ensure_audit_log_partitions(p_months_ahead integer DEFAULT 3)
RETURNS integer
LANGUAGE sql
SECURITY DEFINER
SET search_path = pg_catalog
AS $$
  SELECT common.ensure_monthly_partitions('blockchain.audit_log'::regclass, p_months_ahead)
$$;
COMMENT ON FUNCTION ensure_audit_log_partitions(integer) IS
  'blockchain-service gọi định kỳ: tạo phân vùng tháng hiện tại và p_months_ahead tháng kế của audit_log (T2.C2).';
REVOKE ALL ON FUNCTION ensure_audit_log_partitions(integer) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION ensure_audit_log_partitions(integer) TO svc_blockchain;

CALL common.transfer_schema_ownership('blockchain');

-- >>>>>>>>>>>>>>>>>>>> nguồn: db/notification/migrations/V003__templates_dedup_partitions.sql

-- =============================================================================
-- Sàn giao dịch đất đai thành phố Cần Thơ — PostgreSQL 16 + PostGIS 3.4
-- db/notification/migrations/V003__templates_dedup_partitions.sql
--
-- Task T2.C2, từ báo cáo T2.4. Mục 2 sửa lỗi; mục 1, 3, 4 là ĐỀ XUẤT của tài liệu, không phải
-- bản chốt.
--
-- 1. Mẫu thông báo theo phiên bản do notification-service sở hữu (CẦN CHỐT T2.4-TEMPLATE-STORE,
--    CC-152): notification_template, notification_template_version. Lý do: /admin/templates/** định
--    tuyến tới notification-service (docs/04 mục 1.9) nhưng bảng mẫu ở schema document, svc_notification
--    không đọc được (ADR-001 hệ quả 1); và document_template_version chỉ có một cột body, thiếu tiêu
--    đề và bản ngắn cho SMS, Zalo. Quy tắc giữ như biểu mẫu (AC-006, AC-007, QT-TP2, QT-TP6): người
--    soạn không tự phát hành; mỗi mẫu tối đa một bản nháp mở; phiên bản đã phát hành không sửa nội
--    dung (trigger trg_ntv_content_frozen, chặt hơn document_template_version).
--    Ghi nhật ký phát hành vào content_publication_log: enum content_kind chưa có giá trị cho mẫu
--    thông báo; thêm giá trị là việc của CC-152 (không tự đặt).
-- 2. Sửa lỗi khử trùng: uq_notification_dedup là (dedup_key, created_at) vì khoá duy nhất của bảng
--    phân vùng phải chứa khoá phân vùng; hai lần nhận cùng sự kiện ở hai thời điểm khác nhau có
--    created_at khác nhau nên KHÔNG bị chặn. Bảng notification_dedup_key không phân vùng, khoá chính
--    là dedup_key; service ghi vào đây cùng giao dịch với dòng notification (INSERT ... ON CONFLICT
--    DO NOTHING, không có dòng thì bỏ qua). Không cấp DELETE: dọn khoá cũ đi theo chính sách lưu
--    trữ của notification (retention_due_item target_type notification), làm sau.
-- 3. notification.template_version_no: phiên bản mẫu đã dựng nội dung, để tái lập thông báo đã gửi
--    (ContentTemplateVersion, docs/04 mục 3.19). Rỗng với dòng tạo trước T2.C2.
-- 4. Phân vùng DEFAULT và hàm bọc ensure_notification_partitions (common V005).
-- Phụ thuộc: common V005, notification V002.
-- =============================================================================

SET search_path TO notification, common, public;

-- 1. Mẫu thông báo ---------------------------------------------------------------
-- 10.27 Mẫu thông báo. Đầu mục; nội dung ở notification_template_version.
CREATE TABLE notification_template (
  code                  text PRIMARY KEY,
  name                  text NOT NULL,
  topic                 text NOT NULL,
  channels              notification_channel[] NOT NULL DEFAULT '{in_app}',
  description           text,
  status                publishable_content_status NOT NULL DEFAULT 'draft',
  published_version_no  integer,
  published_at          timestamptz,
  created_at            timestamptz NOT NULL DEFAULT now(),
  updated_at            timestamptz NOT NULL DEFAULT now(),
  version               integer NOT NULL DEFAULT 1,
  CONSTRAINT chk_nt_code CHECK (code ~ '^[a-z][a-z0-9_]*$'),
  CONSTRAINT chk_nt_topic CHECK (topic IN ('case_state', 'supplement', 'financial', 'area_news')),
  CONSTRAINT chk_nt_channels CHECK (cardinality(channels) > 0),
  CONSTRAINT chk_nt_published CHECK (
    status <> 'published' OR (published_version_no IS NOT NULL AND published_at IS NOT NULL))
);
COMMENT ON TABLE notification_template IS
  'Mẫu thông báo do notification-service sở hữu (T2.C2, đề xuất; CC-152). Biểu mẫu hành chính vẫn ở document.document_template.';
CREATE TRIGGER trg_set_updated_at BEFORE UPDATE ON notification_template
  FOR EACH ROW EXECUTE FUNCTION set_updated_at();

-- 10.28 Phiên bản mẫu thông báo. title, body dùng cho in_app, email; short_body cho sms, zalo.
CREATE TABLE notification_template_version (
  id                      uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  template_code           text NOT NULL REFERENCES notification_template(code),
  version_no              integer NOT NULL,
  title                   text NOT NULL,
  body                    text NOT NULL,
  short_body              text,
  placeholders            text[] NOT NULL DEFAULT '{}',
  sample_data             jsonb NOT NULL DEFAULT '{}'::jsonb,
  status                  publishable_content_status NOT NULL DEFAULT 'draft',
  change_note             text,
  drafted_by_officer_id   uuid NOT NULL,  -- tham chiếu identity.officer(id), đồng bộ qua sự kiện, không khoá ngoại
  drafted_at              timestamptz NOT NULL DEFAULT now(),
  published_by_officer_id uuid,  -- tham chiếu identity.officer(id), đồng bộ qua sự kiện, không khoá ngoại
  published_at            timestamptz,
  effective_from          timestamptz,
  withdrawn_by_officer_id uuid,  -- tham chiếu identity.officer(id), đồng bộ qua sự kiện, không khoá ngoại
  withdrawn_at            timestamptz,
  withdraw_reason         text,
  created_at              timestamptz NOT NULL DEFAULT now(),
  updated_at              timestamptz NOT NULL DEFAULT now(),
  version                 integer NOT NULL DEFAULT 1,
  CONSTRAINT uq_ntv_version UNIQUE (template_code, version_no),
  CONSTRAINT chk_ntv_version_no CHECK (version_no >= 1),
  CONSTRAINT chk_ntv_title CHECK (btrim(title) <> ''),
  CONSTRAINT chk_ntv_body CHECK (btrim(body) <> ''),
  CONSTRAINT chk_ntv_short_body CHECK (short_body IS NULL OR btrim(short_body) <> ''),
  CONSTRAINT chk_ntv_no_self_publish CHECK (
    published_by_officer_id IS NULL
    OR published_by_officer_id <> drafted_by_officer_id),
  CONSTRAINT chk_ntv_published CHECK (
    status <> 'published'
    OR (published_by_officer_id IS NOT NULL AND published_at IS NOT NULL)),
  CONSTRAINT chk_ntv_withdrawn CHECK (
    status <> 'withdrawn'
    OR (withdrawn_by_officer_id IS NOT NULL AND withdrawn_at IS NOT NULL
        AND withdraw_reason IS NOT NULL AND btrim(withdraw_reason) <> ''))
);
CREATE UNIQUE INDEX uq_ntv_open_draft
  ON notification_template_version (template_code) WHERE status = 'draft';
CREATE TRIGGER trg_set_updated_at BEFORE UPDATE ON notification_template_version
  FOR EACH ROW EXECUTE FUNCTION set_updated_at();

-- Phiên bản đã rời trạng thái nháp: nội dung không đổi được (AC-007).
CREATE OR REPLACE FUNCTION guard_notification_template_version() RETURNS trigger
LANGUAGE plpgsql AS $$
BEGIN
  IF OLD.status <> 'draft'
     AND (NEW.title IS DISTINCT FROM OLD.title
          OR NEW.body IS DISTINCT FROM OLD.body
          OR NEW.short_body IS DISTINCT FROM OLD.short_body
          OR NEW.placeholders IS DISTINCT FROM OLD.placeholders
          OR NEW.version_no IS DISTINCT FROM OLD.version_no
          OR NEW.template_code IS DISTINCT FROM OLD.template_code) THEN
    RAISE EXCEPTION 'Phiên bản mẫu %@v% đã phát hành hoặc thu hồi: không sửa nội dung, tạo bản nháp mới',
      OLD.template_code, OLD.version_no USING ERRCODE = 'check_violation';
  END IF;
  IF OLD.status = 'withdrawn' AND NEW.status <> 'withdrawn' THEN
    RAISE EXCEPTION 'Phiên bản mẫu %@v% đã thu hồi: không phát hành lại', OLD.template_code, OLD.version_no
      USING ERRCODE = 'check_violation';
  END IF;
  RETURN NEW;
END;
$$;
CREATE TRIGGER trg_ntv_content_frozen BEFORE UPDATE ON notification_template_version
  FOR EACH ROW EXECUTE FUNCTION guard_notification_template_version();

-- 2. Khoá khử trùng không phân vùng ---------------------------------------------
-- 10.29 Khoá khử trùng thông báo.
CREATE TABLE notification_dedup_key (
  dedup_key                 text PRIMARY KEY,
  notification_id           uuid NOT NULL,
  notification_created_at   timestamptz NOT NULL,
  created_at                timestamptz NOT NULL DEFAULT now(),
  CONSTRAINT chk_ndk_key CHECK (btrim(dedup_key) <> '')
);
COMMENT ON TABLE notification_dedup_key IS
  'Khoá khử trùng của notification, không phân vùng: một dedup_key sinh tối đa một thông báo dù sự kiện giao lại lúc nào (T2.C2).';
COMMENT ON COLUMN notification_dedup_key.notification_id IS
  'notification.id; cùng notification_created_at là khoá chính của dòng notification (bảng phân vùng, không khoá ngoại).';
CREATE INDEX idx_ndk_created ON notification_dedup_key (created_at);

-- 3. Phiên bản mẫu đã dựng --------------------------------------------------------
ALTER TABLE notification ADD COLUMN IF NOT EXISTS template_version_no integer;
ALTER TABLE notification ADD CONSTRAINT chk_notif_template_version CHECK (
  template_version_no IS NULL OR template_version_no >= 1);
COMMENT ON COLUMN notification.template_version_no IS
  'Phiên bản mẫu (notification_template_version.version_no) đã dựng title, body; rỗng với dòng trước T2.C2.';

-- 4. Phân vùng DEFAULT và hàm bọc --------------------------------------------------
CREATE TABLE notification_default PARTITION OF notification DEFAULT;
COMMENT ON TABLE notification_default IS
  'Phân vùng DEFAULT: nhận dòng ngoài mọi phân vùng tháng. Phải rỗng khi vận hành bình thường (docs/10).';

CREATE OR REPLACE FUNCTION ensure_notification_partitions(p_months_ahead integer DEFAULT 3)
RETURNS integer
LANGUAGE sql
SECURITY DEFINER
SET search_path = pg_catalog
AS $$
  SELECT common.ensure_monthly_partitions('notification.notification'::regclass, p_months_ahead)
$$;
COMMENT ON FUNCTION ensure_notification_partitions(integer) IS
  'notification-service gọi định kỳ: tạo phân vùng tháng hiện tại và p_months_ahead tháng kế (T2.C2).';
REVOKE ALL ON FUNCTION ensure_notification_partitions(integer) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION ensure_notification_partitions(integer) TO svc_notification;

-- Quyền ---------------------------------------------------------------------------
GRANT SELECT, INSERT, UPDATE ON notification_template, notification_template_version TO svc_notification;
GRANT SELECT, INSERT ON notification_dedup_key TO svc_notification;

CALL common.transfer_schema_ownership('notification');

-- >>>>>>>>>>>>>>>>>>>> nguồn: db/land_parcel/migrations/V007__call_log_partitions.sql

-- =============================================================================
-- Sàn giao dịch đất đai thành phố Cần Thơ — PostgreSQL 16 + PostGIS 3.4
-- db/land_parcel/migrations/V007__call_log_partitions.sql
--
-- Task T2.C2. ĐỀ XUẤT của tài liệu, không phải bản chốt. integration_call_log (bảng của
-- integration-gateway trong schema land_parcel) có phân vùng DEFAULT để không mất nhật ký kết nối
-- khi chưa có phân vùng tháng, và hàm bọc ensure_integration_call_log_partitions để
-- integration-gateway tạo trước phân vùng tháng theo lịch. Cơ chế chung: common V005,
-- docs/10 mục "Phân vùng theo tháng".
-- Phụ thuộc: common V005, land_parcel V003.
-- =============================================================================

SET search_path TO land_parcel, common, public;

CREATE TABLE integration_call_log_default PARTITION OF integration_call_log DEFAULT;
COMMENT ON TABLE integration_call_log_default IS
  'Phân vùng DEFAULT: nhận dòng ngoài mọi phân vùng tháng. Phải rỗng khi vận hành bình thường (docs/10).';

CREATE OR REPLACE FUNCTION ensure_integration_call_log_partitions(p_months_ahead integer DEFAULT 3)
RETURNS integer
LANGUAGE sql
SECURITY DEFINER
SET search_path = pg_catalog
AS $$
  SELECT common.ensure_monthly_partitions('land_parcel.integration_call_log'::regclass, p_months_ahead)
$$;
COMMENT ON FUNCTION ensure_integration_call_log_partitions(integer) IS
  'integration-gateway gọi định kỳ: tạo phân vùng tháng hiện tại và p_months_ahead tháng kế (T2.C2).';
REVOKE ALL ON FUNCTION ensure_integration_call_log_partitions(integer) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION ensure_integration_call_log_partitions(integer) TO svc_integration_gateway;

CALL common.transfer_schema_ownership('land_parcel');

-- >>>>>>>>>>>>>>>>>>>> nguồn: db/transaction/migrations/V003__listing_view_partitions.sql

-- =============================================================================
-- Sàn giao dịch đất đai thành phố Cần Thơ — PostgreSQL 16 + PostGIS 3.4
-- db/transaction/migrations/V003__listing_view_partitions.sql
--
-- Task T2.C2. ĐỀ XUẤT của tài liệu, không phải bản chốt. listing_view có phân vùng DEFAULT để
-- không mất lượt xem khi chưa có phân vùng tháng, và hàm bọc ensure_listing_view_partitions để
-- transaction-service tạo trước phân vùng tháng theo lịch. Cơ chế chung: common V005,
-- docs/10 mục "Phân vùng theo tháng".
-- Phụ thuộc: common V005, transaction V002.
-- =============================================================================

SET search_path TO "transaction", common, public;

CREATE TABLE listing_view_default PARTITION OF listing_view DEFAULT;
COMMENT ON TABLE listing_view_default IS
  'Phân vùng DEFAULT: nhận dòng ngoài mọi phân vùng tháng. Phải rỗng khi vận hành bình thường (docs/10).';

CREATE OR REPLACE FUNCTION ensure_listing_view_partitions(p_months_ahead integer DEFAULT 3)
RETURNS integer
LANGUAGE sql
SECURITY DEFINER
SET search_path = pg_catalog
AS $$
  SELECT common.ensure_monthly_partitions('"transaction".listing_view'::regclass, p_months_ahead)
$$;
COMMENT ON FUNCTION ensure_listing_view_partitions(integer) IS
  'transaction-service gọi định kỳ: tạo phân vùng tháng hiện tại và p_months_ahead tháng kế (T2.C2).';
REVOKE ALL ON FUNCTION ensure_listing_view_partitions(integer) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION ensure_listing_view_partitions(integer) TO svc_transaction;

CALL common.transfer_schema_ownership('transaction');

-- >>>>>>>>>>>>>>>>>>>> nguồn: db/land_parcel/migrations/V008__sync_error_scope.sql

-- =============================================================================
-- Sàn giao dịch đất đai thành phố Cần Thơ — PostgreSQL 16 + PostGIS 3.4
-- db/land_parcel/migrations/V008__sync_error_scope.sql
--
-- Task T2.C2, từ báo cáo T2.10 (CẦN CHỐT T2.10-SYNC-ERROR-SCOPE). ĐỀ XUẤT của tài liệu, không phải
-- bản chốt; phần chính sách hàng thực thi ràng buộc 9 và 10 (CLAUDE.md) đã chốt.
--
-- sync_error_queue chứa giá trị theo sàn và theo iLIS, gồm tên chủ sử dụng (dữ liệu cá nhân), nhưng
-- không có cột địa bàn và chưa bật row level security: phạm vi phường xã chỉ lọc ở lớp 1 của
-- integration-gateway, đọc từ platform_value (jsonb). Sửa:
--   1. Cột admin_unit_code (nơi có thửa đất, AC-001) và admin_unit_candidate_codes (lỗi
--      e_addr_unresolved: mọi đơn vị ứng viên, AC-002). Rỗng khi chưa biết (thửa chưa có trên sàn):
--      chỉ cán bộ có phạm vi toàn thành phố thấy. integration-gateway ghi hai cột khi phát hiện
--      lệch; dòng đã có lấy từ platform_value.admin_unit_code, platform_value.candidate_admin_unit_codes
--      (khoá T2.10 đang ghi).
--   2. ENABLE và FORCE ROW LEVEL SECURITY, hai chính sách:
--      p_sync_error_scope   cán bộ theo phạm vi qua common.app_case_unit_in_scope (loại phiên mang
--                           system_admin, ràng buộc 9; địa bàn tạm như hồ sơ, AC-002);
--      p_sync_error_system  tiến trình nền của service (app.actor_kind = system): bộ đồng bộ, bộ đối
--                           soát, bộ tiêu thụ khoá thửa của integration-gateway và tiến trình nền của
--                           land-parcel-service ghi, đọc không theo địa bàn. Phiên system không đặt
--                           app.city_wide (integration-gateway đặt off) nên không dựa vào
--                           app_case_unit_in_scope được.
--   Quyền không đổi: svc_integration_gateway S I U, svc_land_parcel S (V003).
-- Phụ thuộc: common V002, land_parcel V005.
-- =============================================================================

SET search_path TO land_parcel, common, public;

ALTER TABLE sync_error_queue ADD COLUMN IF NOT EXISTS admin_unit_code text;  -- tham chiếu land_parcel.admin_unit(code), không khoá ngoại để không chặn ghi lỗi đồng bộ
ALTER TABLE sync_error_queue ADD COLUMN IF NOT EXISTS admin_unit_candidate_codes text[] NOT NULL DEFAULT '{}';
COMMENT ON COLUMN sync_error_queue.admin_unit_code IS
  'Phường, xã của thửa (AC-001); rỗng khi chưa biết, khi đó chỉ cán bộ toàn thành phố thấy (T2.C2).';
COMMENT ON COLUMN sync_error_queue.admin_unit_candidate_codes IS
  'Đơn vị ứng viên khi địa chỉ cũ chưa giải được (e_addr_unresolved, AC-002): cán bộ của mọi đơn vị ứng viên đều thấy (T2.C2).';

UPDATE sync_error_queue
   SET admin_unit_code = nullif(btrim(platform_value->>'admin_unit_code'), '')
 WHERE admin_unit_code IS NULL AND platform_value ? 'admin_unit_code';
UPDATE sync_error_queue
   SET admin_unit_candidate_codes = ARRAY(SELECT jsonb_array_elements_text(platform_value->'candidate_admin_unit_codes'))
 WHERE cardinality(admin_unit_candidate_codes) = 0
   AND jsonb_typeof(platform_value->'candidate_admin_unit_codes') = 'array';

CREATE INDEX IF NOT EXISTS idx_sync_error_unit ON sync_error_queue (admin_unit_code, status);

ALTER TABLE sync_error_queue ENABLE ROW LEVEL SECURITY;
ALTER TABLE sync_error_queue FORCE ROW LEVEL SECURITY;

CREATE POLICY p_sync_error_scope ON sync_error_queue
  USING (common.app_case_unit_in_scope(admin_unit_code,
                                       cardinality(admin_unit_candidate_codes) > 0,
                                       admin_unit_candidate_codes))
  WITH CHECK (common.app_case_unit_in_scope(admin_unit_code,
                                            cardinality(admin_unit_candidate_codes) > 0,
                                            admin_unit_candidate_codes));

CREATE POLICY p_sync_error_system ON sync_error_queue
  USING (common.app_actor_kind() = 'system')
  WITH CHECK (common.app_actor_kind() = 'system');

-- >>>>>>>>>>>>>>>>>>>> nguồn: db/transaction/migrations/V004__anchor_immediate_restriction.sql

-- =============================================================================
-- Sàn giao dịch đất đai thành phố Cần Thơ — PostgreSQL 16 + PostGIS 3.4
-- db/transaction/migrations/V004__anchor_immediate_restriction.sql
--
-- Task T2.C2, từ báo cáo T2.7 (CẦN CHỐT T2.7-RESTRICTION-ANCHOR-MODE). docs/04 QT-R5 đòi ghi nhận
-- văn bản ngăn chặn ghi mốc NGAY (anchor_mode immediate), nhưng giá trị mặc định của khoá
-- anchor_immediate chỉ có ba quyết định pháp lý. Sửa:
--   1. Thêm restriction_add vào giá trị (theo QT-R5) và vào tập tối thiểu mà trigger
--      guard_system_setting giữ: từ nay không bớt được restriction_add, như ba loại trước.
--   2. Thêm restriction_remove vào giá trị: ĐỀ XUẤT của tài liệu (gỡ chặn mở lại khả năng giao dịch
--      của thửa, cùng mức hệ quả với ghi nhận). Chưa đưa vào tập tối thiểu: CẦN CHỐT CC-160.
-- Đây là thêm loại vào lớp tức thời, không phải cờ bật tắt ghi mốc: mọi loại vẫn được ghi mốc, chỉ
-- khác ghi ngay hay theo lô (CLAUDE.md ràng buộc 6).
-- Phụ thuộc: transaction V001.
-- =============================================================================

SET search_path TO transaction, common, public;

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
  -- Tập tối thiểu: ba quyết định pháp lý (ràng buộc 6) cộng restriction_add (QT-R5, T2.C2).
  IF NEW.key = 'anchor_immediate'
     AND NOT (jsonb_typeof(NEW.value) = 'array'
              AND NEW.value @> '["case_approval", "case_rejection", "legal_data_change", "restriction_add"]'::jsonb) THEN
    RAISE EXCEPTION
      'system_setting anchor_immediate phai chua du case_approval, case_rejection, legal_data_change, restriction_add: chi duoc them loai, khong duoc bot (CLAUDE.md rang buoc 6, QT-R5)'
      USING ERRCODE = 'check_violation';
  END IF;
  RETURN NEW;
END;
$$;

-- Thêm hai loại vào giá trị hiện hành, giữ mọi loại đã có (kể cả loại cấu hình đã thêm).
WITH cur AS (
  SELECT value AS old_value FROM system_setting WHERE key = 'anchor_immediate'
), upd AS (
  UPDATE system_setting s
     SET value = (SELECT jsonb_agg(DISTINCT e ORDER BY e)
                    FROM jsonb_array_elements_text(s.value || '["restriction_add","restriction_remove"]'::jsonb) AS e)
   WHERE s.key = 'anchor_immediate'
     AND NOT s.value @> '["restriction_add","restriction_remove"]'::jsonb
  RETURNING s.value AS new_value
)
INSERT INTO system_setting_history (setting_key, old_value, new_value, change_note, changed_by_label)
SELECT 'anchor_immediate', cur.old_value, upd.new_value,
       'Migration transaction V004 (T2.C2): thêm restriction_add theo QT-R5 và restriction_remove (đề xuất, CC-160).',
       'migration'
  FROM cur, upd;

-- >>>>>>>>>>>>>>>>>>>> nguồn: db/transaction/migrations/V005__reject_template_checks.sql

-- =============================================================================
-- Sàn giao dịch đất đai thành phố Cần Thơ — PostgreSQL 16 + PostGIS 3.4
-- db/transaction/migrations/V005__reject_template_checks.sql
--
-- Task T2.C3, gom "Cần sửa hợp đồng" của T2.6, T2.9. Bốn thay đổi (mục 1 gồm cả giá trị
-- action_code 'note' cho ghi chú của cán bộ), đều là ĐỀ XUẤT của tài liệu
-- (không phải bản chốt của chủ đầu tư), trừ mục 1 là thực thi ràng buộc đã chốt:
--
--   1. CLAUDE.md ràng buộc 7 (đã chốt): từ chối hồ sơ chỉ theo lý do mẫu kèm căn cứ pháp lý, không
--      cho nhập lý do tự do. Thân POST /admin/cases/{id}/reject bỏ reason_text (task T2.C3, báo cáo
--      T2.9); ở đây chặn luôn tầng CSDL: dòng case_state_history có action_code = 'reject' không được
--      có reason_text. Áp cho cả lãnh đạo từ chối ở bước duyệt hai cấp (cùng action_code 'reject').
--   2. BR-015 (docs/01 mục 6.2): mỗi lần kiểm điều kiện sinh một bản ghi verification_check mới, không
--      ghi đè. uq_verification_check (case_id, condition_code, is_preliminary) buộc ghi đè (báo cáo
--      T2.6). Thay bằng: cột superseded_at, superseded_by; chỉ mục duy nhất một phần trên bản ghi
--      hiện hành (superseded_at IS NULL); trigger chỉ cho UPDATE đặt superseded_at, superseded_by một
--      lần, không sửa nội dung, không xoá.
--   3. Kiểm bổ sung thứ năm "không bị hạn chế quyền" (docs/04 mục 3.7, QT-V55-2): enum riêng
--      supplementary_check_code và bảng riêng supplementary_check, KHÔNG thêm giá trị thứ năm vào
--      verification_condition_code (Điều 55 đúng 4 khoản, CLAUDE.md). Cùng quy tắc BR-015.
--      Kiểm bổ sung chặn hay chỉ cảnh báo: CẦN CHỐT CC-167.
-- Phụ thuộc: transaction V001, V002.
-- =============================================================================

SET search_path TO "transaction", common, public;

-- -----------------------------------------------------------------------------
-- 1. Từ chối không có lý do tự do
-- -----------------------------------------------------------------------------

ALTER TABLE case_state_history
  ADD CONSTRAINT chk_csh_reject_no_free_text CHECK (action_code <> 'reject' OR reason_text IS NULL);
COMMENT ON CONSTRAINT chk_csh_reject_no_free_text ON case_state_history IS
  'CLAUDE.md rang buoc 7: tu choi chi theo ly do mau (reject_reason_code) kem can cu phap ly, khong ly do tu do (T2.C3).';

-- Ghi chú của cán bộ (POST /admin/cases/{id}/notes, case.internal_note): một dòng case_state_history
-- action_code = 'note', from_state = to_state, không đổi trạng thái hồ sơ. chk_csh_action thay bằng chk_csh_action_code (đổi tên để bản gộp chỉ có một định nghĩa hiện hành của tập giá trị). Trước đây chk_csh_action
-- không có giá trị nào cho ghi chú (báo cáo T2.9, CẦN CHỐT T2.9-NOTE-BODY). Đề xuất của tài liệu.
ALTER TABLE case_state_history DROP CONSTRAINT chk_csh_action;
ALTER TABLE case_state_history ADD CONSTRAINT chk_csh_action_code CHECK (action_code IN
    ('submit', 'receive', 'assign', 'approve', 'reject', 'request_supplement',
     'fulfil_supplement', 'suspend', 'resume', 'return', 'cancel', 'publish',
     'deposit', 'notarize', 'register', 'complete', 'leader_approve', 'data_edit', 'note'));
ALTER TABLE case_state_history
  ADD CONSTRAINT chk_csh_note CHECK (action_code <> 'note'
    OR (from_state = to_state AND reason_text IS NOT NULL AND length(btrim(reason_text)) > 0
        AND (NOT is_internal_note OR NOT visible_to_citizen)));

-- -----------------------------------------------------------------------------
-- 2. verification_check: chỉ thêm, không ghi đè (BR-015)
-- -----------------------------------------------------------------------------

ALTER TABLE verification_check DROP CONSTRAINT uq_verification_check;
ALTER TABLE verification_check
  ADD COLUMN superseded_at timestamptz,
  ADD COLUMN superseded_by uuid REFERENCES verification_check(id) DEFERRABLE INITIALLY DEFERRED,
  ADD CONSTRAINT chk_verification_superseded CHECK ((superseded_at IS NULL) = (superseded_by IS NULL)),
  ADD CONSTRAINT chk_verification_not_self CHECK (superseded_by IS DISTINCT FROM id);
COMMENT ON COLUMN verification_check.superseded_at IS
  'Thoi diem ban ghi bi thay boi lan kiem moi (BR-015). NULL la ban ghi hien hanh.';
-- Mỗi điều kiện có đúng một bản ghi hiện hành cho mỗi loại (sơ bộ, chính thức).
CREATE UNIQUE INDEX uq_verification_check_current
  ON verification_check (case_id, condition_code, is_preliminary) WHERE superseded_at IS NULL;

-- Hàm chung cho hai bảng kiểm: UPDATE chỉ được đặt superseded_at, superseded_by từ NULL sang có giá
-- trị (cùng lúc set_updated_at đổi updated_at, service tăng version); mọi cột khác giữ nguyên.
CREATE OR REPLACE FUNCTION guard_check_append_only() RETURNS trigger
LANGUAGE plpgsql AS $$
DECLARE
  movable CONSTANT text[] := ARRAY['superseded_at', 'superseded_by', 'updated_at', 'version'];
BEGIN
  IF TG_OP = 'DELETE' THEN
    RAISE EXCEPTION '%: khong duoc xoa ban ghi kiem (BR-015)', TG_TABLE_NAME
      USING ERRCODE = 'restrict_violation';
  END IF;
  IF OLD.superseded_at IS NOT NULL THEN
    RAISE EXCEPTION '% %: ban ghi da bi thay, khong sua duoc (BR-015)', TG_TABLE_NAME, OLD.id
      USING ERRCODE = 'restrict_violation';
  END IF;
  IF NEW.superseded_at IS NULL THEN
    RAISE EXCEPTION '% %: chi duoc dat superseded_at, superseded_by; ket qua moi phai la ban ghi moi (BR-015)',
      TG_TABLE_NAME, OLD.id
      USING ERRCODE = 'restrict_violation';
  END IF;
  IF (to_jsonb(NEW) - movable) IS DISTINCT FROM (to_jsonb(OLD) - movable) THEN
    RAISE EXCEPTION '% %: khong duoc sua noi dung ban ghi kiem (BR-015)', TG_TABLE_NAME, OLD.id
      USING ERRCODE = 'restrict_violation';
  END IF;
  RETURN NEW;
END;
$$;
CREATE TRIGGER trg_verification_check_append_only
  BEFORE UPDATE OR DELETE ON verification_check
  FOR EACH ROW EXECUTE FUNCTION guard_check_append_only();

-- -----------------------------------------------------------------------------
-- 3. Kiểm bổ sung thứ năm, tách khỏi Điều 55
-- -----------------------------------------------------------------------------

-- Đúng một giá trị. Không gộp vào verification_condition_code.
CREATE TYPE supplementary_check_code AS ENUM ('no_right_restriction');

CREATE TABLE supplementary_check (
  id                        uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  case_id                   uuid NOT NULL REFERENCES shared.transaction_case(id),
  check_code                supplementary_check_code NOT NULL,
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
  superseded_at             timestamptz,
  superseded_by             uuid REFERENCES supplementary_check(id) DEFERRABLE INITIALLY DEFERRED,
  created_at                timestamptz NOT NULL DEFAULT now(),
  updated_at                timestamptz NOT NULL DEFAULT now(),
  version                   integer NOT NULL DEFAULT 1,
  CONSTRAINT chk_supplementary_official CHECK (is_preliminary = true OR checked_by IS NOT NULL),
  CONSTRAINT chk_supplementary_superseded CHECK ((superseded_at IS NULL) = (superseded_by IS NULL)),
  CONSTRAINT chk_supplementary_not_self CHECK (superseded_by IS DISTINCT FROM id),
  -- QT-V55-3: căn cứ của kiểm bổ sung không viện dẫn một khoản nào của Điều 55.
  CONSTRAINT chk_supplementary_not_article55 CHECK (
    legal_clause !~* 'kho[aả]n[[:space:]]+[0-9]+[[:space:]]+(đ|d)i[eềê]u[[:space:]]+55')
);
COMMENT ON TABLE supplementary_check IS
  'Kiem bo sung ngoai Dieu 55 (khong bi han che quyen, Luat Dat dai 2024). Khong cong vao passed_count (QT-V55-1, QT-V55-2). Chi them, khong ghi de (BR-015).';
CREATE UNIQUE INDEX uq_supplementary_check_current
  ON supplementary_check (case_id, check_code, is_preliminary) WHERE superseded_at IS NULL;
CREATE INDEX idx_supplementary_case ON supplementary_check (case_id, check_code);
CREATE TRIGGER trg_set_updated_at BEFORE UPDATE ON supplementary_check
  FOR EACH ROW EXECUTE FUNCTION set_updated_at();
CREATE TRIGGER trg_supplementary_check_append_only
  BEFORE UPDATE OR DELETE ON supplementary_check
  FOR EACH ROW EXECUTE FUNCTION guard_check_append_only();

GRANT SELECT, INSERT, UPDATE ON supplementary_check TO svc_transaction;
ALTER TABLE supplementary_check ENABLE ROW LEVEL SECURITY;
ALTER TABLE supplementary_check FORCE ROW LEVEL SECURITY;
CREATE POLICY p_supplementary_check_case ON supplementary_check
  USING (EXISTS (SELECT 1 FROM shared.transaction_case c WHERE c.id = supplementary_check.case_id))
  WITH CHECK (EXISTS (SELECT 1 FROM shared.transaction_case c WHERE c.id = supplementary_check.case_id));

CALL common.transfer_schema_ownership('transaction');

-- >>>>>>>>>>>>>>>>>>>> nguồn: db/identity/migrations/V004__access_review.sql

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

-- >>>>>>>>>>>>>>>>>>>> nguồn: db/blockchain/migrations/V004__security_alert_review.sql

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

-- >>>>>>>>>>>>>>>>>>>> nguồn: db/notification/migrations/V004__account_security_topic.sql

-- =============================================================================
-- Sàn giao dịch đất đai thành phố Cần Thơ — PostgreSQL 16 + PostGIS 3.4
-- db/notification/migrations/V004__account_security_topic.sql
--
-- Task T2.C3, từ báo cáo T2.4b. ĐỀ XUẤT của tài liệu, không phải bản chốt.
--
-- Chủ đề account_security cho thông báo an ninh tài khoản (phiên bị người khác thu hồi, QT-SS8;
--    nhận security.session_revoked). Thêm vào chk_notif_topic và chk_nt_topic. Chủ đề này không có
--    trong notification_topics mà công dân bật tắt (identity): thông báo an ninh tài khoản không tắt
--    được.
-- Không đổi content_kind: phát hành, thu hồi mẫu thông báo ghi audit_log nhóm config_change (docs/09
-- mục 9.5, nhóm Cấu hình: "mẫu thông báo"), không ghi content_publication_log, tới khi chốt CC-152 (nơi
-- phục vụ biểu mẫu). Ghi chú phát hành (PublishRequest.publish_note) chỉ lưu trong audit_log.details của
-- thao tác phát hành, không thêm cột (báo cáo T2.4b).
-- Phụ thuộc: notification V001, V003.
-- =============================================================================

SET search_path TO notification, common, public;

ALTER TABLE notification DROP CONSTRAINT chk_notif_topic;
ALTER TABLE notification ADD CONSTRAINT chk_notif_topic CHECK (topic IN
    ('case_state', 'supplement', 'financial', 'area_news', 'account_security'));

ALTER TABLE notification_template DROP CONSTRAINT chk_nt_topic;
ALTER TABLE notification_template ADD CONSTRAINT chk_nt_topic CHECK (topic IN
    ('case_state', 'supplement', 'financial', 'area_news', 'account_security'));


CALL common.transfer_schema_ownership('notification');

-- >>>>>>>>>>>>>>>>>>>> nguồn: db/common/migrations/V006__partition_concurrency.sql

-- =============================================================================
-- Sàn giao dịch đất đai thành phố Cần Thơ — PostgreSQL 16 + PostGIS 3.4
-- db/common/migrations/V006__partition_concurrency.sql
--
-- Task T2.C5 (gom "Cần sửa hợp đồng" của T2.6d). ĐỀ XUẤT của tài liệu, không phải bản chốt.
--
-- Lỗi: hai phiên gọi cùng lúc một hàm ensure_*_partitions (hai bản transaction-service chạy lịch
-- cùng giờ) cùng thấy phân vùng tháng chưa có ở bước kiểm tồn tại, cùng chạy CREATE TABLE ...
-- PARTITION OF; phiên sau chờ khoá rồi nhận 42P07 (duplicate_table) hoặc 23505 (trùng
-- pg_type_typname_nsp_index) và cả lần gọi định kỳ của nó lỗi.
--
-- Sửa ở một chỗ cho cả bốn hàm bọc (blockchain.ensure_audit_log_partitions,
-- notification.ensure_notification_partitions, land_parcel.ensure_integration_call_log_partitions,
-- "transaction".ensure_listing_view_partitions), vì cả bốn đều gọi common.ensure_monthly_partitions
-- rồi common.create_monthly_partition:
--   1. Khoá tư vấn mức giao dịch theo bảng cha (pg_advisory_xact_lock với khoá là oid bảng cha,
--      không gian khoá riêng 0x47444450 'GDDP') trước bước kiểm tồn tại: phiên thứ hai chờ phiên đầu
--      kết thúc giao dịch rồi mới kiểm, thấy phân vùng đã có thì trả NULL.
--   2. Lưới an toàn: vẫn bắt duplicate_table và unique_violation của câu CREATE (bên gọi chạy ở
--      REPEATABLE READ thì ảnh chụp cũ không thấy phân vùng phiên kia vừa tạo) và trả NULL như
--      "đã có". Không nuốt lỗi nào khác.
-- Chữ ký, quyền và chủ sở hữu hai hàm không đổi (CREATE OR REPLACE giữ GRANT, REVOKE của V005).
-- Phụ thuộc: common V005.
-- =============================================================================

SET search_path TO common, public;

CREATE OR REPLACE FUNCTION create_monthly_partition(p_parent regclass, p_month date)
RETURNS text
LANGUAGE plpgsql
SECURITY DEFINER
SET search_path = pg_catalog
AS $$
DECLARE
  v_schema name;
  v_table  name;
  v_name   text;
  v_from   timestamptz;
  v_to     timestamptz;
  v_first  date;
  v_next   date;
BEGIN
  IF p_parent IS NULL OR p_month IS NULL THEN
    RAISE EXCEPTION 'create_monthly_partition: thiếu bảng cha hoặc tháng';
  END IF;
  SELECT n.nspname, c.relname INTO v_schema, v_table
    FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace
   WHERE c.oid = p_parent AND c.relkind = 'p';
  IF NOT FOUND THEN
    RAISE EXCEPTION 'create_monthly_partition: % không phải bảng phân vùng', p_parent;
  END IF;

  -- Tuần tự hoá mọi lần tạo phân vùng của cùng một bảng cha tới hết giao dịch (T2.C5).
  PERFORM pg_advisory_xact_lock(1195656272, p_parent::oid::integer);

  -- Tính bằng ngày (không múi giờ) rồi mới gắn +07, để không phụ thuộc TimeZone của phiên.
  v_first := make_date(extract(year FROM p_month)::int, extract(month FROM p_month)::int, 1);
  v_next  := (v_first + interval '1 month')::date;
  v_from  := make_timestamptz(extract(year FROM v_first)::int, extract(month FROM v_first)::int, 1,
                              0, 0, 0, 'Asia/Ho_Chi_Minh');
  v_to    := make_timestamptz(extract(year FROM v_next)::int, extract(month FROM v_next)::int, 1,
                              0, 0, 0, 'Asia/Ho_Chi_Minh');
  v_name := v_table || '_' || to_char(p_month, 'YYYY"m"MM');

  IF EXISTS (SELECT 1 FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace
              WHERE n.nspname = v_schema AND c.relname = v_name) THEN
    RETURN NULL;  -- đã có
  END IF;

  BEGIN
    EXECUTE format('CREATE TABLE %I.%I PARTITION OF %I.%I FOR VALUES FROM (%L) TO (%L)',
                   v_schema, v_name, v_schema, v_table, v_from, v_to);
  EXCEPTION
    WHEN duplicate_table OR unique_violation THEN
      RETURN NULL;  -- phiên khác vừa tạo (ảnh chụp REPEATABLE READ không thấy): coi như đã có
    WHEN check_violation THEN
      RAISE EXCEPTION 'Phân vùng DEFAULT của %.% đang có dòng trong khoảng [%, %): không tạo được phân vùng %',
        v_schema, v_table, v_from, v_to, v_name
        USING ERRCODE = 'check_violation',
              HINT = 'Không tự chuyển dòng. Xử lý theo docs/10 mục "Phân vùng theo tháng" (người quản trị cụm, có biên bản).';
  END;
  RETURN v_name;
END;
$$;
COMMENT ON FUNCTION create_monthly_partition(regclass, date) IS
  'Tạo phân vùng tháng <bảng>_<yyyy>m<mm> (ranh giới +07). Trả tên phân vùng vừa tạo, NULL khi đã có. '
  'Khoá tư vấn theo bảng cha, gọi đồng thời an toàn (T2.C5). '
  'Lỗi check_violation khi DEFAULT có dòng trong khoảng (T2.C2, đề xuất).';

REVOKE ALL ON FUNCTION create_monthly_partition(regclass, date) FROM PUBLIC;

CALL transfer_schema_ownership('common');

-- >>>>>>>>>>>>>>>>>>>> nguồn: db/land_parcel/migrations/V009__reconcile_request.sql

-- =============================================================================
-- Sàn giao dịch đất đai thành phố Cần Thơ — PostgreSQL 16 + PostGIS 3.4
-- db/land_parcel/migrations/V009__reconcile_request.sql
--
-- Task T2.C5 (gom "Cần sửa hợp đồng" của T2.7c). ĐỀ XUẤT của tài liệu, không phải bản chốt.
--
-- POST /me/parcels/reconcile-request (land-parcel-service) xếp một mục e_cert_not_found vào
-- sync_error_queue qua RPC IlisService.QueueReconcileRequest của integration-gateway (chủ duy nhất
-- ghi bảng này, docs/04 mục 3.2 QT-P5). Yêu cầu của công dân chưa có parcel_id, ilis_parcel_id:
-- theo uq_sync_error_target cũ mọi yêu cầu như vậy gộp thành MỘT bản ghi. Sửa:
--   1. Ba cột: reconcile_request_id (request_id do land-parcel-service cấp, khoá chống lặp của RPC),
--      requested_by_citizen_id, request_payload_sha256 (SHA-256 thân yêu cầu dạng chuẩn, 32 byte;
--      gọi lại cùng request_id mà khác băm thì integration-gateway trả ALREADY_EXISTS).
--   2. uq_sync_error_target thêm biểu thức thứ sáu COALESCE(reconcile_request_id, uuid 0):
--      PHÁ TƯƠNG THÍCH với mệnh đề ON CONFLICT năm biểu thức đang có ở integration-gateway
--      (services-go/integration-gateway/internal/store/syncjob.go) — phải thêm biểu thức thứ sáu.
--   3. uq_sync_error_reconcile_request: một request_id một dòng.
-- Quyền không đổi (svc_integration_gateway S I U, svc_land_parcel S). Chính sách hàng không đổi:
-- integration-gateway ghi dưới phiên system; admin_unit_code lấy từ mã phường xã công dân khai
-- nếu có, rỗng thì chỉ cán bộ toàn thành phố thấy (V008).
-- Phụ thuộc: land_parcel V005, V008.
-- =============================================================================

SET search_path TO land_parcel, common, public;

ALTER TABLE sync_error_queue
  ADD COLUMN reconcile_request_id     uuid,
  ADD COLUMN requested_by_citizen_id  uuid,  -- tham chiếu identity.citizen(id), đồng bộ qua sự kiện, không khoá ngoại
  ADD COLUMN request_payload_sha256   bytea,
  ADD CONSTRAINT chk_seq_reconcile_request CHECK (
    (reconcile_request_id IS NULL AND requested_by_citizen_id IS NULL AND request_payload_sha256 IS NULL)
    OR (reconcile_request_id IS NOT NULL AND requested_by_citizen_id IS NOT NULL
        AND request_payload_sha256 IS NOT NULL AND octet_length(request_payload_sha256) = 32
        AND error_code = 'e_cert_not_found'));
COMMENT ON COLUMN sync_error_queue.reconcile_request_id IS
  'request_id của yêu cầu đối chiếu do công dân gửi (POST /me/parcels/reconcile-request, T2.C5). Rỗng với lỗi do đồng bộ phát hiện.';
COMMENT ON COLUMN sync_error_queue.requested_by_citizen_id IS
  'Công dân gửi yêu cầu đối chiếu (T2.C5).';
COMMENT ON COLUMN sync_error_queue.request_payload_sha256 IS
  'SHA-256 thân yêu cầu đối chiếu dạng chuẩn; khác băm cùng request_id thì từ chối (T2.C5).';

DROP INDEX uq_sync_error_target;
CREATE UNIQUE INDEX uq_sync_error_target ON sync_error_queue (
  endpoint_code,
  error_code,
  COALESCE(parcel_id, '00000000-0000-0000-0000-000000000000'::uuid),
  COALESCE(payment_transaction_id, '00000000-0000-0000-0000-000000000000'::uuid),
  COALESCE(ilis_parcel_id, ''),
  COALESCE(reconcile_request_id, '00000000-0000-0000-0000-000000000000'::uuid));

CREATE UNIQUE INDEX uq_sync_error_reconcile_request ON sync_error_queue (reconcile_request_id)
  WHERE reconcile_request_id IS NOT NULL;
CREATE INDEX idx_sync_error_citizen ON sync_error_queue (requested_by_citizen_id, created_at DESC)
  WHERE requested_by_citizen_id IS NOT NULL;

CALL common.transfer_schema_ownership('land_parcel');

-- >>>>>>>>>>>>>>>>>>>> nguồn: db/reporting/migrations/V003__export_case_list.sql

-- =============================================================================
-- Sàn giao dịch đất đai thành phố Cần Thơ — PostgreSQL 16 + PostGIS 3.4
-- db/reporting/migrations/V003__export_case_list.sql
--
-- Task T2.C5 (gom "Cần sửa hợp đồng" của T2.13: nút "Xuất danh sách" của A-02). ĐỀ XUẤT của tài
-- liệu, không phải bản chốt.
--
-- chk_export_report_code thêm 'case_list' (danh sách hồ sơ theo bộ lọc của A-02). Danh sách hồ sơ
-- có dữ liệu cá nhân (tên các bên) nên reporting-service đặt includes_personal_data = true; người
-- yêu cầu cần case.list trong phạm vi và export.small hoặc export.large (docs/06 mục 2), quá
-- export_approval_records thì chờ phê duyệt (QT-RP3). Quản trị hệ thống không kết xuất được
-- (ràng buộc 9). reporting-service thuộc Mốc 4 (T4.1): tới khi đó nút xuất của A-02 chưa có nơi xử lý.
-- Phụ thuộc: reporting V001, V002.
-- =============================================================================

SET search_path TO reporting, common, public;

ALTER TABLE report_export_request DROP CONSTRAINT chk_export_report_code;
ALTER TABLE report_export_request ADD CONSTRAINT chk_export_report_code CHECK (report_code IN
  ('case_volume', 'case_by_admin_unit', 'case_by_type', 'article55_pass_rate',
   'revenue_by_fee_type', 'escrow_balance', 'audit_trail', 'case_list'));

CALL common.transfer_schema_ownership('reporting');

-- >>>>>>>>>>>>>>>>>>>> nguồn: db/land_parcel/migrations/V010__sync_error_resolution_key.sql

-- =============================================================================
-- Sàn giao dịch đất đai thành phố Cần Thơ — PostgreSQL 16 + PostGIS 3.4
-- db/land_parcel/migrations/V010__sync_error_resolution_key.sql
--
-- Task T2.C6 (gom "Cần sửa hợp đồng" của T2.10c). ĐỀ XUẤT của tài liệu, không phải bản chốt.
--
-- Khoá ghi mốc của quyết định xử lý lỗi đồng bộ (ledger_record_type sync_error_resolution). Trước
-- T2.C6, ledger_record.record_id = sync_error_queue.id. blockchain-service coi (record_type,
-- record_id) là khoá của một bản ghi quyết định: cùng khoá mà khác record_hash thì không nối chuỗi
-- lần hai (AnchorService trả ALREADY_EXISTS; đường sự kiện ghi audit_log nhưng không ghi mốc, coi là
-- sự cố toàn vẹn). Một bản ghi lỗi có quyết định thứ hai (kể cả dòng có reconcile_request_id) sẽ
-- không bao giờ được ghi mốc: trái ràng buộc 6. Sửa (docs/09 mục 9.6 "Khoá ghi mốc", docs/04 QT-I9):
--   1. Cột resolution_audit_log_id: id dòng nhật ký kiểm toán của quyết định (aggregate_id của
--      audit.entry_recorded = blockchain.audit_log.id), cũng là ledger_record.record_id. Mỗi quyết
--      định một id mới, nên khoá ghi mốc không bao giờ trùng giữa hai quyết định. Ghi trong CÙNG câu
--      UPDATE với phán quyết.
--   2. chk_seq_resolution_audit: dòng đã đóng (resolved, ignored) phải có id này; id này chỉ có khi
--      có resolution_action. NOT VALID để không chặn nạp trên CSDL đã có dòng đóng trước T2.C6;
--      vẫn áp cho mọi dòng chèn hoặc sửa từ nay. PHÁ TƯƠNG THÍCH với câu UPDATE phán quyết hiện tại
--      của integration-gateway (services-go/integration-gateway/internal/store/admin.go): phải đặt
--      resolution_audit_log_id.
--   3. uq_sync_error_resolution_audit: một dòng nhật ký quyết định ứng với một dòng lỗi.
-- Quyền không đổi (svc_integration_gateway S I U, svc_land_parcel S). Chính sách hàng không đổi.
-- Phụ thuộc: land_parcel V001, V009.
-- =============================================================================

SET search_path TO land_parcel, common, public;

ALTER TABLE sync_error_queue
  ADD COLUMN resolution_audit_log_id uuid;  -- tham chiếu blockchain.audit_log(id), khác schema, không khoá ngoại
COMMENT ON COLUMN sync_error_queue.resolution_audit_log_id IS
  'Id dòng nhật ký kiểm toán của quyết định xử lý (aggregate_id của audit.entry_recorded), cũng là ledger_record.record_id của sync_error_resolution (T2.C6).';

ALTER TABLE sync_error_queue
  ADD CONSTRAINT chk_seq_resolution_audit CHECK (
    (status NOT IN ('resolved', 'ignored') OR resolution_audit_log_id IS NOT NULL)
    AND (resolution_audit_log_id IS NULL OR resolution_action IS NOT NULL)) NOT VALID;

CREATE UNIQUE INDEX uq_sync_error_resolution_audit ON sync_error_queue (resolution_audit_log_id)
  WHERE resolution_audit_log_id IS NOT NULL;

CALL common.transfer_schema_ownership('land_parcel');

-- >>>>>>>>>>>>>>>>>>>> nguồn: db/land_parcel/migrations/V011__sync_error_recurrence.sql

-- =============================================================================
-- Sàn giao dịch đất đai thành phố Cần Thơ — PostgreSQL 16 + PostGIS 3.4
-- db/land_parcel/migrations/V011__sync_error_recurrence.sql
--
-- Task T2.C7 (gom "Cần sửa hợp đồng" của T2.10d). ĐỀ XUẤT của tài liệu, không phải bản chốt.
--
-- 1. Lệch tái phát sau khi bản ghi lỗi đã đóng (docs/03 mục 10.5 "Lệch tái phát", docs/04 QT-I10).
--    uq_sync_error_target (V009) không phân biệt trạng thái: một khoá đối tượng chỉ có MỘT dòng trong
--    cả vòng đời, nên khi dòng đã resolved hoặc ignored thì mọi lần lệch sau của cùng đối tượng va
--    vào dòng đã đóng, mệnh đề ON CONFLICT ... DO UPDATE ... WHERE status IN ('open','investigating')
--    của integration-gateway bỏ qua lặng lẽ: lệch mới không vào hàng đợi, thửa không bị khoá (trái
--    CLAUDE.md ràng buộc 3). Sửa: uq_sync_error_target thành chỉ mục duy nhất MỘT PHẦN trên dòng mở
--    (open, investigating). Cùng một đối tượng có nhiều nhất một dòng mở, và có thể có nhiều dòng đã
--    đóng (lịch sử quyết định). Lệch tái phát mở dòng mới, trừ trường hợp ngoại lệ do integration-gateway
--    xét (quyết định đóng gần nhất là confirm_platform hoặc ignored và cặp platform_value,
--    external_value không đổi: không mở dòng mới; CẦN CHỐT CC-186). idx_sync_error_target_closed
--    phục vụ câu tra quyết định đóng gần nhất đó.
--    PHÁ TƯƠNG THÍCH với hai câu INSERT của integration-gateway:
--      a. bộ đồng bộ (internal/store/syncjob.go): ON CONFLICT phải kèm vị từ chỉ mục
--         "WHERE status IN ('open', 'investigating')" sau danh sách sáu biểu thức, nếu không
--         PostgreSQL báo "there is no unique or exclusion constraint matching the ON CONFLICT
--         specification".
--      b. yêu cầu đối chiếu của công dân (internal/store/reconcile.go): đích xung đột đổi thành
--         "ON CONFLICT (reconcile_request_id) WHERE reconcile_request_id IS NOT NULL DO NOTHING"
--         (uq_sync_error_reconcile_request, V009), vì dòng của request_id đó có thể đã đóng.
-- 2. Nội dung công dân khai trong yêu cầu đối chiếu (docs/03 mục 10.5, docs/04 QT-P5). Ghi vào
--    platform_value dạng
--      {"source": "citizen_reconcile_request", "certificate_no": ..., "map_sheet_no"?, "parcel_no"?,
--       "admin_unit_code"?, "note"?}
--    (khoá tuỳ chọn vắng mặt khi công dân không khai, không ghi chuỗi rỗng); external_value rỗng vì
--    RPC không gọi iLIS. chk_seq_reconcile_value áp hình dạng này cho dòng có reconcile_request_id và
--    cấm khoá source = citizen_reconcile_request ở dòng do đồng bộ phát hiện. NOT VALID để không chặn
--    nạp trên CSDL đã có dòng trước T2.C7; vẫn áp cho mọi dòng chèn hoặc sửa từ nay. Khớp hiện thực
--    T2.10d (CẦN CHỐT T2.10d-RECONCILE-VALUE gỡ được).
-- Quyền không đổi (svc_integration_gateway S I U, svc_land_parcel S). Chính sách hàng không đổi.
-- Phụ thuộc: land_parcel V009, V010.
-- =============================================================================

SET search_path TO land_parcel, common, public;

-- 1. Lệch tái phát -------------------------------------------------------------
DROP INDEX uq_sync_error_target;
-- Nhiều nhất một dòng MỞ cho mỗi đối tượng; dòng đã đóng giữ làm lịch sử quyết định.
CREATE UNIQUE INDEX uq_sync_error_target ON sync_error_queue (
  endpoint_code,
  error_code,
  COALESCE(parcel_id, '00000000-0000-0000-0000-000000000000'::uuid),
  COALESCE(payment_transaction_id, '00000000-0000-0000-0000-000000000000'::uuid),
  COALESCE(ilis_parcel_id, ''),
  COALESCE(reconcile_request_id, '00000000-0000-0000-0000-000000000000'::uuid))
  WHERE status IN ('open', 'investigating');

-- Tra quyết định đóng gần nhất của cùng đối tượng (ngoại lệ lệch tái phát, QT-I10).
CREATE INDEX idx_sync_error_target_closed ON sync_error_queue (
  endpoint_code,
  error_code,
  COALESCE(parcel_id, '00000000-0000-0000-0000-000000000000'::uuid),
  COALESCE(payment_transaction_id, '00000000-0000-0000-0000-000000000000'::uuid),
  COALESCE(ilis_parcel_id, ''),
  resolved_at DESC)
  WHERE status IN ('resolved', 'ignored');

-- 2. Nội dung công dân khai ----------------------------------------------------------
ALTER TABLE sync_error_queue
  ADD CONSTRAINT chk_seq_reconcile_value CHECK (
    CASE WHEN reconcile_request_id IS NULL THEN
      platform_value IS NULL
      OR jsonb_typeof(platform_value) <> 'object'
      OR platform_value->>'source' IS DISTINCT FROM 'citizen_reconcile_request'
    ELSE
      -- COALESCE: biểu thức NULL (thiếu khoá, platform_value rỗng) phải là vi phạm, không phải "qua".
      COALESCE(
        external_value IS NULL
        AND jsonb_typeof(platform_value) = 'object'
        AND platform_value->>'source' = 'citizen_reconcile_request'
        AND jsonb_typeof(platform_value->'certificate_no') = 'string'
        AND btrim(platform_value->>'certificate_no') <> ''
        AND (platform_value - ARRAY['source', 'certificate_no', 'map_sheet_no', 'parcel_no',
                                    'admin_unit_code', 'note']) = '{}'::jsonb,
        false)
    END) NOT VALID;

COMMENT ON COLUMN sync_error_queue.platform_value IS
  'Giá trị theo sàn. Với dòng có reconcile_request_id: nội dung công dân khai, khoá source = citizen_reconcile_request (chk_seq_reconcile_value, T2.C7).';
COMMENT ON COLUMN sync_error_queue.external_value IS
  'Giá trị theo hệ thống ngoài. Rỗng với dòng có reconcile_request_id (RPC không gọi iLIS, T2.C7).';

CALL common.transfer_schema_ownership('land_parcel');

-- >>>>>>>>>>>>>>>>>>>> nguồn: db/document/migrations/V004__officer_signature_verification.sql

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

-- >>>>>>>>>>>>>>>>>>>> nguồn: db/blockchain/migrations/V005__verification_code.sql

-- =============================================================================
-- Sàn giao dịch đất đai thành phố Cần Thơ — PostgreSQL 16 + PostGIS 3.4
-- db/blockchain/migrations/V005__verification_code.sql
--
-- Task T2.C10, từ báo cáo V2 (lỗi L1, CC-103). ĐỀ XUẤT MẶC ĐỊNH của tài liệu, không phải bản chốt:
-- CC-103 (nguồn của mã xác minh) vẫn mở; bảng này cho phép lập trình trong khi chờ trả lời
-- (CLAUDE.md "làm được bằng tham số hoá thì làm"). Xem docs/09 mục 9.6 "Mã xác minh và mã giao
-- dịch: hai thứ khác nhau", docs/04 mục 3.16 QT-VC3, QT-VC9, QT-VC10, docs/03 mục 10.2c.
--
-- Mã xác minh là KHOÁ TRA CỨU cho công dân, không phải bằng chứng kỹ thuật:
--   - sinh bằng bộ sinh số ngẫu nhiên an toàn, 16 byte (128 bit), mã hoá base64url không đệm, đúng
--     22 ký tự (QT-VC3); không suy ra được từ mã hồ sơ, id bản ghi hay thời điểm;
--   - một mã cho một bản ghi được ghi mốc (record_type, record_id), gán MỘT LẦN, CHỈ KHI bản ghi đã thuộc
--     một lô primary ở trạng thái confirmed (trigger trg_vc_guard). Chưa ghi mốc thì không có mã nào
--     (CLAUDE.md ràng buộc 6: không mã giả);
--   - không đổi khi chuyển pha (cutover chỉ đổi anchor_role): trạng thái toàn vẹn khi tra luôn tính lại
--     trên lớp đang là primary của lô (docs/03 mục 10.2a), nên mã giữ nguyên còn nguồn đối chiếu đổi.
-- Mã giao dịch trên sổ cái (blockchain_anchor.tx_hash, mắt chuỗi băm) là bằng chứng kỹ thuật, cán bộ
-- xem; KHÔNG dùng làm mã xác minh cho công dân.
--
-- Bảng bất biến (forbid_update_delete), svc_blockchain chỉ SELECT, INSERT như ba bảng bất biến khác của
-- schema (V002). Không chính sách hàng: schema blockchain không bật RLS ở bảng nào; endpoint tra cứu
-- công khai đọc qua blockchain-service, không trả cột nào của bảng ngoài bốn trường QT-VC8.
-- Phụ thuộc: common V001 (forbid_update_delete), blockchain V001, V002.
-- =============================================================================

SET search_path TO blockchain, common, public;

CREATE TABLE verification_code (
  id           uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  code         text NOT NULL,
  record_type  ledger_record_type NOT NULL,
  record_id    uuid NOT NULL,
  anchor_id    uuid NOT NULL REFERENCES blockchain_anchor(id),
  assigned_at  timestamptz NOT NULL DEFAULT now(),
  CONSTRAINT uq_vc_code   UNIQUE (code),
  CONSTRAINT uq_vc_record UNIQUE (record_type, record_id),
  -- base64url không đệm của đúng 16 byte: 22 ký tự, ký tự cuối chỉ mang 2 bit nên thuộc {A, Q, g, w}.
  -- Chặn mã ngắn, mã có tiền tố dễ đoán và mã không phải mã hoá chuẩn của 16 byte ngẫu nhiên.
  CONSTRAINT chk_vc_code_format CHECK (code ~ '^[A-Za-z0-9_-]{21}[AQgw]$')
);
COMMENT ON TABLE verification_code IS
  'Ma xac minh cua cong dan: khoa tra cuu ngau nhien 128 bit, gan mot lan khi ban ghi da thuoc lo primary confirmed. Bat bien (T2.C10, de xuat mac dinh, CC-103 con mo).';
COMMENT ON COLUMN verification_code.code IS
  'base64url khong dem cua 16 byte tu bo sinh so ngau nhien an toan, dung 22 ky tu (QT-VC3). Hien thi nguyen van.';
COMMENT ON COLUMN verification_code.anchor_id IS
  'Lo primary da confirmed tai thoi diem gan ma. Tra cuu van tinh trang thai tren lop dang la primary cua lo (anchor_group_id), khong tren cot nay.';

CREATE INDEX idx_vc_anchor ON verification_code (anchor_id);

-- Chỉ gán mã khi bản ghi đã nằm trong một lô primary đã confirmed. Không có cờ, cấu hình hay nhánh
-- nào gán mã sớm hơn (ràng buộc 6: không mã giả, không mã tạm).
CREATE OR REPLACE FUNCTION guard_verification_code() RETURNS trigger
LANGUAGE plpgsql
SET search_path = blockchain, common, public
AS $$
BEGIN
  IF NOT EXISTS (
    SELECT 1
      FROM blockchain_anchor a
      JOIN anchor_record_link l ON l.anchor_id = a.id
     WHERE a.id = NEW.anchor_id
       AND a.anchor_role = 'primary'
       AND a.status = 'confirmed'
       AND l.record_type = NEW.record_type
       AND l.record_id = NEW.record_id) THEN
    RAISE EXCEPTION
      'verification_code: chi gan ma khi ban ghi (%, %) thuoc lo primary da confirmed; lo % chua dat (rang buoc 6, khong ma gia)',
      NEW.record_type, NEW.record_id, NEW.anchor_id
      USING ERRCODE = 'check_violation';
  END IF;
  RETURN NEW;
END;
$$;
COMMENT ON FUNCTION guard_verification_code() IS
  'Chan gan ma xac minh cho ban ghi chua thuoc lo primary confirmed (T2.C10).';

CREATE TRIGGER trg_vc_guard
  BEFORE INSERT ON verification_code
  FOR EACH ROW EXECUTE FUNCTION guard_verification_code();

CREATE TRIGGER trg_vc_immutable
  BEFORE UPDATE OR DELETE ON verification_code
  FOR EACH ROW EXECUTE FUNCTION forbid_update_delete();

GRANT SELECT, INSERT ON verification_code TO svc_blockchain;

CALL common.transfer_schema_ownership('blockchain');

-- >>>>>>>>>>>>>>>>>>>> nguồn: db/land_parcel/migrations/V012__admin_unit_short_code_required.sql

-- =============================================================================
-- Sàn giao dịch đất đai thành phố Cần Thơ — PostgreSQL 16 + PostGIS 3.4
-- db/land_parcel/migrations/V012__admin_unit_short_code_required.sql
--
-- Task T2.C10, từ báo cáo V2 (ghi nhận G3, CẦN CHỐT T2.6-MAP-SHEET-FORMAT). ĐỀ XUẤT của tài liệu,
-- không phải bản chốt. docs/03 mục 3.1: short_code "chỉ đơn vị đang hiệu lực mới cần" — nay thành
-- ràng buộc: phường, xã đang hiệu lực (level ward hoặc commune, status active) phải có short_code.
--
-- Lý do chặn ngay lúc nạp chứ không chờ lúc tạo hồ sơ: admin_unit có phiên bản (ràng buộc 2), trigger
-- guard_admin_unit_version chặn UPDATE short_code. Nạp một phường, xã đang hiệu lực thiếu short_code thì
-- không bao giờ bổ sung được nữa (trừ tạo phiên bản mới, CC-107), và mọi hồ sơ của đơn vị đó không sinh
-- được mã (docs/03 mục 2.2). Cấp thành phố không dùng trong mã hồ sơ nên không bắt buộc.
--
-- NOT VALID: dữ liệu đã nạp trước migration này (dữ liệu giả lập của máy phát triển) có thể vi phạm;
-- ràng buộc chỉ áp cho dòng ghi mới và dòng được UPDATE. Đóng hiệu lực một dòng cũ thiếu short_code
-- (status sang merged, dissolved) vẫn được vì dòng mới không còn active. Muốn VALIDATE thì phải nạp
-- lại đơn vị đó dưới phiên bản mới có short_code.
-- Hồ sơ của đơn vị còn thiếu short_code (dữ liệu cũ): transaction-service trả 422 PARCEL_NOT_TRADABLE
-- theo docs/04 QT-C4a, không trả 500.
-- Phụ thuộc: land_parcel V001.
-- =============================================================================

SET search_path TO land_parcel, common, public;

ALTER TABLE admin_unit ADD CONSTRAINT chk_admin_unit_active_short_code CHECK (
  level = 'city' OR status <> 'active' OR short_code IS NOT NULL) NOT VALID;
COMMENT ON CONSTRAINT chk_admin_unit_active_short_code ON admin_unit IS
  'Phuong, xa dang hieu luc phai co short_code de sinh ma ho so (docs/03 muc 2.2, 3.1; T2.C10, de xuat). NOT VALID.';

CALL common.transfer_schema_ownership('land_parcel');

-- >>>>>>>>>>>>>>>>>>>> nguồn: db/transaction/migrations/V006__case_code_sheet_group.sql

-- =============================================================================
-- Sàn giao dịch đất đai thành phố Cần Thơ — PostgreSQL 16 + PostGIS 3.4
-- db/transaction/migrations/V006__case_code_sheet_group.sql
--
-- Task T2.C10, từ báo cáo V2 (ghi nhận G3, CẦN CHỐT T2.6-MAP-SHEET-FORMAT). ĐỀ XUẤT của tài liệu,
-- không phải bản chốt. Quy tắc ở docs/03 mục 2.2 ("Nhóm thứ 3 lấy từ số tờ bản đồ như thế nào") và
-- docs/04 QT-C4a.
--
-- case_code_sequence.map_sheet_no lưu NHÓM THỨ 3 ĐÃ CHUẨN HOÁ của mã hồ sơ (đúng 3 chữ số), không lưu
-- nguyên văn land_parcel.map_sheet_no của iLIS. Lý do: hai cách viết cùng một tờ ('25' và '025') cho cùng
-- nhóm '025' nhưng hai bộ đếm riêng nếu khoá theo nguyên văn, nên số thứ tự lặp lại và mã hồ sơ trùng
-- (UNIQUE case_code chặn, giao dịch tạo hồ sơ lỗi). land_parcel.map_sheet_no KHÔNG bị ràng buộc: đó là
-- dữ liệu của iLIS (ràng buộc 3), sàn không từ chối đồng bộ vì dạng số tờ.
--
-- NOT VALID: dòng bộ đếm đã ghi theo nguyên văn trước migration này (máy phát triển) có thể vi phạm.
-- Phụ thuộc: transaction V001.
-- =============================================================================

SET search_path TO transaction, common, public;

ALTER TABLE case_code_sequence ADD CONSTRAINT chk_case_seq_sheet_group CHECK (
  map_sheet_no ~ '^[0-9]{3}$') NOT VALID;
COMMENT ON COLUMN case_code_sequence.map_sheet_no IS
  'Nhom thu 3 da chuan hoa cua ma ho so (3 chu so, dem 0), khong phai nguyen van so to ban do cua iLIS (T2.C10).';

CALL common.transfer_schema_ownership('transaction');

-- >>>>>>>>>>>>>>>>>>>> nguồn: db/document/migrations/V005__citizen_signature_verification.sql

-- =============================================================================
-- Sàn giao dịch đất đai thành phố Cần Thơ — PostgreSQL 16 + PostGIS 3.4
-- db/document/migrations/V005__citizen_signature_verification.sql
--
-- Task T2.C10, từ báo cáo V2 (ghi nhận G2, CẦN CHỐT T2.6-SIGNATURE-VERIFY). ĐỀ XUẤT của tài liệu, không
-- phải bản chốt. POST /api/v1/cases/{id}/submit nhận khối signature của công dân; trước T2.C10 không có
-- đường nào kiểm chữ ký đó (DocumentService.VerifySignature chỉ có officer_id, bảng chỉ có officer_id).
-- Từ T2.C10: VerifySignatureRequest có thêm citizen_id (proto, thêm trường, tương thích ngược), và mỗi lần
-- kiểm chữ ký của công dân có đối tượng được ký cũng ghi một dòng ở bảng này (docs/09 mục 9.4a cột "Lưu").
-- Tên bảng giữ nguyên (đổi tên là thay đổi phá vỡ cho document-service); bảng nay lưu cả chữ ký của công
-- dân. Quy tắc gắn chứng thư với công dân: CẦN CHỐT CC-189 (docs/12).
--
-- Thay đổi:
--   1. officer_id bỏ NOT NULL; thêm citizen_id (identity.citizen(id), khác schema, không khoá ngoại);
--      đúng một trong hai có giá trị (chk_osv_signer).
--   2. Chính sách ghi: thêm nhánh phiên công dân ghi dòng của chính mình. Chính sách đọc không đổi
--      (tiến trình nền, cán bộ được xem nội dung hồ sơ; công dân không đọc bảng này).
-- Phụ thuộc: document V004.
-- =============================================================================

SET search_path TO document, common, public;

ALTER TABLE officer_signature_verification ALTER COLUMN officer_id DROP NOT NULL;
ALTER TABLE officer_signature_verification ADD COLUMN citizen_id uuid;  -- identity.citizen(id), không khoá ngoại
ALTER TABLE officer_signature_verification ADD CONSTRAINT chk_osv_signer CHECK (
  num_nonnulls(officer_id, citizen_id) = 1);
COMMENT ON COLUMN officer_signature_verification.citizen_id IS
  'Cong dan ky (nop ho so, T2.C10). Dung mot trong officer_id, citizen_id co gia tri (chk_osv_signer).';
COMMENT ON TABLE officer_signature_verification IS
  'Moi lan kiem chu ky so ca nhan (can bo, tu T2.C10 ca cong dan) co doi tuong duoc ky (docs/09 muc 9.4a), hop le va khong hop le. Bat bien (T2.C8, T2.C10, de xuat).';

CREATE INDEX idx_osv_citizen ON officer_signature_verification (citizen_id, checked_at DESC)
  WHERE citizen_id IS NOT NULL;

DROP POLICY p_osv_insert ON officer_signature_verification;
CREATE POLICY p_osv_insert ON officer_signature_verification FOR INSERT
  WITH CHECK (common.app_actor_kind() = 'system'
              OR (common.app_actor_kind() = 'officer' AND officer_id = common.app_actor_id() AND citizen_id IS NULL)
              OR (common.app_actor_kind() = 'citizen' AND citizen_id = common.app_actor_id() AND officer_id IS NULL));

CALL common.transfer_schema_ownership('document');

-- >>>>>>>>>>>>>>>>>>>> nguồn: db/document/migrations/V006__remote_signing.sql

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

-- >>>>>>>>>>>>>>>>>>>> nguồn: db/transaction/migrations/V007__reject_reason_not_return.sql

-- =============================================================================
-- Sàn giao dịch đất đai thành phố Cần Thơ — PostgreSQL 16 + PostGIS 3.4
-- db/transaction/migrations/V007__reject_reason_not_return.sql
--
-- Task T2.C12, từ báo cáo V2 lần 3 lỗi L10. Thực thi luật đã chốt (CLAUDE.md, quy ước mã nguồn): phân biệt
-- `rejected` (từ chối về nội dung, công dân có quyền khiếu nại 30 ngày) với `returned` (trả lại vì quá hạn
-- bổ sung, công dân nộp hồ sơ mới). Cách chặn ở tầng CSDL dưới đây là ĐỀ XUẤT của tài liệu.
--
-- V001 nạp sẵn mẫu lý do từ chối 'supplement_expired' ("Quá hạn bổ sung hồ sơ"), nên cán bộ từ chối được
-- một hồ sơ quá hạn bổ sung và hồ sơ đó thành `rejected` có quyền khiếu nại — đúng điều luật cấm
-- (báo cáo V2 lần 3, L10, hồ sơ CT-GL-902-001). Quá hạn bổ sung chỉ đi đường hệ thống
-- `awaiting_supplement` -> `returned` (action_code 'return', docs/01 mục 3.2), không phải một lý do từ chối.
--
--   1. Ngừng dùng mẫu 'supplement_expired' (is_active = false), không xoá: case_state_history tham chiếu
--      reject_reason(code), và dòng lịch sử đã ghi (nếu có) giữ nguyên vì bảng bất biến. Không sửa V001.
--      chk_reject_not_return_group chặn bật lại mẫu này (kể cả qua PUT /admin/reject-reasons/{code}).
--   2. Trigger trên case_state_history: dòng 'reject' mới chỉ nhận mẫu lý do đang hiệu lực (is_active).
--      Áp cho mọi mẫu bị ngừng dùng sau này, không riêng 'supplement_expired'. Dòng đã ghi không bị kiểm lại.
--   3. Ràng buộc hình dạng giữa action_code và to_state: 'reject' chỉ dẫn tới `rejected`; 'return' chỉ dẫn
--      tới `returned`; dòng chuyển vào `returned` không mang reject_reason_code. NOT VALID như transaction
--      V006: lịch sử đã ghi trên máy phát triển trước migration này không bị kiểm lại.
-- Phụ thuộc: transaction V001, V002, V005.
-- =============================================================================

SET search_path TO "transaction", common, public;

-- -----------------------------------------------------------------------------
-- 1. Ngừng dùng mẫu lý do "Quá hạn bổ sung hồ sơ"
-- -----------------------------------------------------------------------------

UPDATE reject_reason
   SET is_active = false,
       version = version + 1
 WHERE code = 'supplement_expired' AND is_active;

ALTER TABLE reject_reason
  ADD CONSTRAINT chk_reject_not_return_group CHECK (code <> 'supplement_expired' OR NOT is_active);
COMMENT ON CONSTRAINT chk_reject_not_return_group ON reject_reason IS
  'Qua han bo sung la tra lai (returned), khong phai tu choi (rejected); mau supplement_expired khong duoc bat lai (T2.C12, V2 lan 3 L10).';

-- -----------------------------------------------------------------------------
-- 2. Dòng 'reject' mới chỉ nhận mẫu lý do đang hiệu lực
-- -----------------------------------------------------------------------------

CREATE OR REPLACE FUNCTION guard_reject_reason_active() RETURNS trigger
LANGUAGE plpgsql AS $$
BEGIN
  IF NOT EXISTS (SELECT 1 FROM "transaction".reject_reason r
                  WHERE r.code = NEW.reject_reason_code AND r.is_active) THEN
    RAISE EXCEPTION 'case_state_history: ly do tu choi % khong con hieu luc hoac thuoc nhom tra lai (returned)',
      NEW.reject_reason_code
      USING ERRCODE = 'check_violation';
  END IF;
  RETURN NEW;
END;
$$;
CREATE TRIGGER trg_csh_reject_reason_active
  BEFORE INSERT ON case_state_history
  FOR EACH ROW WHEN (NEW.action_code = 'reject')
  EXECUTE FUNCTION guard_reject_reason_active();

-- -----------------------------------------------------------------------------
-- 3. Hình dạng reject -> rejected, return -> returned
-- -----------------------------------------------------------------------------

ALTER TABLE case_state_history
  ADD CONSTRAINT chk_csh_reject_to_rejected CHECK (action_code <> 'reject' OR to_state = 'rejected') NOT VALID;
ALTER TABLE case_state_history
  ADD CONSTRAINT chk_csh_return_to_returned CHECK (action_code <> 'return' OR to_state = 'returned') NOT VALID;
ALTER TABLE case_state_history
  ADD CONSTRAINT chk_csh_returned_not_reject CHECK (
    to_state <> 'returned' OR from_state IS NOT DISTINCT FROM 'returned'
    OR (action_code = 'return' AND reject_reason_code IS NULL)) NOT VALID;
COMMENT ON CONSTRAINT chk_csh_returned_not_reject ON case_state_history IS
  'Tra lai (returned) khong phai quyet dinh tu choi: chi action return, khong reject_reason_code (T2.C12).';

CALL common.transfer_schema_ownership('transaction');

-- >>>>>>>>>>>>>>>>>>>> nguồn: db/identity/migrations/V005__finance_permissions.sql

-- =============================================================================
-- Sàn giao dịch đất đai thành phố Cần Thơ — PostgreSQL 16 + PostGIS 3.4
-- db/identity/migrations/V005__finance_permissions.sql
--
-- Task T3.C1 (hợp đồng dòng tiền và tích hợp sau đợt 3a). ĐỀ XUẤT của tài liệu, không phải bản chốt:
-- ba mã quyền thay ba mã tạm mà hiện thực T3.1, T3.2 đang mượn (docs/06 mục 2.3, 2.5, 2.8):
--   case.register          Hoàn tất đăng ký biến động (bước 7: bắt đầu và hoàn tất đăng ký). Thay
--                          case.approve mà T3.2 mượn (CẦN CHỐT T3.2-PERM-REGISTRATION). Duyệt hồ sơ
--                          (bước 3) và đăng ký biến động (bước 7) là hai quyết định khác nhau.
--   escrow.dispute.record  Ghi nhận mở và đóng tranh chấp tiền cọc. Thay escrow.release_order mà T3.2
--                          mượn (CẦN CHỐT T3.2-PERM-DISPUTE). Chỉ GHI NHẬN: sàn không phán quyết tranh
--                          chấp (CLAUDE.md ràng buộc 5); đóng tranh chấp phải kèm thoả thuận của hai
--                          bên hoặc phán quyết của toà và chữ ký số.
--   integration.read       Xem danh sách, cấu hình, trạng thái đầu nối (/admin/integrations). Thay
--                          integration.log.read mà T3.1 mượn (CẦN CHỐT T3.1-INTEGRATIONS-READ-PERMISSION).
-- Gán vai trò theo docs/06 mục 2.3 và 2.5 (đề xuất): case.register, escrow.dispute.record cho cán bộ
-- xác thực và lãnh đạo đơn vị (phạm vi địa bàn); integration.read cho lãnh đạo đơn vị và quản trị hệ
-- thống (không chứa nội dung hồ sơ, ràng buộc 9 không bị chạm).
-- Ba mã cũ GIỮ NGUYÊN, không đổi nghĩa. Bỏ mượn mã ở service là việc của task service (báo cáo T3.C1).
-- Phụ thuộc: identity V001, V002 (quyền DELETE của role_permission không đổi).
-- =============================================================================

SET search_path TO identity, common, public;

INSERT INTO permission (code, name, module, is_sensitive) VALUES
  ('case.register',               'Hoàn tất đăng ký biến động',               'case',      true),
  ('escrow.dispute.record',       'Ghi nhận tranh chấp tiền cọc',             'payment',   true),
  ('integration.read',            'Xem cấu hình và trạng thái đầu nối',       'settings',  false);

INSERT INTO role_permission (role_code, permission_code) VALUES
  ('verification_officer', 'case.register'),
  ('verification_officer', 'escrow.dispute.record'),
  ('unit_leader', 'case.register'),
  ('unit_leader', 'escrow.dispute.record'),
  ('unit_leader', 'integration.read'),
  ('system_admin', 'integration.read');

CALL common.transfer_schema_ownership('identity');

-- >>>>>>>>>>>>>>>>>>>> nguồn: db/identity/migrations/V006__delegation_verify.sql

-- =============================================================================
-- Sàn giao dịch đất đai thành phố Cần Thơ — PostgreSQL 16 + PostGIS 3.4
-- db/identity/migrations/V006__delegation_verify.sql
--
-- Hợp đồng hiện thực luồng uỷ quyền công dân (đề xuất của tài liệu, theo QT-ID7, QT-ID8):
--   * thêm delegation.verified_at (thời điểm cán bộ xác nhận văn bản công chứng), khớp trường
--     verified_at của OpenAPI Delegation và tách khỏi verified_by (người xác nhận);
--   * ràng buộc chk_delegation_verified buộc verified_by và verified_at có mặt cùng nhau;
--   * thêm mã quyền delegation.verify (module identity, is_sensitive = true) để cán bộ xác thực
--     và lãnh đạo đơn vị xác nhận văn bản uỷ quyền trước khi uỷ quyền chuyển pending_verification
--     -> active (QT-ID8, docs/06 AC-047).
-- Phụ thuộc: identity V001, V002 (đã cấp SELECT/INSERT/UPDATE trên delegation, permission,
-- role_permission cho svc_identity).
-- =============================================================================

SET search_path TO identity, common, public;

ALTER TABLE delegation ADD COLUMN verified_at timestamptz;

UPDATE delegation
   SET verified_at = updated_at
 WHERE verified_by IS NOT NULL
   AND verified_at IS NULL;

ALTER TABLE delegation
  ADD CONSTRAINT chk_delegation_verified
  CHECK ((verified_by IS NULL) = (verified_at IS NULL));

COMMENT ON COLUMN delegation.verified_at IS
  'Thoi diem can bo xac nhan van ban cong chung (verified_by); cung co mat voi verified_by.';

INSERT INTO permission (code, name, module, is_sensitive) VALUES
  ('delegation.verify', 'Xác nhận văn bản uỷ quyền công dân', 'identity', true);

INSERT INTO role_permission (role_code, permission_code) VALUES
  ('verification_officer', 'delegation.verify'),
  ('unit_leader', 'delegation.verify');

CALL common.transfer_schema_ownership('identity');

-- >>>>>>>>>>>>>>>>>>>> nguồn: db/transaction/migrations/V008__finance_registration.sql

-- =============================================================================
-- Sàn giao dịch đất đai thành phố Cần Thơ — PostgreSQL 16 + PostGIS 3.4
-- db/transaction/migrations/V008__finance_registration.sql
--
-- Task T3.C1 (hợp đồng dòng tiền và tích hợp sau đợt 3a, gom "Cần sửa hợp đồng" của T3.1, T3.2).
-- Mọi mục dưới đây là ĐỀ XUẤT của tài liệu, không phải bản chốt; mã CC ở docs/12.
--
-- 1. Khoá cấu hình:
--    escrow_release_due_working_days = 2  BR-041 "thực hiện trong 2 ngày làm việc" (docs/01 mục 10.3):
--                                         hạn đề nghị Kho bạc giải ngân sau khi công chứng xong. Con số
--                                         có sẵn trong nghiệp vụ, không đặt mới.
--    fee_schedule_hdnd                    Mức phí của Hội đồng nhân dân thành phố (phí đăng ký biến động,
--                                         phí thẩm định hồ sơ; docs/01 mục 10.4). Mọi mức để null: CHƯA
--                                         CÓ số hiệu nghị quyết và mức phí (CC-51). transaction-service gặp
--                                         null thì không sinh fee_item tương ứng và báo thiếu cấu hình,
--                                         không tự đặt số (T3.2-FEE-SCHEDULE). Sửa phải có lãnh đạo duyệt.
-- 2. Bộ đếm mã nghiệp vụ toàn thành phố business_code_sequence(code_kind, code_year, last_value) cho
--    order_code dạng DN-<năm>-<6 chữ số> (docs/03 mục 2.2). last_value là số ĐÃ CẤP gần nhất; lấy số mới
--    bằng một câu trong cùng giao dịch tạo đơn nộp (rollback thì không nhảy số, như case_code_sequence):
--      INSERT INTO business_code_sequence (code_kind, code_year) VALUES ('payment_order', <năm>)
--      ON CONFLICT (code_kind, code_year)
--      DO UPDATE SET last_value = business_code_sequence.last_value + 1
--      RETURNING last_value;
--    Năm là năm theo giờ Việt Nam của thời điểm tạo đơn. Không chính sách
--    hàng (bộ đếm không chứa dữ liệu hồ sơ; cùng cách case_code_sequence), chỉ svc_transaction có quyền.
--    Dạng mã của đơn nộp tiền cọc và có giữ một bộ đếm chung hay không: CC-200.
-- 3. Căn cứ đóng tranh chấp tiền cọc (BR-045): loại căn cứ (thoả thuận hai bên có công chứng, hoặc bản
--    án, quyết định của toà), số và ngày văn bản, SHA-256 tệp văn bản, thời điểm đóng. Sàn chỉ GHI NHẬN
--    văn bản do bên khác lập (CLAUDE.md ràng buộc 5). Cách đưa tệp văn bản lên: CC-202.
--    chk_escrow_dispute_closed: đủ bốn cột căn cứ khi có dispute_closed_at.
-- 4. Gắn bên giao dịch với tài khoản công dân (docs/01 mục 3.6, docs/04 QT-C19; CC-204): hai cột
--    citizen_linked_at, citizen_link_method và chỉ mục tìm dòng chưa gắn theo national_id_hash.
-- Quyền: bảng mới cấp cho svc_transaction; cột mới thuộc bảng đã cấp. Chính sách hàng không đổi.
-- Phụ thuộc: transaction V001, V002.
-- =============================================================================

SET search_path TO "transaction", common, public;

-- 1. Khoá cấu hình ------------------------------------------------------------------
INSERT INTO system_setting (key, value, value_type, group_code, name, description, unit,
                            min_value, max_value, requires_leader_approval, is_editable) VALUES
  ('escrow_release_due_working_days', '2', 'integer', 'sla',
   'Thời hạn đề nghị giải ngân tiền cọc',
   'Từ khi ký hợp đồng công chứng thành công đến khi gửi đề nghị giải ngân sang Kho bạc (BR-041)',
   'ngày làm việc', 1, 10, false, true),
  ('fee_schedule_hdnd',
   '{"resolution_no": null, "issued_date": null, "change_registration_fee_vnd": null, "appraisal_fee_vnd": null}',
   'object', 'admin_catalog',
   'Mức phí theo nghị quyết của Hội đồng nhân dân thành phố',
   'Phí đăng ký biến động đất đai và phí thẩm định hồ sơ. Chưa có số liệu: chờ CC-51; không tự đặt số',
   'đồng', NULL, NULL, true, true);

-- 2. Bộ đếm mã nghiệp vụ toàn thành phố --------------------------------------------
CREATE TABLE business_code_sequence (
  code_kind     text NOT NULL,
  code_year     integer NOT NULL,
  last_value    bigint NOT NULL DEFAULT 1,
  updated_at    timestamptz NOT NULL DEFAULT now(),
  PRIMARY KEY (code_kind, code_year),
  CONSTRAINT chk_bcs_kind CHECK (code_kind IN ('payment_order')),
  CONSTRAINT chk_bcs_year CHECK (code_year BETWEEN 2025 AND 2999),
  CONSTRAINT chk_bcs_positive CHECK (last_value > 0)
);
COMMENT ON TABLE business_code_sequence IS
  'Bo dem ma nghiep vu toan thanh pho theo nam (order_code DN-<nam>-<6 chu so>, docs/03 muc 2.2). T3.C1, de xuat; CC-200.';
CREATE TRIGGER trg_set_updated_at BEFORE UPDATE ON business_code_sequence
  FOR EACH ROW EXECUTE FUNCTION set_updated_at();

GRANT SELECT, INSERT, UPDATE ON business_code_sequence TO svc_transaction;

-- 3. Căn cứ đóng tranh chấp tiền cọc ---------------------------------------------
ALTER TABLE escrow_deposit
  ADD COLUMN dispute_closed_at                  timestamptz,
  ADD COLUMN dispute_resolution_kind            text,
  ADD COLUMN dispute_resolution_document_no     text,
  ADD COLUMN dispute_resolution_document_date   date,
  ADD COLUMN dispute_resolution_document_sha256 bytea;
ALTER TABLE escrow_deposit
  ADD CONSTRAINT chk_escrow_dispute_kind CHECK (dispute_resolution_kind IS NULL
    OR dispute_resolution_kind IN ('parties_agreement_notarized', 'court_judgment')),
  ADD CONSTRAINT chk_escrow_dispute_doc_sha CHECK (dispute_resolution_document_sha256 IS NULL
    OR octet_length(dispute_resolution_document_sha256) = 32),
  ADD CONSTRAINT chk_escrow_dispute_closed CHECK (dispute_closed_at IS NULL
    OR (dispute_resolution_kind IS NOT NULL
        AND dispute_resolution_document_no IS NOT NULL
        AND btrim(dispute_resolution_document_no) <> ''
        AND dispute_resolution_document_date IS NOT NULL
        AND dispute_resolution_document_sha256 IS NOT NULL
        AND resolution_basis IS NOT NULL));
COMMENT ON COLUMN escrow_deposit.dispute_resolution_kind IS
  'Căn cứ ra khỏi disputed (BR-045): parties_agreement_notarized hoặc court_judgment. Sàn chỉ ghi nhận, không phán quyết.';
COMMENT ON COLUMN escrow_deposit.dispute_resolution_document_sha256 IS
  'SHA-256 tệp văn bản thoả thuận hoặc bản án, 32 byte. Cách lưu tệp: CC-202.';

-- 4. Gắn bên giao dịch với tài khoản công dân ----------------------------------------
ALTER TABLE case_party
  ADD COLUMN citizen_linked_at    timestamptz,
  ADD COLUMN citizen_link_method  text;
ALTER TABLE case_party
  ADD CONSTRAINT chk_party_link_method CHECK (citizen_link_method IS NULL
    OR citizen_link_method IN ('creator', 'national_id_hash_match')),
  ADD CONSTRAINT chk_party_link_pair CHECK ((citizen_link_method IS NULL) = (citizen_linked_at IS NULL)),
  ADD CONSTRAINT chk_party_link_citizen CHECK (citizen_link_method IS NULL OR citizen_id IS NOT NULL);
COMMENT ON COLUMN case_party.citizen_link_method IS
  'Cách citizen_id được gắn: creator (người lập hồ sơ tự là bên này) hoặc national_id_hash_match (công dân đăng nhập VNeID có băm số định danh khớp, docs/04 QT-C19). Dòng gắn trước T3.C1 để rỗng. CC-204.';
CREATE INDEX idx_party_unlinked_hash ON case_party (national_id_hash)
  WHERE citizen_id IS NULL AND national_id_hash IS NOT NULL;

CALL common.transfer_schema_ownership('transaction');

-- >>>>>>>>>>>>>>>>>>>> nguồn: db/land_parcel/migrations/V013__treasury_queue_tax_tracking.sql

-- =============================================================================
-- Sàn giao dịch đất đai thành phố Cần Thơ — PostgreSQL 16 + PostGIS 3.4
-- db/land_parcel/migrations/V013__treasury_queue_tax_tracking.sql
--
-- Task T3.C1 (hợp đồng dòng tiền và tích hợp sau đợt 3a). ĐỀ XUẤT của tài liệu, không phải bản chốt.
--
-- 1. Hàng đợi e_treasury_ref (docs/01 BR-046, docs/05 mục 5.10) cho dòng đối soát không khớp mã hồ sơ,
--    ghi qua RPC TreasuryService.QueueTreasuryRefMismatch (contracts/proto/.../treasury_service.proto).
--    Bút toán không khớp mã thường KHÔNG có payment_transaction_id, nên hai bút toán khác nhau trùng
--    đích của uq_sync_error_target. Thêm cột khoá treasury_reconciliation_id (transaction.treasury_reconciliation.id,
--    không khoá ngoại vì khác schema) làm biểu thức thứ bảy của uq_sync_error_target, và chỉ mục duy
--    nhất riêng uq_sync_error_treasury_recon cho idempotent theo dòng đối soát (kể cả khi đã đóng).
--    PHÁ TƯƠNG THÍCH với mã đã hợp nhất: services-go/integration-gateway/internal/store/syncjob.go
--    (QueueError) phải thêm
--      COALESCE(treasury_reconciliation_id, '00000000-0000-0000-0000-000000000000'::uuid)
--    vào cuối danh sách biểu thức của ON CONFLICT, nếu không PostgreSQL báo "there is no unique or
--    exclusion constraint matching the ON CONFLICT specification". Ghi ở báo cáo T3.C1.
--    chk_seq_treasury_recon: cột này chỉ có ở dòng e_treasury_ref.
-- 2. tax_declaration_tracking: tờ khai đã nộp sang cơ quan thuế mà chưa có kết quả. integration-gateway
--    ghi khi SubmitTaxDeclaration, tác vụ tax_obligation (sync_job_type có sẵn) thăm dò dòng
--    status = processing và phát tax.notice_received khi có kết quả (docs/05 mục 5.6: gọi bất đồng bộ).
--    Không chứa dữ liệu cá nhân (chỉ mã hồ sơ, mã tờ khai); không chính sách hàng, như sync_job.
--    Khoảng thăm dò và số lần tối đa là cấu hình của integration-gateway: CẦN CHỐT CC-17.
-- 3. integration_call_log.case_code: mã hồ sơ của lần gọi (nếu lời gọi gắn một hồ sơ: tạo yêu cầu thanh
--    toán, tờ khai, hồ sơ công chứng, đề nghị chi), để A-14 lọc theo hồ sơ (gom "Cần sửa hợp đồng" T3.3).
--    Mã hồ sơ không phải dữ liệu cá nhân và không phải nội dung hồ sơ, nên quản trị hệ thống thấy được
--    như các cột siêu dữ liệu khác (ràng buộc 9 không bị chạm). Thêm cột vào bảng cha phân vùng: áp cho
--    mọi phân vùng có và sẽ tạo. Dòng cũ để null.
-- Quyền: svc_integration_gateway S I U bảng mới; svc_land_parcel không có quyền (không phải bảng của
-- land-parcel-service). Cột mới của sync_error_queue thuộc quyền bảng đã cấp.
-- Phụ thuộc: land_parcel V001, V003, V008, V011.
-- =============================================================================

SET search_path TO land_parcel, common, public;

-- 1. Khoá dòng đối soát của hàng đợi e_treasury_ref ---------------------------------
ALTER TABLE sync_error_queue ADD COLUMN treasury_reconciliation_id uuid;  -- tham chiếu transaction.treasury_reconciliation(id), không khoá ngoại
COMMENT ON COLUMN sync_error_queue.treasury_reconciliation_id IS
  'Dòng đối soát Kho bạc của mục e_treasury_ref (BR-046, T3.C1). Chỉ có ở dòng error_code = e_treasury_ref.';
ALTER TABLE sync_error_queue
  ADD CONSTRAINT chk_seq_treasury_recon CHECK (
    treasury_reconciliation_id IS NULL OR error_code = 'e_treasury_ref');

CREATE UNIQUE INDEX uq_sync_error_treasury_recon ON sync_error_queue (treasury_reconciliation_id)
  WHERE treasury_reconciliation_id IS NOT NULL;

DROP INDEX uq_sync_error_target;
CREATE UNIQUE INDEX uq_sync_error_target ON sync_error_queue (
  endpoint_code,
  error_code,
  COALESCE(parcel_id, '00000000-0000-0000-0000-000000000000'::uuid),
  COALESCE(payment_transaction_id, '00000000-0000-0000-0000-000000000000'::uuid),
  COALESCE(ilis_parcel_id, ''),
  COALESCE(reconcile_request_id, '00000000-0000-0000-0000-000000000000'::uuid),
  COALESCE(treasury_reconciliation_id, '00000000-0000-0000-0000-000000000000'::uuid))
  WHERE status IN ('open', 'investigating');

-- 3. Mã hồ sơ trong nhật ký gọi kết nối -----------------------------------------
ALTER TABLE integration_call_log ADD COLUMN case_code text;
ALTER TABLE integration_call_log
  ADD CONSTRAINT chk_icl_case_code CHECK (case_code IS NULL OR case_code ~ '^[A-Z]{2}-[A-Z]{2}-[0-9]{3}-[0-9]{3,4}$');
COMMENT ON COLUMN integration_call_log.case_code IS
  'Mã hồ sơ của lần gọi nếu lời gọi gắn một hồ sơ (T3.C1). Không phải dữ liệu cá nhân.';
CREATE INDEX idx_icl_case_code ON integration_call_log (case_code, occurred_at DESC)
  WHERE case_code IS NOT NULL;

-- 2. Theo dõi tờ khai thuế -------------------------------------------------------
CREATE TABLE tax_declaration_tracking (
  id                    uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  declaration_ref       uuid NOT NULL UNIQUE,
  declaration_id        text,
  case_id               uuid NOT NULL,  -- tham chiếu shared.transaction_case(id), không khoá ngoại
  case_code             text NOT NULL,
  status                text NOT NULL DEFAULT 'processing',
  submitted_at          timestamptz NOT NULL DEFAULT now(),
  last_polled_at        timestamptz,
  next_poll_at          timestamptz NOT NULL DEFAULT now(),
  poll_count            integer NOT NULL DEFAULT 0,
  result_at             timestamptz,
  tax_notice_no         text,
  result_event_id       uuid,  -- integration_outbox_event.id của tax.notice_received đã phát
  created_at            timestamptz NOT NULL DEFAULT now(),
  updated_at            timestamptz NOT NULL DEFAULT now(),
  version               integer NOT NULL DEFAULT 1,
  CONSTRAINT chk_tdt_status CHECK (status IN ('processing', 'determined', 'rejected', 'abandoned')),
  CONSTRAINT chk_tdt_poll_count CHECK (poll_count >= 0),
  CONSTRAINT chk_tdt_result CHECK (
    (status = 'processing' AND result_at IS NULL)
    OR (status = 'determined' AND result_at IS NOT NULL AND tax_notice_no IS NOT NULL)
    OR (status IN ('rejected', 'abandoned') AND result_at IS NOT NULL))
);
COMMENT ON TABLE tax_declaration_tracking IS
  'To khai thue cho ket qua; tac vu tax_obligation tham do va phat tax.notice_received (T3.C1, de xuat). Khong chua du lieu ca nhan.';
COMMENT ON COLUMN tax_declaration_tracking.status IS
  'abandoned: quá số lần thăm dò tối đa (cấu hình, CC-17); ghi nhật ký và cảnh báo, không tự quyết thay cơ quan thuế.';
CREATE INDEX idx_tdt_due ON tax_declaration_tracking (next_poll_at) WHERE status = 'processing';
CREATE INDEX idx_tdt_case ON tax_declaration_tracking (case_id, submitted_at DESC);
CREATE TRIGGER trg_set_updated_at BEFORE UPDATE ON tax_declaration_tracking
  FOR EACH ROW EXECUTE FUNCTION set_updated_at();

GRANT SELECT, INSERT, UPDATE ON tax_declaration_tracking TO svc_integration_gateway;

CALL common.transfer_schema_ownership('land_parcel');

-- >>>>>>>>>>>>>>>>>>>> nguồn: db/reporting/migrations/V004__export_integration_reconciliation.sql

-- =============================================================================
-- Sàn giao dịch đất đai thành phố Cần Thơ — PostgreSQL 16 + PostGIS 3.4
-- db/reporting/migrations/V004__export_integration_reconciliation.sql
--
-- Task T3.C1 (gom "Cần sửa hợp đồng" của T3.1, T3.3). ĐỀ XUẤT của tài liệu, không phải bản chốt.
--
-- chk_export_report_code thêm hai mã cho luồng kết xuất có phê duyệt POST /api/v1/admin/exports:
--   integration_call_log      nhật ký gọi kết nối (QT-IL7). Chỉ siêu dữ liệu, không có nội dung thông
--                             điệp (QT-IL4) và không có dữ liệu cá nhân (includes_personal_data = false).
--                             Quyền integration.log.export. Dưới ngưỡng export_approval_records,
--                             integration-gateway trả thẳng ở POST /admin/integrations/api-calls/export;
--                             vượt ngưỡng thì 422 EXPORT_APPROVAL_REQUIRED và màn A-14 tạo yêu cầu ở đây.
--   treasury_reconciliation   bảng đối soát Kho bạc (A-07). Có nội dung chuyển khoản nguyên văn, có thể
--                             chứa số định danh đã che: includes_personal_data = true. Quyền
--                             treasury.reconcile.read cộng export.small hoặc export.large; quản trị hệ
--                             thống không tạo được (ràng buộc 9).
-- reporting-service thuộc Mốc 4 (T4.1): tới khi đó hai mã chưa có nơi xử lý.
-- Phụ thuộc: reporting V001, V002, V003.
-- =============================================================================

SET search_path TO reporting, common, public;

ALTER TABLE report_export_request DROP CONSTRAINT chk_export_report_code;
ALTER TABLE report_export_request ADD CONSTRAINT chk_export_report_code CHECK (report_code IN
  ('case_volume', 'case_by_admin_unit', 'case_by_type', 'article55_pass_rate',
   'revenue_by_fee_type', 'escrow_balance', 'audit_trail', 'case_list',
   'integration_call_log', 'treasury_reconciliation'));

CALL common.transfer_schema_ownership('reporting');

-- >>>>>>>>>>>>>>>>>>>> nguồn: db/transaction/migrations/V009__party_unique_fee_roles.sql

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

-- >>>>>>>>>>>>>>>>>>>> nguồn: db/shared/migrations/V005__case_current_certificate.sql

-- =============================================================================
-- Sàn giao dịch đất đai thành phố Cần Thơ — PostgreSQL 16 + PostGIS 3.4
-- db/shared/migrations/V005__case_current_certificate.sql
--
-- Task T3.C3 (hợp đồng sau đợt 3c, từ báo cáo T3.7). ĐỀ XUẤT của tài liệu, không phải bản chốt.
--
-- transaction_case.current_certificate_id: Giấy chứng nhận hiện có của thửa lúc lập hồ sơ (land_parcel.certificate.id,
-- status = issued). docs/04 QT-F15a đòi new_certificate_id của complete-registration "khác Giấy chứng nhận hiện có
-- lúc lập hồ sơ" (details issue same_as_current) nhưng trước migration này không lưu được giấy đó: đọc lại danh sách
-- certificates lúc hoàn tất thì giấy cũ có thể đã chuyển replaced, giấy mới đã issued, không biết giấy nào là cũ.
--
-- 1. Cột current_certificate_id uuid, null được. transaction-service ghi một lần khi tạo hồ sơ (POST /cases), lấy
--    từ LandParcelService.GetParcel (certificates status = issued). Thửa có nhiều giấy issued hoặc không có giấy issued:
--    để null (docs/04 QT-F15a). Tham chiếu land_parcel.certificate(id), không khoá ngoại (khác schema, như
--    new_certificate_id).
-- 2. chk_case_new_certificate_differs: new_certificate_id khác current_certificate_id khi cả hai có giá trị. Hồ sơ
--    lập trước migration này có current_certificate_id null: không bị kiểm (service cũng bỏ kiểm same_as_current).
-- 3. trg_case_current_certificate_immutable_upd: đã ghi thì không đổi, không xoá về null (giấy "hiện có lúc lập hồ
--    sơ" là sự kiện quá khứ). Chỉ trigger UPDATE: INSERT ghi tuỳ ý, DELETE không áp dụng.
-- Không backfill: chỉ dữ liệu máy phát triển, chưa có môi trường vận hành.
-- Quyền: cột mới của bảng đã cấp SELECT, INSERT, UPDATE cho svc_transaction (shared V002). Chính sách hàng không đổi.
-- Phụ thuộc: shared V001, V002.
-- =============================================================================

SET search_path TO shared, common, public;

ALTER TABLE transaction_case ADD COLUMN current_certificate_id uuid;  -- tham chiếu land_parcel.certificate(id), đồng bộ qua sự kiện, không khoá ngoại
COMMENT ON COLUMN transaction_case.current_certificate_id IS
  'Giấy chứng nhận hiện có (status issued) của thửa lúc lập hồ sơ; null khi thửa không có đúng một giấy issued hoặc hồ sơ lập trước T3.C3. Ghi một lần, không đổi. Kiểm same_as_current của QT-F15a. T3.C3, đề xuất.';

ALTER TABLE transaction_case
  ADD CONSTRAINT chk_case_new_certificate_differs CHECK (
    new_certificate_id IS NULL OR current_certificate_id IS NULL
    OR new_certificate_id <> current_certificate_id);

CREATE OR REPLACE FUNCTION check_case_current_certificate_immutable() RETURNS trigger
LANGUAGE plpgsql AS $$
BEGIN
  IF OLD.current_certificate_id IS NOT NULL
     AND NEW.current_certificate_id IS DISTINCT FROM OLD.current_certificate_id THEN
    RAISE EXCEPTION
      'transaction_case: current_certificate_id da ghi luc lap ho so, khong doi duoc (ho so %)', OLD.id
      USING ERRCODE = 'check_violation';
  END IF;
  RETURN NEW;
END;
$$;
COMMENT ON FUNCTION check_case_current_certificate_immutable() IS
  'current_certificate_id đã ghi thì không đổi, không xoá (T3.C3, đề xuất).';
CREATE TRIGGER trg_case_current_certificate_immutable_upd
  BEFORE UPDATE OF current_certificate_id ON transaction_case
  FOR EACH ROW EXECUTE FUNCTION check_case_current_certificate_immutable();

-- >>>>>>>>>>>>>>>>>>>> nguồn: db/land_parcel/migrations/V014__parcel_open_case.sql

-- =============================================================================
-- Sàn giao dịch đất đai thành phố Cần Thơ — PostgreSQL 16 + PostGIS 3.4
-- db/land_parcel/migrations/V014__parcel_open_case.sql
--
-- Task T4.C0 (mở Mốc 4, hợp đồng treo sau V3). ĐỀ XUẤT của tài liệu, không phải bản chốt.
--
-- Nguồn của MyParcel.open_case ở GET /me/parcels, GET /me/parcels/{parcel_code}
-- (land-parcel-service, docs/04 QT-P7). land-parcel-service không đọc hồ sơ (docs/04 QT-R8) và
-- không gọi ngược transaction-service; nó giữ bản chiếu các hồ sơ đang mở của từng thửa, ghi khi
-- nhận gRPC LandParcelService.SetParcelCaseHold có case_id, case_code và case_ended (proto thêm
-- ở cùng task):
--   case_ended = false  -> thêm dòng (parcel_id, case_id) nếu chưa có (ON CONFLICT DO NOTHING);
--   case_ended = true   -> xoá dòng (parcel_id, case_id);
--   has_open_case = false -> xoá mọi dòng của thửa;
--   case_ended vắng     -> không đổi bảng này (lời gọi cũ, lời gọi sau restriction.released).
-- Chỉ có khoá và mã hồ sơ: không có trạng thái, bước, các bên hay dữ liệu cá nhân. Mã hồ sơ đã
-- hiện trong trade_status_reason của thửa, nên bảng không mở thêm thông tin nào cho công dân.
-- Xoá dòng ở đây là xoá bản chiếu, không phải xoá dữ liệu nghiệp vụ (hồ sơ vẫn ở transaction_case).
--
-- Không khoá ngoại tới shared.transaction_case: bảng đó thuộc transaction-service (ADR-001 hệ quả 1),
-- như cột treasury_reconciliation_id ở V013.
--
-- Quyền: svc_land_parcel S I D (không U: dòng chỉ thêm hoặc xoá). Chính sách hàng như certificate:
-- phiên cán bộ, phiên system theo phạm vi của shared.land_parcel; công dân đọc dòng của thửa mình
-- đang đứng tên.
-- Phụ thuộc: common V002, land_parcel V003, shared V001, V002.
-- =============================================================================

SET search_path TO land_parcel, common, public;

CREATE TABLE parcel_open_case (
  parcel_id   uuid        NOT NULL REFERENCES shared.land_parcel (id),
  case_id     uuid        NOT NULL,  -- shared.transaction_case.id, không khoá ngoại (khác chủ)
  case_code   text        NOT NULL,
  held_at     timestamptz NOT NULL DEFAULT now(),
  PRIMARY KEY (parcel_id, case_id),
  CONSTRAINT chk_poc_case_code CHECK (length(btrim(case_code)) > 0 AND case_code = btrim(case_code))
);

COMMENT ON TABLE parcel_open_case IS
  'Bản chiếu hồ sơ đang mở của thửa, ghi qua SetParcelCaseHold (T4.C0, đề xuất). Nguồn MyParcel.open_case.';
COMMENT ON COLUMN parcel_open_case.case_id IS 'shared.transaction_case.id, không khoá ngoại.';
COMMENT ON COLUMN parcel_open_case.case_code IS 'transaction_case.case_code tại thời điểm mở hồ sơ.';
COMMENT ON COLUMN parcel_open_case.held_at IS 'Thời điểm land-parcel-service nhận lời gọi mở.';

CREATE INDEX idx_poc_parcel_held ON parcel_open_case (parcel_id, held_at DESC);

GRANT SELECT, INSERT, DELETE ON parcel_open_case TO svc_land_parcel;

ALTER TABLE parcel_open_case ENABLE ROW LEVEL SECURITY;
ALTER TABLE parcel_open_case FORCE ROW LEVEL SECURITY;

CREATE POLICY p_parcel_open_case_scope ON parcel_open_case
  USING (common.app_scope_reader()
         AND EXISTS (SELECT 1 FROM shared.land_parcel p WHERE p.id = parcel_open_case.parcel_id))
  WITH CHECK (common.app_scope_reader()
              AND EXISTS (SELECT 1 FROM shared.land_parcel p WHERE p.id = parcel_open_case.parcel_id));
CREATE POLICY p_parcel_open_case_citizen ON parcel_open_case FOR SELECT
  USING (EXISTS (SELECT 1 FROM parcel_owner o
                  WHERE o.parcel_id = parcel_open_case.parcel_id
                    AND o.citizen_id = common.app_citizen_id()
                    AND o.valid_to IS NULL));

CALL common.transfer_schema_ownership('land_parcel');

-- >>>>>>>>>>>>>>>>>>>> nguồn: db/blockchain/migrations/V006__privacy_request_decision.sql

-- =============================================================================
-- Sàn giao dịch đất đai thành phố Cần Thơ — PostgreSQL 16 + PostGIS 3.4
-- db/blockchain/migrations/V006__privacy_request_decision.sql
--
-- Task T4.C0 (gom "Cần sửa hợp đồng" của T4.2 identity). ĐỀ XUẤT của tài liệu, không phải bản chốt.
--
-- ledger_record_type thêm 'privacy_request_decision': quyết định trả lời (respond) hoặc từ chối (refuse)
-- một yêu cầu của chủ thể dữ liệu (docs/04 mục 3.21, QT-PR12). Đây là quyết định hành chính có người
-- quyết định, nên phải ghi mốc (CLAUDE.md ràng buộc 6; docs/09 mục 9.6 "Vào thời điểm nào").
-- Giá trị đặt SAU giá trị cũ để số thứ tự trong .proto (gddd.blockchain.v1.LedgerRecordType) không đổi
-- (thêm LEDGER_RECORD_TYPE_PRIVACY_REQUEST_DECISION = 10).
--
-- Cách làm như transaction V009 (lease_rent_cycle): đổi tên kiểu cũ, tạo kiểu mới cùng tên bằng CREATE
-- TYPE, đổi kiểu bốn cột, xoá kiểu cũ. Không dùng ALTER TYPE ... ADD VALUE vì giá trị thêm bằng ADD VALUE
-- không dùng được trong cùng giao dịch nạp và các script kiểm đọc enum từ CREATE TYPE (bản sau thắng).
-- Đổi kiểu cột không chạy trigger hàng (forbid_update_delete của bảng bất biến không bị chạm); chỉ mục
-- trên các cột này được dựng lại tự động.
-- Phụ thuộc: blockchain V001, V003 (audit_log.ledger_record_type), V005 (verification_code).
-- =============================================================================

SET search_path TO blockchain, common, public;

ALTER TYPE ledger_record_type RENAME TO ledger_record_type_v001;
CREATE TYPE ledger_record_type AS ENUM (
  'case_approval', 'case_rejection', 'case_step_change', 'legal_data_change',
  'restriction_add', 'restriction_remove', 'sync_error_resolution',
  'retention_destruction', 'periodic_report_finalize', 'privacy_request_decision');

ALTER TABLE transaction_hash_chain
  ALTER COLUMN record_type TYPE ledger_record_type USING record_type::text::ledger_record_type;
ALTER TABLE anchor_record_link
  ALTER COLUMN record_type TYPE ledger_record_type USING record_type::text::ledger_record_type;
ALTER TABLE verification_code
  ALTER COLUMN record_type TYPE ledger_record_type USING record_type::text::ledger_record_type;
ALTER TABLE audit_log
  ALTER COLUMN ledger_record_type TYPE ledger_record_type USING ledger_record_type::text::ledger_record_type;

DROP TYPE ledger_record_type_v001;

COMMENT ON TYPE ledger_record_type IS
  'Loại bản ghi bắt buộc ghi mốc, danh sách đóng mười giá trị (T4.C0 thêm privacy_request_decision, đề xuất).';

CALL common.transfer_schema_ownership('blockchain');

-- >>>>>>>>>>>>>>>>>>>> nguồn: db/transaction/migrations/V010__anchor_immediate_privacy.sql

-- =============================================================================
-- Sàn giao dịch đất đai thành phố Cần Thơ — PostgreSQL 16 + PostGIS 3.4
-- db/transaction/migrations/V010__anchor_immediate_privacy.sql
--
-- Task T4.C0 (gom "Cần sửa hợp đồng" của T4.2 identity). ĐỀ XUẤT của tài liệu, không phải bản chốt.
-- Thêm 'privacy_request_decision' (blockchain V006) vào GIÁ TRỊ của khoá anchor_immediate: quyết định trả
-- lời hoặc từ chối yêu cầu của chủ thể dữ liệu ghi mốc ngay, không chờ lô, vì thời hạn 72 giờ là luật
-- định và công dân cần mã xác minh của chính quyết định đó.
-- CHƯA đưa vào tập tối thiểu mà guard_system_setting giữ: tập đó phải khớp năm nơi (docs/09 mục 9.6,
-- kiem-tra-ghi-moc-tuc-thoi.py), trong đó hai nơi là mã service (services-go/blockchain MandatoryImmediate,
-- libs/dotnet/Gddd.Outbox MandatoryImmediateTypes). Đưa vào tập tối thiểu ở task sau khi hai nơi đó đã sửa.
-- Đây là thêm loại vào lớp tức thời, không phải cờ bật tắt ghi mốc (CLAUDE.md ràng buộc 6).
-- Phụ thuộc: transaction V004, blockchain V006.
-- =============================================================================

SET search_path TO transaction, common, public;

WITH cur AS (
  SELECT value AS old_value FROM system_setting WHERE key = 'anchor_immediate'
), upd AS (
  UPDATE system_setting s
     SET value = (SELECT jsonb_agg(DISTINCT e ORDER BY e)
                    FROM jsonb_array_elements_text(s.value || '["privacy_request_decision"]'::jsonb) AS e)
   WHERE s.key = 'anchor_immediate'
     AND NOT s.value @> '["privacy_request_decision"]'::jsonb
  RETURNING s.value AS new_value
)
INSERT INTO system_setting_history (setting_key, old_value, new_value, change_note, changed_by_label)
SELECT 'anchor_immediate', cur.old_value, upd.new_value,
       'Migration transaction V010 (T4.C0): thêm privacy_request_decision (quyết định trả lời, từ chối yêu cầu của chủ thể dữ liệu), đề xuất.',
       'migration'
  FROM cur, upd;

-- >>>>>>>>>>>>>>>>>>>> nguồn: db/blockchain/migrations/V007__retention_legal_hold.sql

-- =============================================================================
-- Sàn giao dịch đất đai thành phố Cần Thơ — PostgreSQL 16 + PostGIS 3.4
-- db/blockchain/migrations/V007__retention_legal_hold.sql
--
-- Task T4.C1 (hợp đồng sau T4.3 document-service). ĐỀ XUẤT của tài liệu, không phải bản chốt.
--
-- ledger_record_type thêm 'retention_legal_hold': quyết định đặt hoặc gỡ cờ giữ lại vì lý do pháp lý của một
-- hồ sơ (document.retention_legal_hold, docs/04 mục 3.22 QT-RT9). Cờ quyết định tài liệu có bị tiêu huỷ hay
-- không, có người quyết định (lãnh đạo đơn vị), nên phải ghi mốc (CLAUDE.md ràng buộc 6; docs/09 mục 9.6).
-- Giá trị đặt SAU giá trị cũ để số thứ tự trong .proto không đổi (LEDGER_RECORD_TYPE_RETENTION_LEGAL_HOLD = 11).
-- Ghi theo lô (không thêm vào anchor_immediate).
--
-- Cách làm như blockchain V006: đổi tên kiểu cũ, tạo kiểu mới cùng tên, đổi kiểu bốn cột, xoá kiểu cũ.
-- Phụ thuộc: blockchain V006.
-- =============================================================================

SET search_path TO blockchain, common, public;

ALTER TYPE ledger_record_type RENAME TO ledger_record_type_v006;
CREATE TYPE ledger_record_type AS ENUM (
  'case_approval', 'case_rejection', 'case_step_change', 'legal_data_change',
  'restriction_add', 'restriction_remove', 'sync_error_resolution',
  'retention_destruction', 'periodic_report_finalize', 'privacy_request_decision',
  'retention_legal_hold');

ALTER TABLE transaction_hash_chain
  ALTER COLUMN record_type TYPE ledger_record_type USING record_type::text::ledger_record_type;
ALTER TABLE anchor_record_link
  ALTER COLUMN record_type TYPE ledger_record_type USING record_type::text::ledger_record_type;
ALTER TABLE verification_code
  ALTER COLUMN record_type TYPE ledger_record_type USING record_type::text::ledger_record_type;
ALTER TABLE audit_log
  ALTER COLUMN ledger_record_type TYPE ledger_record_type USING ledger_record_type::text::ledger_record_type;

DROP TYPE ledger_record_type_v006;

COMMENT ON TYPE ledger_record_type IS
  'Loại bản ghi bắt buộc ghi mốc, danh sách đóng mười một giá trị (T4.C1 thêm retention_legal_hold, đề xuất).';

CALL common.transfer_schema_ownership('blockchain');

-- >>>>>>>>>>>>>>>>>>>> nguồn: db/document/migrations/V007__retention_hold_history.sql

-- =============================================================================
-- Sàn giao dịch đất đai thành phố Cần Thơ — PostgreSQL 16 + PostGIS 3.4
-- db/document/migrations/V007__retention_hold_history.sql
--
-- Task T4.C1 (hợp đồng sau T4.3 document-service). ĐỀ XUẤT của tài liệu, không phải bản chốt.
-- docs/04 mục 3.22 QT-RT5, QT-RT7–QT-RT12; docs/03 mục 10.14, 10.14a, 10.15, 10.15a; docs/09 mục 9.11.
--
-- 1. document_type.retention_policy_code: loại giấy tờ áp dòng danh mục thời hạn nào (thay ánh xạ trong cấu
--    hình của T4.3, CẦN CHỐT T4.3-RETENTION-MAPPING). Rỗng = loại giấy tờ chưa được gắn thời hạn, tiến trình
--    nền không lập mục đến hạn nào cho loại đó (QT-RT6: Sở chưa trả lời thời hạn).
-- 2. retention_policy_history: lịch sử phiên bản của danh mục, mỗi lần thêm hoặc sửa một dòng ghi một bản
--    chụp (trigger AFTER INSERT và AFTER UPDATE tách riêng). Bảng chỉ thêm. retention_policy không xoá được,
--    không đổi mã, và mỗi lần sửa phải tăng version (QT-RT5: biết mục nào đã tính theo phiên bản nào).
--    retention_due_item.policy_version ghi phiên bản đã dùng để tính hạn.
-- 3. retention_legal_hold: cờ giữ lại vì lý do pháp lý đặt ở MỨC HỒ SƠ (docs/07 A-18: lan sang toàn bộ giấy tờ
--    của hồ sơ), đặt và gỡ có lý do, người quyết định; mỗi hồ sơ tối đa một cờ đang hiệu lực. Chỉ một chuyển:
--    đang hiệu lực -> đã gỡ; không xoá. retention_due_item thêm lý do gỡ và mã cờ đã giữ mục.
--    Không xác nhận tiêu huỷ được giấy tờ của hồ sơ đang có cờ (trigger trg_rdi_hold_blocks_destroy, hàm
--    SECURITY DEFINER chủ gddd_integrity để không phụ thuộc phạm vi địa bàn của phiên).
-- 4. case_document.destroyed_at, destroyed_by_due_item_id: dấu "đã tiêu huỷ" (tệp đã xoá khỏi kho đối tượng,
--    dòng giữ lại làm dấu vết). Đã đặt thì không bỏ, không đổi. Đường tải giấy tờ đã tiêu huỷ trả
--    410 DOCUMENT_DESTROYED (docs/04 mục 1.5).
-- 5. Chính sách hàng cho retention_due_item và retention_legal_hold theo admin_unit_code (CLAUDE.md ràng buộc
--    10): cán bộ trong phạm vi, tiến trình nền (system). Quản trị hệ thống không thấy dòng nào (ràng buộc 9,
--    app_scope_reader loại system_admin).
-- Trigger tách theo sự kiện (INSERT, UPDATE, DELETE riêng).
-- Phụ thuộc: common V001 (forbid_update_delete), V002 (hàm ngữ cảnh phiên, gddd_integrity), document V001–V003.
-- =============================================================================

SET search_path TO document, common, public;

-- -----------------------------------------------------------------------------
-- 1. Nối loại giấy tờ với dòng danh mục thời hạn
-- -----------------------------------------------------------------------------
ALTER TABLE document_type ADD COLUMN IF NOT EXISTS retention_policy_code text REFERENCES retention_policy(code);
COMMENT ON COLUMN document_type.retention_policy_code IS
  'Dòng danh mục thời hạn lưu trữ áp cho loại giấy tờ (T4.C1, đề xuất). Rỗng: chưa gắn, không lập mục đến hạn (QT-RT6).';

-- -----------------------------------------------------------------------------
-- 2. Lịch sử phiên bản danh mục thời hạn
-- -----------------------------------------------------------------------------
CREATE TABLE retention_policy_history (
  id                  uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  policy_code         text NOT NULL REFERENCES retention_policy(code),
  policy_version      integer NOT NULL,
  operation           text NOT NULL,
  name                text NOT NULL,
  document_group      text NOT NULL,
  retention_months    integer,
  is_permanent        boolean NOT NULL,
  start_event         retention_start_event NOT NULL,
  action_on_expiry    retention_expiry_action NOT NULL,
  legal_basis         text NOT NULL,
  effective_from      date NOT NULL,
  effective_to        date,
  changed_by          uuid,  -- tham chiếu identity.officer(id), đồng bộ qua sự kiện, không khoá ngoại
  changed_at          timestamptz NOT NULL DEFAULT now(),
  CONSTRAINT uq_rph_version UNIQUE (policy_code, policy_version),
  CONSTRAINT chk_rph_operation CHECK (operation IN ('insert', 'update'))
);
COMMENT ON TABLE retention_policy_history IS
  'Bản chụp mỗi phiên bản của retention_policy (QT-RT5, T4.C1, đề xuất). Chỉ thêm, ghi bằng trigger.';

CREATE OR REPLACE FUNCTION record_retention_policy_history() RETURNS trigger
LANGUAGE plpgsql AS $$
BEGIN
  INSERT INTO document.retention_policy_history (
    policy_code, policy_version, operation, name, document_group, retention_months, is_permanent,
    start_event, action_on_expiry, legal_basis, effective_from, effective_to, changed_by)
  VALUES (
    NEW.code, NEW.version, lower(TG_OP), NEW.name, NEW.document_group, NEW.retention_months, NEW.is_permanent,
    NEW.start_event, NEW.action_on_expiry, NEW.legal_basis, NEW.effective_from, NEW.effective_to, NEW.updated_by);
  RETURN NULL;
END;
$$;
CREATE TRIGGER trg_retention_policy_history_ins AFTER INSERT ON retention_policy
  FOR EACH ROW EXECUTE FUNCTION record_retention_policy_history();
CREATE TRIGGER trg_retention_policy_history_upd AFTER UPDATE ON retention_policy
  FOR EACH ROW EXECUTE FUNCTION record_retention_policy_history();

CREATE TRIGGER trg_rph_no_update BEFORE UPDATE ON retention_policy_history
  FOR EACH ROW EXECUTE FUNCTION forbid_update_delete();
CREATE TRIGGER trg_rph_no_delete BEFORE DELETE ON retention_policy_history
  FOR EACH ROW EXECUTE FUNCTION forbid_update_delete();

-- Sửa một dòng danh mục: không đổi mã, phải tăng version (mỗi phiên bản một bản chụp).
CREATE OR REPLACE FUNCTION guard_retention_policy_update() RETURNS trigger
LANGUAGE plpgsql AS $$
BEGIN
  IF NEW.code IS DISTINCT FROM OLD.code THEN
    RAISE EXCEPTION 'retention_policy %: khong doi ma dong danh muc', OLD.code
      USING ERRCODE = 'check_violation';
  END IF;
  IF NEW.version <= OLD.version THEN
    RAISE EXCEPTION 'retention_policy %: moi lan sua phai tang version (QT-RT5)', OLD.code
      USING ERRCODE = 'check_violation';
  END IF;
  RETURN NEW;
END;
$$;
CREATE TRIGGER trg_retention_policy_guard_upd BEFORE UPDATE ON retention_policy
  FOR EACH ROW EXECUTE FUNCTION guard_retention_policy_update();
CREATE TRIGGER trg_retention_policy_no_delete BEFORE DELETE ON retention_policy
  FOR EACH ROW EXECUTE FUNCTION forbid_update_delete();

-- Dòng đã có trước migration này: ghi bản chụp phiên bản hiện tại (cơ sở dữ liệu trống thì không có dòng nào).
INSERT INTO retention_policy_history (
  policy_code, policy_version, operation, name, document_group, retention_months, is_permanent,
  start_event, action_on_expiry, legal_basis, effective_from, effective_to, changed_by)
SELECT code, version, 'insert', name, document_group, retention_months, is_permanent,
       start_event, action_on_expiry, legal_basis, effective_from, effective_to, updated_by
  FROM retention_policy;

ALTER TABLE retention_due_item ADD COLUMN IF NOT EXISTS policy_version integer;
COMMENT ON COLUMN retention_due_item.policy_version IS
  'Phiên bản retention_policy đã dùng để tính hạn (retention_policy_history). Hạn đã tính giữ nguyên khi danh mục đổi (QT-RT5).';

-- -----------------------------------------------------------------------------
-- 3. Cờ giữ lại vì lý do pháp lý, mức hồ sơ
-- -----------------------------------------------------------------------------
CREATE TABLE retention_legal_hold (
  id                      uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  case_id                 uuid NOT NULL,  -- tham chiếu shared.transaction_case(id), đồng bộ qua sự kiện, không khoá ngoại
  case_code               text NOT NULL,
  admin_unit_code         text NOT NULL,  -- tham chiếu land_parcel.admin_unit(code); lấy từ CaseAccessService lúc đặt cờ
  reason                  text NOT NULL,
  basis_document_no       text,
  set_by_officer_id       uuid NOT NULL,  -- tham chiếu identity.officer(id), đồng bộ qua sự kiện, không khoá ngoại
  set_at                  timestamptz NOT NULL DEFAULT now(),
  released_by_officer_id  uuid,  -- tham chiếu identity.officer(id), đồng bộ qua sự kiện, không khoá ngoại
  released_at             timestamptz,
  release_reason          text,
  created_at              timestamptz NOT NULL DEFAULT now(),
  updated_at              timestamptz NOT NULL DEFAULT now(),
  version                 integer NOT NULL DEFAULT 1,
  CONSTRAINT chk_rlh_reason CHECK (btrim(reason) <> ''),
  CONSTRAINT chk_rlh_case_code CHECK (btrim(case_code) <> ''),
  CONSTRAINT chk_rlh_basis CHECK (basis_document_no IS NULL OR btrim(basis_document_no) <> ''),
  CONSTRAINT chk_rlh_release CHECK (
    (released_at IS NULL AND released_by_officer_id IS NULL AND release_reason IS NULL)
    OR (released_at IS NOT NULL AND released_by_officer_id IS NOT NULL
        AND release_reason IS NOT NULL AND btrim(release_reason) <> '')),
  CONSTRAINT chk_rlh_release_after CHECK (released_at IS NULL OR released_at >= set_at)
);
COMMENT ON TABLE retention_legal_hold IS
  'Cờ giữ lại vì lý do pháp lý ở mức hồ sơ (docs/09 mục 9.11, docs/07 A-18; T4.C1, đề xuất). Lan sang mọi giấy tờ của hồ sơ.';
-- Mỗi hồ sơ tối đa một cờ đang hiệu lực.
CREATE UNIQUE INDEX uq_rlh_active_case ON retention_legal_hold (case_id) WHERE released_at IS NULL;
CREATE INDEX idx_rlh_unit ON retention_legal_hold (admin_unit_code, released_at);
CREATE TRIGGER trg_set_updated_at BEFORE UPDATE ON retention_legal_hold
  FOR EACH ROW EXECUTE FUNCTION set_updated_at();

-- Chỉ một chuyển: đang hiệu lực -> đã gỡ. Cột lúc đặt cờ không đổi.
CREATE OR REPLACE FUNCTION guard_retention_legal_hold_update() RETURNS trigger
LANGUAGE plpgsql AS $$
BEGIN
  IF OLD.released_at IS NOT NULL THEN
    RAISE EXCEPTION 'retention_legal_hold %: co da go, khong sua', OLD.id
      USING ERRCODE = 'check_violation';
  END IF;
  IF NEW.case_id IS DISTINCT FROM OLD.case_id OR NEW.case_code IS DISTINCT FROM OLD.case_code
     OR NEW.admin_unit_code IS DISTINCT FROM OLD.admin_unit_code OR NEW.reason IS DISTINCT FROM OLD.reason
     OR NEW.basis_document_no IS DISTINCT FROM OLD.basis_document_no
     OR NEW.set_by_officer_id IS DISTINCT FROM OLD.set_by_officer_id OR NEW.set_at IS DISTINCT FROM OLD.set_at THEN
    RAISE EXCEPTION 'retention_legal_hold %: chi ghi duoc cot go co', OLD.id
      USING ERRCODE = 'check_violation';
  END IF;
  RETURN NEW;
END;
$$;
CREATE TRIGGER trg_rlh_guard_upd BEFORE UPDATE ON retention_legal_hold
  FOR EACH ROW EXECUTE FUNCTION guard_retention_legal_hold_update();
CREATE TRIGGER trg_rlh_no_delete BEFORE DELETE ON retention_legal_hold
  FOR EACH ROW EXECUTE FUNCTION forbid_update_delete();

ALTER TABLE retention_due_item ADD COLUMN IF NOT EXISTS legal_hold_id uuid REFERENCES retention_legal_hold(id);
ALTER TABLE retention_due_item ADD COLUMN IF NOT EXISTS legal_hold_release_reason text;
ALTER TABLE retention_due_item ADD CONSTRAINT chk_rdi_hold_release CHECK (
  legal_hold_released_at IS NULL
  OR (legal_hold_released_by IS NOT NULL AND legal_hold_release_reason IS NOT NULL
      AND btrim(legal_hold_release_reason) <> ''));
COMMENT ON COLUMN retention_due_item.legal_hold_id IS
  'Cờ mức hồ sơ (retention_legal_hold) đang hoặc đã giữ mục này (T4.C1, đề xuất).';

-- -----------------------------------------------------------------------------
-- 4. Dấu "đã tiêu huỷ" trên giấy tờ
-- -----------------------------------------------------------------------------
ALTER TABLE case_document ADD COLUMN IF NOT EXISTS destroyed_at timestamptz;
ALTER TABLE case_document ADD COLUMN IF NOT EXISTS destroyed_by_due_item_id uuid REFERENCES retention_due_item(id);
ALTER TABLE case_document ADD CONSTRAINT chk_doc_destroyed CHECK (
  (destroyed_at IS NULL) = (destroyed_by_due_item_id IS NULL));
COMMENT ON COLUMN case_document.destroyed_at IS
  'Thời điểm tệp bị tiêu huỷ theo quyết định ở retention_due_item (T4.C1, đề xuất). Dòng giữ lại; đường tải trả 410 DOCUMENT_DESTROYED.';

CREATE OR REPLACE FUNCTION guard_case_document_destroyed() RETURNS trigger
LANGUAGE plpgsql AS $$
BEGIN
  IF OLD.destroyed_at IS NOT NULL
     AND (NEW.destroyed_at IS DISTINCT FROM OLD.destroyed_at
          OR NEW.destroyed_by_due_item_id IS DISTINCT FROM OLD.destroyed_by_due_item_id) THEN
    RAISE EXCEPTION 'Giấy tờ % đã tiêu huỷ: không bỏ, không đổi dấu tiêu huỷ', OLD.id
      USING ERRCODE = 'check_violation';
  END IF;
  RETURN NEW;
END;
$$;
CREATE TRIGGER trg_case_document_destroyed BEFORE UPDATE OF destroyed_at, destroyed_by_due_item_id
  ON case_document FOR EACH ROW EXECUTE FUNCTION guard_case_document_destroyed();

-- -----------------------------------------------------------------------------
-- 5. Không xác nhận tiêu huỷ giấy tờ của hồ sơ đang có cờ giữ lại
-- -----------------------------------------------------------------------------
GRANT USAGE ON SCHEMA document TO gddd_integrity;
GRANT SELECT (id, case_id) ON case_document TO gddd_integrity;
GRANT SELECT (case_id, released_at) ON retention_legal_hold TO gddd_integrity;

CREATE OR REPLACE FUNCTION retention_case_on_hold(p_target_type text, p_target_id uuid) RETURNS boolean
LANGUAGE sql
STABLE
SECURITY DEFINER
SET search_path = document, pg_catalog
AS $$
  SELECT p_target_type = 'case_document'
     AND EXISTS (SELECT 1
                   FROM case_document d
                   JOIN retention_legal_hold h ON h.case_id = d.case_id AND h.released_at IS NULL
                  WHERE d.id = p_target_id)
$$;
COMMENT ON FUNCTION retention_case_on_hold(text, uuid) IS
  'Đối tượng thuộc hồ sơ đang có cờ giữ lại vì lý do pháp lý; không lọc theo phạm vi phiên (T4.C1). Chủ gddd_integrity.';

CREATE OR REPLACE FUNCTION guard_retention_due_item_hold() RETURNS trigger
LANGUAGE plpgsql AS $$
BEGIN
  IF NEW.status IN ('confirmed', 'destroyed') AND NEW.status IS DISTINCT FROM OLD.status
     AND document.retention_case_on_hold(NEW.target_type, NEW.target_id) THEN
    RAISE EXCEPTION 'retention_due_item %: ho so dang co co giu lai vi ly do phap ly, khong tieu huy', NEW.id
      USING ERRCODE = 'check_violation';
  END IF;
  RETURN NEW;
END;
$$;
CREATE TRIGGER trg_rdi_hold_blocks_destroy BEFORE UPDATE OF status ON retention_due_item
  FOR EACH ROW EXECUTE FUNCTION guard_retention_due_item_hold();

-- -----------------------------------------------------------------------------
-- 6. Quyền và chính sách hàng
-- -----------------------------------------------------------------------------
GRANT SELECT, INSERT ON retention_policy_history TO svc_document;
GRANT SELECT, INSERT, UPDATE ON retention_legal_hold TO svc_document;

ALTER TABLE retention_due_item ENABLE ROW LEVEL SECURITY;
ALTER TABLE retention_due_item FORCE ROW LEVEL SECURITY;
CREATE POLICY p_rdi_scope ON retention_due_item
  USING (common.app_unit_in_scope(admin_unit_code))
  WITH CHECK (common.app_unit_in_scope(admin_unit_code));
CREATE POLICY p_rdi_system ON retention_due_item
  USING (common.app_actor_kind() = 'system')
  WITH CHECK (common.app_actor_kind() = 'system');

ALTER TABLE retention_legal_hold ENABLE ROW LEVEL SECURITY;
ALTER TABLE retention_legal_hold FORCE ROW LEVEL SECURITY;
CREATE POLICY p_rlh_scope ON retention_legal_hold
  USING (common.app_unit_in_scope(admin_unit_code))
  WITH CHECK (common.app_unit_in_scope(admin_unit_code));
CREATE POLICY p_rlh_system ON retention_legal_hold
  USING (common.app_actor_kind() = 'system')
  WITH CHECK (common.app_actor_kind() = 'system');

CALL common.transfer_schema_ownership('document');

-- Sau khi chuyển chủ: hàm kiểm cờ thuộc gddd_integrity (không chịu chính sách hàng), chỉ svc_document và chủ
-- trigger gọi được.
ALTER FUNCTION retention_case_on_hold(text, uuid) OWNER TO gddd_integrity;
REVOKE ALL ON FUNCTION retention_case_on_hold(text, uuid) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION retention_case_on_hold(text, uuid) TO svc_document, gddd_owner;

-- >>>>>>>>>>>>>>>>>>>> nguồn: db/transaction/migrations/V011__anchor_immediate_privacy_mandatory.sql

-- =============================================================================
-- Sàn giao dịch đất đai thành phố Cần Thơ — PostgreSQL 16 + PostGIS 3.4
-- db/transaction/migrations/V011__anchor_immediate_privacy_mandatory.sql
--
-- Task T4.C1 (bổ sung từ báo cáo T4.9). ĐỀ XUẤT của tài liệu, không phải bản chốt.
-- Đưa 'privacy_request_decision' vào TẬP TỐI THIỂU mà guard_system_setting giữ cho khoá anchor_immediate
-- (transaction V010 mới thêm vào giá trị). Thời hạn 72 giờ là luật định và công dân cần mã xác minh của chính
-- quyết định, nên không để cấu hình bớt loại này khỏi lớp ghi tức thời. Tập bắt buộc phải khớp năm nơi
-- (docs/09 mục 9.6, docs/03 mục 10.x dấu máy đọc, kiem-tra-ghi-moc-tuc-thoi.py, services-go/blockchain
-- MandatoryImmediate và GDDD_ANCHOR_IMMEDIATE_TYPES, libs/dotnet/Gddd.Outbox AuditRecorder.MandatoryImmediateTypes).
-- Hai nơi mã nguồn cập nhật ở task sau; tới khi đó kiem-tra-ghi-moc-tuc-thoi.py ghi [CHO] cho loại này.
-- Đây là thêm loại vào lớp tức thời, không phải cờ bật tắt ghi mốc (CLAUDE.md ràng buộc 6).
-- Giá trị hiện hành đã có loại này từ V010; câu UPDATE dưới chỉ để cơ sở dữ liệu đã sửa tay vẫn đạt.
-- Phụ thuộc: transaction V004, V010.
-- =============================================================================

SET search_path TO transaction, common, public;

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
  -- Tập tối thiểu: ba quyết định pháp lý (ràng buộc 6), restriction_add (QT-R5, T2.C2), privacy_request_decision
  -- (QT-PR12, T4.C1).
  IF NEW.key = 'anchor_immediate'
     AND NOT (jsonb_typeof(NEW.value) = 'array'
              AND NEW.value @> '["case_approval", "case_rejection", "legal_data_change", "restriction_add", "privacy_request_decision"]'::jsonb) THEN
    RAISE EXCEPTION
      'system_setting anchor_immediate phai chua du case_approval, case_rejection, legal_data_change, restriction_add, privacy_request_decision: chi duoc them loai, khong duoc bot (CLAUDE.md rang buoc 6, QT-R5, QT-PR12)'
      USING ERRCODE = 'check_violation';
  END IF;
  RETURN NEW;
END;
$$;

WITH cur AS (
  SELECT value AS old_value FROM system_setting WHERE key = 'anchor_immediate'
), upd AS (
  UPDATE system_setting s
     SET value = (SELECT jsonb_agg(DISTINCT e ORDER BY e)
                    FROM jsonb_array_elements_text(s.value || '["privacy_request_decision"]'::jsonb) AS e)
   WHERE s.key = 'anchor_immediate'
     AND NOT s.value @> '["privacy_request_decision"]'::jsonb
  RETURNING s.value AS new_value
)
INSERT INTO system_setting_history (setting_key, old_value, new_value, change_note, changed_by_label)
SELECT 'anchor_immediate', cur.old_value, upd.new_value,
       'Migration transaction V011 (T4.C1): privacy_request_decision vào tập bắt buộc ghi mốc tức thời, đề xuất.',
       'migration'
  FROM cur, upd;

-- >>>>>>>>>>>>>>>>>>>> nguồn: db/blockchain/migrations/V008__setting_complaint_ledger.sql

-- =============================================================================
-- Sàn giao dịch đất đai thành phố Cần Thơ — PostgreSQL 16 + PostGIS 3.4
-- db/blockchain/migrations/V008__setting_complaint_ledger.sql
--
-- Task T4.C2 (hợp đồng sau T4.5 transaction-service). ĐỀ XUẤT của tài liệu, không phải bản chốt (CC-233).
--
-- ledger_record_type thêm hai giá trị, đặt SAU giá trị cũ để số thứ tự trong .proto không đổi:
--   'setting_change'     (LEDGER_RECORD_TYPE_SETTING_CHANGE = 12): một lần thay đổi cấu hình hệ thống có hiệu lực
--                        hoặc quyết định của lãnh đạo về đề nghị thay đổi (dòng transaction.system_setting_history có
--                        change_kind applied, approved hoặc rejected; docs/04 QT-S6). Dòng proposed không ghi mốc
--                        (chưa là quyết định).
--   'complaint_response' (LEDGER_RECORD_TYPE_COMPLAINT_RESPONSE = 13): văn bản trả lời cuối cùng của khiếu nại, tố cáo,
--                        phản ánh (transaction.complaint_response, is_final = true; docs/04 QT-K8).
-- Căn cứ: CLAUDE.md ràng buộc 6 "mọi quyết định hành chính phải vào nhật ký kiểm toán kèm người quyết định, và
-- phải ghi mốc lên sổ cái"; docs/09 mục 9.6 (danh sách đóng, sửa ở cùng task). Ghi theo lô, không thêm vào
-- anchor_immediate.
--
-- Cách làm như blockchain V006, V007: đổi tên kiểu cũ, tạo kiểu mới cùng tên, đổi kiểu bốn cột, xoá kiểu cũ.
-- Phụ thuộc: blockchain V007.
-- =============================================================================

SET search_path TO blockchain, common, public;

ALTER TYPE ledger_record_type RENAME TO ledger_record_type_v007;
CREATE TYPE ledger_record_type AS ENUM (
  'case_approval', 'case_rejection', 'case_step_change', 'legal_data_change',
  'restriction_add', 'restriction_remove', 'sync_error_resolution',
  'retention_destruction', 'periodic_report_finalize', 'privacy_request_decision',
  'retention_legal_hold', 'setting_change', 'complaint_response');

ALTER TABLE transaction_hash_chain
  ALTER COLUMN record_type TYPE ledger_record_type USING record_type::text::ledger_record_type;
ALTER TABLE anchor_record_link
  ALTER COLUMN record_type TYPE ledger_record_type USING record_type::text::ledger_record_type;
ALTER TABLE verification_code
  ALTER COLUMN record_type TYPE ledger_record_type USING record_type::text::ledger_record_type;
ALTER TABLE audit_log
  ALTER COLUMN ledger_record_type TYPE ledger_record_type USING ledger_record_type::text::ledger_record_type;

DROP TYPE ledger_record_type_v007;

COMMENT ON TYPE ledger_record_type IS
  'Loại bản ghi bắt buộc ghi mốc, danh sách đóng mười ba giá trị (T4.C2 thêm setting_change, complaint_response, đề xuất).';

CALL common.transfer_schema_ownership('blockchain');

-- >>>>>>>>>>>>>>>>>>>> nguồn: db/transaction/migrations/V012__setting_approval_complaint_code.sql

-- =============================================================================
-- Sàn giao dịch đất đai thành phố Cần Thơ — PostgreSQL 16 + PostGIS 3.4
-- db/transaction/migrations/V012__setting_approval_complaint_code.sql
--
-- Task T4.C2 (hợp đồng sau T4.5 transaction-service). ĐỀ XUẤT của tài liệu, không phải bản chốt.
--
-- 1. Phê duyệt đề nghị thay đổi cấu hình (docs/04 QT-S3, QT-S6–QT-S9). system_setting_history vẫn chỉ INSERT;
--    mỗi dòng là một sự kiện, phân loại bằng cột mới change_kind:
--      applied   thay đổi có hiệu lực ngay (khoá không cần lãnh đạo duyệt, hoặc hệ thống, migration);
--      proposed  đề nghị chờ lãnh đạo duyệt, giá trị chưa đổi;
--      approved  lãnh đạo phê duyệt một đề nghị (proposal_id), giá trị được áp dụng;
--      rejected  lãnh đạo từ chối một đề nghị (proposal_id), giá trị không đổi, bắt buộc decision_note.
--    Đề nghị còn chờ = dòng proposed mới nhất của khoá, chưa có dòng approved hoặc rejected trỏ tới, và không có
--    dòng applied hoặc approved nào ghi sau nó (đề nghị mới thay đề nghị cũ). Người phê duyệt, từ chối khác người
--    đề nghị (docs/06 mục 2.5), chặn ở trigger. Mỗi đề nghị nhiều nhất một quyết định (uq_ssh_decision).
--    Tương thích ngược: mặc định change_kind = 'applied', nên mã T4.5 chưa ghi cột mới vẫn chạy (dòng đề nghị của nó
--    được ghi là applied, approved_by rỗng); transaction-service phải ghi đúng change_kind ở task sau.
--    Dòng có sẵn được phân loại lại theo quy ước T4.5 (IsProposal): khoá requires_leader_approval, có người đề nghị,
--    chưa có người duyệt là proposed; dòng có approved_by_officer_id mà tìm được đề nghị cùng khoá, cùng new_value,
--    ghi trước nó là approved. Cập nhật dòng cũ phải tạm tắt trigger chỉ-INSERT trong giao dịch của migration.
-- 2. business_code_sequence.chk_bcs_kind thêm 'complaint': một bộ đếm theo năm dùng chung cho mã văn bản
--    PA-/KN-/TC-yyyy-nnnnn và số giấy biên nhận BN-yyyy-nnnnn (cùng số thứ tự, docs/04 QT-K5, BR-070). Một loại
--    chứ không hai vì biên nhận mang đúng số của văn bản; hai bộ đếm sẽ lệch nhau. CẦN CHỐT: BR-070.
-- Phụ thuộc: transaction V001, V008.
-- =============================================================================

SET search_path TO transaction, common, public;

-- 1. system_setting_history --------------------------------------------------------
ALTER TABLE system_setting_history
  ADD COLUMN change_kind             text NOT NULL DEFAULT 'applied',
  ADD COLUMN proposal_id             uuid REFERENCES system_setting_history(id),
  ADD COLUMN rejected_by_officer_id  uuid,  -- tham chiếu identity.officer(id), đồng bộ qua sự kiện, không khoá ngoại
  ADD COLUMN decision_note           text;

COMMENT ON COLUMN system_setting_history.change_kind IS
  'applied, proposed, approved, rejected (T4.C2, đề xuất; docs/04 QT-S6).';
COMMENT ON COLUMN system_setting_history.proposal_id IS
  'Dòng proposed mà dòng approved hoặc rejected quyết định. Rỗng với applied, proposed.';
COMMENT ON COLUMN system_setting_history.decision_note IS
  'Ghi chú phê duyệt (tuỳ chọn) hoặc lý do từ chối (bắt buộc với rejected).';

ALTER TABLE system_setting_history DISABLE TRIGGER trg_setting_history_immutable;

UPDATE system_setting_history h
   SET change_kind = 'proposed'
  FROM system_setting s
 WHERE s.key = h.setting_key
   AND s.requires_leader_approval
   AND h.changed_by_officer_id IS NOT NULL
   AND h.approved_by_officer_id IS NULL;

WITH pair AS (
  SELECT a.id AS approval_id,
         (SELECT q.id FROM system_setting_history q
           WHERE q.setting_key = a.setting_key
             AND q.change_kind = 'proposed'
             AND q.new_value = a.new_value
             AND q.created_at <= a.created_at
             AND q.id <> a.id
           ORDER BY q.created_at DESC, q.id DESC
           LIMIT 1) AS proposal_id
    FROM system_setting_history a
   WHERE a.approved_by_officer_id IS NOT NULL
)
UPDATE system_setting_history h
   SET change_kind = 'approved',
       proposal_id = pair.proposal_id
  FROM pair
 WHERE h.id = pair.approval_id
   AND pair.proposal_id IS NOT NULL;

ALTER TABLE system_setting_history ENABLE TRIGGER trg_setting_history_immutable;

ALTER TABLE system_setting_history
  ADD CONSTRAINT chk_ssh_change_kind CHECK (change_kind IN ('applied', 'proposed', 'approved', 'rejected')),
  ADD CONSTRAINT chk_ssh_proposal_link CHECK (
    (change_kind IN ('approved', 'rejected')) = (proposal_id IS NOT NULL)),
  ADD CONSTRAINT chk_ssh_proposed CHECK (
    change_kind <> 'proposed'
    OR (changed_by_officer_id IS NOT NULL AND approved_by_officer_id IS NULL AND rejected_by_officer_id IS NULL)),
  ADD CONSTRAINT chk_ssh_approved CHECK (
    change_kind <> 'approved'
    OR (approved_by_officer_id IS NOT NULL AND rejected_by_officer_id IS NULL)),
  ADD CONSTRAINT chk_ssh_rejected CHECK (
    change_kind <> 'rejected'
    OR (rejected_by_officer_id IS NOT NULL AND approved_by_officer_id IS NULL
        AND decision_note IS NOT NULL AND length(btrim(decision_note)) > 0)),
  ADD CONSTRAINT chk_ssh_rejected_by_only_rejected CHECK (
    rejected_by_officer_id IS NULL OR change_kind = 'rejected');

CREATE UNIQUE INDEX uq_ssh_decision ON system_setting_history (proposal_id) WHERE proposal_id IS NOT NULL;

-- Dòng quyết định phải trỏ tới một đề nghị cùng khoá, và người quyết định khác người đề nghị.
-- Chỉ INSERT (bảng không cho UPDATE, DELETE), nên một trigger BEFORE INSERT.
CREATE OR REPLACE FUNCTION guard_setting_history_decision() RETURNS trigger
LANGUAGE plpgsql AS $$
DECLARE
  p "transaction".system_setting_history%ROWTYPE;
  decider uuid;
BEGIN
  IF NEW.change_kind NOT IN ('approved', 'rejected') THEN
    RETURN NEW;
  END IF;
  SELECT * INTO p FROM "transaction".system_setting_history WHERE id = NEW.proposal_id;
  IF NOT FOUND OR p.change_kind <> 'proposed' OR p.setting_key <> NEW.setting_key THEN
    RAISE EXCEPTION 'system_setting_history %: proposal_id phai tro toi mot de nghi (proposed) cung khoa', NEW.setting_key
      USING ERRCODE = 'check_violation';
  END IF;
  decider := COALESCE(NEW.approved_by_officer_id, NEW.rejected_by_officer_id);
  IF decider = p.changed_by_officer_id THEN
    RAISE EXCEPTION 'system_setting_history %: nguoi de nghi khong tu phe duyet hay tu choi de nghi cua minh', NEW.setting_key
      USING ERRCODE = 'check_violation';
  END IF;
  RETURN NEW;
END;
$$;
CREATE TRIGGER trg_ssh_decision_ins BEFORE INSERT ON system_setting_history
  FOR EACH ROW EXECUTE FUNCTION guard_setting_history_decision();

-- 2. business_code_sequence ---------------------------------------------------------
ALTER TABLE business_code_sequence DROP CONSTRAINT chk_bcs_kind;
ALTER TABLE business_code_sequence
  ADD CONSTRAINT chk_bcs_kind CHECK (code_kind IN ('payment_order', 'complaint'));
COMMENT ON TABLE business_code_sequence IS
  'Bo dem ma nghiep vu toan thanh pho theo nam: payment_order (order_code DN-<nam>-<6 chu so>, CC-200); complaint (complaint_code PA/KN/TC-<nam>-<5 chu so> va receipt_no BN-<nam>-<5 chu so> cung so thu tu, T4.C2, BR-070). De xuat.';

CALL common.transfer_schema_ownership('transaction');

-- >>>>>>>>>>>>>>>>>>>> nguồn: db/common/migrations/V007__cdc_branch_sync_error.sql

-- =============================================================================
-- Sàn giao dịch đất đai thành phố Cần Thơ — PostgreSQL 16 + PostGIS 3.4
-- db/common/migrations/V007__cdc_branch_sync_error.sql
--
-- Task T4.C2 phần D (gom "Cần sửa hợp đồng" của T4.1 reporting-service). ĐỀ XUẤT của tài liệu, không phải bản
-- chốt; danh sách bảng CDC vẫn CẦN CHỐT: T1.C5-CDC-TABLES (CC-125).
--
-- Thêm hai bảng vào publication gddd_cdc_publication (định nghĩa ở common V003):
--   identity.registry_branch     tên, địa chỉ, số điện thoại cơ quan của 28 chi nhánh (dữ liệu tổ chức, không phải
--                                dữ liệu cá nhân) cho báo cáo theo chi nhánh (docs/03 mục 14.2).
--   land_parcel.sync_error_queue nguồn đọc của /admin/data-quality/issues, /summary (docs/04 QT-DQ2, QT-DQ7). Chỉ
--                                công bố DANH SÁCH CỘT (publication column list, PostgreSQL 15+) không chứa nội dung có
--                                thể có dữ liệu cá nhân: bỏ error_message, platform_value, external_value,
--                                resolution_note, admin_unit_candidate_codes, ilis_parcel_id, reconcile_request_id,
--                                requested_by_citizen_id, request_payload_sha256, resolution_audit_log_id (quy tắc
--                                cdc_no_pii_topics, docs/05 mục 5.15). Quyền SELECT cũng cấp theo cột để bản chụp
--                                ban đầu của Debezium không đọc được cột ngoài danh sách.
-- Ghi (xử lý bản ghi lệch) không đi qua CDC: reporting-service không ghi bảng của service khác (QT-DQ7).
-- Debezium phải thêm hai bảng vào table.include.list (infra/etl/debezium/gddd-postgres.json, việc của platform-infra).
--
-- PHẢI CHẠY BẰNG SIÊU NGƯỜI DÙNG, sau common V003 và các migration tạo cột của sync_error_queue (land_parcel V013).
-- Chạy lại không lỗi.
-- =============================================================================

SET search_path TO common, public;

GRANT SELECT ON identity.registry_branch TO gddd_cdc;
GRANT SELECT (id, endpoint_code, sync_job_id, error_code, parcel_id, case_id, payment_transaction_id,
              occurrence_count, first_seen_at, last_seen_at, status, resolution_action, resolved_by, resolved_at,
              locked_parcel, created_at, updated_at, version, admin_unit_code, treasury_reconciliation_id)
  ON land_parcel.sync_error_queue TO gddd_cdc;

DO $$
BEGIN
  IF NOT EXISTS (SELECT 1 FROM pg_publication_tables
                  WHERE pubname = 'gddd_cdc_publication' AND schemaname = 'identity' AND tablename = 'registry_branch') THEN
    ALTER PUBLICATION gddd_cdc_publication ADD TABLE identity.registry_branch;
  END IF;
  IF NOT EXISTS (SELECT 1 FROM pg_publication_tables
                  WHERE pubname = 'gddd_cdc_publication' AND schemaname = 'land_parcel' AND tablename = 'sync_error_queue') THEN
    ALTER PUBLICATION gddd_cdc_publication ADD TABLE land_parcel.sync_error_queue
      (id, endpoint_code, sync_job_id, error_code, parcel_id, case_id, payment_transaction_id,
       occurrence_count, first_seen_at, last_seen_at, status, resolution_action, resolved_by, resolved_at,
       locked_parcel, created_at, updated_at, version, admin_unit_code, treasury_reconciliation_id);
  END IF;
END;
$$;

-- >>>>>>>>>>>>>>>>>>>> nguồn: db/notification/migrations/V005__officer_deadline_topics.sql

-- =============================================================================
-- Sàn giao dịch đất đai thành phố Cần Thơ — PostgreSQL 16 + PostGIS 3.4
-- db/notification/migrations/V005__officer_deadline_topics.sql
--
-- Task T4.C2 phần E (từ báo cáo T4.11 notification-service). ĐỀ XUẤT của tài liệu, không phải bản chốt.
-- chk_notif_topic và chk_nt_topic thêm hai chủ đề nhắc hạn gửi CÁN BỘ:
--   privacy_request  nhắc hạn, quá hạn 72 giờ của yêu cầu chủ thể dữ liệu (privacy_request.due_soon, .overdue;
--                    T4.11 tạm ghi case_state).
--   periodic_report  kỳ báo cáo định kỳ quá hạn nộp (periodic_report.overdue, docs/04 QT-PP7, task T4.C2).
-- Hai chủ đề này không nằm trong notification_topics mà công dân bật tắt (identity): thông báo nghĩa vụ thời hạn
-- của cán bộ không tắt được.
-- Phụ thuộc: notification V004.
-- =============================================================================

SET search_path TO notification, common, public;

ALTER TABLE notification DROP CONSTRAINT chk_notif_topic;
ALTER TABLE notification ADD CONSTRAINT chk_notif_topic CHECK (topic IN
    ('case_state', 'supplement', 'financial', 'area_news', 'account_security', 'privacy_request', 'periodic_report'));

ALTER TABLE notification_template DROP CONSTRAINT chk_nt_topic;
ALTER TABLE notification_template ADD CONSTRAINT chk_nt_topic CHECK (topic IN
    ('case_state', 'supplement', 'financial', 'area_news', 'account_security', 'privacy_request', 'periodic_report'));

CALL common.transfer_schema_ownership('notification');

-- >>>>>>>>>>>>>>>>>>>> nguồn: db/notification/migrations/V006__news_version_pin.sql

-- =============================================================================
-- Sàn giao dịch đất đai thành phố Cần Thơ — PostgreSQL 16 + PostGIS 3.4
-- db/notification/migrations/V006__news_version_pin.sql
--
-- Task T4.C2 phần E (từ báo cáo T4.11, CẦN CHỐT T4.11-NEWS-PIN). ĐỀ XUẤT của tài liệu, không phải bản chốt.
-- news_article.is_pinned không theo phiên bản: đổi qua bản nháp (PATCH /admin/news/drafts/{id}) làm đổi trang công
-- khai ngay, không qua người phát hành (AC-006). Đề xuất: ghim là thuộc tính của PHIÊN BẢN. Bản nháp mang
-- is_pinned; khi phát hành (news.publish, người phát hành khác người soạn) service chép is_pinned của phiên bản
-- vào news_article.is_pinned trong cùng giao dịch; thu hồi tin thì news_article.is_pinned = false. Bỏ ghim hay ghim
-- một tin đang phát hành là một phiên bản mới qua đủ hai bước (docs/04 QT-NW13).
-- Dòng có sẵn: phiên bản đang phát hành của mỗi tin nhận is_pinned hiện tại của tin. Cập nhật dòng cũ không chạm
-- ràng buộc nào của bảng phiên bản.
-- Chưa thêm trigger buộc news_article.is_pinned bằng is_pinned của phiên bản đang phát hành, để mã T4.11 đang ghi
-- cột của tin không lỗi ngay; notification-service sửa theo QT-NW13 rồi thêm trigger ở task sau.
-- Phụ thuộc: notification V001.
-- =============================================================================

SET search_path TO notification, common, public;

ALTER TABLE news_article_version ADD COLUMN is_pinned boolean NOT NULL DEFAULT false;
COMMENT ON COLUMN news_article_version.is_pinned IS
  'Ghim lên đầu chuyên trang khi phiên bản này được phát hành (T4.C2, đề xuất; QT-NW13).';

UPDATE news_article_version v
   SET is_pinned = a.is_pinned
  FROM news_article a
 WHERE a.id = v.article_id
   AND a.published_version_no = v.version_no
   AND a.is_pinned;

CALL common.transfer_schema_ownership('notification');

-- >>>>>>>>>>>>>>>>>>>> nguồn: db/transaction/migrations/V013__complaint_code_counter_seed.sql

-- =============================================================================
-- Sàn giao dịch đất đai thành phố Cần Thơ — PostgreSQL 16 + PostGIS 3.4
-- db/transaction/migrations/V013__complaint_code_counter_seed.sql
--
-- Task T4.C3 (từ báo cáo T4.16). ĐỀ XUẤT của tài liệu, không phải bản chốt.
-- Trước T4.16, transaction-service cấp complaint_code PA/KN/TC-yyyy-nnnnn bằng cách đọc số lớn nhất đã có trong
-- bảng complaint; từ T4.16 số thứ tự lấy từ business_code_sequence (code_kind = 'complaint', transaction V012,
-- docs/04 QT-K9). Bộ đếm chưa có dòng cho năm đã có văn bản thì lần cấp đầu trả 1 và trùng mã cũ (complaint_code
-- UNIQUE). Migration này đặt last_value của từng năm bằng số thứ tự lớn nhất đã cấp trong năm đó, lấy từ cả
-- complaint_code và receipt_no BN-yyyy-nnnnn (hai mã mang cùng số, docs/04 QT-K5). Năm đọc từ chính mã (cùng năm
-- service dùng khi cấp, giờ Asia/Ho_Chi_Minh).
-- Idempotent: chạy lại không lùi bộ đếm (GREATEST với giá trị đang có), không đụng năm chưa có văn bản.
-- Phụ thuộc: transaction V001, V008, V012.
-- =============================================================================

SET search_path TO transaction, common, public;

WITH issued AS (
  SELECT substring(complaint_code FROM '^(?:PA|KN|TC)-([0-9]{4})-[0-9]{5}$')::integer AS code_year,
         substring(complaint_code FROM '^(?:PA|KN|TC)-[0-9]{4}-([0-9]{5})$')::bigint  AS seq
    FROM complaint
  UNION ALL
  SELECT substring(receipt_no FROM '^BN-([0-9]{4})-[0-9]{5}$')::integer,
         substring(receipt_no FROM '^BN-[0-9]{4}-([0-9]{5})$')::bigint
    FROM complaint
   WHERE receipt_no IS NOT NULL
), per_year AS (
  SELECT code_year, max(seq) AS max_seq
    FROM issued
   WHERE code_year BETWEEN 2025 AND 2999
     AND seq > 0
   GROUP BY code_year
)
INSERT INTO business_code_sequence (code_kind, code_year, last_value)
SELECT 'complaint', code_year, max_seq FROM per_year
ON CONFLICT (code_kind, code_year)
DO UPDATE SET last_value = GREATEST(business_code_sequence.last_value, EXCLUDED.last_value)
 WHERE business_code_sequence.last_value < EXCLUDED.last_value;

CALL common.transfer_schema_ownership('transaction');

-- >>>>>>>>>>>>>>>>>>>> nguồn: db/notification/migrations/V007__news_pin_follows_version.sql

-- =============================================================================
-- Sàn giao dịch đất đai thành phố Cần Thơ — PostgreSQL 16 + PostGIS 3.4
-- db/notification/migrations/V007__news_pin_follows_version.sql
--
-- Task T4.C3 (tiếp V006, docs/04 QT-NW13). ĐỀ XUẤT của tài liệu, không phải bản chốt.
-- news_article.is_pinned là giá trị đang hiển thị trên trang công khai; nó phải bằng is_pinned của phiên bản đang
-- phát hành, để ghim không đổi được ngoài bước phát hành hai người (AC-006). Quy tắc:
--   - news_article.status = 'published': is_pinned = news_article_version.is_pinned của published_version_no;
--   - status khác (draft, withdrawn): is_pinned = false (tin chưa phát hành hoặc đã thu hồi không ghim).
--   - news_article_version.is_pinned không đổi được khi phiên bản đã rời trạng thái nháp.
-- notification-service (T4.11 sửa theo T4.C2) đã ghi đúng thứ tự: cập nhật phiên bản trước, rồi tin; tạo tin mới
-- với is_pinned = false; thu hồi đặt false. Dòng có sẵn được chuẩn hoá trước khi tạo trigger.
-- Trigger tách theo sự kiện INSERT, UPDATE (cùng quy ước với các trigger khác trong db/).
-- Phụ thuộc: notification V001, V006.
-- =============================================================================

SET search_path TO notification, common, public;

-- Chuẩn hoá dòng có sẵn (tương thích dữ liệu ghi bởi mã trước T4.C2).
UPDATE news_article a
   SET is_pinned = v.is_pinned
  FROM news_article_version v
 WHERE a.status = 'published'
   AND v.article_id = a.id
   AND v.version_no = a.published_version_no
   AND a.is_pinned IS DISTINCT FROM v.is_pinned;

UPDATE news_article
   SET is_pinned = false
 WHERE status <> 'published'
   AND is_pinned;

CREATE OR REPLACE FUNCTION guard_news_article_pin() RETURNS trigger
LANGUAGE plpgsql AS $$
DECLARE
  v_pin boolean;
BEGIN
  IF NEW.status = 'published' THEN
    SELECT v.is_pinned INTO v_pin
      FROM notification.news_article_version v
     WHERE v.article_id = NEW.id
       AND v.version_no = NEW.published_version_no;
    IF NOT FOUND THEN
      RAISE EXCEPTION 'Tin %: không tìm thấy phiên bản đang phát hành %', NEW.id, NEW.published_version_no
        USING ERRCODE = 'check_violation';
    END IF;
    IF NEW.is_pinned IS DISTINCT FROM v_pin THEN
      RAISE EXCEPTION 'Tin %: is_pinned phải bằng ghim của phiên bản đang phát hành % (QT-NW13)',
        NEW.id, NEW.published_version_no USING ERRCODE = 'check_violation';
    END IF;
  ELSIF NEW.is_pinned THEN
    RAISE EXCEPTION 'Tin %: chưa phát hành hoặc đã thu hồi thì không ghim (QT-NW13)', NEW.id
      USING ERRCODE = 'check_violation';
  END IF;
  RETURN NEW;
END;
$$;
CREATE TRIGGER trg_na_pin_follows_version_ins BEFORE INSERT ON news_article
  FOR EACH ROW EXECUTE FUNCTION guard_news_article_pin();
CREATE TRIGGER trg_na_pin_follows_version_upd BEFORE UPDATE ON news_article
  FOR EACH ROW EXECUTE FUNCTION guard_news_article_pin();

CREATE OR REPLACE FUNCTION guard_news_version_pin_frozen() RETURNS trigger
LANGUAGE plpgsql AS $$
BEGIN
  IF OLD.status <> 'draft' AND NEW.is_pinned IS DISTINCT FROM OLD.is_pinned THEN
    RAISE EXCEPTION 'Phiên bản tin %@v% đã phát hành hoặc thu hồi: không đổi ghim, tạo bản nháp mới (QT-NW13)',
      OLD.article_id, OLD.version_no USING ERRCODE = 'check_violation';
  END IF;
  RETURN NEW;
END;
$$;
CREATE TRIGGER trg_nav_pin_frozen BEFORE UPDATE ON news_article_version
  FOR EACH ROW EXECUTE FUNCTION guard_news_version_pin_frozen();

COMMENT ON COLUMN news_article.is_pinned IS
  'Giá trị ghim đang hiển thị công khai: bằng news_article_version.is_pinned của phiên bản đang phát hành; false khi chưa phát hành hoặc đã thu hồi (T4.C3, đề xuất; QT-NW13).';

CALL common.transfer_schema_ownership('notification');

-- >>>>>>>>>>>>>>>>>>>> nguồn: db/transaction/migrations/V014__history_write_seq.sql

-- =============================================================================
-- Sàn giao dịch đất đai — PostgreSQL 16 + PostGIS 3.4
-- db/transaction/migrations/V014__history_write_seq.sql
--
-- Task T4.C4 (từ T4.23, T4.24 và báo cáo V4 lần 1). ĐỀ XUẤT của tài liệu, không phải bản chốt.
-- Bốn bảng lịch sử có suy luận "dòng mới nhất" (trạng thái hiện tại của hồ sơ, đề nghị cấu hình đang chờ,
-- phân công hiện hành, văn bản trả lời sau cùng) trước đây sắp xếp theo mốc giờ treo tường (occurred_at,
-- created_at, assigned_at, responded_at). Đồng hồ máy chủ có thể bước lùi (NTP; WSL2 lùi khoảng 2 giây mỗi
-- chu kỳ), nên dòng ghi sau có thể mang mốc sớm hơn dòng ghi trước. T4.23, T4.24 vá ở tầng ứng dụng
-- (WriteOrderClock: mốc mới = max(giờ hiện tại, mốc dòng mới nhất + 1 micro giây)). Migration này thêm khoá
-- thứ tự do CSDL cấp:
--   seq bigint GENERATED ALWAYS AS IDENTITY, NOT NULL, UNIQUE.
-- Quy tắc (docs/03 mục 2.8): "mới nhất" của một khoá (hồ sơ, khoá cấu hình, hồ sơ và vai trò, khiếu nại) là
-- dòng có seq lớn nhất; mốc giờ chỉ để hiển thị. seq cấp lúc INSERT (nextval), không lúc COMMIT, nên service
-- phải khoá dòng cha (transaction_case, system_setting, complaint) bằng SELECT ... FOR UPDATE hoặc khoá lạc
-- quan trên version trước khi INSERT dòng lịch sử, để thứ tự seq trong một khoá trùng thứ tự commit. Giữa các
-- khoá khác nhau seq không phản ánh thứ tự commit; không dùng seq làm con trỏ đọc tăng dần toàn bảng.
-- Dòng có sẵn được đánh seq theo thứ tự mốc giờ cũ (cộng id làm khoá phụ). Cập nhật dòng cũ phải tạm tắt
-- trigger chỉ-INSERT, trigger updated_at, và FORCE ROW LEVEL SECURITY (chủ bảng chịu chính sách khi FORCE)
-- trong giao dịch của migration; bật lại ngay sau đó.
-- Tương thích ngược: service chưa đọc seq vẫn chạy; INSERT không được gửi giá trị cho seq (GENERATED ALWAYS).
-- Phụ thuộc: transaction V001, V002, V005, V007, V012.
-- =============================================================================

SET search_path TO "transaction", common, public;

-- 1. Thêm cột, đánh số dòng có sẵn theo thứ tự cũ ----------------------------------
ALTER TABLE case_state_history     ADD COLUMN seq bigint;
ALTER TABLE system_setting_history ADD COLUMN seq bigint;
ALTER TABLE case_assignment        ADD COLUMN seq bigint;
ALTER TABLE complaint_response     ADD COLUMN seq bigint;

ALTER TABLE case_state_history NO FORCE ROW LEVEL SECURITY;
ALTER TABLE case_assignment    NO FORCE ROW LEVEL SECURITY;
ALTER TABLE complaint_response NO FORCE ROW LEVEL SECURITY;
ALTER TABLE case_state_history     DISABLE TRIGGER trg_case_state_history_immutable;
ALTER TABLE system_setting_history DISABLE TRIGGER trg_setting_history_immutable;
ALTER TABLE case_assignment        DISABLE TRIGGER trg_set_updated_at;
ALTER TABLE complaint_response     DISABLE TRIGGER trg_set_updated_at;

UPDATE case_state_history h SET seq = o.rn
  FROM (SELECT id, row_number() OVER (ORDER BY occurred_at, created_at, id) AS rn FROM case_state_history) o
 WHERE o.id = h.id;
UPDATE system_setting_history h SET seq = o.rn
  FROM (SELECT id, row_number() OVER (ORDER BY created_at, id) AS rn FROM system_setting_history) o
 WHERE o.id = h.id;
UPDATE case_assignment h SET seq = o.rn
  FROM (SELECT id, row_number() OVER (ORDER BY assigned_at, created_at, id) AS rn FROM case_assignment) o
 WHERE o.id = h.id;
UPDATE complaint_response h SET seq = o.rn
  FROM (SELECT id, row_number() OVER (ORDER BY responded_at, created_at, id) AS rn FROM complaint_response) o
 WHERE o.id = h.id;

ALTER TABLE case_state_history     ENABLE TRIGGER trg_case_state_history_immutable;
ALTER TABLE system_setting_history ENABLE TRIGGER trg_setting_history_immutable;
ALTER TABLE case_assignment        ENABLE TRIGGER trg_set_updated_at;
ALTER TABLE complaint_response     ENABLE TRIGGER trg_set_updated_at;
ALTER TABLE case_state_history FORCE ROW LEVEL SECURITY;
ALTER TABLE case_assignment    FORCE ROW LEVEL SECURITY;
ALTER TABLE complaint_response FORCE ROW LEVEL SECURITY;

-- 2. Chuyển thành cột định danh do CSDL cấp, tiếp số sau dòng lớn nhất ----------------
DO $$
DECLARE
  t text;
  top bigint;
BEGIN
  FOREACH t IN ARRAY ARRAY['case_state_history', 'system_setting_history', 'case_assignment', 'complaint_response']
  LOOP
    EXECUTE format('ALTER TABLE "transaction".%I ALTER COLUMN seq SET NOT NULL', t);
    EXECUTE format('ALTER TABLE "transaction".%I ALTER COLUMN seq ADD GENERATED ALWAYS AS IDENTITY', t);
    EXECUTE format('SELECT max(seq) FROM "transaction".%I', t) INTO top;
    IF top IS NULL THEN
      PERFORM setval(pg_get_serial_sequence(format('"transaction".%I', t), 'seq'), 1, false);
    ELSE
      PERFORM setval(pg_get_serial_sequence(format('"transaction".%I', t), 'seq'), top, true);
    END IF;
  END LOOP;
END;
$$;

ALTER TABLE case_state_history     ADD CONSTRAINT uq_csh_seq UNIQUE (seq);
ALTER TABLE system_setting_history ADD CONSTRAINT uq_ssh_seq UNIQUE (seq);
ALTER TABLE case_assignment        ADD CONSTRAINT uq_ca_seq  UNIQUE (seq);
ALTER TABLE complaint_response     ADD CONSTRAINT uq_cr_seq  UNIQUE (seq);

-- Chỉ mục cho "dòng mới nhất của một khoá".
CREATE INDEX idx_csh_case_seq     ON case_state_history (case_id, seq DESC);
CREATE INDEX idx_ssh_key_seq      ON system_setting_history (setting_key, seq DESC);
CREATE INDEX idx_ca_case_role_seq ON case_assignment (case_id, role_code, seq DESC);
CREATE INDEX idx_cr_complaint_seq ON complaint_response (complaint_id, seq DESC);

COMMENT ON COLUMN case_state_history.seq IS
  'Thứ tự ghi do CSDL cấp (T4.C4, đề xuất). Dòng mới nhất của hồ sơ là seq lớn nhất; occurred_at chỉ để hiển thị.';
COMMENT ON COLUMN system_setting_history.seq IS
  'Thứ tự ghi do CSDL cấp (T4.C4, đề xuất). Đề nghị đang chờ, giá trị mới nhất của khoá xét theo seq, không theo created_at.';
COMMENT ON COLUMN case_assignment.seq IS
  'Thứ tự ghi do CSDL cấp (T4.C4, đề xuất). Phân công mới nhất của (case_id, role_code) là seq lớn nhất.';
COMMENT ON COLUMN complaint_response.seq IS
  'Thứ tự ghi do CSDL cấp (T4.C4, đề xuất). Văn bản trả lời sau cùng của khiếu nại là seq lớn nhất.';

CALL common.transfer_schema_ownership('transaction');

-- >>>>>>>>>>>>>>>>>>>> nguồn: db/transaction/migrations/V015__two_level_threshold_unset.sql

-- =============================================================================
-- Sàn giao dịch đất đai thành phố Cần Thơ — PostgreSQL 16 + PostGIS 3.4
-- db/transaction/migrations/V015__two_level_threshold_unset.sql
--
-- Task T4.C6 (xử lý G-03 của báo cáo V4 lần 2). ĐỀ XUẤT của tài liệu, không phải bản chốt.
-- Căn cứ: NB-04 (docs/10 mục 10.8.4: "ngưỡng 10 tỷ" là giá trị riêng của Cần Thơ, không được
-- để trong mã nguồn/giá trị mặc định), docs/02 mục 6.4 (quy tắc không giá trị tỉnh cụ thể
-- trong mã nguồn, kể cả mặc định) và QT-09 (ngưỡng đọc từ system_setting.two_level_approval_vnd).
--
-- 1. Bỏ giá trị khởi tạo 10000000000 khỏi two_level_approval_vnd: giá trị còn bằng đúng mặc
--    định cũ thì đặt thành JSON null (chưa đặt), giữ nguyên dòng để bản triển khai đặt ngưỡng
--    qua PUT /admin/settings/two_level_approval_vnd; bản triển khai đã đổi ngưỡng khác thì
--    KHÔNG bị ghi đè. Ghi một dòng system_setting_history (change_kind 'applied',
--    changed_by_label 'migration') theo quy ước V004, V010, V011.
--    Không xoá dòng: system_setting không xoá được (guard_system_setting) và không có đường tạo
--    khoá cấu hình mới; dòng giữ chỗ bảo đảm PUT vẫn đặt được ngưỡng.
-- 2. Cho phép JSON null đúng một khoá: chk_setting_value_matches_type nhận thêm
--    (key = 'two_level_approval_vnd' AND value = 'null'::jsonb). Cột value vẫn NOT NULL.
--    Các service đọc khoá này (transaction-service T4.31) đã chịu thiếu giá trị: duyệt trả
--    503 INTEGRATION_NOT_CONNECTED, cờ high_value không đánh giá, cảnh báo lúc khởi động.
--    Khoá khác vẫn phải khớp value_type như cũ.
-- Phụ thuộc: transaction V001, V012, V014.
-- =============================================================================

SET search_path TO "transaction", common, public;

-- 1. Chặt lại ràng buộc kiểu: chỉ hai_level_approval_vnd được mang JSON null (chưa đặt).
ALTER TABLE system_setting DROP CONSTRAINT chk_setting_value_matches_type;
ALTER TABLE system_setting ADD CONSTRAINT chk_setting_value_matches_type CHECK (
  (key = 'two_level_approval_vnd' AND value = 'null'::jsonb)
  OR CASE value_type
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
  END);

COMMENT ON COLUMN system_setting.value IS
  'Giá trị jsonb (NOT NULL). JSON null chỉ dùng cho two_level_approval_vnd khi chưa đặt ngưỡng (chk_setting_value_matches_type, T4.C6).';

-- 2. Bỏ đúng giá trị khởi tạo cũ; không đụng bản triển khai đã đặt ngưỡng khác.
WITH old AS (
  SELECT key, value
    FROM system_setting
   WHERE key = 'two_level_approval_vnd'
     AND value = '10000000000'::jsonb
), upd AS (
  UPDATE system_setting s
     SET value = 'null'::jsonb
    FROM old
   WHERE s.key = old.key
  RETURNING s.key
)
INSERT INTO system_setting_history
  (setting_key, old_value, new_value, change_note, changed_by_label, change_kind)
SELECT old.key, old.value, 'null'::jsonb,
       'Migration transaction V015 (T4.C6, G-03): bỏ giá trị khởi tạo 10000000000 của two_level_approval_vnd (NB-04); bản triển khai đặt ngưỡng qua Cài đặt.',
       'migration', 'applied'
  FROM old
  JOIN upd ON upd.key = old.key;

CALL common.transfer_schema_ownership('transaction');

-- =============================================================================
-- Hết lược đồ. Phần dữ liệu nạp bằng tệp riêng và dữ liệu theo tỉnh: xem
-- db/README.md mục "Dữ liệu không nằm trong migration".
-- =============================================================================
