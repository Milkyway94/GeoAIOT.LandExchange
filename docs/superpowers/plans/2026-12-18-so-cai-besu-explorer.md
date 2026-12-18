# Sổ cái Besu thật + màn Sổ cái minh bạch + Blockscout — kế hoạch thực thi

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Đưa mạng Besu thử nghiệm thật lên máy chủ demo, ghi mốc qua Pha 2a rồi cutover Pha 2b, mở API/trang “Sổ cái minh bạch” công khai và dựng Blockscout trên subdomain riêng.

**Architecture:** Tận dụng `infra/besu` + adapter Besu đã có trong `services-go/blockchain`; chỉ thêm API đọc công khai trong `blockchain-service`, route APISIX, trang Next.js `/so-cai`, cấu hình compose/network và cụm Blockscout tối giản phía sau nginx host. Docs/OpenAPI đổi trước qua `contract-owner`; mọi việc triển khai/demo chạy trên `landexchange-dev` + `gddd-besu` + `gddd-explorer`.

**Tech Stack:** Hyperledger Besu 24.12.2 (IBFT 2.0), Solidity `AnchorRegistry`, Go 1.25 (`blockchain-service`), SQL PostgreSQL 16, APISIX 3.14, Next.js 14/React 18/Vitest, Blockscout 9.x (backend/frontend/Postgres/Redis), Docker Compose, nginx/certbot.

**Spec:** `docs/superpowers/specs/2026-12-18-so-cai-besu-explorer-design.md`

## Global Constraints

- Không mở RPC Besu (`28545` hoặc cổng mới) ra Internet; chỉ bind `127.0.0.1`; không thêm cổng công khai ngoài 80/443.
- API/UI công khai chỉ trả `network='besu'`, `status='confirmed'`: `network`, `block_number`, `tx_hash`, `merkle_root` (hex `0x`), `event_count`, `chain_id`, `confirmed_at`; **không** trả `id`, `anchor_group_id`, `anchor_mode`, `anchor_role`, `record_hash`, người thực hiện/target/mã hồ sơ.
- Không thêm cờ/biến/nút tắt ghi mốc; không sửa/xoá `blockchain_anchor`, `anchor_record_link`, `transaction_hash_chain`, `audit_log`; không tạo NFT/token hoá đất; không backfill lô local cũ.
- Chain ID thử `92612`; block `5s`; `GDDD_ANCHOR_BATCH_INTERVAL_SECONDS=60` cho demo; `GDDD_BESU_CONFIRMATIONS=1`; `GDDD_ANCHOR_IMMEDIATE_TYPES` giữ đủ năm loại hiện có.
- Khoá Besu chỉ sinh trên máy chủ (`make besu-keygen`), nằm ở `infra/besu/generated/` (gitignore), không vào repo/chat; khoá `quan-tri` không mount vào cụm; bản sao `ghi-moc` cho container `nonroot` uid `65532`, mode `400`.
- Chỉ `contract-owner` được sửa `docs/`, `contracts/`, `specs/`, `db/`. Mọi thay đổi tài liệu/hợp đồng phải chạy lại kiểm tra hợp đồng và sinh lại bản gộp liên quan.
- Mỗi task triển khai trong worktree riêng theo nhánh mốc; trước khi bắt đầu kiểm `git log`, nếu thiếu commit của task phụ thuộc thì `git reset --hard` về nhánh mốc/main đã hợp nhất.
- Tên miền Blockscout mặc định `explorer.exchange.geoaiot.vn`; deploy nội bộ trước, bật nginx/TLS khi DNS sẵn sàng.
- Máy chủ demo: SSH root, docker; thư mục deploy `/home/dev/geoiot.exchange/sandat-deploy-dev` (có `.env.dev`, `infra/compose`), project `landexchange-dev` chạy profile `v2`.

## Review Focus

1. API công khai lọt trường nội bộ hoặc lọt lô `pending`/`local_hash_chain` — test handler + store khóa đúng tập trường và bộ lọc `network='besu' AND status='confirmed'`.
2. `blockchain-service` từ chối khởi động khi `system_setting` lệch env (EV-07) hoặc thứ tự đổi cấu hình Pha 2b bị kẹt `same_as_secondary` — kiểm thứ tự đề xuất/duyệt/env/restart ở Task 8.
3. Blockscout gọi API Besu không có (trace/debug, WS) làm indexer lỗi vòng lặp hoặc quá tải RPC — tắt trace theo env Blockscout, chỉ HTTP, kiểm log backend và block tăng trong Task 7.
4. Khi thiếu `EXPLORER_BASE_URL` (cấu hình lúc chạy qua `runtimeConfig`) trang `/so-cai` không được render link rỗng; khi có thì URL phải đúng `…/tx/{tx_hash}` và `rel="noopener noreferrer"` — test helper/runtime config ở Task 4.
5. Container `blockchain-service` (uid 65532) không đọc được tệp khoá `400` hoặc RPC bind nhầm ra `0.0.0.0` — kiểm log service + `ss -ltn` trên máy chủ ở Task 5.

---

### Task 1: Cập nhật đặc tả, OpenAPI và tài liệu công khai sổ cái (`contract-owner`)

**Files:**
- Modify: `contracts/openapi/blockchain-service.openapi.yaml` (thêm đường dẫn & schema mới dưới tag `public-ledger`)
- Modify: `docs/04-api.md` (mục API công khai sổ cái; sửa câu cấm công khai `tx_hash`/số khối)
- Modify: `docs/07-man-hinh.md` (thêm màn C-23 “Sổ cái minh bạch”, `/so-cai`; sửa câu cấm ở UI-13/ghi chú C-04 nếu còn)
- Modify: `docs/09-bao-mat.md` (bảng dữ liệu công khai: `tx_hash`, `block_number`, `merkle_root`, `event_count`, `chain_id`, `confirmed_at`; giữ cấm nội dung hồ sơ/PII/người thực hiện)
- Regenerate: `specs/openapi.yaml` bằng `python3 contracts/openapi/gop-openapi.py`

**Interfaces:**
- Produces:
  - `GET /api/v1/ledger/anchors` — public, query `page` (mặc định 1), `page_size` (1..50, mặc định 20), `block_number` (số nguyên ≥ 0, tuỳ chọn), `tx_hash` (`^0x[0-9a-fA-F]{64}$`, tuỳ chọn). Chỉ trả lô `besu` + `confirmed`, sắp xếp `block_number DESC, confirmed_at DESC`. Trả `{"data": [PublicLedgerAnchor], "meta": {"page","page_size","total_items","total_pages"}}`; tham số lạ/không hợp lệ trả `400 VALIDATION_FAILED`.
  - `GET /api/v1/ledger/anchors/{tx_hash}` — public; trả `{"data": PublicLedgerAnchor}` hoặc `404 NOT_FOUND`; `tx_hash` sai định dạng `400 VALIDATION_FAILED`.
  - `PublicLedgerAnchor`: bắt buộc `network` (const `"besu"`), `block_number` (integer), `tx_hash` (string), `merkle_root` (string `0x` + 64 hex), `event_count` (integer), `chain_id` (string), `confirmed_at` (date-time ISO 8601); `additionalProperties: false`.
  - Ghi rõ trong docs: API/UI công khai chỉ trả bộ trường trên; cấm `id`, `anchor_group_id`, `anchor_mode`, `anchor_role`, `record_hash`, người thực hiện, target/hồ sơ, PII.

- [ ] **Step 1:** Thêm hai path và schema `PublicLedgerAnchor`, `PublicLedgerPageMeta` vào `contracts/openapi/blockchain-service.openapi.yaml`; bảo đảm response 400/404 dùng `common.yaml` giống các path public hiện có.
- [ ] **Step 2:** Cập nhật `docs/04`, `docs/07`, `docs/09` theo Interfaces; đổi các câu đang cấm tuyệt đối công khai `tx_hash`/số khối thành: “cổng công dân được xem sổ cái công khai đã lọc (C-23) với bộ trường ở trên; vẫn cấm nội dung hồ sơ/PII/người thực hiện”.
- [ ] **Step 3:** Chạy sinh bản gộp và kiểm hợp đồng:
  - `python3 contracts/openapi/gop-openapi.py`
  - `python3 -I kiem-tra-ten.py`
  - `python3 -I kiem-tra-doi-chieu.py`
  - `python3 -I contracts/events/kiem-tra-su-kien.py`
  - `docker run --rm -v "$PWD/contracts/proto:/workspace" -w /workspace bufbuild/buf lint`
  - `docker run --rm -v "$PWD:/w" -w /w python:3.12-slim sh -c "pip install -q openapi-spec-validator pyyaml && python -I contracts/openapi/kiem-tra-openapi.py"`
  Kỳ vọng: mọi lệnh thoát 0.
- [ ] **Step 4:** Commit: `git add docs/04-api.md docs/07-man-hinh.md docs/09-bao-mat.md contracts/openapi/blockchain-service.openapi.yaml specs/openapi.yaml && git commit -m "docs(contract): API công khai sổ cái Besu và màn C-23 Sổ cái minh bạch"`.

---

### Task 2: API đọc sổ cái công khai trong `blockchain-service` (`go-service`)

**Files:**
- Create: `services-go/blockchain/internal/store/public_anchors.go`
- Create: `services-go/blockchain/internal/store/public_anchors_test.go` (hoặc test tích hợp trong `internal/itest/ledgerpublic_test.go` theo hạ tầng test hiện có)
- Create: `services-go/blockchain/internal/ledgerpublic/handler.go`
- Create: `services-go/blockchain/internal/ledgerpublic/handler_test.go`
- Modify: `services-go/blockchain/cmd/blockchain-service/main.go` (đăng ký handler qua `httpapi.Routes`)

**Interfaces:**
- Consumes: Task 1 OpenAPI paths/fields; `store.Store` hiện có (`anchorCols`, `ledger.Network`, `ledger.Status`).
- Produces:
  - `store.PublicAnchor{Network string; BlockNumber int64; TxHash string; MerkleRoot []byte; EventCount int; ChainID *string; ConfirmedAt time.Time}`.
  - `store.PublicAnchorFilter{BlockNumber *int64; TxHash string}`.
  - `(*store.Store).ListPublicBesuAnchors(ctx context.Context, f store.PublicAnchorFilter, page, size int) ([]store.PublicAnchor, int, error)`.
  - `(*store.Store).GetPublicBesuAnchor(ctx context.Context, txHash string) (store.PublicAnchor, error)` (trả `pgx.ErrNoRows` khi không có).
  - `ledgerpublic.Handler{Store PublicLedgerStore; Logger *slog.Logger}` với `Register(mux *http.ServeMux)` đăng ký `GET /api/v1/ledger/anchors` và `GET /api/v1/ledger/anchors/{tx_hash}`.
  - Trong `main.go`: khởi tạo handler sau khi có `st *store.Store`; truyền `pl.Register` vào `httpapi.Routes(..., admin.Register, pl.Register)`.

- [ ] **Step 1:** Viết `handler_test.go` với fake store: `TestListAnchorsHidesInternalAndOnlyConfirmedBesu` (seed fake trả 1 `PublicAnchor`, assert JSON `data[0]` có đúng 7 khóa, không có `id`/`anchor_group_id`/`record_hash`/`anchor_role`; meta phân trang đúng), `TestListAnchorsValidatesParams` (`page_size=51`, `block_number=-1`, `tx_hash=abc` đều 400 `VALIDATION_FAILED`), `TestGetAnchorInvalidHash` (400), `TestGetAnchorNotFound` (404 `NOT_FOUND`).
- [ ] **Step 2:** Chạy `cd services-go/blockchain && go test ./internal/ledgerpublic` — kỳ vọng FAIL vì chưa có package/handler.
- [ ] **Step 3:** Viết `public_anchors.go`: thêm điều kiện cố định `network = 'besu' AND status = 'confirmed'`; `block_number`/`tx_hash` optional; `Get` chỉ trả khi `network='besu' AND status='confirmed'`; `List` trả total và limit/offset. Viết `handler.go`: parse/validate query đúng whitelist (`page`, `page_size`, `block_number`, `tx_hash`), format `merkle_root` = `0x` + hex 64 ký tự thường, `confirmed_at` = `time.Time` UTC (bỏ `ConfirmedAt == nil`); JSON lỗi qua `apperr.WriteHTTP` với `requestid` giống `adminapi` (hoặc helper tương đương); không ghi log nội dung lô/PII.
- [ ] **Step 4:** Gắn handler vào `main.go`; chạy `go test ./internal/ledgerpublic ./internal/config ./internal/store` và `go test ./...` từ `services-go/blockchain` — kỳ vọng PASS (test integration cần Docker nếu chạy cả itest).
- [ ] **Step 5:** Thêm test store (cùng package `store` hoặc `itest`) `TestPublicBesuAnchorQueryFiltersConfirmedBesu`: insert một dòng `besu` confirmed, một `besu` pending, một `local_hash_chain` confirmed; list chỉ trả đúng 1 dòng `besu` confirmed; filter `block_number`/`tx_hash` khớp; get bản pending/local trả ErrNoRows. Chạy test tương ứng PASS.
- [ ] **Step 6:** Commit: `git add services-go/blockchain/internal/ledgerpublic services-go/blockchain/internal/store/public_anchors.go services-go/blockchain/internal/store/public_anchors_test.go services-go/blockchain/cmd/blockchain-service/main.go && git commit -m "feat(blockchain): API công khai đọc lô ghi mốc Besu đã xác nhận"`.

---

### Task 3: Route APISIX công khai cho sổ cái (`platform-infra`)

**Files:**
- Modify: `infra/gateway/apisix/apisix-public.yaml`
- Modify: `infra/gateway/apisix/config.yaml` (thêm tên biến môi trường mới vào `envs`)
- Modify: `.env.example` (thêm `GATEWAY_RL_PUBLIC_LEDGER_PER_MIN=60`)
- Modify: `infra/gateway/README.md` (bảng tuyến/giới hạn)

**Interfaces:**
- Produces route `id: public-ledger`, `uri: /api/v1/ledger/*`, `methods: [GET, OPTIONS]`, `upstream_id: blockchain-service`, `plugins.limit-count` dùng `count: "${{GATEWAY_RL_PUBLIC_LEDGER_PER_MIN}}"`, `time_window: 60`, `group: public-ledger`, `key_type: var`, `key: gddd_ip_hash`, `rejected_code: 429`, `policy: redis`, cùng redis config hiện có.
- Không khớp `/api/v1/admin/**`; không cần token.

- [ ] **Step 1:** Thêm route + biến env config + `.env.example`; chạy `python3 -I infra/gateway/tests/kiem-tra-tuyen-tinh.py` — kỳ vọng PASS khi route mới đúng.
- [ ] **Step 2:** Chạy kiểm tuyến trên APISIX (nếu cụm chạy): `make gateway-route-test`; nếu chưa dựng local, ghi rõ lệnh sẽ chạy ở Task 8 cùng `verifier`. Kỳ vọng route `/api/v1/ledger/anchors` được nhận, `/api/v1/admin/anchors` vẫn không khớp tuyến public.
- [ ] **Step 3:** Commit: `git add infra/gateway/apisix/apisix-public.yaml infra/gateway/apisix/config.yaml .env.example infra/gateway/README.md && git commit -m "feat(gateway): route công khai /api/v1/ledger/* có giới hạn tần suất"`.

---

### Task 4: Trang C-23 “Sổ cái minh bạch” (`/so-cai`) + lối vào (`web-frontend`)

**Files:**
- Regenerate: `web/src/api/generated/blockchain-service.ts` bằng `pnpm gen:api`
- Create: `web/src/features/public/ledger/PublicLedgerPage.tsx`
- Create: `web/src/features/public/ledger/ledgerView.ts`
- Create: `web/src/features/public/ledger/ledger.css`
- Create: `web/src/app/(public)/so-cai/page.tsx` (metadata title “Sổ cái minh bạch”)
- Modify: `web/src/lib/runtimeConfig.ts` (thêm `explorerBaseUrl: string` ánh xạ biến môi trường lúc chạy `EXPLORER_BASE_URL`)
- Modify: `web/src/features/citizen/verify/VerifyCodePage.tsx` (thêm đoạn/link `Sổ cái minh bạch →`)
- Modify: `web/src/layout/CitizenFooter.tsx` (thêm link `/so-cai` vào nhóm Dịch vụ hoặc Pháp lý)
- Test: `web/tests/unit/public-screens.test.tsx`, `web/tests/unit/public-logic.test.ts`

**Interfaces:**
- Consumes: `api.blockchain.GET("/ledger/anchors", { params: { query: { page, page_size, ...(q ? { tx_hash: q } : {}) } } })` hoặc `block_number` khi query là số nguyên; `GET("/ledger/anchors/{tx_hash}", ...)`.
- Produces (trong `ledgerView.ts`): `explorerTxUrl(baseUrl: string | undefined, txHash: string): string | null` (cắt `/` cuối, trả `${base}/tx/${txHash}` hoặc null nếu base rỗng), `shortHash(value: string): string` (6 ký tự + `…` + 4 ký tự cuối), `parseLedgerQuery(raw: string): { blockNumber?: number; txHash?: string } | null` (số nguyên ≥ 0 → blockNumber; `^0x[0-9a-fA-F]{64}$` → txHash; rỗng → null; còn lại → invalid). Trang đọc base URL qua `getRuntimeConfig().explorerBaseUrl` (biến lúc chạy `EXPLORER_BASE_URL`, không dùng tiền tố `NEXT_PUBLIC_`).

- [ ] **Step 1:** Viết test logic trong `public-logic.test.ts`: `explorerTxUrl` với base có/không dấu `/`, base rỗng → null; `shortHash`; `parseLedgerQuery` cho số khối, tx hash, rỗng và chuỗi rác.
- [ ] **Step 2:** Viết test UI trong `public-screens.test.tsx`:
  - `C-23 tải danh sách lô Besu và mở chi tiết có liên kết Blockscout`: mock `GET */api/v1/ledger/anchors` trả 1 lô (`tx_hash: "0x"+"ab".repeat(32)`, `merkle_root: "0x"+"cd".repeat(32)`, `block_number: 42`, `event_count: 3`, `chain_id: "92612"`, `confirmed_at: "2026-12-18T08:00:00Z"`, `network: "besu"`); mount `PublicLedgerPage`; thấy `#42`, số bản ghi `3`; bấm dòng → drawer/chi tiết hiện đủ `tx_hash`; link Blockscout có `href` đúng và `target="_blank"` + `rel` chứa `noopener noreferrer` khi env base được đặt (mock env qua `vi.stubEnv` hoặc truyền base prop).
  - `C-23 tìm theo số khối/tx hash gửi đúng query`: nhập `42` → API nhận `block_number=42`; nhập tx hash → nhận `tx_hash=…`; rác → lỗi nhập, không gọi API.
  - `C-23 lỗi/rỗng hiển thị đúng`: mock ledger rỗng (`data: []`, `meta.total_items: 0`) hiện thông báo chưa có bản ghi; mock lỗi 500 hiện nút thử lại.
  - `C-21 có lối vào Sổ cái minh bạch`: `VerifyCodePage` có link `href="/so-cai"`; footer có link `/so-cai`.
- [ ] **Step 3:** Chạy `cd web && pnpm gen:api && pnpm typecheck && npx vitest run tests/unit/public-screens.test.tsx tests/unit/public-logic.test.ts` — kỳ vọng FAIL vì chưa có component/page.
- [ ] **Step 4:** Cài đặt `ledgerView.ts`, `PublicLedgerPage.tsx` theo phong cách Cô Tô (header/footer công dân, `.p-narrow`, bảng responsive, chip trạng thái, drawer/modal chi tiết, nút sao chép `navigator.clipboard` fallback bôi đen; nút “Mở Blockscout” chỉ khi `getRuntimeConfig().explorerBaseUrl` (biến lúc chạy `EXPLORER_BASE_URL`, không dùng tiền tố `NEXT_PUBLIC_`); thông báo giới hạn dữ liệu ở đầu trang); tạo route và CSS; thêm link C-21/footer.
- [ ] **Step 5:** Chạy lại `pnpm typecheck`, `npx eslint src/features/public/ledger src/features/citizen/verify/VerifyCodePage.tsx src/layout/CitizenFooter.tsx tests/unit/public-screens.test.tsx tests/unit/public-logic.test.ts`, `npx vitest run` toàn bộ — kỳ vọng PASS.
- [ ] **Step 6:** Commit: `git add web/src/api/generated/blockchain-service.ts web/src/features/public/ledger web/src/app/'(public)'/so-cai/page.tsx web/src/features/citizen/verify/VerifyCodePage.tsx web/src/layout/CitizenFooter.tsx web/tests/unit/public-screens.test.tsx web/tests/unit/public-logic.test.ts && git commit -m "feat(web): trang Sổ cái minh bạch /so-cai và lối vào từ tra cứu mã"`.

---

### Task 5: Dựng Besu thật + deploy hợp đồng + nối `blockchain-service` (`platform-infra`)

**Files:**
- Modify: `infra/compose/docker-compose.yml` (service `blockchain-service`: env sổ cái/Besu, `GDDD_TRANSACTION_GRPC_ADDR: transaction-service:8081`, mạng ngoài `besu`, mount khoá ký)
- Modify: `.env.example` (các biến `GDDD_LEDGER_*`, `GDDD_BESU_*` mẫu an toàn; mặc định local/none)
- Modify: `infra/besu/README.md` hoặc thêm `infra/besu/README-demo.md` (quy trình deploy pha 2a/2b, quyền khoá, kiểm tra)
- Server-only (không commit): `infra/besu/generated/**` trên máy chủ, `/home/dev/.../.env.dev` cập nhật biến Besu.

**Interfaces:**
- Compose `blockchain-service` nhận:
  - `GDDD_LEDGER_PRIMARY_NETWORK: "${GDDD_LEDGER_PRIMARY_NETWORK:-local_hash_chain}"`
  - `GDDD_LEDGER_SECONDARY_NETWORK: "${GDDD_LEDGER_SECONDARY_NETWORK:-none}"`
  - `GDDD_TRANSACTION_GRPC_ADDR: "transaction-service:8081"`
  - `GDDD_BESU_RPC_URL` (`http://gddd-besu-validator1:8545`), `GDDD_BESU_CHAIN_ID=92612`, `GDDD_BESU_CONTRACT_ADDRESS`, `GDDD_BESU_CONTRACT_DEPLOY_BLOCK`, `GDDD_BESU_SIGNER_KEY_FILE=/besu/signer.key`, `GDDD_BESU_CONFIRMATIONS=1`, `GDDD_BESU_BLOCK_PERIOD=5s`, `GDDD_BESU_OPS_RPC_URL=http://gddd-besu-boot:8545`, chu kỳ monitor/reconcile mặc định; các biến số rỗng dùng mặc định an toàn (`CHAIN_ID:-0`…).
  - `GDDD_ANCHOR_BATCH_INTERVAL_SECONDS: "${GDDD_ANCHOR_BATCH_INTERVAL_SECONDS:-60}"` (demo).
  - Mount `../besu/generated/keys/ghi-moc/key:/besu/signer.key:ro` (file nguồn trên server chown `65532:65532`, mode `400`) hoặc bản sao tương đương; mạng `besu` external `gddd-besu-net`.
- `infra/besu` khởi động: 4 validator + boot node, `gddd-besu-net`, `127.0.0.1:28545`, chain ID `92612`; deploy trả `GDDD_BESU_CONTRACT_ADDRESS` + block.

- [ ] **Step 1:** Sửa compose (blockchain-service + web nhận `EXPLORER_BASE_URL`) + `.env.example`; chạy `cd /home/quyeths/source-code/GeoIOT.LandExchange && python3 -c "import yaml; yaml.safe_load(open('infra/compose/docker-compose.yml'))"` và `make -C infra/besu config` — kỳ vọng PASS.
- [ ] **Step 2:** Trên máy chủ: đồng bộ `infra/besu` (scripts/config/compose; KHÔNG chép `generated` cũ), chạy `make besu-keygen`, `make besu-up`, `make besu-health`; kiểm `ss -ltnp | grep 28545` chỉ thấy `127.0.0.1:28545`; `curl -s -X POST -H 'Content-Type: application/json' --data '{"jsonrpc":"2.0","id":1,"method":"eth_chainId","params":[]}' http://127.0.0.1:28545` trả `0x169c4` (92612).
- [ ] **Step 3:** Build `besu-deploy` Linux amd64 từ `services-go/blockchain` (`go build ./cmd/besu-deploy`), chép lên máy chủ, chạy với `-rpc http://127.0.0.1:28545 -chain-id 92612 -admin-key-file …/quan-tri/key -writer-key-file …/ghi-moc/key -runtime-bin contracts/solidity/abi/AnchorRegistry.bin-runtime`; lưu địa chỉ hợp đồng + block deploy; kiểm `eth_getCode(contract)` không rỗng.
- [ ] **Step 4:** Cập nhật `.env.dev` trên máy chủ với địa chỉ/block/chain/RPC/signer file; tạo bản sao khoá ký cho container uid `65532` mode `400`; restart `blockchain-service` (cùng `gateway` nếu cần) và kiểm log khởi động không lỗi đọc khoá/không lệch `system_setting` (lúc này vẫn `local_hash_chain`/`none`).
- [ ] **Step 5:** Commit: `git add infra/compose/docker-compose.yml .env.example infra/besu/README.md && git commit -m "feat(infra): nối blockchain-service với mạng Besu thử và anchor contract"` (chỉ tệp repo; ghi chú `generated`/`.env.dev` không commit).

---

### Task 6: Tài khoản demo `system_admin` + tài liệu vận hành (`platform-infra` + `contract-owner` nếu cần)

**Files:**
- Create: `infra/compose/scripts/tao-tai-khoan-quan-tri-demo.sh` (idempotent: tạo user Keycloak realm `officers` bằng `kcadm.sh` hoặc Admin API với id cố định, gán mật khẩu demo, cập nhật `identity.officer.external_id`)
- Create/Modify: `infra/compose/gia-lap/coto-besu-demo.sql` (chèn `identity.officer` `00000000-0000-4000-8000-0000000c0002`, username `quantri.hethong`, họ tên, email, unit_name, `identity.officer_role` role `system_admin`; idempotent `ON CONFLICT DO NOTHING`); nối vào dev-seed `coto` nếu phù hợp
- Modify: `infra/compose/gia-lap/README-coto.md` (tài khoản demo, mật khẩu, lưu ý testnet)

**Interfaces:**
- Produces tài khoản đăng nhập `/admin/cai-dat`: `quantri.hethong` / mật khẩu demo (ghi README); hành vi: đề nghị đổi khoá sổ cái; không xem được nội dung hồ sơ.
- Script idempotent; chạy lại không tạo trùng/không đổi mật khẩu đang dùng nếu đã tồn tại.

- [ ] **Step 1:** Viết script + SQL; chạy `bash -n infra/compose/scripts/tao-tai-khoan-quan-tri-demo.sh`; chạy SQL trên CSDL demo (kiểm tra `identity.officer` có `quantri.hethong` và role `system_admin`).
- [ ] **Step 2:** Chạy script tạo/cập nhật tài khoản Keycloak; kiểm đăng nhập được bằng Playwright/kcadm và `GET /api/v1/me` (hoặc UI `/admin/cai-dat`) trả vai trò `system_admin`.
- [ ] **Step 3:** Commit các tệp repo: `git add infra/compose/scripts/tao-tai-khoan-quan-tri-demo.sh infra/compose/gia-lap/coto-besu-demo.sql infra/compose/gia-lap/README-coto.md infra/compose/docker-compose.yml && git commit -m "feat(demo): tài khoản quản trị hệ thống mẫu cho luồng đổi lớp sổ cái"`.

---

### Task 7: Cụm Blockscout tự host + nginx subdomain (`platform-infra`)

**Files:**
- Create: `infra/explorer/docker-compose.yml`, `infra/explorer/.env.example`, `infra/explorer/README.md`
- Create/Modify: `infra/nginx/explorer.conf` hoặc mẫu nginx trong `infra/explorer/README.md` (khớp cách repo lưu nginx config; cập nhật nginx host trên máy chủ khi DNS sẵn sàng)
- Server-only: volume DB Blockscout, `.env` explorer trên máy chủ; server block nginx + certbot cho subdomain.

**Interfaces:**
- Cụm `gddd-explorer` tối giản: Postgres riêng, Redis, Blockscout backend, frontend; network nội bộ + network ngoài `gddd-besu-net` cho backend; bind frontend/backend ra `127.0.0.1` (ví dụ `28600`/`28601`); không mở cổng Besu mới.
- Cấu hình chính: `CHAIN_ID=92612`, RPC `http://gddd-besu-validator1:8545` (HTTP, không WS), tắt market/trace/visualizer/stats/sig-provider; frontend API host/protocol theo `explorer.exchange.geoaiot.vn` (hoặc domain cấu hình), `NEXT_PUBLIC_IS_TESTNET=true`, tên mạng thử.
- Nginx server block: `/` → frontend, `/api` (và `/socket` nếu cần) → backend; TLS certbot; `client_max_body_size` hợp lý; không proxy RPC.

- [ ] **Step 1:** Viết compose/env/README; chạy `docker compose -f infra/explorer/docker-compose.yml config --quiet` — kỳ vọng PASS.
- [ ] **Step 2:** Trên máy chủ copy/sync `infra/explorer`, tạo mạng/kết nối; `docker compose -p gddd-explorer up -d --wait` (đặt `mem_limit`); xem log backend không lỗi trace/RPC; gọi `curl -s -H 'Host: explorer.exchange.geoaiot.vn' http://127.0.0.1:28600/` có HTML Blockscout; gọi API list block trả block tăng dần.
- [ ] **Step 3:** Khi DNS `explorer.exchange.geoaiot.vn` trỏ về máy chủ: thêm nginx server block, chạy `certbot --nginx -d explorer.exchange.geoaiot.vn`, kiểm `curl -I https://explorer.exchange.geoaiot.vn/` 200; nếu DNS chưa sẵn sàng, ghi rõ trong báo cáo là chưa bật public và giữ kiểm nội bộ.
- [ ] **Step 4:** Commit: `git add infra/explorer infra/nginx 2>/dev/null; git commit -m "feat(explorer): cụm Blockscout tối giản và nginx cho subdomain explorer"`.

---

### Task 8: Cutover Pha 2a → Pha 2b, sinh lô Besu thật, nghiệm thu A + C (`platform-infra` + `verifier`)

**Files:**
- Server-only: `.env.dev` cập nhật `GDDD_LEDGER_PRIMARY_NETWORK`/`GDDD_LEDGER_SECONDARY_NETWORK`; restart service.
- Modify (nếu cần): `infra/compose/gia-lap/README-coto.md`, `infra/besu/README.md` (biên bản/rollback/lệnh kiểm).
- No schema/migration; no manual edits to `blockchain_anchor`.

**Interfaces:**
- Phase 2a: đổi `ledger_secondary_network = besu` (đề xuất bằng `quantri.hethong`, duyệt bằng `dang.thi.lan`), cập nhật env, restart; kiểm `GET /api/v1/admin/anchors?network=besu` có lô secondary `matched`, `/admin/ledger/status` Besu `healthy`/`validators_online=4`.
- Phase 2b: đề xuất `ledger_secondary_network = none` duyệt trước, rồi `ledger_primary_network = besu` duyệt (lúc này service cũ vẫn báo Besu healthy); sau khi cả hai duyệt, cập nhật env `besu`/`none` và restart; kiểm primary `besu`, `local_hash_chain` role `archive` vẫn ghi; mã xác minh lấy từ Besu primary.
- Sinh ít nhất một lô Besu confirmed thật (thay đổi cấu hình đã sinh `setting_change`; chạy thêm một nghiệp vụ kiểm toán nếu luồng có sẵn) để `/so-cai` và Blockscout hiển thị.

- [ ] **Step 1:** Build/deploy lại `citizen-web`/`admin-web` từ nhánh đã hợp nhất Task 4 (nếu chưa), đặt `EXPLORER_BASE_URL` trong `.env.dev`, restart gateway sau recreate web; sau đó thực hiện Pha 2a qua API/UI cài đặt, cập nhật env sổ cái, restart `blockchain-service`; chạy truy vấn kiểm (a)–(g) trong `docs/runbooks/cutover-besu.md` và ghi kết quả; kiểm public API `/api/v1/ledger/anchors` trả dòng Besu mới với đúng 7 trường (curl).
- [ ] **Step 2:** Thực hiện Pha 2b đúng thứ tự hai đề xuất/duyệt + env/restart; chạy kiểm (h)–(j) và `GET /admin/ledger/status`; kiểm `docker logs blockchain-service` không lỗi đọc khoá/lệch setting.
- [ ] **Step 3:** Kiểm giao diện thật bằng Playwright: `/so-cai` hiển thị lô, tìm theo `tx_hash`/số khối, chi tiết có link Blockscout `https://explorer.exchange.geoaiot.vn/tx/{tx_hash}` (nếu subdomain đã bật; nếu chưa, link cấu hình khi bật) mở trang tx thành công; `/tra-cuu-ma-xac-minh` có link sang `/so-cai`; không lộ `anchor_group_id`/PII/mã hồ sơ; không lỗi console/HTTP (bỏ qua 401 không đăng nhập nếu có).
- [ ] **Step 4:** Kiểm bảo mật/tài nguyên: `ss -ltnp` không có cổng Besu public; `docker ps` healthy; RAM ổn định; `git status` không có khoá/bí mật; ghi biên bản ngắn + quay lui (env `local_hash_chain`/`besu`, restart) vào README/báo cáo.
- [ ] **Step 5:** Giao `verifier` kiểm toàn bộ thay đổi theo `.claude/agents/verifier` (hợp đồng, test Go/web, giao diện, ràng buộc cứng); sửa các mục FAIL rồi hợp nhất nhánh.

---

## Ghi chú thực thi

- Thứ tự phụ thuộc: Task 1 → Task 2 → Task 3/4 (song song được sau Task 1; Task 4 cần Task 1+2 để test API thật); Task 5, 6, 7 song song được sau Task 1; Task 8 sau 2–7.
- Trước khi làm task mới tách từ `main`, kiểm `git log --oneline -5`; nếu thiếu commit của task phụ thuộc thì `git reset --hard` về nhánh mốc/`main` đã hợp nhất.
- Không đụng container/dự án khác trên máy chủ; khi recreate `citizen-web`/`admin-web` phải restart `gateway-public`/`gateway-admin` như quy trình hiện có.
