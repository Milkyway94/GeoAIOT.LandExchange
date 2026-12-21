# 13. Kế hoạch thực thi bằng subagent

Chương này trả lời câu hỏi: Claude Code chia việc xây dựng hệ thống thành những task nào, task nào chạy song song được, giao cho subagent nào, và mỗi mốc kết thúc khi nào. Người đọc là phiên Claude Code điều phối (gọi là **điều phối viên**) và kiến trúc trưởng duyệt kế hoạch. Chương này chỉ chia việc; nội dung nghiệp vụ, dữ liệu, API nằm ở các chương 01–12.

## 13.1. Nguồn chuẩn và thứ tự ưu tiên

| Chủ đề | Nguồn chuẩn | Ghi chú |
|---|---|---|
| Techstack, phân rã service, ngôn ngữ từng service, giao tiếp nội bộ | Tài liệu **"Thiết kế Kiến trúc & Technical Design — Sàn giao dịch Đất đai"** của chủ đầu tư (bản 05/12/2026, claude.ai/artifact/7rcdsCuHFPzyhm2885hPMo) | Chủ đầu tư xác nhận ngày 10/12/2026. Thắng mọi chỗ khác trong bộ tài liệu này khi nói khác |
| Sổ cái ba lớp, lộ trình hybrid | Chương 09 mục 9.6, `ADR-005` | Khớp bản Technical Design mục 1.3 và 9.4 |
| Nghiệp vụ, pháp lý | Chương 01, 03 | |
| Enum, bảng, ràng buộc dữ liệu | `db/<schema>/migrations/` (từ task T0.7), cùng chương 03 | `specs/schema.sql` là bản gộp sinh bằng `db/gop-schema.sh`, không sửa tay. Mốc 0 tách lược đồ theo service nhưng giữ nguyên mọi enum và ràng buộc |
| Đặc tả API công khai và quản trị | `contracts/openapi/` (từ task T0.7), cùng chương 04 | `specs/openapi.yaml` là bản gộp sinh bằng `contracts/openapi/gop-openapi.py`, không sửa tay; `contracts/openapi/kiem-tra-openapi.py` kiểm hai bên khớp |
| Giao diện | 58 artboard trong `design/`, chương 08 | Hệ thiết kế chuẩn, không dùng bản `CTLAND` |

Chương 02, chương 10 và `README.md` đã đổi stack theo bảng 13.3 ở task `T0.1` (hợp nhất vào nhánh `moc-0`). Gặp chỗ nào còn nói khác bảng 13.3 thì bảng 13.3 thắng.

## 13.2. Quyết định phải có trước khi đóng Mốc 0

Bản Technical Design và bộ tài liệu này khác nhau ở các điểm dưới đây. Subagent **không được tự chọn**. Điều phối viên hỏi chủ đầu tư, ghi kết quả vào bảng này, rồi mới giao `T0.2`, `T0.3`.

| Mã | Điểm khác | Technical Design | Bộ tài liệu | Ảnh hưởng tới task |
|---|---|---|---|---|
| D-01 | Vai trò | 6 vai trò: Citizen, Broker, LandOfficer, ProvinceAdmin, SystemAdmin, Auditor | 4 vai trò cán bộ (`receiving_officer`, `verification_officer`, `unit_leader`, `system_admin`) + công dân, đại diện tổ chức, cán bộ thống kê; 90 mã quyền | T0.2, T0.3, T2.1, T2.2 |
| D-02 | Máy trạng thái hồ sơ | 8 trạng thái Draft → Submitted → LegalVerified → Published → Reserved → Contracted → Registered → Completed | Enum trong `schema.sql`, có `verifying`, `awaiting_supplement`, `contract_signing`, phân biệt `rejected` và `returned` | T0.3, T2.6 |
| D-03 | Cách tách cơ sở dữ liệu | Database-per-service tuyệt đối | `ADR-001`: `transaction` và `land_parcel` dùng chung lược đồ để giữ ma trận tương thích 25 cặp ở tầng CSDL | T0.3, T2.6, T2.7 |
| D-04 | Thư viện Besu | Mục 2.3 ghi `BesuAdapter` dùng Web3j (Java), nhưng blockchain-service viết bằng Go và mục 1.3 ghi go-ethereum | — | T5.3. Đề xuất: go-ethereum |
| D-05 | Pricing "+ Python" (mô hình ML) | Có | QĐ-2: AI ngoài phạm vi giai đoạn 1, chỉ hiện "đang phát triển" | T1.8. Đề xuất: không có Python ở giai đoạn 1 |
| D-06 | Chu kỳ gom Merkle | Mỗi 100 khối | Mỗi 10 phút (`anchor_batch_interval_seconds = 600`) | T2.3 |
| D-07 | Số liệu số hoá | 59% (704 nghìn / 1,19 triệu thửa) | 55,09% (3.218.470 / 5.842.160) | Dữ liệu mẫu, màn hình tổng quan. Có thể là số trước và sau hợp nhất ba tỉnh |
| D-08 | Keycloak và VNeID | Keycloak là IdP | Công dân chỉ đăng nhập VNeID; cán bộ dùng Keycloak tự host (chủ đầu tư chốt 10/12/2026) | T2.1: realm công dân chỉ có VNeID làm IdP môi giới, không có form mật khẩu |

**Kết quả đã có (ghi ngày 10/12/2026, người chịu trách nhiệm dự án trả lời thay chủ đầu tư):**

| Mã | Kết quả | Loại |
|---|---|---|
| D-01 | Theo bộ tài liệu: 4 vai trò cán bộ (`receiving_officer`, `verification_officer`, `unit_leader`, `system_admin`) + công dân, đại diện tổ chức, cán bộ thống kê; 90 mã quyền. Không dùng Broker, ProvinceAdmin, Auditor của bản Technical Design | Quyết định |
| D-02 | Theo bộ tài liệu: giữ nguyên enum `case_state` và bảng chuyển trạng thái chương 01 mục 3.2. Tám trạng thái của bản Technical Design không đưa vào CSDL | Quyết định |
| D-03 | Theo `ADR-001`: `transaction` và `land_parcel` dùng chung lược đồ để giữ ma trận tương thích ở tầng CSDL; các service còn lại database-per-service | Quyết định |
| D-04 | go-ethereum | Đề xuất, chờ xác nhận |
| D-05 | Không có Python ở giai đoạn 1 | Đề xuất, chờ xác nhận |
| D-06 | `anchor_batch_interval_seconds = 600` | Đề xuất, chờ xác nhận |
| D-07 | Chưa có kết quả | `[CẦN CHỐT]` — chủ đầu tư |
| D-08 | Cán bộ đăng nhập Keycloak tự host; công dân chỉ VNeID qua Keycloak làm IdP môi giới (chủ đầu tư chốt 10/12/2026). Thay phần mật khẩu lưu trong CSDL sàn của QĐ-4 | Quyết định |

**Quyết định của người điều hành dự án trong Mốc 1** (không phải bản chốt của chủ đầu tư; ghi ở task T1.C5, `QD-V1-01` ghi ở T1.C9):

| Mã | Ngày | Quyết định | Căn cứ | Loại |
|---|---|---|---|---|
| `QD-COC-01` | 10/12/2026 | Khi hồ sơ chuyển `suspended` vì bất kỳ lý do nào (văn bản ngăn chặn, tranh chấp đang thụ lý, lệch dữ liệu với iLIS), hệ thống **không tự hoàn trả cọc**: tiền giữ nguyên tại Kho bạc, không tự sinh `escrow_movement` loại `refund_out`. Xử lý tiền cọc sau tạm dừng theo `CC-121`, `CC-30` (Văn phòng Đăng ký đất đai chốt). Thay quy tắc cũ "giao dịch dừng do tranh chấp hoặc ngăn chặn: hoàn trả nguyên vẹn" ở chương 01 (`BR-032`, `BR-043`, bảng mục 3.2), chương 03 mục 8.4, chương 05 mục 5.5 và 5.10, chương 02 mục 5 (`QT-13`). Chương 04 mục 3 (`/suspend`, QT-F12) và chương 11 đã sửa theo ở T1.C7 | CLAUDE.md ràng buộc 5: sàn không phán quyết tranh chấp, tiền cọc tranh chấp giữ nguyên tại Kho bạc đến khi hai bên thoả thuận hoặc có phán quyết của toà | Quyết định của người điều hành dự án. Quy tắc cũ ở chương 05 mục 5.5 ghi "giữ đúng thiết kế"; nếu đó là quyết định của chủ đầu tư thì chủ đầu tư xác nhận lại qua `CC-121` |
| `QD-AOT-01` | 10/12/2026 | Tạm thời các service .NET publish runtime thường (JIT, image `aspnet:10.0`, chạy non-root), không NativeAOT; thư viện dùng chung và tầng Domain, Application vẫn bật phân tích AOT | Bản phát hành NativeAOT của `pricing-service` (T1.8) không biên dịch được vì EF Core 10, Npgsql.EntityFrameworkCore.PostgreSQL, Confluent.Kafka còn cảnh báo cắt tỉa và AOT (lỗi nguyên văn ở `CC-126`) | Quyết định tạm của người điều hành dự án, **chờ chủ đầu tư quyết lại** (`CC-126`). Bảng 13.3 vẫn ghi NativeAOT theo bản Technical Design |
| `QD-V1-01` | 12/12/2026 | Tiêu chí Giai đoạn 1 "cán bộ xử lý được hàng đợi lỗi đồng bộ" (chương 11 mục 11.4) **nghiệm thu ở V2**, không ở V1. Nội dung tiêu chí giữ nguyên. Việc làm giao ở T2.10 và T2.11 (mục 13.8), V2 kiểm | V1 lần 1 (`reports/V1.md`, lỗi L2): `integration-gateway` chưa có tuyến quản trị `/admin/sync-errors`, `/admin/sync-jobs`, chưa có màn hàng đợi. Xử lý hàng đợi cần cán bộ đăng nhập (T2.1), quyền `parcel.sync.resolve` (chương 06 mục 2.2) và lọc phạm vi phường xã (ràng buộc 10), đều thuộc Mốc 2 | Quyết định của người điều hành dự án (người dùng chốt 12/12/2026), không phải quyết định của chủ đầu tư. Chỉ dời thời điểm nghiệm thu, không đổi tiêu chí giai đoạn |


**Quyết định của người điều hành dự án trong Mốc 2** (không phải bản chốt của chủ đầu tư; ghi ở task T2.C1):

| Mã | Ngày | Quyết định | Căn cứ | Loại |
|---|---|---|---|---|
| `QD-TEMP-01` | 12/12/2026 | Thu quyền `TEMP` (tạo bảng tạm, hàm tạm) của `PUBLIC` trên cơ sở dữ liệu của sàn; chỉ cấp lại cho vai trò thật sự cần. Hiện không service nào dùng bảng tạm nên không cấp cho ai. Hiện thực: `db/common/migrations/V004__temp_privilege.sql`, phép thử T41(d) viết lại và T42 (`specs/kiem-thu-rang-buoc.sql`), số `ERROR` kỳ vọng 77 | Đề xuất "làm cứng thêm" của task T1.C8 (`db/README.md` mục "Thay đổi ở T1.C8"): mặc định mọi tài khoản tạo được hàm tạm plpgsql để rò rỉ giá trị qua điều kiện của view công khai. Thu `TEMP` bớt đường này, không thay `security_barrier` | Quyết định của người điều hành dự án (người dùng đồng ý 12/12/2026), không phải quyết định của chủ đầu tư |

Ghi `audit_log` khi tách lược đồ (quyết định 10/12/2026, người chịu trách nhiệm dự án): service nghiệp vụ ghi bản ghi kiểm toán vào `outbox_event` **trong cùng giao dịch** với hành động; `blockchain-service` tiêu thụ sự kiện và ghi `blockchain.audit_log` cùng chuỗi băm. Không cấp quyền ghi chéo schema, không mỗi service một `audit_log`. Task sửa hợp đồng sau đợt 0b cập nhật NT-4 chương 02, `ADR-009`, chương 03 và 09 theo quyết định này.

Vai trò `statistics_officer` (cán bộ thống kê): D-01 không trả lời phạm vi quyền và việc nạp dòng `role`; để sau Mốc 0, giữ `[CẦN CHỐT]` ở chương 03 mục 5.4 và chương 06 mục 1.3.

## 13.3. Stack và phân công ngôn ngữ (theo bản Technical Design)

Từ 21/12/2026 frontend web tách sang repo `Milkyway94/GeoAIOT.LandExchange.Frontend`; các đường dẫn `web/...` trong tài liệu (bảng stack, bảng subagent, bảng task) tương ứng gốc repo frontend (bỏ tiền tố `web/`). Gốc repo frontend gồm `src/`, `public/`, `tests/`, `scripts/`, ảnh chụp `contracts/openapi/`, `Dockerfile` (build arg `PORTAL` cho `citizen-web`/`admin-web`), `.dockerignore`, CI và `README`; monorepo giữ backend, `contracts/`, `db/`, `infra/`, `docs/`, `mobile/`.

| Thành phần | Công nghệ | Thư mục |
|---|---|---|
| `identity-service`, `land-parcel-service`, `transaction-service`, `pricing-service`, `reporting-service`, `document-service` | .NET 10, C# 14, NativeAOT, EF Core 10, CQRS | `services/<tên>/` |
| `blockchain-service`, `notification-service`, `integration-gateway` | Go, go-ethereum | `services-go/<tên>/` |
| Giao tiếp nội bộ | gRPC, `.proto` dùng chung | `contracts/proto/` |
| Sự kiện | Kafka 3.7 (sự kiện, CDC Debezium); RabbitMQ (tác vụ nền, gửi thông báo) | `contracts/events/` |
| API công khai | Kong hoặc APISIX, OpenAPI tách theo service | `contracts/openapi/`, `infra/gateway/` |
| Dữ liệu | PostgreSQL 16 + PostGIS + Patroni, Redis 7, Elasticsearch 8, MinIO, ClickHouse 24 | `db/<schema>/migrations/` |
| Xác thực | Keycloak tự host; VNeID là IdP môi giới cho công dân | `infra/keycloak/` |
| Web | React 18 + Next.js 14 | repo `Milkyway94/GeoAIOT.LandExchange.Frontend` (tách 21/12/2026) |
| Di động | React Native | `mobile/` |
| Sổ cái | Lớp 1 PostgreSQL; lớp 2 Besu IBFT 2.0 + Solidity; lớp 3 NDAChain | `contracts/solidity/`, `infra/besu/` |
| Triển khai | Kubernetes, Helm, ArgoCD, GitHub Actions, Harbor | `infra/helm/`, `infra/argocd/`, `.github/` |

## 13.4. Luật chạy song song

1. **Một đường dẫn, một chủ.** Mỗi task ghi rõ thư mục nó sở hữu. Hai task cùng đợt không bao giờ sở hữu chung một đường dẫn. Task chỉ sửa trong thư mục của mình.
2. **Hợp đồng chỉ một chủ.** `contracts/`, `db/`, `specs/`, `docs/` chỉ subagent `contract-owner` được sửa. Subagent khác thấy hợp đồng thiếu hay sai thì dừng, ghi vào báo cáo mục "Cần sửa hợp đồng", không tự sửa.
3. **Mỗi task một worktree, một nhánh** `m<mốc>/<mã task>`. Điều phối viên gọi Agent với `isolation: "worktree"`.
4. **Một service, một subagent trong một đợt.** Nhiều việc trong cùng service thì xếp nối tiếp trong cùng task hoặc sang đợt sau.
5. **Đợt kết thúc bằng `verifier`.** Chỉ hợp nhất các nhánh vào nhánh mốc khi `verifier` báo đạt. Không đạt thì giao lại đúng task lỗi, không chạy lại cả đợt.
6. **Gọi ra ngoài luôn qua giả lập.** iLIS, VNeID, Cổng DVCQG, Kho bạc, Thuế, công chứng, CA, TSA, Zalo, SMS: mỗi thứ có server giả lập trong `infra/mocks/` dựng đúng theo chương 05. Không gọi hệ thống thật.
7. **Báo cáo bằng số đo, không ước lượng.** Mỗi báo cáo dán lệnh và kết quả lệnh (build, test, lint, đếm).
8. **Không tự quyết điểm chưa chốt.** Gặp `[CẦN CHỐT]` hay điểm trong bảng 13.2 chưa có kết quả thì dùng giá trị mặc định ghi trong tài liệu nếu có, đánh dấu `// CẦN CHỐT: <mã>` trong code, và ghi vào báo cáo.

## 13.5. Subagent

Định nghĩa nằm ở `.claude/agents/`.

| Subagent | Làm gì | Được sửa |
|---|---|---|
| `contract-owner` | Tài liệu, lược đồ, migration, `.proto`, OpenAPI, schema sự kiện, Solidity | `docs/`, `specs/`, `contracts/`, `db/` |
| `dotnet-service` | Một service .NET 10 | `services/<tên>/` của task |
| `go-service` | Một service Go | `services-go/<tên>/` của task |
| `web-frontend` | Màn hình Next.js theo artboard | repo `Milkyway94/GeoAIOT.LandExchange.Frontend` (phần task giao; trước là `web/`) |
| `mobile-app` | Ứng dụng React Native | `mobile/` |
| `platform-infra` | Compose, giả lập, gateway, Keycloak, Helm, ArgoCD, CI, Besu | `infra/`, `.github/`, `libs/` |
| `verifier` | Chạy build, test, đối chiếu hợp đồng, nghiệm thu đợt | Chỉ `reports/` |

## 13.6. Mốc 0 — Hợp đồng và đồng bộ tài liệu

Mục tiêu: mọi subagent về sau có hợp đồng đúng stack để code song song mà không đụng nhau. Không có code service ở mốc này.

**Đợt 0a — song song**

| Task | Subagent | Sở hữu | Việc | Nghiệm thu |
|---|---|---|---|---|
| T0.1 | `contract-owner` | `docs/02-kien-truc.md`, `docs/10-phi-chuc-nang.md`, `README.md` | Đổi stack theo bảng 13.3: bảng service và ngôn ngữ, cây mã nguồn mục 7, mục 8 stack, `ADR-006` thêm gRPC cho gọi đồng bộ giữa service, thêm Elasticsearch và Keycloak. Giữ cách tách "bản chốt" và "đề xuất" | `grep -c "NestJS\|Spring Boot"` = 0 ngoài phần lịch sử thay đổi |
| T0.2 | `contract-owner` | `docs/06-phan-quyen.md`, `docs/09-bao-mat.md` | Đổi xác thực cán bộ sang Keycloak tự host (realm cán bộ, 2FA, dải IP); công dân vẫn chỉ VNeID qua Keycloak làm môi giới; áp kết quả D-01 vào ma trận quyền | Hai chương không còn nhắc Argon2id lưu trong CSDL sàn như cơ chế chính; `kiem-tra-ten.py` = 0 |
| T0.3 | `contract-owner` | `db/`, `specs/schema.sql` | Tách `schema.sql` thành 8 schema theo bản Technical Design mục 3.1 (`identity`, `land_parcel`, `transaction`, `pricing`, `blockchain`, `document`, `notification`, `reporting`), mỗi schema một thư mục migration `V001__init.sql`. Khoá ngoại xuyên schema đổi thành cột tham chiếu + đồng bộ qua sự kiện, trừ chỗ D-03 cho phép. Giữ nguyên mọi enum, CHECK, trigger | Nạp đủ 8 migration trên PostgreSQL 16 + PostGIS thật, 0 lỗi; `specs/kiem-thu-rang-buoc.sql` vẫn đạt; số enum và giá trị enum không đổi |
| T0.4 | `contract-owner` | `contracts/events/` | Schema JSON cho mọi sự kiện ở chương 04 mục sự kiện: topic Kafka, khoá phân vùng, phiên bản; hàng đợi RabbitMQ và dead letter | Mỗi sự kiện ở chương 04 có đúng một schema; kiểm bằng script |

**Đợt 0b — sau 0a**

| Task | Subagent | Sở hữu | Việc | Nghiệm thu |
|---|---|---|---|---|
| T0.5 | `contract-owner` | `contracts/proto/` | `.proto` cho mọi lời gọi đồng bộ giữa service: `AnchorService` (theo bản Technical Design mục 9.4), tra thửa, giá tham chiếu, liên kết giấy tờ, kiểm phạm vi dữ liệu. `buf.yaml` | `buf lint` sạch |
| T0.6 | `contract-owner` | `contracts/openapi/` | Tách `specs/openapi.yaml` thành một tệp cho mỗi service, khớp bảng định tuyến chương 04 mục 1.9 | Mỗi tệp hợp lệ OpenAPI 3.1; tổng đường dẫn bằng 219; không trùng. *Ghi chú: T0.6 nghiệm thu với 219 đường dẫn; sau T0.7 còn 212 vì bỏ 7 đường dẫn `/admin/auth/*` theo D-08 (cán bộ đăng nhập trên trang Keycloak)* |

**Đợt 0b' — sửa hợp đồng sau 0b**

| Task | Subagent | Sở hữu | Việc | Nghiệm thu |
|---|---|---|---|---|
| T0.7 | `contract-owner` | `db/`, `specs/`, `contracts/openapi/`, `contracts/events/`, `docs/02`–`07`, `docs/09`, `docs/12`, `docs/13` | Áp D-08 vào lược đồ `identity` (bỏ cột và bảng mật khẩu, mã dự phòng của cán bộ; `chk_officer_credential` buộc `external_id`); `outbox_event` cho mọi service phát sự kiện, ghi `audit_log` qua outbox (mục 13.2); `contracts/openapi/` thành nguồn chuẩn, `specs/openapi.yaml` thành bản gộp sinh tự động; sự kiện nghiệp vụ đi Kafka | Nạp `db/` 0 lỗi; 21 phép thử ràng buộc đạt; 85 enum, 379 giá trị, 100 bảng; OpenAPI 212 đường dẫn, bản gộp khớp; ba script đối chiếu thoát 0 |

**Đợt 0c:** `verifier` chạy V0 — nạp lược đồ, `buf lint`, kiểm OpenAPI, hai script đối chiếu, so số enum. Lần 1 (10/12/2026, `reports/V0.md`): **không đạt**, lỗi L1 (luật cứng 6, khoá cấu hình bật tắt ghi mốc đặt được `false` ở CSDL), L2 (còn ghi `specs/` là nguồn chuẩn, số cũ), L3 (`docs/11` còn mô tả mật khẩu cán bộ lưu trong CSDL sàn), L4 (ghi nhận nhỏ).

**Đợt 0c' — sửa lỗi nghiệm thu V0, rồi chạy lại V0**

| Task | Subagent | Sở hữu | Việc | Nghiệm thu |
|---|---|---|---|---|
| T0.8 | `contract-owner` | `db/`, `specs/`, `contracts/openapi/`, `contracts/events/`, `docs/`, `README.md` | L1: bỏ khoá cấu hình bật tắt ghi mốc; trigger CSDL giữ `anchor_immediate` đủ ba loại quyết định pháp lý, chặn xoá dòng `system_setting`, chặn chuyển `is_editable` từ `false` sang `true`. L2: sửa chỗ ghi `specs/` là nguồn chuẩn và số cũ. L3: `docs/11` theo D-08; ranh giới Kafka và RabbitMQ (`ADR-006`). L4: trigger CSDL chặn sửa trực tiếp và xoá `admin_unit` (ràng buộc 2); phép thử không phụ thuộc ngày chạy | Nạp `db/` 0 lỗi; 27 phép thử ràng buộc đạt (thêm T22–T27); lệnh tái hiện L1 ở `reports/V0.md` bị chặn hoặc không áp dụng; `grep` tên khoá cũ trong `db/ docs/ contracts/ specs/ README.md` không còn dòng nào khai báo khoá (chỉ còn lời kể lịch sử và ca thử âm); ba script đối chiếu và `kiem-tra-enum.py` thoát 0; OpenAPI vẫn 212 đường dẫn |

Sau T0.8, `verifier` chạy lại V0 trên nhánh `moc-0`.

## 13.7. Mốc 1 — Giai đoạn 1: nền dữ liệu và tra cứu công khai

Module chương 11: M-01, M-02, M-05, M-07, một phần M-17.

**Đợt 1a — song song (nền)**

| Task | Subagent | Sở hữu | Việc |
|---|---|---|---|
| T1.1 | `platform-infra` | `infra/compose/`, `infra/mocks/ilis/`, `Makefile` | Docker Compose đủ hạ tầng bảng 13.3 cho máy phát triển; giả lập iLIS theo chương 05 |
| T1.2 | `platform-infra` | `libs/dotnet/` | Building blocks .NET: outbox, mã lỗi chương 04 mục 1.5, bộ lọc phạm vi dữ liệu, OpenTelemetry, client gRPC sinh từ `contracts/proto` |
| T1.3 | `platform-infra` | `libs/go/` | Building blocks Go: cấu hình, log, OpenTelemetry, Kafka, RabbitMQ, server gRPC |
| T1.4 | `platform-infra` | `.github/` | CI: build và test .NET, Go; `buf breaking`; nạp migration trên PostgreSQL thật (CI web ở repo `GeoAIOT.LandExchange.Frontend`) |
| T1.5 | `web-frontend` | `web/` (khung, `web/src/design/`) | Khung Next.js 14; token và class từ chương 08; bố cục cổng công dân và cổng quản trị; client sinh từ OpenAPI; giả lập API bằng MSW |

**Đợt 1b — song song (nghiệp vụ), sau 1a**

| Task | Subagent | Sở hữu | Việc | Màn hình |
|---|---|---|---|---|
| T1.6 | `dotnet-service` | `services/land-parcel/` | Danh mục hành chính theo phiên bản (103 phường xã, chuyển đổi địa chỉ cũ); mô hình đọc thửa đất; truy vấn PostGIS; đánh chỉ mục Elasticsearch | — |
| T1.7 | `go-service` | `services-go/integration-gateway/` | Adapter iLIS, đồng bộ theo lô và theo sự kiện, đẩy Kafka; mã lỗi đồng bộ dạng `e_addr_unresolved` | — |
| T1.8 | `dotnet-service` | `services/pricing/` | Bảng giá đất và hệ số K theo kỳ, giá tham chiếu một thửa. Không có mô hình ML (D-05) | — |
| T1.9 | `platform-infra` | `infra/geo-tile/`, `infra/gateway/` | pg_tileserv và hàm MVT cho lớp thửa, ranh giới 103 phường xã, quy hoạch; cấu hình gateway cho tuyến công khai và giới hạn tần suất | — |
| T1.10 | `web-frontend` | `web/src/app/(public)/` | Trang công khai | Main, Search, MapSearch, LandPriceLookup, PropertyDetail, Guide, Legal, News |

**Đợt 1c:** `verifier` chạy V1 — `make up`, nạp dữ liệu mẫu, kiểm tiêu chí Giai đoạn 1 ở chương 11 mục 11.4, so từng màn với artboard. Riêng tiêu chí "cán bộ xử lý được hàng đợi lỗi đồng bộ" dời sang V2 theo `QD-V1-01` (mục 13.2), làm ở T2.10, T2.11.

## 13.8. Mốc 2 — Giai đoạn 2: giao dịch đầu-cuối đến bước công bố

Module: M-03, M-04, M-06, M-08, M-09, M-12.

**Đợt 2a — song song**

| Task | Subagent | Sở hữu | Việc |
|---|---|---|---|
| T2.1 | `platform-infra` | `infra/keycloak/`, `infra/mocks/vneid/` | Realm dạng mã: realm công dân chỉ có VNeID làm IdP môi giới (không form mật khẩu); realm cán bộ có 2FA, giới hạn dải IP; vai trò theo D-01 |
| T2.2 | `dotnet-service` | `services/identity/` | Hồ sơ công dân, 90 mã quyền và gán quyền, phạm vi dữ liệu, phiên, vòng đời tài khoản cán bộ, nhật ký đăng nhập |
| T2.3 | `go-service` | `services-go/blockchain/` | Lớp 1: `transaction_hash_chain`, gom Merkle (D-06), `anchor_record_link`, TSA RFC 3161 qua giả lập, `AnchorService` gRPC, API tra cứu mã xác minh đúng 4 trường. Interface Adapter đủ ba lớp, lớp Besu và NDAChain để trống |
| T2.4 | `go-service` | `services-go/notification/` | Mẫu thông báo theo phiên bản, kênh Zalo, SMS, email, trong ứng dụng qua giả lập; tiêu thụ RabbitMQ |
| T2.5 | `dotnet-service` | `services/document/` | Tải lên MinIO, băm, phiên bản tệp, ký số PAdES và kiểm chứng thư qua CA giả lập |

**Đợt 2b — song song, sau 2a**

| Task | Subagent | Sở hữu | Việc | Màn hình |
|---|---|---|---|---|
| T2.6 | `dotnet-service` | `services/transaction/` | Hồ sơ chuyển nhượng; máy trạng thái theo D-02; 4 điều kiện Điều 55 và kiểm bổ sung thứ năm tách riêng; ma trận tương thích 25 cặp; bổ sung, trả lại, từ chối; SLA; phân công; outbox; gọi land-parcel, pricing, document, blockchain qua gRPC | — |
| T2.7 | `dotnet-service` | `services/land-parcel/` | Ngăn chặn và hạn chế quyền (M-06) | — |
| T2.8 | `web-frontend` | `web/src/app/(citizen)/` | Cổng công dân | Login, Onboarding, CitizenDashboard, MyParcels, SubmitTransaction, CitizenCaseDetail, VerifyCode, Account |
| T2.9 | `web-frontend` | `web/src/app/(admin)/` | Cổng cán bộ | AdminDashboard, TransactionCases, CaseDetail, OfficerVerify, Restrictions, LandParcelManagement, AuditLog, UserManagement |
| T2.10 | `go-service` | `services-go/integration-gateway/` | Theo `QD-V1-01`, sau T2.1: tuyến quản trị hàng đợi lỗi đồng bộ `GET /admin/sync-errors`, `GET /admin/sync-errors/{id}`, `POST /admin/sync-errors/{id}/resolve`, `GET /admin/sync-jobs` đúng `contracts/openapi/integration-gateway.openapi.yaml`; kiểm quyền `parcel.sync.resolve` (chương 06 mục 2.2) từ token Keycloak realm cán bộ; lọc theo phạm vi phường xã ở tầng truy vấn (ràng buộc 10); mỗi quyết định xử lý ghi kiểm toán qua outbox | — |
| T2.11 | `web-frontend` | `web/src/app/(admin)/` (phần hàng đợi đồng bộ) | Theo `QD-V1-01`, sau T2.1 và T2.10: màn hàng đợi lỗi đồng bộ, đủ dữ liệu đối chiếu và hành động cán bộ theo M-05 | Khối hàng đợi trong LandParcelManagement (A-06) và Integrations (A-11) |

**Đợt 2c:** `verifier` chạy V2 — luồng đầu-cuối nộp, tiếp nhận, xác thực, công bố; kiểm luật không tắt được ghi mốc; mã xác minh tra được; `system_admin` không đọc được hồ sơ (`AC-010`); tiêu chí Giai đoạn 1 "cán bộ xử lý được hàng đợi lỗi đồng bộ" (chương 11 mục 11.4, dời từ V1 theo `QD-V1-01`): cán bộ có `parcel.sync.resolve` xem và xử lý được lỗi thuộc phường xã mình, không thấy lỗi phường xã khác, quyết định vào nhật ký kiểm toán.

## 13.9. Mốc 3 — Giai đoạn 3: dòng tiền và đủ 7 bước

Module: M-10, M-11, M-15, M-19.

**Đợt 3a — song song**

| Task | Subagent | Sở hữu | Việc | Màn hình |
|---|---|---|---|---|
| T3.1 | `go-service` | `services-go/integration-gateway/` | Adapter Cổng thanh toán DVCQG, Kho bạc, Thuế, công chứng; giả lập trong `infra/mocks/` | — |
| T3.2 | `dotnet-service` | `services/transaction/` | Phí, lệ phí, thuế, tiền đặt cọc, đối soát Kho bạc; bước công chứng và đăng bộ | — |
| T3.3 | `web-frontend` | Route theo [màn hình](07-man-hinh.md): C-11 `/ho-so/:case_code/thanh-toan`, A-07 `/admin/tai-chinh`, A-14 `/admin/nhat-ky-ket-noi` (sửa ở task T3.C1; bản trước ghi `web/src/app/(citizen)/payment/`, `web/src/app/(admin)/integrations/`, không khớp chương 07) | Thanh toán, tài chính và đặt cọc, nhật ký gọi kết nối | Payment, Escrow, ApiCallLog (Integrations A-11 đã dựng ở Mốc 2) |

**Đợt 3b — song song, sau 3a**

| Task | Subagent | Sở hữu | Việc | Màn hình |
|---|---|---|---|---|
| T3.4 | `dotnet-service` | `services/transaction/` | Bốn hình thức còn lại: thế chấp, tặng cho, thừa kế (tổng phần nhận 100%), cho thuê | — |
| T3.5 | `web-frontend` | `web/src/app/(citizen)/submit/` | Nộp hồ sơ bốn hình thức | TransactionTypeSelect, SubmitMortgage, SubmitInheritance, SubmitLease |

**Đợt 3c:** `verifier` chạy V3 — đủ 7 bước cho cả 5 hình thức; đối soát khớp; thừa kế lệch 100% bị chặn ở CSDL.

**Kết quả Mốc 3: ĐẠT** ở V3 lần 3 (`reports/V3-lan-3.md`, kết hợp `reports/V3-lan-2.md`); `moc-3` đã hợp nhất vào `main` ở commit `d1f3ecb`. V3 lần 1 và lần 2 không đạt (L1–L4, rồi L5); chi tiết ở bảng 13.14.

## 13.10. Mốc 4 — Giai đoạn 4: vận hành, báo cáo, bản điện thoại

Module: M-13, M-14, M-16, phần còn lại M-17, M-18, M-20, M-21, M-22.

**Đợt 4a — song song**

| Task | Subagent | Sở hữu | Việc | Màn hình |
|---|---|---|---|---|
| T4.1 | `dotnet-service` | `services/reporting/`, `infra/etl/` | Debezium → Kafka → MinIO → dbt → ClickHouse; báo cáo tổng hợp và định kỳ; kết xuất | — |
| T4.2 | `dotnet-service` | `services/identity/` | Yêu cầu của chủ thể dữ liệu (72 giờ liên tục, không nới được), đồng ý, phiên cán bộ | — |
| T4.3 | `dotnet-service` | `services/document/` | Chính sách lưu trữ, tiêu huỷ có xác nhận; biểu mẫu soạn và phát hành tách người | — |
| T4.4 | `go-service` | `services-go/notification/` | Tin tức soạn và phát hành tách người | — |
| T4.5 | `dotnet-service` | `services/transaction/` | Cấu hình hệ thống (`system_setting`), phản ánh, kiến nghị, khiếu nại, tố cáo (bảo vệ danh tính) | — |
| T4.6 | `mobile-app` | `mobile/` | Ứng dụng React Native, 15 màn | Mọi `M-*` |

**Đợt 4b — song song, sau 4a**

| Task | Subagent | Sở hữu | Việc | Màn hình |
|---|---|---|---|---|
| T4.7 | `web-frontend` | `web/src/app/(admin)/` phần quản trị | Màn quản trị còn lại | Settings, Reports, PeriodicReports, DataQuality, AddressMapping, NewsAdmin, FormTemplates, RetentionPolicy, DataSubjectRequests, OfficerSessions, Complaints |
| T4.8 | `platform-infra` | `infra/helm/`, `infra/argocd/` | Helm chart cho mọi service, ArgoCD cho ba môi trường, giá trị riêng theo bản triển khai (M-22) | — |

**Đợt bổ sung (thêm khi chạy, theo mục 13.12 bước 4):** T4.C0–T4.C3 (`contract-owner`) sửa hợp đồng từ báo cáo các task; T4.9–T4.19 hiện thực theo các hợp đồng đó. Trạng thái từng task ở bảng 13.14: T4.1–T4.33 và T4.C0–T4.C4 đã hợp nhất vào `moc-4`; V4 lần 1 không đạt, sửa xong và V4 lần 2 đạt; `moc-4` đã hợp nhất vào `main` ở commit `76e9b44` và đẩy lên `main`.

**Đợt 4c:** `verifier` chạy V4 — tiêu chí nghiệm thu chương 11 mục 11.6; dựng bản triển khai thứ hai bằng bộ dữ liệu địa phương khác (M-22).

**Kết quả Mốc 4: ĐẠT** ở V4 lần 2 (`reports/V4-lan-2.md`, commit `519e006` trên nhánh `v4/lan-2`, hợp nhất vào `moc-4` ở commit `6a69925`). V4 lần 1 không đạt (L1–L5, `reports/V4.md`, commit `782f43c`); sửa ở T4.25–T4.33 và T4.C4 (bảng 13.14). `moc-4` đã hợp nhất vào `main` ở commit `76e9b44` và đẩy lên `main`. Ghi nhận không chặn của V4 lần 2 lúc nghiệm thu (việc treo, không chặn): G-01 phép thử tích hợp `document` chập chờn; G-02 mobile tạm gác theo quyết định người dùng 17/12/2026, làm sau cùng; G-03 seed `transaction` V001 còn mặc định `two_level_approval_vnd = 10000000000` chờ `contract-owner`; G-04 chưa có API gắn `document_type.retention_policy_code` và `GET /cases/{id}` của công dân sau tiêu huỷ không có `destroyed_at`/`download_url`; G-05 `blockchain-service` ghi ERROR khi iLIS đồng bộ lặp cùng thửa; G-06 dev seed chưa nạp `land_parcel.admin_unit_mapping`; G-07 các chỗ lệch màn hình so artboard (A-09, A-12, A-16, A-21, A-22); G-08 tiến trình nền dbt chạy theo nhịp nên báo cáo có thể thiếu hồ sơ vừa hoàn tất trong một nhịp.

**Sau V4 lần 2 (các task bổ sung đã hợp nhất vào `main`):** G-01 phép thử tích hợp `document` chờ có điều kiện (T4.34, `b174c0f`); G-04 `GET /cases/{id}` công dân trả `destroyed_at`/`download_url` theo `QT-RT11` (T4.34) và `PUT /api/v1/admin/document-types/{code}/retention-policy` có trong hợp đồng (T4.C6, `2ac8454`) rồi hiện thực ở `document-service` (T4.39, `ed87510`); G-03 bỏ ngưỡng 10 tỷ khỏi seed (`transaction` V015, JSON null; T4.C6) và dev seed đặt 5 tỷ giả lập cho máy phát triển (T4.40, `62022a9`), phép thử ràng buộc T75 kỳ vọng **220** dòng `ERROR`; G-05 mỗi quyết định một `record_id` theo docs/09 mục 9.6 (T4.37, `35c4f71`; T4.38, `490a113`); G-06 dev seed nạp `admin_unit_mapping` và CI dựng/đẩy ảnh `gddd/db-migrate` (T4.36, `f5424fa`). T4.35 điều tra G-05 xong, không đổi mã (nhánh `m4/T4.35` commit `510feae`, không hợp nhất `main`).

**Việc còn treo sau các task này (không chặn Mốc 4):** CR tầng dữ liệu staging/prod trong `infra/helm`; endpoint công khai danh sách chi nhánh (`CC-132`); màn chất lượng dữ liệu (`CC-234`; ba đường đọc đã hiện thực, chỉ `POST /admin/data-quality/issues/{id}/resolve` còn trả `503`); kết xuất chi tiết (`CC-180`; `case_list` đã hiện thực qua RPC nội bộ `CaseExportService.ExportCaseList`, còn `audit_trail`, `integration_call_log`, `treasury_reconciliation` trả `503`); các mục `[CẦN CHỐT]` trong `docs/12`, mới nhất `CC-237`; các lệch artboard nhỏ ở G-07; mobile tạm gác theo quyết định người dùng 17/12/2026, làm sau cùng.

## 13.11. Nhánh song song — sổ cái Besu (M-23)

Chạy song song với Mốc 3 và 4, theo lộ trình hybrid ở chương 11 mục 11.4a. Không chặn Mốc 1–4.

| Task | Subagent | Sở hữu | Việc | Sau |
|---|---|---|---|---|
| T5.1 | `contract-owner` | `contracts/solidity/` | Hợp đồng ghi mốc (chỉ ghi gốc Merkle và mã băm), kiểm thử | T0.5 |
| T5.2 | `platform-infra` | `infra/besu/` | Mạng thử 4 validator IBFT 2.0 + 1 boot node; quản lý khoá validator | T1.1 |
| T5.3 | `go-service` | `services-go/blockchain/` | Adapter Besu bằng go-ethereum (D-04); ghi kép lớp 1 primary và Besu secondary; đối chiếu `cross_check_status` | T2.3, T5.1, T5.2 |
| T5.4 | `contract-owner` | `docs/runbooks/` | Quy trình cutover sang Besu và quy trình di trú sang NDAChain | T5.3 |
| T5.5 | `go-service` | `services-go/blockchain/` | Việc của service từ runbook T5.4: kiểm hợp đồng khi khởi động, so lớp với `system_setting`, `validators_online`, sự kiện quản trị hợp đồng vào `audit_log`, một bản sao gửi, đối chiếu ngược | T5.4 |
| T5.C1 | `contract-owner` | `docs/`, `contracts/`, `db/`, `specs/` | Hợp đồng sau T5.5: dạng dòng `ledger.contract.*`, `source_event_id` UUIDv5, `alert_code` `ledger_unknown_anchor`, runbook, `QT-AL7` | T5.5 |
| T5.6 | `go-service` | `services-go/blockchain/` | Phát cảnh báo `ledger_unknown_anchor` khi đối chiếu ngược thấy lô lạ, theo hợp đồng T5.C1 | T5.C1 |

Đợt cuối nhánh: `verifier` kiểm ghi kép đúng một lớp primary mỗi lô, cutover chỉ đổi cấu hình, không sửa lược đồ. Quy trình của T5.4 nằm ở `docs/runbooks/` (`cutover-besu.md`, `di-tru-ndachain.md`, `khoa-ghi-moc.md`); các câu SQL kiểm trong đó là cách `verifier` đo hai điều kiện trên.

**Kết quả nhánh: ĐẠT** (`reports/VB.md`, `verifier` kiểm `nhanh-besu` tại `97dcb5a`). T5.1–T5.6 và T5.C1 đã hợp nhất vào `nhanh-besu`; `nhanh-besu` đã hợp nhất vào nhánh mốc `moc-4` ở task T4.C0 (commit merge riêng). Cutover sang Besu làm primary vẫn theo `docs/runbooks/cutover-besu.md` và lộ trình chương 11 mục 11.4a, không tự động xảy ra khi hợp nhất.

## 13.12. Cách điều phối viên chạy một đợt

1. Đọc bảng của đợt. Kiểm mọi task phụ thuộc đã hợp nhất.
2. Gọi Agent cho mọi task của đợt **trong cùng một lượt**, mỗi lời gọi có `subagent_type` theo bảng, `isolation: "worktree"`, và lời giao việc theo mẫu 13.13.
3. Đọc báo cáo. Kiểm lại bằng lệnh những con số báo cáo đưa ra; không tin con số chưa kiểm.
4. Gom các mục "Cần sửa hợp đồng" và giao một task cho `contract-owner` nếu có.
5. Gọi `verifier` trên nhánh mốc sau khi hợp nhất thử. Đạt thì hợp nhất thật; không đạt thì giao lại task lỗi.
6. Cập nhật bảng trạng thái 13.14.

## 13.13. Mẫu giao việc

```
Task <mã> — <tên ngắn>. Mốc <n>, đợt <x>.
Sở hữu (chỉ sửa trong đây): <đường dẫn>
Đọc trước: CLAUDE.md; docs/13 mục 13.1–13.4; <các mục tài liệu liên quan>; <artboard nếu có>
Hợp đồng dùng (không sửa): <contracts/..., db/...>
Việc: <danh sách việc>
Nghiệm thu: <lệnh phải chạy và kết quả phải đạt>
Báo cáo: tệp đã tạo, lệnh và kết quả lệnh, mục "Cần sửa hợp đồng", mục "CẦN CHỐT gặp phải".
```

## 13.14. Bảng trạng thái

| Mốc | Đợt | Task | Trạng thái | Nhánh | Ghi chú |
|---|---|---|---|---|---|
| 0 | 0a | T0.1–T0.4 | Đã hợp nhất vào `moc-0` | `m0/T0.1`–`m0/T0.4` | D-01, D-02, D-03 đã có kết quả (mục 13.2) |
| 0 | 0b | T0.5, T0.6 | Đã hợp nhất vào `moc-0` | `m0/T0.5`, `m0/T0.6` | T0.6 nghiệm thu với 219 đường dẫn; nay 212 sau T0.7 |
| 0 | 0b' | T0.7 | Đã hợp nhất vào `moc-0` | `m0/T0.7` | D-08, outbox, nguồn chuẩn `contracts/openapi/` |
| 0 | 0c | V0 lần 1 | **Không đạt** | `moc-0` | `reports/V0.md`: L1 luật cứng 6, L2, L3, L4 |
| 0 | 0c' | T0.8 | Đã hợp nhất vào `moc-0` | `m0/T0.8` | Sửa L1–L4 |
| 0 | 0c | V0 lần 2 | **Không đạt** | `moc-0` | `reports/V0-lan-2.md`: lỗi L1b (ràng buộc 6) — `chk_setting_no_anchor_switch` chỉ xét nhãn `value_type`, chèn lại được `anchor_enabled` khai `string`. L2, L3, L4 đạt |
| 0 | 0c'' | T0.8b | Đã hợp nhất vào `moc-0` | `m0/T0.8b` | Sửa L1b: `value_type` khớp kiểu thật mọi dòng; danh sách cho phép bốn khoá nhóm sổ cái; `anchor_batch_interval_seconds` > 0. Kết quả V0 lần 3 do điều phối viên ghi |
| 0 | 0c | V0 lần 3 | **Đạt** | `moc-0` | `reports/V0-lan-3.md`: 8/8 mục và L1b đạt. Ghi nhận G1–G7 không chặn; G1, G2, G6 gom vào task tăng cường CSDL trước V2 |
| 1 | 1a | T1.1, T1.2, T1.3, T1.4, T1.5 | Đã hợp nhất vào `moc-1` | `m1/T1.1`–`m1/T1.5` | Compose và giả lập iLIS; building blocks .NET và Go; CI; khung web |
| 1 | 1a' | T1.C2 | Đã hợp nhất vào `moc-1` | `m1/T1.C2` | Sửa hợp đồng từ báo cáo T1.5: lược đồ phản hồi, `category` của `/news`, `/digitization-coverage`, route `/ho-so`, `CC-109`–`CC-118` |
| 1 | 1a' | T1.C1 | Đã hợp nhất vào `moc-1` | `m1/T1.C1` | Tăng cường CSDL trước V2, như kế hoạch: tài khoản CSDL theo service và `GRANT`, chính sách hàng (RLS), G1, G2, G6 của V0 lần 3; T28–T37 |
| 1 | 1a'' | T1.C3 | Đã hợp nhất vào `moc-1` | `m1/T1.C3` | Sửa hợp đồng tồn từ báo cáo T1.3, T1.C1, T1.C2: máy trạng thái ch.01/ch.03 (`CC-119`), lỗi gRPC (`contracts/proto/LOI.md`), tách `buf.gen.*.yaml`, RabbitMQ 4.1 và `delivery_limit` |
| 1 | 1a'' | T1.2b | Đã hợp nhất vào `moc-1` | `m1/T1.2b` | Thư viện theo chính sách hàng (RLS) của T1.C1 |
| 1 | 1a''' | T1.C4 | Đã hợp nhất vào `moc-1` | `m1/T1.C4` | Máy trạng thái ch.01/ch.03 (`CC-120`–`CC-122`), câu hiển thị mã lỗi ch.04 mục 1.5, hiện trạng `Gddd.DataScope` |
| 1 | 1a''' | T1.2c | Đã hợp nhất vào `moc-1` | `m1/T1.2c` | Câu hiển thị 48 mã lỗi trong hai thư viện theo ch.04 mục 1.5 |
| 1 | 1b | T1.7, T1.9, T1.10 | Đã hợp nhất vào `moc-1` | `m1/T1.7`, `m1/T1.9`, `m1/T1.10` | Đầu nối iLIS và `IlisService`; pg_tileserv và APISIX; tám màn công khai |
| 1 | 1b | T1.6 | Đã hợp nhất vào `moc-1` | `m1/T1.6` | `land-parcel-service`; việc hợp đồng chuyển T1.C5 (`CC-127`) và T1.C6 |
| 1 | 1b | T1.8 | Đã hợp nhất vào `moc-1` | `m1/T1.8` | `pricing-service` (`QD-AOT-01`, `CC-126`) |
| 1 | 1b' | T1.C5 | Đã hợp nhất vào `moc-1` | `m1/T1.C5` | Hợp đồng từ báo cáo T1.7, T1.9: view công khai hình học, `gddd_cdc`, `sync_error_queue.ilis_parcel_id`, biên nhận webhook, `ilis.parcel_snapshot_synced`, lỗi `IlisService`; `QD-COC-01`, `QD-AOT-01`; `CC-123`–`CC-127` |
| 1 | 1b' | T1.C6 | Đã hợp nhất vào `moc-1` | `m1/T1.C6` | Chương 04, `contracts/openapi/` (song song T1.C5) |
| 1 | 1b' | T1.2d | Đã hợp nhất vào `moc-1` | `m1/T1.2d` | Mã lỗi `PRICE_REFERENCE_UNAVAILABLE` trong hai thư viện |
| 1 | 1b'' | T1.6b, T1.7b, T1.8b, T1.9b | Đã hợp nhất vào `moc-1` | `m1/T1.6b`, `m1/T1.7b`, `m1/T1.8b`, `m1/T1.9b` | Theo hợp đồng sau T1.C5, T1.C6 |
| 1 | 1b'' | T1.C7 | Đã hợp nhất vào `moc-1` | `m1/T1.C7` | Dọn hợp đồng sau T1.C5: dòng `ilis.parcel_snapshot_synced` ở ch.04 mục 4.2, câu tiền cọc khi tạm dừng ở ch.04 và ch.11 theo `QD-COC-01`, `kiem-tra-ten.py` nhận view, vai trò CSDL, tên sự kiện |
| 1 | 1b'' | T1.C8 | Đã hợp nhất vào `moc-1` | `m1/T1.C8` | View công khai hình học dùng được chỉ mục GiST mà không lộ dữ liệu |
| 1 | 1b'' | T1.9c | Đã hợp nhất vào `moc-1` | `m1/T1.9c` | Lớp `parcels`, `listings` lấy hình học qua `public_parcel_geometry_in_bbox` |
| 1 | 1b'' | T1.10b | Đã hợp nhất vào `moc-1` | `m1/T1.10b` | Màn công khai theo hợp đồng T1.C6 |
| 1 | 1c | V1 lần 1 | **Không đạt** | `moc-1` | `reports/V1.md`: L1 (`Gddd.Outbox.Tests` hỏng, danh mục sự kiện thư viện 43, hợp đồng 44) đã sửa ở T1.2e; L2 (cán bộ chưa xử lý được hàng đợi lỗi đồng bộ) dời sang V2 theo `QD-V1-01`. Ghi nhận G1–G12 không chặn |
| 1 | 1c' | T1.2e | Đã hợp nhất vào `moc-1` | `m1/T1.2e` | Sửa L1: thêm `ilis.parcel_snapshot_synced` vào `EventCatalog` |
| 1 | 1c' | T1.C9 | Đã hợp nhất vào `moc-1` | `m1/T1.C9` | `QD-V1-01` (mục 13.2, 13.7, 13.8, chương 11 mục 11.4); G2 (README 216 đường dẫn), G3 (bảng này); G1 xử lý ở T2.C1 (quy ước `catalog_version`) |
| 1 | 1c | V1 lần 2 | **Đạt** | `moc-1` | `reports/V1-lan-2.md`; hợp nhất `moc-1` vào `main` (commit `52b1603`). Ghi nhận còn mở G1, G4–G12; G1, G9 gom vào T2.C1 |
| 2 | 2a | T2.1, T2.2, T2.3, T2.4, T2.5 | Đã hợp nhất vào `moc-2` | `m2/T2.1`–`m2/T2.5` | Keycloak và VNeID giả lập; `identity-service`; `blockchain-service` lớp 1; `notification-service`; `document-service` |
| 2 | 2a | T2.C1 | Đã hợp nhất vào `moc-2` | `m2/T2.C1` | Gom "Cần sửa hợp đồng" của Mốc 1: `QD-TEMP-01` (thu `TEMP`, T42); G1 (`catalog_version`); G9, CC của T1.6b và hai lệch artboard (`CC-139`–`CC-147`); hợp đồng `pricing-service`, `integration-gateway`, `land-parcel-service` từ báo cáo T1.6b, T1.7b, T1.8b, T1.10b; `GetParcelByCode` |
| 2 | 2a | T2.1b, T2.7, T2.10 | Đã hợp nhất vào `moc-2` | `m2/T2.1b`, `m2/T2.7`, `m2/T2.10` | Keycloak qua gateway; văn bản ngăn chặn (`land-parcel-service`); tuyến quản trị hàng đợi lỗi đồng bộ (`integration-gateway`, `QD-V1-01`) |
| 2 | 2a | T2.C2 | Đã hợp nhất vào `moc-2` | `m2/T2.C2` | Gom "Cần sửa hợp đồng" của T2.1–T2.5, T2.7, T2.10: phân vùng tháng (hàm, DEFAULT), trigger `seq` chuỗi băm, đầu chuỗi phiên bản và xoá mềm giấy tờ, mẫu thông báo, khoá khử trùng, chính sách hàng `sync_error_queue` (`RLS-07`), `restriction_add` vào `anchor_immediate`; RPC mới (`GetOfficerAccessContextByExternalId`, `ResolveCitizenBySubject`, `GetCitizenContactPreferences`, `SignDocument`, `StoreRestrictionScan`, `VerifySignature`, `SetParcelCaseHold`, `HasOpenCases`); sự kiện `security.alert_raised` v2 (`catalog_version` 2), `security.session_revoked`, `sync.error_resolved`, `parcel.trade_status_changed`; thông điệp tác vụ `notification.dispatch` v1; OpenAPI 220 đường dẫn; `CC-148`–`CC-163` |
| 2 | 2a | T2.2b | Đã hợp nhất vào `moc-2` | `m2/T2.2b` | Catalog sự kiện v2 và `RESTRICTION_INVALID_TRANSITION` trong hai thư viện |
| 2 | 2a | T2.6 | Đã hợp nhất vào `moc-2` | `m2/T2.6` | `transaction-service` đến bước công bố tin |
| 2 | 2b | T2.2c, T2.6b, T2.7b, T2.10b, T2.9, T2.8, T2.3b, T2.6c, T2.11, T2.4b, T2.5b | Đã hợp nhất vào `moc-2` | `m2/T2.2c`, `m2/T2.6b`, `m2/T2.7b`, `m2/T2.10b`, `m2/T2.9`, `m2/T2.8`, `m2/T2.3b`, `m2/T2.6c`, `m2/T2.11`, `m2/T2.4b`, `m2/T2.5b` | Theo hợp đồng T2.C2; cổng công dân (T2.8), cổng cán bộ (T2.9), A-11 (T2.11) |
| 2 | 2b | T2.C3 | Đã hợp nhất vào `moc-2` | `m2/T2.C3` | Gom "Cần sửa hợp đồng" của T2.2c, T2.3b, T2.4b, T2.5b, T2.6, T2.6b, T2.7b, T2.8, T2.9, T2.10b, T2.11: từ chối không lý do tự do (CSDL chặn), `verification_check` chỉ thêm, `supplementary_check`, `access_review`, `security_alert_review`, chủ đề `account_security`; năm RPC `AccessService`; lược đồ cho các endpoint còn `object`; bảy đường dẫn mới (227); mã lỗi `AUTH_SIGNATURE_INVALID`, `LEDGER_RECORD_NOT_APPLICABLE`; `CC-164`–`CC-177`, chương 12 Phần 4 đếm lại (174 mục). Đề xuất của tài liệu |
| 2 | 2c | T2.12, T2.C4 | Đã hợp nhất vào `moc-2` | `m2/T2.12`, `m2/T2.C4` | Compose hồ sơ v2, ánh xạ lỗi CSDL dùng chung; SQLSTATE 42501 theo docs/06 mục 3.3 |
| 2 | 2c | T2.7c, T2.2d, T2.13, T2.6d, T2.4c, T2.3c, T1.8c, T2.5c, T2.14 | Đã hợp nhất vào `moc-2` | `m2/T2.7c`, `m2/T2.2d`, `m2/T2.13`, `m2/T2.6d`, `m2/T2.4c`, `m2/T2.3c`, `m2/T1.8c`, `m2/T2.5c`, `m2/T2.14` | Theo hợp đồng T2.C3 |
| 2 | 2c' | T2.C5 | Đã hợp nhất vào `moc-2` | `m2/T2.C5` | Gom "Cần sửa hợp đồng" của T2.2d, T2.3c, T2.4c, T2.6d, T2.7c, T2.13: tạo phân vùng tháng an toàn khi gọi đồng thời (common V006, T54); yêu cầu đối chiếu của công dân qua `IlisService.QueueReconcileRequest` (land_parcel V009, T55), `GetIlisAvailability`; `DocumentService.GetDownloadUrl`; `SettingService.GetSettings`; đánh dấu và đóng đợt rà soát quyền (229 đường dẫn); mã thao tác đọc nhật ký, danh mục cảnh báo đủ cột, địa bàn cảnh báo, che `details` theo nhóm; `report_code` `case_list`; `CC-178`–`CC-183`, chương 12 Phần 4 đếm lại (180 mục). Đề xuất của tài liệu |
| 2 | 2c' | T2.10c, T2.3d, T2.6e, T2.2e | Đã hợp nhất vào `moc-2` | `m2/T2.10c`, `m2/T2.3d`, `m2/T2.6e`, `m2/T2.2e` | Theo hợp đồng T2.C5 |
| 2 | 2c'' | T2.C6 | Đã hợp nhất vào `moc-2` | `m2/T2.C6` | Gom "Cần sửa hợp đồng" của T2.10c: dạng chờ của `AnchorRef` (ch.04 `QT-AP6`, `common.yaml` chặn mã giả); khoá ghi mốc `sync_error_resolution` là id dòng nhật ký quyết định (land_parcel V010, T56, ch.09 mục 9.6, ch.04 `QT-I9`); lịch sử phiên đồng bộ đọc toàn thành phố (`CC-184`); hạn đọc trạng thái ghi mốc (`CC-185`); bổ sung: `422` của `verification/refresh`, `404 not_generated` của giấy tiếp nhận khi `document-service` trả `NOT_FOUND`, tối đa 200 khoá của `SettingService.GetSettings`, `missing_placeholders` luôn rỗng, quy tắc che `details` theo nhóm ghi khớp ở OpenAPI `blockchain-service` và ch.04; chương 12 đếm lại (182 mục). Đề xuất của tài liệu |
| 2 | 2c'' | T2.10d, T2.C7 | Đã hợp nhất vào `moc-2` | `m2/T2.10d`, `m2/T2.C7` | `IlisService.QueueReconcileRequest`, `GetIlisAvailability`; lệch tái phát (`CC-186`) |
| 2 | 2c'' | T2.15, T2.10e, T2.13b, T2.5d, T2.7d | Đã hợp nhất vào `moc-2` | `m2/T2.15`, `m2/T2.10e`, `m2/T2.13b`, `m2/T2.5d`, `m2/T2.7d` | JCS dùng chung `Gddd.Signing`, giả lập Kho bạc, `VerifySignature` nhận `signed_object` |
| 2 | 2c'' | T2.C8, T2.C9 | Đã hợp nhất vào `moc-2` | `m2/T2.C8`, `m2/T2.C9` | Gom "Cần sửa hợp đồng" của T2.15, T2.10e, T2.13b, T2.5d (`CC-187`, `CC-188`) và của T2.7d |
| 2 | 2c'' | T2.2f, T2.16, T2.10f, T2.5e, T2.13c, T2.17 | Đã hợp nhất vào `moc-2` | `m2/T2.2f`, `m2/T2.16`, `m2/T2.10f`, `m2/T2.5e`, `m2/T2.13c`, `m2/T2.17` | Theo hợp đồng T2.C8, T2.C9; IP thật sau gateway ở Keycloak (T2.17) |
| 2 | 2d | V2 lần 1 | **Không đạt** | `moc-2` | `reports/V2.md`: L1 mã xác minh (`CC-103`), L2 thiếu tuyến gateway, L3 tuyến `:id` không khớp; ghi nhận G1–G4 |
| 2 | 2d' | T2.18 | Đã hợp nhất vào `moc-2` (`25d6d05`) | `m2/T2.18` | Sửa L2, L3 của V2 lần 1; lỗi chặn ở gateway, dev seed, nhật ký .NET |
| 2 | 2d' | T2.C10 | Đã hợp nhất vào `moc-2` (`39f807d`) | `m2/T2.C10` | Hợp đồng cho L1 (`CC-103` áp đề xuất mặc định, `blockchain.verification_code`), G1 (tập ghi mốc tức thời một nguồn, `kiem-tra-ghi-moc-tuc-thoi.py`), G2 (`QT-SIG1`–`QT-SIG5`), G3 (`QT-C4a`), G4 (`AC-060`); `CC-189`, `CC-190` |
| 2 | 2d'' | T2.6f, T2.3e, T2.5f | Đã hợp nhất vào `moc-2` (`f45083d`, `bf48bed`, `cfdcdd4`) | `m2/T2.6f`, `m2/T2.3e`, `m2/T2.5f` | Theo hợp đồng T2.C10: kiểm chữ ký trước khi ghi, lỗi mã hồ sơ, `AC-060` (T2.6f); mã xác minh thật, `restriction_add` tức thời (T2.3e); chữ ký công dân, `permission_codes` theo vai trò (T2.5f) |
| 2 | 2e | V2 lần 2 | **Không đạt** | `moc-2` | `reports/V2-lan-2.md`: L4 gắn người ký trên Compose (`SignerBindings`), L5 web chưa có đường ký số (`CC-169`); ghi nhận G5–G12 |
| 2 | 2e' | T2.7f | Đã hợp nhất vào `moc-2` (`bf0b813`) | `m2/T2.7f` | G12 của V2 lần 2: kiểm schema sự kiện an toàn luồng trong test tích hợp |
| 2 | 2e' | T2.C11 | Đã hợp nhất vào `moc-2` (`5da2e31`) | `m2/T2.C11` | Hợp đồng cho L4, L5: ký từ xa (`CC-169`, `CC-176`, `CC-189` áp đề xuất mặc định; `document.signing_request`, `document.signer_certificate_binding`, `QT-SIG6`, `QT-SR1`–`QT-SR9`, `QT-SB1`–`QT-SB5`), G7 (đếm lượt đăng nhập cán bộ), G8 (TSA ngừng, dấu mức lô), `QT-P1a`, `AC-060`, `QT-SIG3`; `CC-191`–`CC-194` |
| 2 | 2e'' | T2.19 | Đã hợp nhất vào `moc-2` (`d87f88c`) | `m2/T2.19` | G12 của V2 lần 2 ở identity, transaction, document, pricing: kiểm schema sự kiện và OpenAPI an toàn luồng trong test tích hợp |
| 2 | 2e'' | T2.3f | Đã hợp nhất vào `moc-2` (`7edb4a9`) | `m2/T2.3f` | Theo hợp đồng T2.C11 (G8): TSA ngừng không chặn nhật ký và mắt chuỗi; lô `local_hash_chain` chỉ `confirmed` khi có dấu mức lô |
| 2 | 2e'' | T2.2h | Đã hợp nhất vào `moc-2` (`f70ebdb`) | `m2/T2.2h` | Theo hợp đồng T2.C11: `GetCitizenSignerIdentity`, `QT-P1a`, `AC-060` `organization_rep`, `details` lỗi 400 của `VerifySignature` |
| 2 | 2e'' | T2.20 | Đã hợp nhất vào `moc-2` (`8affe5a`) | `m2/T2.20` | Ký từ xa qua `ca-mock`, gắn chứng thư cán bộ ở dev seed, tuyến gateway ký số |
| 2 | 2e'' | T2.13d | Đã hợp nhất vào `moc-2` (`d5a716c`) | `m2/T2.13d` | Web: ký số từ xa ở bước 5 cổng công dân và `UI-11`, khai chứng thư `A-08` |
| 2 | 2e'' | T2.5g | Đã hợp nhất vào `moc-2` (`ed99880`) | `m2/T2.5g` | `document-service`: ký từ xa, gắn chứng thư, `QT-SIG6`, so tổ chức cấp theo tên phân biệt chuẩn hoá |
| 2 | 2f | V2 lần 3 | **Không đạt** | `moc-2` | `reports/V2-lan-3.md`: L1 smoke 6c thiếu bên nhận, L6 `redirect_uri` công dân, L7 chưa có tiếp nhận trên web, L8 chưa có kết luận thủ công Điều 55 trên web, L10 từ chối bằng lý do quá hạn bổ sung (luật phân biệt `rejected`/`returned`); ghi nhận G-SEC1, G-SEC2, G-ME, G-SEED và các mục khác |
| 2 | 2f' | T2.21 | Đã hợp nhất vào `moc-2` (`a699f17`) | `m2/T2.21` | L1 (smoke 6c thêm bên nhận), G-SEED (dev seed có `national_id_hash` cho `QT-P1a`) |
| 2 | 2f' | T2.C12 | Đã hợp nhất vào `moc-2` (`e30997f`) | `m2/T2.C12` | Hợp đồng cho L10 (`transaction` V007, `QT-AC10a`), L7 (`A-03` tiếp nhận, `CC-195`, `P5-23`), L6 (`QT-VR1`–`QT-VR4`), G-SEC1 (`QT-SIG6` nhánh công dân, `signer_identity_unverifiable`), G-ME (`QT-A20`), `QT-C9a`, danh mục `failure_reason`, `QT-SR10`, đầu nối CA, dạng lưu tên phân biệt, `P5-22`. Đề xuất của tài liệu |
| 2 | 2f'' | T2.6g, T2.13e, T2.22 | Đã hợp nhất vào `moc-2` (`b387d53`, `c5b5ed4`, `d0c58fc`) | `m2/T2.6g`, `m2/T2.13e`, `m2/T2.22` | Theo hợp đồng T2.C12: từ chối chỉ bằng mẫu lý do đang hiệu lực, `QT-SIG6` nhánh công dân (T2.6g); đăng nhập VNeID, tiếp nhận và kết luận thủ công Điều 55 trên web (T2.13e); `redirect_uri` công dân, `ca-mock` chứng thư không số định danh, smoke-v2 ca an ninh (T2.22) |
| 2 | 2g | V2 lần 4 | **Không đạt** | `moc-2` | `reports/V2-lan-4.md`: L11 web không gọi được gateway (chưa có ingress cùng nguồn, CORS credentials), L12 smoke-v2 token quản trị hết hạn |
| 2 | 2g' | T2.13f, T2.23, T2.13g | Đã hợp nhất vào `moc-2` (`3218f27`, `f6d3f21`, `24aec1e`) | `m2/T2.13f`, `m2/T2.23`, `m2/T2.13g` | `QT-VR4` trên đường dẫn đã chuẩn hoá, origin công khai sau gateway (T2.13f); gateway là ingress cùng nguồn của hai cổng web, smoke-v2 làm mới token quản trị (T2.23, sửa L11, L12); lối vào cổng quản trị từ trang đăng nhập công dân (T2.13g) |
| 2 | 2g' | T2.C13 | Đã hợp nhất vào `moc-2` (`c045db1`) | `m2/T2.C13` | Gom "Cần sửa hợp đồng" của V2 lần 4 và T2.23: ingress cùng nguồn, `redirect_uri` hai cổng (`QT-VR5`, `QT-VR6`), `QT-SR10` `signer_identity_unverifiable`, `QT-RC1`, `If-Match` kết luận Điều 55 (`QT-VD1`), `CC-196`, `CC-197`. Đề xuất của tài liệu |
| 2 | 2g'' | T2.13h, T2.24, T2.6h, T2.13i | Đã hợp nhất vào `moc-2` (`2bac193`, `cf5e5d3`, `dc15655`, `9dd9796`) | `m2/T2.13h`, `m2/T2.24`, `m2/T2.6h`, `m2/T2.13i` | Theo hợp đồng T2.C13: web gửi `If-Match`, `Idempotency-Key` (T2.13h); siết `redirect_uri` và địa chỉ quay về sau đăng xuất hai realm (T2.24); `transaction-service`, `document-service` hiện thực T2.C13 (T2.6h); đăng xuất cán bộ ở cổng quản trị (T2.13i) |
| 2 | 2g | V2 lần 5 | **Đạt** | `moc-2` | `reports/V2-lan-5.md`: L11, L12 đã đóng, tám tiêu chí đạt. Hợp nhất `moc-2` vào `main` (commit `2975b11`). Ghi nhận không chặn G-ADMIN-UNITS, G-DOC-LABEL, G-ACTOR-LABEL, G-REFPRICE, G-NOT-YET, G-RL-VNEID, G-ENV-RYUK, G-SEC2; phần hợp đồng xử lý ở T3.C0 |
| 3 | 3a | T3.1, T3.2, T3.3 | Đã hợp nhất vào `moc-3` (`c84dde2`, `39dcbe7`, `5a30d90`) | `m3/T3.1`, `m3/T3.2`, `m3/T3.3` | Nhánh mốc `moc-3` tách từ `main` sau Mốc 2. "Cần sửa hợp đồng" của ba task gom vào T3.C1 |
| 3 | 3a | T3.C0 | Đã hợp nhất vào `moc-3` (`c6f4f76`) | `m3/T3.C0` | Dọn hợp đồng sau Mốc 2 (báo cáo V2 lần 5): bảng này; `QT-VR5`, `QT-VR6` hiện trạng sau T2.24; `ETag` ở bốn phản hồi `transaction-service` (`QT-VD1`); `POST /admin/auth/logout` (`QT-SS10`, `P5-24`); lược đồ `GET /admin/admin-units` (G-ADMIN-UNITS); bảng endpoint chưa hiện thực dưới đây (G-NOT-YET). Đề xuất của tài liệu |
| 3 | 3a' | T3.C1 | Đã hợp nhất vào `moc-3` (`d09d384`) | `m3/T3.C1` | Hợp đồng dòng tiền và tích hợp sau đợt 3a (đề xuất của tài liệu): bốn dịch vụ gRPC `PaymentGatewayService`, `TreasuryService`, `TaxService`, `NotaryService`; bốn sự kiện kết quả đối tác; `case.completed` cho năm hình thức; bước 7 và tranh chấp tiền cọc ở `transaction-service`; ba mã quyền `case.register`, `escrow.dispute.record`, `integration.read`; `identity` V005, `transaction` V008, `land_parcel` V013, `reporting` V004; `CC-198`–`CC-205`, `P5-25` |
| 3 | 3a' | T3.6, T3.1b, T3.3b, T3.2b | Đã hợp nhất vào `moc-3` (`afa6c23`, `37effe3`, `a91ca38`, `c45677b`) | `m3/T3.6`, `m3/T3.1b`, `m3/T3.3b`, `m3/T3.2b` | Bám hợp đồng T3.C1: hạ tầng (topic, tuyến gateway), `integration-gateway`, web, `transaction-service`. "Cần sửa hợp đồng" gom vào T3.C2 |
| 3 | 3b | T3.4 | Đã hợp nhất vào `moc-3` (`a117a4e`) | `m3/T3.4` | Thế chấp, tặng cho, thừa kế, cho thuê đi đủ 7 bước ở `transaction-service`. "Cần sửa hợp đồng" gom vào T3.C2 |
| 3 | 3b | T3.5 | Đã hợp nhất vào `moc-3` (`25bdbfa`) | `m3/T3.5` | Web: `C-17`, `C-18`, `C-19`, `C-20`. "Cần sửa hợp đồng" (a)–(h) gom vào T3.C2 |
| 3 | 3b' | T3.C2 | Đã hợp nhất vào `moc-3` (`751baca`) | `m3/T3.C2` | Hợp đồng sau đợt 3a' và 3b (đề xuất của tài liệu): `transaction` V009 (bốn chỉ mục duy nhất thay `uq_case_party`, vai nộp phí bốn hình thức, `mortgage_registration_fee`, `payment_order.order_kind`, trường của artboard ba màn nộp hồ sơ, `semiannual`); `QT-C2a` thừa kế; `QT-C9f` giữ bên theo `id`; `BR-090`, `BR-091`; `QT-F15a`, `QT-F26`, `QT-AC14`, `QT-IL10`, `QT-MD7`, `QT-MD8`, `QT-LD5`, `QT-ID6b`; sự kiện `case.party_linked`; `TaxService` có `case_id`; `OfficerRole.role_name`; `CC-207`–`CC-212` |
| 3 | 3b'' | T3.5b | Đã hợp nhất vào `moc-3` (`e31206d`) | `m3/T3.5b` | Web: chống tràn ngang đầu trang cổng công dân ở bề rộng điện thoại |
| 3 | 3c | T3.9, T3.8, T3.10, T3.7 | Đã hợp nhất vào `moc-3` (`37b948c`, `4ee7de1`, `7d266f4`, `c254ab5`) | `m3/T3.9`, `m3/T3.8`, `m3/T3.10`, `m3/T3.7` | Theo hợp đồng T3.C2: `identity-service` (`POST /admin/auth/logout`, `OfficerRole.role_name`); ba service Go; web `C-17`–`C-20`, `A-03`, `A-07`; `transaction-service`. "Cần sửa hợp đồng" gom vào T3.C3 |
| 3 | 3c' | T3.C3 | Đã hợp nhất vào `moc-3` (`6a0153a`) | `m3/T3.C3` | Hợp đồng sau đợt 3c (đề xuất của tài liệu): `LeaseRentCycle` thêm `semiannual`, kiểm enum OpenAPI khớp enum Postgres (`x-pg-enum`, mục 7 của `kiem-tra-openapi.py`); trường sửa được và dòng bắt buộc gửi lại (`QT-C2a`, `QT-C9f`); `QT-ATC6`; `ResolveCitizenBySubject` có `full_name`, `national_id_masked`; `shared` V005 `current_certificate_id` (`QT-F15a`); `high_value` theo `QT-AC14`; `CC-210` khớp `BR-090`; giả lập thuế trả `payer_role` theo hình thức (ch.05 mục 5.7a); `P5-26` |
| 3 | 3c'' | T3.12, T3.11 | Đã hợp nhất vào `moc-3` (`29b8b4a`, `77578cf`) | `m3/T3.12`, `m3/T3.11` | Theo hợp đồng T3.C3: web (kỳ trả sáu tháng, dòng `heir`, `same_as_current`); `transaction-service`, `identity-service` (thừa kế, Giấy chứng nhận hiện có, cờ rủi ro, thuế). Giả lập thuế trả `payer_role` theo hình thức (`211bce2`) |
| 3 | 3c | V3 lần 1 | **Không đạt** | `moc-3` | `reports/V3.md` (`48140ea`): L1 cấu hình Kho bạc và thời hạn đơn nộp trong Compose, L2 `GET /admin/cases/{id}` thiếu `fees`, `escrow`, L3 khoản 0 đồng làm hồ sơ kẹt, L4 `C-19` ở 390px; ghi nhận G-01 đến G-17 |
| 3 | 3c''' | T3.13, T3.14, T3.15, T3.C4 | Đã hợp nhất vào `moc-3` (`9d75c03`, `9f333d0`, `c60c7a0`, `0bb2189`) | `m3/T3.13`, `m3/T3.14`, `m3/T3.15`, `m3/T3.C4` | Sửa L1–L4 của V3: T3.13 hạ tầng (`infra/`), T3.14 `transaction-service` (gồm L3 theo `QT-F27`), T3.15 web. T3.C4 hợp đồng (đề xuất của tài liệu): khoản 0 đồng `BR-092`, `QT-F27` (`CC-219`); phép thử T69 tổng phần nhận thừa kế (191 dòng `ERROR`); `AnchorRef` hai dạng `QT-AP7`; ba trạng thái ô ma trận tương thích ở `C-17` (ch.01 mục 3.4); `GET /admin/users/{id}` và `OfficerSelf.version`; `current_certificate_id` khi thửa có nhiều giấy (`QT-F15a`); khoá đếm giới hạn tần suất theo chủ thể (ch.04 mục 1.7, `CC-220`) |
| 3 | 3c''' | T3.16 | Đã hợp nhất vào `moc-3` (`00514ed`) | `m3/T3.16` | `land-parcel-service`, `transaction-service`: chuẩn hoá mốc thời gian iLIS về UTC, che số định danh thống nhất (G-14 một phần) |
| 3 | 3c | V3 lần 2 | **Không đạt** | `moc-3` | `reports/V3-lan-2.md`: L1–L4 đã sửa; lỗi chặn mới L5 (kiểm thử tích hợp `integration-gateway` hỏng do dev seed iLIS của T3.13); ghi nhận G-14 (phần còn lại), G-15, G-17 đến G-21. Sửa L5 ở `0c158a8` (dev seed iLIS chỉ nạp khi `ILIS_MOCK_DEV_SEED=true`) |
| 3 | 3c | V3 lần 3 | **Đạt** | `moc-3` | `reports/V3-lan-3.md`: L5 đã sửa, cả bảy tiêu chí đạt (kết hợp lần 2). Hợp nhất `moc-3` vào `main` (commit `d1f3ecb`). "Cần sửa hợp đồng" treo (G-14, G-15, G-17, G-19, G-20, `FeeItem.waive_reason`, `MyParcel.open_case`) xử lý ở T4.C0 |
| Sổ cái (13.11) | 5a | T5.1 | Đã hợp nhất vào `nhanh-besu` (`5070557`) | `m5/T5.1` | Hợp đồng Solidity `AnchorRegistry` ở `contracts/solidity/` (đề xuất của tài liệu, docs/09 mục 9.6 "Hợp đồng ghi mốc trên lớp chuỗi khối"): chỉ ghi `anchor_group_id`, `merkle_root`, `event_count`; không sửa, xoá, tạm dừng; không thu được người ghi cuối cùng; Solidity 0.8.28, `evmVersion` London; kiểm thử Foundry qua Docker, véc-tơ Merkle sinh từ mã lớp 1; ABI và bytecode ở `contracts/solidity/abi/` cho `abigen` (T5.3). Thêm `CC-213` (quyền quản trị hợp đồng). Chạy song song V3, không chặn Mốc 3–4 |
| Sổ cái (13.11) | 5a | T5.2 | Đã hợp nhất vào `nhanh-besu` (`6cfa0e4`) | `m5/T5.2` | Mạng thử Besu 4 validator IBFT 2.0 + boot node ở `infra/besu/` (dự án Compose riêng `gddd-besu`): sinh khoá, genesis chain ID mạng thử `92612` (`CẦN CHỐT: BESU-CHAIN-ID`, nay `CC-215`), kiểm sức khoẻ, diễn tập mất một và hai validator (khôi phục sau mất đồng thuận đo được hơn 5 phút do thời gian chờ vòng IBFT nhân đôi), sao lưu node |
| Sổ cái (13.11) | 5a | T5.3 | Đã hợp nhất vào `nhanh-besu` (`1befd1d`) | `m5/T5.3` | `BesuAdapter` bằng go-ethereum (đề xuất D-04) ở `services-go/blockchain/`: binding `abigen`, ghi kép lớp 1 primary và Besu secondary, đối chiếu `cross_check_status`, revert phân loại `ErrIntegrity`/`ErrRejected`, lệnh `besu-deploy`. Cutover chỉ đổi `GDDD_LEDGER_PRIMARY_NETWORK`, `GDDD_LEDGER_SECONDARY_NETWORK` |
| Sổ cái (13.11) | 5b | T5.4 | Đã hợp nhất vào `nhanh-besu` (`f69705a`) | `m5/T5.4` | Quy trình ở `docs/runbooks/`: cutover sang Besu, di trú NDAChain, khoá ghi mốc và khôi phục mạng. Hợp đồng: quy tắc `besu_revert`, `besu_validators_online` (ch.05 mục 5.19), `QT-AL7`, mã thao tác `ledger.contract.*` (ch.09 mục 9.5), câu `emitted_when` của `audit.anchor_failed`, chain ID và mốc EVM; job `solidity` trong `.github/workflows/contracts.yml`; `CC-214`–`CC-218`. Đề xuất của tài liệu |
| Sổ cái (13.11) | 5c | T5.5 | Đã hợp nhất vào `nhanh-besu` (`b36a96f`) | `m5/T5.5` | `blockchain-service`: kiểm hợp đồng đang cấu hình bằng `isAnchored` khi khởi động, so `ledger_primary_network`, `ledger_secondary_network` qua `SettingService.GetSettings`, `validators_online` của Besu qua RPC vận hành boot node (`CC-216`), sự kiện quản trị hợp đồng vào `audit_log` `ledger.contract.*`, khoá tư vấn mức phiên 761003–761005, đối chiếu ngược hợp đồng với `blockchain_anchor` |
| Sổ cái (13.11) | 5c' | T5.C1 | Đã hợp nhất vào `nhanh-besu` (`278e540`) | `m5/T5.C1` | Hợp đồng sau T5.5 (đề xuất của tài liệu): `target_id` trống và trường `details` của `ledger.contract.*`, namespace và dạng chuẩn hoá UUIDv5 `source_event_id` (ch.09 mục 9.5); `alert_code` `ledger_unknown_anchor` (`critical`, `integration`); runbook `khoa-ghi-moc.md`, `cutover-besu.md` (biến mới, khoá tư vấn, không qua PgBouncer chế độ transaction); `QT-AL7`. |
| Sổ cái (13.11) | 5c' | T5.6 | Đã hợp nhất vào `nhanh-besu` (`97dcb5a`) | `m5/T5.6` | `blockchain-service`: phát cảnh báo `ledger_unknown_anchor` khi đối chiếu ngược thấy lô lạ trên hợp đồng (theo hợp đồng T5.C1) |
| Sổ cái (13.11) | 5d | VB | **Đạt** | `nhanh-besu` | `reports/VB.md` (`2aade9e`): chín mục đạt, ghi chú G1–G4 không chặn; nhánh không sửa `db/`. Đã hợp nhất `nhanh-besu` vào `moc-4` ở task T4.C0 |
| 4 | 4.0 | T4.C0 | Đã hợp nhất vào `moc-4` (`4d5ffcb`) | `m4/T4.C0` | Mở Mốc 4: nhánh mốc `moc-4` tách từ `main` (`d1f3ecb`); hợp nhất `nhanh-besu` (merge riêng); hợp đồng treo sau V3 (`OfficerCaseDetail.current_certificate_id`, `parcel_detail.certificates`, `FeeItem.waive_reason`, `SetParcelCaseHoldRequest.case_code`, `MyParcel.open_case`, biên lai Kho bạc, mẫu che số định danh, `security.alert_raised`, C-11) và rà hợp đồng Mốc 4: `OfficerCaseParcelDetail`, `QT-CD1`–`QT-CD4`, `QT-P7`, `land_parcel` V014 (`parcel_open_case`), `SetParcelCaseHoldRequest.case_code`, `case_ended`, sự kiện `privacy_request.due_soon`, `privacy_request.overdue`, phép thử T70 (195 dòng `ERROR`), `CC-221`, `CC-222`. Gom báo cáo T4.2: `QT-PR11`–`QT-PR14`, lược đồ thân `assign`/`respond`/`refuse`, `ledger_record_type` thêm `privacy_request_decision` (`blockchain` V006, `transaction` V010), `A-17` theo `AC-008a`, `CC-223`. Gom báo cáo T4.4: `NewsDraftWrite`, `NewsWithdrawRequest`, `QT-NW9`–`QT-NW12`, `CC-224`, `CC-225`. Đề xuất của tài liệu |
| 4 | 4.0' | T4.C1 | Đã hợp nhất vào `moc-4` (`a7b74a4`) | `m4/T4.C1` | Hợp đồng sau T4.3 (`document-service`) và phần còn lại của T4.C0. Đề xuất của tài liệu: biểu mẫu hành chính ở `/admin/document-templates/**` (`document-service`, `QT-TP9`, `CC-152` còn mở); `QT-RT5a`–`QT-RT12` (đề nghị tiêu huỷ là tác vụ nền, duyệt là lãnh đạo; cờ giữ lại mức hồ sơ `/admin/retention-legal-holds/**`; `POST /admin/retention-policies`, lịch sử phiên bản; `410 DOCUMENT_DESTROYED`; `409` của `confirm-destruction`); `document` V007, `blockchain` V007 (`retention_legal_hold`); `CaseAccessService` thêm `completed_at`, `decision_issued_at`; `CaseDocument.destroyed_at`; `IlisCertificate.replaced_by_certificate_no` (G-21, docs/05 mục 5.2); đếm lại 34 bảng có chính sách hàng; bổ sung từ báo cáo T4.9: `422 PRIVACY_REQUEST_INVALID_TRANSITION` (docs/04 mục 1.5), `QT-PR12` dùng `details[].issue`, `privacy_request_decision` vào tập bắt buộc ghi mốc tức thời (`transaction` V011; mã `services-go/blockchain` và `libs/dotnet/Gddd.Outbox` còn chờ, script ghi `[CHO]`); phép thử T71 và T23 mở rộng (205 dòng `ERROR`); `CC-226`, `CC-227` |
| 4 | 4a' | T4.C2 | Đã hợp nhất vào `moc-4` (`02f1ee4`) | `m4/T4.C2` | Hợp đồng sau T4.5 (`transaction-service`), T4.6 (ứng dụng điện thoại), T4.12 (thư viện), phần D từ T4.1 (`reporting-service`, `infra/etl`), phần E từ T4.11 (ba service Go). Đề xuất của tài liệu: `LOI.md` dòng HTTP 410 → `FAILED_PRECONDITION`; gRPC `AnchorService.GetLedgerStatus` (`QT-AL8`); phê duyệt cấu hình `POST /admin/settings/{key}/approve|reject`, `system_setting_history.change_kind` (`transaction` V012, `QT-S6`–`QT-S9`), `GET /admin/settings` nhóm theo `group_code`, `value_type` `enum`, `If-Match` và `409 CONFLICT_STALE_VERSION`; `Complaint` đủ trường cán bộ, thân `assign`/`responses`/`appeal`, lọc `/admin/complaints` (`QT-K7`); `BR-074` thắng `QT-K2` (quá thời hiệu vẫn nhận, `filed_after_deadline`); `ledger_record_type` thêm `setting_change`, `complaint_response` (`blockchain` V008, `CC-233`); `business_code_sequence` loại `complaint`; `decision_issued_at` tính `leader_approve`; `QT-R8` theo hiện thực; `QT-VR7`, `QT-F28`; `RegistryBranchContact` (số điện thoại cơ quan); `/admin/cases/{id}` khai `502`. Phần D: CDC thêm `registry_branch`, `sync_error_queue` theo cột (`common` V007, `QT-DQ7`); `QT-RP3` `201`; lược đồ thân `approve`, `prepare`, `finalize`; `/market-prices/export` `text/csv`; `502`/`503` (`QT-RP6`, `QT-RP7`, `CC-180` còn mở); sự kiện `periodic_report.overdue`; `POST /admin/periodic-reports/{id}/adjustments` (`QT-PP9`); docs/03 mục 14.2; tài khoản `gddd_cdc` ở docs/10. Phần E: bỏ danh sách chờ `[CHO]` của `kiem-tra-ghi-moc-tuc-thoi.py`; `assigned_officer_id` trong `privacy_request.due_soon`, `.overdue`; chủ đề thông báo `privacy_request`, `periodic_report` (`notification` V005); `AccessService.ListCityWideOfficersByRole`; ghim tin theo phiên bản (`notification` V006, `QT-NW13`); hàm che dùng chung ở `libs/` (docs/09 mục 9.4). Phép thử T72 (213 dòng `ERROR`); `CC-228`–`CC-234`. Việc còn treo cho `platform-infra`: dữ liệu mẫu chưa có vai trò `statistics_officer` (vai trò vẫn `[CẦN CHỐT]` ở chương 03 mục 5.4), `table.include.list` của Debezium thêm hai bảng, tác vụ mật khẩu `gddd_cdc`, `MaskNationalID`/`Masking` trong `libs/` |
| 4 | 4a | T4.2, T4.4, T4.3, T4.5, T4.6, T4.1 | Đã hợp nhất vào `moc-4` (`da9e5bb`, `ba56472`, `2bd644d`, `35aee96`, `49a129b`, `96ae54a`) | `m4/T4.1`–`m4/T4.6` | Đợt 4a theo mục 13.10. "Cần sửa hợp đồng" gom vào T4.C0, T4.C1, T4.C2 |
| 4 | 4a' | T4.9–T4.15 | Đã hợp nhất vào `moc-4` (`c9162f4`, `1b8d1b7`, `745b8b5`, `c91303c`, `9f03854`, `2d7a002`, `47f3a4e`) | `m4/T4.9`–`m4/T4.15` | Theo hợp đồng T4.C0–T4.C2: T4.9 `identity-service`, `land-parcel-service` (yêu cầu chủ thể dữ liệu, bản chiếu hồ sơ mở); T4.10 thư viện và hạ tầng; T4.11 ba service Go; T4.12 thư viện (mã lỗi mới); T4.13 `document-service`, `identity-service`, `land-parcel-service`; T4.14 `reporting-service` (mã kết xuất); T4.15 thư viện và hạ tầng theo T4.C2 |
| 4 | 4a'' | T4.16, T4.17, T4.18 | Đã hợp nhất vào `moc-4` (`f92bdde`, `06c728a`, `aa030dd`) | `m4/T4.16`, `m4/T4.17`, `m4/T4.18` | Theo hợp đồng T4.C2: T4.16 `transaction-service`, `identity-service`, `reporting-service` (phê duyệt cấu hình, cấp mã khiếu nại bằng bộ đếm); T4.17 `blockchain-service`, `notification-service` (`GetLedgerStatus`, ghim theo phiên bản); T4.18 ứng dụng điện thoại |
| 4 | 4b | T4.8 | Đã hợp nhất vào `moc-4` (`bd973b6`) | `m4/T4.8` | Helm chart mọi service, ArgoCD ba môi trường, giá trị theo bản triển khai |
| 4 | 4b | T4.7 | Đã hợp nhất vào `moc-4` (`51babdc`) | `m4/T4.7` | Màn quản trị còn lại (mục 13.10) và `C-14`. "Cần sửa hợp đồng" gom vào T4.C3 |
| 4 | 4b | T4.19 | Đã hợp nhất vào `moc-4` (`a6bebcc`) | `m4/T4.19` | Ảnh `gddd/db-migrate`, `redirect_uri` ứng dụng điện thoại trong realm công dân |
| 4 | 4b' | T4.C3 | Đã hợp nhất vào `moc-4` (`46fec92`) | `m4/T4.C3` | Hợp đồng nhỏ trước V4 (đề xuất của tài liệu): `transaction` V013 đặt bộ đếm `business_code_sequence('complaint')` theo số lớn nhất đã cấp từng năm (từ báo cáo T4.16); khoá `Payment:DefaultReturnUrl` ở `QT-F28` và chương 05 mục 5.4; `NewsItem.version_is_pinned` ở `/admin/news**` và trigger `notification` V007 buộc `news_article.is_pinned` bằng ghim của phiên bản đang phát hành (`QT-NW13`); phép thử T73 (217 dòng `ERROR`); bảng này. Bổ sung từ báo cáo T4.7: phần tử `OfficerCaseParcelDetail.certificates` khai đủ kiểu, `OfficerCaseDetail.reference_price_vnd` (`QT-CD5`), lược đồ và tham số kỳ của bốn báo cáo cùng `DataQualitySummary` (`QT-RP8`), thân `POST /admin/admin-units/mappings/import` (`QT-AM4` sửa theo hiện thực), phần tử `/admin/land-prices/periods`, `/admin/k-coefficients`, màn `A-22` `/admin/phan-anh` ở docs/07, `details` `same_as_drafter` của `PUBLISH_SELF_APPROVAL_FORBIDDEN` (`QT-NW2`, `QT-TP2`); `CC-235`, `CC-236` |
| 4 | 4b'' | T4.20, T4.21, T4.22 | Đã hợp nhất vào `moc-4` (`7d70451`, `ee69f2d`, `a4d80ed`) | `m4/T4.20`–`m4/T4.22` | Theo hợp đồng T4.C3: T4.20 web đọc cấu hình bản triển khai lúc chạy (một ảnh web cho mọi bản triển khai), lược đồ bốn báo cáo, ghim tin theo phiên bản, `A-22`; T4.21 `transaction-service`, `document-service` (`reference_price_vnd`, `details` luật hai người); T4.22 `notification-service` (`version_is_pinned`, `details` luật hai người) |
| 4 | 4b'' | T4.23, T4.24 | Đã hợp nhất vào `moc-4` (`e85bc30`, `9c4e7fd`) | `m4/T4.23`, `m4/T4.24` | `transaction-service`: thứ tự lịch sử cấu hình và lịch sử hồ sơ khi đồng hồ lùi (`WriteOrderClock`). Khoá thứ tự do CSDL cấp là đề xuất ở T4.C4 |
| 4 | 4c | V4 lần 1 | **Không đạt** (`782f43c`) | `moc-4` | `reports/V4.md`, không vi phạm luật cứng. L1 `make up-v2` không chạy `reporting-init` (T4.1); L2 thiếu tuyến gateway quản trị `/admin/document-templates/**`, `/admin/retention-legal-holds/**` (T4.C1 → T4.3); L3 phép thử Kafka của `pricing-service` phụ thuộc thời gian (T1.8); L4 giá trị riêng của Cần Thơ viết cứng trong web, mobile, mẫu thông báo, `transaction-service` (M-22, `NB-04`); L5 `precheck` nhận hồ sơ đã công bố, `Article55Async` gửi bản tự kiểm cho công chứng. Ghi nhận G-01–G-12 |
| 4 | 4c' | T4.26 | Đã hợp nhất vào `moc-4` (`290b33d`) | `m4/T4.26` | Sửa L3 (`pricing`), L5 (`Article55Async` dùng `Article55Service.Effective`; `precheck` chỉ `draft`, `awaiting_supplement`, `CẦN CHỐT: T4.26-PRECHECK-STATES`), L4 phần `transaction-service` (`Finance:TreasuryName` không mặc định trong mã) |
| 4 | 4c' | T4.27, T4.28, T4.30 | Đã hợp nhất vào `moc-4` (`afc00d1`, `170197f`, `f6ed025`) | `m4/T4.27`, `m4/T4.28`, `m4/T4.30` | Sửa L4: web (khoá lúc chạy `LOCALITY_NAME`…`MAP_INITIAL_BOUNDS`), ứng dụng điện thoại (`EXPO_PUBLIC_*`, `app.config.ts`, sinh lại kiểu API — G-01), T4.30 thống nhất tên khoá mobile với web |
| 4 | 4c' | T4.29 | Đã hợp nhất vào `moc-4` (`83a18fe`) | `m4/T4.29` | Sửa L4 phần `notification-service` (`GDDD_LOCALITY_NAME`, `GDDD_LOCALITY_SHORT_NAME`, `GDDD_REGISTRY_OFFICE_NAME`, `GDDD_SUPPORT_HOTLINE`; biến mẫu `{{platform_name}}`…), G-09 (`TestKafkaAlertToAuditLog`) |
| 4 | 4c' | T4.25 | Đã hợp nhất vào `moc-4` (`85ab93f`) | `m4/T4.25` | Sửa L1 (`reporting-init` trong `make up-v2`), L2 (tuyến gateway quản trị `/admin/document-templates*`, `/admin/retention-legal-holds*`), G-02 lần 1 (nạp mẫu thông báo cho cụm dev), G-03 lần 1 (lịch báo cáo định kỳ giả lập); giá trị riêng bản triển khai cho mẫu thông báo và `Finance__TreasuryName` (`c13ebc0`, `0034706`, `90ba39b`) |
| 4 | 4c' | T4.C4 | Đã hợp nhất vào `moc-4` (`9597169`, `9157991`) | `m4/T4.C4` | Hợp đồng sau V4 lần 1 (đề xuất của tài liệu): `QT-PC1`, `QT-PC2` (tiền kiểm chỉ `draft`, `awaiting_supplement`, `422 CASE_INVALID_TRANSITION`; kết luận chính thức thắng bản tự kiểm khi hiển thị và gửi công chứng), `CC-237`; docs/10 mục 10.8.5 bảng khoá cấu hình nhận diện theo bản triển khai; OpenAPI, proto bỏ con số và tên riêng địa phương (tiêu đề, `servers` dùng biến, ví dụ ghi giả lập); danh sách chi nhánh công khai gộp vào `CC-132`; `transaction` V014 cột `seq` identity cho `case_state_history`, `system_setting_history`, `case_assignment`, `complaint_response` (docs/03 mục 2.8), phép thử T74 (219 dòng `ERROR`); bảng này. `0834224` sinh lại `libs/go/gen` theo proto T4.C4 |
| 4 | 4c' | T4.31 | Đã hợp nhất vào `moc-4` (`34cc750`) | `m4/T4.31` | `transaction-service`: thứ tự lịch sử theo `seq` (V014), khoá dòng cha khi ghi lịch sử, bỏ mặc định `two_level_approval_vnd` và `Finance:TreasuryName` trong mã (L4, G-03 phần `transaction-service`) |
| 4 | 4c' | T4.32 | Đã hợp nhất vào `moc-4` (`f01273e`) | `m4/T4.32` | Sinh lại kiểu API web/mobile theo hợp đồng T4.C4; lược đồ ứng dụng mobile mặc định trung tính (`DEFAULT_APP_SCHEME`) |
| 4 | 4c' | T4.33 | Đã hợp nhất vào `moc-4` (`3d1a431`) | `m4/T4.33` | `testTimeout` 20 s cho phép thử Jest mobile lần chạy lạnh sau `--clearCache`; không nới assert |
| 4 | 4c | V4 lần 2 | **Đạt** | `v4/lan-2` (hợp nhất `moc-4` `6a69925`, `main` `76e9b44`) | `reports/V4-lan-2.md` (commit `519e006`): L1–L5 đã sửa và kiểm lại; không vi phạm luật cứng, không lỗi hợp đồng mới; ghi nhận G-01–G-08 không chặn; mobile tạm gác theo quyết định người dùng 17/12/2026 (G-02). `moc-4` đã hợp nhất vào `main` và đẩy |
| 4 | 4c' | T4.C5 | Đã hợp nhất vào `main` (`c78cc38`, commit `2ddca61`) | `m4/T4.C5` | Cập nhật `docs/13` (mục 13.10, bảng này), `docs/12` (ghi chú trạng thái các `CC` còn mở ở V4 lần 2) và `BAN-GIAO.md` sau V4 lần 2 ĐẠT |
| 4 | 4d' | T4.34 | Đã hợp nhất vào `main` (`b174c0f`, commit `7c4de30`) | `m4/T4.34` | Sửa G-01 (`T25gTests` chờ có điều kiện) và phần G-04 của `transaction-service`: `GET /cases/{id}` công dân trả `destroyed_at`/`download_url` theo `QT-RT11` (`T434CaseDocumentTests`) |
| 4 | 4d' | T4.36 | Đã hợp nhất vào `main` (`f5424fa`, commit `c6f7c52`) | `m4/T4.36` | Workflow CI dựng/đẩy ảnh `gddd/db-migrate` (GHCR), `make workflows-check` vào `make check`; dev seed thêm `admin_unit_mapping` giả lập (G-06) |
| 4 | 4d' | T4.35 | Đã điều tra xong, không đổi mã (nhánh `510feae`, không hợp nhất `main`) | `m4/T4.35` | Điều tra G-05 của V4 lần 2: `blockchain-service` đúng tài liệu (không sửa mã); lỗi `record_id` lặp ở bên phát `legal_data_change`; hợp đồng `record_id` làm rõ ở T4.C6 (docs/09 mục 9.6) |
| 4 | 4d' | T4.C6 | Đã hợp nhất vào `main` (`2ac8454`, commit `0916049`) | `m4/T4.C6` | Hợp đồng sau V4 lần 2 (đề xuất của tài liệu): G-03 bỏ giá trị khởi tạo `two_level_approval_vnd` (`transaction` V015, JSON null, `specs/kiem-thu-rang-buoc.sql` T75, tổng 220 dòng `ERROR`); G-04 thêm `PUT /admin/document-types/{code}/retention-policy` (`QT-RT6b`, `DocumentTypeRetentionPolicyWrite`, `DocumentType.retention_policy_code`); docs/09 mục 9.6 bảng `record_type \| record_id \| source_table` làm rõ `record_id` là id bản ghi quyết định (tiền lệ `sync_error_resolution`), không dùng id đối tượng cho `legal_data_change` và `retention_legal_hold`; cập nhật `docs/02`, `docs/03`, `docs/04`, `docs/12`, `db/README`; sinh lại `specs/schema.sql`, `specs/openapi.yaml` |
| 4 | 4d' | T4.37 | Đã hợp nhất vào `main` (`35c4f71`, commit `aa4c105`) | `m4/T4.37` | Sửa G-05 phía phát: `land-parcel-service` (đồng bộ iLIS, xác nhận đơn vị hành chính, văn bản ngăn chặn, xử lý lỗi đồng bộ) và `transaction-service` (mở/đóng tranh chấp tiền cọc) mỗi quyết định một `record_id` theo docs/09 mục 9.6; kiểm thử tích hợp hai quyết định trên cùng đối tượng ghi hai `record_id` |
| 4 | 4d' | T4.38 | Đã hợp nhất vào `main` (`490a113`, commit `541a333`) | `m4/T4.38` | `AuditRecorder.Record` nhận `auditId` cấp trước và chặn `sync_error_resolution` có `record_id` khác audit id (docs/09 mục 9.6); `FinanceRecorder`/`ReconciliationService` dùng chung audit id (`QT-I9`); fixture `transaction` đặt ngưỡng `two_level_approval_vnd` giả lập do V015 JSON null |
| 4 | 4d' | T4.39 | Đã hợp nhất vào `main` (`ed87510`, commit `6d37ac0`) | `m4/T4.39` | Hiện thực `PUT /api/v1/admin/document-types/{code}/retention-policy` theo T4.C6 (`QT-RT6b`: quyền `retention.policy.update`, `If-Match` là `version` của `document_type`, ghi `audit_log` `config_change`, trả `DocumentType` kèm `ETag`); `DocumentType.retention_policy_code`; `record_id` riêng cho từng quyết định đặt/gỡ cờ giữ lại (`legal_data_change`) |
| 4 | 4d' | T4.40 | Đã hợp nhất vào `main` (`62022a9`, commit `a8088b4`) | `m4/T4.40` | Dev seed đặt `two_level_approval_vnd = 5000000000` đồng (giả lập, không phải ngưỡng chính thức) khi giá trị còn null, ghi `system_setting_history` `applied` nhãn `dev-seed (giả lập)`; cập nhật `infra/compose/README.md` |

**Endpoint có trong hợp đồng mà service chưa hiện thực** (task T3.C0, từ ghi nhận G-NOT-YET của báo cáo V2 lần 5). Web gọi các đường này từ Mốc 2 và nhận `404` có vỏ lỗi đúng; tới khi task được gán hợp nhất, web hiển thị trạng thái "chưa có" thay vì báo lỗi. Gán task là đề xuất của điều phối, không phải bản chốt.

| Đường dẫn (tiền tố `/api/v1`) | Service | Task | Ghi chú |
|---|---|---|---|
| `/admin/integrations`, `/admin/integrations/{code}`, `/admin/integrations/{code}/verbose-logging`, `/admin/integrations/api-calls`, `/admin/integrations/api-calls/{id}`, `/admin/integrations/api-calls/export` | `integration-gateway` | T3.1 | Màn A-01, A-06, A-11, A-14, Ngăn chặn; web phía A-11, A-14 ở T3.3 |
| `/cases/{id}/fee-estimate`, `/cases/{id}/fees`, `/payment-orders`, `/payment-orders/{id}`, `/payment-orders/{id}/transactions`, `/cases/{id}/escrow`, `/me/receipts`, `/me/receipts/{id}/download` | `transaction-service` | T3.2 | G-FEE của V2 lần 5; web ở T3.3 |
| `/admin/escrow`, `/admin/escrow/summary`, `/admin/escrow/{id}/movements`, `/admin/reconciliations`, `/admin/reconciliations/run`, `/admin/reconciliations/{id}/resolve` | `transaction-service` | T3.2 | Đối soát Kho bạc; `integration-gateway` đã dẫn tới `/admin/reconciliations/{id}/resolve` (`QT-I7`, `CC-175`) |
| `/admin/cases/{id}/start-registration`, `/admin/cases/{id}/complete-registration`, `/admin/escrow/{id}/dispute`, `/admin/escrow/{id}/dispute/close` | `transaction-service` | Chưa có task (thêm ở T3.C1) | Logic đã có ở T3.2 (`CaseStepCommands.StartRegistrationAsync`, `CompleteRegistrationAsync`, `EscrowCommands.OpenDisputeAsync`, `CloseDisputeAsync`), cần phơi đường dẫn theo `QT-F14`–`QT-F17`. Đề xuất gộp vào T3.4 (cùng service) hoặc một task sửa T3.2 trước V3. Điều phối viên quyết |
| `/complaints`, `/complaints/{id}`, `/complaints/{id}/appeal`, `/admin/complaints`, `/admin/complaints/{id}/assign`, `/admin/complaints/{id}/responses` | `transaction-service` | T4.5 | Phản ánh, kiến nghị, khiếu nại, tố cáo; web ở T4.7 |
| `/me/privacy-requests`, `/me/privacy-requests/{id}`, `/me/data-export`, `/me/deletion-request`, `/admin/privacy-requests/**` | `identity-service` | T4.2 | Thời hạn 72 giờ liên tục, không nới được |
| `/me/delegations`, `/me/delegations/{id}`, `/admin/delegations/{id}/verify` | `identity-service` | Đã hiện thực trong task luồng uỷ quyền công dân (đề xuất `T3.C0-DELEGATIONS`, `QT-ID7`, `QT-ID8`) | Trước đây chưa có task và chặn bởi `CẦN CHỐT: T3.C0-DELEGATIONS`; đã bổ sung hợp đồng và luồng: `identity` V006 (`delegation.verified_at`, quyền `delegation.verify`), RPC `DocumentService.StoreDelegationDeed`, `AccessService.GetDelegation`, `CaseAccessService.GetCaseAccessContext.created_via_delegation_id`, `POST /admin/delegations/{id}/verify`. `AC-047` vẫn chờ Văn phòng Đăng ký đất đai trả lời (`CC-83`) |
| `/me/saved-listings`, `/me/saved-listings/{listing_id}` | `transaction-service` (bảng định tuyến chương 04 mục 1.9, bảng `saved_listing`) | Chưa có task: `CẦN CHỐT: T3.C0-SAVED-LISTINGS` | Không task Mốc 3, Mốc 4 nào nêu tin đã lưu. Đề xuất: T3.4 (cùng `transaction-service`, đợt 3b, sau T3.2) hoặc T4.5. Điều phối viên quyết |
| `/cases/{id}/intake-receipt` | `transaction-service` phục vụ đường dẫn (đã có); `document-service` sinh PDF | T4.3 phần sinh PDF, chặn bởi `CC-170` | Đường dẫn đã trả `404` `not_generated` đúng hợp đồng vì bước tiếp nhận chưa sinh tệp: mẫu giấy tiếp nhận chưa chốt (`CC-170`). Khi có mẫu: `document-service` sinh và ký (T4.3, biểu mẫu), `transaction-service` gắn khoá tệp vào dòng `receive` (task `transaction-service` cùng đợt) |
| `/admin/auth/logout` | `identity-service` | Chưa có task: `CẦN CHỐT: T3.C0-OFFICER-LOGOUT` | Thêm ở T3.C0 (`QT-SS10`); logic đã có (`SessionManagement.LogoutAsync`), cần phơi đường dẫn và tuyến gateway quản trị. Đề xuất: task nhỏ `identity-service` cùng `platform-infra` ở đợt 3a hoặc T4.2 |

Việc còn mở sau Mốc 0, không thuộc T0.8:

*Cập nhật ở T1.C3:* ba gạch đầu dòng đầu (RLS, tài khoản CSDL và `GRANT` theo service, giới hạn chặn ở tầng CSDL) và G1, G2, G6 đã làm ở T1.C1, trước V2 như kế hoạch. Danh sách dưới giữ nguyên để truy vết.

- **Row level security và tách quyền `system_admin` ở tầng CSDL** (CLAUDE.md ràng buộc 9 và 10; chương 06 mục 4 và mục 7.1 lớp 2): `db/` chưa có `CREATE POLICY` nào, chưa có tài khoản CSDL riêng cho từng service. Cần một task `contract-owner` riêng, phải xong **trước khi đóng V2**.
- Tài khoản CSDL và `GRANT` theo schema cho từng service (`db/README.md` mục "Chưa làm trong T0.3").
- Giới hạn của chặn ở tầng CSDL (ràng buộc 6, ràng buộc 2): siêu người dùng hoặc chủ bảng bỏ qua được trigger bằng `session_replication_role = replica` hoặc gỡ ràng buộc bằng `ALTER TABLE`. Giải bằng tài khoản CSDL riêng từng service, không phải chủ bảng (gạch đầu dòng trên); phải xong trước V2.
- Ghi nhận của V0 lần 3 (`reports/V0-lan-3.md`), gom vào task tăng cường CSDL trước V2: G1 — ràng buộc dạng tên khoá `system_setting.key ~ '^[a-z][a-z0-9_]*$'` (chặn khoá giả dạng bằng chữ Kirin); G2 — cân nhắc thêm `tsa`, `timestamp` vào nhóm từ khoá sổ cái (không thêm `sign`); G6 — `specs/kiem-thu-rang-buoc.sql` dòng in "8 lenh" ở T22 đổi thành 9.
- `CẦN CHỐT: T0.8-ANCHOR-INTERVAL-MAX`: cận trên của `anchor_batch_interval_seconds` ở tầng CSDL (gắn D-06), chủ đầu tư trả lời.
- Đã xử lý (ghi lại để khỏi tìm): câu "chương 02 và 10 còn ghi NestJS" ở mục 13.1 và câu "`specs/schema.sql` khi chưa tách" ở `.claude/agents/*.md` đã bỏ (commit `0790593`); câu "Chương 02 còn ghi NestJS ... cho tới khi task T0.1 xong" ở `.claude/agents/*.md` bỏ ở T0.8b.
