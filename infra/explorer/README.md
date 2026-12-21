# Blockscout tự host cho mạng thử Besu Cô Tô (task T7, thiết kế mục 5.6)

Cụm Compose riêng `gddd-explorer` (tối giản) để tra cứu kỹ thuật mạng thử Hyperledger Besu
IBFT 2.0 (chain ID thử `92612`): block, giao dịch, địa chỉ hợp đồng `AnchorRegistry` và
giao dịch `anchor(...)`. Không phải sàn giao dịch và không tuyên bố tiền thật; đơn vị hiển thị
trên explorer là đơn vị trung tính của mạng thử (`TEST` / “Điểm mạng thử”).

Thành phần: PostgreSQL riêng của Blockscout (`db`), Redis nội bộ (`redis`), backend Blockscout
(`backend`, ảnh ghim `ghcr.io/blockscout/blockscout:9.0.2`) và frontend Blockscout (`frontend`,
ảnh ghim `ghcr.io/blockscout/frontend:v2.3.5`). Không chạy stats/visualizer/sig-provider/NFT
handler/market; tắt các fetcher cần trace/debug vì validator1 chỉ mở `ETH,NET,WEB3`.

## Cổng và mạng

- `127.0.0.1:28600` → frontend (Next.js, cổng trong container `3000`), biến `EXPLORER_FRONTEND_PORT`.
- `127.0.0.1:28601` → backend (Phoenix, cổng trong container `4000`), biến `EXPLORER_BACKEND_PORT`.
- Không mở cổng Besu/RPC mới ra máy chủ hay Internet; chỉ bind `127.0.0.1` cho nginx host.
- Chỉ service `backend` gắn thêm mạng ngoài `gddd-besu-net` (dự án `gddd-besu`) và gọi
  `http://gddd-besu-validator1:8545` (HTTP, không WS, không trace URL).
- PostgreSQL tạo volume riêng `gddd-explorer-db-data`, tách hẳn khỏi CSDL của sàn.

## Triển khai trên máy chủ demo

Thư mục triển khai: `/home/dev/geoiot.exchange/sandat-deploy-dev/infra/explorer/`.

1. Chép `docker-compose.yml`, `.env.example`, `README.md`, `nginx-explorer.conf` vào thư mục
   trên; tạo `.env` (mode `600`, không commit) từ `.env.example` và **điền bí mật trước khi
   chạy `docker compose config`/`up`** — compose dùng `:?` nên thiếu hai biến bí mật sẽ dừng:
   ```bash
   cd /home/dev/geoiot.exchange/sandat-deploy-dev/infra/explorer
   cp .env.example .env && chmod 600 .env
   sed -i "s/^EXPLORER_DB_PASSWORD=.*/EXPLORER_DB_PASSWORD=$(openssl rand -hex 24)/" .env
   sed -i "s/^BLOCKSCOUT_SECRET_KEY_BASE=.*/BLOCKSCOUT_SECRET_KEY_BASE=$(openssl rand -hex 32)/" .env
   # Kiểm không còn giá trị rỗng/trùng trước khi chạy; không in giá trị bí mật ra log.
   docker compose -p gddd-explorer config --quiet
   ```
2. Bảo đảm mạng `gddd-besu-net` đang tồn tại (dự án Besu `gddd-besu` đang chạy) và ảnh
   đã có trên máy chủ (hoặc `docker compose pull`).
3. Dựng cụm và chờ healthcheck:
   ```bash
   docker compose -p gddd-explorer up -d --wait --wait-timeout 600
   docker ps --filter name=gddd-explorer-
   docker logs --tail 100 gddd-explorer-backend
   ```
4. Kiểm nội bộ (trước khi có DNS/TLS):
   ```bash
   curl -s -H 'Host: explorer.exchange.geoaiot.vn' http://127.0.0.1:28600/ | head
   curl -s http://127.0.0.1:28601/api/v2/blocks | head -c 500
   ```
   Kiểm đường tra cứu: `/tx/<tx_hash>`, `/block/<số_khối>`, `/address/0xf7f775426a1cE08d10c40401ca39a4E0ff7f3701`
   (hợp đồng `AnchorRegistry`), xem giao dịch `anchor(...)` trạng thái success.
5. Dọn/log vận hành:
   ```bash
   docker compose -p gddd-explorer logs --tail 200 backend
   docker compose -p gddd-explorer down      # giữ volume dữ liệu
   ```

Backend tự chạy `Elixir.Explorer.ReleaseTasks.create_and_migrate()` trước khi khởi động.
Nếu log backend lặp lỗi RPC trace/debug, kiểm `ETHEREUM_JSONRPC_TRACE_URL`/`TRACE_URLS` để trống
(Blockscout tự tắt internal-transactions/archive-balance fetcher) và các cờ `INDEXER_DISABLE_*`
trong `docker-compose.yml`; không mở thêm method cho validator1.

## Nginx host và TLS (đã bật trên máy chủ demo)

Cấu hình mẫu: `infra/explorer/nginx-explorer.conf` (trên máy chủ là `nginx-explorer.conf`
cùng thư mục triển khai): `/` → frontend, `/api`, `/api-docs`, `/graphql`, `/socket` → backend;
không proxy RPC Besu. Các header chung (`Host`, `X-Real-IP`, `X-Forwarded-*`, `Connection ""`)
đặt ở cấp `server` để kế thừa xuống mọi location; riêng `/socket` khai lại đủ bộ kèm
`Upgrade`/`Connection` cho WebSocket.

Trạng thái ngày 21/12/2026: DNS `explorer.exchange.geoaiot.vn` đã trỏ về máy chủ demo
(`160.250.64.236`). Đã sao lưu `/etc/nginx/conf.d/exchange.geoaiot.vn.conf` thành
`exchange.geoaiot.vn.conf.bak-explorer-20261221140041`, chép `nginx-explorer.conf` thành
`/etc/nginx/conf.d/explorer.exchange.geoaiot.vn.conf`, `nginx -t` đạt và reload. Certbot đã cấp
chứng thư Let's Encrypt cho `explorer.exchange.geoaiot.vn` (hết hạn 21/03/2027) và thêm
redirect HTTP → HTTPS; `https://explorer.exchange.geoaiot.vn/` trả 200, API
`/api/v2/blocks` trả dữ liệu, các trang trang chủ, địa chỉ `AnchorRegistry`
(`0xf7f775426a1cE08d10c40401ca39a4E0ff7f3701`) và giao dịch mốc mở được không lỗi. Certbot
1.22 trên máy chủ in lỗi mã hoá log tiếng Việt (`UnicodeEncodeError`) khi ghi cấu hình nginx
nhưng vẫn ghi cấu hình và cấp chứng thư thành công; `nginx -t` sau đó đạt.
`EXPLORER_BASE_URL=https://explorer.exchange.geoaiot.vn` đã đặt trong `.env.dev` trên máy chủ
(có bản sao `.env.dev.bak-explorer-*`), `citizen-web` đã tạo lại và hai gateway đã khởi động
lại; `/so-cai` hiển thị nút "Mở Blockscout" và liên kết từng giao dịch sang
`https://explorer.exchange.geoaiot.vn/tx/<tx_hash>`.

Xác minh mã nguồn hợp đồng trên Blockscout vẫn tắt (`MICROSERVICE_SC_VERIFIER_ENABLED: "false"`);
Blockscout đọc mã bytecode hợp đồng theo nhu cầu ở trạng thái `latest` nhưng địa chỉ
`AnchorRegistry` có `is_verified=false`. Muốn bật xác minh nguồn phải thêm dịch vụ
`smart-contract-verifier` tự host và cấu hình URL cho backend (chưa nằm trong cụm tối giản này).

Quy trình tham khảo khi dựng lại hoặc đổi tên miền (chạy với `set -e`; dừng ngay nếu sao lưu
lỗi hoặc tệp nguồn không tồn tại):

```bash
set -e
ls -l /etc/nginx/conf.d/exchange.geoaiot.vn.conf   # phải tồn tại mới sao lưu
cp -p /etc/nginx/conf.d/exchange.geoaiot.vn.conf \
   /etc/nginx/conf.d/exchange.geoaiot.vn.conf.bak-explorer-$(date +%Y%m%d%H%M%S)
ls -l /etc/nginx/conf.d/exchange.geoaiot.vn.conf.bak-explorer-* | tail -1
cp -p nginx-explorer.conf /etc/nginx/conf.d/explorer.exchange.geoaiot.vn.conf
nginx -t
systemctl reload nginx
certbot --nginx -d explorer.exchange.geoaiot.vn
curl -I https://explorer.exchange.geoaiot.vn/
```

Certbot chỉ thêm TLS/redirect, không thêm HSTS; nếu muốn bật HSTS sau khi HTTPS ổn định thì
thêm thủ công theo ghi chú trong `nginx-explorer.conf`.

Nếu cần tên miền khác: đổi `EXPLORER_DOMAIN` trong `.env` (và `server_name` trong nginx),
khởi động lại `frontend` để sinh lại cấu hình client (`NEXT_PUBLIC_APP_HOST`/`API_HOST`),
rồi chạy certbot theo tên miền đó. Giao diện sàn liên kết sang explorer qua biến môi trường
lúc chạy `EXPLORER_BASE_URL` của `citizen-web` (đọc trong
`GeoAIOT.LandExchange.Frontend/src/lib/runtimeConfig.ts`, không dùng tiền tố `NEXT_PUBLIC_`).
Khi DNS/TLS xong: đặt `EXPLORER_BASE_URL=https://explorer.exchange.geoaiot.vn` trong `.env.dev`,
tạo lại `citizen-web` rồi khởi động lại `gateway-public`/`gateway-admin`; không sửa cấu hình
`exchange.geoaiot.vn`.

## Ghi chú vận hành đã kiểm trên máy chủ demo

- Besu mặc định chỉ giữ trạng thái lịch sử 512 khối (`--bonsai-historical-block-limit`); hợp
  đồng `AnchorRegistry` được deploy ở khối 13 nên `eth_getCode` tại chính khối 13 trả `null`.
  Vì vậy backend đặt `TRACE_BLOCK_RANGES=14..latest` để fetcher cần trạng thái lịch sử bỏ qua
  khối 13 (khối 13 vẫn được index bình thường, API `/api/v2/blocks` vẫn trả đủ), còn mã hợp
  đồng được fetcher on-demand lấy ở trạng thái `latest` khi mở trang địa chỉ hợp đồng lần đầu
  rồi lưu lại trong CSDL explorer. Nếu có hợp đồng mới được deploy ở khối cũ hơn cửa sổ 512
  khối (khi explorer dừng lâu), mở trang địa chỉ để nạp mã theo nhu cầu hoặc dùng node lưu
  trữ lịch sử; không cần sửa Besu validator1 cho bản demo này.
- `NFT/Token handler`, market, visualizer, sig-provider và xác minh nguồn ngoài đã tắt bằng
  biến môi trường; không có fetcher nào gọi `trace_*`/`debug_*` vì `ETHEREUM_JSONRPC_TRACE_URL`
  để trống và validator1 chỉ mở `ETH,NET,WEB3`.
- Log khởi động của ảnh Blockscout có hai dòng lỗi một lần (`invalid_config_url` khi chưa đặt
  `API_RATE_LIMIT_CONFIG_URL` — tự dùng cấu hình giới hạn nội bộ; `cache_manifest.json` của
  Phoenix không có trong ảnh API) và có thể có cảnh báo on-demand khi nạp mã hợp đồng lần đầu.
  Đây không phải lỗi lặp theo khối và không gọi method RPC không hỗ trợ; nếu thấy lỗi lặp theo
  khối phải dừng và kiểm `docker logs gddd-explorer-backend`.

## Kiểm tra và giới hạn

- Chỉ ghi mốc đọc: explorer không có endpoint ghi/xoá/sửa mốc; không có NFT/token hoá đất.
- Không chứa PII hồ sơ: Besu chỉ lưu dữ liệu neo (`AnchorRegistry`), explorer chỉ đọc RPC đó.
- Ảnh Blockscout ghim tag cố định; nâng cấp phải nâng cặp backend/frontend tương thích và
  kiểm lại log không gọi method không được hỗ trợ trên Besu testnet.
- Không commit `.env`, khoá, volume hay dữ liệu sinh trên máy chủ.
- Lệnh kiểm cấu hình tại gốc kho (cần đặt hai biến bí mật như `.env` vì compose fail-closed;
  trên máy chủ đã có `.env` thì chạy `docker compose -p gddd-explorer config --quiet`):
  ```bash
  EXPLORER_DB_PASSWORD="$(openssl rand -hex 24)" \
  BLOCKSCOUT_SECRET_KEY_BASE="$(openssl rand -hex 32)" \
  docker compose -f infra/explorer/docker-compose.yml config --quiet
  ```
