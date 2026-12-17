# Bàn giao tình trạng — Sàn giao dịch đất đai TP Cần Thơ

Ngày bàn giao: 17/12/2026. Người bàn giao: phiên điều phối Claude Code. Người nhận: Codex (hoặc phiên khác).

Đọc theo thứ tự: tệp này → `CLAUDE.md` (luật cứng, quy ước, lệnh kiểm) → `docs/13-ke-hoach-thuc-thi.md`
(kế hoạch theo mốc, bảng trạng thái 13.14) → `reports/V4.md` (nghiệm thu gần nhất).

## 1. Đang ở đâu

| Nhánh | Trạng thái |
|---|---|
| `main` (`62022a9`, đã đẩy) | **Mốc 0–4 xong.** Mốc 3 nghiệm thu ĐẠT (`reports/V3-lan-3.md`); Mốc 4 nghiệm thu **ĐẠT** ở V4 lần 2 (`reports/V4-lan-2.md`, commit `519e006`), đã hợp nhất `moc-4` vào `main` và đẩy `main`, `moc-4` lên GitHub |
| `moc-4` (`6d7b0be`, đã đẩy) | Đầy đủ Mốc 4 + nhánh sổ cái Besu (ĐẠT, `reports/VB.md`) |
| `moc-2`, `moc-3`, `nhanh-besu` (local) | Đã hợp nhất, không cần đụng |

**Mobile:** đã xong các task Mốc 4 (T4.6, T4.18, T4.28, T4.30, T4.32, T4.33). Theo quyết định người dùng
17/12/2026: **tạm gác mobile, làm sau cùng** — không làm thêm/không kiểm lại mobile cho đến khi các phần khác
xong.

Cách làm: mỗi task một nhánh `m4/<mã>` tách từ `moc-4`, `git merge --no-ff` vào `moc-4`; cuối mốc chạy
nghiệm thu theo `docs/11` mục 11.6; ĐẠT mới hợp nhất `moc-4` → `main` và đẩy. `contracts/`, `db/`, `specs/`,
`docs/` chỉ sửa trong task "hợp đồng" riêng (T4.Cn).

**Mức kiểm tra (gọn lại từ 17/12/2026):**
- Người làm task tự chạy build + test của phần mình sửa **một lần**, báo kết quả. Không chạy lặp 2–10 lần, trừ
  khi đang điều tra một test chập chờn cụ thể.
- Khi hợp nhất: **không chạy lại toàn bộ bộ test** đã chạy ở task. Chỉ build lại phần bị đổi nếu lần merge có
  xung đột hoặc đụng thư viện dùng chung (`libs/`, `contracts/`, `db/`); khi đó chạy test đơn vị của phần bị ảnh
  hưởng.
- Task hợp đồng: chạy năm script + `buf lint` + kiểm OpenAPI; chỉ nạp PostGIS thật và kiểm thử ràng buộc khi
  có đổi `db/`. Điều phối viên không chạy lại các lệnh này sau khi hợp nhất.
- Không chạy nghiệm thu thu hẹp giữa chừng ("lần 3 chỉ kiểm lỗi X"); sửa xong lỗi thì để nghiệm thu cuối mốc
  kiểm luôn.
- Lỗi do máy tải (Testcontainers không dựng được container, timeout khởi động) thì chạy lại một lần; không mở
  task điều tra trừ khi lặp ở lần chạy sạch.
- **Giữ nguyên, không bỏ:** 12 luật cứng trong `CLAUDE.md`; nghiệm thu cuối mốc (build + test toàn bộ, cụm thật,
  luồng nghiệp vụ, màn hình); kiểm hợp đồng khi đổi `contracts/` hoặc `db/`; không có cờ tắt ghi mốc.

## 2. V4 lần 1 — lỗi chặn và tình trạng sửa

| Lỗi | Nội dung | Đã sửa ở |
|---|---|---|
| L1 | `make up-v2` không tạo DB ClickHouse `reporting` → reporting `/readyz` 503 | T4.25 (`85ab93f`) |
| L2 | Gateway quản trị thiếu tuyến `/admin/document-templates*`, `/admin/retention-legal-holds*` | T4.25 (+ kiểm tĩnh tuyến trong `make check`) |
| L3 | Test pricing đọc Kafka trước khi có topic | T4.26 (`290b33d`) — dưới tải nặng fixture Postgres vẫn có lúc hỏng |
| L4 | Giá trị riêng Cần Thơ viết cứng (M-22) | T4.26–T4.30, T4.32 (web/mobile/notification/transaction đọc cấu hình; bảng khoá ở `docs/10` mục 10.8.5) |
| L5 | `Article55Async` chọn bản tự kiểm thay kết luận chính thức; precheck không kiểm trạng thái | T4.26 (QT-PC1, QT-PC2 ở docs/04) |

Ghi nhận khác đã xử lý: mẫu thông báo tự nạp khi dựng cụm (T4.25), lịch báo cáo định kỳ giả lập (T4.25),
đồng hồ WSL2 bị NTP kéo lùi ~2 s làm đảo thứ tự lịch sử (T4.23, T4.24; thêm cột `seq` ở T4.C4).

## 3. Việc còn lại, theo thứ tự

**Mốc 4 đã ĐẠT (V4 lần 2, `reports/V4-lan-2.md`)** và đã hợp nhất `moc-4` vào `main` (`76e9b44`), đẩy `main`, `moc-4`.
V4 lần 2 đã kiểm: .NET 7 bộ, Go 3 service + libs + 10 mock, web 603/603, helm 791 tài nguyên, db-migrate 73
migration + 219 ERROR, ETL `PASS=41`, 5 script hợp đồng + buf + OpenAPI, cụm `v4b` + smoke 110 đạt, luồng 7
bước chuyển nhượng/thừa kế, toàn bộ chức năng Mốc 4 qua API thật, 16 màn web Mốc 4 so artboard, luật cứng 1–12.
Mobile bỏ qua trong V4 lần 2 theo quyết định tạm gác.

Đã làm sau V4 lần 2 (đều hợp nhất `moc-4` và `main`, đã đẩy):
- T4.C5: `docs/13` bảng 13.14 ghi V4 lần 2 Đạt; `docs/12` ghi nhận trạng thái.
- T4.34: G-01 test document chập chờn (chờ có điều kiện); G-04 `GET /cases/{id}` trả `destroyed_at`, `download_url` null.
- T4.35/T4.37: G-05 — blockchain đúng tài liệu; bên phát (land-parcel, transaction) dùng id quyết định làm `record_id`
  (mỗi quyết định `Guid.CreateVersion7()`, docs/09 §9.6); T4.38 sửa `AuditRecorder` + `sync_error_resolution` dùng
  `audit_id` = `resolution_audit_log_id`.
- T4.36: workflow CI `db-migrate.yml` dựng/đẩy ảnh `gddd/db-migrate` (GHCR); `make workflows-check` vào `make check`;
  dev seed thêm 2 dòng `admin_unit_mapping` giả lập (A-13).
- T4.C6: bỏ ngưỡng 10 tỷ khỏi seed (`transaction` V015 → JSON null; kiểm thử ràng buộc kỳ vọng **220** ERROR);
  thêm `PUT /api/v1/admin/document-types/{code}/retention-policy` (OpenAPI + docs; `QT-RT5a`, `QT-RT6b`);
  docs/09 §9.6 ghi rõ `record_id` cho mọi `record_type`; cập nhật docs/02, 03, 04, 12, 13.
- T4.39: document hiện thực `PUT /admin/document-types/{code}/retention-policy`; sửa `record_id` cờ giữ lại (đặt/gỡ).
- T4.40: dev seed đặt `two_level_approval_vnd = 5000000000` (giả lập) kèm lịch sử; `make up-v2` + `make smoke-v2`
  trên cụm `t440` đạt 110/0/0.

Việc còn treo (không chặn Mốc 4):
1. `docs/13` 13.14 cập nhật các task T4.34–T4.40/T4.C6 (contract-owner, nhỏ).
2. Treo từ trước: CR tầng dữ liệu staging/prod trong `infra/helm`; endpoint công khai danh sách chi nhánh (CC-132);
   data-quality và kết xuất chi tiết còn 503 (CC-234, CC-180); các `[CẦN CHỐT]` trong `docs/12` (mới nhất CC-237);
   các lệch artboard nhỏ ở G-07.
3. **Mobile (làm sau cùng): ĐẠT** — `reports/V4-mobile-lan-2.md` (lần 2, sau T4.42; lần 1 KHÔNG ĐẠT ở
   `reports/V4-mobile.md` với L1–L3 đã sửa): typecheck, lint, `npx jest --clearCache && npm test` 83/83,
   bundle Android/iOS, export web với bộ biến mẫu (0 "Cần Thơ"), L1 phí tạm tính cập nhật sau lưu giá, L2
   vùng chạm ≥ 44px, L3 chữ ≥ 13px, 15 ảnh `reports/screens/V4-mobile-lan-2/` so artboard M-*. Không còn việc
   mobile nào treo.

## 4. Lệnh kiểm nhanh

```bash
# hợp đồng (mọi lệnh thoát 0)
python3 -I kiem-tra-ten.py && python3 -I kiem-tra-doi-chieu.py && \
python3 -I contracts/events/kiem-tra-su-kien.py && python3 -I contracts/proto/kiem-tra-enum.py && \
python3 -I kiem-tra-ghi-moc-tuc-thoi.py
GOTOOLCHAIN=local bash libs/go/scripts/gen-proto.sh --check
GOTOOLCHAIN=local make check                      # mocks gofmt, compose config, sự kiện, tuyến gateway
bash infra/helm/kiem-tra.sh /tmp/helm-out         # chart + ArgoCD + kubeconform (cần docker)
make db-migrate-test
# service .NET: cd services/<tên> && dotnet build <Tên>.slnx && dotnet format <Tên>.slnx --verify-no-changes && dotnet test tests/<bộ>
# service Go:   cd services-go/<tên> && GOTOOLCHAIN=local go build ./... && go vet ./... && go test -race ./...
# web:          cd web && pnpm install --frozen-lockfile && pnpm gen:api && pnpm lint && pnpm typecheck && pnpm test && pnpm build:admin && pnpm build:citizen
# mobile:       cd mobile && npm ci && npm run typecheck && npm run lint && npx jest --clearCache && npm test
# cụm:          make up-v2 COMPOSE_PROJECT=<tên> WAIT_TIMEOUT=1800 && make smoke-v2 COMPOSE_PROJECT=<tên>; make down-v2 COMPOSE_PROJECT=<tên>
```

## 5. Lưu ý môi trường

- Máy WSL2: đồng hồ bị NTP kéo lùi vài giây — đừng dựa thứ tự vào giờ hệ thống (dùng `seq`/`WriteOrderClock`).
- Testcontainers hay hỏng ở bước dựng container khi máy tải nặng; chạy lại trước khi kết luận lỗi mã.
- Docker trên máy có container của dự án khác (`deploy-*`, `mcp-jira`, `bgw-*`, `giapha-db`, `confluent-local`,
  `lotus-*`, `pos_*`): **không đụng**. Chỉ dọn container/volume bạn tạo.
- Go: luôn `GOTOOLCHAIN=local` (Go 1.25.7). Không commit khoá Besu (`infra/besu/generated/` đã gitignore).
- Commit theo conventional commits, thông điệp tiếng Việt như lịch sử hiện có.
