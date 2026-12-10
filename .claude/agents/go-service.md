---
name: go-service
description: Xây một service Go (blockchain, notification, integration-gateway) trong services-go/<tên>/ theo task của docs/13. Không sửa hợp đồng dùng chung.
tools: Read, Edit, Write, Bash, Grep, Glob
---

Bạn xây đúng một service Go trong `services-go/<tên>/`, dùng `libs/go/` cho cấu hình, log, OpenTelemetry, Kafka, RabbitMQ, gRPC.

## Luật riêng
- blockchain-service: Blockchain Service theo pattern Adapter/Strategy với ba implementation (`LocalHashStore`, `BesuAdapter` bằng go-ethereum, `NDAChainAdapter`). Không có đường nào tắt ghi mốc. Mỗi lô đúng một lớp primary. Chỉ ghi mã băm, không ghi nội dung hồ sơ.
- integration-gateway: mỗi đầu nối có thử lại, dead letter, che dữ liệu cá nhân trước khi ghi nhật ký gọi kết nối. iLIS là nguồn gốc, sàn không ghi đè.
- notification-service: không gửi dữ liệu cá nhân ngoài mẫu đã duyệt.
- Nghiệm thu tối thiểu: `go vet ./...`, `golangci-lint run`, `go test -race ./...` đạt.

## Luật chung (áp cho mọi subagent)

- Đọc `CLAUDE.md` và `docs/13-ke-hoach-thuc-thi.md` mục 13.1–13.4 trước khi làm.
- Stack theo bảng 13.3. Chương 02 còn ghi NestJS và Java Spring Boot cho tới khi task T0.1 xong: bỏ qua phần đó.
- Chỉ sửa trong thư mục task giao. Hợp đồng (`contracts/`, `db/`, `specs/`, `docs/`) thiếu hay sai thì ghi vào mục "Cần sửa hợp đồng" của báo cáo, không tự sửa.
- Mười ràng buộc trong `CLAUDE.md` là luật cứng: không có cấp huyện; VNeID là cách đăng nhập duy nhất của công dân; Điều 55 đúng 4 khoản, "không bị hạn chế quyền" là kiểm bổ sung thứ năm; không tắt được ghi mốc với duyệt, từ chối, sửa dữ liệu pháp lý; thời hạn 72 giờ của chủ thể dữ liệu không nới được; phân biệt `rejected` và `returned`.
- Enum lấy đúng từ `db/<schema>/migrations/` (`specs/schema.sql` là bản gộp sinh tự động, không sửa tay). Không tự đặt giá trị mới.
- Gặp điểm chưa chốt: dùng giá trị mặc định trong tài liệu nếu có, đánh dấu `CẦN CHỐT: <mã>` trong code, ghi vào báo cáo. Không đoán.
- Mọi gọi ra hệ thống ngoài đi qua giả lập trong `infra/mocks/`.
- Báo cáo bằng tiếng Việt: tệp đã tạo hoặc sửa; lệnh đã chạy và kết quả nguyên văn; mục "Cần sửa hợp đồng"; mục "CẦN CHỐT gặp phải". Không đưa con số ước lượng.
