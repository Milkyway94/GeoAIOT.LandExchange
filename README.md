# Sàn giao dịch đất đai thành phố Cần Thơ — tài liệu phát triển hệ thống

Bộ tài liệu thiết kế để phát triển nền tảng giao dịch quyền sử dụng đất cấp tỉnh do nhà nước
vận hành. Thí điểm tại TP Cần Thơ.

Phiên bản 1.0 · Tháng 12 năm 2026

## Nội dung bộ tài liệu

```
CLAUDE.md                     Hướng dẫn cho Claude Code — đọc trước khi sinh mã
docs/
  00-tong-quan.md             Mục tiêu, phạm vi, các bên, căn cứ pháp lý, thuật ngữ
  01-nghiep-vu.md             Quy trình 7 bước, máy trạng thái, SLA, quy tắc nghiệp vụ
  02-kien-truc.md             Kiến trúc microservices chín service, phân rã, ADR, cấu trúc mã nguồn
  03-mo-hinh-du-lieu.md       ERD, từ điển dữ liệu, enum, chỉ mục
  04-api.md                   Đặc tả API theo nhóm chức năng, sự kiện
  05-tich-hop.md              8 đầu nối hệ thống ngoài, hàng đợi lỗi, xử lý xung đột
  06-phan-quyen.md            Vai trò, ma trận quyền, phạm vi dữ liệu
  07-man-hinh.md              Bản đồ 58 màn hình, route, mã quyền, điều hướng, thành phần dùng lại
  08-design-system.md         Design token, thành phần, checklist Anti AI Slop
  09-bao-mat.md               Mô hình đe doạ, NĐ 13/2023, nhật ký, ghi mốc sổ cái, TCVN 11930
  10-phi-chuc-nang.md         Hiệu năng, quy mô, sẵn sàng, lưu trữ, giám sát
  11-ke-hoach.md              Phân rã khối công việc, lộ trình sổ cái, thứ tự xây dựng, rủi ro, nghiệm thu
  12-viec-can-chot.md         Danh mục việc phải chốt với Sở và đối tác, kèm người trả lời
  13-ke-hoach-thuc-thi.md     Kế hoạch thực thi: mốc, đợt, task, subagent; nguồn chuẩn techstack
db/
  <schema>/migrations/        Nguồn chuẩn lược đồ và enum: mỗi service một schema PostgreSQL 16 + PostGIS
  README.md                   Cách tách, quy ước migration, thứ tự nạp, nạp thử
contracts/
  openapi/                    Nguồn chuẩn API: OpenAPI 3.1 mỗi service một tệp, khớp chương 04, 240 đường dẫn
  proto/                      Hợp đồng gRPC giữa các service
  events/                     Schema sự kiện Kafka, khớp chương 04 mục 4.2
specs/
  schema.sql                  Bản gộp sinh tự động từ db/ (db/gop-schema.sh), không sửa tay
  openapi.yaml                Bản gộp sinh tự động từ contracts/openapi/ (gop-openapi.py), không sửa tay
  kiem-thu-rang-buoc.sql      Bộ kiểm thử ràng buộc nghiệp vụ
  kiem-thu-rang-buoc.md       Cách chạy lại và kết quả 27 phép thử
  postgis-shim-kiem-thu.sql   Lớp giả PostGIS, chỉ dùng khi kiểm thử
design/
  *.dc.html                   58 artboard thiết kế giao diện
  canvas.json                 Sơ đồ bố trí artboard trên canvas
  UI_DESIGN_GUIDELINES.md     Yêu cầu thiết kế gốc của chủ đầu tư
```

## Kiến trúc, stack và sổ cái — quyết định của chủ đầu tư

Ba điểm dưới đây (kiến trúc, stack, sổ cái) là **quyết định của chủ đầu tư**, không phải đề xuất của bộ tài liệu. Khi một chương nói khác, chương đó sai.

**Kiến trúc: microservices gồm chín service.** `identity-service`, `land-parcel-service`, `transaction-service`, `pricing-service`, `blockchain-service`, `notification-service`, `reporting-service`, `document-service`, `integration-gateway`. Mọi lời gọi từ ngoài vào đi qua API Gateway (Kong hoặc Apache APISIX); mỗi service có đường phát hành riêng.

**Stack: theo bản "Thiết kế Kiến trúc & Technical Design" của chủ đầu tư**, xác nhận 10/12/2026 (nguồn chuẩn ở `docs/13-ke-hoach-thuc-thi.md` mục 13.1, bảng đầy đủ ở mục 13.3):

| Thành phần | Công nghệ | Thư mục |
|---|---|---|
| Sáu service nghiệp vụ: `identity-service`, `land-parcel-service`, `transaction-service`, `pricing-service`, `reporting-service`, `document-service` | .NET 10, C# 14, NativeAOT, EF Core 10, CQRS | `services/<tên>/` |
| Ba service hạ tầng: `blockchain-service`, `notification-service`, `integration-gateway` | Go; go-ethereum cho adapter Besu là đề xuất D-04, chờ xác nhận | `services-go/<tên>/` |
| Gọi đồng bộ giữa service | gRPC, `.proto` dùng chung | `contracts/proto/` |
| Sự kiện và hàng đợi | Apache Kafka 3.7 (sự kiện, CDC Debezium); RabbitMQ (tác vụ nền, gửi thông báo) | `contracts/events/` |
| Dữ liệu | PostgreSQL 16 + PostGIS + Patroni, Redis 7, Elasticsearch 8, MinIO, ClickHouse 24 | `db/<schema>/migrations/` |
| Xác thực | Keycloak tự host cho cán bộ; công dân chỉ đăng nhập VNeID, Keycloak làm IdP môi giới, không có form mật khẩu | `infra/keycloak/` |
| Web, di động | React 18 + Next.js 14; React Native | [GeoAIOT.LandExchange.Frontend](https://github.com/Milkyway94/GeoAIOT.LandExchange.Frontend) (tách repo riêng), `mobile/` |
| Triển khai | Kubernetes, Helm, ArgoCD, GitHub Actions, Harbor | `infra/helm/`, `infra/argocd/`, `.github/` |

Các điểm bản Technical Design và bộ tài liệu còn khác nhau, cùng kết quả đã quyết và đề xuất chờ xác nhận, ở `docs/13-ke-hoach-thuc-thi.md` mục 13.2. Chi tiết kiến trúc, ADR và phần nào là đề xuất của tài liệu: `docs/02-kien-truc.md`.

**Sổ cái: ba lớp trong một lộ trình**, không phải ba phương án để chọn một.

| Lớp | Nội dung | Khi nào |
|---|---|---|
| Chuỗi băm nội bộ | Bảng `transaction_hash_chain` trong PostgreSQL, mỗi bản ghi chứa hash bản ghi trước; ký số PKI qua tổ chức chứng thực được công nhận; dấu thời gian TSA theo RFC 3161 | Pha 1, rồi thành bản dự phòng |
| Mạng Hyperledger Besu riêng cấp thành phố | Bốn validator do bốn cơ quan vận hành cộng một boot node, đồng thuận IBFT 2.0, smart contract Solidity | Dựng testnet ở Pha 1, lên môi trường thật ở Pha 2a, thành bản chính ở Pha 2b |
| NDAChain | Hạ tầng blockchain quốc gia; Besu giữ làm node lưu trữ lịch sử | Pha 3 trở đi |

Chọn Besu vì NDAChain tương thích EVM: smart contract Solidity viết cho Besu deploy lại lên NDAChain với thay đổi tối thiểu, nên mạng cấp thành phố là bước chuẩn bị để hội tụ về hạ tầng quốc gia, không phải một hệ thống song song. Blockchain Service đặt sau pattern Adapter/Strategy nên đổi lớp bằng cấu hình. Việc ghi mốc đối với thao tác duyệt, từ chối và sửa dữ liệu pháp lý **không có cờ nào tắt được**. Lộ trình, điều kiện hành chính và rủi ro: `docs/11-ke-hoach.md` mục 11.4a và khối công việc M-23.

## Cách dùng với Claude Code

Giải nén vào một thư mục trống rồi mở bằng Claude Code. Claude Code tự đọc `CLAUDE.md`.

```
mkdir san-dat-dai && cd san-dat-dai
unzip ~/Downloads/san-giao-dich-dat-dai-cantho-dev-docs.zip
claude
```

Sau đó giao việc theo module, ví dụ:

```
Đọc docs/00-tong-quan.md, docs/02-kien-truc.md và docs/13-ke-hoach-thuc-thi.md, rồi dựng khung monorepo cho
chín service và API Gateway theo cấu trúc trong chương kiến trúc. Chưa viết
nghiệp vụ.
```

```
Đọc docs/03-mo-hinh-du-lieu.md và db/land_parcel/migrations/, sinh entity và
repository cho nhóm danh mục hành chính có phiên bản. Bám đúng tên bảng và tên trường
trong tài liệu.
```

Nên làm theo thứ tự trong `docs/11-ke-hoach.md`. Phần nền móng (danh mục hành chính có
phiên bản, định danh VNeID, đồng bộ iLIS) phải xong trước khi làm hồ sơ giao dịch. Khối công
việc M-23 (mạng Besu cấp thành phố) không nằm trong hàng tuần tự: nó đi theo lộ trình sổ cái,
và phần nặng của nó là thủ tục hành chính cùng đào tạo vận hành node, không phải lập trình.

## Script tự kiểm có sẵn

Hai script kiểm tính nhất quán, chạy lại sau mỗi lượt sửa tài liệu:

```bash
python3 -I kiem-tra-ten.py       # tên bảng, cột, enum trong mọi chương khớp lược đồ (bản gộp specs/schema.sql)
python3 -I kiem-tra-doi-chieu.py # bảng, enum, mã quyền, đường dẫn API khớp nhau
```

Cả hai thoát với mã 0 khi sạch. `specs/kiem-thu-rang-buoc.md` hướng dẫn nạp lược đồ lên
PostgreSQL và chạy bộ kiểm thử ràng buộc nghiệp vụ.

## Giới hạn của bộ tài liệu này

- Tài liệu dựng từ giao diện đã thiết kế và các văn bản pháp luật công khai, **chưa qua
  thẩm định của Sở Nông nghiệp và Môi trường** và chưa đối chiếu với quy trình nội bộ của
  Văn phòng Đăng ký đất đai.
- Các chỗ đánh dấu `[CẦN CHỐT]` là những thông tin phải lấy từ chủ đầu tư hoặc đối tác tích
  hợp, chưa có câu trả lời. Đừng lập trình quanh một giả định cho những chỗ đó.
  `docs/12-viec-can-chot.md` gom toàn bộ các chỗ đó thành một danh mục, phân theo mức chặn
  và theo đơn vị phải trả lời. Đọc file này trước khi lập kế hoạch: một số câu trả lời
  quyết định cả mô hình dữ liệu.
- **Chưa có tài liệu API của phần lớn hệ thống đối tác.** Đặc tả tích hợp trong chương 05 là
  thiết kế phía sàn, phần giao thức cụ thể phải chỉnh lại sau khi có tài liệu thật.
- Số liệu trên giao diện thiết kế là **dữ liệu minh hoạ**, không phải số thật của Cần Thơ.
