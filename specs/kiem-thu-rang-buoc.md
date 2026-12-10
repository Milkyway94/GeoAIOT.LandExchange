# Kiểm thử lược đồ và ràng buộc nghiệp vụ

Từ task T0.3, nguồn chuẩn của lược đồ là các migration trong `db/`, mỗi service một schema
PostgreSQL (`db/README.md`). `specs/schema.sql` là bản gộp sinh từ `db/` bằng `db/gop-schema.sh`.
Tài liệu này ghi cách chạy lại, số đối tượng đo được, và kết quả mười tám phép thử ràng buộc nghiệp vụ.

## Kết quả đã đạt

Nạp `db/nap-thu.sh` vào một cơ sở dữ liệu trống (tạo từ `template0`) trên ảnh
`postgis/postgis:16-3.4`, 0 lỗi. Nạp `specs/schema.sql` vào một cơ sở dữ liệu trống khác cho đúng
cùng định nghĩa (so từng ràng buộc, chỉ mục, trigger, cột, hàm, enum: 0 dòng khác).

Số đối tượng ngoài extension, cộng mọi schema, so với lược đồ gốc một schema `public` trước T0.3:

| Đối tượng | Trước T0.3 | Sau T0.3 | Ghi chú |
|---|---|---|---|
| Kiểu enum | 86 | 86 | Tên, giá trị, thứ tự giá trị giữ nguyên |
| Giá trị enum | 382 | 382 | |
| Bảng (relkind `r`, `p`, gồm phân vùng) | 94 | 94 | Cộng `spatial_ref_sys` của PostGIS là 95 |
| Chỉ mục | 303 | 303 | Gồm chỉ mục của khoá chính và UNIQUE |
| Trigger | 89 | 89 | |
| Hàm | 9 | 9 | Thân hàm giữ nguyên; năm hàm đọc bảng có thêm `SET search_path` |
| Ràng buộc CHECK | 208 | 208 | |
| Khoá chính và UNIQUE | 131 | 131 | |
| Khoá ngoại | 199 | 102 | 97 khoá ngoại xuyên service đổi thành cột tham chiếu: 89 khai trong lược đồ, 8 là bản sao tự sinh trên phân vùng của `listing_view` và `notification` |

Dữ liệu nạp sẵn giữ nguyên: 90 mã quyền, 190 dòng gán quyền cho 4 vai trò, 25 cặp trong ma trận
tương thích hình thức giao dịch, 12 trường trong danh mục dữ liệu cá nhân, 9 mẫu lý do từ chối,
10 loại giấy tờ, 8 đầu nối, 35 khoá cấu hình hệ thống, 7 loại đất, 1 đơn vị hành chính cấp thành
phố, 1 ngưỡng chất lượng dữ liệu.

Phân bổ theo schema:

| Schema | Bảng | Enum | Giá trị enum |
|---|---|---|---|
| `common` | 0 | 10 | 58 |
| `identity` | 22 | 17 | 72 |
| `land_parcel` | 15 | 13 | 54 |
| `pricing` | 3 | 1 | 4 |
| `shared` | 3 | 3 | 14 |
| `transaction` | 28 | 20 | 92 |
| `document` | 6 | 5 | 17 |
| `blockchain` | 7 | 8 | 36 |
| `notification` | 6 | 4 | 15 |
| `reporting` | 4 | 5 | 20 |
| Cộng | 94 | 86 | 382 |

## Hai lỗi đã phát hiện khi chạy thật

**Trigger nhiều sự kiện không có bảng chuyển tiếp.** Trigger `trg_heir_share_total` ban đầu khai
`AFTER INSERT OR UPDATE ... REFERENCING NEW TABLE`. PostgreSQL **không cho khai bảng chuyển tiếp
trên trigger có nhiều hơn một sự kiện**, nên lệnh này bị từ chối. Trình phân tích cú pháp không bắt
được lỗi này vì về mặt ngữ pháp nó hợp lệ. Đã sửa thành ba trigger riêng, và nhân đó bổ sung nhánh
`DELETE` vốn bị thiếu: xoá bớt một người nhận thừa kế cũng làm tổng phần nhận khác 100%.

**Hàm trigger đọc bảng của schema khác (T0.3).** Khi tách schema, hàm PL/pgSQL tìm bảng theo
`search_path` của phiên đang gọi. Phiên của `transaction-service` chỉ có schema `transaction`, nên
`check_heir_share_total` sẽ không thấy `shared.land_parcel`. Năm hàm đọc bảng nay tự đặt
`SET search_path` trong định nghĩa hàm. Đã kiểm bằng phiên chỉ có một schema trong `search_path`:
cả ba trigger nghiệp vụ của nhóm hồ sơ và trigger chuỗi băm vẫn chạy đúng.

**Bài học khi lập trình:** phân tích cú pháp không thay được việc nạp thật. Mọi thay đổi lược đồ
phải nạp lên một cơ sở dữ liệu trống trước khi gộp mã.

## Cách chạy lại

Môi trường có PostgreSQL 16 và PostGIS. Máy không có `psql` thì chạy qua Docker, không mở cổng:

```bash
docker run -d --name t03-pg -e POSTGRES_PASSWORD=dev -e POSTGRES_DB=sandat postgis/postgis:16-3.4
docker exec t03-pg psql -U postgres -d sandat -c "CREATE DATABASE trong TEMPLATE template0"
PSQL="docker exec -i t03-pg psql -U postgres -d trong" db/nap-thu.sh
docker exec -i t03-pg sh -c 'psql -X -U postgres -d trong 2>&1' < specs/kiem-thu-rang-buoc.sql
```

Có `psql` trên máy thì `createdb sandat && PGDATABASE=sandat db/nap-thu.sh`, rồi
`psql -d sandat -f specs/kiem-thu-rang-buoc.sql`. Nạp `specs/schema.sql` một lần
(`psql -d sandat -v ON_ERROR_STOP=1 -f specs/schema.sql`) cho cùng kết quả.

Môi trường **không có PostGIS** (chỉ kiểm được phần không phải không gian):

```bash
createdb sandat
psql -d sandat -f specs/postgis-shim-kiem-thu.sql
sed -e 's/^CREATE EXTENSION IF NOT EXISTS postgis WITH SCHEMA public;/-- postgis: dung lop gia/' \
    -e 's/geometry(\(Point\|MultiPolygon\|Polygon\|LineString\)[[:space:]]*,[[:space:]]*[0-9]*)/geometry/g' \
    -e 's/USING GIST (/USING btree (/g' \
    specs/schema.sql > /tmp/schema_test.sql
psql -d sandat -v ON_ERROR_STOP=1 -f /tmp/schema_test.sql
psql -d sandat -f specs/kiem-thu-rang-buoc.sql
```

Lưu ý: lớp giả định nghĩa `geometry` là `text`, nên **không kiểm được gì về không gian**.
Phần hình học, diện tích, chồng lấn phải kiểm trên môi trường có PostGIS thật.

## Mười tám phép thử và kết quả

T1–T8 là bộ phép thử trước T0.3, chỉ đổi tên bảng sang có tiền tố schema. T9–T11 là ba phép thử tài
khoản cán bộ trước đây chỉ ghi trong tài liệu này mà chưa có trong tệp SQL, nay đã thêm. T12–T18 là
phép thử ma trận tương thích ở tầng cơ sở dữ liệu theo `ADR-001` hệ quả 2. Dữ liệu dùng trong
T12–T18 là dữ liệu giả lập (thửa `GIA-LAP-01`, `GIA-LAP-02`).

| Phép thử | Kỳ vọng | Kết quả |
|---|---|---|
| T1. Nộp yêu cầu xoá dữ liệu, truyền `deadline_hours = 120` và `due_at` xa 500 giờ | Trigger ép về 72 giờ | Đạt: `deadline_hours = 72`, `due_at − received_at = 3 ngày` |
| T2. `UPDATE` nới `due_at` thêm 48 giờ | Bị chặn | Đạt: trigger báo lỗi, dẫn khoản 5 Điều 16 và khoản 6 Điều 9 NĐ 13/2023 |
| T3. `UPDATE deadline_hours = 168` | Bị chặn | Đạt: cùng trigger |
| T4. `UPDATE deadline_counts_calendar_hours = false` | Bị chặn | Đạt: cùng trigger |
| T5. `UPDATE status = 'processing'` | Thành công | Đạt: đổi được trạng thái, thời hạn giữ nguyên 72 giờ |
| T6. Ghi nhật ký gọi kết nối với `masking_applied = false` | Bị chặn | Đạt: `chk_icl_masked` |
| T7. Ghi nhật ký gọi kết nối đã che | Thành công | Đạt |
| T8. Ghi nhật ký có `payload_ref` mà `payload_capture = 'none'` | Bị chặn | Đạt: `chk_icl_payload` |
| T9. Tạo tài khoản cán bộ `identity_source = 'platform_db'` không có mật khẩu | Bị chặn | Đạt: `chk_officer_credential` |
| T10. Tạo tài khoản cán bộ thiếu một tham số Argon2id | Bị chặn | Đạt: `chk_officer_password_params` đòi đủ 5 tham số |
| T11. Tạo tài khoản cán bộ đủ tham số | Thành công, `must_change_password = true` | Đạt |
| T12. Thửa 1: mở hồ sơ chuyển nhượng | Thành công | Đạt |
| T13. Thửa 1: mở thêm hồ sơ thế chấp khi chuyển nhượng đang mở | Bị chặn | Đạt: `check_case_type_compatibility` báo "Phải giải chấp trước khi chuyển nhượng" |
| T14. Thửa 1: hồ sơ tặng cho ở `draft`, rồi chuyển sang `received` | Nháp không chặn thửa; chuyển trạng thái bị chặn | Đạt: chèn nháp thành công, `UPDATE` bị chặn |
| T15. Thửa 2: thế chấp một phần 80 m² và cho thuê một phần 100 m² | Thành công (cặp tương thích, không chồng lấn) | Đạt |
| T16. Thửa 2: thêm cho thuê một phần 50 m², tổng 230 m² vượt 200 m² | Bị chặn (BR-084) | Đạt |
| T17. Thửa 2: cho thuê toàn thửa khi thế chấp một phần đang mở | Bị chặn | Đạt: cặp này buộc cả hai là hồ sơ một phần |
| T18. Trigger và chỉ mục gắn ở đâu | Trên `shared.transaction_case` | Đạt: `trg_case_type_compatibility` và `shared.uq_case_exclusive_open` |

Ba điều đáng lưu ý từ kết quả:

- **Thời hạn 72 giờ không nới được bằng bất cứ đường nào qua cơ sở dữ liệu**, kể cả
  `UPDATE` trực tiếp. Đây là thời hạn luật định, không phải tham số nghiệp vụ.
- **Không ghi được một dòng nhật ký gọi kết nối tự nhận là chưa che dữ liệu cá nhân.**
  Việc che phải làm trước khi ghi, không phải khi hiển thị.
- **Ma trận tương thích chặn ở cơ sở dữ liệu, không ở mã nguồn.** T12–T17 là câu SQL thuần ghi
  thẳng vào `shared.transaction_case`, không qua tầng ứng dụng nào, vẫn bị chặn. Đây là phép thử mà
  `ADR-001` hệ quả 2 đòi để đổi lấy việc `transaction-service` và `land-parcel-service` dùng chung
  vùng `shared`.

## Còn phải kiểm trên môi trường có PostGIS

Lược đồ đã nạp trên PostGIS thật (ràng buộc `chk_parcel_geom_valid` và chỉ mục GIST tạo được), nhưng
chưa có phép thử nào ghi hình học:

- Ràng buộc `chk_parcel_geom_valid` dùng `ST_IsValid` với hình học không hợp lệ
- Quy tắc chồng lấn diện tích giữa hai hồ sơ mở trên cùng thửa theo hình học (BR-084); T16 chỉ kiểm
  tổng diện tích khai báo
- Phép tính diện tích theo hệ quy chiếu `[CẦN CHỐT]` ở chương 02

## Còn phải kiểm bằng kịch bản đồng thời

Trigger `trg_case_type_compatibility` khoá `shared.land_parcel` bằng `FOR UPDATE` để tuần tự hoá.
Cần một kịch bản hai phiên nộp hồ sơ cùng lúc trên một thửa để xác nhận không lọt cặp
hình thức không tương thích. Chưa kiểm.
