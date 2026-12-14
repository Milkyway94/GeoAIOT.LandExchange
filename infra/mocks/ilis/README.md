# Giả lập VNPT iLIS

Dịch vụ HTTP nhỏ viết bằng Go (chỉ thư viện chuẩn) cho máy phát triển và kiểm thử tự động của
`integration-gateway` (T1.7) và `land-parcel-service` (T1.6). Chọn Go vì `integration-gateway` viết
bằng Go (bảng 13.3), test của adapter dùng chung được kiểu dữ liệu và công cụ; không có phụ thuộc
ngoài nên dựng nhanh, image distroless nhỏ.

**API iLIS thật chưa có tài liệu** (`CẦN CHỐT: CC-08`). Mọi đường dẫn, tham số, hình dạng bản ghi
dưới đây là **đề xuất phía sàn** dựng theo `docs/05` mục 5.2 và các bảng bản sao đọc trong
`db/shared` (`land_parcel`) và `db/land_parcel` V002. Adapter phải đặt sau một interface nội bộ để
đổi khi có tài liệu thật.

## Dữ liệu

`data/parcels.json`, `data/admin-units.json`: **DỮ LIỆU GIẢ LẬP**, sinh bằng
`python3 -I data/sinh-du-lieu.py`. Tám thửa, mã phường, xã sau 01/7/2025 dạng ví dụ ở docs/04 (`92TA`,
`92NK`, `92CR`, `92PD`); ba thửa mang địa chỉ cũ trước hợp nhất, trong đó hai thửa thuộc đơn vị cũ tách
vào hai đơn vị mới nên iLIS không trả phường, xã hiện hành (`admin_unit_code = null`), dùng để kiểm
`e_addr_unresolved`. Số định danh dạng `999xxxxxxxxx` là số giả. Không có cấp huyện.

`data/dev-seed-parcels.json` (T3.13, sinh cùng script): bản đối chiếu sáu thửa GL-000002 đến GL-000007 của dev
seed `infra/compose/gia-lap/du-lieu-gia-lap.sql` (Phường Giả Lập Một `GL00001`, tờ 901), cùng diện tích, loại đất,
thời hạn, số Giấy chứng nhận, chủ sử dụng giả lập (số giả `999000000001`), mã `ILIS-GL-DEV-00000n`. Đổi dev seed thì
đổi cùng script này. GL-000001 (hồ sơ giả lập đang xử lý) không có ở đây. Chỉ nạp khi `ILIS_MOCK_DEV_SEED=true`
(Compose bật; mặc định tắt để kiểm thử tích hợp của integration-gateway giữ đúng bộ dữ liệu gốc).

Luồng hoàn tất đăng ký biến động trên cụm dev (docs/04 `QT-F15a`, `CC-212`): hồ sơ vào `registering` →
`POST /mock/certificates {"admin_unit_code":"GL00001","map_sheet_no":"901","parcel_no":"<n>"}` (cổng
`ILIS_MOCK_HOST_PORT`) → giả lập báo `integration-gateway` (`POST /api/v1/webhooks/ilis`, Bearer
`ILIS_MOCK_WEBHOOK_TOKEN`), sàn chạy `ilis_delta`, `land-parcel-service` thêm Giấy chứng nhận mới → cán bộ chọn ở
A-03 rồi `complete-registration`. Không có webhook thì gọi `POST /api/v1/admin/sync-jobs` hoặc chờ lịch.
Giới hạn: lược đồ bản ghi thửa chỉ có một `certificate`, adapter bỏ qua `previous_certificates`, nên trên sàn giấy cũ
vẫn `issued` cho tới khi hợp đồng có cách báo giấy bị thay (xem báo cáo T3.13, "Cần sửa hợp đồng").

## Đường dẫn (đề xuất)

| Phương thức, đường dẫn | Dùng cho |
|---|---|
| `GET /healthz` | healthcheck, không chịu kịch bản lỗi |
| `GET /ilis/v1/scenarios` | liệt kê kịch bản |
| `GET /ilis/v1/parcels?admin_unit_code=&page_size=&page_token=` | `ilis_full` |
| `GET /ilis/v1/parcels/changes?since=<RFC3339>&page_token=` | `ilis_delta`, trả `next_cursor` theo `source_updated_at` |
| `GET /ilis/v1/parcels/{ilis_parcel_id}` | tra cứu theo yêu cầu |
| `GET /ilis/v1/parcels/by-location?admin_unit_code=&map_sheet_no=&parcel_no=` | tra theo tờ, thửa |
| `GET /ilis/v1/certificates/{certificate_no}` | tra Giấy chứng nhận |
| `POST /ilis/v1/registrations` | ghi trả biến động sau bước 7, `CẦN CHỐT: CC-09`; tắt bằng `ILIS_MOCK_WRITEBACK_ENABLED=false` (trả 403). Từ T3.13 có lưu: cấp Giấy chứng nhận `new_certificate_no` cho thửa (giấy cũ `replaced`), gọi lại cùng số không cấp lần hai; số đã dùng ở thửa khác trả `409 certificate_no_taken` |
| `POST /mock/certificates` | chỉ cho kiểm thử (T3.13, V3 G-07), không chịu kịch bản, không cần mã truy cập: giả lập cán bộ cấp Giấy chứng nhận mới trên iLIS sau đăng ký biến động. Thân `{ilis_parcel_id}` hoặc `{admin_unit_code, map_sheet_no, parcel_no}`, tuỳ chọn `certificate_no` (vắng thì sinh `GL 1xxxxx`), `issued_date` (`YYYY-MM-DD`, vắng là hôm nay giờ Việt Nam), `land_users` (thay chủ sử dụng; vắng thì giữ). Trả `201 {data: {ilis_parcel_id, certificate, previous_certificates, source_updated_at, webhook}}`; cùng số đã cấp trả `200`. Giấy mới `issued`, giấy cũ vào `previous_certificates` với `replaced` và vẫn tra được ở `/certificates/{no}`; `source_updated_at` tăng (không lùi sau mốc lớn nhất đang có) để `ilis_delta` đọc được. Sau đó gửi thông báo biến động tới `ILIS_MOCK_WEBHOOK_URL` (`webhook`: `sent`, `failed`, `disabled`) |
| `DELETE /mock/state` | chỉ cho kiểm thử: bỏ mọi Giấy chứng nhận giả lập đã cấp, nạp lại bộ dữ liệu gốc |

Xác thực: `Authorization: Bearer $ILIS_MOCK_TOKEN` khi biến có giá trị (`CẦN CHỐT: CC-08`, bản ghi
`integration_endpoint` ghi `mtls`). Lỗi trả `{"error":{"code","message","simulated":true}}`.
Mọi phản hồi qua `/ilis/v1` có `X-Mock-Simulated: true`.

## Kịch bản

Chọn bằng header `X-Mock-Scenario` (từng lời gọi) hoặc biến `ILIS_MOCK_SCENARIO` (mặc định toàn
cục). Header `X-Mock-Error-Class` cho biết nhóm lỗi ở docs/05 mục 5.9.

| Kịch bản | Kết quả | Nhóm 5.9 / mã lỗi 5.10 |
|---|---|---|
| `normal` | dữ liệu đúng | — |
| `slow` | trễ `ILIS_MOCK_SLOW_DELAY` (1500ms) rồi trả đúng; vượt ngưỡng 1.000 ms | — (đầu nối `degraded`) |
| `timeout` | giữ kết nối `ILIS_MOCK_TIMEOUT_DELAY` (35s) rồi 504; client huỷ sớm thì cắt | `transport` |
| `http_500`, `http_502`, `http_503`, `http_504` | mã tương ứng | `transport` |
| `flaky` | 503 cho `X-Mock-Fail-Count` (mặc định 2) lần đầu cùng `X-Request-Id`, sau đó 200 | `transport` (kiểm thử lại) |
| `http_429` | 429, `Retry-After: 300` | `rate_limit` |
| `http_401`, `http_403` | 401, 403 | `auth` |
| `contract` | 200 nhưng sai lược đồ, `X-Ilis-Schema-Version: 999` | `contract` |
| `drift_owner` | tên chủ sử dụng chính lệch | `data_conflict` / `e_mismatch_owner` |
| `drift_area` | `area_m2` lệch 1,2% so với Giấy chứng nhận (`CẦN CHỐT: CC-64` ngưỡng 0,5%) | `data_conflict` / `e_area_diff` |
| `drift_address` | bỏ phường, xã hiện hành, trả địa chỉ cũ thuộc đơn vị cũ tách nhiều nơi | `data_conflict` / `e_addr_unresolved` |
| `cert_not_found` | `/certificates/{no}` trả 404 | `data_conflict` / `e_cert_not_found` |

`X-Mock-Target: <ilis_parcel_id>` giới hạn kịch bản lệch dữ liệu cho một thửa. Kịch bản không sửa bộ
dữ liệu gốc. Kịch bản `e_treasury_ref` thuộc giả lập Kho bạc, không ở đây.

## Test

```bash
make mocks-test     # go vet + go test -race -cover
```
