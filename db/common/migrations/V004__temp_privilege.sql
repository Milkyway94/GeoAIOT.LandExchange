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
