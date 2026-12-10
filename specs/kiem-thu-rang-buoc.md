# Kiểm thử lược đồ và ràng buộc nghiệp vụ

`schema.sql` đã được nạp và chạy thật trên **PostgreSQL 16.15**, không còn lỗi.
Tài liệu này ghi cách chạy lại, và kết quả mười phép thử ràng buộc nghiệp vụ.

## Kết quả đã đạt

Sau khi nạp `schema.sql`, cơ sở dữ liệu có:

| Đối tượng | Số lượng |
|---|---|
| Bảng (gồm phân vùng) | 92 |
| Kiểu enum | 82 |
| Chỉ mục | 289 |
| Trigger | 86 |
| Hàm | 168 |
| Ràng buộc CHECK | 199 |
| Khoá ngoài | 197 |

Dữ liệu nạp sẵn: 90 mã quyền, 190 dòng gán quyền cho 4 vai trò, 25 cặp trong ma trận
tương thích hình thức giao dịch, 12 trường trong danh mục dữ liệu cá nhân, 9 mẫu lý do
từ chối, 32 khoá cấu hình hệ thống.

## Một lỗi đã phát hiện khi chạy thật

Trigger `trg_heir_share_total` ban đầu khai `AFTER INSERT OR UPDATE ... REFERENCING NEW
TABLE`. PostgreSQL **không cho khai bảng chuyển tiếp trên trigger có nhiều hơn một sự
kiện**, nên lệnh này bị từ chối. Trình phân tích cú pháp không bắt được lỗi này vì về
mặt ngữ pháp nó hợp lệ.

Đã sửa thành ba trigger riêng, và nhân đó bổ sung nhánh `DELETE` vốn bị thiếu: xoá bớt
một người nhận thừa kế cũng làm tổng phần nhận khác 100%, nhưng trigger cũ không chạy
trong trường hợp đó.

**Bài học khi lập trình:** phân tích cú pháp không thay được việc nạp thật. Mọi thay đổi
`schema.sql` phải nạp lên một cơ sở dữ liệu trống trước khi gộp mã.

## Cách chạy lại

Môi trường có PostgreSQL và PostGIS:

```bash
createdb sandat
psql -d sandat -v ON_ERROR_STOP=1 -f specs/schema.sql
psql -d sandat -f specs/kiem-thu-rang-buoc.sql
```

Môi trường **không có PostGIS** (chỉ kiểm được phần không phải không gian):

```bash
createdb sandat
psql -d sandat -f specs/postgis-shim-kiem-thu.sql
sed -e 's/^CREATE EXTENSION IF NOT EXISTS postgis;/-- postgis: dung lop gia/' \
    -e 's/geometry(\(Point\|MultiPolygon\|Polygon\|LineString\)[[:space:]]*,[[:space:]]*[0-9]*)/geometry/g' \
    -e 's/USING GIST (/USING btree (/g' \
    specs/schema.sql > /tmp/schema_test.sql
psql -d sandat -v ON_ERROR_STOP=1 -f /tmp/schema_test.sql
psql -d sandat -f specs/kiem-thu-rang-buoc.sql
```

Lưu ý: lớp giả định nghĩa `geometry` là `text`, nên **không kiểm được gì về không gian**.
Phần hình học, diện tích, chồng lấn phải kiểm trên môi trường có PostGIS thật.

## Mười phép thử và kết quả

| Phép thử | Kỳ vọng | Kết quả |
|---|---|---|
| Nộp yêu cầu xoá dữ liệu, truyền `deadline_hours = 120` và `due_at` xa 500 giờ | Trigger ép về 72 giờ | Đạt: `deadline_hours = 72`, `due_at − received_at = 3 ngày` |
| `UPDATE` nới `due_at` thêm 48 giờ | Bị chặn | Đạt: trigger báo lỗi, dẫn khoản 5 Điều 16 và khoản 6 Điều 9 NĐ 13/2023 |
| `UPDATE deadline_hours = 168` | Bị chặn | Đạt: cùng trigger |
| `UPDATE deadline_counts_calendar_hours = false` | Bị chặn | Đạt: cùng trigger |
| `UPDATE status = 'processing'` | Thành công | Đạt: đổi được trạng thái, thời hạn giữ nguyên 72 giờ |
| Tạo tài khoản cán bộ `identity_source = 'platform_db'` không có mật khẩu | Bị chặn | Đạt: `chk_officer_credential` |
| Tạo tài khoản cán bộ thiếu một tham số Argon2id | Bị chặn | Đạt: `chk_officer_password_params` đòi đủ 5 tham số |
| Tạo tài khoản cán bộ đủ tham số | Thành công, `must_change_password = true` | Đạt |
| Ghi nhật ký gọi kết nối với `masking_applied = false` | Bị chặn | Đạt: `chk_icl_masked` |
| Ghi nhật ký có `payload_ref` mà `payload_capture = 'none'` | Bị chặn | Đạt: `chk_icl_payload` |

Hai điều đáng lưu ý từ kết quả:

- **Thời hạn 72 giờ không nới được bằng bất cứ đường nào qua cơ sở dữ liệu**, kể cả
  `UPDATE` trực tiếp. Đây là thời hạn luật định, không phải tham số nghiệp vụ.
- **Không ghi được một dòng nhật ký gọi kết nối tự nhận là chưa che dữ liệu cá nhân.**
  Việc che phải làm trước khi ghi, không phải khi hiển thị.

## Còn phải kiểm trên môi trường có PostGIS

- Ràng buộc `chk_parcel_geom_valid` dùng `ST_IsValid`
- Chỉ mục GIST trên các cột hình học
- Quy tắc chồng lấn diện tích giữa hai hồ sơ mở trên cùng thửa (BR-084)
- Phép tính diện tích theo hệ quy chiếu `[CẦN CHỐT]` ở chương 02

## Còn phải kiểm bằng kịch bản đồng thời

Trigger `trg_case_type_compatibility` khoá `land_parcel` bằng `FOR UPDATE` để tuần tự hoá.
Cần một kịch bản hai phiên nộp hồ sơ cùng lúc trên một thửa để xác nhận không lọt cặp
hình thức không tương thích. Chưa kiểm.
