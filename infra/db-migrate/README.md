# infra/db-migrate — ảnh `gddd/db-migrate` (task T4.19)

Bước di chuyển lược đồ chạy riêng trước khi phát hành service (`docs/02` mục 6.3), dùng ở Job PreSync của chart
`infra/helm/charts/db-migrate`. **Đề xuất của tài liệu**, `CẦN CHỐT: T4.8-MIGRATION-TOOL` (tự viết hay Flyway/sqitch;
lý do chọn tự viết ở đầu `gddd-migrate.sh`).

- `gddd-migrate.sh`: nạp `db/thu-tu-nap.txt` theo thứ tự, mỗi tệp một giao dịch kèm dòng theo dõi trong
  `public.gddd_schema_migration` (loại, tên tệp, SHA-256). Chạy lại chỉ nạp tệp mới; tệp đã nạp mà đổi nội dung hoặc
  biến khỏi danh sách thì từ chối cả lần chạy. Hàm MVT `infra/geo-tile/sql` nạp lại khi đổi. Đặt mật khẩu chín tài
  khoản `svc_*` và `geo_tile_reader` từ biến môi trường `SVC_<TÊN>_PG_PASSWORD`, `GEO_TILE_PG_PASSWORD` (Secret;
  không có giá trị trong ảnh). `GDDD_SEED_DEV_DATA=true` (chỉ dev) nạp thêm DỮ LIỆU GIẢ LẬP `infra/compose/gia-lap`.
- Không dùng cho CSDL đã nạp bằng `db/nap-thu.sh` (Compose `db-init`): bảng theo dõi trống mà đã có schema thì dừng.
- Dựng: `make db-migrate-image`. Kiểm: `make db-migrate-test` (container `t419-pg`, mạng `t419-net`, dọn khi xong).
