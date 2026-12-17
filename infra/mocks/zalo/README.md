# Giả lập Zalo Notification Service (ZNS)

Dịch vụ HTTP nhỏ viết bằng Go (chỉ thư viện chuẩn) cho máy phát triển và kiểm thử tự động của
`notification-service` (task T2.4). Không gọi Zalo thật (docs/13 mục 13.4 luật 6).

**Hợp đồng ZNS thật của Sở chưa có** (`CẦN CHỐT: T2.4-ZALO-API`). Đường dẫn và hình dạng dưới đây
là đề xuất phía sàn theo dạng chung của ZNS: gửi theo số điện thoại, mẫu đăng ký trước
(`template_id`), tham số mẫu, mã theo dõi của bên gửi; phản hồi HTTP 200 với `error = 0` khi thành
công, `error` khác 0 khi bị từ chối.

| Phương thức, đường dẫn | Dùng cho |
|---|---|
| `GET /healthz` | healthcheck |
| `POST /message/template` | gửi tin. Header `access_token`. Thân `{phone, template_id, template_data, tracking_id}`. Cùng `tracking_id` gửi lại thì trả lại tin cũ, không ghi thêm |
| `GET /mock/messages` | chỉ cho kiểm thử: các tin đã nhận và số lần gọi gửi |
| `DELETE /mock/messages` | chỉ cho kiểm thử: xoá |
| `PUT /mock/scenario` | chỉ cho kiểm thử: `{"scenario": "...", "fail_count": n}` |

Kịch bản: `normal`; `unavailable` (HTTP 503, lỗi tạm thời); `flaky` (`fail_count` lần đầu 503);
`rejected` (HTTP 200, `error = -118`, lỗi không thử lại). Mọi phản hồi có `X-Mock-Simulated: true`.

Biến môi trường: `ZALO_MOCK_ADDR` (mặc định `:8080`), `ZALO_MOCK_ACCESS_TOKEN` (rỗng thì không
kiểm), `ZALO_MOCK_SCENARIO`, `ZALO_MOCK_FAIL_COUNT`. Nhật ký của giả lập che số điện thoại.

```
go test ./... && docker build -t registry.fourier.group/geo/zalo-mock:dev1 .
```
