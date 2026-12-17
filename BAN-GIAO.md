# Bàn giao tình trạng — Sàn giao dịch đất đai TP Cần Thơ

Ngày bàn giao: 17/12/2026. Người bàn giao: phiên điều phối Claude Code. Người nhận: Codex (hoặc phiên khác).

Đọc theo thứ tự: tệp này → `CLAUDE.md` (luật cứng, quy ước, lệnh kiểm) → `docs/13-ke-hoach-thuc-thi.md`
(kế hoạch theo mốc, bảng trạng thái 13.14) → `reports/V4.md` (nghiệm thu gần nhất).

## 1. Đang ở đâu

| Nhánh | Trạng thái |
|---|---|
| `main` (`d1f3ecb`, đã đẩy) | Mốc 0–3 xong, Mốc 3 nghiệm thu ĐẠT (`reports/V3-lan-3.md`) |
| `moc-4` (`3d1a431`, **chỉ có ở máy này, chưa đẩy**) | Mốc 4 + nhánh sổ cái Besu (ĐẠT, `reports/VB.md`). V4 lần 1 **KHÔNG ĐẠT** (`reports/V4.md`); đã sửa L1–L5 (T4.25–T4.33 đã hợp nhất), **đang chạy V4 lần 2** (verifier `ad04e64b187eed082`, nhánh `v4/lan-2`) |
| `moc-2`, `moc-3` (đã đẩy), `nhanh-besu` (local) | Đã hợp nhất, không cần đụng |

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

1. **Đang chạy: V4 lần 2** trên `moc-4` theo `docs/11` mục 11.6 và `docs/13` mục 13.10 (tiêu chí đầy đủ ở
   `reports/V4.md`): build + test toàn bộ (6 .NET, 3 Go + libs + 10 mock, web, helm, ETL, db-migrate), hợp đồng
   sạch (kiểm thử ràng buộc kỳ vọng **219** ERROR), cụm `v4b` + smoke + luồng 7 bước, chức năng Mốc 4 qua API
   thật, bản triển khai thứ hai (`trien-khai-mau`), màn hình web so artboard, luật cứng 1–12. Ghi
   `reports/V4-lan-2.md`. (Mobile bỏ qua trong lượt này theo quyết định tạm gác mobile.)
2. Nếu V4 lần 2 ĐẠT: `git checkout main && git merge --no-ff moc-4`, đẩy `main` và `moc-4`.
3. Treo (không chặn V4, nên làm sau): CI dựng/đẩy ảnh `gddd/db-migrate`; CR tầng dữ liệu staging/prod trong
   `infra/helm`; endpoint công khai danh sách chi nhánh (CC-132); data-quality và kết xuất chi tiết còn 503
   (CC-234, CC-180); các `[CẦN CHỐT]` trong `docs/12` (234 mục, mới nhất CC-237); mobile (tạm gác, làm sau cùng).

Đã xong và hợp nhất `moc-4` (T4.25–T4.33): L1–L5 sửa xong; T4.31 dùng cột `seq` và bỏ ngưỡng 10 tỷ/tên Kho bạc
viết cứng trong mã; T4.33 đặt `testTimeout` 20 s cho jest mobile, lần chạy lạnh đạt 79/79.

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
