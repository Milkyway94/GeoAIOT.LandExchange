# Quy trình di trú sổ cái sang NDAChain (Pha 3 trở đi)

Task T5.4 ([kế hoạch thực thi](../13-ke-hoach-thuc-thi.md) mục 13.11). Người đọc: đơn vị vận hành sàn, quản trị hệ thống, người giữ khoá quản trị hợp đồng ghi mốc.

**Quy trình này chưa chạy được.** Nó phụ thuộc `CC-10` (thủ tục, giao diện kỹ thuật, chain ID của NDAChain) và `CC-217` (phạm vi lịch sử ghi lại). Viết trước để lộ trình hội tụ "không chặn" như [kế hoạch](../11-ke-hoach.md) M-23 yêu cầu, và để phát hiện sớm chỗ mã nguồn chưa đáp ứng (mục "Việc của service").

## Phần nào là bản chốt, phần nào là đề xuất

| Nội dung | Nguồn |
|---|---|
| Pha 3 di trú sang NDAChain: deploy lại smart contract, đối chiếu và ghi lại lịch sử, tầng ứng dụng chỉ đổi RPC endpoint và chain ID; Besu giữ làm node lưu trữ lịch sử | **Theo bản chốt** ([kế hoạch](../11-ke-hoach.md) mục 11.4a, [kiến trúc](../02-kien-truc.md) `ADR-005`, [bảo mật](../09-bao-mat.md) mục 9.6 "Lớp 3") |
| Không đổi nghiệp vụ, không đổi lược đồ cơ sở dữ liệu | **Theo bản chốt** (mục 9.6 "Lớp 3" ý 3) |
| Cách liệt kê lô, cách giữ thời điểm gốc, vai của dòng ghi lại, đầu nối lưu trữ cho mạng cũ, dùng lại mã đầu nối Besu cho NDAChain | **Đề xuất của tài liệu** (task T5.4) |

## 1. Hình dạng dữ liệu sau di trú

Không thêm bảng, không thêm cột, không thêm giá trị enum. Mọi thứ biểu diễn bằng `blockchain_anchor` đã có:

| Lô | Dòng `blockchain_anchor` sau di trú |
|---|---|
| Lô tạo ở Pha 2a (lớp 1 primary, Besu secondary) | Giữ nguyên hai dòng cũ. Thêm một dòng `network = 'ndachain'`, `anchor_role = 'secondary'`, cùng `anchor_group_id`, `merkle_root`, `event_count` |
| Lô tạo ở Pha 2b (Besu primary, lớp 1 archive) | Giữ nguyên hai dòng cũ. Thêm một dòng `ndachain` `secondary` như trên |
| Lô tạo ở Pha 1 (chỉ lớp 1) | Theo `CC-217`. Mặc định đang áp: không ghi lại; thời điểm và toàn vẹn chứng minh bằng chuỗi băm và dấu thời gian TSA mức lô |
| Lô tạo sau cutover sang NDAChain | `ndachain` `primary`, `besu` `archive` (hoặc `secondary` trong thời gian ghi kép), lớp 1 `archive` |

Vì sao dòng ghi lại là `secondary`: lô đã có đúng một primary (`uq_anchor_group_primary`) và vai của lô cũ không đổi ([tích hợp](../05-tich-hop.md) mục 5.19 "Cutover không sửa lược đồ"). `secondary` là vai duy nhất có `cross_check_status`, nên dòng ghi lại được đối chiếu với primary của chính lô đó bằng đúng vòng đối chiếu của Pha 2a. `uq_anchor_group_network` bảo đảm mỗi lô ghi lại tối đa một lần trên NDAChain.

## 2. Thứ tự

| Bước | Việc | Điều kiện |
|---|---|---|
| 1 | Có câu trả lời `CC-10`: RPC, cách xác thực, chain ID được cấp, hạn mức giao dịch mỗi ngày, mốc EVM mà NDAChain hỗ trợ | Không có thì dừng |
| 2 | Kiểm `evmVersion`: hợp đồng biên dịch London (không `PUSH0`, không mã lệnh Cancun, [bảo mật](../09-bao-mat.md) mục 9.6). NDAChain hỗ trợ ít nhất London thì deploy nguyên bytecode; thấp hơn thì phải biên dịch lại và chạy lại toàn bộ kiểm thử `contracts/solidity/` | Bytecode deploy khớp `contracts/solidity/abi/AnchorRegistry.bin-runtime` (so `eth_getCode`) |
| 3 | Deploy `AnchorRegistry` lên NDAChain bằng khoá quản trị (`CC-213`), người ghi là khoá ký mới riêng cho NDAChain (không dùng lại khoá Besu, [bảo mật](../09-bao-mat.md) mục 9.12) | Biên bản deploy, dòng nhật ký `ledger.contract.deploy` ([bảo mật](../09-bao-mat.md) mục 9.5) |
| 4 | Cấu hình đầu nối NDAChain của `blockchain-service` (mục 3), chưa đổi lớp primary | `GET /api/v1/admin/ledger/status`: `ndachain` hết `not_connected` |
| 5 | Ghi kép: `ledger_secondary_network = ndachain` (primary vẫn `besu`) theo [cutover](cutover-besu.md) mục 4 bước 2–5 | Lô mới có dòng `ndachain` `secondary` |
| 6 | Ghi lại lịch sử (mục 4) | Hạn mức `CC-10` |
| 7 | Đối chiếu đủ (mục 5) | Không còn lô thiếu, không có `mismatched` |
| 8 | Cutover: `ledger_primary_network = ndachain`, `ledger_secondary_network = besu` (hoặc `none`; Besu khi đó vẫn ghi ở vai `archive`) theo [cutover](cutover-besu.md), thay `besu` bằng `ndachain` trong câu (a), (c), (f), (h) | `QT-S2a`, `QT-S2c` |
| 9 | Giữ mạng Besu làm node lưu trữ lịch sử, giữ đầu nối lưu trữ (mục 6) | Không tắt mạng Besu khi còn lô cần kiểm lại trên đó |

## 3. NDAChain dùng lại đầu nối Besu

NDAChain tương thích EVM, JSON-RPC chuẩn Ethereum, cùng hợp đồng Solidity ([bảo mật](../09-bao-mat.md) mục 9.6 "Lớp 3"). Đề xuất: `NDAChainAdapter` dùng lại phần hiện thực của `BesuAdapter` (gọi `anchor`, đọc `getAnchor`, xử lý revert, độ sâu khối) với bộ cấu hình riêng: RPC, chain ID, địa chỉ hợp đồng, tệp khoá ký, độ sâu khối, thời gian chờ. Hai lớp vẫn là hai hiện thực của cùng interface `ledger.Adapter`, khác `Network()`, nên dòng ghi ra mang `network = 'ndachain'`. Khác biệt riêng của NDAChain (xác thực tới node, cách lấy `tx_hash`, có node riêng hay không) chưa biết, chờ `CC-10`; nếu NDAChain đòi một bước xác thực riêng thì thêm vào lớp vận chuyển của đầu nối, không đổi interface.

Hiện `NDAChainAdapter` trả `ErrNotImplemented`, lô `ndachain` (nếu có) nằm chờ `pending` (`services-go/blockchain/README.md`).

## 4. Ghi lại lịch sử

### Liệt kê lô trên mạng Besu

Hợp đồng `AnchorRegistry` cho liệt kê đủ mọi lô đã ghi, không cần đọc lại toàn bộ khối:

1. Đọc `anchorCount()` trên hợp đồng Besu (lô thứ `i` có `seq = i`, đếm từ 0).
2. Với `i` từ 0 tới `anchorCount - 1`: `anchorGroupIdAt(i)` ra `anchorGroupId`, `getAnchor(anchorGroupId)` ra `merkleRoot`, `eventCount`, `anchoredAt`, `blockNumber`, `submitter`.
3. Tìm dòng `blockchain_anchor` `network = 'besu'` có `anchor_group_id` bằng `anchorGroupId` (16 byte theo thứ tự RFC 4122). So `merkle_root`, `event_count`.

| Kết quả so | Xử lý |
|---|---|
| Có dòng, khớp | Đưa vào danh sách ghi lại |
| Có dòng, lệch | Sự cố toàn vẹn ([bảo mật](../09-bao-mat.md) mục 9.10). Không ghi lại lô này, không tự hoà giải |
| Không có dòng | Lô trên chuỗi mà sàn không tạo: dấu hiệu khoá ký bị lộ hoặc ghi nhầm mạng. Sự cố an toàn thông tin, không ghi lại ([khoá ghi mốc](khoa-ghi-moc.md) mục 5) |

Đối chiếu ngược: mọi dòng `besu` `confirmed` phải xuất hiện trong danh sách liệt kê từ hợp đồng; dòng nào không có là sự cố toàn vẹn.

```sql
-- Danh sách lô Besu đã xác nhận, để đối chiếu với danh sách liệt kê từ hợp đồng.
SELECT anchor_group_id, encode(merkle_root, 'hex') AS merkle_root, event_count,
       chain_id, block_number, confirmed_at
  FROM blockchain.blockchain_anchor
 WHERE network = 'besu' AND status = 'confirmed'
 ORDER BY block_number, anchor_group_id;
```

### Gửi lên NDAChain

Ghi lại theo thứ tự `seq` trên Besu, bằng chính vòng gửi của `blockchain-service`: tạo dòng `ndachain` `secondary` `pending` cho mỗi lô trong danh sách, để vòng gửi đưa lên và vòng đối chiếu điền `cross_check_status`. Không gửi bằng công cụ ngoài service, để mọi lần gửi đi qua cùng các bước chống ghi trùng (đọc `getAnchor` trước, `AnchorAlreadyRecorded` là đã ghi). Nhịp gửi giới hạn theo hạn mức mỗi ngày của `CC-10`.

### Giữ thời điểm gốc

Hợp đồng trên NDAChain ghi `anchoredAt` là thời điểm khối của NDAChain lúc ghi lại, **không phải** thời điểm gốc ([bảo mật](../09-bao-mat.md) mục 9.6, đoạn cuối "Hợp đồng ghi mốc trên lớp chuỗi khối"). Không đổi hợp đồng để nhận thời điểm do bên gửi khai, vì giá trị khai không được ai xác nhận. Thời điểm gốc của một lô chứng minh bằng ba nguồn đã có:

| Nguồn | Giữ ở đâu |
|---|---|
| Dấu thời gian RFC 3161 mức lô trên `merkle_root` | `blockchain_anchor.tsa_token`, `tsa_authority`, `tsa_timestamp` |
| Thời điểm khối và số khối trên Besu | `getAnchor(...).anchoredAt`, `blockNumber` trên mạng Besu lưu trữ; `blockchain_anchor.block_number`, `confirmed_at` của dòng `besu` |
| Chuỗi băm và dấu thời gian từng mắt | `transaction_hash_chain` ([bảo mật](../09-bao-mat.md) mục 9.6 "Lớp 1") |

Giao diện cán bộ khi xem một lô ghi lại hiển thị thời điểm gốc theo dòng primary của lô (thời điểm Besu hoặc lớp 1), và ghi rõ dòng `ndachain` là "ghi lại khi di trú" kèm thời điểm ghi lại. Không hiển thị thời điểm NDAChain như thời điểm quyết định.

## 5. Đối chiếu sau ghi lại

```sql
-- Lô thuộc phạm vi ghi lại mà chưa có trên NDAChain. Kỳ vọng: 0.
SELECT count(*) AS lo_chua_ghi_lai
  FROM blockchain.blockchain_anchor b
 WHERE b.network = 'besu' AND b.status = 'confirmed'
   AND NOT EXISTS (SELECT 1 FROM blockchain.blockchain_anchor n
                    WHERE n.anchor_group_id = b.anchor_group_id AND n.network = 'ndachain'
                      AND n.status = 'confirmed');

-- Dòng ghi lại đã đối chiếu. Kỳ vọng: chỉ 'matched'.
SELECT cross_check_status, count(*)
  FROM blockchain.blockchain_anchor
 WHERE network = 'ndachain' AND anchor_role = 'secondary'
 GROUP BY cross_check_status;
```

## 6. Lô cũ khi chain ID hoặc địa chỉ hợp đồng đổi

`BesuAdapter.Verify` từ chối kết luận về một lô có `chain_id` khác chain ID đang cấu hình (trả lỗi tạm thời, không phải sai lệch toàn vẹn): lô đó nằm chờ đối chiếu, không bị đánh `mismatched`. Lô `ndachain` có `network` riêng nên đầu nối Besu vẫn kiểm được lô `besu` sau di trú, **với điều kiện** đầu nối Besu vẫn được cấu hình tới mạng Besu lưu trữ.

Hai trường hợp phải xử lý:

| Trường hợp | Hiện trạng mã | Đề xuất |
|---|---|---|
| Mạng Besu dựng lại với chain ID khác (ví dụ mạng thử 92612 sang mạng thành phố, `CC-215`) | Lô của chain cũ không kiểm lại được, nằm chờ đối chiếu | Không đưa lô của mạng thử vào môi trường thật (mỗi môi trường một cơ sở dữ liệu, [tích hợp](../05-tich-hop.md) mục 5.19 "Nguyên tắc chuyển môi trường"). Trên một môi trường, chain ID không đổi trong suốt đời mạng |
| Đổi địa chỉ hợp đồng trên cùng chain (deploy hợp đồng mới khi mất khoá quản trị, [khoá ghi mốc](khoa-ghi-moc.md) mục 4) | `blockchain_anchor` không có cột địa chỉ hợp đồng; `Verify` đọc hợp đồng đang cấu hình, không thấy lô cũ và **báo sai lệch toàn vẹn nhầm** | Giữ **đầu nối lưu trữ chỉ đọc** cho từng hợp đồng cũ: mỗi mục gồm chain ID, địa chỉ hợp đồng, khoảng số khối `[từ, tới]` mà hợp đồng đó nhận lô. `Verify` chọn hợp đồng theo `chain_id` và `block_number` của lô; không khớp mục nào thì trả lỗi tạm thời, không trả sai lệch toàn vẹn. Không cần cột mới. Tới khi service có việc này, **không được đổi `GDDD_BESU_CONTRACT_ADDRESS`** trên môi trường có lô đã ghi |

Mạng Besu giữ làm node lưu trữ lịch sử (theo bản chốt): ít nhất một node đầy đủ dữ liệu, RPC chỉ đọc, đủ để đầu nối lưu trữ gọi `getAnchor`. Giữ bao lâu: `CC-217`.

## 7. Nhật ký kiểm toán

| Thao tác | Dấu vết |
|---|---|
| Deploy hợp đồng trên NDAChain | `ledger.contract.deploy` và `ledger.contract.writer_add` (người ghi ban đầu), [bảo mật](../09-bao-mat.md) mục 9.5; biên bản deploy |
| Bật ghi kép, cutover | Như [cutover](cutover-besu.md) mục 7 |
| Bắt đầu, kết thúc ghi lại lịch sử | Biên bản: số lô liệt kê, số lô ghi lại, số lô lệch, kết quả nguyên văn câu SQL mục 5 |
| Lô lệch, lô trên chuỗi không có trong cơ sở dữ liệu | Sự cố theo [bảo mật](../09-bao-mat.md) mục 9.10 |

## Việc của service (đề xuất, chưa hiện thực)

| Service | Việc |
|---|---|
| `blockchain-service` | `NDAChainAdapter` dùng lại hiện thực `BesuAdapter` với bộ cấu hình riêng (mục 3) |
| `blockchain-service` | Đầu nối lưu trữ chỉ đọc theo chain ID và khoảng số khối (mục 6) |
| `blockchain-service` | Tác vụ ghi lại lịch sử: liệt kê bằng `anchorCount`/`anchorGroupIdAt`, đối chiếu hai chiều, tạo dòng `ndachain` `secondary` `pending` (mục 4) |
| `blockchain-service` | Giao diện quản trị phân biệt dòng ghi lại với dòng ghi lúc quyết định (mục 4 "Giữ thời điểm gốc"); cần thêm trường ở `AnchorRef` thì đưa vào task hợp đồng |
