# VB — Nghiệm thu cuối nhánh sổ cái Besu (`nhanh-besu`)

Người kiểm: `verifier`. Ngày 14/12/2026. Nhánh kiểm: `vb/nghiem-thu-besu` = `nhanh-besu` tại `97dcb5a`
(merge: m5/T5.6). Tiêu chí: docs/13 mục 13.11 (đợt cuối nhánh: ghi kép đúng một lớp primary mỗi lô, cutover
chỉ đổi cấu hình, không sửa lược đồ; đo bằng câu SQL của `docs/runbooks/`), docs/11 mục 11.4a, docs/09 mục 9.6,
ba runbook, cùng chín mục trong lời giao việc.

## Kết luận: **ĐẠT**

Không có lỗi chặn. Không có lỗi luật cứng. Bốn ghi chú G1–G4 không chặn.

## Phạm vi thay đổi của nhánh

`git diff --name-only 77578cf nhanh-besu` (gốc nhánh là `77578cf` merge m3/T3.11): chỉ `contracts/solidity/`,
`infra/besu/`, `services-go/blockchain/`, `docs/` (02, 04, 05, 09, 10, 11, 12, 13, runbooks), `contracts/events`
(1 tệp), `contracts/openapi` (1), `specs/openapi.yaml`, `Makefile`, `.github/workflows/contracts.yml`,
`kiem-tra-ten.py`. **Không có tệp nào trong `db/`** và không có service nào khác ngoài `blockchain-service`
(luật cứng 11, docs/13 mục 13.11 "không sửa lược đồ").

## Kết quả từng mục

| # | Mục | Kết quả |
|---|---|---|
| 1 | Hợp đồng Solidity | ĐẠT |
| 2 | Mạng thử Besu | ĐẠT |
| 3 | blockchain-service: build, vet, gofmt, lint, test, tích hợp, sinh mã | ĐẠT |
| 4 | Mỗi lô đúng một primary | ĐẠT |
| 5 | Cutover chỉ bằng cấu hình, không có đường tắt ghi mốc | ĐẠT |
| 6 | Sổ cái không khả dụng | ĐẠT |
| 7 | Tính năng T5.5/T5.6 | ĐẠT |
| 8 | Hợp đồng chung, PostGIS thật | ĐẠT |
| 9 | Luật cứng 6, 11, 12 | ĐẠT |

### 1. Hợp đồng `contracts/solidity`

```
$ cd contracts/solidity && ./forge.sh test
Ran 34 tests for test/AnchorRegistry.t.sol:AnchorRegistryTest
...
Suite result: ok. 34 passed; 0 failed; 0 skipped; finished in 21.97ms (44.31ms CPU time)
forge test EXIT=0
$ ./sinh-abi.sh --check
abi/ khớp src/; danh sách hàm đúng; bytecode không có PUSH0.          (EXIT=0)
$ ./sinh-vector-merkle.sh --check
test/MerkleVectors.sol khớp services-go/blockchain/internal/merkle.    (EXIT=0)
$ ./forge.sh fmt --check                                               (EXIT=0)
```

`foundry.toml`: `solc_version = "0.8.28"`, `evm_version = "london"`; `src/AnchorRegistry.sol` dòng 2
`pragma solidity 0.8.28;`. Số 34 kiểm thử khớp commit T5.1 (`4ca2ee0`).

### 2. Mạng thử Besu

```
$ make besu-keygen
[besu] sinh 4 khoá validator và genesis IBFT 2.0 (chain ID 92612)
$ make besu-up
 Container gddd-besu-validator1..4 Healthy, gddd-besu-boot Healthy
[besu] mạng đang ghi khối (khối 2)                                     up=0
$ make besu-health
[besu] ĐẠT  chain ID 92612
[besu] ĐẠT  ibft_getValidatorsByBlockNumber(latest) trả 4 validator
[besu] ĐẠT  danh sách validator khớp khoá đã sinh
[besu] ĐẠT  boot node không phải validator
[besu] ĐẠT  block tăng 2 -> 5 sau 15 giây
[besu] ĐẠT  validator1 chỉ mở RPC ở 127.0.0.1:28545
[besu] kết quả: 16 đạt, 0 hỏng
$ curl eth_chainId → {"result":"0x169c4"}   (= 92612, khớp BESU_CHAIN_ID trong infra/besu/.env.example)
genesis: {'chainId': 92612, 'berlinBlock': 0, 'londonBlock': 0, 'shanghaiTime': 0, 'zeroBaseFee': True,
          'ibft2': {'blockperiodseconds': 5, 'epochlength': 30000, 'requesttimeoutseconds': 10}}
```

Khoá không vào git: `git ls-files infra/besu | grep -iE "key|pem|generated|genesis"` rỗng; `.gitignore` của
`infra/besu` loại `generated/`, `key`, `*.key`, `*.pem`; `git grep` nội dung hex của cả bảy khoá đã sinh
(boot, ghi-moc, quan-tri, validator1–4) trên `HEAD`: không thấy. Đã dọn: `make besu-reset` (xoá volume và mạng
`gddd-besu-net`), `rm -rf infra/besu/generated`; sau đó `docker ps -a`, `docker network ls`, `docker volume ls`
không còn tên `gddd-besu*`.

### 3. blockchain-service (`GOTOOLCHAIN=local`, go1.25.7)

```
make build        → build=0
make vet          → go vet ./... ; go vet -tags integration ./...   vet=0
make fmt-check    → fmt=0 (gofmt -l rỗng)
make abigen-check → binding AnchorRegistry khớp contracts/solidity/abi (abigen v1.17.11)   abigen=0
bash libs/go/scripts/gen-proto.sh --check → gen/proto khớp contracts/proto.   genproto=0
make lint         → golangci-lint v2.6.2 --build-tags integration: 0 issues.   lint=0
make test         → go test -race ./... : 18 gói ok, unit=0   (reports/VB/unit.txt)
GDDD_ITEST_BESU=1 go test -race -tags integration -count=1 -timeout 50m -v ./...
                  → itest=0; 148 dòng "--- PASS", 0 "--- SKIP", 0 "--- FAIL"
                    ok gddd-cantho/services-go/blockchain/internal/itest 240.316s
```

Các kiểm thử Besu thật đều chạy, không bỏ qua: `TestBesuDualWriteOutageAndRecovery` (26.15s),
`TestBesuCutoverIsConfigOnly` (10.08s), `TestBesuContractOperations` (29.45s), `TestBesuValidatorsOnlineDrill`
(113.17s), `TestBesuUnknownAnchorAlert` (13.83s), `TestSessionLockOneSenderAcrossReplicas`,
`TestContractAuditRowsOnPostgres`, `TestUnknownAnchorAlertOnPostgres`. Danh sách đầy đủ ở
`reports/VB/tich-hop-besu.txt`.

### 4. Mỗi lô đúng một primary (đo độc lập trên CSDL thử)

Cách đo: chép mã nhánh (`git archive`) ra thư mục tạm, sửa **trong bản chép** một dòng `env_test.go` để không
huỷ container PostgreSQL sau test, chạy `TestBesuDualWriteOutageAndRecovery` với mạng thử thật, rồi chạy câu SQL
của `docs/runbooks/cutover-besu.md` trên CSDL đó. Mã trong kho không sửa.

```
(g) lo_khong_co_primary = 0
anchor_group_id                       | lop
a72a08ec-9f2b-4966-8481-76e86a56eaea | local_hash_chain:primary:confirmed:not_applicable | besu:secondary:confirmed:matched   (so_goc 1)
39f56175-67df-4d65-a85e-e286210167eb | local_hash_chain:primary:confirmed:not_applicable | besu:secondary:confirmed:matched   (so_goc 1)
(a) besu_chua_xac_nhan = 0     (b) lo_lech = 0     (f) chain_id 92612 | 2
mã xác minh: local_hash_chain primary | 5      audit.anchor_failed: 0
```

`tx_hash` lưu trong CSDL đối chiếu với chuỗi bằng `eth_getTransactionReceipt`: cả hai giao dịch có thật, đúng
khối (54 = 54, 57 = 57), `status 0x1`, gửi tới hợp đồng `0x26d9…5e66`. Lô thứ hai là lô tạo trong lúc tắt
validator1, được gửi bù sau khi bật lại.

Ràng buộc CSDL (vb-pg, nạp thật): chèn hai dòng `primary` cho cùng `anchor_group_id` bị chặn:

```
ERROR:  duplicate key value violates unique constraint "uq_anchor_group_primary"
DETAIL:  Key (anchor_group_id)=(11111111-1111-4111-8111-111111111111) already exists.
```

### 5. Cutover chỉ bằng cấu hình

- Lớp chọn bằng `GDDD_LEDGER_PRIMARY_NETWORK`, `GDDD_LEDGER_SECONDARY_NETWORK` →
  `config.Layers()` → `ledger.Layers()` (`internal/ledger/types.go` dòng 152–171): lớp 1 luôn có mặt; không làm
  primary hay secondary thì thêm vai `archive`. Không có nhánh nào bỏ lớp 1.
- CSDL thử sau `TestBesuCutoverIsConfigOnly` (bản chép, cùng cách mục 4):
  `local_hash_chain:archive:confirmed | besu:primary:confirmed`; câu (h) `lo_sai_vai = 0`; câu (j) mã xác minh
  trên lô Besu primary = 2. Nhánh không sửa `db/` (mục "Phạm vi").
- Không có cờ tắt ghi mốc: grep `(skip|disable|bypass|no)_?anchor|anchor_?(enabled|disabled|off|skip)|SKIP_LEDGER|LEDGER_(OFF|DISABLED)`
  trên `services-go`, `infra`, `libs` chỉ ra `TestNoAnchoringToggle` và hai ca âm trong `libs/go/config/config_test.go`
  (kiểm thử từ chối khoá tắt). Struct `Config` không có trường bool (kiểm thử `TestNoAnchoringToggle` đạt).
- `python3 -I kiem-tra-ghi-moc-tuc-thoi.py` → `KET QUA: SACH`, EXIT=0.
- `python3 -I contracts/proto/kiem-tra-enum.py` → `DAT: ... khong co co bo qua ghi moc.`

### 6. Sổ cái không khả dụng

`TestBesuDualWriteOutageAndRecovery` (Besu thật) dừng `gddd-besu-validator1` (RPC ghi mốc): lớp 1 vẫn
`confirmed` và có mã xác minh; lô Besu `pending`, `tx_hash` và `block_number` rỗng, `retry_count > 0`,
`cross_check_status = pending`; tra cứu hiển thị lớp Besu đang chờ, không `tx_hash`; không phát
`audit.anchor_failed`. Bật lại: lô chờ được gửi, `confirmed`, `matched`. Kết quả CSDL độc lập ở mục 4 xác nhận
trạng thái cuối (hai lô `matched`, biên nhận trên chuỗi có thật). `TestBesuValidatorsOnlineDrill` tắt 1 rồi 2
validator và bật lại: đạt.

### 7. Tính năng T5.5/T5.6

| Tính năng | Bằng chứng |
|---|---|
| Chặn địa chỉ hợp đồng sai | `TestBesuContractOperations` (đổi `GDDD_BESU_CONTRACT_ADDRESS` sang hợp đồng mới deploy: từ chối khởi động; `contractmon.Guard`, `ErrContractMismatch`) — PASS |
| `validators_online` | `TestBesuValidatorsOnlineDrill` (113.17s) — PASS |
| `ledger.contract.*` không trùng | `TestContractAuditRowsOnPostgres`, `TestBesuContractOperations` (UUIDv5 `source_event_id`) — PASS |
| Khoá tư vấn một bản sao | `TestSessionLockOneSenderAcrossReplicas` — PASS |
| Đối chiếu ngược → `security.alert_raised` `ledger_unknown_anchor` một lần | `TestBesuUnknownAnchorAlert`: chạy `RunOnce` hai lần cộng một bộ đối chiếu "khởi động lại", đúng 1 sự kiện, `event_id` UUIDv5 theo docs, `occurred_at = anchoredAt`, đúng một dòng `audit_log`; `TestUnknownAnchorAlertOnPostgres` — PASS |

### 8. Hợp đồng chung

```
python3 -I kiem-tra-ten.py                         → TONG SO DINH DANH CON LECH: 0          EXIT=0
python3 -I kiem-tra-doi-chieu.py                   → TONG SO CHO CON LECH: 0               EXIT=0
python3 -I contracts/events/kiem-tra-su-kien.py    → SẠCH (52 sự kiện)                      EXIT=0
python3 -I contracts/proto/kiem-tra-enum.py        → DAT: moi enum proto khop 1-1 ...       EXIT=0
docker ... bufbuild/buf lint                       → (không lỗi)                            EXIT=0
docker ... python:3.12-slim kiem-tra-openapi.py    → [SACH] ... TONG 240 duong dan, 263 thao tac   EXIT=0
PSQL="docker exec -i vb-pg psql -U postgres -d sandat" bash db/nap-thu.sh
                                                   → Đã nạp 59 tệp migration, không lỗi.    EXIT=0
docker exec -i vb-pg psql -X ... < specs/kiem-thu-rang-buoc.sql | grep -c ERROR → 186 (đúng kỳ vọng), kết ROLLBACK
```

Đã dọn: `docker rm -f vb-pg`; xoá mọi `__pycache__` (đếm lại 0); xoá `contracts/solidity/{.home,cache,out}`,
`libs/go/.bin`, `services-go/blockchain/.bin` do lần kiểm sinh ra.

### 9. Luật cứng 6, 11, 12

- **6 (Adapter/Strategy)**: một interface `ledger.Adapter` (`internal/ledger/adapter.go` dòng 74:
  `Network`, `Submit`, `Verify`, `Health`), ba hiện thực: `LocalHashStore` (`local.go`), `BesuAdapter`
  (`besu.go`), `NDAChainAdapter` (`evm.go`, trả `ErrNotImplemented`, `Health = not_connected`, chờ `CC-10`).
  `cmd/blockchain-service/main.go` dòng 186 đăng ký cả ba vào `ledger.NewRegistry`. Không tắt được ghi mốc (mục 5),
  không mã giả (mục 6).
- **11**: nhánh chỉ sửa `blockchain-service`; không thêm service.
- **12**: grep các dòng thêm trong `docs`, `contracts/solidity`, `infra/besu`, README của service có chữ "chốt"
  mà không thuộc "bản chốt", "cần chốt", "chưa chốt", mã `CC-`: không có dòng nào. Các mục "theo bản chốt" đều
  dẫn nguồn (11.4a, `ADR-005`, docs/10 mục 10.2); thiết kế hợp đồng, runbook, mặc định `besu_*`, khoá tư vấn,
  UUIDv5 ghi rõ "đề xuất của tài liệu".

## Lỗi chặn

Không có.

## Ghi chú (không chặn)

**G1 — docs/13 chưa cập nhật T5.6 và T5.C1.** Bảng 13.11 và bảng trạng thái 13.14 không có dòng T5.6 dù
`97dcb5a` đã hợp nhất; dòng T5.C1 vẫn ghi "Đang làm" dù `278e540` đã hợp nhất. Việc của `contract-owner`
(hoặc điều phối viên khi cập nhật bảng 13.14).

```
$ grep -c "T5.6" docs/13-ke-hoach-thuc-thi.md
0
$ grep -n "| T5.C1 | Đang làm" docs/13-ke-hoach-thuc-thi.md | cut -c1-80
365:| Sổ cái (13.11) | 5c' | T5.C1 | Đang làm | `m5/T5.C1` | Hợp đồng
```

**G2 — Hợp nhất với `moc-3` sẽ xung đột ở hai tệp tài liệu.** `moc-3` đã đi thêm 11 commit (T3.C4, T3.13–T3.16)
sau gốc nhánh. Không xung đột mã; mã `CC-` không trùng (`moc-3` bỏ trống `CC-213`–`CC-218`, dùng tiếp `CC-219`).

```
$ git merge-base --is-ancestor moc-3 nhanh-besu; echo $?
1
$ git merge-tree --write-tree --name-only moc-3 nhanh-besu
CONFLICT (content): Merge conflict in docs/12-viec-can-chot.md
CONFLICT (content): Merge conflict in docs/13-ke-hoach-thuc-thi.md
```

**G3 — `GDDD_LEDGER_PRIMARY_NETWORK=ndachain` chỉ cảnh báo, không từ chối khởi động.** `main.go` dòng 175–181
ghi nhật ký cảnh báo khi một lớp là `ndachain`; `ledger.Layers` chấp nhận. Không phải đường tắt ghi mốc (lớp 1
vẫn ghi ở vai `archive`), nhưng mọi bản ghi mới sẽ không bao giờ có mã xác minh. Runbook `cutover-besu.md` mục 8
liệt việc này vào "không được làm" và trông vào `QT-S2c` ở đường sửa cấu hình (`EV-07`, chưa có). Đề nghị khi
có `/admin/settings` thì kiểm thêm ở service.

```
$ sed -n 175,181p services-go/blockchain/cmd/blockchain-service/main.go
```

**G4 — Kiểm thử tích hợp nhạy với máy tải nặng.** Trong lúc cụm Compose khác (`v3b-*`) khởi động, hai lần chạy
lại `TestBesuCutoverIsConfigOnly` (trên bản chép) hỏng ở bước dựng PostgreSQL của testcontainers, không phải ở
mã nhánh; lần thứ ba đạt. Lần chạy đầy đủ của mục 3 không gặp.

```
dựng môi trường kiểm thử tích hợp: khởi động PostgreSQL: generic container: start container: started hook:
wait until ready: "database system is ready to accept connections" matched 0 times, expected 2
context deadline exceeded
```

## Cần sửa hợp đồng

- docs/13 mục 13.11 và 13.14: thêm T5.6, đổi trạng thái T5.C1 (G1); giải xung đột `docs/12`, `docs/13` khi
  hợp nhất với `moc-3` (G2). Việc của `contract-owner`.

## CẦN CHỐT gặp phải

Không thêm mục mới. Các mục nhánh đang dùng mặc định: `CC-213` (quyền quản trị hợp đồng), `CC-214` (số xác nhận,
lịch thử lại RPC), `CC-215` (chain ID, mạng thử `92612`), `CC-216` (`validators_online`, ngưỡng), `CC-10`
(NDAChain), `BESU-LAG`, `EV-07`.

## Tệp

- `reports/VB.md` (báo cáo này)
- `reports/VB/tich-hop-besu.txt` (kết quả `go test -tags integration` với `GDDD_ITEST_BESU=1`)
- `reports/VB/unit.txt` (kết quả `go test -race ./...`)
