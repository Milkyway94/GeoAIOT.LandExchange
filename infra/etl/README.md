# Đường ETL của reporting-service (task T4.1)

Debezium → Kafka → MinIO (Data Lake) → dbt → ClickHouse, theo docs/02 (kiến trúc dữ liệu báo cáo), docs/03 mục 14
(kho báo cáo) và docs/05 mục 5.15 (CDC). reporting-service chỉ đọc ClickHouse; không đọc CSDL của service khác.

| Chặng | Thành phần | Tệp |
|---|---|---|
| PostgreSQL → Kafka | Debezium PostgreSQL connector, `pgoutput`, publication `gddd_cdc_publication` (db/common/migrations/V003__cdc.sql), topic `gddd.<schema>.<bảng>` | `debezium/gddd-postgres.json`, `debezium/dang-ky.sh`, `debezium/mo-dang-nhap-cdc.sh` |
| Kafka → MinIO | `CdcLakeWriter` của reporting-service: tệp NDJSON `cdc/<topic>/yyyy/MM/dd/p<phân vùng>-o<offset đầu>-<offset cuối>.ndjson` trong bucket `data-lake`, commit offset sau khi ghi | `services/reporting/src/Reporting.Infrastructure/Lake/CdcLakeWriter.cs` |
| MinIO → ClickHouse | dbt-core 1.10 + dbt-clickhouse 1.10, bảng hàm `s3()`; khử trùng theo (bảng, khoá chính, lsn) | `dbt/` |

## Dữ liệu cá nhân

Cột định danh, địa chỉ, ghi chú tự do, IP, số tài khoản Kho bạc đầy đủ bị loại ngay ở Debezium (`column.exclude.list`),
không vào Kafka, Data Lake hay ClickHouse. Bảng báo cáo không có khoá người (docs/03 mục 14.3); test
`dbt/tests/assert_marts_no_personal_columns.sql` và `assert_published_price_no_personal_columns.sql` chặn cột lạ.

## Bảng báo cáo

Cột và kiểu của từng bảng ghi ở `dbt/mart-columns.txt`: hợp đồng giữa dbt và reporting-service. `kiem-thu/kiem-thu.sh` so
bảng dbt sinh ra với tệp này; kiểm thử tích hợp của reporting-service dựng bảng ClickHouse từ chính tệp này.
`agg_digitization_by_unit`, `etl_run` và `fact_sync_error` (đọc cho màn chất lượng dữ liệu, QT-DQ7) là bổ sung theo
đề xuất của task; `fact_officer_workload`, `agg_dashboard_daily` chưa dựng vì chưa endpoint nào dùng. `fact_sync_error` chỉ
chứa các cột đã công bố CDC của `land_parcel.sync_error_queue` cộng `parcel_code` tra từ `shared.land_parcel`; không có
`platform_value`, `external_value`, ghi chú xử lý hay định danh yêu cầu (các cột đó bị loại ở Debezium).

`etl_run` ghi mốc mỗi lần `dbt build` đạt; reporting-service trả `meta.aggregated_at` từ đây và trả 502 `INTEGRATION_UNAVAILABLE` khi
chưa có lần nào. Lần chạy lỗi không ghi mốc.

## Chạy trên máy phát triển

```bash
docker compose -p landexchange-dev -f infra/compose/docker-compose.yml -f infra/etl/docker-compose.etl.yml \
  --profile v2 --profile etl up -d
```

Chạy tay một lần trong container `dbt` (khoá Data Lake chỉ export trong entrypoint):

```bash
docker compose ... exec dbt sh -c 'export LAKE_ACCESS_KEY="$MINIO_ROOT_USER" LAKE_SECRET_KEY="$MINIO_ROOT_PASSWORD"; dbt build'
```

Kiểm thử đường ETL trên DỮ LIỆU GIẢ LẬP (MinIO, ClickHouse tạm tên `t41-etl-*`, tự dọn):

```bash
bash infra/etl/kiem-thu/kiem-thu.sh
```

Kịch bản sinh dòng CDC giả lập (`kiem-thu/tao-du-lieu-gia-lap.py`: tạo, sửa hai lần có gửi trùng, xoá, kết quả sơ bộ),
chạy `dbt build` (model và test), kiểm số liệu (`kiem-thu/kiem-tra-ket-qua.sql`), so cột với `mart-columns.txt`, chạy lại
lần hai để kiểm idempotent.

## CẦN CHỐT

- `T4.1-ETL-SCHEDULE`: chu kỳ chạy dbt (mặc định 900 giây trong ảnh, 300 giây ở lớp phủ máy phát triển).
- Định dạng sự kiện CDC JSON hay Avro + Schema Registry (docs/05 mục 5.15): đang dùng JSON có vỏ schema.
- Ngưỡng cảnh báo độ trễ replication slot `gddd_cdc_slot` (docs/10): chưa có giám sát trong task này.
- `T1.C5-CDC-TABLES` / `CC-125`: danh sách bảng theo publication hiện hành. Task T4.15 (theo db/common V007, hợp đồng
  T4.C2) thêm `identity.registry_branch` và `land_parcel.sync_error_queue` vào `table.include.list`. `sync_error_queue`
  chỉ được công bố và cấp SELECT theo danh sách cột, nên `column.exclude.list` loại đúng mười cột ngoài danh sách
  (`error_message`, `platform_value`, `external_value`, `resolution_note`, `ilis_parcel_id`, `admin_unit_candidate_codes`,
  `reconcile_request_id`, `requested_by_citizen_id`, `request_payload_sha256`, `resolution_audit_log_id`); thiếu cột nào
  thì bản chụp ban đầu của Debezium lỗi quyền. Model `stg_sync_error_queue`/`fact_sync_error` cho màn chất lượng dữ liệu
  đã dựng; model dbt cho `identity.registry_branch` (tên chi nhánh trong báo cáo) chưa dựng.
