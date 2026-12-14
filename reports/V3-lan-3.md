# Nghiệm thu V3 lần 3 — kiểm lại lỗi chặn L5 của V3 lần 2 (Mốc 3)

- Người nghiệm thu: subagent `verifier`. Không sửa mã, tài liệu, hợp đồng hay cấu hình; chỉ ghi `reports/V3-lan-3.md`.
- Nhánh `moc-3`, HEAD `0c158a8` ("fix(mocks): chỉ nạp thửa dev seed iLIS khi ILIS_MOCK_DEV_SEED=true (V3 lần 2, L5)"). Worktree tách từ `main` (`2975b11`), không có `0c158a8`, nên đã `git reset --hard moc-3`; đổi tên nhánh worktree thành `v3/lan-3`.
- Phạm vi: chỉ kiểm lại L5 và tiêu chí 4 phần Go. Các tiêu chí khác lấy theo `reports/V3-lan-2.md` (đạt), kèm xác nhận diff sửa không chạm tới chúng (mục 4).
- Ngày chạy: 14/12/2026. `go version go1.25.7 linux/amd64`, `GOTOOLCHAIN=local`, không đặt `GDDD_ITEST_BESU`.

## Kết luận: **ĐẠT**

Cả bốn mục kiểm đều đạt. L5 đã sửa. Không có vi phạm luật cứng (theo lần 2; bản sửa chỉ chạm giả lập iLIS và Compose). Kết hợp với V3 lần 2, cả bảy tiêu chí đều đạt.

| # | Tiêu chí | Kết quả |
|---|---|---|
| 1 | Đủ bảy bước cho năm hình thức, tới `case.completed` có ghi mốc | Đạt (lần 2) |
| 2 | Đối soát Kho bạc khớp; ca lệch | Đạt (lần 2) |
| 3 | Thừa kế lệch 100% bị chặn ở API và CSDL | Đạt (lần 2) |
| 4 | Build và test toàn bộ | **Đạt** (lần 3 chạy lại phần Go. .NET và web giữ kết quả lần 2 vì diff không chạm) |
| 5 | Kiểm hợp đồng | Đạt (lần 2; diff không chạm `contracts/`, `db/`, `specs/`, `docs/`) |
| 6 | Luật cứng | Đạt (lần 2) |
| 7 | Màn hình Mốc 3 so với artboard | Đạt (lần 2; diff không chạm `web/`) |

## 1. L5: kiểm thử tích hợp integration-gateway

```
$ cd services-go/integration-gateway && GOTOOLCHAIN=local go test -race -count=1 -tags integration ./internal/itest/
ok  	gddd-cantho/services-go/integration-gateway/internal/itest	54.812s
exit=0
ok  	gddd-cantho/services-go/integration-gateway/internal/itest	53.107s
exit=0
```

Hai lần đều qua. Lần chạy thứ ba nằm trong mục 2 (`go test -race -tags integration ./...`): `ok ... internal/itest 54.645s`. Lần 2 hỏng bốn phép thử: `TestOutboxRelayToKafka`, `TestNormalFullSync`, `TestFlakyRecoversWithSameRequestID`, `TestSnapshotOutboxMatchesSchema`. Lần này cả bốn đều qua.

## 2. Tiêu chí 4, phần Go: mọi module

Mỗi module chạy: `go build ./...`, `go vet ./...`, `go vet -tags integration ./...`, `gofmt -l . | wc -l`, `go test -race -count=1 ./...`, `go test -race -count=1 -tags integration ./...`. Kết quả nguyên văn (số `ok`/`FAIL` đếm từ log):

```
libs/go                          build=0 vet=0 veti=0 gofmt=0 test=0 ok=12 FAIL=0 | integ=0 ok=12 FAIL=0
services-go/blockchain           build=0 vet=0 veti=0 gofmt=0 test=0 ok=16 FAIL=0 | integ=0 ok=17 FAIL=0
services-go/notification         build=0 vet=0 veti=0 gofmt=0 test=0 ok=10 FAIL=0 | integ=0 ok=11 FAIL=0
services-go/integration-gateway  build=0 vet=0 veti=0 gofmt=0 test=0 ok=25 FAIL=0 | integ=0 ok=26 FAIL=0
infra/mocks/ca                   build=0 vet=0 veti=0 gofmt=0 test=0 ok=1 FAIL=0 | integ=0 ok=1 FAIL=0
infra/mocks/ilis                 build=0 vet=0 veti=0 gofmt=0 test=0 ok=1 FAIL=0 | integ=0 ok=1 FAIL=0
infra/mocks/notary               build=0 vet=0 veti=0 gofmt=0 test=0 ok=1 FAIL=0 | integ=0 ok=1 FAIL=0
infra/mocks/payment-gateway      build=0 vet=0 veti=0 gofmt=0 test=0 ok=1 FAIL=0 | integ=0 ok=1 FAIL=0
infra/mocks/sms                  build=0 vet=0 veti=0 gofmt=0 test=0 ok=1 FAIL=0 | integ=0 ok=1 FAIL=0
infra/mocks/tax                  build=0 vet=0 veti=0 gofmt=0 test=0 ok=1 FAIL=0 | integ=0 ok=1 FAIL=0
infra/mocks/treasury             build=0 vet=0 veti=0 gofmt=0 test=0 ok=1 FAIL=0 | integ=0 ok=1 FAIL=0
infra/mocks/tsa                  build=0 vet=0 veti=0 gofmt=0 test=0 ok=1 FAIL=0 | integ=0 ok=1 FAIL=0
infra/mocks/vneid                build=0 vet=0 veti=0 gofmt=0 test=0 ok=1 FAIL=0 | integ=0 ok=1 FAIL=0
infra/mocks/zalo                 build=0 vet=0 veti=0 gofmt=0 test=0 ok=1 FAIL=0 | integ=0 ok=1 FAIL=0
```

Ở lần 2, integration-gateway có `integ=1 ok=25 FAIL=7`. Lần này là `integ=0 ok=26 FAIL=0`. `infra/mocks/ilis` qua cả phép thử mới `TestDevSeedParcelsOnlyWhenEnabled` (`ok landexchange/infra/mocks/ilis 3.636s`). `go build` sinh binary tại chỗ trong mười thư mục giả lập; verifier đã xoá, `git status --porcelain` rỗng.

## 3. Không hồi quy cụm dev

`make check`:

```
$ make check COMPOSE_PROJECT=v3c
gofmt infra/mocks: sạch
docker compose -p v3c -f infra/compose/docker-compose.yml --env-file .env.example  config -q
python3 -I infra/compose/scripts/sinh-cau-hinh-su-kien.py --check
Cấu hình sự kiện khớp hợp đồng.
exit=0
```

`docker compose -p v3c -f infra/compose/docker-compose.yml --env-file .env.example --profile v2 config --format json`, phần `services.ilis-mock.environment`, có dòng:

```
"ILIS_MOCK_DEV_SEED": "true",
```

Dựng riêng ilis-mock bằng Compose (dự án `v3c`, cổng máy chủ đổi sang 25490 để không đụng cụm khác):

```
$ ILIS_MOCK_HOST_PORT=25490 docker compose -p v3c -f infra/compose/docker-compose.yml --env-file .env.example up -d --build --no-deps --wait ilis-mock
 Container v3c-ilis-mock-1 Healthy
exit=0
$ docker inspect v3c-ilis-mock-1 ... | grep ILIS_MOCK_DEV
ILIS_MOCK_DEV_SEED=true
```

Bật (container Compose) và tắt (cùng image, `docker run` không đặt biến và đặt `ILIS_MOCK_DEV_SEED=false`, cổng 25491):

```
BẬT (compose): GET /ilis/v1/parcels/ILIS-GL-DEV-000003 -> 200
{"ilis_parcel_id":"ILIS-GL-DEV-000003","map_sheet_no":"901","parcel_no":"3","admin_unit_code":"GL00001","address_text":"Thửa giả lập số 3, Phường Giả Lập Một (giả lập)",...}
TẮT (không đặt biến): GET /ilis/v1/parcels/ILIS-GL-DEV-000003 -> 404
{"error":{"code":"parcel_not_found","message":"Không có thửa đất trên iLIS (giả lập)","simulated":true}}
TẮT (ILIS_MOCK_DEV_SEED=false): -> 404
GET /ilis/v1/parcels?page_size=100 (tổng, số ILIS-GL-DEV-*, next_page_token)
BẬT: 14 6 None
TẮT: 8 0 None
```

Bật thì có 14 bản ghi: 8 bản gốc và 6 thửa `ILIS-GL-DEV-*`, đúng bộ dữ liệu cụm dev dùng ở lần 2. Tắt thì có 8 bản ghi, đúng bộ mà itest kỳ vọng.

Dọn dẹp:

```
$ docker compose -p v3c ... down -v
 Container v3c-ilis-mock-1 Removed
 Network v3c_default Removed
exit=0
```

Ba container `v3c-ilis-off`, `v3c-ilis-off2`, `v3c-ilis-off3` tạo bằng `docker run` đã `docker rm -f`. Kiểm lại thì không còn container, volume hay mạng `v3c*`. Không đụng container nào khác.

Lưu ý: tên image của service do Compose đặt cố định là `landexchange-dev/ilis-mock:local`, không theo tên dự án. Vì vậy lệnh `--build` ở trên đã dựng lại tag này từ HEAD `0c158a8`. Đây là image của cùng mã nguồn `moc-3`. Lúc chạy không có container nào dùng tag này.

## 4. Phạm vi diff `00514ed..0c158a8`

```
$ git diff --name-only 00514ed..0c158a8 | grep -v '^reports/'
infra/compose/docker-compose.yml
infra/mocks/ilis/README.md
infra/mocks/ilis/data.go
infra/mocks/ilis/issue.go
infra/mocks/ilis/issue_test.go
infra/mocks/ilis/main.go
infra/mocks/ilis/server.go
infra/mocks/ilis/server_test.go
```

Phần còn lại của diff là `reports/V3-lan-2.md` và `reports/screens/V3-lan-2/*` (báo cáo lần 2).

Đánh giá ảnh hưởng tới các tiêu chí khác:

- Diff không chạm `services/`, `services-go/`, `libs/`, `web/`, `contracts/`, `db/`, `specs/`, `docs/`. Vì vậy kết quả .NET, web, hợp đồng, luật cứng và màn hình của lần 2 vẫn giữ.
- `LoadStore(includeDevSeed bool)` chỉ được gọi trong `infra/mocks/ilis` (`main.go:99`, `issue.go:142`, cùng các phép thử). `infra/mocks/vneid` có `LoadStore()` riêng và không liên quan. `Reset()` (`DELETE /mock/state`) giữ lựa chọn dev seed, có phép thử kiểm.
- Compose bật `ILIS_MOCK_DEV_SEED: "true"`, nên cụm dev vẫn có đúng 14 bản ghi như lúc chạy luồng bảy bước ở lần 2 (mục 3). Luồng tiêu chí 1, 2, 3 dựa trên các thửa này, nên không bị ảnh hưởng.
- Ngoài `infra/mocks/ilis/data/sinh-du-lieu.py` (script sinh, không đổi), không script nào trong kho tham chiếu `ILIS-GL-DEV-*` hay `ILIS_MOCK_DEV_SEED`. Không có điểm tiêu thụ nào khác bị bỏ sót.
- Bản sửa không thêm cờ nào bỏ qua ghi mốc. Biến mới chỉ chọn bộ dữ liệu giả lập.

## Ghi nhận (G) còn treo từ lần 2, không chặn

- **G-04 (biết trước, CC-220):** giới hạn tần suất theo IP. Tải tệp cho hồ sơ thứ chín trả 429.
- **G-05 (biết trước):** `GET /api/v1/admin/users/{id}` trả 405. Hợp đồng đã có, identity-service chưa hiện thực.
- **G-14 (phần còn lại, T3.16/transaction):** hai đường tạo đơn trong transaction-service che số định danh khác nhau. `bank_transfer` dùng `999******001`, `online_gateway` dùng `9990•••••001`.
- **G-16 (biết trước, Mốc 4):** reporting chưa có, Tổng quan nhận 503.
- **G-17 (T3.14, T3.15):** A-03 không hiện cảnh báo nhiều GCN trên cụm thật, vì `OfficerCaseDetail.parcel_detail` không có `certificates`. `address_resolution_status` cũng thiếu.
- **G-18 (T3.15, transaction):** A-03 còn ba chỗ lệch. "Bảng giá đất × hệ số K: Chưa xác định" dù có giá tham chiếu. "Cán bộ phụ trách: Chưa phân công" dù hồ sơ đã nhận. Nhật ký không ghi thao tác.
- **G-19 (T3.15):** C-11 liệt kê biên lai của hồ sơ khác. Cần đối chiếu artboard `Payment`.
- **G-20 (contract-owner):** `OfficerCaseDetail` chưa có `current_certificate_id`.
- **G-21 (T3.13):** giả lập iLIS cấp giấy mới nhưng giấy cũ trên sàn vẫn `issued`.
- **Biết trước:** `FeeItem.waive_reason` không có trong phản hồi API.
- **Đề xuất từ L5 (chưa làm, không chặn):** thêm `go test -tags integration` của integration-gateway vào `make check` hoặc CI. Hiện `make check` chỉ gồm `mocks-fmt-check`, `config`, `gen-events-check`, nên lỗi kiểu L5 vẫn chỉ bắt được khi nghiệm thu.

## Cần sửa hợp đồng

Không có mục mới. Các mục treo từ lần 2:

- `AdminParcelDetail.certificates` trong `OfficerCaseDetail.parcel_detail` (G-17).
- `OfficerCaseDetail.current_certificate_id` (G-20).
- `FeeItem.waive_reason` trong OpenAPI.
- Cách iLIS báo giấy cũ bị thay (`replaced`) (G-21).

## CẦN CHỐT gặp phải

Không có mục mới. Lần 2 đã liệt kê: CC-15, T3.2-ORDER-EXPIRY, T3.14-TREASURY-RECEIPT, T3.13-RECON-OWNER, CC-219, CC-220/T2.1-RL-KEY, CC-51, CC-212, T2.6-PARTY-NAME.

## Vận hành và tệp

- Tệp đã tạo: `reports/V3-lan-3.md` (duy nhất).
- Log của verifier (ngoài kho): `/tmp/claude-1000/s/278216883055/scratchpad/v3c/go/` (mỗi module có `.build`, `.vet`, `.veti`, `.test`, `.integ`, cùng `summary.txt`).
- Dọn dẹp: đã xoá dự án Compose `v3c` (`down -v`), ba container `v3c-ilis-off*` và mười binary `go build` trong `infra/mocks/*`. Không còn tài nguyên `v3c*`.
