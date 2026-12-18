# Mạng thử Hyperledger Besu cấp thành phố (task T5.2, M-23)

**Đây là mạng thử trên một máy phát triển, không phải cấu hình sản xuất.** Nó phục vụ Pha 1 của lộ trình sổ
cái (docs/11 mục 11.4a): dựng testnet, thử smart contract ghi mốc (T5.1), viết adapter Besu cho
`blockchain-service` (T5.3), tập dượt vận hành node. Ở Pha 1 sổ cái đang dùng vẫn là chuỗi băm nội bộ
`transaction_hash_chain`; mạng này không thay lớp 1 và không có cờ nào tắt được việc ghi mốc (CLAUDE.md ràng buộc 6).

## Kiến trúc

| Node | Container | IP trong mạng riêng | Vai trò |
|---|---|---|---|
| Boot node | `gddd-besu-boot` | `10.77.26.10` | Điểm khám phá peer, **không tham gia đồng thuận** (khoá không có trong `extraData`). Mở RPC vận hành (`ETH,NET,IBFT,ADMIN`) **chỉ trong mạng riêng** |
| Validator 1 | `gddd-besu-validator1` | `10.77.26.11` | Validator, kiêm RPC ghi mốc cho `blockchain-service` (theo docs/09 mục 9.6: Sở Nông nghiệp và Môi trường). RPC chỉ `ETH,NET,WEB3` |
| Validator 2–4 | `gddd-besu-validator2..4` | `10.77.26.12–14` | Validator, không mở RPC |
| Prometheus (tuỳ chọn) | `gddd-besu-prometheus` | `10.77.26.20` | Thu chỉ số 5 node, hồ sơ Compose `giam-sat` |

- Đồng thuận **IBFT 2.0**, 4 validator: cần ≥ 3 node trực tuyến; tắt 1 vẫn ghi khối, tắt 2 dừng ghi khối.
- Ảnh `hyperledger/besu:24.12.2` (bản chốt: Besu v24.x).
- Mạng riêng tư: **local node permissioning** (`permissions_config.toml` chỉ gồm 5 enode của mạng),
  `static-nodes.json` để 5 node nối thẳng nhau, mạng Docker riêng `gddd-besu-net` (dải `10.77.26.0/24`).
- Dự án Compose riêng `gddd-besu`, tách hẳn khỏi `infra/compose` (`make up`, `make up-v2` không đổi).

### Genesis

Sinh từ `config/ibft-config.template.json`:

| Tham số | Giá trị mạng thử | Ghi chú |
|---|---|---|
| `chainId` | `92612` | `CẦN CHỐT: BESU-CHAIN-ID` — chain ID mạng thành phố chưa chốt (docs/04 QT-AP1). Chỉ dùng cho mạng thử |
| `blockperiodseconds` | 5 | Đề xuất T5.2. Ghi mốc gom lô 10 phút (ADR-005) không cần khối nhanh hơn |
| `requesttimeoutseconds` | 10 | Thời gian chờ một vòng IBFT |
| `epochlength` | 30000 | |
| `gasLimit` | `0x1C9C380` (30.000.000) | Dư cho giao dịch ghi mốc gốc Merkle |
| Phí | `zeroBaseFee: true`, `min-gas-price=0` | Mạng không phí; tài khoản ký và tài khoản quản trị vẫn được cấp số dư trong `alloc` phòng khi bật phí |
| Mốc EVM | `berlinBlock: 0`, `londonBlock: 0`, `shanghaiTime: 0` | Hợp đồng T5.1 (Solidity 0.8.28) biên dịch `evmVersion: london` (không `PUSH0`), chạy được trên London trở lên. Shanghai bật để không chặn hợp đồng biên dịch mặc định; Cancun không bật. Khi chuyển NDAChain (Pha 3) giữ `evmVersion: london` cho tới khi biết NDAChain hỗ trợ tới bản nào |

## Cổng

Chỉ hai cổng ra máy chủ, đều gắn `127.0.0.1`:

| Cổng máy chủ | Đích | Biến |
|---|---|---|
| `127.0.0.1:28545` | RPC HTTP của validator1 (`ETH,NET,WEB3`) | `BESU_RPC_HOST_PORT` |
| `127.0.0.1:28590` | Prometheus (chỉ khi `GIAM_SAT=co`) | `BESU_PROMETHEUS_HOST_PORT` |

P2P (30303), metrics (9545) và RPC vận hành của boot node không mở ra máy chủ. RPC ghi mốc kiểm header `Host`
theo `BESU_RPC_HOST_ALLOWLIST`. Không mở `IBFT`/`ADMIN` ở RPC ghi mốc để bên gọi không bỏ phiếu thêm/bớt
validator được.

`blockchain-service` (T5.3) chạy trong cụm `infra/compose` và được gắn mạng ngoài `gddd-besu-net`
(`networks.besu`, `external: true`, chỉ service này gắn), gọi RPC ghi mốc `http://gddd-besu-validator1:8545`
và RPC vận hành `http://gddd-besu-boot:8545`. Không mở thêm cổng trên máy chủ; RPC ghi mốc vẫn chỉ ở
`127.0.0.1:28545` cho công cụ trên máy. Chain ID, RPC, địa chỉ hợp đồng, khoá ký là cấu hình trong
`.env.dev`, không viết cứng trong mã.

## Cách chạy

```bash
make besu-keygen               # sinh khoá + genesis vào infra/besu/generated/ (ngoài git); besu-up tự gọi nếu chưa có
make besu-up                   # dựng 5 node, chờ healthy và chờ mạng ghi khối
make besu-up GIAM_SAT=co       # kèm Prometheus
make besu-health               # kiểm sức khoẻ (bên dưới)
make besu-drill                # diễn tập tắt 1 rồi 2 validator, bật lại
make besu-backup NODE=validator2
make besu-down                 # dừng, giữ dữ liệu chuỗi
make besu-reset                # dừng, xoá dữ liệu chuỗi (giữ khoá, genesis)
make besu-xoa-khoa XAC_NHAN=co # xoá khoá + genesis; sau đó besu-reset rồi besu-up để có mạng mới
```

Đè giá trị bằng `infra/besu/.env` (không vào git), mẫu ở `.env.example`. Đổi chain ID, chu kỳ khối hay gas
limit thì phải sinh lại genesis (`besu-xoa-khoa`, `besu-reset`, `besu-up`).

`make besu-health` (`scripts/kiem-suc-khoe.sh`) kiểm: 5 container healthy; chain ID; `ibft_getValidatorsByBlockNumber`
trả đúng 4 địa chỉ khớp khoá đã sinh và boot node không nằm trong đó; block tăng; mỗi node có peer và độ lệch chiều
cao ≤ `BESU_MAX_HEIGHT_LAG` (`CẦN CHỐT: BESU-LAG`, docs/10 mục 10.6); chỉ validator1 mở cổng, và chỉ ở 127.0.0.1.

`make besu-drill` (`scripts/dien-tap-mat-node.sh`) giữ validator1 (RPC), tắt validator4 → khối vẫn tăng; tắt thêm
validator3 → khối đứng; bật lại cả hai → khối tăng lại. Đây là bài diễn tập mất một node, mất hai node của M-23
trên mạng thử; biên bản diễn tập thật làm trên mạng bốn cơ quan.

**Hồi phục sau khi mất đồng thuận không tức thì.** Khi chỉ còn 2/4 validator, các node còn chạy đổi vòng IBFT với
thời gian chờ nhân đôi mỗi vòng (`requesttimeoutseconds` 10 → vòng 20, 40, 80, 160, 320 giây...). Node bật lại bắt
đầu từ vòng đầu, phải tới cùng vòng với node đang chạy mới đủ 3 phiếu. Hai lần chạy thử trên máy phát triển (máy đang
tải nặng): lần một, khối cuối 09:59:21, bật lại validator 10:03:10, khối kế tiếp 10:08:20 (vòng 5); lần hai, mất đồng
thuận khoảng 20 giây thì 81 giây sau khi bật lại mạng ghi khối tiếp. Trong lúc đó `blockchain-service`
giữ bản ghi ở hàng đợi chờ ghi mốc (docs/10 mục 10.4). Thời gian khôi phục cho phép thuộc quy chế vận hành (`[CẦN CHỐT]`
docs/10 mục 10.4–10.5); giảm `BESU_REQUEST_TIMEOUT_SECONDS` rút ngắn thời gian này nhưng tăng số lần đổi vòng khi mạng
chậm — chưa thử trên mạng bốn cơ quan.

## Quản lý khoá

`scripts/sinh-khoa.sh` sinh vào `infra/besu/generated/` (bị `.gitignore`, thư mục khoá quyền 700, tệp `key` quyền 600):

| Thư mục | Khoá | Dùng cho |
|---|---|---|
| `keys/validator1..4/` | khoá node validator (sinh bằng `besu operator generate-blockchain-config`) | ký khối IBFT |
| `keys/boot/` | khoá node boot | định danh enode |
| `keys/ghi-moc/` | tài khoản ký giao dịch ghi mốc | `blockchain-service`, `initialWriter` của AnchorRegistry (T5.1) |
| `keys/quan-tri/` | tài khoản quản trị hợp đồng ghi mốc | `initialAdmin` của AnchorRegistry, **tách riêng khoá ký** (CC-213; mạng thử: đơn vị vận hành giữ) |

`generated/thong-tin-mang.env` là bản tóm tắt **không chứa khoá riêng** (chain ID, RPC, địa chỉ các tài khoản,
đường dẫn tệp khoá) cho T5.3. Script không bao giờ ghi đè khoá đã có. Kho chỉ chứa mẫu (`config/*.template.*`,
`.env.example`).

Container Besu chạy bằng người dùng `besu` (uid 1000) và đọc khoá qua bind mount chỉ đọc; máy có uid khác 1000 thì
`besu-entry.sh` của ảnh tự đổi chủ sở hữu tệp khoá khi khởi động.

**Đề xuất cho môi trường thật (không phải bản chốt; quy trình phải được bộ phận an toàn thông tin của Sở thông qua
theo M-23):**
- Mỗi cơ quan **tự sinh khoá validator trên máy ảo của mình** (`besu public-key export` trên máy đó), chỉ gửi
  địa chỉ và enode công khai cho đơn vị dựng genesis. Khoá riêng không rời máy, không nằm trong ảnh máy ảo
  hay mã nguồn (docs/09 mục 9.12: mỗi bản triển khai một mạng, một bộ khoá riêng).
- Validator chạy trên máy ảo, **không trong Kubernetes của sàn** (docs/10 mục 10.2). Khoá để trong kho bí mật của
  cơ quan (HashiCorp Vault hoặc HSM), nạp vào tệp tmpfs quyền 600 khi khởi động dịch vụ.
- Khoá ký `ghi-moc` của `blockchain-service` (service chạy trong Kubernetes của sàn): Kubernetes Secret mã hoá
  ở etcd hoặc Vault Agent Injector, gắn dạng tệp chỉ đọc, service đọc qua biến `GDDD_BESU_SIGNER_KEY_FILE` (cấu hình của `blockchain-service`; `BESU_SIGNER_KEY_FILE` trong `generated/thong-tin-mang.env` chỉ là tóm tắt của mạng thử). Khoá
  `quan-tri` không đưa vào cụm; chỉ dùng khi deploy/đổi quyền hợp đồng, giữ ngoại tuyến.
- Sao lưu khoá: bản mã hoá, hai người giữ, nơi cất khác máy chạy node. Thay khoá validator: thêm khoá mới bằng
  `ibft_proposeValidatorVote` (đa số validator bỏ phiếu) rồi bỏ khoá cũ; thay từng node một.

## Sao lưu dữ liệu node

`make besu-backup NODE=<node>` dừng đúng node đó, nén volume `gddd-besu-<node>-data` vào `infra/besu/backups/`
(ngoài git), bật lại. Bản sao lưu **không chứa khoá**. Chỉ sao lưu từng node một: dừng hai validator cùng lúc là
mạng dừng ghi khối. Một node mất dữ liệu cũng có thể dựng lại bằng đồng bộ đầy đủ từ các node còn lại (cùng genesis,
cùng khoá); mọi mốc cũng dựng lại được từ `audit_log` (docs/10 mục 10.5). Thời gian khôi phục một validator là
`[CẦN CHỐT]` của quy chế vận hành (docs/10 mục 10.5).

## Giám sát

Mọi node bật metrics Prometheus ở cổng nội bộ 9545; `config/prometheus.yml` thu cả 5 node. Chỉ số theo docs/10
mục 10.6: `ethereum_blockchain_height` (chiều cao, độ lệch giữa node), `ethereum_peer_count`, số khối trong
10 phút (`increase(ethereum_blockchain_height[10m])`), số validator online (từ `ibft_getValidatorsByBlockNumber`
và trạng thái node). Ngưỡng lệch khối là `CẦN CHỐT`. Quy tắc cảnh báo và Grafana thuộc cụm giám sát chung, chưa có
trong task này.

## Triển khai bản demo: deploy hợp đồng và nối `blockchain-service`

Quy trình cho bản demo một máy chủ (`landexchange-dev` + `gddd-besu`), không phải sản xuất. Khoá
chỉ sinh trên máy chủ bằng `make besu-keygen`; không chép `generated/`, `backups/`, `.env` vào repo
hay bất kỳ đâu khác. Compose `infra/compose/docker-compose.yml` đọc các biến Besu từ `.env.dev`
(giá trị thật, không commit) và `.env.example` (mẫu an toàn, mặc định `local_hash_chain`/`none`, các
`GDDD_BESU_*` rỗng/0 để service vẫn khởi động khi chưa dựng Besu).

1. **Đồng bộ và dựng mạng Besu trên máy chủ.** Chép `infra/besu/` (trừ `generated/`, `backups/`,
   `.env`) lên máy chủ rồi chạy:
   ```bash
   make -C infra/besu keygen
   make -C infra/besu up
   make -C infra/besu health
   ```
   Kiểm RPC chỉ bind loopback và đúng chain ID mạng thử:
   ```bash
   ss -ltnp | grep 28545        # chỉ phải thấy 127.0.0.1:28545
   curl -s -X POST -H 'Content-Type: application/json' \
     --data '{"jsonrpc":"2.0","id":1,"method":"eth_chainId","params":[]}' \
     http://127.0.0.1:28545    # phải trả "result":"0x169c4" (92612)
   ```
2. **Deploy `AnchorRegistry`.** Build binary Linux amd64 từ `services-go/blockchain`, chép kèm
   `contracts/solidity/abi/AnchorRegistry.bin-runtime` lên máy chủ, chạy với khoá quản trị
   `generated/keys/quan-tri/key` và địa chỉ người ghi suy từ `generated/keys/ghi-moc/key`:
   ```bash
   CGO_ENABLED=0 GOOS=linux GOARCH=amd64 go build -o /tmp/besu-deploy ./cmd/besu-deploy
   # trên máy chủ:
   ./besu-deploy -rpc http://127.0.0.1:28545 -chain-id 92612 \
     -admin-key-file infra/besu/generated/keys/quan-tri/key \
     -writer-key-file infra/besu/generated/keys/ghi-moc/key \
     -runtime-bin AnchorRegistry.bin-runtime
   ```
   Lệnh in `GDDD_BESU_CONTRACT_ADDRESS` và dòng `tx=… block=…`. Ghi lại địa chỉ và block deploy
   (kiểm thêm `eth_getCode <địa chỉ>` trả mã không rỗng). **Không** mount khoá `quan-tri` vào cụm.
3. **Đặt biến trong `.env.dev` trên máy chủ** (không commit), giữ nguyên các giá trị khác:
   ```dotenv
   GDDD_LEDGER_PRIMARY_NETWORK=local_hash_chain
   GDDD_LEDGER_SECONDARY_NETWORK=none
   GDDD_BESU_RPC_URL=http://gddd-besu-validator1:8545
   GDDD_BESU_CHAIN_ID=92612
   GDDD_BESU_CONTRACT_ADDRESS=0x...        # kết quả besu-deploy
   GDDD_BESU_CONTRACT_DEPLOY_BLOCK=<block> # kết quả besu-deploy
   GDDD_BESU_SIGNER_KEY_FILE=/besu/signer.key
   GDDD_BESU_CONFIRMATIONS=1
   GDDD_BESU_BLOCK_PERIOD=5s
   GDDD_BESU_OPS_RPC_URL=http://gddd-besu-boot:8545
   GDDD_ANCHOR_BATCH_INTERVAL_SECONDS=60
   GDDD_ANCHOR_IMMEDIATE_TYPES=case_approval,case_rejection,legal_data_change,restriction_add,privacy_request_decision
   ```
   `GDDD_ANCHOR_IMMEDIATE_TYPES` phải giữ đủ năm loại bắt buộc; không có biến/cờ nào tắt ghi mốc.
4. **Bản sao khoá ký cho container `nonroot` (uid `65532`).** Compose mount
   `./secrets/besu-signer.key:/besu/signer.key:ro`; thư mục `infra/compose/secrets/` nằm ngoài
   `generated/` (700) để container đi qua được và đã bị `.gitignore`:
   ```bash
   install -d -m 755 infra/compose/secrets
   install -m 400 -o 65532 -g 65532 infra/besu/generated/keys/ghi-moc/key infra/compose/secrets/besu-signer.key
   ```
   Không chmod mở `generated/keys/`; khoá `quan-tri` không có bản sao trong `infra/compose/secrets/`.
5. **Khởi động lại riêng `blockchain-service`** (mạng `gddd-besu-net` do project `gddd-besu` tạo phải
   đang tồn tại):
   ```bash
   docker compose -p landexchange-dev -f infra/compose/docker-compose.yml \
     --env-file .env.example --env-file .env.dev --profile v2 \
     up -d --no-deps --wait blockchain-service
   ```
   Log khởi động phải có dòng `đầu nối sổ cái Besu` (in RPC, chain ID, địa chỉ hợp đồng, địa chỉ
   signer — không in khoá), không có lỗi đọc tệp khoá, không cảnh báo `KeyFileTooOpen`, không lệch
   `system_setting`. Ở Pha 1 (`local_hash_chain`/`none`) service vẫn ghi lớp 1 và chỉ kiểm/track hợp
   đồng Besu; không có lô nào ghi lên Besu cho tới khi cấu hình Pha 2a được duyệt.
6. **Pha 2a và Pha 2b** theo đúng thứ tự phê duyệt ở `docs/runbooks/cutover-besu.md`:
   - Pha 2a (ghi kép): sau khi đổi cấu hình `ledger_secondary_network = besu` được duyệt, đặt
     `GDDD_LEDGER_SECONDARY_NETWORK=besu` rồi khởi động lại; kiểm mỗi lô có hai dòng (lớp 1 primary,
     `besu` secondary) và `cross_check_status = matched`.
   - Pha 2b (cutover): sau khi đổi `ledger_primary_network = besu`, `ledger_secondary_network = none`
     được duyệt, đặt hai biến tương ứng rồi khởi động lại; lớp 1 tự thành `archive` và vẫn ghi.
   - Không đổi `GDDD_BESU_CONTRACT_ADDRESS` trên môi trường đã có lô; đường lùi là đưa hai biến về
     `local_hash_chain`/`none`. Mất đồng thuận thì lô nằm chờ, nghiệp vụ vẫn chạy (mục "Khôi phục"
     trong `docs/runbooks/khoa-ghi-moc.md`).

## Giới hạn

- Năm node chạy trên một máy, một mạng Docker: không thử được độ trễ mạng giữa bốn cơ quan, tường lửa, NAT.
- Cấu hình máy theo bản chốt (4 vCPU, 16 GB RAM, 500 GB SSD mỗi validator) không áp ở đây; mỗi node giới hạn
  heap 1 GB.
- Khoá sinh trên cùng một máy bởi một người: trái với mô hình mỗi cơ quan giữ khoá của mình. Chỉ dùng cho mạng thử.
- Chưa bật account permissioning; hợp đồng T5.1 tự kiểm quyền ghi (`initialWriter`).
- Chưa có TLS cho RPC; ở môi trường thật RPC ghi mốc đi qua kênh riêng có TLS giữa sàn và validator 1.
