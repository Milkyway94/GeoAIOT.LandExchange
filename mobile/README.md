# Ứng dụng công dân trên điện thoại (T4.6)

Bản thu gọn của cổng công dân, 15 màn theo `design/M-*.dc.html`. Expo (React Native), expo-router,
TanStack Query, client sinh kiểu từ `contracts/openapi/`.

## Lệnh

```bash
npm ci
npm run start:mock      # chạy với API giả lập (EXPO_PUBLIC_API_MOCKING=enabled)
npm run typecheck
npm run lint
npm test
npm run bundle:android  # expo export --platform android
npm run bundle:ios      # expo export --platform ios
npm run export:web      # bản web xem trước, API giả lập
npm run gen:api         # sinh lại src/api/generated/ sau khi contracts/openapi/ đổi
```

`testTimeout` của Jest đặt 20000 ms (T4.33). Ở lần chạy lạnh (sau `npx jest --clearCache`), bài
đầu tiên của mỗi tệp test màn hình phải biến đổi Babel và nạp cả cây mô-đun của màn (expo-router,
lucide, msw...) nên mất khoảng 2,5–2,8 s so với khoảng 0,3 s lúc cache nóng. Máy bận thì vượt mức
mặc định 5000 ms và báo "Exceeded timeout". Chỉ nới thời gian chờ cả bài, không nới assert hay
thời gian chờ của `findBy`/`waitFor`.

## Cấu hình (biến môi trường lúc build)

| Biến | Mặc định | Ghi chú |
|---|---|---|
| `EXPO_PUBLIC_API_BASE_URL` | `http://localhost:9080/api/v1` | CẦN CHỐT: MOB-03 |
| `EXPO_PUBLIC_API_MOCKING` | tắt | `enabled` thì mọi lời gọi đi qua `src/mocks/` (dữ liệu giả lập) |
| `EXPO_PUBLIC_WEB_PORTAL_URL` | `http://localhost:3000` | Bước ký số, chọn hình thức, hoàn thiện hồ sơ mở trên cổng web (CẦN CHỐT: MOB-02) |
| `EXPO_PUBLIC_VNEID_REDIRECT_URI` | `<APP_SCHEME>://dang-nhap/xu-ly` | redirect_uri của VNeID qua Keycloak (docs/04 QT-VR7; CẦN CHỐT: CC-228) |

### Giá trị riêng của bản triển khai (T4.28, docs/10 mục 10.8, NB-04)

Không viết cứng trong mã (`src/lib/locality.ts`, `src/features/map/mapView.ts`, `app.config.ts`). Tên khoá và định dạng
trùng web (`web/src/lib/runtimeConfig.ts`, T4.27), thêm tiền tố `EXPO_PUBLIC_`; `APP_SCHEME`, `APP_SLUG`, `APP_BUNDLE_ID` chỉ có ở mobile.
Chưa đặt thì hiển thị trung tính như web (tên chung không kèm địa phương, không hiện địa chỉ, không hiện tổng đài, bản đồ
mở ở khung toàn quốc).
Mẫu bộ biến: `env/can-tho.env`, `env/trien-khai-mau.env` (DỮ LIỆU GIẢ LẬP). Nạp: `set -a; . env/<bản>.env; set +a` rồi build.

| Biến | Mặc định | Dùng ở |
|---|---|---|
| `EXPO_PUBLIC_LOCALITY_NAME` | chưa đặt | Tên sàn, tên Sở, tên ứng dụng (`app.config.ts` "name") |
| `EXPO_PUBLIC_REGISTRY_OFFICE_NAME` | chưa đặt ("Văn phòng Đăng ký đất đai" kèm tên địa phương nếu có) | Lời hướng dẫn liên hệ chi nhánh |
| `EXPO_PUBLIC_SUPPORT_HOTLINE` | chưa đặt (không hiển thị) | Chân trang, nút gọi ở màn phản ánh, hướng dẫn (`tel:` lấy phần số đầu chuỗi) |
| `EXPO_PUBLIC_SUPPORT_ADDRESS` | chưa đặt (không hiển thị) | Chân trang, nơi tiếp công dân |
| `EXPO_PUBLIC_LEGACY_PROVINCES` | rỗng | Địa bàn cấp tỉnh trước 01/7/2025, dạng `mã:tên,mã:tên`; mục chỉ có mã thì tên "Mã <mã>" (màn hiện tại lấy tên địa bàn cũ từ API) |
| `EXPO_PUBLIC_APP_SCHEME` | `sangdd` (trung tính, chỉ để chạy thử) | Lược đồ liên kết sâu, `app.config.ts` "scheme"; mỗi bản triển khai phải đặt riêng: `env/can-tho.env` là `sangddcantho`, `env/trien-khai-mau.env` là `sangddmau` (CẦN CHỐT: CC-228) |
| `EXPO_PUBLIC_MAP_INITIAL_VIEW` | chưa đặt (toàn quốc) | Khung nhìn bản đồ ban đầu, `kinh độ,vĩ độ,mức thu phóng` |
| `EXPO_PUBLIC_MAP_INITIAL_BOUNDS` | suy từ `MAP_INITIAL_VIEW`; không có cả hai thì toàn quốc | Khung tải danh sách ban đầu, `tây,nam,đông,bắc` |
| `APP_SLUG`, `APP_BUNDLE_ID` | `san-gddd`, `vn.gov.sangddd` | Chỉ lúc build: slug Expo, định danh gói iOS/Android (CẦN CHỐT: CC-231) |

Liên kết sâu quay về (`src/lib/deepLink.ts`, `src/app/+native-intent.tsx`): `<APP_SCHEME>://dang-nhap/xu-ly` (VNeID, không mở route mang `code`) và `<APP_SCHEME>://ho-so/<mã hồ sơ>/thanh-toan?don=<mã đơn nộp>` (`return_url` của `POST /payment-orders/{id}/transactions`, docs/04 QT-F28; CẦN CHỐT: CC-229). Kết quả thanh toán luôn đọc lại qua `GET /payment-orders/{id}`, không đọc từ địa chỉ quay về.

## Ràng buộc đã áp

- Đăng nhập chỉ bằng VNeID (realm công dân Keycloak). Token chỉ giữ trong bộ nhớ, không ghi xuống máy;
  số định danh chỉ hiện dạng che do máy chủ trả, không lưu.
- Không có ô tải giấy tờ nhân thân. Không hiện mã xác minh khi chưa ghi mốc ("Đang chờ ghi mốc").
- Khối AI định giá ở trạng thái "Đang phát triển", không có số.
