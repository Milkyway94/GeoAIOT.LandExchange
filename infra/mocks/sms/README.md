# Giả lập SMS brandname

Dịch vụ HTTP nhỏ viết bằng Go (chỉ thư viện chuẩn) cho máy phát triển và kiểm thử tự động của
`notification-service` (task T2.4). Không gửi SMS thật (docs/13 mục 13.4 luật 6).

SMS chỉ là **kênh thông báo**. Không có luồng nào dùng SMS làm yếu tố đăng nhập chính (CLAUDE.md
ràng buộc 4: công dân chỉ đăng nhập bằng VNeID).

**Nhà cung cấp và API thật chưa chốt** (`CẦN CHỐT: T2.4-SMS-PROVIDER`). Hình dạng dưới đây là đề
xuất phía sàn theo dạng chung của dịch vụ SMS brandname.

| Phương thức, đường dẫn | Dùng cho |
|---|---|
| `GET /healthz` | healthcheck |
| `POST /sms/v1/messages` | gửi tin. `Authorization: Bearer`. Thân `{to, brandname, text, client_ref}`, trả `202 {message_id, status}`. Cùng `client_ref` gửi lại thì trả lại tin cũ |
| `GET /mock/messages` | chỉ cho kiểm thử: các tin đã nhận và số lần gọi gửi |
| `DELETE /mock/messages` | chỉ cho kiểm thử: xoá |
| `PUT /mock/scenario` | chỉ cho kiểm thử: `{"scenario": "...", "fail_count": n}` |

Lỗi trả `{"error":{"code","message","simulated":true}}`: 400 số nhận sai, 401 sai token, 422
brandname chưa đăng ký hoặc nội dung quá dài, 503 tạm gián đoạn.

Kịch bản: `normal`; `unavailable` (503); `flaky` (`fail_count` lần đầu 503); `rejected` (422,
thuê bao từ chối nhận). Mọi phản hồi có `X-Mock-Simulated: true`.

Biến môi trường: `SMS_MOCK_ADDR` (mặc định `:8080`), `SMS_MOCK_TOKEN`, `SMS_MOCK_BRANDNAME` (rỗng
thì không kiểm), `SMS_MOCK_SCENARIO`, `SMS_MOCK_FAIL_COUNT`. Nhật ký của giả lập che số điện thoại.

Thư điện tử không có giả lập riêng: dùng mailpit (`axllent/mailpit`), nhận SMTP cổng 1025, API
đọc thư cổng 8025.

```
go test ./... && docker build -t registry.fourier.group/geo/sms-mock:dev1 .
```
