# V2 lần 2 — Nghiệm thu Mốc 2 (đợt 2c)

- Nhánh `moc-2`, HEAD `25d6d05` (merge m2/T2.18). Kiểm trong kho chính, không đổi nhánh, không sửa mã. Chỉ ghi tệp này.
- Từ lần 1 (`reports/V2.md`, HEAD `b555ba8`) đã hợp nhất: T2.C10, T2.6f, T2.3e, T2.5f, T2.18. `web/` không đổi từ lần 1
  (`git diff --stat b555ba8..HEAD -- web reports/screens` rỗng).
- Ngày kiểm: 13/12/2026. Người kiểm: subagent `verifier`.
- Môi trường: `make up-v2 COMPOSE_PROJECT=v2r2 WAIT_TIMEOUT=1200` (thoát 0, `real 10m32s`, mọi container healthy),
  APISIX `apache/apisix:3.14.1-debian`, CSDL trống `postgis/postgis:16-3.4` (container `v2r2-pg`).
- Kịch bản và nhật ký của verifier (ngoài kho): `/tmp/claude-1000/s/278216883055/scratchpad/v2r2/` (`e2e.py`,
  `e2e-*.log`, `smoke.log`, `route.log`, `kc*.log`, `gw*.log`, `rls.log`, `dn/`, `go/`, ảnh `web-*.png`).

## Kết luận: **KHÔNG ĐẠT**

Ba lỗi chặn của lần 1 đã hết: L1 (mã xác minh thật tra được công khai qua gateway và hiện trên web), L2 (đủ tuyến),
L3 (tuyến `:id` khớp; tải giấy tờ qua gateway 201). Không thấy vi phạm nào trong mười hai ràng buộc cứng.

Còn hai lỗi chặn mới, đều do bước ký số trở thành bắt buộc (QT-SIG, QT-C18a) mà đường ký trên môi trường chạy thật chưa có:

- **L4:** trên Compose v2 nguyên bản **không cán bộ nào duyệt hay từ chối được hồ sơ**: `document-service` trả
  `signer_mismatch` cho mọi chữ ký cán bộ, vì Compose không gắn chứng thư giả lập nào với `officer.id`. Luồng
  nộp → tiếp nhận → xác thực → công bố chỉ chạy hết khi verifier tự gắn `SignerBindings` bằng tệp cấu hình ngoài kho.
- **L5:** qua **giao diện web**, công dân không nộp được hồ sơ (bước 5 "Ký số và gửi" không có nút gửi) và cán bộ
  không duyệt, từ chối được (bộ ký chỉ chạy dưới MSW). Gốc là hợp đồng chưa có đường để client lấy `signature_id`
  (`CC-169`, `CC-189`).

---

## 1. Lỗi chặn (L)

### L1, L2, L3 của lần 1 — **đã hết**

- **L1** (T2.C10, T2.3e): xem tiêu chí 3. `GET /api/v1/verification-codes/KHGgGZ0_ZylMndHVoYRT5w` qua gateway công
  khai, không token → `200 {"is_valid": true, "anchored_at": "2026-12-13T10:28:06.058186Z", "event_category": "case_decision", "integrity_status": "confirmed"}`.
- **L2, L3** (T2.18): `make gateway-route-test COMPOSE_PROJECT=v2r2` → `Kết quả: 476 đạt, 0 lỗi, 26 chưa có` (26 mục
  chưa có đều là tuyến `reporting-service`, Mốc 4). Bốn giấy tờ tải qua gateway công khai đều `201` kèm
  `X-RateLimit-Limit: 30` (tuyến tải tệp riêng đã khớp). `GET /api/v1/document-types` qua gateway, không token → `200`.

### L4 — Compose nguyên bản không duyệt, từ chối được hồ sơ: chữ ký cán bộ luôn `signer_mismatch` (infra/compose T2.18, transaction T2.6f; `CẦN CHỐT: T2.5b-SIGNER-BINDING`)

**Nguyên nhân:**
- Từ T2.6f, `/approve`, `/reject`, `/leader-approve` gọi `DocumentService.VerifySignature`. Với cán bộ,
  `OfficerSignatureVerifier.IsBoundTo` (`services/document/src/Document.Infrastructure/Signatures/OfficerSignatureVerifier.cs:100-113`)
  chỉ nhận khi chứng thư mang UID bằng `officer.id`, hoặc khi `Signatures:SignerBindings:<officer_id>` liệt kê `key_id`.
- Chứng thư của `ca-mock` không mang UID. `infra/compose/docker-compose.yml` không đặt `SignerBindings` cho
  `document-service`; chỉ có test tích hợp đặt (`DocumentAppFixture.cs:174`).
- Không thêm được bằng biến môi trường: `officer.id` là UUID có dấu `-`, mà entrypoint của `document-service` là
  `/bin/sh -c "export ...; exec dotnet ..."` với `/bin/sh` là `dash`; dash bỏ biến có tên chứa `-` khi `exec`.
  Biến có trong `docker exec env` nhưng không có trong `/proc/1/environ`.
- `make smoke-v2` (T2.18) chỉ tạo hồ sơ, tải tệp rồi huỷ; không có bước nộp, tiếp nhận, duyệt, nên không bắt được.

**Hệ quả:** tiêu chí 1 không đạt trên dev seed nguyên bản. Cùng lý do, mọi thao tác cần chữ ký cán bộ trên Compose
(từ chối, duyệt hai cấp, gỡ ngăn chặn theo QT-R7) cũng không chạy được.

**Tái hiện** (hồ sơ `CT-GL-901-002` ở `verifying`, cán bộ có `verification_officer`, phạm vi GL00001; chữ ký lấy từ
`POST http://ca-mock:8080/ca/v1/signatures` với `key_id = officer-valid` trên mã băm JCS đúng của đối tượng được ký):
```
python3 -I e2e.py approve "Compose nguyên bản"
[4a POST approve (Compose nguyên bản) chữ ký ca-mock officer-valid] HTTP 403 :: {"error": {"code": "AUTH_SIGNATURE_INVALID", ...,
  "details": [{"field": "signature", "issue": "signer_mismatch", "value": null}], ...}}
state: verifying
```
Thử gắn bằng biến môi trường (tệp override ngoài kho, `Signatures__SignerBindings__44e24425-e6d0-446e-9f50-6615eb8a632e__0: officer-valid`):
```
docker exec v2r2-document-service-1 env | grep -i signerbind
Signatures__SignerBindings__44e24425-e6d0-446e-9f50-6615eb8a632e__0=officer-valid
docker exec v2r2-document-service-1 sh -c 'tr "\0" "\n" < /proc/1/environ | grep -i -c signerbind; readlink /bin/sh'
0
dash
→ approve vẫn 403 signer_mismatch
```
Chỉ khi gắn tệp `appsettings.Production.json` (`{"Signatures":{"SignerBindings":{"44e24425-...":["officer-valid"]}}}`)
vào `/app` của `document-service` thì approve trả 200 (tiêu chí 1).

**Cần sửa:** Compose v2 (task infra) phải có một đường ký hợp lệ cho cán bộ giả lập mà không cần tệp ngoài kho:
gắn `SignerBindings` cho cán bộ dev seed, hoặc `ca-mock` cấp chứng thư mang UID theo `officer.id`, hoặc đọc
`SignerBindings` từ nguồn không phụ thuộc tên biến môi trường. `make smoke-v2` cần thêm một lượt nộp → tiếp nhận →
duyệt có chữ ký thật để bắt lỗi này.

### L5 — Giao diện web không nộp, không duyệt được trên stack thật (hợp đồng `CC-169`, `CC-189`; web T2.8, T2.9)

Yêu cầu (a) của lời giao: kiểm web sau khi `transaction-service` bắt buộc khối `signature` cho submit, approve,
reject, leader-approve.

- **Cổng công dân:** bước 5 "Ký số và gửi" (`web/src/features/citizen/submit/SubmitSteps.tsx:252-280`) chỉ hiện
  "Chức năng ký số hồ sơ trên sàn chưa mở." cùng nút "Xem hồ sơ nháp". Web không gọi `POST /cases/{id}/submit` ở đâu.
  Ảnh `reports/screens/T2.8/c09-buoc-5-ky-so-1440.png`. Artboard `design/SubmitTransaction.dc.html` có bước
  "5 Ký số và gửi".
- **Cổng quản trị:** `signDecision` (`web/src/features/admin/common/signing.ts:18-25`) ném `SigningError` "Chưa cấu
  hình phương thức ký số cá nhân cho cổng quản trị..." khi không chạy MSW. Duyệt, từ chối, duyệt hai cấp, gỡ ngăn
  chặn không gửi được.
- **Gốc ở hợp đồng:** `common.yaml` lược đồ `Signature` ghi "Cách lấy signature_id: CẦN CHỐT CC-169"; contracts/openapi
  không có đường dẫn nào cho client tạo chữ ký. Web làm đúng ràng buộc là không dựng chữ ký giả. Nộp hồ sơ có bắt
  buộc ký không là `CC-189`, đang áp đề xuất "bắt buộc".

**Hệ quả:** chương 11 mục 11.4 "Giao được gì dùng được thật: công dân ... nộp hồ sơ giao dịch ... Cán bộ ... xác thực
pháp lý ... có ký số" chưa đạt trên giao diện. API qua gateway thì chạy được (tiêu chí 1), nhưng chỉ khi bên gọi tự
ký ở `ca-mock`.

**Tái hiện:**
```
grep -n "Chức năng ký số hồ sơ trên sàn chưa mở" web/src/features/citizen/submit/SubmitSteps.tsx
grep -rn '"/cases/{id}/submit"' web/src --include=*.ts --include=*.tsx | grep -v generated   → không có
sed -n 18,25p web/src/features/admin/common/signing.ts
grep -n "Cách lấy signature_id" contracts/openapi/common.yaml
```

**Cần:** chủ đầu tư chốt `CC-169` và `CC-189`, hoặc `contract-owner` áp một đề xuất mặc định như đã làm với
`CC-103` (ví dụ endpoint ký từ xa qua đầu nối CA của `document-service`). Cũng có thể có một QD dời tiêu chí "nộp,
duyệt qua giao diện" sang mốc sau. Sau đó web T2.8, T2.9 nối bước ký.

---

## 2. Tiêu chí V2

### Tiêu chí 1 — Luồng nộp → tiếp nhận → xác thực → công bố, hoàn toàn qua gateway, trên dev seed nguyên bản

**KHÔNG ĐẠT trên dev seed nguyên bản** (L4). Luồng chạy hết qua gateway, kể cả tải giấy tờ, khi gắn thêm
`SignerBindings` cho cán bộ bằng tệp ngoài kho.

`make smoke-v2 COMPOSE_PROJECT=v2r2` → `Kết quả: 66 đạt, 0 lỗi, 2 chưa có`. Mục 6b đã gắn chủ sử dụng giả lập của
GL-000002 với công dân `vneid-gl-0001`, tạo `CT-GL-901-001`, tải tệp qua gateway 201, rồi huỷ.

Dữ liệu verifier thêm: **không** thêm đơn vị, thửa, kỳ bảng giá cho luồng chính; dùng thửa GL-000002 và kỳ bảng giá
của dev seed. Chỉ thêm dữ liệu giả lập cho tiêu chí 5 và G3 (ghi rõ ở đó).

| Bước | Lệnh gọi (gateway) | HTTP | Kết quả |
|---|---|---|---|
| 0 | VNeID giả lập → `POST /api/v1/auth/vneid/callback` | 200 | token công dân |
| 1a | `GET /api/v1/me/parcels` | 200 | `["GL-000002"]` |
| 1b | `GET /api/v1/document-types` (không token) | 200 | 4 loại bắt buộc |
| 1c | `POST /api/v1/cases` | 201 | `CT-GL-901-002`, `draft` |
| 1d | `PATCH /api/v1/cases/{id}` | 200 | giá tham chiếu 1.000.000.000 từ kỳ bảng giá dev seed, `near_table` |
| 1e | `POST /api/v1/cases/{id}/documents` × 4 (multipart) | 201 × 4 | `X-RateLimit-Limit: 30` |
| 1f | `POST /cases/{id}/precheck` | 200 | 2/4, `is_preliminary: true` |
| 1g-a | `submit` không chữ ký | 403 | `AUTH_SIGNATURE_REQUIRED` |
| 1g-b | `submit` `signature_id` bịa | 403 | `AUTH_SIGNATURE_INVALID`, `signature_not_found` |
| 1g-c | `submit` chữ ký ca-mock trên thân khác | 403 | `AUTH_SIGNATURE_INVALID`, `digest_mismatch` |
| 1g-d | `submit` chứng thư `officer-revoked` | 403 | `AUTH_SIGNATURE_INVALID`, `certificate_revoked` |
| 1g-e | `submit` chữ ký ca-mock hợp lệ | 200 | `submitted` |
| 2 | `POST /admin/cases/{id}/receive` (cán bộ GL00001) | 200 | `received` |
| 3 | `POST /admin/cases/{id}/verification/claim`, `GET .../verification` | 200, 200 | `verifying` |
| 4a | `approve` trên Compose nguyên bản | **403** | **`signer_mismatch` (L4)** |
| 4a' | `approve` sau khi gắn `SignerBindings` (tệp ngoài kho), TSA đã dừng | 200 | `published`, `listing_id` |
| 4b | `GET /api/v1/listings/{id}` (công khai) | 200 | `published`, `article55_passed_count: 4` |

`document.officer_signature_verification` ghi đủ năm lần kiểm của bước gửi (4 không hợp lệ, 1 hợp lệ), dòng hợp lệ
có `citizen_id` và `evidence.signer_binding = not_checked_cc189`. `transaction.case_state_history`:
```
submit|submitted|citizen|91abc8e5-bb9f-41ba-afa8-3f885e9f7f29
assign|verifying|verification_officer|
receive|received|receiving_officer|
approve|published|verification_officer|440385a1-0234-4504-8cac-c94615441c1d
```
`signature_id` là mã đã kiểm (QT-SIG5). `actor_role_code` của approve là `verification_officer` cho cán bộ có cả
hai vai trò, tức AC-060 đúng; G4 lần 1 đã hết.

`GET /cases/{id}/intake-receipt` sau tiếp nhận vẫn `404 intake_receipt not_generated` (G2 lần 1, còn).

### Tiêu chí 2 — Không tắt được ghi mốc; TSA dừng thì chờ, không mã giả: **ĐẠT**

- Dừng `tsa-mock` (10:26:37 UTC), duyệt lúc 10:27:23 UTC: approve 200, hồ sơ `published`. Nghiệp vụ không chặn.
- Khi TSA dừng:
  - `GET /cases/{id}` (công dân) trả `decision_anchor {"status": "pending", "verification_code": null, "anchored_at": null}`.
  - `GET /admin/cases/{id}` trả `blockchain_anchor {"status": "pending", "anchor_mode": "immediate", "confirmed_at": null}`.
  - `blockchain.verification_code` có 0 dòng; không có mã giả.
  - Nhật ký `blockchain-service` ghi `"ghi sự kiện kiểm toán chưa được, sẽ thử lại (không bỏ sự kiện)" ... "attempt":3, "error":"TSA không khả dụng"`.
- Bật lại TSA lúc 10:27:40: `local_hash_chain|immediate|confirmed|1|2026-12-13 10:28:06`. Đúng một mã được gán.
- Lô `batch` (chu kỳ `GDDD_ANCHOR_BATCH_INTERVAL_SECONDS=600`): `confirmed_at 17:35:08+07`, `event_count 4`.
- Kiểm tĩnh:
  - `python3 -I kiem-tra-ghi-moc-tuc-thoi.py` cho `KET QUA: SACH`. Go `ledger.MandatoryImmediate`, .NET
    `AuditRecorder.MandatoryImmediateTypes` và mặc định `GDDD_ANCHOR_IMMEDIATE_TYPES` đều có đủ 4 loại, gồm
    `restriction_add`; G1 lần 1 đã hết.
  - `grep -rniE "ANCHOR_DISABLE|ANCHOR_ENABLED|LEDGER_SKIP|SkipAnchor|DisableAnchor"` trong mã chỉ thấy trong
    `config_test.go`, là test chặn các biến này.

### Tiêu chí 3 — Tra được mã xác minh thật: **ĐẠT** (qua API, gateway và web)

- `GET /api/v1/cases/{id}` (công dân) trả `decision_anchor {"status": "confirmed", "verification_code": "KHGgGZ0_ZylMndHVoYRT5w", "anchored_at": "2026-12-13T17:28:06.058186+07:00"}`.
- `GET /api/v1/listings/{id}` (công khai) trả `blockchain_anchor` cùng mã, `confirmed`.
- Gateway công khai, không token:
  - `GET /api/v1/verification-codes/KHGgGZ0_ZylMndHVoYRT5w` → `200 {"is_valid": true, ..., "event_category": "case_decision", "integrity_status": "confirmed"}`.
  - Mã sửa một ký tự → `200 {"is_valid": false, mọi trường khác null}`.
  - Mã sai định dạng → 400.
- Web, không MSW: chạy `next dev` cổng 3210, Playwright chuyển `/api/v1/**` tới gateway công khai `localhost:15485`.
  Kịch bản: `web-check.mjs`. Ảnh: `web-tra-ma-that.png`, `web-tin-rao.png`.
  - `/tra-cuu-ma-xac-minh?ma=KHGgGZ0_ZylMndHVoYRT5w` hiện "Mã xác minh hợp lệ … Thời điểm ghi mốc 13/12/2026 17:28 · Loại sự kiện Quyết định xử lý hồ sơ · Trạng thái toàn vẹn Khớp".
  - `/tin/<listing_id>` hiện "Trạng thái ghi mốc Đã ghi mốc · Mã xác minh KHGgGZ0_ZylMndHVoYRT5w · Tra cứu mã xác minh →".
  - Lệch phát hiện thêm: tiêu đề tin hiện "undefined — 100 m²" (G14).

### Tiêu chí 4 — `system_admin` không đọc được hồ sơ (AC-010), ở API và RLS: **ĐẠT**

**API.** Cán bộ của luồng chính đổi thành chỉ có `system_admin`, phạm vi `city` (`e2e-sysadmin.log`):
- `GET /admin/me` → 200.
- `/admin/cases`, `/admin/cases/{id}`, `/history`, `/verification`, `/admin/sync-errors`, `/admin/parcels`,
  `/admin/restrictions` → **403 PERMISSION_DENIED**.

**RLS.** Đăng nhập `psql` bằng `svc_transaction` (`rls.log`):

| Phiên | Số hồ sơ đọc được |
|---|---|
| Không đặt biến phiên | 0 |
| `system_admin`, `city_wide=on`, `can_view_case_content=off` | 0 (`case_state_history` cũng 0) |
| `system_admin` tự đặt `can_view_case_content=on` | 0 |
| cán bộ `verification_officer`, GL00001 | 3 |
| cán bộ GL00002 | 0 |
| `SET row_security = off` | `ERROR: query would be affected by row-level security policy for table "transaction_case"` |

### Tiêu chí 5 — QD-V1-01: lỗi đồng bộ theo phường, xã, audit và ghi mốc: **ĐẠT**

Dữ liệu giả lập của verifier, chỉ trong `v2r2`:
- thửa `GL-000201` thuộc GL00002;
- lỗi `e1001` (GL00001, thửa GL-000003 của dev seed);
- lỗi `e1002` (GL00002).

Cán bộ `receiving_officer` cộng vai trò có `parcel.sync.resolve` (`verification_officer`), phạm vi GL00001:
- `GET /admin/sync-errors` → 200, chỉ có `e1001` (GL00001).
- `GET .../e1002` → 404. `POST .../e1002/resolve` → 404.
- `POST .../e1001/resolve` → 200. Phản hồi có `anchor.status = pending`, mọi trường mã `null`, không có mã giả.
- Trong CSDL, `e1001` có `resolved|confirm_external|6fac9d5e-...|01a26ef3-1f04-7baa-b6c3-dc866e4451b7`; `e1002` còn `open`.
- `blockchain.audit_log` có `sync_error.resolve|GL00001|sync_error_resolution|batch`.
- Đọc qua API bằng chính cán bộ đó (`audit.read_own`):
  - `GET /admin/audit-logs?target_type=sync_error_queue` → `('sync_error.resolve', 'GL00001', 'anchored', 'confirmed', 'local_hash_chain', 'batch')`.
  - Với `target_id` của `e1002` → `[]`.

### Tiêu chí 6 — Build, test toàn bộ: **ĐẠT có ghi nhận** (G12: test tích hợp land-parcel chập chờn)

**Hợp đồng.** Mọi lệnh thoát 0:
- `python3 -I kiem-tra-ten.py` → `TONG SO DINH DANH CON LECH: 0`.
- `python3 -I kiem-tra-doi-chieu.py` → `Tong: 229 duong dan o openapi.yaml | chuong 07 nhac 205`, `TONG SO CHO CON LECH: 0`.
- `python3 -I contracts/events/kiem-tra-su-kien.py` → 50 tệp JSON, 47 sự kiện, `SẠCH`.
- `python3 -I contracts/proto/kiem-tra-enum.py` → `Enum Postgres trong db/: 86`, `Tep .proto: 12 | enum proto da doi chieu: 28`, `DAT`.
- `python3 -I kiem-tra-ghi-moc-tuc-thoi.py` → ba dòng `[KHOP]`, `KET QUA: SACH`.
- `buf lint` → thoát 0. `buf breaking --against '.git#branch=main,subdir=contracts/proto'` → thoát 0.
- `kiem-tra-openapi.py` → `TONG 229 duong dan, 251 thao tac`, `[SACH] contracts/openapi hop le, ban gop khop, dinh tuyen khop bang 1.9`.
- `bash db/gop-schema.sh` và `python3 contracts/openapi/gop-openapi.py` không làm đổi tệp nào (`git status --short specs/` rỗng).
- `make gen-events-check` → "Cấu hình sự kiện khớp hợp đồng.".
- `libs/go/scripts/gen-proto.sh --check` → "gen/proto khớp contracts/proto.".

**CSDL trống.** Container `v2r2-pg`:
- `nap-thu.sh` → "Đã nạp 51 tệp migration, không lỗi."
- `specs/kiem-thu-rang-buoc.sql` → `grep -c ERROR` cho 142.
- `.github/scripts/dem-loi-rang-buoc.py` → "Số dòng ERROR: 142; kỳ vọng 142 (nguồn: specs/kiem-thu-rang-buoc.md) Đạt."

**.NET** (tuần tự từng service; `dotnet build -c Release --no-incremental` rồi `dotnet test --no-build`). Mọi dự án
build "0 Warning(s) 0 Error(s)":

| Dự án | Kết quả test |
|---|---|
| libs/dotnet | Signing 92, Time 9, Grpc 3, Errors 66, Observability 21, DataScope 37, Outbox 38: đạt |
| identity | Unit 52, Integration 64: đạt |
| land-parcel | Unit 154 đạt; **Integration lượt đầu "Failed: 1, Passed: 61"** (G12) |
| transaction | Unit 337, Integration 83: đạt |
| pricing | Unit 52, Integration 53: đạt |
| document | Unit 155, Integration 92: đạt |

**Yêu cầu (c), test đơn vị document chạy lại.** Thêm 10 lượt
`dotnet test -c Release --no-build tests/Document.Unit.Tests`: cả 10 lượt
"Passed! - Failed: 0, Passed: 155". Tính cả lượt trong vòng chính là 11/11 lượt đạt, không bắt được lỗi chập chờn.

**Go.** `go build`, `go vet`, `go vet -tags integration` thoát 0; `gofmt -l` (bỏ `gen/`) cho 0 tệp; `go test -race` thoát 0:

| Module | Đơn vị | Tích hợp (`-race -tags integration`) |
|---|---|---|
| libs/go | ok 12 | ok 12, FAIL 0, 22 giây |
| blockchain | ok 16 | ok 17, FAIL 0, 43 giây |
| notification | ok 10 | ok 11, FAIL 0, 50 giây |
| integration-gateway | ok 15 | ok 16, FAIL 0, 49 giây |
| 7 mock (ca, ilis, sms, treasury, tsa, vneid, zalo) | mỗi module ok 1 | — |

**Web** (không đổi từ lần 1):
- `pnpm lint` → "✔ No ESLint warnings or errors".
- `pnpm typecheck` → 0.
- `pnpm test` → "Tests 256 passed (256)".
- `build:admin` 0, `build:citizen` 0, cả hai "✓ Compiled successfully".

**Hạ tầng:**
- `make smoke-v2` → 66 đạt, 0 lỗi, 2 chưa có. Một mục "chưa có" là reporting-service; mục còn lại báo sai (G13).
- `make gateway-route-test` → 476 đạt, 0 lỗi, 26 chưa có.
- `make keycloak-test` → 63/63 đạt (lượt chạy một mình). `make gateway-test` → `KẾT QUẢ: tất cả ĐẠT`. Xem mục 2b.

### 2b. `make keycloak-test`, `make gateway-test` và giới hạn đăng nhập cán bộ (20 yêu cầu mỗi 15 phút mỗi IP)

**`make keycloak-test COMPOSE_PROJECT=v2r2`**

| Lượt | Giờ UTC | Hoàn cảnh | Kết quả |
|---|---|---|---|
| 1 | 10:55:32 | Còn tài khoản tạm `smoke-v2-*` của verifier trong realm; cùng cửa sổ với các lượt đăng nhập trước đó | thoát 2: `[LỖI] không có tài khoản cán bộ cài sẵn (AC-069)` (tài khoản của verifier); `[LỖI] 5 lần sai TOTP thì tài khoản bị khoá ... 4:429/3/mở 5:429/3/mở` (429) |
| 2 | 11:10:45 | Verifier vô ý chạy hai bản song song | không tính |
| 3 | 11:26:00 | Đã xoá tài khoản tạm; chạy một mình ở đầu cửa sổ mới | thoát 0, **`Kết quả: 63/63 đạt`** |

Lượt 3 tốn 16 yêu cầu trên tuyến `keycloak-officers-login`, 0 lần 429. Trong cùng cửa sổ 15 phút, chỉ cần thêm
một lượt đăng nhập cán bộ khác (4 yêu cầu) là `keycloak-test` chạm 429 ở phép thử khoá TOTP (AC-035), như lượt 1.
Muốn kiểm lại thì chạy `keycloak-test` một mình, cách lượt đăng nhập cán bộ gần nhất hơn 15 phút.

**`make gateway-test COMPOSE_PROJECT=v2r2`** (11:26:38, cùng cửa sổ với lượt 3): thoát 0, `KẾT QUẢ: tất cả ĐẠT`.

**`make gateway-route-test`** (10:41:51): 476 đạt, 0 lỗi, 26 chưa có (reporting-service).

Lượt đăng nhập cán bộ trong tiêu chí 1, 5 và yêu cầu (b) có một lần chạm 429, lúc 10:40:04: lượt thứ 21 rơi vào cửa sổ
bắt đầu 10:25:43. Chạy lại lúc 10:41:34 thì đạt.

### Tiêu chí 7 — Mười hai ràng buộc cứng: **không thấy vi phạm**

1. Không có cấp huyện: `grep -rniE "quận|huyện|district"` trong `web/src`, `services`, `services-go`, `libs`, dev seed
   chỉ thấy test chặn và chú thích "không có cấp huyện". Không có trong chuỗi giao diện.
2. Danh mục hành chính có phiên bản: trigger chặn sửa `admin_unit` nằm trong bộ 142 ERROR; dev seed ghi rõ phải xoá volume để có `short_code`.
3. iLIS là nguồn gốc: lỗi lệch vào `sync_error_queue`, cán bộ quyết (tiêu chí 5); không tự hoà giải.
4. Chỉ VNeID: `grep -rn 'type="password"' web/src` không có; công dân đăng nhập qua VNeID giả lập.
5. Không có chức năng phán xử tranh chấp.
6. Ghi mốc không tắt được; sổ cái dừng thì chờ, không mã giả: tiêu chí 2.
7. Từ chối theo mẫu: CHECK `chk_csh_reject_no_free_text` trong bộ 142 ERROR. Trên Compose không thử được từ chối qua API vì L4.
8. Không có ô tải giấy tờ nhân thân: danh mục `document-types` không có CMND, căn cước, hộ khẩu.
9. `system_admin` không xem hồ sơ: tiêu chí 4, ở API và RLS.
10. Phạm vi theo phường, xã ở tầng truy vấn: tiêu chí 4 (RLS GL00001 3 hồ sơ, GL00002 0) và tiêu chí 5.
11. Chín service: tám service chạy; reporting-service thuộc Mốc 4.
12. Không áp dụng cho mã.

Kiểm thêm:
- Điều 55 đúng 4 khoản: `Article55.cs`; tin công khai `article55_passed_count: 4`; "Không bị hạn chế quyền" hiển thị
  tách riêng là "Kiểm bổ sung — không thuộc Điều 55".
- 72 giờ: `db/identity/migrations/V001__init.sql:76-78` đặt cứng `deadline_hours := 72`, `due_at := received_at + interval '72 hours'`; có trong bộ 142 ERROR.
- `rejected` và `returned` tách biệt trong enum `case_state`.
- Log không chứa dữ liệu cá nhân: nhật ký tám service sau toàn bộ lượt kiểm, `grep -c -E "999000000002|999000000001|Nguyễn Văn A|eyJhbGci"` cho 0 ở mọi service. Log là JSON một dòng (ví dụ transaction-service 619/621 dòng); G5 lần 1 đã hết.

### Tiêu chí 8 — Màn hình so artboard (`reports/screens/`)

Web và ảnh không đổi từ lần 1, nên bảng lệch của lần 1 vẫn đúng: VerifyCode 4 trường theo QT-VC8, Login chỉ VNeID,
OfficerVerify bỏ tệp CMND, thiếu huy hiệu "8 chờ xử lý", câu "tặng cho" ở SubmitTransaction.

Thêm ở lần này:

| Màn hình | Lệch so với artboard | Đánh giá |
|---|---|---|
| SubmitTransaction bước 5 (`T2.8/c09-buoc-5-ky-so-1440.png`) | Artboard có bước "Ký số và gửi" gửi được hồ sơ; bản dựng chỉ có thông báo "chưa mở", không nút gửi | Chặn, L5 |
| Chi tiết tin rao bán trên stack thật (`web-tin-rao.png`) | Tiêu đề "undefined — 100 m²" | G14 |
| Tra mã xác minh trên stack thật (`web-tra-ma-that.png`) | Khớp tiêu chí 3; 4 trường theo QT-VC8 | Đạt |

### Yêu cầu (b) — 401 ở `/admin/document-types`, `/admin/audit-logs`, `/admin/anchors`, `/admin/ledger/status`: **không còn 401 với cán bộ có vai trò thật**

| Cán bộ | document-types | audit-logs | anchors | ledger/status |
|---|---|---|---|---|
| `unit_leader` GL00001 (có `audit.read`) | 403 PERMISSION_DENIED | 200 | 200 | 200 |
| `system_admin` city | 200 | 200 | 200 | 200 |

`unit_leader` bị 403 ở `/admin/document-types` vì mã quyền của endpoint này chưa chốt
(`CẦN CHỐT: T2.5-DOCTYPE-PERMISSION`, `services/document/src/Document.Application/Actors.cs:19`). Đây là 403 có chủ
đích, không phải 401. 401 mà T2.18 ghi nhận là do cán bộ tạm không có vai trò.

---

## 3. Ghi nhận không chặn (G), theo task

Đã hết từ lần 1:
- **G1:** tập ghi mốc tức thời một nguồn, 4 loại, có script kiểm.
- **G3:** thửa có tờ bản đồ `A12` → `422 PARCEL_NOT_TRADABLE`, `issue = case_code_map_sheet_unsupported` (`e2e-g3.log`, dữ liệu giả lập thửa GL-000301).
- **G4:** `actor_role_code` theo AC-060.
- **G5:** log JSON ra stdout, không lộ dữ liệu cá nhân.
- **G6:** dev seed tạo được hồ sơ; nhưng chưa chạy hết luồng, xem L4.
- **G9:** pricing `/healthz`.

Còn hoặc mới:

- **G2 (transaction T2.6, còn một phần):** chữ ký đã được kiểm thật (QT-SIG). Phiếu tiếp nhận vẫn không sinh:
  `GET /cases/{id}/intake-receipt` → `404 not_generated` sau `received`. `/receive` chưa có khối `signature` trong đặc tả.
- **G7 (infra/gateway T2.18, còn một phần):** giới hạn đã hẹp về trang đăng nhập và `login-actions`. Tuy vậy:
  - Mỗi lượt đăng nhập cán bộ tốn 4 yêu cầu đếm (GET auth, POST authenticate, GET và POST required-action).
  - Với 20 yêu cầu mỗi 15 phút theo băm IP, một IP chỉ đăng nhập được 5 lượt trong 15 phút. Ở cơ quan dùng
    chung IP NAT, đây là trần cho cả cơ quan.
  - Tái hiện: `docker logs v2r2-gateway-admin-1 | grep keycloak-officers-login` → lượt thứ 21 lúc 10:40:04 trả
    `GET /realms/officers/login-actions/required-action 429`.
  - Đề xuất: đưa vào `CC-130` hoặc `T2.1-RL-KEY` để chủ đầu tư quyết ngưỡng. Xem thêm mục 2b về `keycloak-test`.
- **G8 (blockchain, đã biết):** TSA dừng thì `audit_log` chờ theo; chờ hợp đồng.
- **G10 (web, đã biết):** huy hiệu "8 chờ xử lý"; câu "tặng cho".
- **G11 (docs/13 bảng 13.14, contract-owner):** lạc hậu so với `moc-2`.
  - Dòng T2.18 còn ghi "Đang làm" (`docs/13-ke-hoach-thuc-thi.md:326`).
  - Dòng T2.C10 còn ghi "Chờ hợp nhất vào `moc-2`" (`:327`).
  - Không có dòng nào cho T2.6f, T2.3e, T2.5f.
  - Tái hiện: `grep -n "T2.18\|T2.C10\|T2.6f\|T2.3e\|T2.5f" docs/13-ke-hoach-thuc-thi.md`.
- **G12 (land-parcel T2.7, test tích hợp chập chờn):** 7 trong 16 lượt `LandParcel.IntegrationTests` có 1 hoặc 2 test
  hỏng. Các lượt hỏng lần lượt là: lượt đầu; 2 trong 3 lượt chạy lại liền sau; lượt 5, 6, 7 và 11 trong 8 lượt sau đó.
  - Test hỏng đổi theo lượt:
    - `RestrictionApiTests.Create_restricts_parcel_in_one_transaction_with_audit_anchor_and_event_then_release_restores`;
    - `SyncResolutionTests.Confirm_external_owner_mismatch_updates_owners_from_ilis_unlocks_and_is_applied_once`;
    - `SyncResolutionTests.Select_admin_unit_outside_candidates_changes_nothing_and_needs_review`;
    - `SyncErrorTests.Mismatch_event_over_kafka_locks_parcel_writes_audit_and_parcel_locked_via_outbox`.
  - Thông điệp cùng một dạng: `restriction.created: /event_id: All values fail against the false schema; /occurred_at: ...`
    (hoặc `parcel.unlocked: ...`).
  - Nghi do `EventSchemas.AssertValid` (`services/land-parcel/tests/LandParcel.IntegrationTests/EventSupport.cs:58-74`)
    dùng chung các đối tượng `JsonSchema` của `Lazy` giữa các test chạy song song, mỗi lần lại đăng ký vào registry mới.
    Lỗi ở test, không thấy ở sản phẩm.
  - Tái hiện: `cd services/land-parcel && for i in $(seq 8); do dotnet test -c Release --no-build tests/LandParcel.IntegrationTests | grep -E "^(Passed|Failed)!"; done`.
- **G13 (infra/compose T2.18):** `make smoke-v2` vẫn in `[CHƯA CÓ] tra ra một mã thật — blockchain-service dùng
  verify.Unassigned: chưa có nguồn mã (CẦN CHỐT: CC-103)` (`infra/compose/scripts/smoke-v2.py:203`), trong khi mã thật
  đã có từ T2.3e. Smoke chưa kiểm mã thật, cũng chưa kiểm duyệt có chữ ký (L4).
- **G14 (web T1.10b):** `ListingCard.tsx:12` dựng tiêu đề `${l.land_type.name} — ...` khi `land_type` có mặt.
  `transaction-service` trả `land_type: {"code": "ODT"}` không có `name`; hợp đồng `LandTypeRef` cho phép điều này
  (CC-136) và ghi "client hiển thị tên từ GET /land-types theo code". Kết quả: chi tiết tin rao bán trên stack thật
  hiện "undefined — 100 m²".
  Tái hiện: `curl -s http://localhost:15485/api/v1/listings/<id>` rồi mở `/tin/<id>` không MSW (ảnh `web-tin-rao-top.png`).
- **Đã biết, không chặn:**
  - .NET chưa đọc IP thật sau gateway: `audit-logs` ghi `client_ip 172.19.0.13`.
  - reporting-service thuộc Mốc 4.
  - QD-AOT-01.
  - CC-103, CC-189, CC-190 đang áp đề xuất mặc định.

## 4. Cần sửa hợp đồng

1. **`CC-169` (đường lấy `signature_id`) và `CC-189`:** không có thì web không nộp, không duyệt được (L5). Cần chốt,
   hoặc áp đề xuất mặc định (endpoint ký từ xa qua `document-service`), hoặc QD dời tiêu chí.
2. **`T2.5b-SIGNER-BINDING`:** cách gắn chứng thư với `officer.id`. Cần một cách dùng được trên Compose (L4), không
   phụ thuộc tên biến môi trường có dấu `-`.
3. **`T2.5-DOCTYPE-PERMISSION`:** mã quyền của `GET /admin/document-types`. Hiện chỉ `system_admin` đọc được.
4. **Ngưỡng đăng nhập cán bộ theo IP** (G7, `CC-130`, `T2.1-RL-KEY`): 20 yêu cầu mỗi 15 phút bằng 5 lượt đăng nhập mỗi IP.

## 5. CẦN CHỐT gặp phải

- `CC-169`, `T2.9-SIGNER`: hình thức ký và đường lấy `signature_id` (L5).
- `CC-189`: chữ ký công dân khi nộp; chứng thư chưa gắn với công dân (`signer_binding = not_checked_cc189`).
- `T2.5b-SIGNER-BINDING`: gắn chứng thư cán bộ (L4).
- `T2.5-DOCTYPE-PERMISSION`.
- `CC-103`: đang áp đề xuất mặc định, mã 22 ký tự base64url.
- `CC-104`: khai báo vùng giá ở Compose.
- `CC-136`: tên loại đất ở service khác (G14).
- `CC-130`, `T2.1-RL-KEY`.
- `CC-190`, `T2.6-MAP-SHEET-FORMAT`.
- `CC-150`: khoá tổ chức ký quyết định.

## 6. Ghi chú vận hành

- Dữ liệu giả lập verifier nạp chỉ nằm trong CSDL dự án `v2r2`:
  - thửa GL-000201 (GL00002), thửa GL-000301 (tờ `A12`) cùng giấy chứng nhận và chủ sử dụng;
  - hai lỗi đồng bộ `e1001`, `e1002`;
  - các bản ghi `identity.officer` tạm.
- Tệp override `SignerBindings` nằm ngoài kho.
- Tài khoản Keycloak tạm `smoke-v2-*` đã xoá trước khi chạy `keycloak-test` (lượt đầu `keycloak-test` báo LỖI AC-069
  vì các tài khoản tạm của verifier còn lại; đây là lỗi của verifier, không phải của sản phẩm).
- Dọn: `make down-v2 COMPOSE_PROJECT=v2r2` (xoá volume), `docker rm -f v2r2-pg`; testcontainers của test tích hợp tự
  dọn. Không chạm container của dự án khác.
- Không sửa tệp nào trong kho ngoài `reports/V2-lan-2.md`. Thư mục build `web/.next-admin`, `web/.next-citizen` và
  `bin/`, `obj/` của .NET do lệnh build sinh, đã có trong `.gitignore`.
