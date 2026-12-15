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

## Cấu hình (biến môi trường lúc build)

| Biến | Mặc định | Ghi chú |
|---|---|---|
| `EXPO_PUBLIC_API_BASE_URL` | `http://localhost:9080/api/v1` | CẦN CHỐT: MOB-03 |
| `EXPO_PUBLIC_API_MOCKING` | tắt | `enabled` thì mọi lời gọi đi qua `src/mocks/` (dữ liệu giả lập) |
| `EXPO_PUBLIC_WEB_PORTAL_URL` | `http://localhost:3000` | Bước ký số, chọn hình thức, hoàn thiện hồ sơ mở trên cổng web (CẦN CHỐT: MOB-02) |
| `EXPO_PUBLIC_VNEID_REDIRECT_URI` | `sangddcantho://dang-nhap/xu-ly` | redirect_uri của VNeID qua Keycloak (docs/04 QT-VR7; CẦN CHỐT: CC-228) |

Liên kết sâu quay về (`src/lib/deepLink.ts`, `src/app/+native-intent.tsx`): `sangddcantho://dang-nhap/xu-ly` (VNeID, không mở route mang `code`) và `sangddcantho://ho-so/<mã hồ sơ>/thanh-toan?don=<mã đơn nộp>` (`return_url` của `POST /payment-orders/{id}/transactions`, docs/04 QT-F28; CẦN CHỐT: CC-229). Kết quả thanh toán luôn đọc lại qua `GET /payment-orders/{id}`, không đọc từ địa chỉ quay về.

## Ràng buộc đã áp

- Đăng nhập chỉ bằng VNeID (realm công dân Keycloak). Token chỉ giữ trong bộ nhớ, không ghi xuống máy;
  số định danh chỉ hiện dạng che do máy chủ trả, không lưu.
- Không có ô tải giấy tờ nhân thân. Không hiện mã xác minh khi chưa ghi mốc ("Đang chờ ghi mốc").
- Khối AI định giá ở trạng thái "Đang phát triển", không có số.
