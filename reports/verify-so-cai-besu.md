# Báo cáo nghiệm thu nhánh `m23/so-cai-besu`

- Ngày: 2026-12-18 (cập nhật sau commit `4458571`)
- Worktree: `/home/quyeths/source-code/GeoIOT.LandExchange/.worktrees/m23-so-cai-besu`
- Nhánh: `m23/so-cai-besu`, HEAD `4458571`, merge-base với `main`: `7e5e583`
- Phạm vi: Tasks 1–8 + docs sync + fix wave; đối chiếu thiết kế `docs/superpowers/specs/2026-12-18-so-cai-besu-explorer-design.md`, kế hoạch `docs/superpowers/plans/2026-12-18-so-cai-besu-explorer.md`, `CLAUDE.md`, `docs/07` C-23, `docs/04` 3.13b, `docs/09`.
- Chỉ ghi báo cáo này; không sửa mã, tài liệu, hợp đồng hay commit.

## Kết luận

**ĐẠT**

Không còn lỗi Critical hay Important. Hai lỗi Important thuộc Task 4 (màn C-23 `/so-cai` trên điện thoại) phát hiện ở lượt nghiệm thu trước đã được sửa ở commit `4458571` (`fix(web): C-23 responsive dạng thẻ trên điện thoại và vùng chạm 44px`) và đã tái kiểm trên site live sau khi deploy `citizen-web`/gateway: đạt cả hai điểm ở 320/375/390px, desktop 1440px vẫn giữ bảng. Không có vi phạm ràng buộc cứng trong `CLAUDE.md`; hợp đồng, test Go/Web/Helm, hạ tầng Besu/Blockscout và API công khai đều đạt.

## Lỗi đã phát hiện và tái kiểm (đã khắc phục)

### [Đã khắc phục][Important][Task 4 — web C-23] Bảng lô trên điện thoại không chuyển thành danh sách thẻ, gây cuộn ngang cả trang

- Đặc tả: `docs/07-man-hinh.md` mục 6.2 (dòng 1331): “Bảng nhiều cột trên điện thoại chuyển thành danh sách thẻ, giữ nguyên các cột quan trọng nhất; **không cho cuộn ngang bảng rộng**”; C-23 không có bản điện thoại riêng nên “phải tự thích ứng theo ràng buộc ở mục 6.2” (dòng 1138).
- Trước sửa: `ledger.css` đặt `.lg-table { min-width: 780px; }` và `.table-wrap` chỉ `overflow-x:auto`; ở 390px `documentElement.scrollWidth = 607`, bảng rộng 780/360, cả trang cuộn ngang (`scrollX = 100`); ảnh 390px chỉ thấy 2 cột đầu.
- Tái kiểm sau `4458571` (live `https://exchange.geoaiot.vn/so-cai`, `citizen-web` deploy lúc `2026-12-18T14:44:17Z`, healthy; gateway restart):
  - 320px: `docScrollWidth=320`, `bodyScrollWidth=320`, `tableWidth=290`, `table-wrap scrollWidth/clientWidth=290/290`, `overflowX=visible`, `position=relative`; `table display=block`, `tr display=block` dạng thẻ (viền `1px solid rgb(221,227,232)`), `thead` ẩn khỏi bố cục (`position:absolute`, 1×1).
  - 375px: `docScrollWidth=375`, `bodyScrollWidth=375`, `tableWidth=345`, `table-wrap 345/345`; dạng thẻ.
  - 390px: `docScrollWidth=390`, `bodyScrollWidth=390`, `tableWidth=360`, `table-wrap 360/360`; dạng thẻ; nhãn cột hiển thị qua `td::before`: `Khối`, `Thời gian`, `Mã giao dịch`, `Gốc Merkle`, `Số bản ghi`; 3 dòng dữ liệu thật.
  - Desktop 1440px: `docScrollWidth=1440`, `table display=table`, `min-width=780px`, `tableWidth=1150`, `thead` hiển thị, đủ 5 cột `Khối, Thời gian, Mã giao dịch, Gốc Merkle, Số bản ghi`, 3 dòng; bấm mở drawer vẫn hiện đủ 7 trường.
- Lệnh tái kiểm:
  ```bash
  cd /home/quyeths/source-code/GeoIOT.LandExchange/.worktrees/m23-so-cai-besu/web
  node - <<'JS'
  const { chromium } = require('@playwright/test');
  (async () => {
    const b = await chromium.launch({ headless: true });
    for (const width of [320, 375, 390]) {
      const p = await b.newPage({ viewport: { width, height: 844 } });
      await p.goto('https://exchange.geoaiot.vn/so-cai', { waitUntil: 'domcontentloaded', timeout: 60000 });
      await p.waitForSelector('.lg-table tbody tr.lg-row', { timeout: 30000 });
      console.log(width, await p.evaluate(() => ({
        innerWidth, docScrollWidth: document.documentElement.scrollWidth, bodyScrollWidth: document.body.scrollWidth,
        tableDisplay: getComputedStyle(document.querySelector('.lg-table')).display,
        tableWidth: Math.round(document.querySelector('.lg-table').getBoundingClientRect().width),
        thead: { w: Math.round(document.querySelector('.lg-table thead').getBoundingClientRect().width), pos: getComputedStyle(document.querySelector('.lg-table thead')).position },
        wrap: (() => { const w = document.querySelector('.table-wrap'); return { sw: w.scrollWidth, cw: w.clientWidth, ox: getComputedStyle(w).overflowX, pos: getComputedStyle(w).position }; })(),
        pseudoLabels: [...document.querySelectorAll('.lg-table tbody tr.lg-row:first-child td')].map(td => getComputedStyle(td, '::before').content),
      })));
      await p.close();
    }
    const d = await b.newPage({ viewport: { width: 1440, height: 1000 } });
    await d.goto('https://exchange.geoaiot.vn/so-cai', { waitUntil: 'domcontentloaded', timeout: 60000 });
    await d.waitForSelector('.lg-table tbody tr.lg-row', { timeout: 30000 });
    console.log('desktop', await d.evaluate(() => ({ docScrollWidth: document.documentElement.scrollWidth, display: getComputedStyle(document.querySelector('.lg-table')).display, rows: document.querySelectorAll('.lg-table tbody tr.lg-row').length, ths: [...document.querySelectorAll('.lg-table thead th')].map(th => th.innerText.trim()) })));
    await b.close();
  })();
  JS
  ```

### [Đã khắc phục][Important][Task 4 — web C-23] Vùng chạm trên điện thoại nhỏ hơn 44×44px

- Đặc tả: `docs/07-man-hinh.md` mục 6.2 (dòng 1330): “Trên điện thoại: chữ tối thiểu 13px, **vùng chạm tối thiểu 44px**”; `docs/08-design-system.md` mục 8.8 (dòng 425): mọi phần tử bấm được trên điện thoại tối thiểu 44×44px, kể cả “nút đóng của lớp nổi”.
- Trước sửa: `.lg-copy` 28×28, `.lg-drawer__close` 36×36, nút “Xem chi tiết lô khối …” 47×20.
- Tái kiểm sau `4458571` (live, 320/375/390px): quét toàn bộ `button, a, input` hiển thị trên trang: **0 phần tử** có kích thước <44px ở cả 320, 375, 390 (`smallCount=0`); drawer: nút `Đóng chi tiết` **44×44**, `Sao chép mã giao dịch` **44×44**, `Sao chép gốc Merkle` **44×44**; drawer không tràn ngang (`scrollWidth/clientWidth = 319/319`, `374/374`, `389/389`).
- Lệnh tái kiểm:
  ```bash
  cd /home/quyeths/source-code/GeoIOT.LandExchange/.worktrees/m23-so-cai-besu/web
  node - <<'JS'
  const { chromium } = require('@playwright/test');
  (async () => {
    const b = await chromium.launch({ headless: true });
    const p = await b.newPage({ viewport: { width: 390, height: 844 } });
    await p.goto('https://exchange.geoaiot.vn/so-cai', { waitUntil: 'domcontentloaded', timeout: 60000 });
    await p.waitForSelector('.lg-table tbody tr.lg-row', { timeout: 30000 });
    console.log('small page:', await p.evaluate(() => [...document.querySelectorAll('button, a, input')]
      .filter(e => { const r = e.getBoundingClientRect(); return r.width > 0 && r.height > 0 && (r.width < 44 || r.height < 44); })
      .map(e => ({ label: e.getAttribute('aria-label') || e.textContent.trim().slice(0, 24), w: Math.round(e.getBoundingClientRect().width), h: Math.round(e.getBoundingClientRect().height) }))));
    await p.locator('.lg-table tbody tr.lg-row .link-btn').first().click();
    await p.waitForSelector('[role=dialog]');
    console.log('drawer:', await p.evaluate(() => [...document.querySelectorAll('[role=dialog] button, [role=dialog] a')]
      .map(e => ({ label: e.getAttribute('aria-label') || e.textContent.trim(), w: Math.round(e.getBoundingClientRect().width), h: Math.round(e.getBoundingClientRect().height) }))));
    await b.close();
  })();
  JS
  ```
- Ghi chú: theo yêu cầu điều phối, sau `4458571` chỉ chạy lại kiểm live đúng hai điểm trên (không chạy lại toàn bộ suite); commit đã cập nhật thêm test `test("mỗi ô bảng mang nhãn cột …")` và ảnh chụp 320/390.

## Hạng mục đã kiểm và đạt

### 1. Hợp đồng và tài liệu (Task 1, contract-owner)
Thực thi tại worktree (trước `4458571`, không đổi hợp đồng từ đó), tất cả thoát 0:
```text
python3 -I kiem-tra-ten.py                         -> TONG SO DINH DANH CON LECH: 0 (exit 0)
python3 -I kiem-tra-doi-chieu.py                   -> TONG SO CHO CON LECH: 0 (exit 0)
python3 -I contracts/events/kiem-tra-su-kien.py    -> SACH (exit 0)
python3 -I contracts/proto/kiem-tra-enum.py        -> moi enum proto khop 1-1 voi enum Postgres; khong co district; khong co co bo qua ghi moc (exit 0)
docker run ... bufbuild/buf lint                   -> exit 0
docker run ... python -I contracts/openapi/kiem-tra-openapi.py -> [SACH] contracts/openapi hop le, ban gop khop, dinh tuyen khop bang 1.9 (exit 0)
python3 -I infra/gateway/tests/kiem-tra-tuyen-tinh.py -> 283 thao tac OpenAPI, 79 mau bang 1.9, 0 loi (exit 0)
```
- `contracts/openapi/blockchain-service.openapi.yaml` có `GET /ledger/anchors` và `GET /ledger/anchors/{tx_hash}`; schema `PublicLedgerAnchor` đúng 7 trường bắt buộc (`network`, `block_number`, `tx_hash`, `merkle_root`, `event_count`, `chain_id`, `confirmed_at`), `additionalProperties: false`; `PublicLedgerPageMeta` 4 trường; `specs/openapi.yaml` khớp bản gộp.
- `docs/04-api.md` mục 3.13b, bảng 1.7; `docs/07` bảng màn C-23 + mục chi tiết; `docs/09` mục “Dữ liệu sổ cái được công khai”; `docs/runbooks/cutover-besu.md`; các thay đổi `docs/`, `contracts/`, `specs/` nằm ở các commit `33dba10`, `c0f1079` (và kế hoạch ở `bed62d0`); `db/` không đổi (`git diff 7e5e583..HEAD --name-only -- db/` rỗng).
- Cần sửa hợp đồng: **không có**.

### 2. Go `blockchain-service` (Task 2)
```text
cd services-go/blockchain
go test -race -count=1 ./internal/ledgerpublic ./internal/store ./internal/config -> PASS (exit 0)
go test -count=1 ./...                                                           -> tất cả package PASS (exit 0)
go vet ./internal/ledgerpublic ./internal/store ./internal/config                -> exit 0
go test -tags integration -count=1 -v ./internal/itest -run TestPublicBesuAnchorQueryFiltersConfirmedBesu
  -> --- PASS: TestPublicBesuAnchorQueryFiltersConfirmedBesu (0.18s), ok ... 32.812s (exit 0)
```
- Truy vấn `ListPublicBesuAnchors`/`GetPublicBesuAnchor` cố định `network = 'besu' AND status = 'confirmed'`; test tích hợp đã chèn 1 bản ghi `besu` confirmed, 1 `besu` pending, 1 `local_hash_chain` confirmed và xác nhận chỉ trả bản ghi `besu` confirmed; lọc `block_number`/`tx_hash` chính xác; `Get` trả `pgx.ErrNoRows` với pending/local.
- Handler DTO đóng đúng 7 trường; `merkle_root` dạng `0x` + hex thường; `confirmed_at` UTC RFC3339Nano; lỗi 400 `VALIDATION_FAILED` cho tham số lạ/sai, 404 `NOT_FOUND`, 500 không lộ chuỗi kỹ thuật; `data` rỗng là `[]`; chỉ đăng ký GET; không có câu UPDATE/DELETE/INSERT trong mã mới.

### 3. Web `/so-cai` và các test (Task 4)
```text
cd web
pnpm typecheck                                   -> exit 0
npx eslint <các tệp ledger/verify/footer/runtimeConfig/mocks/tests> -> exit 0
npx vitest run tests/unit/public-screens.test.tsx tests/unit/public-logic.test.ts tests/unit/t420-runtime-config.test.tsx -> 3 files, 86 tests PASS (exit 0)
npx vitest run --maxWorkers=2 --testTimeout=20000 -> 36 files, 618 tests PASS (exit 0)
pnpm build                                       -> exit 0 (có route ƒ /so-cai, 6.25 kB, 121 kB First Load JS)
```
Lưu ý: các kết quả test/build trên chạy ở HEAD trước `4458571`; commit `4458571` chỉ sửa CSS/JSX/nhãn `data-label` + test/ảnh chụp, đã được kiểm live ở mục “Lỗi đã phát hiện và tái kiểm”. Lần chạy `npx vitest run` mặc định đầu tiên có 28 test timeout 5s ở 10 tệp do chạy song song khi máy tải; chạy lại với `--maxWorkers=2 --testTimeout=20000` toàn bộ 618 test PASS; các tệp ledger liên quan PASS ngay với cấu hình mặc định. Đây là giới hạn tài nguyên chạy test, không phải lỗi mã trong nhánh.
- Logic thuần: `explorerHomeUrl`/`explorerTxUrl` bỏ `/` cuối, chỉ nhận http(s), rỗng/sai trả null; `shortHash` 6+…+4; `parseLedgerQuery` số nguyên không âm hoặc `0x` + 64 hex, rỗng/sai trả null.
- Runtime config: `EXPLORER_BASE_URL` -> `runtimeConfig.explorerBaseUrl`, không dùng `NEXT_PUBLIC_`.
- Live UI (Playwright, dữ liệu thật): tiêu đề “Sổ cái minh bạch”, 3 lô (mới nhất khối 1442 lúc 20:28 giờ VN), thẻ tổng hợp `Số lô đã ghi 3 / Lô gần nhất 1.442 / Thời điểm cập nhật 18/12/2026 20:28`; tìm `1442` còn 1 dòng + nhãn “Đang lọc theo số khối 1.442”; tìm tx hash `0x6757…6862` còn 1 dòng; mở drawer hiển thị đúng 7 trường (`Mã giao dịch`, `Số khối`, `Số bản ghi`, `Gốc Merkle`, `Chain ID`, `Thời điểm xác nhận`, `Mạng`), badge `Đã xác nhận`/`Mạng Besu`, ghi chú giới hạn; nhập rác `abc` báo lỗi tại `#lg-q-err` và không gọi API; đóng drawer bằng Escape; `/tra-cuu-ma-xac-minh` có 2 link `/so-cai`; footer có link `/so-cai`. Console chỉ có 401 của luồng kiểm phiên chưa đăng nhập (`/dang-nhap/phien`), đúng như ghi chú cho phép; không có pageerror khác.
- Ảnh trong `reports/screens/T4.C23/`: 12 ảnh (main/detail/empty/error/loading/forbidden × 1440/390), đã cập nhật ảnh 390px ở `4458571`. C-23 **không có artboard** theo `docs/07` (dòng 53, 488), nên đối chiếu với đặc tả C-23 trong `docs/07`: nhãn/trường/trạng thái khớp (bảng Khối, Thời gian, Mã giao dịch, Gốc Merkle, Số bản ghi, Blockscout; drawer đủ 7 trường; rỗng “Chưa có bản ghi nào”; lỗi “Không tải được khối…” + “Thử lại”; loading skeleton). Khác biệt dự kiến: ảnh chụp bằng `CAN_THO_DEV_ENV` (TP. Cần Thơ) và MSW (`Dữ liệu mẫu`, `EXPLORER_BASE_URL` được đặt nên có link Blockscout), còn demo Cô Tô không có badge dữ liệu mẫu và `EXPLORER_BASE_URL` đang trống; ảnh `forbidden` là trạng thái thêm của harness dùng chung, C-23 công khai không đòi trạng thái này.

### 4. Hạ tầng, gateway, Helm
```text
docker compose -f infra/compose/docker-compose.yml --profile v2 config -q -> exit 0
EXPLORER_DB_PASSWORD=... BLOCKSCOUT_SECRET_KEY_BASE=... docker compose -f infra/explorer/docker-compose.yml config -q -> exit 0
bash -n infra/compose/scripts/tao-tai-khoan-quan-tri-demo.sh infra/besu/scripts/sinh-khoa.sh deploy_dev.sh -> exit 0
YAML các tệp gateway/helm values -> yaml.safe_load OK
docker run ... gddd-helm-kiem:local -> helm lint/template 156 bản phát hành PASS; 15 ca âm/1 ca dương đạt; ApplicationSet khớp; exit 0
```
- `apisix-public.yaml` thêm route `public-ledger` (`/api/v1/ledger/*`, `[GET, OPTIONS]`, `upstream_id: blockchain-service`, `limit-count` 60/phút nhóm `public-ledger`, Redis); `config.yaml` khai `GATEWAY_RL_PUBLIC_LEDGER_PER_MIN`; `.env.example` và Helm `api-gateway/values.yaml` có 60; `helm/kiem-tra-chart.py` kiểm thêm mọi `GATEWAY_RL_*` phải có trong `nginx_config.envs` và Deployment. `web` Helm thêm `runtimeConfig.explorerBaseUrl` và `EXPLORER_BASE_URL` chỉ cho `citizen-web`.
- Compose `blockchain-service`: mặc định `local_hash_chain`/`none`, `GDDD_TRANSACTION_GRPC_ADDR=transaction-service:8081`, đủ biến `GDDD_BESU_*`, `GDDD_ANCHOR_BATCH_INTERVAL_SECONDS` mặc định 60, 5 loại tức thời, mount thư mục `./secrets:/besu:ro`, mạng ngoài `gddd-besu-net`; `Makefile`/`deploy_dev.sh` tạo mạng bridge đúng dải `10.77.26.0/24`/nhãn nếu thiếu, tạo thư mục `infra/compose/secrets`. `infra/explorer/docker-compose.yml` tách DB/Redis riêng, chỉ backend gắn `gddd-besu-net`, bind `127.0.0.1:28600/28601`, tắt market/NFT/trace/visualizer/sig-provider, ảnh ghim `blockscout:9.0.2`/`frontend:v2.3.5`.
- `infra/besu/scripts/sinh-khoa.sh`: khi chạy root dùng uid/gid 1000 cho file generated, giữ chmod 600/700; kiểm quyền thực tế trên máy chủ: `generated/keys/ghi-moc/key` và `quan-tri/key` `600 dev:dev`, `infra/compose/secrets/signer.key` `400 65532:65532`, không có bản sao khoá `quan-tri` trong `secrets/`.

### 5. Máy chủ demo thật (`root@160.250.64.236`, ngày 2026-12-18)
- Container: 5/5 `gddd-besu` healthy (`gddd-besu-boot`, `gddd-besu-validator1..4`, image `hyperledger/besu:24.12.2`); 4/4 `gddd-explorer` healthy (`db` postgres:16, `redis` redis:7-alpine, `backend` blockscout:9.0.2, `frontend` frontend:v2.3.5); `landexchange-dev-blockchain-service-1` healthy (image `blockchain-service:dev1`); `citizen-web`/`gateway-public`/`gateway-admin` healthy, `citizen-web` deploy lúc `2026-12-18T14:44:17Z` (sau `4458571`).
- Cổng: `ss -ltnp` chỉ thấy `127.0.0.1:28545` (Besu RPC), `127.0.0.1:28600` (explorer frontend), `127.0.0.1:28601` (explorer backend); `docker port` xác nhận `gddd-besu-validator1` `8545->127.0.0.1:28545`, explorer frontend `3000->127.0.0.1:28600`, backend `4000->127.0.0.1:28601`; `gddd-besu-boot` và `blockchain-service` không publish cổng. Không có cổng RPC/public mới (cổng 5432 đang listen `0.0.0.0` là PostgreSQL sẵn có của dự án, không thuộc thay đổi nhánh; không có cổng Besu/explorer nào khác).
- Besu: `eth_chainId` = `0x169c4` (92612); `eth_blockNumber` = `0x839` (2105) tại lúc kiểm; `eth_getCode` tại `0xf7f775426a1cE08d10c40401ca39a4E0ff7f3701` trả mã không rỗng; receipt tx `0x67576bc7…6862` `status=0x1`, block `1442`, `to` đúng hợp đồng, 1 log; mạng `gddd-besu-net` bridge `10.77.26.0/24` gồm 5 node Besu, `gddd-explorer-backend`, `landexchange-dev-blockchain-service-1`; `gddd-explorer-frontend` chỉ mạng explorer.
- `blockchain-service` env hiệu lực: `GDDD_LEDGER_PRIMARY_NETWORK=besu`, `GDDD_LEDGER_SECONDARY_NETWORK=none`, `GDDD_BESU_CHAIN_ID=92612`, `GDDD_BESU_RPC_URL=http://gddd-besu-validator1:8545`, `GDDD_BESU_OPS_RPC_URL=http://gddd-besu-boot:8545`, `GDDD_BESU_CONTRACT_ADDRESS=0xf7f775426a1cE08d10c40401ca39a4E0ff7f3701`, `GDDD_BESU_CONTRACT_DEPLOY_BLOCK=13`, `GDDD_BESU_SIGNER_KEY_FILE=/besu/signer.key`, `GDDD_BESU_CONFIRMATIONS=1`, `GDDD_ANCHOR_BATCH_INTERVAL_SECONDS=60`, đủ 5 loại tức thời; log khởi động không có lỗi đọc khoá/`KeyFileTooOpen`/lệch setting; có dòng “vòng gửi lớp chuỗi khối network=besu”.
- CSDL:
  - `transaction.system_setting`: `ledger_primary_network = "besu"`, `ledger_secondary_network = "none"`, `anchor_batch_interval_seconds = 600`, `anchor_immediate` gồm 6 loại (có `restriction_remove`). Ghi nhận: `anchor_batch_interval_seconds` trong DB là 600 trong khi env demo 60 (D-06, xem mục CẦN CHỐT); `blockchain-service` đọc env (`GDDD_ANCHOR_BATCH_INTERVAL_SECONDS=60`).
  - `transaction.system_setting_history`: đủ chuỗi `proposed`/`approved` cho Pha 2a `ledger_secondary_network=besu` (duyệt `2026-12-18T13:23:01.80388Z`), Pha 2b bước 1 `ledger_secondary_network=none` (`13:26:22.793482Z`), Pha 2b bước 2 `ledger_primary_network=besu` (`13:27:26.939914Z`); cả 3 dòng `approved` có `approved_by_officer_id <> changed_by_officer_id` (người đề xuất khác người duyệt; `quantri.hethong` system_admin vs `dang.thi.lan` unit_leader).
  - `blockchain.blockchain_anchor`: 6 dòng — nhóm Pha 2a (`fe9290e8…`): local primary + besu secondary khối 1390 tx `0x46a7…111d`, `matched`; nhóm Pha 2b trước cutover (`1ce51466…`): local primary + besu secondary khối 1426 tx `0x34f7…b88f`, `matched`; nhóm sau cutover (`018d21b2…`): besu primary khối 1442 tx `0x6757…6862` + local archive; tất cả `confirmed`; `not_confirmed=0`, `mismatched=0`, `matched=2`, `bad_chain=0`, `local_archive=1`; không có dòng khác mạng.
  - `blockchain.verification_code`: 3 mã, 2 gắn local primary + 1 gắn besu primary; không mã sai định dạng; `anchor_record_link` 6 dòng.
  - `identity.officer`/`officer_role`: `quantri.hethong` (`…c0002`, có external_id) role `system_admin` active; `dang.thi.lan` (`…c0001`, có external_id) role `unit_leader` active; `identity.role` cho `system_admin`: `can_view_case_content = f`, `requires_data_scope = f` (không xem nội dung hồ sơ).
- API công khai:
  - `GET https://exchange.geoaiot.vn/api/v1/ledger/anchors?page=1&page_size=20` -> `200`, `meta: {page:1,page_size:20,total_items:3,total_pages:1}`, mỗi phần tử đúng 7 khóa `network,block_number,tx_hash,merkle_root,event_count,chain_id,confirmed_at`; không có `id`, `anchor_group_id`, `anchor_mode`, `anchor_role`, `record_hash`, `status`, `merkle_proof`, `last_error`, người thực hiện/PII; header `X-RateLimit-Limit: 60`, `Cache-Control: no-store`, CSP `default-src 'none'`.
  - Chi tiết `GET /api/v1/ledger/anchors/0x67576bc7…6862` -> `200`, đúng 7 trường; hash sai `abc` -> `400 VALIDATION_FAILED` kèm `request_id`; hash đúng dạng không có -> `404 NOT_FOUND`; tham số lạ `?foo=1` -> `400 VALIDATION_FAILED`; lọc `?block_number=1442` -> đúng 1 lô.
  - `GET https://exchange.geoaiot.vn/api/v1/admin/anchors` -> `401 AUTH_REQUIRED` (đi qua gateway quản trị, không mở public); gọi trực tiếp gateway công khai `http://127.0.0.1:15485/api/v1/admin/anchors` -> `404`; `POST http://127.0.0.1:15485/api/v1/ledger/anchors` -> `404` (chỉ GET).
- Blockscout nội bộ (`Host: explorer.exchange.geoaiot.vn` / `127.0.0.1:28601`): trang chủ HTML trả 200 (`Mạng thử Besu Cô Tô blockchain explorer`); 3 trang `/tx/0x46a7…111d`, `/tx/0x34f7…b88f`, `/tx/0x6757…6862` trả 200; API `/api/v2/transactions/<tx>` cho cả 3: `status=ok`, block lần lượt 1390/1426/1442, `to=0xf7f7…3701` (contract `AnchorRegistry`); trang `/block/1390`, `/block/1426`, `/block/1442` trả 200; trang `/address/0xf7f7…3701` trả 200, `is_contract=true`, danh sách tx có 4 giao dịch (deploy + 3 `anchor` method `0xfc286c33`, trạng thái ok). Log backend không thấy lỗi trace/RPC lặp.
- Web công khai (Playwright trên `https://exchange.geoaiot.vn/so-cai`): đạt các kiểm tra UI nêu ở mục 3; không lộ `anchor_group_id`, `record_hash`, tên cán bộ hay mã hồ sơ trong HTML/response công khai.
- DNS/TLS: `getent hosts explorer.exchange.geoaiot.vn` rỗng; `/etc/nginx/conf.d/` không có `explorer.exchange.geoaiot.vn.conf`; đúng trạng thái **pending DNS/TLS** đã ghi trong `infra/explorer/README.md` và `infra/besu/README.md`. `EXPLORER_BASE_URL=` trong `/home/dev/geoiot.exchange/sandat-deploy-dev/.env.dev` và env `citizen-web` đang rỗng nên nút/liên kết Blockscout trên `/so-cai` bị ẩn theo đúng hành vi “ẩn khi chưa cấu hình” (`docs/07` C-23); không tính là lỗi theo yêu cầu (DNS chưa sẵn sàng). Khi DNS sẵn sàng cần đặt `EXPLORER_BASE_URL=https://explorer.exchange.geoaiot.vn`, tạo lại `citizen-web`, thêm nginx server block + certbot theo `infra/explorer/README.md`.
- Bí mật: quét diff thêm mới bằng Python cho `PRIVATE KEY`, `otpauth://`, `totpSecret`, private key 64 hex, chuỗi base64 dài -> 0 kết quả; `git status` chỉ có báo cáo này; không có `.env`, `.env.dev`, `.demo-*`, `signer.key`, `generated/` trong worktree/git. Trên máy chủ chỉ có tệp TOTP mode `600` `root:root` (`.demo-system-admin-totp`, `.demo-officer-totp`), khoá ký `signer.key` mode `400` `65532:65532`; không in/đưa nội dung vào báo cáo. Mật khẩu demo `QuanTri@2026`/`CanBo@2026` trong `README-coto.md` là mật khẩu demo theo thiết kế Task 6, không phải khoá/TOTP.

### 6. Ràng buộc cứng đã rà
- Không có cấp huyện: grep `quận|huyện|district` trong các tệp mới/sửa của nhánh -> 0; `kiem-tra-enum.py` báo không có `district`.
- Không có cờ/biến/nhánh tắt ghi mốc: diff không thêm biến tắt; compose giữ đủ 5 loại tức thời + mặc định local/besu; Helm có 15 ca âm kiểm khoá tắt ghi mốc đều đạt; `anchor_immediate` DB có đủ 6 loại (không bị rút).
- Không sửa/xoá mốc: mã Go mới chỉ SELECT; không có UPDATE/DELETE/INSERT trong `ledgerpublic`/`public_anchors.go`; explorer chỉ đọc RPC (compose tắt trace/debug/NFT/market/visualizer).
- Không NFT/backfill: không có mã/tokenization/backfill mới; explorer tắt token/NFT handler; không có script backfill.
- Public không PII/mã hồ sơ/người thực hiện: response API chỉ 7 trường kỹ thuật; UI không liên kết hồ sơ; Blockscout chỉ dữ liệu hợp đồng/giao dịch từ Besu.
- Không mở RPC: chỉ loopback `127.0.0.1:28545`, `28600`, `28601`; `blockchain-service` không publish cổng; không thêm cổng 80/443 ngoài nginx hiện có.
- `system_admin` không đọc nội dung hồ sơ: `identity.role.system_admin.can_view_case_content = false`; tài khoản demo chỉ có vai trò `system_admin`, không có phạm vi dữ liệu.
- “72 giờ không nới được”, Điều 55 đúng 4 khoản, phân biệt `rejected`/`returned`, VNeID là đăng nhập công dân duy nhất: nhánh không sửa các phần này (`git diff` không chạm logic tương ứng; `docs/07` chỉ bổ sung câu cho phép xem sổ cái công khai C-23, giữ nguyên Điều 55 4 khoản + kiểm bổ sung thứ năm “không bị hạn chế quyền”).

## CẦN CHỐT gặp phải

- `CẦN CHỐT: D-06` — chu kỳ gom lô: `system_setting.anchor_batch_interval_seconds` trong CSDL demo là **600** (seed/migration) trong khi env demo đặt **60** (`GDDD_ANCHOR_BATCH_INTERVAL_SECONDS`); tài liệu `docs/03` ghi 600 và D-06 còn chờ chốt. Service dùng env nên hành vi hiện tại là 60; cần chủ đầu tư chốt giá trị để đồng bộ DB/env sau này. Không chặn nghiệm thu kỹ thuật.
- `CẦN CHỐT` (DNS/TLS): tên miền Blockscout mặc định `explorer.exchange.geoaiot.vn` chưa có DNS; đã triển khai nội bộ và kiểm bằng `Host`/cổng loopback; `EXPLORER_BASE_URL` để trống có chủ đích theo README, cần bật khi DNS trỏ về máy chủ.

## Ghi nhận khác (không chặn)

- `.env.dev` trên máy chủ `root:root` mode `644` (cùng các bản `.bak`); không nằm trong repo/chat, nhưng nên siết `600` khi vận hành vì chứa bí mật cấu hình.
- `anchor_batch_interval_seconds` DB/env nêu trên đã ghi trong `CẦN CHỐT`.
- README cutover ghi `GET /api/v1/admin/anchors` trên gateway công khai trực tiếp `404`, qua tên miền công khai `401 AUTH_REQUIRED`; kiểm lại đúng cả hai (tên miền đi qua gateway quản trị có xác thực).

## Tệp đã tạo/sửa

- Tạo/cập nhật: `/home/quyeths/source-code/GeoIOT.LandExchange/.worktrees/m23-so-cai-besu/reports/verify-so-cai-besu.md` (chỉ báo cáo; không commit, không sửa tệp khác).
