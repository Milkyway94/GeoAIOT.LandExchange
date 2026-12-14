# blockchain-service (task T2.3, T2.3b, T2.3c, T5.3)

Service hạ tầng Go giữ sổ cái ba lớp sau một interface Adapter/Strategy (CLAUDE.md ràng buộc 6,
docs/02 ADR-005, docs/09 mục 9.6, docs/11 mục 11.4a).

| Thành phần | Gói | Ghi chú |
|---|---|---|
| Interface `ledger.Adapter` và ba hiện thực | `internal/ledger` | `LocalHashStore` (lớp 1), `BesuAdapter` (lớp 2, go-ethereum theo đề xuất D-04, task T5.3), `NDAChainAdapter` (CC-10, trả `ErrNotImplemented`, lô nằm chờ `pending`) |
| Đầu nối Besu | `internal/ledger` (`besu.go`, `besu_errors.go`, `besu_setup.go`), `internal/ledger/anchorregistry` (binding sinh bằng `abigen`) | Gọi `anchor(anchorGroupId bytes16 RFC 4122, merkleRoot, eventCount)` của AnchorRegistry (T5.1), chỉ mã băm. Trước khi gửi đọc `getAnchor`: lô đã có cùng gốc thì coi là đã ghi (không gửi lần hai), khác gốc thì `ErrIntegrity`; giao dịch lần trước còn trong pool thì chờ tiếp. Revert `AnchorAlreadyRecorded` → đọc lại, coi là đã ghi; `AnchorConflict`, `MerkleRootAlreadyAnchored` → `ErrIntegrity`; revert khác → `ErrRejected`; cả hai chuyển `failed`, phát `audit.anchor_failed`, không gửi lại ngay. Lỗi mạng/node thử lại theo `GDDD_BESU_RPC_RETRY_BACKOFF` rồi lô vào hàng đợi chờ (không giới hạn). `confirmed` khi đủ `GDDD_BESU_CONFIRMATIONS` khối và đọc lại `getAnchor` khớp. Nonce đọc từ node dưới khoá tuần tự. `Verify` so `getAnchor` với lô tại chỗ. Chưa cấu hình: `ErrNotConfigured`, lô nằm chờ, trạng thái `not_connected` |
| Ghi kép, cutover | `internal/ledger` (`Layers`), `internal/anchoring` | Mỗi lô logic đúng một dòng primary; lớp 1 luôn ghi (primary hoặc archive). Pha 2a `local_hash_chain`/`besu`: lớp 1 quyết định trạng thái và mã xác minh, Besu chạy vòng gửi riêng (chậm hay ngừng không làm chậm lớp 1), đối chiếu `cross_check_status` (`matched`/`mismatched`). Cutover Pha 2b chỉ đổi `GDDD_LEDGER_PRIMARY_NETWORK=besu`, `GDDD_LEDGER_SECONDARY_NETWORK=none`, không sửa lược đồ |
| Chuỗi băm `transaction_hash_chain` | `internal/chain`, `internal/store` | Trigger CSDL (V003) lấy khoá 761001 rồi cấp lại `seq`, tính `chain_hash`; service vẫn lấy khoá 761001 đầu giao dịch để tuần tự hoá bước "đọc mắt đã có rồi mới nối" |
| Ghi `audit_log` từ `audit.entry_recorded` | `internal/ingest` | Khử trùng theo `source_event_id`; `ledger_record` vào cột `ledger_record_type`, `ledger_record_id` (đọc tương thích `details.ledger_record` của dòng cũ); `source_service` lấy từ sự kiện, vắng thì `unknown`; tuần tự hoá chuẩn phiên bản 2 cho dòng có hai cột này (`internal/canon`); lỗi hạ tầng thử lại mãi, lỗi hợp đồng vào DLT |
| Gom Merkle theo chu kỳ | `internal/merkle`, `internal/anchoring` | Cây kiểu RFC 9162 (đề xuất, xem đầu `merkle.go`); mỗi nhóm lô đúng một dòng primary |
| Dấu thời gian RFC 3161 | `internal/tsa`, `internal/anchoring` | Từng mắt chuỗi (`transaction_hash_chain.tsa_*`) và gốc Merkle mức lô (`blockchain_anchor.tsa_*`, lô tức thời đóng dấu lúc tạo, lô gom đóng dấu sau khi tạo). TSA ngừng thì `audit_log` và mắt chuỗi ghi ngay không kèm dấu riêng (`GDDD_TSA_LINK_COOLDOWN`), lô `local_hash_chain` nằm `pending` đến khi có dấu mức lô rồi mới `confirmed` và có mã xác minh (task T2.3f, docs/05 mục 5.17, `CC-193`); kiểm nonce, mã băm, chữ ký, chuỗi chứng thư; giả lập ở `infra/mocks/tsa` |
| gRPC `AnchorService` | `internal/grpcapi` | `verification_code` là mã thật trong `blockchain.verification_code`, chỉ có khi lô primary đã `confirmed` và mã đã gán; chưa có thì vắng mặt, không mã giả |
| Mã xác minh | `internal/store/vcode.go`, `internal/anchoring` | 16 byte `crypto/rand`, base64url không đệm (22 ký tự); gán trong cùng giao dịch xác nhận lô primary, tác vụ bù mỗi chu kỳ gom lô; mỗi bản ghi tối đa một mã (T2.3e theo T2.C10; CẦN CHỐT: CC-103) |
| Tra cứu mã xác minh | `internal/verify` | `GET /api/v1/verification-codes/{verification_code}`: tra bảng `verification_code`, đúng bốn trường, mã không có trong bảng trả `is_valid=false`, chống dò quét QT-VC5 |
| Kiểm toàn chuỗi định kỳ | `internal/integrity` | Chuỗi băm, dấu thời gian mắt chuỗi và mức lô; kết quả ghi nhật ký giám sát |
| Hộp thư ra | `internal/outbox` | `audit.anchor_confirmed`, `audit.anchor_failed`, `security.alert_raised` v2 (`client_ip_hash` HMAC với `GDDD_IP_HASH_KEY`, chung muối với identity-service) |
| Phân vùng tháng `audit_log` | `internal/partition` | `blockchain.ensure_audit_log_partitions(3)` khi khởi động và mỗi ngày; cảnh báo khi DEFAULT có dòng hoặc dưới hai tháng phía trước (docs/10 mục 10.6) |
| Cảnh báo bảo mật | `internal/ingest` (`alert.go`), `internal/store` (`alerts.go`) | Tiêu thụ `security.alert_raised` v2 (topic `gddd.domain.security`, cùng nhóm tiêu thụ): mỗi cảnh báo một dòng `audit_log` `security.alert.<alert_code>`, `id` = `source_event_id` = `event_id`, mức và `client_ip_hash` ở `details`, không IP dạng rõ; `category`, `result`, nhãn và mức theo bảng danh mục docs/09 mục 9.5 (mã ngoài danh mục vẫn ghi: nhãn chung, `warning`, `auth`, `needs_review`); `admin_unit_code` tuỳ chọn từ payload vào `audit_log.admin_unit_code` (T2.C5) |
| Tuyến quản trị | `internal/auth`, `internal/access`, `internal/adminapi` | `GET /api/v1/admin/audit-logs` (lọc thêm `network`, `anchor_status`, `target_label`, `actor_kind`, `client_ip` địa chỉ hoặc CIDR; `anchor` null kèm `anchor_status`; người không xem được nội dung hồ sơ nhận `details` nguyên với `auth`, `permission_change`, `config_change`, `integration` và dòng đọc nhật ký, `{}` với nhóm khác), `/audit-logs/summary` (`anomaly_alert_count` đếm cảnh báo phát sinh trong ngày trong phạm vi cảnh báo, null khi không có `security.alert.read`, CẦN CHỐT CC-182), `/audit-logs/{id}/proof` (chưa vào lô: 200 `pending`, `anchors` rỗng; không áp dụng: 404 `LEDGER_RECORD_NOT_APPLICABLE`), `/audit-logs/security-alerts`, `POST /audit-logs/security-alerts/{id}/acknowledge` (`security_alert_review`, ghi lần hai 409), `/anchors`, `/ledger/status` (`validators_online` chỉ từ hiện thực lớp, null khi không đọc được); mỗi lần đọc nhật ký, cảnh báo, bằng chứng và mỗi lần ghi nhận ghi một dòng `audit_log` `data_access`; token realm cán bộ (sub, sid), quyền, phạm vi và họ tên đọc từ identity-service ở mỗi yêu cầu, phạm vi phường xã ở tầng truy vấn. Chưa dựng: `POST /admin/audit-logs/export` (yêu cầu kết xuất tạo ở reporting-service, chưa có kênh gọi) |

Không có cờ, biến môi trường hay nhánh mã nào bỏ qua ghi mốc. Sổ cái không khả dụng thì lô nằm
chờ, không bao giờ sinh `tx_hash`, số khối hay mã xác minh giả.

## Lệnh

```bash
make build vet test fmt-check lint
make test-integration   # cần Docker: PostGIS, Kafka (testcontainers), giả lập TSA dựng từ mã nguồn
make docker             # ngữ cảnh build là gốc kho
make abigen-check       # binding AnchorRegistry khớp contracts/solidity/abi (abigen theo phiên bản go-ethereum trong go.mod)
make besu-deploy        # deploy AnchorRegistry lên mạng thử infra/besu, in GDDD_BESU_CONTRACT_ADDRESS
make test-besu          # kiểm thử tích hợp với mạng thử Besu thật; cần `make besu-keygen && make besu-up` ở gốc kho
```

Cấu hình: `config.example.env`.
