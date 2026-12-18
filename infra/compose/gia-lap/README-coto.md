# Bản demo Đặc khu Cô Tô (từ `docs/geo_coto/`)

Dữ liệu thửa sinh từ `docs/geo_coto/CoTo_BanDo_data.js` (lớp `coto:CoTo1`, 7.967 thửa, WGS84)
bằng `python3 -I infra/compose/gia-lap/tao-coto-sql.py` → `coto-du-lieu.sql` (đã commit sẵn).

Bật cho một máy phát triển/máy demo: thêm vào `.env.dev` (hoặc `.env`) rồi dựng lại từ đầu:

```dotenv
DEMO_LOCALITY=coto
LOCALITY_NAME=Cô Tô
LOCALITY_SHORT_NAME=Cô Tô
REGISTRY_OFFICE_NAME=Văn phòng Đăng ký đất đai TP. Quảng Ninh
LEGACY_PROVINCES=QN:Quảng Ninh
MAP_INITIAL_VIEW=107.866,21.097,11
MAP_INITIAL_BOUNDS=107.706,20.943,108.025,21.251
```

Ghi chú dữ liệu:

- Đơn vị: `QN` — Thành phố Quảng Ninh (cấp city, danh nghĩa cha) và `7192` — Đặc khu Cô Tô
  (`level='commune'`, `short_code='CT'`, đúng mã `maDVHCXa` trong dữ liệu nguồn). Lược đồ chưa
  có enum `special_zone` nên đặc khu lưu ở cấp tương đương xã/phường.
- Loại đất nguồn (mã TT27, có ghép như `ONT+CLN`) quy về 7 mã của lược đồ theo thứ tự ưu tiên
  ODT/ONT → TMD → SKC/nhóm công trình → LUA/LUC/LUK → CLN → NNP (xem `tao-coto-sql.py`).
  Bản gốc giữ `loaiDat` chỉ trong script; bản demo hiển thị loại đã quy đổi.
- Chỉ nạp đúng thuộc tính của shapefile/GeoJSON: tờ, số thửa, loại đất, diện tích, `TTDangKy`
  (giữ trong bảng tạm, không có cột đích), hình học; sau đó bản cập nhật TTC (nếu có tệp) bổ sung
  chủ sử dụng, Giấy chứng nhận và địa chỉ/loại đất/diện tích pháp lý. Hạn sử dụng `fixed_term` đặt
  mốc mẫu `2050-12-31`; `trade_status='tradable'` là giả định demo.
- Bảng giá đất mẫu cho Cô Tô nằm ở `coto-gia-dat.sql` (nạp tự động sau `coto-du-lieu.sql`): 7 vùng
  theo khu/thôn, 7 loại đất trong danh mục, 4 vị trí, hệ số K mẫu; kỳ ghi rõ "Bảng giá đất Đặc khu
  Cô Tô (dữ liệu mẫu)". **Toàn bộ giá và hệ số K là số mẫu trình diễn, không phải bảng giá hay
  hệ số chính thức** — thay bằng dữ liệu nguồn khi có. Vùng giá chưa có `geom` nên tra giá theo
  thửa trả `PRICE_REFERENCE_UNAVAILABLE` (đúng hợp đồng, không đoán vị trí).
- Đổi lại Cần Thơ: bỏ `DEMO_LOCALITY=coto` (và các biến địa phương) khỏi `.env.dev` rồi dựng
  lại volume PostgreSQL (`deploy_dev.sh` chọn xoá) — hai bộ seed không nạp chồng lên nhau.

## Bản đồ hiện trạng (WMS) và lớp thửa

- Web thêm lớp raster `htsdd` gọi WMS GeoServer của đơn vị (`docs/geo_coto`):
  `https://exchange.geoaiot.vn/geoserver/coto/wms?...` — nginx proxy cùng nguồn `/geoserver/` →
  `http://113.61.108.41:8080/geoserver/` (xem `nginx-exchange.geoaiot.vn.conf` / `nginx.conf`).
  Không gọi trực tiếp IP GeoServer từ trình duyệt để tránh CORS/mixed-content/CSP.
- Lớp vector `parcels` (MVT `/api/v1/tiles/parcels/{z}/{x}/{y}`) vẽ 7.967 thửa đã nạp từ
  `CoTo_BanDo_data.js`, hiển thị từ zoom 15; lớp WMS hiển thị từ zoom 10.
- Ảnh nền trang chủ đổi sang `web/public/images/trang-chu-ban-do-co-to.png` (bản đồ thửa đất dựng từ
  `CoTo_BanDo_data.js` theo phong cách trang GIS Cô Tô — `CoTo-GIS.html`).

## Tài khoản công dân đăng nhập bằng VNeID giả lập

`coto-vneid-demo.sql` nạp chủ sử dụng mẫu cho 9 thửa đất Cô Tô chưa có chủ trong seed, khớp với ba
công dân thêm trong `infra/mocks/vneid/data/citizens.json`. Trên trang đăng nhập VNeID giả lập chọn:

| Công dân chọn trên trang VNeID | Sub | Số định danh giả | Thửa đất trong "Thửa đất của tôi" |
|---|---|---|---|
| Phạm Văn An | `vneid-ct-0001` | `999100000001` | Tờ 195: thửa 1, 10, 11 |
| Hoàng Thị Bình | `vneid-ct-0002` | `999100000002` | Tờ 195: thửa 102, 103, 104 |
| Vũ Quốc Cường | `vneid-ct-0003` | `999100000003` | Tờ 195: thửa 105, 106, 107 |

Đây là nhân vật giả định phục vụ trình diễn (số `9991…`), không phải người thật và không phải chủ
sử dụng thật của các thửa đất trên.

(Chú thích thêm: đặt `Gddd__LegacyProvinceNames__QN=Quảng Ninh` để báo cáo hiển thị tên thay vì mã `QN`.)

## Tài khoản quản trị hệ thống mẫu (`system_admin`) cho luồng sổ cái Besu

| Tài khoản | Mật khẩu demo | Vai trò | Phạm vi |
|---|---|---|---|
| `quantri.hethong` | `QuanTri@2026` | `system_admin` | Cấu hình hệ thống; **không xem nội dung hồ sơ** (ràng buộc 9) |

- Đây là tài khoản **dữ liệu mẫu** phục vụ trình diễn màn A-12 Cài đặt (`/admin/cai-dat`) và luồng
  đề nghị đổi lớp sổ cái (Pha 2a: `ledger_secondary_network = besu`), phê duyệt bằng tài khoản
  `dang.thi.lan` (`unit_leader`) hiện có. Không dùng tài khoản này để xử lý hồ sơ; vai trò
  `system_admin` bị từ chối đọc nội dung hồ sơ (`identity.role.can_view_case_content = false`).
- `coto-besu-demo.sql` chèn `identity.officer` (`00000000-0000-4000-8000-0000000c0002`) và
  `identity.officer_role` (`system_admin`); tệp được `dev-seed` nạp tự động trong nhánh
  `DEMO_LOCALITY=coto` và chạy lại an toàn (`ON CONFLICT DO NOTHING`).
- Chạy script sau khi Keycloak và PostgreSQL đã lên để tạo/liên kết tài khoản Keycloak realm
  `officers` (id cố định trùng `identity.officer.external_id`), gán mật khẩu demo, gán vai trò
  realm `system_admin` và đăng ký TOTP:
  ```bash
  bash infra/compose/scripts/tao-tai-khoan-quan-tri-demo.sh
  ```
  Script idempotent: chạy lại không tạo trùng, **không đổi mật khẩu đang dùng**, không đổi TOTP đã
  có. Realm cán bộ bắt buộc 2FA (`CONFIGURE_TOTP` là required action mặc định), nên lần đăng nhập
  đầu tiên bằng tay sẽ buộc cấu hình ứng dụng TOTP; script làm bước này qua luồng đăng nhập trình
  duyệt.
- Bí mật TOTP của `quantri.hethong` chỉ được lưu ở tệp **chỉ trên máy chủ** (mẫu tên tệp đã có
  trong `.gitignore` của kho để không bao giờ bị commit), mode `600`: mặc định
  `<gốc triển khai>/.demo-system-admin-totp` (trên máy chủ demo là
  `/home/dev/geoiot.exchange/sandat-deploy-dev/.demo-system-admin-totp`), nội dung một dòng là
  chuỗi bí mật TOTP như Keycloak trả trong trường `totpSecret` (cùng cách tính với hàm `totp`
  trong `infra/keycloak/tests/kiem-thu-realm.py`). **Không commit, không in tệp này**; automation
  (Task 8) đọc tệp trên máy chủ để sinh mã TOTP 6 số/30 giây.
- Tài khoản lãnh đạo đơn vị phê duyệt là `dang.thi.lan` (`unit_leader`) hiện có, mật khẩu demo
  `CanBo@2026`. Trong cutover Pha 2a → Pha 2b ngày 18/12/2026, credential OTP cũ của tài khoản này
  (không rõ bí mật) đã được xoá qua API quản trị Keycloak và đăng ký TOTP mới qua luồng đăng nhập
  trình duyệt; bí mật TOTP mới chỉ nằm ở tệp **chỉ trên máy chủ** mode `600` `root:root`
  `/home/dev/geoiot.exchange/sandat-deploy-dev/.demo-officer-totp` (mẫu tên tệp đã có trong
  `.gitignore`). **Không commit, không in tệp này**; cùng cách tính mã với hàm `totp` trong
  `infra/keycloak/tests/kiem-thu-realm.py`. Realm `officers` đặt `otpPolicyCodeReusable=false`: sau
  khi dùng một mã để đăng nhập, chờ sang cửa sổ 30 giây kế tiếp trước khi đăng nhập lại bằng cùng tệp
  bí mật. Đổi/khôi phục TOTP cho `dang.thi.lan`: xoá credential `otp` cũ qua API quản trị Keycloak,
  đặt `requiredActions` có `CONFIGURE_TOTP`, rồi đăng nhập bằng mật khẩu demo để đăng ký TOTP mới và
  lưu bí mật vào tệp trên.
- Lưu ý mạng thử Besu: chỉ đổi lớp sổ cái qua API/màn A-12 (đề nghị bằng `quantri.hethong`, duyệt
  bằng `dang.thi.lan`) rồi mới cập nhật `.env.dev` và khởi động lại `blockchain-service`; không
  sửa thẳng bảng cấu hình để né điều kiện cutover, không có cờ/biến nào tắt việc ghi mốc. Khoá
  validator và khoá ký chỉ nằm trên máy chủ, không vào kho mã. Biên bản cutover và kết quả kiểm ở
  `infra/besu/README.md` mục “Biên bản cutover Pha 2a → Pha 2b”.
- Đổi vai trò/khôi phục: xoá người dùng Keycloak `quantri.hethong` rồi chạy lại script (và xoá
  tệp bí mật TOTP cũ trên máy chủ nếu muốn đăng ký TOTP mới).

## Cập nhật từ `docs/geo_coto/tổng hợp dữ liệu đã đẩy lên TTC.xlsx`

`python3 infra/compose/gia-lap/tao-coto-ttc-sql.py` sinh `coto-ttc.sql` (gitignore, chứa tên/địa chỉ
trong nguồn) từ sheet `Data_TongHop` (3.462 dòng; khớp 3.461 thửa theo `<tờ>-<thửa>`, 1 dòng
`113-33` không có trên bản đồ). Script cập nhật địa chỉ, loại đất chính, diện tích pháp lý, thời hạn
(ngày/năm/tháng/lâu dài), nguồn gốc, hình thức sử dụng, chủ sử dụng + vợ/chồng (chỉ bản che số giấy
tờ) và Giấy chứng nhận (serial/số vào sổ, ngày cấp, loại GCN). Thời hạn dạng "50 năm/20 năm" không
đủ mốc tính ngày nên giữ hạn mẫu cũ. `dev-seed` tự chạy `coto-ttc.sql` sau `coto-du-lieu.sql` nếu tệp có.
