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
