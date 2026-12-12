# infra/geo-tile — pg_tileserv và hàm MVT (task T1.9, T1.9b, T1.9c)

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
| `geo_tile.listings` | `/api/v1/tiles/listings/{z}/{x}/{y}.mvt` | `transaction.public_listing` + điểm từ hàm `land_parcel.public_parcel_geometry_in_bbox` | `land_type_code` (cách dấu phẩy), `price_min`, `price_max` |
| `geo_tile.admin_units` | `/api/v1/tiles/admin-units/{z}/{x}/{y}.mvt` | view `land_parcel.public_admin_unit`, chỉ `ward`, `commune` | `valid_on=YYYY-MM-DD`, mặc định hôm nay (Asia/Ho_Chi_Minh) |
| `geo_tile.parcels` | `/api/v1/tiles/parcels/{z}/{x}/{y}.mvt` | `shared.public_land_parcel` + hàm `land_parcel.public_parcel_geometry_in_bbox`, từ z ≥ 15 | — |

Lớp quy hoạch: `db/` chưa có bảng quy hoạch, chưa có hàm (`CẦN CHỐT: T1.9-PLANNING-LAYER`).
Lớp vùng giá: chưa làm ở T1.9 (`CẦN CHỐT: T1.9-PRICE-ZONE-LAYER`). Hai tuyến đó ở gateway trỏ tới
service sở hữu theo bảng 1.9.

## Bảo vệ

- pg_tileserv đăng nhập bằng `geo_tile_reader`: chỉ `USAGE` trên `geo_tile` và `EXECUTE` ba hàm.
  Từ T1.9b **không** là thành viên `gddd_public_read`: hai view hình học công khai có cột geometry,
  pg_tileserv sẽ tự lộ chúng thành lớp bảng, đi vòng hàm MVT (bỏ qua mức thu phóng nhỏ nhất, lộ
  mọi phiên bản ranh giới một lúc). Không đọc được bảng, view nào: mọi `/<schema>.<bảng>/...` trả 404.
- Hàm chạy bằng quyền `geo_tile_owner`, cố định `search_path` và sáu biến phiên `app.*` ở giá trị
  đường công khai: người gọi đặt biến phiên khác cũng không đổi kết quả.
- `geo_tile_owner` chỉ đọc đường công khai qua `gddd_public_read`: bốn view `shared.public_land_parcel`,
  `transaction.public_listing`, `land_parcel.public_parcel_geometry`, `land_parcel.public_admin_unit`
  (`db/land_parcel/migrations/V004__public_geo.sql`) và hàm `land_parcel.public_parcel_geometry_in_bbox`
  (`V006__public_geo_bbox.sql`). Không có quyền nào trên bảng gốc; `010-vai-tro.sql` thu hồi hai quyền
  đọc cột của bản T1.9 trên CSDL đã nạp trước.

## Chỉ mục không gian (T1.9c)

View `land_parcel.public_parcel_geometry` giữ `security_barrier`; toán tử `&&` của PostGIS không
leakproof nên `JOIN view ON g.geom && <khung>` không đẩy được điều kiện xuống, mỗi tile quét cả bảng
(đo ở T1.9b). Từ T1.9c, `geo_tile.parcels` và `geo_tile.listings` lấy hình học bằng
`CROSS JOIN LATERAL land_parcel.public_parcel_geometry_in_bbox(b.env_4326) g` (hàm của `db/`, T1.C8):
`&&` nằm trong thân hàm đó, dùng `idx_parcel_geom`; dòng ra đúng bằng dòng view cho thấy. Hàm đó
`SECURITY DEFINER` nên không được nội tuyến: `EXPLAIN` thân hàm MVT chỉ thấy `Function Scan`, kế hoạch
bên trong xem bằng `auto_explain` với `log_nested_statements` (mục Thử).
`geo_tile.admin_units` giữ `JOIN land_parcel.public_admin_unit a ON a.boundary && ...`: view đó đã bỏ
`security_barrier` ở T1.C8, `&&` đẩy thẳng xuống và dùng `idx_admin_unit_boundary`.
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
curl -s -o /dev/null -w '%{http_code} %{size_download}\n' \
  localhost:15485/api/v1/tiles/parcels/16/52022/30932.mvt
curl -s -o /dev/null -w '%{http_code}\n' localhost:15478/land_parcel.parcel_geometry/16/52022/30932.pbf  # 404
curl -s -o /dev/null -w '%{http_code}\n' localhost:15478/land_parcel.public_parcel_geometry/16/52022/30932.pbf  # 404
make geo-tile-reload   # sau khi sửa sql/
```
