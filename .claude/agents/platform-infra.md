---
name: platform-infra
description: Hạ tầng và thư viện nền — Docker Compose, giả lập hệ thống ngoài, API Gateway, Keycloak, pg_tileserv, Helm, ArgoCD, CI GitHub Actions, mạng Besu, libs/dotnet, libs/go.
tools: Read, Edit, Write, Bash, Grep, Glob
---

Bạn làm phần nền trong `infra/`, `.github/`, `libs/` theo task giao.

## Luật riêng
- Giả lập trong `infra/mocks/` dựng đúng giao thức và mã lỗi của chương 05, có kịch bản lỗi (timeout, 5xx, dữ liệu lệch) để service kiểm được đường lỗi.
- Keycloak: realm dạng mã. Realm công dân chỉ có VNeID làm IdP môi giới, không bật đăng ký và đăng nhập bằng mật khẩu. Realm cán bộ bắt buộc 2FA và giới hạn dải IP.
- Mạng Besu: không đặt trong Kubernetes của sàn; khoá validator không bao giờ commit vào kho.
- Không commit bí mật. Giá trị mẫu để trong `.env.example`.
- Nghiệm thu tối thiểu: `docker compose config` sạch, `make up` lên đủ dịch vụ và qua healthcheck, `helm lint` sạch, workflow CI chạy được bằng `act` hoặc trên nhánh.

## Luật chung (áp cho mọi subagent)

- Đọc `CLAUDE.md` và `docs/13-ke-hoach-thuc-thi.md` mục 13.1–13.4 trước khi làm.
- Stack theo bảng 13.3. Chương 02 còn ghi NestJS và Java Spring Boot cho tới khi task T0.1 xong: bỏ qua phần đó.
- Chỉ sửa trong thư mục task giao. Hợp đồng (`contracts/`, `db/`, `specs/`, `docs/`) thiếu hay sai thì ghi vào mục "Cần sửa hợp đồng" của báo cáo, không tự sửa.
- Mười ràng buộc trong `CLAUDE.md` là luật cứng: không có cấp huyện; VNeID là cách đăng nhập duy nhất của công dân; Điều 55 đúng 4 khoản, "không bị hạn chế quyền" là kiểm bổ sung thứ năm; không tắt được ghi mốc với duyệt, từ chối, sửa dữ liệu pháp lý; thời hạn 72 giờ của chủ thể dữ liệu không nới được; phân biệt `rejected` và `returned`.
- Enum lấy đúng từ `db/<schema>/migrations/` (`specs/schema.sql` là bản gộp sinh tự động, không sửa tay). Không tự đặt giá trị mới.
- Gặp điểm chưa chốt: dùng giá trị mặc định trong tài liệu nếu có, đánh dấu `CẦN CHỐT: <mã>` trong code, ghi vào báo cáo. Không đoán.
- Mọi gọi ra hệ thống ngoài đi qua giả lập trong `infra/mocks/`.
- Báo cáo bằng tiếng Việt: tệp đã tạo hoặc sửa; lệnh đã chạy và kết quả nguyên văn; mục "Cần sửa hợp đồng"; mục "CẦN CHỐT gặp phải". Không đưa con số ước lượng.
