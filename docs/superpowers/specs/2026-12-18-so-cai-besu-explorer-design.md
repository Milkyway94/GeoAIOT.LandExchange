# Sổ cái Besu thật + màn Sổ cái minh bạch + Blockscout — thiết kế

- Ngày: 2026-12-18
- Trạng thái: nháp chờ duyệt
- Liên quan: `docs/11-ke-hoach.md` mục 11.4a (lộ trình sổ cái), M-23; `docs/04-api.md`; `docs/07-man-hinh.md`; `docs/09-bao-mat.md`; `.claude/agents/verifier`; `infra/besu/`; `services-go/blockchain/`.

## 1. Mục tiêu và lý do

Bản demo Cô Tô hiện chỉ chạy lớp 1 `local_hash_chain` và chưa có Besu trên máy chủ demo.
Người dùng cần:

1. Dựng **mạng Hyperledger Besu thử nghiệm thật** (4 validator IBFT 2.0 + boot node) trên máy chủ demo, deploy hợp đồng `AnchorRegistry`, cấu hình `blockchain-service` ghi mốc thật lên Besu.
2. Đi hết lộ trình **Pha 2a (ghi kép: `local_hash_chain` primary + `besu` secondary) rồi cutover sang Pha 2b (`besu` primary, `local_hash_chain` archive)** bằng đúng luồng cấu hình có phê duyệt.
3. Cho **người dùng công khai** xem sổ cái:
   - **A.** Trang “Sổ cái minh bạch” tiếng Việt trong web sàn (`/so-cai`) + API đọc sổ cái công khai, lọc dữ liệu công khai an toàn (chỉ bằng chứng kỹ thuật, không nội dung hồ sơ/PII).
   - **C.** Tự host **Blockscout** trên một subdomain riêng (mặc định `explorer.exchange.geoaiot.vn`, cấu hình được) để tra cứu `tx_hash`, block, hợp đồng và lịch sử giao dịch đầy đủ kiểu explorer; trang A liên kết sang Blockscout.

Ngoài ra cần sửa đặc tả đang cấm công khai `tx_hash`/số khối ở cổng công dân (do chủ dự án đã chốt mở lại quyết định này).

## 2. Phạm vi

### Trong phạm vi

- Đồng bộ `infra/besu/` lên máy chủ demo, sinh khoá tại máy chủ, dựng 5 node Besu, deploy `AnchorRegistry`.
- Cấu hình `blockchain-service` (compose + `.env.dev`) nối Besu qua mạng Docker nội bộ; bật kiểm tra hai khoá sổ cái với `transaction.system_setting`.
- Tạo tài khoản demo `system_admin` để đề nghị đổi cấu hình, dùng `dang.thi.lan` (`unit_leader`) phê duyệt lần lượt Pha 2a và Pha 2b.
- API công khai mới của `blockchain-service` cho sổ cái (chỉ dữ liệu Besu đã xác nhận).
- Màn công dân `C-23` (mã tạm, contract-owner chốt số hiệu) “Sổ cái minh bạch” `/so-cai`, lối vào từ `/tra-cuu-ma-xac-minh`, footer/hướng dẫn và mục “Sổ cái” trên thanh điều hướng chính cổng công dân (thay đổi ngày 21/12/2026 theo yêu cầu chủ dự án; thanh tab dưới điện thoại vẫn 5 tab).
- Bộ `infra/explorer/` (Blockscout backend + frontend + Postgres + Redis, tối giản) chạy nội bộ, cấu hình subdomain trong nginx host; bật TLS/DNS khi subdomain sẵn sàng.
- Cập nhật `docs/04`, `docs/07`, `docs/09`, `contracts/openapi/blockchain-service.openapi.yaml`, `specs/openapi.yaml` (qua `contract-owner`), gateway route APISIX nếu cần.
- Kiểm thử và triển khai lên máy chủ demo, xác nhận bằng giao diện thật: ghi mốc ra Besu, xem trên A, mở đúng giao dịch trên Blockscout.

### Ngoài phạm vi / phản mục tiêu

- Không mở RPC Besu (`28545` hoặc cổng mới) ra Internet; không thêm cổng công khai ngoài 80/443.
- Không đưa nội dung hồ sơ, tên/CCCD/số điện thoại, mã hồ sơ, người thực hiện, `anchor_group_id`, `record_hash` lên API/UI công khai hay lên Besu.
- Không tạo NFT/token hoá đất, không có nút hủy/sửa/xoá mốc, không có cờ tắt ghi mốc.
- Không phải mạng thành phố thật nhiều cơ quan; đây là testnet một máy chủ, chain ID thử `92612`.
- Không tự ý sửa mã nguồn hợp đồng Solidity (dùng `AnchorRegistry` hiện có); không đổi lược đồ DB nếu không cần.
- Không dùng Blockscout visualizer/stats/sig-provider/đa chuỗi/market; không phải explorer đầy đủ tính năng.
- Không backfill các lô chỉ có ở `local_hash_chain` trước khi bật Besu; sổ cái công khai bắt đầu từ các lô Besu (hiện live đang có 0 lô nên không mất lịch sử).

## 3. Ràng buộc và giả định

- Mọi thao tác duyệt/từ chối/sửa dữ liệu pháp lý vẫn ghi mốc bắt buộc (CLAUDE.md ràng buộc 6). Không thêm biến/cờ bỏ qua.
- Chỉ đổi **lớp primary/secondary** theo lộ trình; không xoá dữ liệu mốc cũ.
- Khóa riêng Besu sinh trên máy chủ bằng `make besu-keygen`, nằm trong `infra/besu/generated/` (gitignore), không đưa vào repo/chat; `blockchain-service` đọc bản sao khoá ký `ghi-moc` đã cấp quyền cho user container `nonroot` (uid `65532`, quyền `400`). Khoá quản trị hợp đồng không mount vào cụm.
- Máy chủ demo còn ~24 GB RAM, ~127 GB đĩa; dựng Besu (5 node heap 1 GB) + Blockscout tối giản, đặt `mem_limit` và không bật Prometheus để tiết kiệm. Có thể thêm giới hạn RAM cho Blockscout.
- Subdomain Blockscout chưa có trong chứng thư hiện tại (`exchange.geoaiot.vn`). Triển khai Blockscout nội bộ trước, kiểm bằng `Host` header; khi DNS `explorer.exchange.geoaiot.vn` trỏ về máy chủ thì bật server block nginx + TLS certbot. Tên miền đặt bằng cấu hình, không hardcode trong ứng dụng.
- Không đụng container/dự án khác trên máy chủ; chỉ dự án `landexchange-dev`, dự án Besu `gddd-besu`, dự án explorer mới.
- Đặc tả về việc cấm công khai `tx_hash`/số khối đã được chủ dự án đồng ý sửa; mọi thay đổi `docs/`, `contracts/`, `specs/` do `contract-owner` thực hiện và chạy các kiểm tra hợp đồng.
- Phiên điều phối có quyền SSH root/docker tới máy chủ demo và được phép sửa nginx host + chạy certbot như các lần triển khai trước.

## 4. Phương án đã cân nhắc và lựa chọn

### 4.1 Explorer cho public

1. **Chỉ trang A nhẹ trong web sàn** — an toàn, tiếng Việt, nhưng không phải explorer đầy đủ, không duyệt cây contract/call data sâu.
2. **Chỉ mở Blockscout** — đầy đủ kỹ thuật nhưng UI tiếng Anh mặc định, không giải thích nghiệp vụ Việt, khó nhấn mạnh “chỉ có bằng chứng kỹ thuật”.
3. **Cả A + C (đã chọn)** — A làm trang vào chính thống, giải thích giới hạn dữ liệu và liệt kê lô; C làm explorer kỹ thuật đầy đủ cho `tx_hash`, block, contract.
   - Đã loại C dưới dạng subpath `/explorer/`: Blockscout frontend không hỗ trợ `basePath`; chỉ dùng subdomain riêng.

### 4.2 Cách nối `blockchain-service` tới Besu

1. `host.docker.internal:28545` — rủi ro vì RPC chỉ bind `127.0.0.1`, container không gọi được chắc chắn.
2. **Gắn `blockchain-service` và Blockscout backend vào mạng Docker ngoài `gddd-besu-net`, gọi `http://gddd-besu-validator1:8545` (ghi mốc) và `http://gddd-besu-boot:8545` (vận hành/đếm validator)** — đã chọn; không mở thêm cổng máy chủ.

### 4.3 Pha sổ cái

1. Chỉ Pha 2a — an toàn nhưng giao diện chính vẫn báo chuỗi băm nội bộ.
2. **Pha 2a rồi cutover Pha 2b (đã chọn)** — chứng minh đối chiếu `matched`, rồi chuyển `besu` làm primary để mã xác minh/trạng thái chính là Besu; lớp 1 chuyển archive vẫn ghi.
3. Chạy thẳng Pha 2b — bỏ qua bước kiểm chứng ghi kép.

## 5. Thiết kế chi tiết

### 5.1 Mạng Besu và hợp đồng ghi mốc

- Dùng đúng `infra/besu/` hiện có: 4 validator + 1 boot node, IBFT 2.0, chain ID thử `92612`, block 5s, gas limit/tham số genesis giữ nguyên; mạng `gddd-besu-net` dải `10.77.26.0/24`; chỉ `127.0.0.1:28545` mở ra máy chủ. Không bật `GIAM_SAT=co`.
- Trên máy chủ: đồng bộ `infra/besu` (và các tệp liên quan nếu thiếu), chạy `make besu-keygen`, `make besu-up`, `make besu-health`; sao lưu `generated/thong-tin-mang.env` không chứa khoá riêng. Không chép khoá từ máy khác.
- Deploy `AnchorRegistry` bằng `services-go/blockchain/cmd/besu-deploy` (build static binary Linux amd64 hoặc chạy trong container Go): khoá quản trị `generated/keys/quan-tri/key` ký deploy, `initialWriter` là địa chỉ khoá `ghi-moc`; kiểm chain ID, in `GDDD_BESU_CONTRACT_ADDRESS` và block deploy. Ghi các giá trị (không phải khoá) vào `.env.dev`.
- File ký ghi mốc cho container: bản sao `generated/keys/ghi-moc/key` chỉ đọc trong container tại `/besu/signer.key`; chủ sở hữu uid `65532`, mode `400` để `KeyFileTooOpen` không cảnh báo và user `nonroot` đọc được.

### 5.2 Cấu hình `blockchain-service` và compose

- Sửa `infra/compose/docker-compose.yml` (service `blockchain-service`):
  - Đọc `GDDD_LEDGER_PRIMARY_NETWORK`, `GDDD_LEDGER_SECONDARY_NETWORK` từ env với mặc định `local_hash_chain`/`none`.
  - Thêm `GDDD_TRANSACTION_GRPC_ADDR: transaction-service:8081` để service so hai khoá sổ cái với `transaction.system_setting` lúc khởi động (lệch thì từ chối khởi động – giữ nguyên luật EV-07).
  - Truyền các biến `GDDD_BESU_RPC_URL`, `GDDD_BESU_CHAIN_ID`, `GDDD_BESU_CONTRACT_ADDRESS`, `GDDD_BESU_CONTRACT_DEPLOY_BLOCK`, `GDDD_BESU_SIGNER_KEY_FILE=/besu/signer.key`, `GDDD_BESU_CONFIRMATIONS=1`, `GDDD_BESU_BLOCK_PERIOD=5s`, `GDDD_BESU_OPS_RPC_URL=http://gddd-besu-boot:8545`, các chu kỳ monitor/reconcile; chỉ bắt buộc khi dùng Besu.
  - Đặt `GDDD_ANCHOR_BATCH_INTERVAL_SECONDS=60` (giá trị demo, chờ `D-06` là đề xuất; loại tức thời vẫn ghi ngay không phụ thuộc chu kỳ này) — ghi chú rõ trong `.env.example`/README.
  - Thêm mạng ngoài `besu` (`external: true`, `name: gddd-besu-net`) vào service; mount file khoá `/besu/signer.key:ro`.
- Phần adapter Besu, ký giao dịch, xác nhận khối, đối chiếu `cross_check` và đọc `validators_online` đã được hiện thực sẵn trong `services-go/blockchain` (T5.3–T5.5); hạng mục này chỉ cấu hình, không viết mới adapter.
- `.env.dev` trên máy chủ giữ các giá trị thật của Besu; `.env.example` repo chỉ ghi biến mẫu rỗng/an toàn. Không để lộ bí mật.
- Khi Pha chưa bật Besu, cấu hình mặc định không bị vỡ (service vẫn khởi động với `local_hash_chain`/`none`, không gắn mạng besu nếu không cần hoặc chấp nhận mạng ngoài tồn tại; tránh để `docker compose up` lỗi khi Besu chưa chạy — builder chọn cách cấu hình phù hợp bằng profile/env hoặc gắn mạng ngoài đã tạo).

### 5.3 Lộ trình Pha 2a → Pha 2b bằng cấu hình có phê duyệt

- Tạo tài khoản demo `system_admin` (ví dụ `quantri.hethong`, mật khẩu demo ghi trong `README-coto`; `identity.officer` + vai trò `system_admin`, không xem nội dung hồ sơ). Dùng `dang.thi.lan` (`unit_leader`) hiện có để phê duyệt.
- **Pha 2a:** vào A-12 (Cài đặt) bằng `system_admin`, đề nghị `ledger_secondary_network = besu`; duyệt bằng `dang.thi.lan`; cập nhật `.env.dev` cùng giá trị, khởi động lại `blockchain-service`. Kiểm tra `GET /admin/anchors`, `/admin/ledger/status`: mỗi lô có hai dòng `local_hash_chain` primary + `besu` secondary, `cross_check_status = matched`; Besu `status = healthy`, `validators_online = 4`.
- **Pha 2b:** đề nghị `ledger_primary_network = besu`, `ledger_secondary_network = none` (theo đúng API cấu hình: `ledger_secondary_network` không được trùng primary; đổi secondary về `none` trước/sau cho hợp lệ); duyệt bằng `unit_leader`; cập nhật env và khởi động lại. Kiểm tra `besu` primary + `local_hash_chain` archive vẫn ghi; mã xác minh/trạng thái chính lấy từ Besu; đổi ngược về `local_hash_chain` là đường lùi. Mã `ledger.Layers` (`services-go/blockchain/internal/ledger/types.go`) tự thêm `local_hash_chain` với `RoleArchive` khi primary=`besu`, secondary=`none`; lớp 1 vẫn ghi tự động, không cần cấu hình thêm.
- Điều kiện/giới hạn cấu hình của API được giữ nguyên (không sửa thẳng CSDL để né `LEDGER_CUTOVER_NOT_READY`). Nếu API từ chối do trạng thái chưa đạt, xử lý đúng nguyên nhân (health/pending) rồi mới thử lại.
- Việc đổi cấu hình sinh bản ghi `setting_change` được kiểm toán và ghi mốc; đây là nguồn bản ghi chắc chắn đầu tiên để kiểm chứng Besu. Đồng thời cố gắng chạy một nghiệp vụ thực (ví dụ duyệt/từ chối hồ sơ mẫu nếu luồng hiện có hoạt động) để có bản ghi `case_approval`/`case_rejection` ghi mốc; nếu luồng hồ sơ chưa sẵn sàng trong demo thì không chặn phạm vi, ghi rõ trong báo cáo.

### 5.4 API công khai “Sổ cái minh bạch” (contract-owner + backend)

- Thêm vào `contracts/openapi/blockchain-service.openapi.yaml` (và tài liệu `docs/04`):
  - `GET /api/v1/ledger/anchors` (public, không yêu cầu token): danh sách lô đã xác nhận trên **besu**, mới nhất theo `block_number`/thời gian; tham số `page`, `page_size` (mặc định 20, tối đa 50), `block_number` (chính xác), `tx_hash` (chính xác nếu có); trả `data` + `meta` phân trang. Trường công khai khớp lược đồ `blockchain.blockchain_anchor`: `network` (`besu`), `block_number`, `tx_hash`, `merkle_root` (dạng hex tiền tố `0x`), `event_count`, `chain_id` (text), `confirmed_at` (ISO 8601 kèm múi giờ; thay cho `anchored_at`); `contract-owner` chốt tên trường cuối trong OpenAPI. Các cột này đã có sẵn trong bảng, dự kiến không cần migration DB (nếu cần index thì qua `contract-owner`). Trang A hiển thị thời điểm theo `confirmed_at` (giờ Việt Nam). **Không** trả `id`, `anchor_group_id`, `anchor_mode`, `anchor_role` chi tiết nội bộ, `record_hash`, người/target, mã hồ sơ.
  - `GET /api/v1/ledger/anchors/{tx_hash}` (public): chi tiết một lô cùng bộ trường; `tx_hash` không hợp lệ/không có → `VALIDATION_FAILED`/`NOT_FOUND` đúng hợp đồng. Chỉ trả lô `network = 'besu' AND status = 'confirmed'`.
  - Mọi lỗi/không tìm thấy không lộ thông tin nội bộ; không trả dữ liệu `pending`/`failed`.
- Query đọc từ `blockchain.blockchain_anchor` (chỉ cột công khai), không gọi Besu đồng bộ trên mỗi request công khai.
- Thêm route APISIX public `/api/v1/ledger/*` → `blockchain-service:8080`, gắn nhóm hạn mức/rate limit phù hợp (như nhóm tra cứu công khai), chỉ cho GET.
- Cập nhật `docs/07`: thêm màn `C-23` (mã do contract-owner chốt) “Sổ cái minh bạch”, nguồn API, quy tắc công khai; cập nhật `docs/09` bảng “công khai/không công khai” đối với `tx_hash`, `block_number`, `merkle_root`; cập nhật các câu đang cấm tuyệt đối ở `docs/04`, `docs/07`, `docs/09` (chỉ nêu lại giới hạn còn lại: không nội dung hồ sơ/PII/người thực hiện). Sinh lại `specs/openapi.yaml` bằng `python3 contracts/openapi/gop-openapi.py`, chạy các script kiểm hợp đồng.

### 5.5 Màn A — “Sổ cái minh bạch” (`/so-cai`)

- Trang công khai trong `(public)` (header/footer công dân hiện tại), responsive, phong cách Cô Tô; lối vào từ `/tra-cuu-ma-xac-minh` (liên kết trong phần giải thích), footer và mục “Sổ cái” trên thanh điều hướng chính (thay đổi ngày 21/12/2026 theo yêu cầu chủ dự án; thanh tab dưới điện thoại vẫn 5 tab).
- Nội dung:
  - Tiêu đề “Sổ cái minh bạch”, đoạn giải thích ngắn: chỉ gồm mã giao dịch, gốc Merkle, số khối, thời gian của các lô đã ghi trên mạng Besu thử nghiệm; không chứa nội dung hồ sơ hay thông tin cá nhân; đây là bằng chứng kỹ thuật, không phải giá trị pháp lý của giao dịch.
  - Thẻ tổng hợp: số lô đã ghi, lô gần nhất (số khối), thời điểm cập nhật; nút làm mới; nếu cấu hình lúc chạy `EXPLORER_BASE_URL` (qua `runtimeConfig.explorerBaseUrl`, không dùng tiền tố `NEXT_PUBLIC_`) thì nút “Mở Blockscout”.
  - Ô tìm kiếm theo mã giao dịch hoặc số khối (client gọi API với `tx_hash`/`block_number`); bảng phân trang giống phong cách “Sổ cái Blockchain” của LandChain nhưng dùng nhãn tiếng Việt và dữ liệu thật: `Khối`, `Thời gian`, `Mã giao dịch` (rút gọn + nút sao chép), `Gốc Merkle` (rút gọn + sao chép), `Số bản ghi`, nút `Xem trên Blockscout` (mở tab mới, có `rel="noopener noreferrer"`; ẩn nếu chưa cấu hình).
  - Bấm một dòng mở drawer/chi tiết: đầy đủ `tx_hash`, `block_number`, `merkle_root`, `event_count`, `confirmed_at` (giờ Việt Nam), `chain_id`, liên kết Blockscout, nút sao chép.
  - Trạng thái rỗng/đang tải/lỗi rõ ràng, không bịa số; khi lỗi có nút thử lại. Không hiển thị bất kỳ liên kết nội bộ hồ sơ nào.
- Viết component tách logic thuần để kiểm thử (format hash, ghép URL Blockscout, gọi API query); thêm test unit cho page.

### 5.6 Blockscout C

- Thư mục mới `infra/explorer/` (compose riêng, project `gddd-explorer`) gồm tối thiểu:
  - `db` PostgreSQL riêng (volume riêng, chỉ mạng nội bộ của explorer).
  - `redis` (nếu backend yêu cầu; bật tối thiểu).
  - `backend` Blockscout (image ghim phiên bản ổn định, ưu tiên bản tương thích Besu đã kiểm thử; `CHAIN_ID=92612`, RPC HTTP nội bộ `http://gddd-besu-validator1:8545`, variant Besu/geth phù hợp thực tế; tắt market, tắt các tính năng cần trace/debug không có trên Besu; đặt tên mạng/đơn vị tiền hiển thị là mạng thử, không tuyên bố tiền thật).
  - `frontend` Blockscout (cùng phiên bản tương thích backend, cấu hình API host/protocol theo subdomain, `NEXT_PUBLIC_NETWORK_ID=92612`, `NEXT_PUBLIC_IS_TESTNET=true`, thông tin mạng tiếng Việt/“Mạng thử Besu Cô Tô”).
  - Không chạy stats/visualizer/sig-provider/nft handler trong bản tối giản; đặt `mem_limit` và log rotation.
- Mạng: `default` riêng của explorer + network ngoài `gddd-besu-net` chỉ cho backend (và công cụ kiểm tra) để gọi validator1. Không xuất cổng RPC ra host; chỉ bind frontend/backend ra `127.0.0.1` (ví dụ `28600`, `28601`) cho nginx host proxy.
- Host nginx:
  - Thêm server block cho `explorer.exchange.geoaiot.vn` (tên cấu hình được; nếu người dùng xin domain khác thì đổi ở đây và biến lúc chạy `EXPLORER_BASE_URL`): `/` → frontend, `/api` (và `/socket` nếu cần) → backend; TLS bằng certbot khi DNS đã trỏ về máy chủ; bảo mật header cơ bản, không mở RPC.
  - Trước khi có DNS: dựng stack, kiểm nội bộ bằng `curl -H 'Host: explorer.exchange.geoaiot.vn' http://127.0.0.1:28600/` và API; thêm server block + certbot sau khi DNS sẵn sàng; ghi hướng dẫn vận hành vào README.
- Kiểm thử thực tế: trang `/tx/<tx_hash>`, `/block/<block_number>`, trang địa chỉ contract `AnchorRegistry` hiển thị giao dịch `anchor(...)` và trạng thái success; nếu dễ thì xác minh mã nguồn contract qua Blockscout API (không bắt buộc chặn).
- Không để Blockscout lộ dữ liệu nội bộ: chỉ RPC công khai của Besu (chỉ có anchor data; Besu không lưu hồ sơ/PII).

### 5.7 Kiểm thử, nghiệm thu và triển khai

- Hợp đồng: chạy các kiểm tra hợp đồng hiện có sau khi contract-owner cập nhật docs/openapi/specs; Buf/OpenAPI nếu có.
- Go: `go test ./...` (kèm `-race` cho phần liên quan) cho `blockchain-service`; test public API chỉ trả trường công khai, lọc confirmed/besu, phân trang, 404/400, không có `record_hash`/`anchor_group_id`.
- Web: `pnpm typecheck`, `eslint`, `vitest` cho page mới và test hiện có; kiểm tra accessibility/nhãn nút, không lỗi console.
- Infra: `make -C infra/besu config`, `make besu-health`; deploy thật, `docker ps` healthy; kiểm tra ghi mốc Pha 2a (`matched`) rồi Pha 2b (`besu` primary); kiểm tra `GET /api/v1/ledger/anchors` công khai trả dữ liệu đúng, không có trường nội bộ; Playwright kiểm tra `/so-cai` tìm theo tx hash/số khối, sao chép, mở Blockscout; kiểm tra link `explorer.../tx/<hash>` mở đúng giao dịch.
- Kiểm tra bảo mật: không có khoá/bí mật trong git; cổng chỉ `127.0.0.1` cho RPC; API công khai không chứa PII; không có endpoint ghi/xoá công khai; không thêm nút tắt ghi mốc.
- Triển khai theo đúng quy trình repo: worktree theo mốc/nhánh, `contract-owner` sửa docs/openapi trước, các service/agent triển khai, `verifier` nghiệm thu, sau đó hợp nhất; deploy lên máy chủ demo `landexchange-dev` (và `gddd-besu`, `gddd-explorer`) như các lần trước; cập nhật README vận hành.

## 6. Điều còn để người triển khai quyết

- Chọn phiên bản Blockscout cụ thể tương thích Besu 24.12 và bộ biến môi trường chính xác (gồm giá trị `ETHEREUM_JSONRPC_VARIANT`, cờ tắt trace) sau khi thử nghiệm; ghim image.
- Cách đưa tài khoản demo `system_admin` vào Keycloak/identity, mật khẩu/README; quy trình thao tác UI A-12 và phê duyệt.
- Có chạy được một quy trình hồ sơ thực (duyệt/từ chối) trên bản demo hay không; nếu không, dùng thay đổi cấu hình `setting_change` làm bản ghi nghiệm thu.
- Chi tiết bố cục responsive trang `/so-cai` theo design system hiện có; vị trí link vào trang.
- Tên miền thực tế của Blockscout (mặc định `explorer.exchange.geoaiot.vn`) và thời điểm DNS/TLS sẵn sàng.
- Có cần index bổ sung cho truy vấn công khai không (đo thực tế trước; nếu cần thì qua contract-owner).
