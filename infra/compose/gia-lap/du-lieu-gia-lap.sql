-- DỮ LIỆU GIẢ LẬP cho máy phát triển (task T1.9). KHÔNG phải dữ liệu nghiệp vụ thật.
-- Mã, tên, hình học, diện tích, giá dưới đây do task tự đặt để kiểm tile và chính sách hàng;
-- không tương ứng đơn vị hành chính, thửa đất hay tin rao bán nào có thật. Mọi mã bắt đầu "GL"
-- (giả lập), mọi tên kèm "(giả lập)". Danh mục 103 phường, xã thật nạp bằng tệp dữ liệu riêng
-- (db/README.md "Dữ liệu không nằm trong migration"), không nạp ở đây.
--
-- Chạy bằng siêu người dùng sau db-init. Chạy lại an toàn (ON CONFLICT DO NOTHING; không sửa
-- bản ghi admin_unit đã có, đúng ràng buộc 2).
--
-- Task T2.18 (V2 G6): bổ sung để `make up-v2` nguyên bản tạo được hồ sơ:
--   - mã viết tắt (short_code) cho đơn vị đang hiệu lực, số tờ bản đồ dạng số (mã hồ sơ CT-GL-901-001,
--     docs/03 mục 2.2; CẦN CHỐT: T2.6-MAP-SHEET-FORMAT chỉ nhận số tối đa 3 chữ số). Tờ 901 là số giả lập;
--   - giấy chứng nhận và chủ sử dụng giả lập của thửa GL-000002, trùng công dân giả lập vneid-gl-0001 của
--     infra/mocks/vneid (Nguyễn Văn A (giả lập), số định danh giả 999000000001). Cột citizen_id để trống:
--     identity.citizen.id chỉ có khi công dân đăng nhập lần đầu; land-parcel-service tự gắn theo docs/04 QT-P1a khi
--     công dân gọi (vd. GET /me/parcels), nhờ national_id_hash giả lập dưới đây (task T2.21, V2 lần 3 G-SEED);
--   - một kỳ bảng giá giả lập (vùng GL-Z01, đất ODT vị trí 1, hệ số K 1,0000). Vùng của thửa khai ở
--     Pricing__ZoneDeclarations của pricing-service trong docker-compose.yml (CẦN CHỐT: CC-104).
-- Task T2.20 (V2 lần 2, L4; hợp đồng T2.C11): ba cán bộ giả lập kèm vai trò, phạm vi, hình thức giao dịch được giao
--   và dòng document.signer_certificate_binding gắn mỗi cán bộ với tài khoản ký riêng của infra/mocks/ca
--   (officer-gl-01..03). Số sê-ri, tổ chức cấp, chủ thể, hiệu lực khớp chứng thư cố định của giả lập
--   (OfficerAccounts trong infra/mocks/ca/ca.go); make smoke-v2 đối chiếu hai bên. Cán bộ giả lập KHÔNG có tài
--   khoản Keycloak (AC-069: không có tài khoản cài sẵn); external_id là giá trị giữ chỗ, make smoke-v2 gắn tạm
--   với tài khoản Keycloak tạm của lần chạy rồi trả lại. Dòng gắn ghi bằng siêu người dùng (bỏ qua chính sách
--   hàng "chỉ system_admin khai"); người khai là tác nhân dev seed giả lập, không phải tài khoản (không có cột
--   khoá ngoại), để không phải cài sẵn một system_admin.
-- Task T3.13 (V3 G-03, G-06, G-07, G-08):
--   - ba thửa giả lập GL-000005 (ODT), GL-000006 (CLN, thời hạn đến 2050-12-31), GL-000007 (ODT) cùng chủ sử dụng
--     giả lập vneid-gl-0001, để chạy đủ năm hình thức trên một cụm dev (mỗi hình thức một thửa); infra/mocks/ilis có
--     bản đối chiếu GL-000002..GL-000007 (data/dev-seed-parcels.json) để đồng bộ iLIS không sinh lệch và giả lập cấp
--     được Giấy chứng nhận mới sau đăng ký biến động (POST /mock/certificates);
--   - dòng giá giả lập cho đất CLN vị trí 1 và hệ số K CLN; vùng giá của mọi thửa dev seed khai ở
--     Pricing__ZoneDeclarations (docker-compose.yml) để thửa nào cũng có giá tham chiếu;
--   - mọi cán bộ giả lập được giao đủ năm hình thức giao dịch;
--   - cán bộ GL 04: lãnh đạo đơn vị phạm vi toàn thành phố (scope_kind city), xử lý dòng đối soát Kho bạc lệch không
--     gắn hồ sơ (unmatched_reference, chỉ cán bộ toàn thành phố thấy, docs/06 RLS-07) và chạy đối soát
--     (treasury.reconcile.run, escrow.manual_match của unit_leader, docs/06 mục 2). Tài khoản ký officer-gl-04 ở
--     infra/mocks/ca. Vai trò toàn thành phố cụ thể nào xử lý đối soát lệch là đề xuất của dev seed, không phải quyết
--     định: CẦN CHỐT: T3.13-RECON-OWNER.
-- admin_unit không sửa được sau khi nạp (trigger, CC-107): volume cũ nạp trước T2.18 phải xoá
-- (make down-v2 hoặc make db-reset) để có short_code.
\set ON_ERROR_STOP on

-- T2.21 (V2 lần 3, G-SEED): national_id_hash của chủ sử dụng giả lập tính đúng công thức identity-service
-- (services/identity/src/Identity.Infrastructure/Support.cs, PgCryptoPiiProtector.HashNationalId):
-- SHA-256(UTF-8(số định danh || GDDD_NATIONAL_ID_PEPPER)), 32 byte. Muối truyền vào bằng biến psql
-- national_id_pepper (dịch vụ dev-seed của docker-compose.yml lấy từ GDDD_NATIONAL_ID_PEPPER, cùng env_file với
-- identity-service), không ghi trong tệp này. Đổi muối trong .env thì phải nạp lại dev seed trên volume mới.
\if :{?national_id_pepper}
\else
DO $$ BEGIN RAISE EXCEPTION 'Thiếu biến psql national_id_pepper (GDDD_NATIONAL_ID_PEPPER), xem đầu tệp'; END $$;
\endif
SELECT length(:'national_id_pepper') >= 16 AS national_id_pepper_ok \gset
\if :national_id_pepper_ok
\else
DO $$ BEGIN RAISE EXCEPTION 'national_id_pepper ngắn hơn 16 ký tự (PiiSecrets.MinLength của identity-service)'; END $$;
\endif

BEGIN;

-- Danh mục 103 đơn vị hành chính cấp xã (31 phường, 72 xã) theo Nghị quyết 1668/NQ-UBTVQH15, không có cấp huyện,
-- kèm một đơn vị cũ đã sáp nhập trước 01/7/2025 để kiểm tra lọc theo ngày hiệu lực. Mã, mã viết tắt, toạ độ và
-- ranh giới là dữ liệu mẫu của máy phát triển (không phải mã hay ranh giới chính thức).
INSERT INTO land_parcel.admin_unit
  (code, name, short_code, level, parent_code, status, valid_from, valid_to, legal_basis, centroid, boundary)
VALUES
  ('GL00000', 'Phường An Cư', NULL, 'ward', '92', 'merged', '2020-01-01', '2025-07-01',
   'Nghị quyết 1668/NQ-UBTVQH15', ST_SetSRID(ST_MakePoint(105.78, 10.03), 4326), ST_Multi(ST_MakeEnvelope(105.76, 10.02, 105.80, 10.04, 4326))),
  ('GL00001', 'Phường Ninh Kiều', 'NK', 'ward', '92', 'active', '2025-07-01', NULL,
   'Nghị quyết 1668/NQ-UBTVQH15', ST_SetSRID(ST_MakePoint(105.77, 10.03), 4326), ST_Multi(ST_MakeEnvelope(105.76, 10.02, 105.78, 10.04, 4326))),
  ('GL00002', 'Xã Phong Điền', 'PD', 'commune', '92', 'active', '2025-07-01', NULL,
   'Nghị quyết 1668/NQ-UBTVQH15', ST_SetSRID(ST_MakePoint(105.79, 10.03), 4326), ST_Multi(ST_MakeEnvelope(105.78, 10.02, 105.80, 10.04, 4326))),
  ('GL00003', 'Phường An Bình', 'AB', 'ward', '92', 'active', '2025-07-01', NULL,
   'Nghị quyết 1668/NQ-UBTVQH15', ST_SetSRID(ST_MakePoint(105.45, 9.55), 4326), NULL),
  ('GL00004', 'Phường Bình Thủy', 'BT', 'ward', '92', 'active', '2025-07-01', NULL,
   'Nghị quyết 1668/NQ-UBTVQH15', ST_SetSRID(ST_MakePoint(105.51, 9.556), 4326), NULL),
  ('GL00005', 'Phường Cái Khế', 'CK', 'ward', '92', 'active', '2025-07-01', NULL,
   'Nghị quyết 1668/NQ-UBTVQH15', ST_SetSRID(ST_MakePoint(105.57, 9.562), 4326), NULL),
  ('GL00006', 'Phường Cái Răng', 'CR', 'ward', '92', 'active', '2025-07-01', NULL,
   'Nghị quyết 1668/NQ-UBTVQH15', ST_SetSRID(ST_MakePoint(105.63, 9.55), 4326), NULL),
  ('GL00007', 'Phường Đại Thành', 'DT', 'ward', '92', 'active', '2025-07-01', NULL,
   'Nghị quyết 1668/NQ-UBTVQH15', ST_SetSRID(ST_MakePoint(105.69, 9.556), 4326), NULL),
  ('GL00008', 'Phường Hưng Phú', 'HP', 'ward', '92', 'active', '2025-07-01', NULL,
   'Nghị quyết 1668/NQ-UBTVQH15', ST_SetSRID(ST_MakePoint(105.75, 9.562), 4326), NULL),
  ('GL00009', 'Phường Khánh Hòa', 'KH', 'ward', '92', 'active', '2025-07-01', NULL,
   'Nghị quyết 1668/NQ-UBTVQH15', ST_SetSRID(ST_MakePoint(105.81, 9.55), 4326), NULL),
  ('GL00010', 'Phường Long Bình', 'LB', 'ward', '92', 'active', '2025-07-01', NULL,
   'Nghị quyết 1668/NQ-UBTVQH15', ST_SetSRID(ST_MakePoint(105.87, 9.556), 4326), NULL),
  ('GL00011', 'Phường Long Mỹ', 'LM', 'ward', '92', 'active', '2025-07-01', NULL,
   'Nghị quyết 1668/NQ-UBTVQH15', ST_SetSRID(ST_MakePoint(105.93, 9.562), 4326), NULL),
  ('GL00012', 'Phường Long Phú 1', 'LP', 'ward', '92', 'active', '2025-07-01', NULL,
   'Nghị quyết 1668/NQ-UBTVQH15', ST_SetSRID(ST_MakePoint(105.99, 9.55), 4326), NULL),
  ('GL00013', 'Phường Long Tuyền', 'LT', 'ward', '92', 'active', '2025-07-01', NULL,
   'Nghị quyết 1668/NQ-UBTVQH15', ST_SetSRID(ST_MakePoint(106.05, 9.556), 4326), NULL),
  ('GL00014', 'Phường Mỹ Quới', 'MQ', 'ward', '92', 'active', '2025-07-01', NULL,
   'Nghị quyết 1668/NQ-UBTVQH15', ST_SetSRID(ST_MakePoint(105.454, 9.624), 4326), NULL),
  ('GL00015', 'Phường Mỹ Xuyên', 'MX', 'ward', '92', 'active', '2025-07-01', NULL,
   'Nghị quyết 1668/NQ-UBTVQH15', ST_SetSRID(ST_MakePoint(105.514, 9.612), 4326), NULL),
  ('GL00016', 'Phường Ngã Bảy', 'NB', 'ward', '92', 'active', '2025-07-01', NULL,
   'Nghị quyết 1668/NQ-UBTVQH15', ST_SetSRID(ST_MakePoint(105.574, 9.618), 4326), NULL),
  ('GL00017', 'Phường Ngã Năm', 'NN', 'ward', '92', 'active', '2025-07-01', NULL,
   'Nghị quyết 1668/NQ-UBTVQH15', ST_SetSRID(ST_MakePoint(105.634, 9.624), 4326), NULL),
  ('GL00018', 'Phường Ô Môn', 'OM', 'ward', '92', 'active', '2025-07-01', NULL,
   'Nghị quyết 1668/NQ-UBTVQH15', ST_SetSRID(ST_MakePoint(105.694, 9.612), 4326), NULL),
  ('GL00019', 'Phường Phú Lợi', 'PL', 'ward', '92', 'active', '2025-07-01', NULL,
   'Nghị quyết 1668/NQ-UBTVQH15', ST_SetSRID(ST_MakePoint(105.754, 9.618), 4326), NULL),
  ('GL00020', 'Phường Phước Thới', 'PT', 'ward', '92', 'active', '2025-07-01', NULL,
   'Nghị quyết 1668/NQ-UBTVQH15', ST_SetSRID(ST_MakePoint(105.814, 9.624), 4326), NULL),
  ('GL00021', 'Phường Sóc Trăng', 'ST', 'ward', '92', 'active', '2025-07-01', NULL,
   'Nghị quyết 1668/NQ-UBTVQH15', ST_SetSRID(ST_MakePoint(105.874, 9.612), 4326), NULL),
  ('GL00022', 'Phường Tân An', 'TA', 'ward', '92', 'active', '2025-07-01', NULL,
   'Nghị quyết 1668/NQ-UBTVQH15', ST_SetSRID(ST_MakePoint(105.934, 9.618), 4326), NULL),
  ('GL00023', 'Phường Tân Lộc', 'TL', 'ward', '92', 'active', '2025-07-01', NULL,
   'Nghị quyết 1668/NQ-UBTVQH15', ST_SetSRID(ST_MakePoint(105.994, 9.624), 4326), NULL),
  ('GL00024', 'Phường Thốt Nốt', 'TN', 'ward', '92', 'active', '2025-07-01', NULL,
   'Nghị quyết 1668/NQ-UBTVQH15', ST_SetSRID(ST_MakePoint(106.054, 9.612), 4326), NULL),
  ('GL00025', 'Phường Thới An Đông', 'AA', 'ward', '92', 'active', '2025-07-01', NULL,
   'Nghị quyết 1668/NQ-UBTVQH15', ST_SetSRID(ST_MakePoint(105.458, 9.68), 4326), NULL),
  ('GL00026', 'Phường Thới Long', 'AC', 'ward', '92', 'active', '2025-07-01', NULL,
   'Nghị quyết 1668/NQ-UBTVQH15', ST_SetSRID(ST_MakePoint(105.518, 9.686), 4326), NULL),
  ('GL00027', 'Phường Thuận Hưng', 'TH', 'ward', '92', 'active', '2025-07-01', NULL,
   'Nghị quyết 1668/NQ-UBTVQH15', ST_SetSRID(ST_MakePoint(105.578, 9.674), 4326), NULL),
  ('GL00028', 'Phường Trung Nhứt', 'AD', 'ward', '92', 'active', '2025-07-01', NULL,
   'Nghị quyết 1668/NQ-UBTVQH15', ST_SetSRID(ST_MakePoint(105.638, 9.68), 4326), NULL),
  ('GL00029', 'Phường Vĩnh Châu', 'VC', 'ward', '92', 'active', '2025-07-01', NULL,
   'Nghị quyết 1668/NQ-UBTVQH15', ST_SetSRID(ST_MakePoint(105.698, 9.686), 4326), NULL),
  ('GL00030', 'Phường Vĩnh Phước', 'VP', 'ward', '92', 'active', '2025-07-01', NULL,
   'Nghị quyết 1668/NQ-UBTVQH15', ST_SetSRID(ST_MakePoint(105.758, 9.674), 4326), NULL),
  ('GL00031', 'Phường Vị Tân', 'VT', 'ward', '92', 'active', '2025-07-01', NULL,
   'Nghị quyết 1668/NQ-UBTVQH15', ST_SetSRID(ST_MakePoint(105.818, 9.68), 4326), NULL),
  ('GL00032', 'Phường Vị Thanh', 'AE', 'ward', '92', 'active', '2025-07-01', NULL,
   'Nghị quyết 1668/NQ-UBTVQH15', ST_SetSRID(ST_MakePoint(105.878, 9.686), 4326), NULL),
  ('GL00033', 'Xã An Lạc Thôn', 'AL', 'commune', '92', 'active', '2025-07-01', NULL,
   'Nghị quyết 1668/NQ-UBTVQH15', ST_SetSRID(ST_MakePoint(105.938, 9.674), 4326), NULL),
  ('GL00034', 'Xã An Ninh', 'AN', 'commune', '92', 'active', '2025-07-01', NULL,
   'Nghị quyết 1668/NQ-UBTVQH15', ST_SetSRID(ST_MakePoint(105.998, 9.68), 4326), NULL),
  ('GL00035', 'Xã An Thạnh', 'AT', 'commune', '92', 'active', '2025-07-01', NULL,
   'Nghị quyết 1668/NQ-UBTVQH15', ST_SetSRID(ST_MakePoint(106.058, 9.686), 4326), NULL),
  ('GL00036', 'Xã Châu Thành', 'CT', 'commune', '92', 'active', '2025-07-01', NULL,
   'Nghị quyết 1668/NQ-UBTVQH15', ST_SetSRID(ST_MakePoint(105.462, 9.736), 4326), NULL),
  ('GL00037', 'Xã Cờ Đỏ', 'CD', 'commune', '92', 'active', '2025-07-01', NULL,
   'Nghị quyết 1668/NQ-UBTVQH15', ST_SetSRID(ST_MakePoint(105.522, 9.742), 4326), NULL),
  ('GL00038', 'Xã Cù Lao Dung', 'CL', 'commune', '92', 'active', '2025-07-01', NULL,
   'Nghị quyết 1668/NQ-UBTVQH15', ST_SetSRID(ST_MakePoint(105.582, 9.748), 4326), NULL),
  ('GL00039', 'Xã Đại Hải', 'DH', 'commune', '92', 'active', '2025-07-01', NULL,
   'Nghị quyết 1668/NQ-UBTVQH15', ST_SetSRID(ST_MakePoint(105.642, 9.736), 4326), NULL),
  ('GL00040', 'Xã Đại Ngãi', 'DN', 'commune', '92', 'active', '2025-07-01', NULL,
   'Nghị quyết 1668/NQ-UBTVQH15', ST_SetSRID(ST_MakePoint(105.702, 9.742), 4326), NULL),
  ('GL00041', 'Xã Đông Hiệp', 'AF', 'commune', '92', 'active', '2025-07-01', NULL,
   'Nghị quyết 1668/NQ-UBTVQH15', ST_SetSRID(ST_MakePoint(105.762, 9.748), 4326), NULL),
  ('GL00042', 'Xã Đông Phước', 'DP', 'commune', '92', 'active', '2025-07-01', NULL,
   'Nghị quyết 1668/NQ-UBTVQH15', ST_SetSRID(ST_MakePoint(105.822, 9.736), 4326), NULL),
  ('GL00043', 'Xã Đông Thuận', 'AG', 'commune', '92', 'active', '2025-07-01', NULL,
   'Nghị quyết 1668/NQ-UBTVQH15', ST_SetSRID(ST_MakePoint(105.882, 9.742), 4326), NULL),
  ('GL00044', 'Xã Gia Hòa', 'GH', 'commune', '92', 'active', '2025-07-01', NULL,
   'Nghị quyết 1668/NQ-UBTVQH15', ST_SetSRID(ST_MakePoint(105.942, 9.748), 4326), NULL),
  ('GL00045', 'Xã Hiệp Hưng', 'HH', 'commune', '92', 'active', '2025-07-01', NULL,
   'Nghị quyết 1668/NQ-UBTVQH15', ST_SetSRID(ST_MakePoint(106.002, 9.736), 4326), NULL),
  ('GL00046', 'Xã Hòa An', 'HA', 'commune', '92', 'active', '2025-07-01', NULL,
   'Nghị quyết 1668/NQ-UBTVQH15', ST_SetSRID(ST_MakePoint(106.062, 9.742), 4326), NULL),
  ('GL00047', 'Xã Hòa Tú', 'HT', 'commune', '92', 'active', '2025-07-01', NULL,
   'Nghị quyết 1668/NQ-UBTVQH15', ST_SetSRID(ST_MakePoint(105.466, 9.81), 4326), NULL),
  ('GL00048', 'Xã Hỏa Lựu', 'HL', 'commune', '92', 'active', '2025-07-01', NULL,
   'Nghị quyết 1668/NQ-UBTVQH15', ST_SetSRID(ST_MakePoint(105.526, 9.798), 4326), NULL),
  ('GL00049', 'Xã Hồ Đắc Kiện', 'HD', 'commune', '92', 'active', '2025-07-01', NULL,
   'Nghị quyết 1668/NQ-UBTVQH15', ST_SetSRID(ST_MakePoint(105.586, 9.804), 4326), NULL),
  ('GL00050', 'Xã Kế Sách', 'KS', 'commune', '92', 'active', '2025-07-01', NULL,
   'Nghị quyết 1668/NQ-UBTVQH15', ST_SetSRID(ST_MakePoint(105.646, 9.81), 4326), NULL),
  ('GL00051', 'Xã Lai Hòa', 'LH', 'commune', '92', 'active', '2025-07-01', NULL,
   'Nghị quyết 1668/NQ-UBTVQH15', ST_SetSRID(ST_MakePoint(105.706, 9.798), 4326), NULL),
  ('GL00052', 'Xã Lâm Tân', 'AH', 'commune', '92', 'active', '2025-07-01', NULL,
   'Nghị quyết 1668/NQ-UBTVQH15', ST_SetSRID(ST_MakePoint(105.766, 9.804), 4326), NULL),
  ('GL00053', 'Xã Liêu Tú', 'AI', 'commune', '92', 'active', '2025-07-01', NULL,
   'Nghị quyết 1668/NQ-UBTVQH15', ST_SetSRID(ST_MakePoint(105.826, 9.81), 4326), NULL),
  ('GL00054', 'Xã Lịch Hội Thượng', 'AJ', 'commune', '92', 'active', '2025-07-01', NULL,
   'Nghị quyết 1668/NQ-UBTVQH15', ST_SetSRID(ST_MakePoint(105.886, 9.798), 4326), NULL),
  ('GL00055', 'Xã Long Hưng', 'AK', 'commune', '92', 'active', '2025-07-01', NULL,
   'Nghị quyết 1668/NQ-UBTVQH15', ST_SetSRID(ST_MakePoint(105.946, 9.804), 4326), NULL),
  ('GL00056', 'Xã Long Phú', 'AM', 'commune', '92', 'active', '2025-07-01', NULL,
   'Nghị quyết 1668/NQ-UBTVQH15', ST_SetSRID(ST_MakePoint(106.006, 9.81), 4326), NULL),
  ('GL00057', 'Xã Lương Tâm', 'AO', 'commune', '92', 'active', '2025-07-01', NULL,
   'Nghị quyết 1668/NQ-UBTVQH15', ST_SetSRID(ST_MakePoint(106.066, 9.798), 4326), NULL),
  ('GL00058', 'Xã Mỹ Hương', 'MH', 'commune', '92', 'active', '2025-07-01', NULL,
   'Nghị quyết 1668/NQ-UBTVQH15', ST_SetSRID(ST_MakePoint(105.47, 9.866), 4326), NULL),
  ('GL00059', 'Xã Mỹ Phước', 'MP', 'commune', '92', 'active', '2025-07-01', NULL,
   'Nghị quyết 1668/NQ-UBTVQH15', ST_SetSRID(ST_MakePoint(105.53, 9.872), 4326), NULL),
  ('GL00060', 'Xã Mỹ Tú', 'MT', 'commune', '92', 'active', '2025-07-01', NULL,
   'Nghị quyết 1668/NQ-UBTVQH15', ST_SetSRID(ST_MakePoint(105.59, 9.86), 4326), NULL),
  ('GL00061', 'Xã Ngọc Tố', 'NT', 'commune', '92', 'active', '2025-07-01', NULL,
   'Nghị quyết 1668/NQ-UBTVQH15', ST_SetSRID(ST_MakePoint(105.65, 9.866), 4326), NULL),
  ('GL00062', 'Xã Nhơn Ái', 'NA', 'commune', '92', 'active', '2025-07-01', NULL,
   'Nghị quyết 1668/NQ-UBTVQH15', ST_SetSRID(ST_MakePoint(105.71, 9.872), 4326), NULL),
  ('GL00063', 'Xã Nhơn Mỹ', 'NM', 'commune', '92', 'active', '2025-07-01', NULL,
   'Nghị quyết 1668/NQ-UBTVQH15', ST_SetSRID(ST_MakePoint(105.77, 9.86), 4326), NULL),
  ('GL00064', 'Xã Nhu Gia', 'NG', 'commune', '92', 'active', '2025-07-01', NULL,
   'Nghị quyết 1668/NQ-UBTVQH15', ST_SetSRID(ST_MakePoint(105.83, 9.866), 4326), NULL),
  ('GL00065', 'Xã Phong Nẫm', 'PN', 'commune', '92', 'active', '2025-07-01', NULL,
   'Nghị quyết 1668/NQ-UBTVQH15', ST_SetSRID(ST_MakePoint(105.89, 9.872), 4326), NULL),
  ('GL00066', 'Xã Phú Hữu', 'PH', 'commune', '92', 'active', '2025-07-01', NULL,
   'Nghị quyết 1668/NQ-UBTVQH15', ST_SetSRID(ST_MakePoint(105.95, 9.86), 4326), NULL),
  ('GL00067', 'Xã Phú Lộc', 'AP', 'commune', '92', 'active', '2025-07-01', NULL,
   'Nghị quyết 1668/NQ-UBTVQH15', ST_SetSRID(ST_MakePoint(106.01, 9.866), 4326), NULL),
  ('GL00068', 'Xã Phú Tâm', 'AQ', 'commune', '92', 'active', '2025-07-01', NULL,
   'Nghị quyết 1668/NQ-UBTVQH15', ST_SetSRID(ST_MakePoint(106.07, 9.872), 4326), NULL),
  ('GL00069', 'Xã Phụng Hiệp', 'AR', 'commune', '92', 'active', '2025-07-01', NULL,
   'Nghị quyết 1668/NQ-UBTVQH15', ST_SetSRID(ST_MakePoint(105.474, 9.922), 4326), NULL),
  ('GL00070', 'Xã Phương Bình', 'BX', 'commune', '92', 'active', '2025-07-01', NULL,
   'Nghị quyết 1668/NQ-UBTVQH15', ST_SetSRID(ST_MakePoint(105.534, 9.928), 4326), NULL),
  ('GL00071', 'Xã Tài Văn', 'TV', 'commune', '92', 'active', '2025-07-01', NULL,
   'Nghị quyết 1668/NQ-UBTVQH15', ST_SetSRID(ST_MakePoint(105.594, 9.934), 4326), NULL),
  ('GL00072', 'Xã Tân Bình', 'TB', 'commune', '92', 'active', '2025-07-01', NULL,
   'Nghị quyết 1668/NQ-UBTVQH15', ST_SetSRID(ST_MakePoint(105.654, 9.922), 4326), NULL),
  ('GL00073', 'Xã Tân Hòa', 'AS', 'commune', '92', 'active', '2025-07-01', NULL,
   'Nghị quyết 1668/NQ-UBTVQH15', ST_SetSRID(ST_MakePoint(105.714, 9.928), 4326), NULL),
  ('GL00074', 'Xã Tân Long', 'AU', 'commune', '92', 'active', '2025-07-01', NULL,
   'Nghị quyết 1668/NQ-UBTVQH15', ST_SetSRID(ST_MakePoint(105.774, 9.934), 4326), NULL),
  ('GL00075', 'Xã Tân Phước Hưng', 'TP', 'commune', '92', 'active', '2025-07-01', NULL,
   'Nghị quyết 1668/NQ-UBTVQH15', ST_SetSRID(ST_MakePoint(105.834, 9.922), 4326), NULL),
  ('GL00076', 'Xã Tân Thạnh', 'TT', 'commune', '92', 'active', '2025-07-01', NULL,
   'Nghị quyết 1668/NQ-UBTVQH15', ST_SetSRID(ST_MakePoint(105.894, 9.928), 4326), NULL),
  ('GL00077', 'Xã Thạnh An', 'AV', 'commune', '92', 'active', '2025-07-01', NULL,
   'Nghị quyết 1668/NQ-UBTVQH15', ST_SetSRID(ST_MakePoint(105.954, 9.934), 4326), NULL),
  ('GL00078', 'Xã Thạnh Hòa', 'AW', 'commune', '92', 'active', '2025-07-01', NULL,
   'Nghị quyết 1668/NQ-UBTVQH15', ST_SetSRID(ST_MakePoint(106.014, 9.922), 4326), NULL),
  ('GL00079', 'Xã Thạnh Phú', 'AX', 'commune', '92', 'active', '2025-07-01', NULL,
   'Nghị quyết 1668/NQ-UBTVQH15', ST_SetSRID(ST_MakePoint(106.074, 9.928), 4326), NULL),
  ('GL00080', 'Xã Thạnh Quới', 'TQ', 'commune', '92', 'active', '2025-07-01', NULL,
   'Nghị quyết 1668/NQ-UBTVQH15', ST_SetSRID(ST_MakePoint(105.478, 9.996), 4326), NULL),
  ('GL00081', 'Xã Thạnh Thới An', 'AY', 'commune', '92', 'active', '2025-07-01', NULL,
   'Nghị quyết 1668/NQ-UBTVQH15', ST_SetSRID(ST_MakePoint(105.538, 9.984), 4326), NULL),
  ('GL00082', 'Xã Thạnh Xuân', 'TX', 'commune', '92', 'active', '2025-07-01', NULL,
   'Nghị quyết 1668/NQ-UBTVQH15', ST_SetSRID(ST_MakePoint(105.598, 9.99), 4326), NULL),
  ('GL00083', 'Xã Thới An Hội', 'AZ', 'commune', '92', 'active', '2025-07-01', NULL,
   'Nghị quyết 1668/NQ-UBTVQH15', ST_SetSRID(ST_MakePoint(105.658, 9.996), 4326), NULL),
  ('GL00084', 'Xã Thới Hưng', 'BA', 'commune', '92', 'active', '2025-07-01', NULL,
   'Nghị quyết 1668/NQ-UBTVQH15', ST_SetSRID(ST_MakePoint(105.718, 9.984), 4326), NULL),
  ('GL00085', 'Xã Thới Lai', 'BB', 'commune', '92', 'active', '2025-07-01', NULL,
   'Nghị quyết 1668/NQ-UBTVQH15', ST_SetSRID(ST_MakePoint(105.778, 9.99), 4326), NULL),
  ('GL00086', 'Xã Thuận Hòa', 'BC', 'commune', '92', 'active', '2025-07-01', NULL,
   'Nghị quyết 1668/NQ-UBTVQH15', ST_SetSRID(ST_MakePoint(105.838, 9.996), 4326), NULL),
  ('GL00087', 'Xã Trần Đề', 'TD', 'commune', '92', 'active', '2025-07-01', NULL,
   'Nghị quyết 1668/NQ-UBTVQH15', ST_SetSRID(ST_MakePoint(105.898, 9.984), 4326), NULL),
  ('GL00088', 'Xã Trung Hưng', 'BD', 'commune', '92', 'active', '2025-07-01', NULL,
   'Nghị quyết 1668/NQ-UBTVQH15', ST_SetSRID(ST_MakePoint(105.958, 9.99), 4326), NULL),
  ('GL00089', 'Xã Trường Khánh', 'TK', 'commune', '92', 'active', '2025-07-01', NULL,
   'Nghị quyết 1668/NQ-UBTVQH15', ST_SetSRID(ST_MakePoint(106.018, 9.996), 4326), NULL),
  ('GL00090', 'Xã Trường Long', 'BE', 'commune', '92', 'active', '2025-07-01', NULL,
   'Nghị quyết 1668/NQ-UBTVQH15', ST_SetSRID(ST_MakePoint(106.078, 9.984), 4326), NULL),
  ('GL00091', 'Xã Trường Long Tây', 'BF', 'commune', '92', 'active', '2025-07-01', NULL,
   'Nghị quyết 1668/NQ-UBTVQH15', ST_SetSRID(ST_MakePoint(105.482, 10.052), 4326), NULL),
  ('GL00092', 'Xã Trường Thành', 'BG', 'commune', '92', 'active', '2025-07-01', NULL,
   'Nghị quyết 1668/NQ-UBTVQH15', ST_SetSRID(ST_MakePoint(105.542, 10.058), 4326), NULL),
  ('GL00093', 'Xã Trường Xuân', 'BH', 'commune', '92', 'active', '2025-07-01', NULL,
   'Nghị quyết 1668/NQ-UBTVQH15', ST_SetSRID(ST_MakePoint(105.602, 10.046), 4326), NULL),
  ('GL00094', 'Xã Vĩnh Hải', 'VH', 'commune', '92', 'active', '2025-07-01', NULL,
   'Nghị quyết 1668/NQ-UBTVQH15', ST_SetSRID(ST_MakePoint(105.662, 10.052), 4326), NULL),
  ('GL00095', 'Xã Vĩnh Lợi', 'VL', 'commune', '92', 'active', '2025-07-01', NULL,
   'Nghị quyết 1668/NQ-UBTVQH15', ST_SetSRID(ST_MakePoint(105.722, 10.058), 4326), NULL),
  ('GL00096', 'Xã Vĩnh Thạnh', 'BI', 'commune', '92', 'active', '2025-07-01', NULL,
   'Nghị quyết 1668/NQ-UBTVQH15', ST_SetSRID(ST_MakePoint(105.782, 10.046), 4326), NULL),
  ('GL00097', 'Xã Vĩnh Thuận Đông', 'BJ', 'commune', '92', 'active', '2025-07-01', NULL,
   'Nghị quyết 1668/NQ-UBTVQH15', ST_SetSRID(ST_MakePoint(105.842, 10.052), 4326), NULL),
  ('GL00098', 'Xã Vĩnh Trinh', 'BK', 'commune', '92', 'active', '2025-07-01', NULL,
   'Nghị quyết 1668/NQ-UBTVQH15', ST_SetSRID(ST_MakePoint(105.902, 10.058), 4326), NULL),
  ('GL00099', 'Xã Vĩnh Tường', 'BL', 'commune', '92', 'active', '2025-07-01', NULL,
   'Nghị quyết 1668/NQ-UBTVQH15', ST_SetSRID(ST_MakePoint(105.962, 10.046), 4326), NULL),
  ('GL00100', 'Xã Vĩnh Viễn', 'VV', 'commune', '92', 'active', '2025-07-01', NULL,
   'Nghị quyết 1668/NQ-UBTVQH15', ST_SetSRID(ST_MakePoint(106.022, 10.052), 4326), NULL),
  ('GL00101', 'Xã Vị Thanh 1', 'BM', 'commune', '92', 'active', '2025-07-01', NULL,
   'Nghị quyết 1668/NQ-UBTVQH15', ST_SetSRID(ST_MakePoint(106.082, 10.058), 4326), NULL),
  ('GL00102', 'Xã Vị Thủy', 'BN', 'commune', '92', 'active', '2025-07-01', NULL,
   'Nghị quyết 1668/NQ-UBTVQH15', ST_SetSRID(ST_MakePoint(105.486, 10.108), 4326), NULL),
  ('GL00103', 'Xã Xà Phiên', 'PX', 'commune', '92', 'active', '2025-07-01', NULL,
   'Nghị quyết 1668/NQ-UBTVQH15', ST_SetSRID(ST_MakePoint(105.546, 10.114), 4326), NULL)
ON CONFLICT (code) DO NOTHING;

-- Task T4.36 (V4 lần 2 G-06): vài dòng ánh xạ địa chỉ GIẢ LẬP cho màn A-13. Đơn vị cũ GL00000 tách vào hai
-- đơn vị hiện hành GL00001 và GL00002 nên is_ambiguous = true (cán bộ phải chọn theo tờ bản đồ, không gán tự
-- động; docs/03 mục 3.2, docs/07 A-13). Mọi giá trị đều giả lập, không phải bản đồ chuyển đổi thật.
INSERT INTO land_parcel.admin_unit_mapping
  (id, old_unit_code, new_unit_code, is_ambiguous, resolution_hint, effective_date, legal_basis)
VALUES
  ('00000000-0000-4000-8000-0000000a1001', 'GL00000', 'GL00001', true,
   'Theo số tờ bản đồ', '2025-07-01', 'Dữ liệu mẫu'),
  ('00000000-0000-4000-8000-0000000a1002', 'GL00000', 'GL00002', true,
   'Theo số tờ bản đồ', '2025-07-01', 'Dữ liệu mẫu')
ON CONFLICT (old_unit_code, new_unit_code) DO NOTHING;

-- Bốn thửa đất giả lập trong Phường Giả Lập Một. Thời hạn sử dụng của thửa 3 là giá trị giả lập.
INSERT INTO shared.land_parcel
  (id, parcel_code, map_sheet_no, parcel_no, admin_unit_code, address_text, land_type_code,
   area_m2, term_type, term_end_date, trade_status, sync_status, is_digitized)
VALUES
  ('00000000-0000-4000-8000-00000000a001', 'GL-000001', '901', '1', 'GL00001',
   'Số 12 Trần Hưng Đạo, phường Ninh Kiều, TP. Cần Thơ', 'ODT', 100.00, 'indefinite', NULL, 'in_case', 'matched', true),
  ('00000000-0000-4000-8000-00000000a002', 'GL-000002', '901', '2', 'GL00001',
   'Số 15 Trần Hưng Đạo, phường Ninh Kiều, TP. Cần Thơ', 'ODT', 100.00, 'indefinite', NULL, 'tradable', 'matched', true),
  ('00000000-0000-4000-8000-00000000a003', 'GL-000003', '901', '3', 'GL00001',
   'Số 88 Nguyễn Văn Cừ, phường Ninh Kiều, TP. Cần Thơ', 'CLN', 100.00, 'fixed_term', '2050-12-31', 'tradable', 'matched', true),
  ('00000000-0000-4000-8000-00000000a004', 'GL-000004', '901', '4', 'GL00001',
   'Số 40 đường 3/2, phường Ninh Kiều, TP. Cần Thơ', 'ODT', 100.00, 'indefinite', NULL, 'tradable', 'matched', true),
  -- T3.13: ba thửa giả lập thêm, cùng dạng.
  ('00000000-0000-4000-8000-00000000a005', 'GL-000005', '901', '5', 'GL00001',
   'Số 27 Mậu Thân, phường Ninh Kiều, TP. Cần Thơ', 'ODT', 100.00, 'indefinite', NULL, 'tradable', 'matched', true),
  ('00000000-0000-4000-8000-00000000a006', 'GL-000006', '901', '6', 'GL00001',
   'Số 104 Võ Văn Kiệt, phường Ninh Kiều, TP. Cần Thơ', 'CLN', 100.00, 'fixed_term', '2050-12-31', 'tradable', 'matched', true),
  ('00000000-0000-4000-8000-00000000a007', 'GL-000007', '901', '7', 'GL00001',
   'Số 56 Nguyễn Trãi, phường Ninh Kiều, TP. Cần Thơ', 'ODT', 100.00, 'indefinite', NULL, 'tradable', 'matched', true)
ON CONFLICT (id) DO NOTHING;

INSERT INTO land_parcel.parcel_geometry (parcel_id, geom, centroid, source_srid)
SELECT v.id::uuid, ST_Multi(ST_MakeEnvelope(v.x0, 10.0300, v.x0 + 0.0001, 10.0301, 4326)),
       ST_SetSRID(ST_MakePoint(v.x0 + 0.00005, 10.03005), 4326), 4326
  FROM (VALUES ('00000000-0000-4000-8000-00000000a001', 105.7700),
               ('00000000-0000-4000-8000-00000000a002', 105.7702),
               ('00000000-0000-4000-8000-00000000a003', 105.7704),
               ('00000000-0000-4000-8000-00000000a004', 105.7706),
               ('00000000-0000-4000-8000-00000000a005', 105.7708),
               ('00000000-0000-4000-8000-00000000a006', 105.7710),
               ('00000000-0000-4000-8000-00000000a007', 105.7712)) AS v(id, x0)
ON CONFLICT (parcel_id) DO NOTHING;

-- Giấy chứng nhận và chủ sử dụng giả lập của thửa GL-000002 (T2.18). Số giấy chứng nhận, số định danh che là
-- giá trị giả. national_id_hash: băm số định danh giả 999000000001 (công dân giả lập vneid-gl-0001) theo công thức
-- của identity-service ở đầu tệp (T2.21).
INSERT INTO land_parcel.certificate
  (id, parcel_id, certificate_no, issued_date, status, area_m2, term_type)
VALUES
  ('00000000-0000-4000-8000-0000000ce002', '00000000-0000-4000-8000-00000000a002', 'CT-015842',
   '2025-09-01', 'issued', 100.00, 'indefinite')
ON CONFLICT (id) DO NOTHING;

-- T2.20: giấy chứng nhận và chủ sử dụng giả lập của thửa GL-000003 (cùng công dân giả lập), cho luồng nộp → tiếp
-- nhận → nhận xử lý → duyệt có ký thật của make smoke-v2 (mục 6c). Tách khỏi GL-000002 (mục 6b tạo rồi huỷ hồ sơ):
-- hồ sơ đã công bố không thu hồi được, nên một stack chỉ chạy trọn luồng duyệt một lần trên thửa này.
INSERT INTO land_parcel.certificate
  (id, parcel_id, certificate_no, issued_date, status, area_m2, term_type, term_end_date)
VALUES
  ('00000000-0000-4000-8000-0000000ce003', '00000000-0000-4000-8000-00000000a003', 'CT-015843',
   '2025-09-01', 'issued', 100.00, 'fixed_term', '2050-12-31')
ON CONFLICT (id) DO NOTHING;

-- T2.22: giấy chứng nhận và chủ sử dụng giả lập của thửa GL-000004 (cùng công dân giả lập), riêng cho make smoke-v2
-- mục 6e (nộp với chữ ký không thuộc công dân, docs/04 QT-SIG6 nhánh công dân). Tách khỏi GL-000002: service còn hành
-- vi cũ nhận chữ ký đó thì hồ sơ thành submitted, công dân không huỷ được nữa, nên chỉ thửa này bị giữ.
INSERT INTO land_parcel.certificate
  (id, parcel_id, certificate_no, issued_date, status, area_m2, term_type)
VALUES
  ('00000000-0000-4000-8000-0000000ce004', '00000000-0000-4000-8000-00000000a004', 'CT-015844',
   '2025-09-01', 'issued', 100.00, 'indefinite')
ON CONFLICT (id) DO NOTHING;

-- T3.13: giấy chứng nhận giả lập của GL-000005..GL-000007 (số khớp infra/mocks/ilis/data/dev-seed-parcels.json).
INSERT INTO land_parcel.certificate
  (id, parcel_id, certificate_no, issued_date, status, area_m2, term_type, term_end_date)
VALUES
  ('00000000-0000-4000-8000-0000000ce005', '00000000-0000-4000-8000-00000000a005', 'CT-015845',
   '2025-09-01', 'issued', 100.00, 'indefinite', NULL),
  ('00000000-0000-4000-8000-0000000ce006', '00000000-0000-4000-8000-00000000a006', 'CT-015846',
   '2025-09-01', 'issued', 100.00, 'fixed_term', '2050-12-31'),
  ('00000000-0000-4000-8000-0000000ce007', '00000000-0000-4000-8000-00000000a007', 'CT-015847',
   '2025-09-01', 'issued', 100.00, 'indefinite', NULL)
ON CONFLICT (id) DO NOTHING;

INSERT INTO land_parcel.parcel_owner
  (id, parcel_id, certificate_id, owner_kind, full_name, national_id_masked, national_id_hash, is_primary, valid_from)
VALUES
  ('00000000-0000-4000-8000-0000000e0002', '00000000-0000-4000-8000-00000000a002',
   '00000000-0000-4000-8000-0000000ce002', 'citizen', 'Nguyễn Văn Minh', '9990•••••001',
   sha256(convert_to('999000000001' || :'national_id_pepper', 'UTF8')), true, '2025-09-01'),
  ('00000000-0000-4000-8000-0000000e0003', '00000000-0000-4000-8000-00000000a003',
   '00000000-0000-4000-8000-0000000ce003', 'citizen', 'Nguyễn Văn Minh', '9990•••••001',
   sha256(convert_to('999000000001' || :'national_id_pepper', 'UTF8')), true, '2025-09-01'),
  ('00000000-0000-4000-8000-0000000e0004', '00000000-0000-4000-8000-00000000a004',
   '00000000-0000-4000-8000-0000000ce004', 'citizen', 'Nguyễn Văn Minh', '9990•••••001',
   sha256(convert_to('999000000001' || :'national_id_pepper', 'UTF8')), true, '2025-09-01'),
  ('00000000-0000-4000-8000-0000000e0005', '00000000-0000-4000-8000-00000000a005',
   '00000000-0000-4000-8000-0000000ce005', 'citizen', 'Nguyễn Văn Minh', '9990•••••001',
   sha256(convert_to('999000000001' || :'national_id_pepper', 'UTF8')), true, '2025-09-01'),
  ('00000000-0000-4000-8000-0000000e0006', '00000000-0000-4000-8000-00000000a006',
   '00000000-0000-4000-8000-0000000ce006', 'citizen', 'Nguyễn Văn Minh', '9990•••••001',
   sha256(convert_to('999000000001' || :'national_id_pepper', 'UTF8')), true, '2025-09-01'),
  ('00000000-0000-4000-8000-0000000e0007', '00000000-0000-4000-8000-00000000a007',
   '00000000-0000-4000-8000-0000000ce007', 'citizen', 'Nguyễn Văn Minh', '9990•••••001',
   sha256(convert_to('999000000001' || :'national_id_pepper', 'UTF8')), true, '2025-09-01')
ON CONFLICT (id) DO NOTHING;

-- Volume nạp trước T2.21 có hai dòng trên với national_id_hash rỗng: điền băm (chỉ dòng giả lập, chỉ khi rỗng).
UPDATE land_parcel.parcel_owner
   SET national_id_hash = sha256(convert_to('999000000001' || :'national_id_pepper', 'UTF8'))
 WHERE id IN ('00000000-0000-4000-8000-0000000e0002', '00000000-0000-4000-8000-0000000e0003')
   AND national_id_hash IS NULL;

-- Kỳ bảng giá giả lập (T2.18): một vùng trong Phường Giả Lập Một, một dòng giá đất ODT vị trí 1, hệ số K
-- toàn thành phố cho ODT. Mọi con số là GIẢ LẬP, không phải bảng giá đất hay hệ số K thật của thành phố.
INSERT INTO pricing.land_price_zone
  (id, zone_code, name, admin_unit_code, segment_desc, price_period_id)
VALUES
  ('00000000-0000-4000-8000-0000000f0001', 'GL-Z01', 'Vùng giá số 01 - Phường Ninh Kiều', 'GL00001',
   'Mặt tiền đường Trần Hưng Đạo', '00000000-0000-4000-8000-0000000f0100')
ON CONFLICT (id) DO NOTHING;

INSERT INTO pricing.land_price_table
  (id, period_id, period_name, zone_id, land_type_code, position_code, position_desc, price_per_m2,
   valid_from, legal_basis)
VALUES
  ('00000000-0000-4000-8000-0000000f0002', '00000000-0000-4000-8000-0000000f0100',
   'Bảng giá đất TP Cần Thơ - khu vực Ninh Kiều', '00000000-0000-4000-8000-0000000f0001', 'ODT', 'position_1',
   'Vị trí 1 - mặt tiền đường', 10000000, '2026-01-01', 'Dữ liệu mẫu'),
  -- T3.13 (V3 G-03): đất CLN vị trí 1 cùng vùng, cho GL-000003, GL-000006. Con số GIẢ LẬP.
  ('00000000-0000-4000-8000-0000000f0004', '00000000-0000-4000-8000-0000000f0100',
   'Bảng giá đất TP Cần Thơ - khu vực Ninh Kiều', '00000000-0000-4000-8000-0000000f0001', 'CLN', 'position_1',
   'Vị trí 1 - mặt tiền đường', 1000000, '2026-01-01', 'Dữ liệu mẫu')
ON CONFLICT (id) DO NOTHING;

INSERT INTO pricing.k_coefficient
  (id, land_type_code, admin_unit_code, coefficient, valid_from, legal_basis)
VALUES
  ('00000000-0000-4000-8000-0000000f0003', 'ODT', NULL, 1.0000, '2026-01-01', 'Dữ liệu mẫu'),
  ('00000000-0000-4000-8000-0000000f0005', 'CLN', NULL, 1.0000, '2026-01-01', 'Dữ liệu mẫu')
ON CONFLICT (id) DO NOTHING;

-- Cán bộ giả lập (T2.20). Không có mật khẩu, không có tài khoản Keycloak; email miền .invalid.
INSERT INTO identity.officer (id, username, full_name, email, unit_name, external_id)
VALUES
  ('00000000-0000-4000-8000-0000000b0001', 'nguyen.van.hung', 'Nguyễn Văn Hùng',
   'hung.nv@example.com', 'Chi nhánh Văn phòng Đăng ký đất đai khu vực I', 'chua-gan-keycloak-gl-01'),
  ('00000000-0000-4000-8000-0000000b0002', 'tran.thi.mai', 'Trần Thị Mai',
   'mai.tt@example.com', 'Chi nhánh Văn phòng Đăng ký đất đai khu vực I', 'chua-gan-keycloak-gl-02'),
  ('00000000-0000-4000-8000-0000000b0003', 'le.quoc.bao', 'Lê Quốc Bảo',
   'bao.lq@example.com', 'Chi nhánh Văn phòng Đăng ký đất đai khu vực II', 'chua-gan-keycloak-gh-03'),
  ('00000000-0000-4000-8000-0000000b0004', 'dang.thi.lan', 'Đặng Thị Lan',
   'lan.dt@example.com', 'Văn phòng Đăng ký đất đai TP Cần Thơ', 'chua-gan-keycloak-gl-04')
ON CONFLICT (id) DO NOTHING;

-- Vai trò, phạm vi: GL 01 tiếp nhận và xác thực ở Phường Giả Lập Một, GL 02 lãnh đạo đơn vị ở đó, GH 03 xác thực ở
-- Xã Giả Lập Hai (kiểm phạm vi theo đơn vị hành chính).
INSERT INTO identity.officer_role (id, officer_id, role_code, valid_from)
VALUES
  ('00000000-0000-4000-8000-0000000b0101', '00000000-0000-4000-8000-0000000b0001', 'receiving_officer', '2026-01-01'),
  ('00000000-0000-4000-8000-0000000b0102', '00000000-0000-4000-8000-0000000b0001', 'verification_officer', '2026-01-01'),
  ('00000000-0000-4000-8000-0000000b0103', '00000000-0000-4000-8000-0000000b0002', 'unit_leader', '2026-01-01'),
  ('00000000-0000-4000-8000-0000000b0104', '00000000-0000-4000-8000-0000000b0003', 'verification_officer', '2026-01-01'),
  ('00000000-0000-4000-8000-0000000b0105', '00000000-0000-4000-8000-0000000b0004', 'unit_leader', '2026-01-01')
ON CONFLICT (id) DO NOTHING;

INSERT INTO identity.officer_data_scope (id, officer_id, scope_kind, admin_unit_code, valid_from)
VALUES
  ('00000000-0000-4000-8000-0000000b0201', '00000000-0000-4000-8000-0000000b0001', 'admin_unit', 'GL00001', '2026-01-01'),
  ('00000000-0000-4000-8000-0000000b0202', '00000000-0000-4000-8000-0000000b0002', 'admin_unit', 'GL00001', '2026-01-01'),
  ('00000000-0000-4000-8000-0000000b0203', '00000000-0000-4000-8000-0000000b0003', 'admin_unit', 'GL00002', '2026-01-01'),
  ('00000000-0000-4000-8000-0000000b0204', '00000000-0000-4000-8000-0000000b0004', 'city', NULL, '2026-01-01')
ON CONFLICT (id) DO NOTHING;

-- T3.13 (V3 G-06): mọi cán bộ giả lập được giao đủ năm hình thức (enum case_type, db/common V001).
INSERT INTO identity.officer_assigned_case_type (officer_id, case_type, note)
SELECT o.id::uuid, t.case_type::common.case_type, 'Dữ liệu mẫu'
  FROM (VALUES ('00000000-0000-4000-8000-0000000b0001'), ('00000000-0000-4000-8000-0000000b0002'),
               ('00000000-0000-4000-8000-0000000b0003'), ('00000000-0000-4000-8000-0000000b0004')) AS o(id)
 CROSS JOIN (VALUES ('transfer'), ('gift'), ('mortgage'), ('inheritance'), ('lease')) AS t(case_type)
ON CONFLICT (officer_id, case_type) DO NOTHING;

-- T4.15 (hợp đồng T4.C2): cán bộ thống kê giả lập GL 05 (statistics_officer, phạm vi toàn thành phố, không xem dữ liệu
-- cá nhân: scope_kind city, allow_personal_data false, docs/06 mục 3). Vai trò thứ năm còn [CẦN CHỐT] (docs/06 mục 1,
-- mục 2.8; docs/03 mục 5.4): bảng identity.role CHƯA có dòng statistics_officer nên ba lệnh dưới đây không chèn gì.
-- Chỉ chèn khi migration của identity đã thêm vai trò; không tự thêm dòng role ở dev seed (không đặt giá trị enum mới).
-- CẦN CHỐT: docs/06 mục 1 (vai trò thứ năm statistics_officer). Không có tài khoản ký (cán bộ thống kê không ký).
INSERT INTO identity.officer (id, username, full_name, email, unit_name, external_id)
SELECT '00000000-0000-4000-8000-0000000b0005', 'pham.van.tuan', 'Phạm Văn Tuấn',
       'tuan.pv@example.com', 'Phòng Thống kê - Sở Nông nghiệp và Môi trường', 'chua-gan-keycloak-gl-05'
 WHERE EXISTS (SELECT 1 FROM identity.role WHERE code = 'statistics_officer')
ON CONFLICT (id) DO NOTHING;

INSERT INTO identity.officer_role (id, officer_id, role_code, valid_from)
SELECT '00000000-0000-4000-8000-0000000b0106', '00000000-0000-4000-8000-0000000b0005', 'statistics_officer', '2026-01-01'
 WHERE EXISTS (SELECT 1 FROM identity.role WHERE code = 'statistics_officer')
ON CONFLICT (id) DO NOTHING;

INSERT INTO identity.officer_data_scope (id, officer_id, scope_kind, admin_unit_code, allow_personal_data, valid_from)
SELECT '00000000-0000-4000-8000-0000000b0205', '00000000-0000-4000-8000-0000000b0005', 'city', NULL, false, '2026-01-01'
 WHERE EXISTS (SELECT 1 FROM identity.role WHERE code = 'statistics_officer')
ON CONFLICT (id) DO NOTHING;

-- Gắn chứng thư người ký (T2.20, docs/03 mục 6.4b; CC-176 còn mở, đang áp đề xuất mặc định). provider_code
-- ca_mock, provider_signer_ref là key_id của infra/mocks/ca; tổ chức cấp, chủ thể dạng RFC 4514 như
-- x509.Certificate.Issuer/Subject.String() của giả lập. Hiệu lực cố định 2026-01-01 đến 2031-01-01 (giả lập).
INSERT INTO document.signer_certificate_binding
  (id, officer_id, provider_code, provider_signer_ref, certificate_serial, certificate_issuer, certificate_subject,
   certificate_valid_from, certificate_valid_to, declared_by, declare_reason)
VALUES
  ('00000000-0000-4000-8000-0000000b1001', '00000000-0000-4000-8000-0000000b0001', 'ca_mock', 'officer-gl-01', '7a0001',
   'CN=CA GIẢ LẬP - CẤP 2,O=TỔ CHỨC CHỨNG THỰC GIẢ LẬP,C=VN',
   'CN=CÁN BỘ GIẢ LẬP GL 01,O=VĂN PHÒNG ĐĂNG KÝ ĐẤT ĐAI GIẢ LẬP,C=VN',
   '2026-01-01T00:00:00Z', '2031-01-01T00:00:00Z', '00000000-0000-4000-8000-0000000b0000',
   'Chứng thư số đăng ký cho cán bộ ký duyệt'),
  ('00000000-0000-4000-8000-0000000b1002', '00000000-0000-4000-8000-0000000b0002', 'ca_mock', 'officer-gl-02', '7a0002',
   'CN=CA GIẢ LẬP - CẤP 2,O=TỔ CHỨC CHỨNG THỰC GIẢ LẬP,C=VN',
   'CN=CÁN BỘ GIẢ LẬP GL 02,O=VĂN PHÒNG ĐĂNG KÝ ĐẤT ĐAI GIẢ LẬP,C=VN',
   '2026-01-01T00:00:00Z', '2031-01-01T00:00:00Z', '00000000-0000-4000-8000-0000000b0000',
   'Chứng thư số đăng ký cho cán bộ ký duyệt'),
  ('00000000-0000-4000-8000-0000000b1003', '00000000-0000-4000-8000-0000000b0003', 'ca_mock', 'officer-gl-03', '7a0003',
   'CN=CA GIẢ LẬP - CẤP 2,O=TỔ CHỨC CHỨNG THỰC GIẢ LẬP,C=VN',
   'CN=CÁN BỘ GIẢ LẬP GH 03,O=VĂN PHÒNG ĐĂNG KÝ ĐẤT ĐAI GIẢ LẬP,C=VN',
   '2026-01-01T00:00:00Z', '2031-01-01T00:00:00Z', '00000000-0000-4000-8000-0000000b0000',
   'Chứng thư số đăng ký cho cán bộ ký duyệt'),
  ('00000000-0000-4000-8000-0000000b1004', '00000000-0000-4000-8000-0000000b0004', 'ca_mock', 'officer-gl-04', '7a0004',
   'CN=CA GIẢ LẬP - CẤP 2,O=TỔ CHỨC CHỨNG THỰC GIẢ LẬP,C=VN',
   'CN=CÁN BỘ GIẢ LẬP GL 04,O=VĂN PHÒNG ĐĂNG KÝ ĐẤT ĐAI GIẢ LẬP,C=VN',
   '2026-01-01T00:00:00Z', '2031-01-01T00:00:00Z', '00000000-0000-4000-8000-0000000b0000',
   'Chứng thư số đăng ký cho cán bộ ký duyệt')
ON CONFLICT (id) DO NOTHING;

-- Một hồ sơ chuyển nhượng giả lập đã công bố tin, và tin rao bán giả lập của nó. Dùng để kiểm
-- lớp tile tin rao bán và kiểm svc_transaction không thấy hồ sơ khi chưa đặt biến phiên.
INSERT INTO shared.transaction_case
  (id, case_code, case_type, state, step_no, parcel_id, admin_unit_code, published_at)
VALUES
  ('00000000-0000-4000-8000-00000000c001', 'GL-GL-000-0001', 'transfer', 'published', 5,
   '00000000-0000-4000-8000-00000000a001', 'GL00001', now())
ON CONFLICT (id) DO NOTHING;

INSERT INTO "transaction".listing
  (id, case_id, parcel_id, admin_unit_code, land_type_code, title, address_display, area_m2,
   price_vnd, price_per_m2, status, article55_passed_count, published_at)
VALUES
  ('00000000-0000-4000-8000-00000000d001', '00000000-0000-4000-8000-00000000c001',
   '00000000-0000-4000-8000-00000000a001', 'GL00001', 'ODT',
   'Nhà ở riêng lẻ, mặt tiền đường Trần Hưng Đạo, phường Ninh Kiều', 'Số 15 Trần Hưng Đạo, phường Ninh Kiều, TP. Cần Thơ', 100.00,
   1800000000, 18000000, 'published', 4, now())
ON CONFLICT (id) DO NOTHING;

-- T4.25 (V4 lần 1 G-03): một lịch báo cáo định kỳ GIẢ LẬP cấp thành phố để màn A-20 và tác vụ nền mở kỳ của
-- reporting-service kiểm được trên cụm dev. Hợp đồng chưa có đường tạo lịch (PUT /admin/periodic-report-schedules/{code}
-- chỉ sửa lịch đã có) và danh sách báo cáo thật chưa chốt: CẦN CHỐT: docs/03 mục 10.21. Tên, tần suất, hạn nộp dưới
-- đây là giá trị giả lập, không phải báo cáo thật nào; không có biểu mẫu (template_code NULL), không ghi căn cứ.
INSERT INTO reporting.periodic_report_schedule
  (code, name, frequency, due_offset_days, reminder_before_days, recipient_label, template_code, scope_kind,
   requires_signature, is_active, legal_basis)
VALUES
  ('bao_cao_tong_hop_thang', 'Báo cáo tổng hợp tháng', 'monthly', 10, 3, 'Phòng Tổng hợp - Sở Nông nghiệp và Môi trường',
   NULL, 'city', true, true, NULL)
ON CONFLICT (code) DO NOTHING;

-- T4.40: đặt ngưỡng duyệt hai cấp GIẢ LẬP cho máy phát triển. Từ transaction V015 (T4.C6, NB-04) khoá
-- two_level_approval_vnd khởi tạo JSON null (chưa đặt); còn null thì duyệt hồ sơ trả 503
-- INTEGRATION_NOT_CONNECTED (two_level_approval_vnd, not_configured) và make smoke-v2 hỏng ở bước duyệt.
-- Giá trị 5.000.000.000 đồng dưới đây là GIẢ LẬP của dev seed (lớn hơn giá hồ sơ smoke 1 tỷ để duyệt thường),
-- KHÔNG phải ngưỡng chính thức; ngưỡng thật là cấu hình của bản triển khai (docs/04 QT-S10), không có trong
-- mã nguồn hay lược đồ. Chỉ đặt khi giá trị đang là JSON null (chạy lại không đổi gì, và không ghi đè bản
-- triển khai đã đặt ngưỡng khác). Dòng system_setting_history theo ràng buộc V012: change_kind 'applied'
-- (mặc định), proposal_id rỗng, changed_by_label là nhãn dev seed giả lập, old_value JSON null, new_value
-- giá trị mới, effective_from now(). Quy ước migration (V004, V010, V011, V015) ghi lịch sử trực tiếp mà không
-- tăng version; version dừng ở 1 như QT-S10 mô tả cho tới khi cán bộ đặt ngưỡng qua PUT /admin/settings.
WITH old AS (
  SELECT key, value
    FROM "transaction".system_setting
   WHERE key = 'two_level_approval_vnd'
     AND value = 'null'::jsonb
), upd AS (
  UPDATE "transaction".system_setting s
     SET value = '5000000000'::jsonb
    FROM old
   WHERE s.key = old.key
  RETURNING s.key
)
INSERT INTO "transaction".system_setting_history
  (setting_key, old_value, new_value, change_note, changed_by_label, change_kind, effective_from)
SELECT old.key, old.value, '5000000000'::jsonb,
       'Khởi tạo cấu hình máy phát triển: ngưỡng duyệt hai cấp 5.000.000.000 đồng; ngưỡng chính thức do cấu hình của bản triển khai quyết định (docs/04 QT-S10).',
       'dev-seed', 'applied', now()
  FROM old
  JOIN upd ON upd.key = old.key;

COMMIT;
