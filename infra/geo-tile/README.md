# infra/geo-tile — pg_tileserv và hàm MVT (task T1.9)

Sinh Mapbox Vector Tile trực tiếp từ hàm PostgreSQL (`ADR-010`, `docs/02`). Không phải migration
của `db/`: thư mục này là cấu hình hạ tầng, chạy bằng `geo-tile-init` sau `db-init`.

| Tệp | Việc |
|---|---|
| `sql/010-vai-tro.sql` | Vai trò `geo_tile_owner` (NOLOGIN, chủ hàm), `geo_tile_reader` (pg_tileserv), schema `geo_tile`, quyền |
| `sql/020-ham-mvt.sql` | Ba hàm MVT `SECURITY DEFINER` |
| `init.sh` | Nạp hai tệp trên, mở `LOGIN` cho `geo_tile_reader` với mật khẩu `GEO_TILE_PG_PASSWORD` (băm SCRAM phía máy khách) |

## Lớp

| Hàm | Tuyến gateway | Nguồn | Tham số thêm |
|---|---|---|---|
| `geo_tile.listings` | `/api/v1/tiles/listings/{z}/{x}/{y}.mvt` | `transaction.public_listing` + điểm của `land_parcel.parcel_geometry` | `land_type_code` (cách dấu phẩy), `price_min`, `price_max` |
| `geo_tile.admin_units` | `/api/v1/tiles/admin-units/{z}/{x}/{y}.mvt` | `land_parcel.admin_unit`, chỉ `ward`, `commune` | `valid_on=YYYY-MM-DD`, mặc định hôm nay (Asia/Ho_Chi_Minh) |
| `geo_tile.parcels` | chưa có (hợp đồng chưa có `/tiles/parcels`) | `shared.public_land_parcel` + `land_parcel.parcel_geometry`, từ z ≥ 15 | — |

Lớp quy hoạch: `db/` chưa có bảng quy hoạch, chưa có hàm (`CẦN CHỐT: T1.9-PLANNING-LAYER`).
Lớp vùng giá: chưa làm ở T1.9 (`CẦN CHỐT: T1.9-PRICE-ZONE-LAYER`). Hai tuyến đó ở gateway trỏ tới
service sở hữu theo bảng 1.9.

## Bảo vệ

- pg_tileserv đăng nhập bằng `geo_tile_reader`: chỉ `USAGE` trên `geo_tile`, `EXECUTE` ba hàm, và
  thành viên `gddd_public_read` (hai view công khai, không có cột hình học nên pg_tileserv không lộ
  thành lớp bảng). Không đọc được bảng nào khác: mọi `/<schema>.<bảng>/...` trả 404.
- Hàm chạy bằng quyền `geo_tile_owner`, cố định `search_path` và sáu biến phiên `app.*` ở giá trị
  đường công khai: người gọi đặt biến phiên khác cũng không đổi kết quả.
- `geo_tile_owner` đọc đúng cột hình học: `parcel_geometry(parcel_id, geom, centroid)`,
  `admin_unit(code, name, level, valid_from, valid_to, boundary)`. Đây là chỗ hở của hợp đồng (chưa
  có view công khai cho hình học), xem báo cáo T1.9.
- pg_tileserv chạy `--no-preview`; chỉ gateway gọi từ ngoài vào. Cổng máy chủ `15478` chỉ để kiểm.

## Dữ liệu giả lập

`infra/compose/gia-lap/du-lieu-gia-lap.sql` (dịch vụ `dev-seed`): ba đơn vị hành chính, ba thửa,
một hồ sơ, một tin rao bán, mã bắt đầu `GL`, tên kèm "(giả lập)". Không phải dữ liệu thật.

## Thử

```bash
curl -s -o /dev/null -w '%{http_code} %{size_download}\n' \
  localhost:15485/api/v1/tiles/admin-units/12/3251/1933.mvt
curl -s -o /dev/null -w '%{http_code} %{size_download}\n' \
  'localhost:15485/api/v1/tiles/admin-units/12/3251/1933.mvt?valid_on=2024-01-01'
curl -s -o /dev/null -w '%{http_code}\n' localhost:15478/land_parcel.parcel_geometry/16/52022/30932.pbf  # 404
make geo-tile-reload   # sau khi sửa sql/
```
