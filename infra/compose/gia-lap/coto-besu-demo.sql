-- =============================================================================
-- TÀI KHOẢN QUẢN TRỊ HỆ THỐNG MẪU CHO BẢN DEMO CÔ TÔ + BESU
--
-- DỮ LIỆU MẪU PHỤC VỤ TRÌNH DIỄN, KHÔNG PHẢI TÀI KHOẢN THẬT.
-- Tài khoản `quantri.hethong` mang vai trò `system_admin` (V001: can_view_case_content = false,
-- requires_data_scope = false) để trình diễn màn A-12 Cài đặt hệ thống và luồng đề nghị đổi lớp
-- sổ cái (ledger_secondary_network = besu, Pha 2a). Vai trò này KHÔNG xem được nội dung hồ sơ
-- nghiệp vụ (CLAUDE.md ràng buộc 9, AC-010); không thêm phạm vi dữ liệu cho tài khoản này.
--
-- `external_id` phải trùng id người dùng Keycloak realm `officers` (claim sub của token cán bộ,
-- AC-063). Script infra/compose/scripts/tao-tai-khoan-quan-tri-demo.sh tạo/liên kết tài khoản
-- Keycloak với đúng id cố định dưới đây và cập nhật lại external_id nếu Keycloak trả id khác.
--
-- Chạy lại an toàn (ON CONFLICT DO NOTHING); nạp tự động trong nhánh `DEMO_LOCALITY=coto` của
-- dev-seed (infra/compose/docker-compose.yml).
-- =============================================================================
BEGIN;
SET LOCAL search_path = shared, land_parcel, identity, common, public;

INSERT INTO identity.officer (id, username, full_name, email, unit_name, external_id)
VALUES ('00000000-0000-4000-8000-0000000c0002', 'quantri.hethong', 'Nguyễn Minh Quản',
        'quantri.hethong@example.com', 'Sở Nông nghiệp và Môi trường tỉnh Quảng Ninh',
        '00000000-0000-4000-8000-0000000c0002')
ON CONFLICT DO NOTHING;

INSERT INTO identity.officer_role (id, officer_id, role_code, valid_from)
VALUES ('00000000-0000-4000-8000-0000000c0102', '00000000-0000-4000-8000-0000000c0002',
        'system_admin', DATE '2026-01-01')
ON CONFLICT DO NOTHING;

COMMIT;
