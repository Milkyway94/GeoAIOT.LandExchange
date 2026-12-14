# Hợp đồng ghi mốc `AnchorRegistry` (task T5.1)

Smart contract của lớp 2 (mạng Hyperledger Besu cấp thành phố) và lớp 3 (NDAChain, Pha 3) trong
sổ cái ba lớp (CLAUDE.md ràng buộc 6, docs/09 mục 9.6, docs/11 mục 11.4a). Dùng Solidity là theo
bản chốt; thiết kế hợp đồng là **đề xuất của tài liệu**, mô tả ở docs/09 mục 9.6 "Hợp đồng ghi mốc
trên lớp chuỗi khối".

Hợp đồng chỉ ghi `anchor_group_id` (16 byte), `merkle_root` (32 byte) và `event_count` của một lô.
Không sửa, không xoá mốc, không có cờ tạm dừng, không thu được người ghi cuối cùng. Ai giữ quyền
quản trị: `CẦN CHỐT: CC-213`.

| Thành phần | Giá trị |
|---|---|
| Trình biên dịch | Solidity 0.8.28 (ghim trong `foundry.toml` và `pragma`) |
| `evmVersion` | `london` (không `PUSH0`, không mã lệnh Cancun); genesis Besu phải bật ít nhất London |
| Tối ưu | bật, 200 lượt; bytecode không kèm băm metadata để tái lập từng byte |
| Công cụ | Foundry `forge` 1.5.1 trong Docker, ảnh ghim theo digest trong `forge.sh`; không cài toàn cục, không dùng forge-std |

## Tệp

| Tệp | Nội dung |
|---|---|
| `src/AnchorRegistry.sol` | Hợp đồng |
| `test/AnchorRegistry.t.sol` | Kiểm thử: ghi đúng, ghi trùng và ghi đè bị chặn, người không có quyền bị chặn, sự kiện, tra cứu, quản trị người ghi, chuyển quyền quản trị, kiểm đường dẫn Merkle |
| `test/MerkleVectors.sol` | **Sinh tự động** từ `services-go/blockchain/internal/merkle` (mã cây Merkle của lớp 1) bằng `sinh-vector-merkle.sh`; không sửa tay |
| `test/Vm.sol` | Giao diện tối thiểu tới cheatcode của Foundry |
| `abi/AnchorRegistry.abi.json`, `.bin`, `.bin-runtime` | **Sinh tự động** bằng `sinh-abi.sh`; đầu vào của `abigen` (T5.3). `.bin` là bytecode deploy, `.bin-runtime` để so với `eth_getCode` sau khi deploy |
| `tools/merkle-vectors/main.go` | Bộ sinh véc-tơ Merkle |

## Lệnh

```bash
cd contracts/solidity
./forge.sh build                    # biên dịch
./forge.sh test                     # chạy kiểm thử (có kiểm thử ngẫu nhiên 256 lượt)
./forge.sh fmt --check              # định dạng
./sinh-abi.sh                       # sinh lại abi/
./sinh-abi.sh --check               # abi/ khớp src/, danh sách hàm đúng, bytecode không có PUSH0
./sinh-vector-merkle.sh --check     # test/MerkleVectors.sol khớp mã Merkle lớp 1
```

Sinh mã Go cho `blockchain-service` (T5.3, go-ethereum theo đề xuất D-04):

```bash
abigen --abi contracts/solidity/abi/AnchorRegistry.abi.json \
       --bin contracts/solidity/abi/AnchorRegistry.bin \
       --pkg anchorregistry --type AnchorRegistry --out <đích>.go
```

## Ghi chú cho đầu nối (T5.3)

- `anchorGroupId` là 16 byte của uuid `anchor_group_id` theo thứ tự RFC 4122 (đúng thứ tự byte
  PostgreSQL trả về).
- Lỗi `AnchorAlreadyRecorded` là lần gửi lại một lô đã ghi với đúng gốc: đọc `getAnchor` và coi là
  đã ghi. `AnchorConflict`, `MerkleRootAlreadyAnchored` là sự cố toàn vẹn (docs/09 mục 9.10), không
  thử lại. Lỗi khác do hợp đồng từ chối cũng không thử lại (docs/05 quy tắc `besu_retry`).
- `Verify` của Adapter đọc `getAnchor(anchorGroupId).merkleRoot` và so với `merkle_root` tại chỗ.
- Địa chỉ hợp đồng, chain ID, RPC endpoint là cấu hình của `blockchain-service`, không viết cứng.
  Deploy hợp đồng là thao tác có ghi nhật ký kiểm toán (docs/02 mục 6.3).
