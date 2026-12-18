# Quy trình cutover sổ cái sang Besu (Pha 2b)

Task T5.4 ([kế hoạch thực thi](../13-ke-hoach-thuc-thi.md) mục 13.11). Người đọc: đơn vị vận hành sàn, quản trị hệ thống, lãnh đạo đơn vị phê duyệt cấu hình.

## Phần nào là bản chốt, phần nào là đề xuất

| Nội dung | Nguồn |
|---|---|
| Có cutover ở Pha 2b: Besu thành primary, chuỗi băm nội bộ thành dự phòng | **Theo bản chốt** ([kế hoạch](../11-ke-hoach.md) mục 11.4a, [kiến trúc](../02-kien-truc.md) `ADR-005`) |
| Cutover là đổi cấu hình, không sửa lược đồ, không sửa service khác; lớp cũ thành `archive` và vẫn ghi | **Theo bản chốt** (Adapter/Strategy, CLAUDE.md ràng buộc 6) cùng [tích hợp](../05-tich-hop.md) mục 5.19 "Cutover giữa các lớp" |
| Ba điều kiện trước: lớp đích `healthy`, `pending_count = 0`, `cross_check_status` `matched` liên tục qua Pha 2a | Hợp đồng API [API](../04-api.md) `QT-S2a`–`QT-S2d` và [bảo mật](../09-bao-mat.md) mục 9.6 (đề xuất của tài liệu đã ghi trong hợp đồng) |
| Câu SQL kiểm, thứ tự bước, cách khởi động lại, cách quay lui, biên bản | **Đề xuất của tài liệu** (task T5.4), chưa phải bản chốt |

Không có bước nào trong quy trình này tắt, tạm dừng hay bỏ qua việc ghi mốc. Không có khoá cấu hình nào làm được việc đó ([API](../04-api.md) `QT-S2`, `QT-AL6`). Lớp 1 luôn ghi, ở vai `primary` hoặc `archive`.

## 1. Hai mặt của một lần cutover

Một lần cutover có hai mặt, phải khớp nhau:

1. **Quyết định hành chính**: đổi khoá `system_setting` `ledger_primary_network` thành `besu` và `ledger_secondary_network` thành `none`. Hai khoá có `requires_leader_approval = true` ([API](../04-api.md) `QT-S2a`, `QT-S2b`, `QT-S3`): thay đổi ghi `system_setting_history` ở trạng thái chờ, chỉ áp dụng khi lãnh đạo phê duyệt, ghi `audit_log` nhóm `config_change` (`QT-S4`) và phát `audit.ledger_primary_changed`. Mã quyền `config.automation` (`QT-S2d`).
2. **Áp dụng kỹ thuật**: đổi hai biến môi trường của `blockchain-service` (`GDDD_LEDGER_PRIMARY_NETWORK=besu`, `GDDD_LEDGER_SECONDARY_NETWORK=none`) rồi khởi động lại. `blockchain-service` đọc lớp từ hai biến này (`services-go/blockchain/config.example.env`); từ task T5.5 nó còn so hai biến với `system_setting` khi khởi động (đoạn dưới).

**Đề xuất của tài liệu (task T5.4, cập nhật theo T4.5 và T5.C1):** khoá `system_setting` là quyết định, biến môi trường là áp dụng. Thứ tự luôn là phê duyệt trước, đổi biến môi trường sau. Đường sửa cấu hình đã có ở `transaction-service` (`/api/v1/admin/settings`, [API](../04-api.md) mục 3.15): `GET`/`PUT /api/v1/admin/settings/{key}` với `If-Match`, `POST .../approve` và `.../reject`; mỗi thay đổi ghi `system_setting_history`, `audit_log` `config_change`, ghi mốc `setting_change` và phát `setting.changed`; đổi lớp primary phát thêm `audit.ledger_primary_changed`. Không còn đường cutover chỉ đổi biến môi trường: trên môi trường thật và môi trường demo đều phải đề xuất, phê duyệt qua API rồi mới đổi biến môi trường và khởi động lại. Trong `contracts/events/catalog.yaml`, hai sự kiện `setting.changed` và `audit.ledger_primary_changed` vẫn mang `producers_status: can_chot` (`EV-07`, câu hỏi gán `/admin/settings/**` cho một service duy nhất; [API](../04-api.md) mục 1.9 gán `transaction-service`, chờ kiến trúc trưởng xác nhận).

Đã hiện thực ở task T5.5 (đề xuất của tài liệu, ghi lại ở task T5.C1): khi khởi động `blockchain-service` đọc hai khoá qua `SettingService.GetSettings` của `transaction-service` (địa chỉ `GDDD_TRANSACTION_GRPC_ADDR`) và so với biến môi trường; lệch thì từ chối khởi động với lỗi cấu hình, như khi `GDDD_ANCHOR_IMMEDIATE_TYPES` thiếu loại bắt buộc. Khi phát hành kiểu rolling update, bản mới không sẵn sàng thì bản cũ chạy tiếp với cấu hình cũ, nên việc ghi mốc không dừng. Không đọc được `SettingService` thì khởi động theo biến môi trường và ghi nhật ký kỹ thuật mức cảnh báo. `GDDD_TRANSACTION_GRPC_ADDR` rỗng thì **không so**: trên môi trường thật phải đặt biến này trước khi cutover, nếu không bước phê duyệt và bước đổi biến môi trường có thể lệch mà không ai biết. Đường sửa hai khoá nằm ở `transaction-service` (`/api/v1/admin/settings/**`, [API](../04-api.md) mục 1.9 và 3.15; task T4.5); `EV-07` trong `contracts/events/catalog.yaml` vẫn để `producers_status: can_chot` cho hai sự kiện `setting.changed` và `audit.ledger_primary_changed`, chờ kiến trúc trưởng xác nhận.

## 2. Ai làm, ai duyệt

| Vai | Việc | Ghi chú |
|---|---|---|
| Quản trị hệ thống (`system_admin`, có `config.automation`) | Chạy các câu kiểm, đề xuất đổi khoá, đổi biến môi trường qua GitOps | Không xem được nội dung hồ sơ (ràng buộc 9): mọi câu kiểm dưới đây chỉ đọc siêu dữ liệu lô ghi mốc |
| Lãnh đạo đơn vị | Phê duyệt thay đổi hai khoá (`QT-S3`) | Người phê duyệt khác người đề xuất |
| Người duyệt thay đổi GitOps | Duyệt yêu cầu hợp nhất đổi giá trị Helm của `blockchain-service` (`infra/helm/`, task T4.8) | Theo [kiến trúc](../02-kien-truc.md) mục 6.3 |
| Đầu mối vận hành validator của bốn cơ quan | Xác nhận mạng ổn định trong cửa sổ cutover | Theo quy chế vận hành chung (`CC-102`); bốn cơ quan `CC-101` |

## 3. Điều kiện trước

Mọi câu SQL chạy bằng tài khoản chỉ đọc trên schema `blockchain`, qua máy chủ trung gian có ghi phiên ([bảo mật](../09-bao-mat.md) mục 9.5 "Chống sửa", lớp 4). Biến psql `pha2a` là thời điểm bắt đầu ghi kép (lần đầu đặt `ledger_secondary_network = besu`), lấy từ `system_setting_history` (dòng `approved` của lần đặt đầu tiên); bản triển khai cũ chưa có lịch sử cấu hình thì lấy từ biên bản bật ghi kép.

```sql
-- psql -v pha2a='2027-07-01 00:00:00+07'

-- (a) QT-S2a: lớp đích không còn lô chờ. Kỳ vọng: 0.
SELECT count(*) AS besu_chua_xac_nhan
  FROM blockchain.blockchain_anchor
 WHERE network = 'besu' AND status <> 'confirmed';

-- (b) Không có lô lệch nào, ở bất kỳ thời điểm nào của Pha 2a. Kỳ vọng: 0.
--     Một dòng mismatched là sự cố toàn vẹn (docs/09 mục 9.10): dừng cutover, không tự hoà giải.
SELECT count(*) AS lo_lech
  FROM blockchain.blockchain_anchor
 WHERE cross_check_status = 'mismatched';

-- (c) Mọi lô secondary trên Besu đã đối chiếu xong và khớp. Kỳ vọng: đúng một dòng 'matched'.
SELECT cross_check_status, count(*)
  FROM blockchain.blockchain_anchor
 WHERE network = 'besu' AND anchor_role = 'secondary'
 GROUP BY cross_check_status;

-- (d) 100% lô primary từ đầu Pha 2a có mặt trên Besu (docs/11 M-23). Kỳ vọng: 0.
SELECT count(*) AS lo_thieu_tren_besu
  FROM blockchain.blockchain_anchor p
 WHERE p.network = 'local_hash_chain' AND p.anchor_role = 'primary'
   AND p.created_at >= :'pha2a'
   AND NOT EXISTS (SELECT 1 FROM blockchain.blockchain_anchor s
                    WHERE s.anchor_group_id = p.anchor_group_id AND s.network = 'besu');

-- (e) Lớp 1 không còn lô chờ (sau cutover lớp 1 thành archive; quay lui cần lớp 1 sạch). Kỳ vọng: 0.
SELECT count(*) AS lop1_chua_xac_nhan
  FROM blockchain.blockchain_anchor
 WHERE network = 'local_hash_chain' AND status <> 'confirmed';

-- (f) Mọi lô Besu ghi trên cùng một chain ID, bằng GDDD_BESU_CHAIN_ID đang cấu hình. Kỳ vọng: một dòng.
SELECT chain_id, count(*)
  FROM blockchain.blockchain_anchor
 WHERE network = 'besu'
 GROUP BY chain_id;

-- (g) Mỗi lô có đúng một primary (bất biến của uq_anchor_group_primary; kiểm lại cho biên bản). Kỳ vọng: 0.
SELECT count(*) AS lo_khong_co_primary
  FROM (SELECT anchor_group_id
          FROM blockchain.blockchain_anchor
         GROUP BY anchor_group_id
        HAVING count(*) FILTER (WHERE anchor_role = 'primary') <> 1) x;
```

Ngoài SQL:

| Mã | Điều kiện | Cách kiểm |
|---|---|---|
| ĐK-1 | Lớp `besu` `status = healthy`, `pending_count = 0`, `validators_online` ít nhất 3 (`QT-S2a`, `QT-AL7`) | `GET /api/v1/admin/ledger/status`. `validators_online` đọc qua RPC vận hành của boot node (task T5.5, `GDDD_BESU_OPS_RPC_URL`); `null` nghĩa là biến rỗng, RPC lỗi hoặc mạng đứng: khi đó đọc `make besu-health` hoặc Prometheus và ghi lý do vào biên bản |
| ĐK-2 | Ít nhất 3/4 validator trực tuyến, khối tăng đều, độ lệch chiều cao trong ngưỡng (`CC-216`) | Prometheus: `ethereum_blockchain_height`, `increase(ethereum_blockchain_height[10m])`, `ethereum_peer_count` ([phi chức năng](../10-phi-chuc-nang.md) mục 10.6) |
| ĐK-3 | Câu (a)–(g) đạt, chạy lại trong vòng 30 phút trước bước 5 | Dán kết quả nguyên văn vào biên bản |
| ĐK-4 | Đã diễn tập mất một và hai validator trên mạng thật và diễn tập quay lui (mục 6) trên môi trường thử, có biên bản | [kế hoạch](../11-ke-hoach.md) M-23 |
| ĐK-5 | Quyền quản trị hợp đồng đã có người giữ theo `CC-213`; khoá ký của `blockchain-service` đang là người ghi duy nhất (`writerCount = 1`) | Đọc `writerCount`, `isWriter(<địa chỉ khoá ký>)` trên hợp đồng ([khoá ghi mốc](khoa-ghi-moc.md)) |
| ĐK-6 | Không có lô `besu` `failed` chưa được giải thích | Câu (a) đã gồm `failed`; mỗi `audit.anchor_failed` của Pha 2a có kết luận trong biên bản |

Một điều kiện không đạt thì dừng. ĐK-1 và cấu hình sai cũng bị đường sửa cấu hình chặn bằng `LEDGER_CUTOVER_NOT_READY` (`QT-S2a`–`QT-S2c`); các điều kiện còn lại chỉ kiểm bằng quy trình này.

## 4. Các bước

1. **Mở biên bản cutover** (mục 7): số hiệu, người đề xuất, người duyệt, cửa sổ thời gian, kết quả ĐK-1 đến ĐK-6.
2. **Đề xuất `ledger_secondary_network = none`** (nếu đang `besu`) qua màn hình [A-12](../07-man-hinh.md) hoặc `PUT /api/v1/admin/settings/ledger_secondary_network` có `If-Match` ([API](../04-api.md) mục 3.15, `QT-S6`). Thay đổi nằm ở trạng thái chờ phê duyệt.
3. **Lãnh đạo phê duyệt `ledger_secondary_network = none`** bằng `POST /api/v1/admin/settings/ledger_secondary_network/approve` (`QT-S8`: người duyệt khác người đề xuất). Ghi `system_setting_history`, `audit_log` `config_change`, ghi mốc `setting_change`. Chờ chu kỳ gom lô xác nhận bản ghi quyết định để `pending_count` của lớp Besu về 0 trước bước 4.
4. **Đề xuất và lãnh đạo phê duyệt `ledger_primary_network = besu`** theo cùng đường (màn hình A-12 hoặc API). Chỉ đề xuất được khi `ledger_secondary_network` đang `none` (`QT-S2b`) và lớp Besu `healthy`, `pending_count = 0` (`QT-S2a`). Phê duyệt ghi `system_setting_history`, `audit_log` `config_change`, ghi mốc `setting_change` và phát `audit.ledger_primary_changed`.
5. **Đổi biến môi trường** trong giá trị Helm của `blockchain-service` qua yêu cầu hợp nhất GitOps, được duyệt:
   ```
   GDDD_LEDGER_PRIMARY_NETWORK=besu
   GDDD_LEDGER_SECONDARY_NETWORK=none
   ```
   Không đổi `GDDD_BESU_CHAIN_ID`, `GDDD_BESU_CONTRACT_ADDRESS`, `GDDD_BESU_CONTRACT_DEPLOY_BLOCK`, `GDDD_BESU_SIGNER_KEY_FILE` trong cùng lần phát hành. `GDDD_TRANSACTION_GRPC_ADDR` phải đặt (mục 1). Nếu bản mới từ chối khởi động vì lệch `system_setting` hoặc vì hợp đồng đang cấu hình không chứa lô Besu đã xác nhận (kiểm `isAnchored` lúc khởi động, [khoá ghi mốc](khoa-ghi-moc.md) mục "Cấu hình liên quan"), dừng phát hành, bản cũ chạy tiếp; không gỡ kiểm.
6. **Khởi động lại** bằng ArgoCD đồng bộ, kiểu rolling update. Ghi lại thời điểm bản mới đầu tiên khởi động (`t_bat_dau`) và thời điểm bản cũ cuối cùng dừng (`t_cutover`). Trong lúc hai bản cùng chạy, mỗi lô do một bản tạo, có đúng một primary theo cấu hình của bản tạo ra nó; không lô nào bị bỏ.
7. **Kiểm sau** (mục 5). Đạt thì đóng biên bản; không đạt thì quay lui (mục 6).

Trình tự đổi hai khoá ở bước 2–4 phải làm nối tiếp, không gộp một lần: `ledger_secondary_network = none` trước, chờ hết bản ghi chờ, rồi mới `ledger_primary_network = besu`; API từ chối bằng `LEDGER_CUTOVER_NOT_READY` nếu vi phạm. Trình tự này đã chạy thật trên môi trường demo bằng đúng luồng API có phê duyệt.

## 5. Kiểm sau cutover

`t_bat_dau` là thời điểm bản mới đầu tiên khởi động, `t_cutover` là thời điểm bản cũ cuối cùng dừng (mục 4 bước 6). Lô tạo giữa hai mốc có thể mang cấu hình cũ hoặc mới, mỗi lô vẫn đúng một primary; hai câu dưới bỏ qua khoảng đó.

```sql
-- psql -v t_bat_dau='...' -v t_cutover='...'

-- (h) Mỗi lô tạo sau cutover có đúng hai dòng: besu primary và local_hash_chain archive. Kỳ vọng: 0.
SELECT count(*) AS lo_sai_vai
  FROM (SELECT anchor_group_id
          FROM blockchain.blockchain_anchor
         WHERE created_at >= :'t_cutover'
         GROUP BY anchor_group_id
        HAVING count(*) <> 2
            OR count(*) FILTER (WHERE network = 'besu' AND anchor_role = 'primary') <> 1
            OR count(*) FILTER (WHERE network = 'local_hash_chain' AND anchor_role = 'archive') <> 1) x;

-- (i) Lô tạo trước khi bắt đầu phát hành giữ nguyên vai của thời điểm ghi (docs/05 mục 5.19):
--     besu là secondary, local_hash_chain là primary. Kỳ vọng: 0.
SELECT count(*) AS lo_cu_bi_doi_vai
  FROM blockchain.blockchain_anchor
 WHERE created_at < :'t_bat_dau'
   AND ((network = 'besu' AND anchor_role <> 'secondary')
     OR (network = 'local_hash_chain' AND anchor_role <> 'primary'));

-- (j) Mã xác minh tiếp tục được gán cho lô primary Besu đã xác nhận. Kỳ vọng: số tăng sau mỗi chu kỳ gom lô.
SELECT count(*) AS ma_sau_cutover
  FROM blockchain.verification_code v
  JOIN blockchain.blockchain_anchor a ON a.id = v.anchor_id
 WHERE a.network = 'besu' AND a.anchor_role = 'primary' AND a.created_at >= :'t_cutover';
```

Và:

- `GET /api/v1/admin/ledger/status`: `primary_network = besu`, `secondary_network = null`, lớp `local_hash_chain` có `role = archive`, `status = healthy` (`QT-AL1`, `QT-AL4`).
- Tra một mã xác minh cấp **trước** cutover ở trang công khai: vẫn hợp lệ, vì mã giải về lô primary của chính lô đó (`anchor_role`, không qua `network`, [bảo mật](../09-bao-mat.md) mục 9.6 quy tắc 2).
- Tra một mã cấp **sau** cutover: hợp lệ, trạng thái tính trên Besu.
- Giao diện cán bộ hiển thị đúng lớp: Besu kèm IBFT 2.0 và số validator; lớp 1 không có số validator (mục 9.6).

**Hệ quả phải nói với cán bộ trước cutover:** từ đây mã xác minh chỉ có khi Besu đã xác nhận lô. Besu gián đoạn thì bản ghi mới nằm "đang chờ ghi mốc" lâu hơn, nghiệp vụ vẫn chạy (mục 9.6 bước 3a).

## 6. Quay lui

Quay lui là **một lần đổi lớp khác**, không phải tắt Besu. Cấu hình đích là cấu hình của Pha 2a:

```
GDDD_LEDGER_PRIMARY_NETWORK=local_hash_chain
GDDD_LEDGER_SECONDARY_NETWORK=besu
```

Besu vẫn ghi (secondary). Không quay về `besu`/`none` → `local_hash_chain`/`none`: bỏ Besu khỏi lô mới làm mất lớp phân tán mà không có lý do.

| Bước | Việc |
|---|---|
| 1 | Mở biên bản quay lui, nêu lý do (ví dụ mất đồng thuận quá ngưỡng của quy chế vận hành, `[CẦN CHỐT]` [phi chức năng](../10-phi-chuc-nang.md) mục 10.4–10.5) |
| 2 | Kiểm lớp đích: câu (e) bằng 0 và lớp 1 `healthy`. TSA ngừng làm lô lớp 1 nằm `pending` (chờ dấu mức lô, [tích hợp](../05-tich-hop.md) mục 5.17): chờ TSA, không bỏ qua điều kiện |
| 3 | Đề xuất, phê duyệt hai khoá như mục 4 bước 2–4 nhưng theo thứ tự ngược: `ledger_primary_network = local_hash_chain` trước (khi `ledger_secondary_network` đang `none`), chờ `pending_count = 0`, rồi mới `ledger_secondary_network = besu`; mỗi bước đề xuất và phê duyệt riêng |
| 4 | Đổi biến môi trường, khởi động lại như mục 4 bước 5–6 |
| 5 | Kiểm: lô tạo sau quay lui có `local_hash_chain` `primary` và `besu` `secondary` |

**Giới hạn phải biết:** lô đã tạo trong lúc Besu là primary **giữ nguyên** vai primary trên Besu sau khi quay lui (lô cũ không đổi `anchor_role`). Nếu Besu đang mất đồng thuận, các bản ghi của những lô đó chỉ có mã xác minh khi Besu ghi được trở lại. Không sửa `anchor_role`, `status` hay xoá lô bằng SQL để "giải phóng" chúng; việc đó vừa phá dữ liệu lịch sử vừa là đường tắt ghi mốc trá hình.

## 7. Biên bản và nhật ký kiểm toán

| Dấu vết | Do ai ghi |
|---|---|
| `system_setting_history` hai khoá, người đề xuất, người duyệt | `transaction-service` giữ `/api/v1/admin/settings/**` ([API](../04-api.md) mục 3.15; `EV-07` còn ghi trong catalog sự kiện) |
| `audit_log` nhóm `config_change` của thay đổi cấu hình (`QT-S4`) | Cùng service, qua `audit.entry_recorded` |
| Sự kiện `audit.ledger_primary_changed` (`from_network`, `to_network`, `changed_by`, `effective_at`) | Cùng service |
| Yêu cầu hợp nhất GitOps và lần đồng bộ ArgoCD | Hệ thống quản lý mã, ArgoCD |
| Biên bản cutover: kết quả nguyên văn câu (a)–(j), ĐK-1 đến ĐK-6, `t_cutover`, chữ ký người đề xuất và người duyệt | Quản trị hệ thống lập, lưu theo thời hạn của nhật ký quyết định hành chính |

## 8. Việc không được làm

- Đặt `GDDD_LEDGER_PRIMARY_NETWORK` thành giá trị ngoài `local_hash_chain`, `besu`, `ndachain` (service từ chối khởi động); đặt `ndachain` khi lớp đó `not_connected` (`QT-S2c`).
- Đặt primary và secondary cùng một lớp (`QT-S2b`).
- Hạ số bản sao `blockchain-service` về 0 để "chờ cho xong": sự kiện kiểm toán vẫn nằm chờ trong outbox và Kafka, nhưng mã xác minh và kiểm toàn chuỗi ngừng theo.
- Sửa, xoá dòng `blockchain_anchor`, `anchor_record_link`, `transaction_hash_chain`, `audit_log`.
- Đổi địa chỉ hợp đồng hoặc chain ID cùng lúc với cutover ([khoá ghi mốc](khoa-ghi-moc.md) mục 4, [di trú NDAChain](di-tru-ndachain.md)).

## Việc của service

Đã hiện thực ở task T5.5 (đề xuất của tài liệu): `blockchain-service` so `ledger_primary_network`, `ledger_secondary_network` với biến môi trường khi khởi động (mục 1); `validators_online` của Besu theo [tích hợp](../05-tich-hop.md) mục 5.19 `besu_validators_online` (`CC-216`, [API](../04-api.md) `QT-AL7`); kiểm hợp đồng đang cấu hình chứa lô Besu đã xác nhận; một bản sao gửi Besu bằng khoá tư vấn `761003` ([khoá ghi mốc](khoa-ghi-moc.md) mục 1, cần kết nối PostgreSQL cố định, không qua PgBouncer chế độ `transaction`).

Đã hiện thực ở task T4.5 (`transaction-service`, đề xuất của tài liệu, [API](../04-api.md) mục 3.15): `/api/v1/admin/settings` kiểm `QT-S1`, `QT-S2a`–`QT-S2d` trước khi nhận đề xuất đổi khoá; ghi `system_setting_history`, `audit_log` `config_change`, ghi mốc `setting_change`; phát `setting.changed` và `audit.ledger_primary_changed` khi lãnh đạo phê duyệt (`SettingService.GetSettings` của `transaction-service` đã có, `blockchain-service` đọc qua đó). `EV-07` trong `contracts/events/catalog.yaml` vẫn để `producers_status: can_chot` cho hai sự kiện này, chờ kiến trúc trưởng xác nhận. Không còn hạng mục nào khác của quy trình này chờ hiện thực ở service.
