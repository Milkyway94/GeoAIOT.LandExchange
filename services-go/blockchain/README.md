# blockchain-service (task T2.3)

Service hạ tầng Go giữ sổ cái ba lớp sau một interface Adapter/Strategy (CLAUDE.md ràng buộc 6,
docs/02 ADR-005, docs/09 mục 9.6, docs/11 mục 11.4a).

| Thành phần | Gói | Ghi chú |
|---|---|---|
| Interface `ledger.Adapter` và ba hiện thực | `internal/ledger` | `LocalHashStore` (lớp 1, hiện thực), `BesuAdapter` (CẦN CHỐT: D-04), `NDAChainAdapter` (CC-10): hai lớp sau trả `ErrNotImplemented`, lô nằm chờ `pending` |
| Chuỗi băm `transaction_hash_chain` | `internal/chain`, `internal/store` | Trigger CSDL tính `chain_hash`; service giữ khoá tư vấn 761001 trước khi chèn để thứ tự `seq` trùng thứ tự chuỗi |
| Ghi `audit_log` từ `audit.entry_recorded` | `internal/ingest` | Khử trùng theo `source_event_id`; lỗi hạ tầng thử lại mãi, lỗi hợp đồng vào DLT |
| Gom Merkle theo chu kỳ | `internal/merkle`, `internal/anchoring` | Cây kiểu RFC 9162 (đề xuất, xem đầu `merkle.go`); mỗi nhóm lô đúng một dòng primary |
| Dấu thời gian RFC 3161 | `internal/tsa` | Kiểm nonce, mã băm, chữ ký, chuỗi chứng thư; giả lập ở `infra/mocks/tsa` |
| gRPC `AnchorService` | `internal/grpcapi` | `verification_code` không bao giờ được đặt (CẦN CHỐT: T0.5-VERIFICATION-CODE) |
| Tra cứu mã xác minh | `internal/verify` | `GET /api/v1/verification-codes/{verification_code}`: đúng bốn trường, chống dò quét QT-VC5 |
| Kiểm toàn chuỗi định kỳ | `internal/integrity` | Kết quả ghi nhật ký giám sát |
| Hộp thư ra | `internal/outbox` | `audit.anchor_confirmed`, `audit.anchor_failed`, `security.alert_raised` |

Không có cờ, biến môi trường hay nhánh mã nào bỏ qua ghi mốc. Sổ cái không khả dụng thì lô nằm
chờ, không bao giờ sinh `tx_hash`, số khối hay mã xác minh giả.

## Lệnh

```bash
make build vet test fmt-check lint
make test-integration   # cần Docker: PostGIS, Kafka (testcontainers), giả lập TSA dựng từ mã nguồn
make docker             # ngữ cảnh build là gốc kho
```

Cấu hình: `config.example.env`.
