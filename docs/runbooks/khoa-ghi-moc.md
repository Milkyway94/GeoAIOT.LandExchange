# Khoá ghi mốc và khôi phục mạng Besu

Task T5.4 ([kế hoạch thực thi](../13-ke-hoach-thuc-thi.md) mục 13.11). Người đọc: đơn vị vận hành sàn, người giữ khoá quản trị hợp đồng, đầu mối vận hành validator của bốn cơ quan.

## Phần nào là bản chốt, phần nào là đề xuất

| Nội dung | Nguồn |
|---|---|
| Phải có quy trình sinh, giữ, sao lưu, thay khoá validator, được bộ phận an toàn thông tin của Sở thông qua; diễn tập mất một và hai node | **Theo bản chốt** ([kế hoạch](../11-ke-hoach.md) M-23, mục 11.4a) |
| Hợp đồng `AnchorRegistry`: danh sách người ghi, không thu được người ghi cuối cùng, một địa chỉ quản trị chuyển giao hai bước | **Đề xuất của tài liệu** (task T5.1, [bảo mật](../09-bao-mat.md) mục 9.6). Ai giữ khoá quản trị: `[CẦN CHỐT]` `CC-213` |
| Các bước dưới đây | **Đề xuất của tài liệu** (task T5.4). Quy trình thật phải được bộ phận an toàn thông tin của Sở thông qua và ghi vào quy chế vận hành chung (`CC-102`) |

Ba loại khoá, không dùng lẫn:

| Khoá | Ai dùng | Ở đâu (đề xuất, `infra/besu/README.md` mục "Quản lý khoá") |
|---|---|---|
| Khoá validator (4 khoá) | Node validator của từng cơ quan, ký khối IBFT 2.0 | Máy ảo của cơ quan, kho bí mật hoặc HSM của cơ quan; không rời máy |
| Khoá ký ghi mốc | `blockchain-service`, gửi giao dịch `anchor(...)` | Hệ quản lý khoá của sàn, gắn vào container dạng tệp chỉ đọc quyền 600, đường dẫn ở `GDDD_BESU_SIGNER_KEY_FILE`; không nằm trong biến môi trường hay tệp cấu hình ([tích hợp](../05-tich-hop.md) mục 5.19) |
| Khoá quản trị hợp đồng | Người giữ theo `CC-213`, chỉ khi deploy, thêm hoặc bớt người ghi, chuyển quyền quản trị | Ngoại tuyến, không đưa vào cụm Kubernetes của sàn |

## 1. Một khoá ký, một tiến trình gửi

Không chạy hai tiến trình gửi giao dịch ghi mốc **cùng một khoá ký** trên cùng một mạng. Hai tiến trình cùng khoá tranh nhau nonce: giao dịch bị thay thế hoặc từ chối, lô chậm xác nhận. Đầu nối không ghi mốc hai lần nhờ đọc `getAnchor` trước khi gửi và coi `AnchorAlreadyRecorded` là đã ghi, nhưng điều đó chỉ ngăn ghi trùng, không ngăn tranh nonce.

Từ task T5.5, `blockchain-service` chọn một bản sao chạy vòng gửi của mỗi lớp chuỗi khối bằng **khoá tư vấn PostgreSQL mức phiên** (`pg_try_advisory_lock`, đề xuất của tài liệu, ghi lại ở task T5.C1). Bản sao giữ khoá thì gửi; bản sao khác bỏ qua vòng gửi lớp đó và thử lấy khoá ở lượt sau. Lớp 1 (`local_hash_chain`) không lấy khoá nào ở đây: mọi bản sao vẫn ghi lớp 1.

| Khoá tư vấn | Việc | Ghi chú |
|---|---|---|
| `761001` | Nối chuỗi băm `transaction_hash_chain` | Có từ task T2.3, mức giao dịch (`pg_advisory_xact_lock`, cả trong trigger) |
| `761002` | Gom lô Merkle | Có từ task T2.3, mức giao dịch (`pg_try_advisory_xact_lock`) |
| `761003` | Vòng gửi lô lên Besu | Task T5.5, mức phiên |
| `761004` | Vòng gửi lô lên NDAChain (khi lớp này có đầu nối) | Task T5.5, mức phiên |
| `761005` | Theo dõi sự kiện quản trị hợp đồng và đối chiếu ngược (mục 2, mục "Cấu hình") | Task T5.5, mức phiên |

**Lưu ý vận hành.** Khoá mức phiên gắn với một kết nối PostgreSQL và giữ tới khi kết nối đóng. `blockchain-service` phải nối **thẳng** tới PostgreSQL hoặc qua bộ gộp kết nối ở chế độ `session`; **không** qua PgBouncer chế độ `transaction` (hay `statement`): ở chế độ đó kết nối máy chủ đổi giữa hai giao dịch, khoá có thể nằm trên kết nối của tiến trình khác hoặc bị nhả bất ngờ, và hai bản sao cùng gửi với một khoá ký. Kiểm khoá đang giữ:

```sql
-- Bản sao nào đang giữ khoá vòng gửi Besu (761003) và theo dõi hợp đồng (761005). Kỳ vọng: mỗi khoá tối đa một dòng.
SELECT l.objid AS khoa, a.pid, a.client_addr, a.application_name, a.backend_start
  FROM pg_locks l JOIN pg_stat_activity a ON a.pid = l.pid
 WHERE l.locktype = 'advisory' AND l.granted AND l.classid = 0 AND l.objsubid = 1
   AND l.objid IN (761003, 761004, 761005);
```

Nhiều bản sao vẫn dùng chung **một** khoá ký là cấu hình bình thường. Khi phát hành kiểu rolling update, bản cũ giữ khoá tới khi dừng rồi bản mới mới lấy được, nên không có hai tiến trình gửi chồng nhau; lô không mất vì lô nằm chờ trong `blockchain_anchor`.

## 2. Thay khoá ký ghi mốc

Thứ tự **thêm mới, đổi cấu hình, rồi thu cũ**. Hợp đồng không cho thu người ghi cuối cùng (`LastWriterCannotBeRemoved`), nên không thể có lúc không ai ghi được; đảo thứ tự thì giao dịch bị từ chối với `NotWriter`.

| Bước | Việc | Kiểm |
|---|---|---|
| 1 | Sinh khoá ký mới trong hệ quản lý khoá, lấy địa chỉ | Khoá riêng không rời hệ quản lý khoá |
| 2 | Người giữ khoá quản trị gọi `addWriter(<địa chỉ mới>)` | `isWriter(<mới>) = true`, `writerCount` tăng 1; dòng `ledger.contract.writer_add` ([bảo mật](../09-bao-mat.md) mục 9.5) |
| 3 | Đổi tệp khoá gắn vào `blockchain-service` (`GDDD_BESU_SIGNER_KEY_FILE`), khởi động lại | Nhật ký khởi động in địa chỉ khoá mới (không in khoá) |
| 4 | Chờ khoá cũ hết giao dịch đang chờ | `eth_getTransactionCount(<cũ>, "pending") = eth_getTransactionCount(<cũ>, "latest")`, và câu SQL dưới bằng 0 |
| 5 | Người giữ khoá quản trị gọi `removeWriter(<địa chỉ cũ>)` | `isWriter(<cũ>) = false`; dòng `ledger.contract.writer_remove` |
| 6 | Thu hồi khoá cũ trong hệ quản lý khoá theo quy chế | Biên bản thay khoá |

```sql
-- Lô Besu đang ở trạng thái đã gửi, chưa xác nhận (có thể còn giao dịch của khoá cũ). Kỳ vọng: 0 trước bước 5.
SELECT count(*) AS dang_cho_bien_nhan
  FROM blockchain.blockchain_anchor
 WHERE network = 'besu' AND status = 'submitted';
```

Nếu bước 5 làm trước khi tiến trình dùng khoá cũ dừng hẳn: giao dịch của nó bị hợp đồng từ chối (`NotWriter`), đầu nối phân loại là `ErrRejected`, lô chuyển `failed` và phát `audit.anchor_failed` ([tích hợp](../05-tich-hop.md) mục 5.19 quy tắc `besu_retry`). Lô không mất: lần kiểm lại sau (đọc `getAnchor`, ước lượng gas, đều chỉ đọc) do tiến trình dùng khoá mới thực hiện sẽ gửi được và xác nhận.

**Khoá ký bị lộ.** Làm đủ sáu bước ngay. Khoá bị lộ chỉ ghi thêm được lô, không sửa hay xoá được lô đã ghi (hợp đồng không có hàm đó). Lô do kẻ khác ghi là lô có trên chuỗi mà không có dòng `blockchain_anchor` tương ứng. `blockchain-service` đối chiếu ngược định kỳ (task T5.5, mỗi `GDDD_BESU_RECONCILE_INTERVAL`): liệt kê lô bằng `anchorCount`, `anchorGroupIdAt` và tìm dòng `blockchain_anchor` cùng `anchor_group_id`; thiếu thì ghi nhật ký kỹ thuật mức lỗi mỗi lượt và (đề xuất của task T5.C1, service chưa hiện thực) phát cảnh báo `ledger_unknown_anchor` mức `critical` ([bảo mật](../09-bao-mat.md) mục 9.5). Xử lý như sự cố an toàn thông tin ([bảo mật](../09-bao-mat.md) mục 9.10); đối chiếu bằng tay theo [di trú NDAChain](di-tru-ndachain.md) mục 4 "Liệt kê lô".

## 3. Khoá quản trị hợp đồng (`CC-213`)

- Chuyển quyền quản trị hai bước: người giữ hiện tại gọi `transferAdmin(<mới>)` (dòng `ledger.contract.admin_transfer_start`), người nhận gọi `acceptAdmin()` (dòng `ledger.contract.admin_transfer_accept`). Đề cử sai địa chỉ thì gọi lại `transferAdmin` với địa chỉ đúng trước khi bên kia nhận.
- Không từ bỏ được quyền quản trị (hợp đồng không có hàm đó).
- Khoá quản trị không bao giờ là người ghi, và khoá ký ghi mốc không bao giờ là quản trị.
- Mặc định đang áp tới khi có `CC-213`: đơn vị vận hành sàn giữ một địa chỉ quản trị, ngoại tuyến, sao lưu mã hoá hai người giữ. Nếu chủ đầu tư chọn ví đa chữ ký giữa bốn cơ quan thì địa chỉ quản trị là địa chỉ của ví đó; hợp đồng không phải sửa.

## 4. Mất khoá

| Mất | Hệ quả | Xử lý |
|---|---|---|
| Khoá ký ghi mốc, còn khoá quản trị | Lô Besu nằm chờ (không gửi được), nghiệp vụ vẫn chạy | Mục 2 từ bước 1; khoá cũ thu bằng `removeWriter` |
| Khoá quản trị, còn khoá ký | Vẫn ghi mốc bình thường; không thay được khoá ký nữa | Báo cáo theo quy chế. Không deploy hợp đồng mới chỉ vì lý do này, vì đổi địa chỉ hợp đồng làm hỏng việc kiểm lại lô cũ cho tới khi có đầu nối lưu trữ ([di trú NDAChain](di-tru-ndachain.md) mục 6) |
| Cả hai | Lô Besu nằm chờ vô thời hạn | Deploy hợp đồng mới, sau khi `blockchain-service` có đầu nối lưu trữ cho hợp đồng cũ. Trong lúc chờ: nếu đang Pha 2b thì quay lui về lớp 1 primary ([cutover](cutover-besu.md) mục 6) |

## 5. Khôi phục khi mạng Besu mất đồng thuận

IBFT 2.0 với 4 validator cần ít nhất 3 node trực tuyến. Còn 2 thì mạng ngừng ghi khối; `blockchain-service` giữ lô ở hàng đợi chờ, nghiệp vụ không bị chặn, không lô nào bị đánh dấu đã ghi ([tích hợp](../05-tich-hop.md) mục 5.19 `besu_consensus_alarm`).

**Khôi phục không tức thì.** Khi chỉ còn 2/4 validator, các node đang chạy đổi vòng IBFT với thời gian chờ nhân đôi mỗi vòng (`requesttimeoutseconds` 10 giây, rồi 20, 40, 80, 160, 320 giây...). Node bật lại bắt đầu từ vòng đầu, phải tới cùng vòng với các node đang chạy mới đủ 3 phiếu. Đo trên mạng thử (task T5.2, `infra/besu/README.md`): một lần bật lại validator lúc 10:03:10, khối kế tiếp lúc 10:08:20, tức hơn 5 phút; một lần khác mất đồng thuận khoảng 20 giây thì 81 giây sau khi bật lại mạng ghi khối tiếp. Số đo trên một máy phát triển, chưa đo trên mạng bốn cơ quan.

| Bước | Việc |
|---|---|
| 1 | Cảnh báo: dưới 3 validator trực tuyến hoặc khối không tăng ([phi chức năng](../10-phi-chuc-nang.md) mục 10.6). Báo đầu mối các cơ quan theo quy chế (`CC-102`) |
| 2 | Xác định node nào ngừng, nguyên nhân (máy, mạng, đĩa, khoá). Không đổi danh sách validator (`ibft_proposeValidatorVote`) để "vượt qua" sự cố: thêm hay bớt validator cần đa số phiếu và là thay đổi của quy chế, không phải bước khôi phục |
| 3 | Bật lại node ngừng, cùng genesis, cùng khoá. Mất dữ liệu thì dựng lại bằng đồng bộ đầy đủ từ node còn lại hoặc bản sao lưu (`make besu-backup` trên mạng thử) |
| 4 | **Không khởi động lại lặp đi lặp lại** node vừa bật hay các node đang chạy để "thúc": mỗi lần khởi động lại, node đó quay về vòng đầu và phải đuổi lại. Chờ tối thiểu đủ một chu kỳ thời gian chờ của vòng hiện tại |
| 5 | Theo dõi: khối tăng lại, ít nhất 3 validator ký khối, độ lệch chiều cao trong ngưỡng (`CC-216`). Lô nằm chờ tự gửi theo thứ tự tạo, không cần thao tác tay |
| 6 | Quá thời gian khôi phục cho phép của quy chế (`[CẦN CHỐT]` [phi chức năng](../10-phi-chuc-nang.md) mục 10.3–10.5) mà đang Pha 2b: lãnh đạo quyết định quay lui về lớp 1 primary ([cutover](cutover-besu.md) mục 6) |
| 7 | Biên bản: thời điểm mất, thời điểm khôi phục, số lô nằm chờ lớn nhất, thời gian từ lúc bật lại tới khối đầu tiên |

Hai cách rút ngắn thời gian khôi phục, **chưa thử trên mạng bốn cơ quan**, chỉ được đưa vào quy chế sau khi diễn tập: giảm `requesttimeoutseconds` (đổi genesis, tăng số lần đổi vòng khi mạng chậm); khởi động lại đồng thời mọi validator để cùng về vòng đầu (cần cả bốn cơ quan cùng thao tác trong một cửa sổ).

Câu SQL theo dõi hàng đợi trong lúc mất đồng thuận:

```sql
SELECT network, status, count(*), min(created_at) AS lo_cu_nhat
  FROM blockchain.blockchain_anchor
 WHERE status <> 'confirmed'
 GROUP BY network, status
 ORDER BY network, status;
```

## Cấu hình liên quan của `blockchain-service`

Đề xuất của tài liệu (task T5.C1, ghi lại hiện thực task T5.5, `services-go/blockchain/config.example.env`). Không có biến nào bật, tắt hay bỏ qua ghi mốc.

| Biến | Việc | Lưu ý vận hành |
|---|---|---|
| `GDDD_BESU_CONTRACT_ADDRESS` | Hợp đồng đang ghi | Khi khởi động, service kiểm mẫu 5 lô Besu đã xác nhận gần nhất (cùng `GDDD_BESU_CHAIN_ID`) bằng `isAnchored`; không lô nào có trên hợp đồng thì **từ chối khởi động** (đổi nhầm địa chỉ). RPC Besu không khả dụng lúc khởi động thì chỉ cảnh báo; vòng gửi Besu kiểm lại trước khi gửi, lô nằm chờ, lớp 1 không ảnh hưởng |
| `GDDD_BESU_CONTRACT_DEPLOY_BLOCK` | Khối bắt đầu đọc sự kiện quản trị ở lần đầu | **Đặt bằng số khối của giao dịch deploy** (lệnh `besu-deploy` in ra; hoặc `blockNumber` trong biên nhận deploy). Lớn hơn khối deploy thì mất dòng `ledger.contract.deploy` và các lần cấp quyền ghi đầu; `0` thì đúng nhưng đọc lại từ đầu chuỗi. Những lần sau service đọc từ khối của dòng `ledger.contract.*` mới nhất đã ghi |
| `GDDD_BESU_MONITOR_INTERVAL` | Chu kỳ đọc sự kiện quản trị (mặc định máy phát triển `30s`) | Chỉ bản sao giữ khoá `761005` đọc. Sự kiện chỉ đọc tới khối đã đủ `GDDD_BESU_CONFIRMATIONS` |
| `GDDD_BESU_RECONCILE_INTERVAL` | Chu kỳ đối chiếu ngược (mặc định máy phát triển `10m`) | Như trên. Sau mỗi lần khởi động đối chiếu lại từ lô 0 |
| `GDDD_BESU_OPS_RPC_URL` | RPC vận hành của boot node (namespace IBFT) cho `validators_online` | Tuỳ chọn; rỗng thì `validators_online` là `null`. Chỉ trong mạng riêng ([tích hợp](../05-tich-hop.md) mục 5.19 `besu_validators_online`, `CC-216`) |
| `GDDD_BESU_BLOCK_PERIOD` | Chu kỳ khối để nhận ra mạng đứng (khối mới nhất cũ hơn 3 lần thì lớp `down`) | Bằng `blockperiodseconds` của genesis (`CC-216`) |
| `GDDD_TRANSACTION_GRPC_ADDR` | `SettingService` của `transaction-service` để so khoá chọn lớp sổ cái | Tuỳ chọn; xem [cutover](cutover-besu.md) mục 1 |

## Việc của service

Đã hiện thực ở task T5.5 (đề xuất của tài liệu): chọn một bản sao chạy vòng gửi bằng khoá tư vấn (mục 1); theo dõi sự kiện quản trị của hợp đồng đang cấu hình (`AdminTransferred` của hàm tạo, `WriterAdded`, `WriterRemoved`, `AdminTransferStarted`, `AdminTransferred`) và ghi mỗi sự kiện một dòng `audit_log` `ledger.contract.*` theo [bảo mật](../09-bao-mat.md) mục 9.5; đối chiếu ngược định kỳ (mục 2).

Còn lại (đề xuất, chưa hiện thực):

| Service | Việc |
|---|---|
| `blockchain-service` | Đối chiếu ngược thấy lô lạ thì phát `security.alert_raised` v2 với `alert_code = ledger_unknown_anchor` theo [bảo mật](../09-bao-mat.md) mục 9.5 (mỗi lô lạ một `event_id` cố định), và thêm mã này vào danh mục cảnh báo của bên tiêu thụ (mức `critical`, `category = integration`) |
