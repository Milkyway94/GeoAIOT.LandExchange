# V1 lần 2 — Nghiệm thu lại Mốc 1 trên nhánh `moc-1`

- Nhánh `moc-1`, HEAD `eb49761` (docs(13): đánh dấu T1.C9 đã hợp nhất). Ngày chạy 12/12/2026. Người chạy: subagent `verifier`.
- Lần 1: `reports/V1.md` ở HEAD `8b4f83e`, kết luận KHÔNG ĐẠT vì L1, L2. Tệp lần 1 giữ nguyên.
- Chạy ngay trong thư mục kho, chỉ đọc và chạy lệnh; tệp duy nhất ghi là tệp này. Sau khi chạy, `git status --short`
  chỉ còn `?? reports/V1.md` (có từ trước) và tệp này.
- Container tạo ra: chỉ các container `docker run --rm` (`bufbuild/buf` × 2, `python:3.12-slim` × 1), tự xoá khi
  thoát; `docker ps -a` không còn container nào của lượt này. Không dựng Compose, không dựng CSDL.

## Kết luận

**ĐẠT.**

| Mục | Kết quả |
|---|---|
| L1 (`Gddd.Outbox.Tests` hỏng) | **Đã sửa** ở T1.2e: build 0 cảnh báo, mọi dự án test đạt, Outbox 33/33 |
| L2 (cán bộ chưa xử lý được hàng đợi lỗi đồng bộ) | **Đã xử lý bằng dời** theo `QD-V1-01` (T1.C9), ghi đúng là quyết định của người điều hành dự án, nội dung tiêu chí không đổi. Tiêu chí này V2 phải kiểm |
| Hợp đồng (4 script, buf lint, buf breaking, OpenAPI, `gen-events-check`, `gen-proto --check`) | Đạt, mọi lệnh thoát 0 |
| Luật cứng | Không vi phạm (diff không chạm mã ứng dụng, giữ nguyên kết quả lần 1 mục 6) |
| Lỗi chặn còn lại | Không có |
| Ghi nhận còn lại | G1, G4–G12 (G2, G3 đã xử lý) |

---

## 1. Phạm vi thay đổi từ lần 1

```
$ git diff --stat 8b4f83e..eb49761
 README.md                                            |  2 +-
 contracts/events/catalog.yaml                        |  2 +-
 docs/11-ke-hoach.md                                  |  2 ++
 docs/13-ke-hoach-thuc-thi.md                         | 20 ++++++++++++++------
 libs/dotnet/Gddd.Outbox/EventCatalog.cs              |  3 ++-
 .../tests/Gddd.Outbox.Tests/EventCatalogTests.cs     |  2 +-
 6 files changed, 21 insertions(+), 10 deletions(-)
$ git diff --name-only 8b4f83e..eb49761 -- services services-go web infra db specs contracts/openapi contracts/proto Makefile | wc -l
0
```

- `contracts/events/catalog.yaml`: chỉ dòng chú thích 2 ("43 sự kiện" → "44 sự kiện"); dữ liệu danh mục không đổi.
- `libs/dotnet`: thêm một dòng `new("ilis.parcel_snapshot_synced", 1, "ilis_parcel", "gddd.domain.ilis", "payload.ilis_parcel_id")`,
  sửa chú thích 43 → 44, sửa kỳ vọng test 43 → 44. Test so từng dòng với `catalog.yaml` nên dòng mới khớp hợp đồng.
- Không đổi `services/`, `services-go/`, `web/`, `infra/`, `db/`, `specs/`, OpenAPI, proto, Makefile. Vì vậy **không chạy lại**
  `make up`, nạp `db/` và 41 phép thử ràng buộc, test tích hợp Go, web (lint, typecheck, test, build) và so màn hình;
  kết quả các phần đó giữ nguyên như `reports/V1.md` mục 1 (nạp lược đồ, 74 ERROR kỳ vọng), mục 2 (trừ `libs/dotnet`),
  mục 3, mục 5, mục 6.
- Kiểm thêm vì `Gddd.Outbox` được hai service .NET tham chiếu (`LandParcel.Application.csproj`,
  `Pricing.Infrastructure.csproj`): build lại và chạy test đơn vị hai service (mục 2).

## 2. L1 — `libs/dotnet`

`export PATH="$HOME/.dotnet:$PATH"`, dotnet 10.0.405.

```
$ cd libs/dotnet && dotnet build -c Release --no-incremental
Build succeeded.
    0 Warning(s)
    0 Error(s)
build_exit=0
$ dotnet test -c Release --no-build
Passed!  - Failed:     0, Passed:     9, Skipped:     0, Total:     9, Duration: 46 ms - Gddd.Time.Tests.dll (net10.0)
Passed!  - Failed:     0, Passed:    34, Skipped:     0, Total:    34, Duration: 178 ms - Gddd.Errors.Tests.dll (net10.0)
Passed!  - Failed:     0, Passed:     3, Skipped:     0, Total:     3, Duration: 147 ms - Gddd.Contracts.Grpc.Tests.dll (net10.0)
Passed!  - Failed:     0, Passed:    19, Skipped:     0, Total:    19, Duration: 412 ms - Gddd.Observability.Tests.dll (net10.0)
Passed!  - Failed:     0, Passed:    30, Skipped:     0, Total:    30, Duration: 8 s - Gddd.DataScope.Tests.dll (net10.0)
Passed!  - Failed:     0, Passed:    33, Skipped:     0, Total:    33, Duration: 16 s - Gddd.Outbox.Tests.dll (net10.0)
test_exit=0
```

Hai service tham chiếu `Gddd.Outbox`:
```
$ (services/land-parcel) dotnet build -c Release --no-incremental   -> 0 Warning(s) 0 Error(s)  build=0
$ (services/pricing)     dotnet build -c Release --no-incremental   -> 0 Warning(s) 0 Error(s)  build=0
Passed!  - Failed:     0, Passed:    57, Skipped:     0, Total:    57, ... - LandParcel.UnitTests.dll (net10.0)
Passed!  - Failed:     0, Passed:    53, Skipped:     0, Total:    53, ... - Pricing.Unit.Tests.dll (net10.0)
```
Không có service nào dùng `EventCatalog` trực tiếp (`grep -rln EventCatalog services services-go --include=*.cs` ra 0 tệp).

**L1: đã sửa.**

## 3. L2 — dời tiêu chí theo `QD-V1-01`

| Chỗ cần có | Có | Dòng |
|---|---|---|
| docs/13 mục 13.2 (bảng "Quyết định của người điều hành dự án trong Mốc 1") | Có | `docs/13-ke-hoach-thuc-thi.md:46,52` |
| docs/13 mục 13.7 (Đợt 1c) | Có: "Riêng tiêu chí ... dời sang V2 theo `QD-V1-01` (mục 13.2), làm ở T2.10, T2.11" | `:159` |
| docs/13 mục 13.8 T2.10 (`go-service`, bốn tuyến `/admin/sync-*` đúng OpenAPI, `parcel.sync.resolve`, phạm vi phường xã ở tầng truy vấn, kiểm toán qua outbox) | Có | `:183` |
| docs/13 mục 13.8 T2.11 (`web-frontend`, màn hàng đợi theo M-05, A-06, A-11) | Có | `:184` |
| docs/13 mục 13.8 Đợt 2c (V2 kiểm: xem và xử lý lỗi thuộc phường xã mình, không thấy phường xã khác, quyết định vào nhật ký kiểm toán) | Có | `:186` |
| docs/11 mục 11.4 Giai đoạn 1 | Có, ghi chú sau đoạn "Giao được gì dùng được thật" | `docs/11-ke-hoach.md:566` |

- Ghi rõ loại quyết định: cột "Loại" của `QD-V1-01` ghi "Quyết định của người điều hành dự án (người dùng chốt 12/12/2026),
  không phải quyết định của chủ đầu tư"; tiêu đề bảng ghi "không phải bản chốt của chủ đầu tư"; ghi chú ở docs/11 ghi
  "Đây là quyết định của người điều hành dự án, không phải của chủ đầu tư". Đúng ràng buộc 12.
- Nội dung tiêu chí không đổi: diff docs/11 chỉ **thêm** hai dòng (ghi chú), câu "Cán bộ xem được dữ liệu thửa đất đồng bộ
  từ iLIS và xử lý được hàng đợi lỗi đồng bộ." giữ nguyên.
- Mã quyền dẫn đúng: `parcel.sync.resolve` có ở `docs/06-phan-quyen.md:121` (mục 2.2) và nạp ở
  `db/identity/migrations/V001__init.sql:758`.
- Hiện trạng mã không đổi: `contracts/openapi/integration-gateway.openapi.yaml` có 4 đường dẫn `/admin/sync*`;
  `integration-gateway` vẫn chỉ 3 tuyến HTTP (`GET /healthz`, `GET /readyz`, `POST /api/v1/webhooks/ilis`,
  `internal/webhook/handler.go:51-55`). Lệnh grep của lần 1 nay ra 4 dòng, dòng thứ tư là phương thức
  `lockconsumer.Handle` (tiêu thụ Kafka, không phải tuyến HTTP); lần 1 ghi "đúng 3 dòng" là đếm theo tuyến HTTP.

**L2: đã xử lý đúng bằng dời.** Tiêu chí chuyển thành việc bắt buộc của V2.

## 4. Hợp đồng

```
$ python3 -I kiem-tra-ten.py
TONG SO DINH DANH CON LECH: 0                                              exit=0
$ python3 -I kiem-tra-doi-chieu.py
  Tong: 216 duong dan o openapi.yaml | chuong 07 nhac 203
TONG SO CHO CON LECH: 0                                                    exit=0
$ python3 -I contracts/events/kiem-tra-su-kien.py
Sự kiện ở docs/04-api.md mục 4.2: 44
Schema sự kiện trong schemas/: 44
Sự kiện trong catalog.yaml: 44
Tệp JSON đã đọc: 46
jsonschema: có jsonschema, đã kiểm metaschema 46 tệp và nạp thử 44 sự kiện (1 ca dương, 4 ca âm mỗi sự kiện), ...
SẠCH                                                                       exit=0
$ python3 -I contracts/proto/kiem-tra-enum.py
Enum Postgres trong db/: 85
Tep .proto: 11 | enum proto da doi chieu: 27
DAT: moi enum proto khop 1-1 voi enum Postgres; khong co district; khong co co bo qua ghi moc.   exit=0
$ docker run --rm -v "$PWD/contracts/proto:/workspace" -w /workspace bufbuild/buf lint            lint=0
$ docker run --rm -v "$PWD:/w" -w /w/contracts/proto bufbuild/buf breaking --against '/w/.git#ref=main,subdir=contracts/proto'
                                                                                                  breaking=0
$ docker run --rm -v "$PWD:/w" -w /w python:3.12-slim sh -c "pip install -q openapi-spec-validator pyyaml && python -I contracts/openapi/kiem-tra-openapi.py"
  integration-gateway     14 duong dan,  17 thao tac
  TONG                   216 duong dan, 236 thao tac
[SACH] contracts/openapi hop le, ban gop khop, dinh tuyen khop bang 1.9                           openapi=0
$ make gen-events-check
Cấu hình sự kiện khớp hợp đồng.                                                                   gen_events=0
$ cd libs/go && GOTOOLCHAIN=local ./scripts/gen-proto.sh --check
gen/proto khớp contracts/proto.                                                                   gen_proto=0
```

Không nạp lại `db/` vì `db/`, `specs/` không đổi (mục 1); kết quả lần 1: 26 tệp migration, 74/74 ERROR kỳ vọng, bản gộp khớp.

## 5. Đánh giá lại G1–G12

| Mã | Trạng thái | Bằng chứng |
|---|---|---|
| G1 | **Còn** | `grep -n catalog_version contracts/events/catalog.yaml` → `14:catalog_version: 1` sau khi đã có 44 sự kiện. Bảng 13.14 dòng T1.C9 ghi "G1 xem báo cáo T1.C9" nhưng trong kho không có tệp báo cáo T1.C9 (`ls reports/` chỉ có `V0*.md`, `V1.md`, `screens/`), commit `c179fa3` không giải thích. Điều phối viên cần ghi quyết định về G1 vào kho (giữ 1 có lý do, hay tăng) |
| G2 | **Đã xử lý** | `README.md:31` ghi 216 đường dẫn, khớp `kiem-tra-openapi.py` (216) |
| G3 | **Đã xử lý** | `docs/13` mục 13.14: 1b'' T1.6b–T1.9b, T1.C7 "Đã hợp nhất"; đã thêm T1.C8, T1.9c, T1.10b, V1 lần 1, T1.2e, T1.C9. Chưa có dòng V1 lần 2 (điều phối viên thêm sau lượt này) |
| G4 | Còn | `grep -rn healthz services/pricing/src` ra 0 dòng |
| G5 | Còn | `appsettings.json:40,45` vẫn `realms/officer`, `realms/citizen` |
| G6 | Còn | `reports/screens/T1.10/` không đổi |
| G7 | Còn | `web/` không đổi |
| G8 | Còn | `web/` không đổi |
| G9 | Còn | `infra/`, `docs/12` không đổi; chưa có mục CC cho nguồn lớp quy hoạch, lớp giá theo vùng |
| G10 | Còn | `infra/` không đổi |
| G11 | Còn | `grep -rn system_admin services/land-parcel/tests` ra 0 dòng |
| G12 | Còn | `web/` không đổi |

## 6. Kiểm lại con số

| Con số | Nguồn | Đo lại | Khớp |
|---|---|---|---|
| 44 sự kiện | `EventCatalog.cs:12`, `EventCatalogTests.cs`, chú thích `catalog.yaml:2` | 44 ở docs/04, schemas, catalog; Outbox 33/33 đạt | có |
| 216 đường dẫn | `README.md:31` | 216 | có |
| Không còn "43 sự kiện" ngoài lịch sử | grep `43 sự kiện` toàn kho trừ `reports/` | 0 dòng | có |
| Số test lần 1 (Grpc 3, Errors 34, Time 9, Observability 19, DataScope 30, LandParcel Unit 57, Pricing Unit 53) | `reports/V1.md` mục 2 | như cũ; Outbox 33 (lần 1: 32/33) | có |

## Cần sửa hợp đồng

1. `contracts/events/catalog.yaml`: `catalog_version` (G1) — cần quyết định ghi lại trong kho; báo cáo T1.C9 được dẫn ở
   13.14 không có trong kho.
2. `docs/12-viec-can-chot.md`: mục CC cho nguồn lớp quy hoạch và lớp giá theo vùng (G9) — chưa làm.

## CẦN CHỐT gặp phải

Không có mục mới. Các mục lần 1 vẫn mở: `T1.6-ADMIN-UNIT-DATA`, `CC-103`, `CC-130`, `T1.9-VERIFY-HOURLY`,
`T2.1-RL-KEY`, `T2.1-OIDC-CITIZEN`, `T2.1-OIDC-OFFICER`, `CC-126`, `CC-131`, `CC-132`, `CC-134`, `CC-135`.
