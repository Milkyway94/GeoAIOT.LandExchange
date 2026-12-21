# Chương 02 — Kiến trúc hệ thống

Chương này trả lời câu hỏi: hệ thống gồm những thành phần nào, mỗi thành phần chịu trách nhiệm gì, dữ liệu chảy qua đâu, triển khai ở đâu và mã nguồn đặt thế nào. Người đọc cần: kỹ sư viết mã, kỹ sư hạ tầng, và người phản biện thiết kế của Sở Nông nghiệp và Môi trường TP Cần Thơ.

Chi tiết bảng và trường xem [mô hình dữ liệu](03-mo-hinh-du-lieu.md). Chi tiết đường dẫn và tham số xem [đặc tả API](04-api.md).

### Cách đọc chương này: các loại nội dung không được lẫn

Chương này chứa nhiều loại nội dung khác nhau về hiệu lực, và mọi mục đều phải nói rõ nó thuộc loại nào:

| Loại | Nghĩa | Cách nhận biết |
|---|---|---|
| **Bản chốt của chủ đầu tư** | Kiến trúc và công nghệ đã được chủ đầu tư chốt. Có hai văn bản, xem bảng nguồn ngay dưới. Tài liệu này chỉ diễn giải và cụ thể hoá, không được thay đổi. | Mục ghi rõ "theo bản chốt" hoặc "theo bản Technical Design", kèm mục tương ứng |
| **Kết quả quyết định ghi ở [kế hoạch thực thi](13-ke-hoach-thuc-thi.md) mục 13.2** | Các điểm D-01 đến D-03 mà bản Technical Design và bộ tài liệu nói khác nhau, đã có quyết định ngày 10/12/2026 | Mục ghi rõ mã `D-0x` và "quyết định" |
| **Đề xuất của tài liệu này** | Phần bản chốt không nêu: số phiên bản cụ thể, cách ánh xạ bảng dữ liệu vào service, tham số vận hành, ngưỡng, cây thư mục. Chưa được chủ đầu tư chốt. Gồm cả D-04, D-05, D-06 ở mục 13.2, đang ở trạng thái "đề xuất, chờ xác nhận" | Mục ghi rõ "đề xuất", và chỗ cần chủ đầu tư quyết thì đánh `[CẦN CHỐT]` kèm câu hỏi và người trả lời |

Hai văn bản của chủ đầu tư mà chương này dẫn:

| Cách gọi trong chương này | Văn bản | Phạm vi dùng làm nguồn chuẩn |
|---|---|---|
| **bản chốt** | Tài liệu phân tích xây dựng Sàn giao dịch Đất đai cấp Tỉnh (mục 3.1 bảy tầng công nghệ, mục 3.2 chín service, mục 4.5 và 4.6 sổ cái) | Kiến trúc microservices, tên chín service, bảy tầng, lộ trình sổ cái |
| **bản Technical Design** | "Thiết kế Kiến trúc & Technical Design — Sàn giao dịch Đất đai" của chủ đầu tư, bản 05/12/2026, chủ đầu tư xác nhận ngày 10/12/2026 (xem [kế hoạch thực thi](13-ke-hoach-thuc-thi.md) mục 13.1) | Techstack, ngôn ngữ từng service, giao tiếp nội bộ. **Thắng bản chốt và mọi chỗ khác** trong bộ tài liệu khi nói khác về các chủ đề này. Bảng tóm tắt ở [kế hoạch thực thi](13-ke-hoach-thuc-thi.md) mục 13.3 |

Khi hai bên nói khác nhau thì bản chốt thắng đề xuất, và bản Technical Design thắng bản chốt trong phạm vi nêu ở bảng trên. Một đề xuất của tài liệu này **không bao giờ** được đặt tên là "chốt".

---

## 1. Nguyên tắc kiến trúc

Năm nguyên tắc dưới đây chi phối mọi quyết định còn lại trong tài liệu. Khi một thiết kế mâu thuẫn với các nguyên tắc này thì thiết kế phải đổi, không phải nguyên tắc.

| Mã | Nguyên tắc | Hệ quả kỹ thuật |
|---|---|---|
| NT-1 | VNPT iLIS là nguồn dữ liệu gốc về hồ sơ địa chính. Sàn không ghi đè. | Mọi trường sao từ iLIS là chỉ đọc trong sàn, có cờ `source` và dấu thời gian đồng bộ. Khi lệch dữ liệu thì tạm khoá giao dịch thửa đất, không tự sửa. |
| NT-2 | Danh tính công dân và tổ chức lấy từ VNeID mức 2. Sàn không làm KYC, không lưu ảnh giấy tờ, không lưu dữ liệu sinh trắc. **Nguyên tắc này áp dụng cho bên dân, không áp dụng cho cán bộ**: cán bộ dùng tài khoản trong Keycloak tự host theo `ADR-015` (thay phần cơ chế lưu mật khẩu của `ADR-014`). | Không có mật khẩu công dân ở đâu cả, không có chức năng quên mật khẩu cho công dân, không có luồng đăng ký tài khoản, không lưu ảnh Căn cước. Realm công dân của Keycloak chỉ có VNeID làm IdP môi giới, không có form mật khẩu. Mật khẩu cán bộ do Keycloak quản lý trong realm cán bộ, không nằm trong lược đồ nghiệp vụ của sàn. |
| NT-3 | Sàn không phải một bên trong hợp đồng, không giữ tiền, không phán quyết tranh chấp. | Không có ví nội bộ. Tiền đặt cọc và nghĩa vụ tài chính nằm ở tài khoản Kho bạc Nhà nước; sàn chỉ ghi nhận trạng thái và đối soát. |
| NT-4 | Mọi quyết định pháp lý phải truy vết được và không xoá được. | Service thực hiện hành động ghi bản ghi kiểm toán (sự kiện audit.entry_recorded) vào `outbox_event` của chính nó, trong cùng giao dịch cơ sở dữ liệu với hành động; `blockchain-service` tiêu thụ, ghi `audit_log` cùng chuỗi băm và ghi mốc (anchor) lên sổ cái. Không service nào ghi chéo sang schema `blockchain` (quyết định T0.7, [mô hình dữ liệu](03-mo-hinh-du-lieu.md) mục 10.1). Sổ cái của từng pha theo lộ trình hybrid ở `ADR-005`: Local Hash Store ở Phase 1, mạng Hyperledger Besu riêng của thành phố từ Phase 2, NDAChain từ Phase 3. Không có cấu hình tắt. |
| NT-5 | Phạm vi dữ liệu theo đơn vị hành chính là bắt buộc, không phải tuỳ chọn. | Mọi truy vấn dữ liệu nghiệp vụ của cán bộ đều đi qua bộ lọc phạm vi ở tầng truy cập dữ liệu, không dựa vào giao diện để chặn. |

---

## 2. Kiến trúc tổng thể

Kiến trúc bảy tầng dưới đây là **bản chốt của chủ đầu tư** (mục 3.1 bản chốt). Tên công nghệ trong sơ đồ lấy từ bản chốt, đã cập nhật **theo bản Technical Design** (xem [kế hoạch thực thi](13-ke-hoach-thuc-thi.md) mục 13.1 và 13.3): React Native cho di động, gRPC cho gọi đồng bộ giữa service, Kafka cho sự kiện, Elasticsearch 8, Keycloak tự host. Số phiên bản cụ thể mà bản Technical Design không nêu là đề xuất của tài liệu này và nằm ở mục 8.2.

```mermaid
flowchart TB
  subgraph PRES["Tầng Presentation"]
    WEB["citizen-web<br/>Next.js — cổng công dân"]
    ADMWEB["admin-web<br/>Next.js — cổng quản trị"]
    MOB["mobile<br/>React Native"]
  end

  subgraph GWL["Tầng API Gateway — Kong hoặc Apache APISIX"]
    GWP["api-gateway-public<br/>xác thực, rate limiting, routing, logging"]
    GWI["api-gateway-internal<br/>chỉ nhận từ dải IP mạng cơ quan"]
    TILE["geo-tile<br/>pg_tileserv — MVT"]
    KC["Keycloak tự host<br/>realm cán bộ; realm công dân chỉ VNeID môi giới"]
  end

  subgraph APP["Tầng Application — 9 service theo bản chốt; .NET 10 và Go theo bản Technical Design; gọi đồng bộ bằng gRPC"]
    IDS["identity-service"]
    LPS["land-parcel-service"]
    TRS["transaction-service"]
    PRC["pricing-service"]
    BCS["blockchain-service"]
    NOT["notification-service"]
    REP["reporting-service"]
    DOC["document-service"]
    IGW["integration-gateway"]
  end

  subgraph INTG["Tầng Integration"]
    MQ[("RabbitMQ<br/>tác vụ nền, gửi thông báo, dead letter")]
    KFK[("Apache Kafka<br/>sự kiện nghiệp vụ, CDC, luồng sang Data Lake")]
    DBZ["Debezium<br/>CDC đọc WAL PostgreSQL"]
  end

  subgraph DATA["Tầng Data"]
    PG[("PostgreSQL + PostGIS<br/>OLTP, dữ liệu không gian<br/>Patroni + PgBouncer")]
    RDS[("Redis<br/>cache, phiên, rate limit")]
    ES[("Elasticsearch 8<br/>chỉ mục tìm kiếm")]
    LAKE[("Data Lake<br/>Hadoop hoặc MinIO")]
    CH[("ClickHouse<br/>OLAP, báo cáo")]
  end

  subgraph BC["Tầng Blockchain"]
    BESU["Mạng Hyperledger Besu riêng<br/>4 validator + 1 boot node, IBFT 2.0<br/>smart contract Solidity"]
    LHS[("Local Hash Store<br/>chuỗi băm trong PostgreSQL — Phase 1")]
    NDA["NDAChain SDK<br/>Phase 3 trở đi"]
  end

  subgraph EXT["Hệ thống ngoài"]
    E1["VNPT iLIS"]
    E2["VNeID / CSDL quốc gia về dân cư"]
    E3["Cổng thanh toán DVC quốc gia"]
    E4["Kho bạc Nhà nước"]
    E5["Chi cục Thuế"]
    E6["Tổ chức công chứng"]
    E7["Toà án nhân dân"]
    E8["CSDL quốc gia về doanh nghiệp"]
    E9["CA công cộng + TSA RFC 3161"]
  end

  WEB --> GWP
  MOB --> GWP
  WEB --> TILE
  ADMWEB --> GWI
  WEB & MOB -. đăng nhập .-> KC
  ADMWEB -. đăng nhập .-> KC
  KC -. IdP môi giới .-> E2
  GWP --> IDS & LPS & TRS & PRC & DOC & NOT
  GWP -. chỉ endpoint tra cứu mã xác minh .-> BCS
  GWI --> IDS & LPS & TRS & PRC & BCS & NOT & REP & DOC
  APP --> PG
  APP --> RDS
  APP --> MQ
  APP --> KFK
  LPS --> ES
  DOC --> LAKE
  REP --> CH
  TILE --> PG
  PG --> DBZ --> KFK
  KFK --> LAKE
  LAKE -. ETL Spark hoặc dbt .-> CH
  MQ --> IGW
  MQ --> NOT
  KFK --> BCS
  BCS --> LHS
  BCS --> BESU
  BCS -. Phase 3 .-> NDA
  IGW --> E1 & E2 & E3 & E4 & E5 & E6 & E7 & E8
  DOC --> E9
```

### 2.1 Vì sao hai vùng mạng

Cổng công dân phải ra Internet. Cổng quản trị chứa dữ liệu cá nhân của chủ sử dụng đất trên toàn thành phố và không có lý do nghiệp vụ nào để ra Internet. Bản chốt nêu một tầng API Gateway; tài liệu này **đề xuất** triển khai tầng đó thành hai thực thể tách ở mức mạng, không chỉ ở mức ứng dụng:

- `api-gateway-public` chỉ định tuyến tới danh sách trắng các đường dẫn công khai của từng service; không có đường dẫn quản trị nào được định tuyến từ ingress công khai.
- `api-gateway-internal` chỉ nhận kết nối từ dải IP mạng cơ quan (chính sách IP allowlist trong màn hình Người dùng và phân quyền).
- Hai cổng vào dùng chung cụm PostgreSQL nhưng mỗi service có tài khoản cơ sở dữ liệu riêng và quyền riêng trên lược đồ của mình; không service nào phục vụ đường công khai có quyền `SELECT` trên các bảng chỉ dành cho quản trị như `audit_log`, `sync_error_queue`, `officer`.

Bốn chức năng mà bản chốt giao cho tầng API Gateway — xác thực, rate limiting, routing, logging — đặt ở cả hai thực thể. Việc kiểm quyền chi tiết theo vai trò và phạm vi dữ liệu **không** đặt ở gateway mà ở từng service, vì gateway không biết phạm vi đơn vị hành chính của cán bộ (xem [phân quyền](06-phan-quyen.md)).

**Ingress cùng nguồn của cổng web** (đề xuất của tài liệu, task T2.C13; ghi lại topology mà task T2.23 đã dựng sau lỗi L11 của báo cáo V2 lần 4, khi web không có thành phần nào phục vụ nó cùng nguồn với `/api/v1` và gọi khác nguồn thì trình duyệt chặn). Bản chốt chỉ nêu một tầng API Gateway (Kong hoặc APISIX); việc dùng chính gateway làm ingress của trang web là đề xuất, không phải quyết định của chủ đầu tư. Hiện trạng ở `infra/gateway/apisix/apisix-public.yaml`, `apisix-admin.yaml`, plugin `gddd-edge.lua` và `infra/compose/docker-compose.yml`:

| Quy tắc | Nội dung |
|---|---|
| Hai ingress, hai đơn vị web | `api-gateway-public` là ingress của `citizen-web`; `api-gateway-internal` là ingress của `admin-web` (hai đơn vị triển khai ở mục 7). Trình duyệt chỉ thấy origin của gateway; container web không mở cổng ra máy chủ. Trang công dân, `/api/v1` và `/realms/citizens` cùng một origin; trang quản trị `/admin`, `/api/v1/admin` và `/realms/officers` cùng một origin. |
| Chia đường dẫn | Tiền tố `/api`, `/realms`, `/resources` thuộc gateway (API của sàn và trang của Keycloak); mọi đường dẫn còn lại (`/`, trang, `/_next/*`, route xử lý của web như `/dang-nhap/phien`) tới web qua một tuyến bắt rộng nhất, ưu tiên thấp nhất. Đường dẫn dưới ba tiền tố trên không khớp tuyến nào thì 404 vỏ lỗi JSON do gateway sinh, không rơi xuống web. |
| Cổng quản trị không có mặt trên ingress công khai | Ingress công khai loại thêm tiền tố `/admin`: `/admin/**` trả 404 do gateway sinh, không tới `citizen-web` (mục 7, "cổng quản trị không được có mặt trên ingress công khai"). Giới hạn dải IP của cụm quản trị áp cả cho tuyến web quản trị. |
| `X-Forwarded-Host`, `X-Forwarded-Proto` | Gateway là proxy đầu tiên do sàn kiểm soát nên **ghi đè** hai header này (không chuyển tiếp giá trị client gửi) và bỏ `Forwarded` của client. Với tuyến web: `X-Forwarded-Host` là `Host` nguyên dạng `host:port` trình duyệt đã gọi, `X-Forwarded-Proto` là lược đồ của kết nối tới gateway. Web dựng origin công khai từ hai header này rồi tới `Host` (`GeoAIOT.LandExchange.Frontend/src/lib/publicOrigin.ts`) để dựng chuyển hướng, kiểm cùng nguồn (chống CSRF ở route đăng nhập) và đặt cờ `Secure` của cookie. Môi trường có TLS kết thúc trước gateway (cân bằng tải) thì thành phần đó phải ghi đè hai header theo cùng quy tắc và gateway chỉ tin giá trị từ nó. |
| `API_INTERNAL_URL` theo cụm | Lời gọi API phía máy chủ web (route làm mới phiên) đi tới gateway **đúng cụm** trong mạng nội bộ: `citizen-web` tới gateway công khai, `admin-web` tới gateway quản trị; không gọi qua địa chỉ trình duyệt thấy. |
| CORS không bật credentials | Web gọi API cùng nguồn nên không cần CORS. CORS của gateway giữ `allow_credential: false`; danh sách nguồn CORS chỉ để thử `next dev` khác nguồn với API không cần đăng nhập. `next dev` chạy độc lập ở cổng 3000 không đăng nhập được qua gateway ([API](04-api.md) `QT-VR1`). |
| CSP của trang web | Gateway đặt CSP riêng cho phản hồi của web (`web_csp`), khác CSP `default-src 'none'` của API, kèm `X-Frame-Options: DENY`; trang lỗi HTML của web giữ nguyên. `script-src` hiện có `'unsafe-inline'` vì Next.js 14 chèn script nội tuyến: `[CẦN CHỐT]` `CC-196`. Tuyến web chưa giới hạn tần suất: `[CẦN CHỐT]` `CC-197`. |

Kubernetes ở mục 6.1 giữ cùng quy tắc: ingress của namespace chuyển mọi đường dẫn của một origin tới gateway của cụm đó, gateway chia tiếp như bảng trên. Cách khác (ingress Kubernetes tự chia đường dẫn giữa web và gateway) vẫn đúng hợp đồng nếu giữ cùng nguồn, cùng quy tắc ghi đè header và 404 cho `/admin/**` ở ingress công khai.

`[CẦN CHỐT]` Chọn Kong hay Apache APISIX (`GW-PLATFORM`). Bản chốt nêu cả hai và không chọn. Khung ở `infra/gateway/` (task T1.9) dựng bằng APISIX chế độ không cơ sở dữ liệu cho hai cụm công khai và quản trị: đây là **đề xuất** để có môi trường chạy được, không phải lựa chọn đã chốt; chọn Kong thì viết lại cấu hình route, không đổi hợp đồng `contracts/openapi/`. Căn cứ cần có để chọn: thành phố đã có sản phẩm nào đang vận hành, và yêu cầu về giấy phép. Ai trả lời: chủ đầu tư, tham vấn đơn vị quản trị hạ tầng của Sở Nông nghiệp và Môi trường.

Ứng dụng di động dùng **React Native, theo bản Technical Design** (xem [kế hoạch thực thi](13-ke-hoach-thuc-thi.md) mục 13.3). Bản chốt trước đó nêu React Native hoặc Flutter và chưa chọn; câu hỏi này đã đóng.

`[CẦN CHỐT]` Bản chốt không nêu tầng tổng hợp dữ liệu cho màn hình (BFF). Tài liệu này đề xuất không dựng BFF riêng, mà mỗi service tự cung cấp endpoint tổng hợp cho màn hình thuộc miền của mình; những màn hình cần dữ liệu của nhiều service thì trình duyệt gọi song song. Cần chủ đầu tư xác nhận cách này, vì nếu yêu cầu một lời gọi cho một màn hình thì phải bổ sung BFF vào kiến trúc. Ai trả lời: chủ đầu tư.

---

## 3. Phân rã service

### 3.1 Cách đóng gói: microservices theo bản chốt

**Theo bản chốt (mục 3.1 và 3.2).** Hệ thống triển khai theo **kiến trúc microservices**, gồm **chín service nghiệp vụ** có tên cố định, chạy trên Kubernetes, sau một tầng API Gateway. Đây là quyết định của chủ đầu tư, không phải đề xuất của tài liệu này. Lý do và các phương án đã loại nằm ở `ADR-001`.

Bảy tầng theo bản chốt, kèm công nghệ đã cập nhật theo bản Technical Design (cột cuối nói rõ chỗ nào đổi so với bản chốt):

| Tầng | Công nghệ theo bản chốt và bản Technical Design | Ghi chú |
|---|---|---|
| Presentation | React 18 + Next.js 14 (web), React Native (di động) | Theo bản Technical Design. Bản chốt nêu React Native hoặc Flutter; bản Technical Design chọn React Native |
| API Gateway | Kong hoặc Apache APISIX; bốn chức năng: xác thực, rate limiting, routing, logging | Bản chốt nêu hai lựa chọn, chưa chọn — `[CẦN CHỐT]` ở mục 2.1 |
| Application | Sáu service nghiệp vụ viết bằng .NET 10, C# 14, NativeAOT, EF Core 10, theo mẫu CQRS; ba service `blockchain-service`, `notification-service`, `integration-gateway` viết bằng Go. Gọi đồng bộ giữa service bằng gRPC, tệp `.proto` dùng chung | Theo bản Technical Design, gán ngôn ngữ cho từng service ở mục 3.2. Thay bộ ba ngôn ngữ của bản chốt trước đó (xem mục 10) |
| Integration | Apache Kafka 3.7 (sự kiện nghiệp vụ, CDC bằng Debezium) **và** RabbitMQ (tác vụ nền, gửi thông báo) | Theo bản Technical Design. Ranh giới ở `ADR-006` |
| Data | PostgreSQL 16 + PostGIS (OLTP), HA bằng Patroni + PgBouncer; Redis 7; Elasticsearch 8; MinIO; ClickHouse 24 (OLAP); Data Lake (Hadoop hoặc MinIO) và ETL (Spark hoặc dbt) từ Data Lake sang ClickHouse | PostgreSQL 16, Redis 7, Elasticsearch 8, MinIO, ClickHouse 24 theo bản Technical Design. Hai lựa chọn Data Lake và ETL của bản chốt vẫn để mở — `[CẦN CHỐT]` ở mục 8.1 |
| Xác thực | Keycloak tự host; VNeID là IdP môi giới cho công dân | Theo bản Technical Design và D-08 ở [kế hoạch thực thi](13-ke-hoach-thuc-thi.md) mục 13.2. Chi tiết `ADR-015` |
| Blockchain | Node Hyperledger Besu, smart contract Solidity; NDAChain SDK từ Phase 3 | Lộ trình hybrid hai pha ở `ADR-005`. Thư viện gọi Besu từ Go là go-ethereum — **đề xuất D-04, chờ xác nhận** (bản Technical Design mục 2.3 ghi Web3j, mục 1.3 ghi go-ethereum) |
| Infrastructure | Kubernetes, Helm, ArgoCD, GitHub Actions, Harbor | Helm và Harbor theo bản Technical Design. Giám sát theo bản chốt: Prometheus, Grafana, Loki hoặc ELK, Jaeger hoặc OpenTelemetry |

Chín service theo bản chốt, kèm phần trong ngoặc là chức năng chính mà bản chốt gán cho service đó:

| Service | Chức năng chính theo bản chốt |
|---|---|
| `identity-service` | VNeID SSO, RBAC, phiên |
| `land-parcel-service` | Tra cứu thửa, pháp lý, quy hoạch, bản đồ |
| `transaction-service` | Đăng tải, sàng lọc, đối chiếu, xác nhận |
| `pricing-service` | Giá tham chiếu, bảng giá đất, so sánh giá thị trường |
| `blockchain-service` | Ghi hash, xác thực chứng từ, truy vết |
| `notification-service` | Thông báo |
| `reporting-service` | Thống kê, xuất dữ liệu |
| `document-service` | Hồ sơ số, ký số |
| `integration-gateway` | CSDL quốc gia, cổng Bộ Xây dựng |

Ngoài chín service nghiệp vụ, kiến trúc có các thành phần triển khai không phải service nghiệp vụ: hai thực thể API Gateway (mục 2.1), `citizen-web`, `admin-web`, ứng dụng di động, và `geo-tile` phục vụ ô ảnh vector (`ADR-010`). **Không có đơn vị `worker` dùng chung**: mỗi service tự chạy consumer hàng đợi và job theo lịch của miền mình. Hệ quả phải xử lý: job theo lịch chạy trên nhiều bản của cùng một service thì phải có cơ chế chọn một bản chạy (leader election hoặc khoá tư vấn trong PostgreSQL), nếu không sẽ có hai bản cùng chạy một job.

### 3.2 Trách nhiệm và ranh giới từng service

Cột "Chịu trách nhiệm" và "KHÔNG chịu trách nhiệm" diễn giải chức năng mà bản chốt gán cho từng service. Cột **"Ngôn ngữ" là theo bản Technical Design** (xem [kế hoạch thực thi](13-ke-hoach-thuc-thi.md) mục 13.3), kèm thư mục mã nguồn. Cột **"Bảng sở hữu (ghi)" là đề xuất của tài liệu này**: bản chốt nêu tên service nhưng không ánh xạ bảng dữ liệu vào service; lược đồ tách theo service nằm ở `db/<schema>/migrations/` do task `T0.3` dựng. Tên bảng lấy đúng từ lược đồ chuẩn `../db/<schema>/migrations/` (bản gộp `../specs/schema.sql`) và [mô hình dữ liệu](03-mo-hinh-du-lieu.md); tài liệu này không đặt tên bảng mới.

| Service | Ngôn ngữ — theo bản Technical Design | Chịu trách nhiệm | KHÔNG chịu trách nhiệm | Bảng sở hữu (ghi) — đề xuất |
|---|---|---|---|---|
| `identity-service` | .NET 10, `services/identity/` | Hồ sơ công dân sau khi Keycloak môi giới đăng nhập VNeID mức 2 (SSO); ánh xạ tài khoản cán bộ trong realm cán bộ của Keycloak sang cán bộ của sàn sau interface `OfficerIdentityProvider`, xác thực hai yếu tố bắt buộc do Keycloak thực thi (`ADR-014`, `ADR-015`); cấp và làm mới token do Keycloak đảm nhiệm; phiên đăng nhập, thiết bị, đăng xuất từ xa; vai trò và quyền (RBAC); phạm vi dữ liệu theo đơn vị hành chính; uỷ quyền; đồng ý xử lý dữ liệu cá nhân; cơ cấu đơn vị nghiệp vụ và quan hệ phường, xã với chi nhánh | Không quản lý mật khẩu công dân (bên dân chỉ có VNeID). Không lưu mật khẩu cán bộ trong lược đồ của mình (Keycloak giữ, `ADR-015`). Không làm KYC. Không chứa logic nghiệp vụ hồ sơ. Không quyết định quyền trên một hồ sơ cụ thể — chỉ cung cấp vai trò và phạm vi để `transaction-service` quyết định | `citizen`, `organization`, `officer`, `role`, `permission`, `role_permission`, `officer_role`, `officer_data_scope`, `delegation`, `consent`, `registry_branch`, `data_subject_request`, `data_subject_request_action`, `personal_data_field_catalog`, `officer_second_factor`, `officer_session`, `officer_assigned_case_type`, `admin_ip_allowlist`, `admin_ip_allowlist_history`, `registry_branch_coverage`, `outbox_event` |
| `land-parcel-service` | .NET 10, `services/land-parcel/` | Bản sao đọc của thửa đất, Giấy chứng nhận, chủ sử dụng từ iLIS; trạng thái đồng bộ; trạng thái có thể giao dịch; văn bản ngăn chặn và hạn chế quyền; danh mục hành chính theo phiên bản và đối chiếu địa chỉ sau sắp xếp đơn vị hành chính; truy vấn không gian (thửa trong khung nhìn, cụm gom thửa, giao với lớp quy hoạch, tìm theo địa chỉ); hàm SQL sinh ô ảnh vector cho `geo-tile`; đánh chỉ mục Elasticsearch cho tìm kiếm thửa đất và địa chỉ (`ADR-016`) | Không ghi về iLIS. Không quyết định điều kiện Điều 55 (chỉ cung cấp dữ liệu). Không phục vụ ô ảnh (việc của `geo-tile`). Không tính giá (việc của `pricing-service`) | `land_parcel`, `parcel_geometry`, `certificate`, `parcel_owner`, `parcel_restriction`, `admin_unit`, `admin_unit_mapping`, `land_type`, `outbox_event` (`land_parcel` nằm ở schema `shared`, vùng dùng chung theo `ADR-001` hệ quả 2, `db/shared/migrations/`; chủ ghi vẫn là service này) |
| `transaction-service` | .NET 10, `services/transaction/` | Hồ sơ giao dịch của cả năm hình thức, máy trạng thái 8 bước (giữ enum `case_state` theo quyết định D-02), phân công cán bộ, SLA và tạm dừng đếm, yêu cầu bổ sung, kiểm 4 điều kiện Điều 55, cờ rủi ro, duyệt hai cấp; tin rao bán sinh ra từ hồ sơ ở bước công bố, tra cứu và lọc tin; nghĩa vụ tài chính, đơn nộp tiền, giao dịch thanh toán, tiền đặt cọc, đối soát Kho bạc, idempotency (`ADR-008`); khiếu nại, phản ánh, tố cáo gắn với hồ sơ và thời hạn trả lời | Không tính thuế (gọi `integration-gateway`). Không giữ tiền, không ra lệnh rút tiền, không xử lý tranh chấp cọc. Không tạo tin rao bán độc lập với hồ sơ. Không tự ghi sổ cái (phát sự kiện cho `blockchain-service`) | `transaction_case`, `case_party`, `case_state_history`, `case_assignment`, `verification_check`, `supplement_request`, `case_risk_flag`, `reject_reason`, `listing`, `listing_media`, `listing_view`, `saved_listing`, `fee_item`, `payment_order`, `payment_transaction`, `escrow_deposit`, `escrow_movement`, `treasury_reconciliation`, `complaint`, `complaint_response`, `outbox_event`, `system_setting`, `system_setting_history`, `case_code_sequence`, `case_mortgage_detail`, `case_lease_detail`, `case_inheritance_detail`, `transaction_type_compatibility` (`transaction_case`, `transaction_type_compatibility` nằm ở schema `shared`, vùng dùng chung theo `ADR-001` hệ quả 2; chủ ghi vẫn là service này) |
| `pricing-service` | .NET 10, `services/pricing/`. Không có Python ở giai đoạn 1 — **đề xuất D-05, chờ xác nhận** (bản Technical Design ghi pricing "+ Python" cho mô hình học máy) | Giá tham chiếu của một thửa đất; bảng giá đất và hệ số K theo kỳ; vùng giá trị; so sánh giá khai của hồ sơ với giá tham chiếu để `transaction-service` gắn cờ rủi ro; bản đồ giá theo vùng | Không quyết định hồ sơ có bị gắn cờ rủi ro hay không (chỉ trả về mức lệch). Không xác định nghĩa vụ thuế — số tiền thuế do Chi cục Thuế xác định. Không chứa mô hình định giá bằng học máy ở giai đoạn 1 (khối AI ngoài phạm vi) | `land_price_zone`, `land_price_table`, `k_coefficient`, `outbox_event` |
| `blockchain-service` | Go, `services-go/blockchain/`; gọi Besu bằng go-ethereum — **đề xuất D-04, chờ xác nhận** | Sổ cái và truy vết: ghi chuỗi băm bản ghi vào Local Hash Store ở Phase 1, gửi giao dịch lên mạng Besu từ Phase 2, chuyển sang NDAChain từ Phase 3, tất cả sau một interface duy nhất theo pattern Adapter/Strategy (`ADR-005`); gom cây Merkle và ghi mốc theo lô hoặc tức thời; ghi `audit_log` bất biến; phát hiện bất thường bảo mật; phục vụ truy vấn nhật ký và tra cứu mã xác minh | Không ghi dữ liệu nghiệp vụ. Không cho sửa hay xoá bản ghi nhật ký. Không chặn hành động nghiệp vụ khi mạng sổ cái gián đoạn. Không xác minh chữ ký số trên tệp (việc của `document-service`) | `audit_log`, `blockchain_anchor`, `anchor_record_link`, `transaction_hash_chain`, `outbox_event` |
| `notification-service` | Go, `services-go/notification/` | Gửi thông báo qua Zalo, SMS, Email, trong ứng dụng; mẫu thông báo theo phiên bản; chống gửi trùng; tin tức và thông báo chính thức cho công dân với luồng soạn và phát hành tách người | Không quyết định khi nào có việc xảy ra (nghe sự kiện nghiệp vụ trên Kafka; nhận tác vụ gửi trên RabbitMQ `gddd.tasks`). Không tự phát hành nội dung (phát hành là hành vi của người có quyền). Không là nơi lưu văn bản pháp lý của hồ sơ | `notification`, `news_article`, `news_article_version`, `content_publication_log`, `outbox_event` |
| `reporting-service` | .NET 10, `services/reporting/` | Truy vấn báo cáo tổng hợp trên ClickHouse; báo cáo định kỳ và hạn nộp; kết xuất Excel và PDF; kiểm soát ngưỡng kết xuất 500 bản ghi; màn hình chất lượng dữ liệu phần số liệu tổng hợp | Không là nguồn sự thật. Không chứa dữ liệu cá nhân chi tiết trong lớp tổng hợp. Không tự nạp dữ liệu: đường nạp là Debezium → Kafka → Data Lake → ETL (`ADR-004`) | `report_export_request`, `periodic_report_schedule`, `periodic_report`, `data_quality_threshold`, `outbox_event` |
| `document-service` | .NET 10, `services/document/` | Hồ sơ số: lưu tệp giấy tờ trên lưu trữ đối tượng, phiên bản tệp, băm, siêu dữ liệu; danh mục loại giấy tờ và biểu mẫu theo phiên bản; ký số PKI qua CA được công nhận và xác minh chuỗi chứng thư; dấu thời gian chống chối bỏ qua TSA theo RFC 3161; danh mục thời hạn lưu trữ và danh sách tài liệu đến hạn | Không tự tiêu huỷ tài liệu: chỉ đưa vào danh sách chờ xét. Không quyết định hồ sơ đủ hay thiếu giấy tờ (việc của `transaction-service`). Không ghi sổ cái | `case_document`, `document_type`, `document_template`, `retention_policy`, `document_template_version`, `retention_due_item`, `outbox_event` |
| `integration-gateway` | Go, `services-go/integration-gateway/` | Tám đầu nối ra hệ thống ngoài, chuyển đổi định dạng, chữ ký và xác thực lẫn nhau, thử lại có giới hạn, bộ ngắt mạch, hàng đợi lỗi đồng bộ, lịch đồng bộ, nhật ký gọi kết nối | Không chứa quy tắc nghiệp vụ. Không tự quyết cách xử lý lệch dữ liệu. Không ghi vào bảng nghiệp vụ của service khác | `integration_endpoint`, `sync_job`, `sync_error_queue`, `integration_call_log`, `integration_verbose_window`, `integration_outbox_event` (sáu bảng này đặt trong schema `land_parcel`, cấp quyền riêng cho tài khoản của `integration-gateway`; `CẦN CHỐT: T0.3-INTEGRATION-SCHEMA` ở `db/README.md`: giữ ở đó hay tách schema `integration` riêng) |

Bảng định tuyến đường dẫn API tới chín service nằm ở [đặc tả API](04-api.md) mục 1.9, và phải khớp với bảng sở hữu bảng dữ liệu ở trên: service nào sở hữu bảng thì service đó phục vụ đường dẫn của nhóm dữ liệu ấy. Hai chỗ lệch nhau là lỗi, không phải hai quan điểm.

Hai điểm mà bản chốt không nêu và tài liệu này **đề xuất** cách giải, trùng với hai `[CẦN CHỐT]` ở [đặc tả API](04-api.md) mục 1.9: nhật ký kiểm toán (`/admin/audit-logs/**`) do `blockchain-service` phục vụ, vì nó dùng chung `audit_log` với phần ghi mốc và bản chốt không nêu service nhật ký riêng; cấu hình dùng chung đặt theo cách ở mục 3.3, không dựng một service `settings` riêng.

Hai lưu ý bắt buộc về bảng dữ liệu:

1. Ba bảng của sổ cái — `transaction_hash_chain` (chuỗi băm nội bộ, lớp 1), `blockchain_anchor` (lô ghi mốc) và `anchor_record_link` (liên kết một bản ghi với lô và cây Merkle của lô) — **đã có** trong lược đồ chuẩn `../db/blockchain/migrations/` (bản gộp `../specs/schema.sql`) và [mô hình dữ liệu](03-mo-hinh-du-lieu.md). Lược đồ trong `db/` là nguồn chuẩn duy nhất về bảng và enum, chương 03 mô tả và phải khớp; chương này không định nghĩa cột và không đặt enum mới.
2. Chín bảng của các nhóm chức năng bổ sung — `data_subject_request`, `data_subject_request_action`, `personal_data_field_catalog`, `news_article`, `news_article_version`, `content_publication_log`, `document_template`, `retention_policy`, `integration_call_log` — **đã có đủ** trong lược đồ chuẩn và đã được nạp thật trên PostgreSQL, xem [kết quả kiểm thử](../specs/kiem-thu-rang-buoc.md).

**eKYC qua CCCD gắn chip NFC: bản chốt có, cần làm rõ phạm vi.** Bản chốt nêu eKYC bằng đọc chip NFC của thẻ Căn cước công dân. Điều này cần đọc cùng hai ràng buộc đã chốt khác: VNeID mức 2 là **cách đăng nhập duy nhất của công dân**, và sàn **không làm KYC riêng, không lưu ảnh giấy tờ, không lưu dữ liệu sinh trắc** (NT-2). Cách hiểu của tài liệu này: đọc chip NFC là **đường xác minh nhân thân bổ trợ tại quầy một cửa** cho người không dùng được VNeID, không phải một cách đăng nhập thứ hai trên cổng công dân, và kết quả chỉ lưu dạng "đạt hay không đạt, thời điểm, mã phiên" đúng như `ADR-011` quy định cho `vneid-connector`.

`[CẦN CHỐT]` Xác nhận phạm vi eKYC qua CCCD gắn chip NFC: đây là đường xác minh tại quầy, hay chủ đầu tư yêu cầu một luồng eKYC trên cổng công dân. Nếu là phương án thứ hai thì mâu thuẫn với ràng buộc "VNeID là cách đăng nhập duy nhất của công dân" và phải quyết dứt điểm ràng buộc nào thắng, vì hai điều này không cùng tồn tại được. Ai trả lời: chủ đầu tư.

### 3.3 Bốn nhóm chức năng bản chốt không nêu tên service — đề xuất đặt ở đâu

Bản chốt nêu chín service. Bốn nhóm chức năng trong phạm vi hợp đồng không khớp tên nào trong chín service đó. Tài liệu này **đề xuất** chỗ đặt, và cần chủ đầu tư xác nhận, vì chín service là bản chốt nên không được tự thêm service thứ mười.

| Nhóm chức năng | Đề xuất đặt ở | Lý do | Rủi ro của đề xuất |
|---|---|---|---|
| Nghĩa vụ tài chính, thanh toán, tiền đặt cọc, đối soát Kho bạc | `transaction-service` | Nghĩa vụ tài chính sinh ra từ trạng thái hồ sơ và điều kiện chuyển bước phụ thuộc trạng thái đã nộp của **cả hai bên**; tách ra thì mỗi lần chuyển bước phải hỏi service khác trong cùng một giao dịch | `transaction-service` thành service lớn nhất. Phải tách miền bên trong rõ ràng để về sau tách được ra khi có nhu cầu thật |
| Yêu cầu của chủ thể dữ liệu theo Nghị định 13/2023/NĐ-CP | `identity-service` | Danh mục trường dữ liệu cá nhân và bản ghi đồng ý đã nằm ở đây; trả lời câu hỏi "hệ thống đang lưu gì về tôi" cần đọc ngang nhiều service, nên nên đặt ở service đã biết bản đồ dữ liệu cá nhân | Làm `identity-service` mang hai loại trách nhiệm. Thời hạn 72 giờ theo khoản 5 Điều 16 và khoản 6 Điều 9 Nghị định 13/2023/NĐ-CP là thời hạn luật định, phải đếm đúng kể cả khi service bận việc xác thực |
| Tin tức và thông báo chính thức cho công dân | `notification-service` | Cùng là kênh đưa thông tin tới công dân, cùng cần nội dung theo phiên bản và mẫu | Luồng soạn và phát hành tách người là luồng nghiệp vụ, khác hẳn việc gửi thông báo tự động. Phải tách quyền rõ bên trong service |
| Cấu hình hệ thống dùng chung: thời hạn từng bước, ngưỡng kiểm soát, quy tắc tự động, lịch ngày làm việc | `transaction-service` sở hữu `system_setting` và `system_setting_history`; các service khác đọc qua endpoint cấu hình chỉ đọc, có bộ nhớ đệm Redis và vô hiệu hoá theo phiên bản | Phần lớn tham số cấu hình là tham số của hồ sơ. Những cấu hình thuộc miền khác thì để service của miền đó sở hữu: bảng giá đất và hệ số K ở `pricing-service`, danh mục hành chính ở `land-parcel-service`, biểu mẫu và thời hạn lưu trữ ở `document-service`, mẫu thông báo ở `notification-service` | Một service sở hữu bảng cấu hình mà cả hệ thống đọc là một điểm phụ thuộc. Nếu `transaction-service` gián đoạn thì các service khác phải chạy được bằng giá trị trong bộ nhớ đệm, không được dừng |

`[CẦN CHỐT]` Xác nhận bốn đề xuất trên, đặc biệt là việc **không** thêm service thứ mười cho thanh toán. Nếu chủ đầu tư muốn một service thanh toán riêng thì phải sửa bản chốt mục 3.2 và sửa lại `ADR-001`. Ai trả lời: chủ đầu tư.

### 3.4 Thay đổi so với đề xuất trước đó của tài liệu này

Phiên bản trước của chương này đề xuất **modular monolith** với 13 module và 5 đơn vị triển khai. Đó là đề xuất của đơn vị tư vấn, **trái bản chốt**, nay bị loại. Bảng dưới đây ghi lại các thay đổi để người đã đọc bản cũ biết chỗ nào đã đổi:

| Nội dung bản cũ của tài liệu này | Nay theo bản chốt | Hệ quả |
|---|---|---|
| Modular monolith, một lược đồ dùng chung, 5 đơn vị triển khai | **Microservices, 9 service nghiệp vụ** | `ADR-001` viết lại hoàn toàn. Modular monolith trở thành phương án đã loại |
| `public-api` và `admin-api` là hai BFF chứa nhiều module | Hai thực thể **API Gateway** (Kong hoặc APISIX) định tuyến tới 9 service | Danh sách trắng đường dẫn chuyển từ mã nguồn BFF sang cấu hình route của gateway. Các chương 03, 04, 06 còn nhắc `public-api`, `admin-api`, `worker` cần cập nhật |
| `worker` là một đơn vị triển khai dùng chung chạy mọi job | Mỗi service tự chạy consumer và job của miền mình | Phải có cơ chế chọn một bản chạy job theo lịch |
| `case-service`, `listing-service` tách riêng; `payment-service` tách riêng | Gộp vào **`transaction-service`** theo tên bản chốt | Đổi tên trong toàn bộ tài liệu và mã nguồn |
| `parcel-service` và `geo-service` tách riêng | Gộp vào **`land-parcel-service`** theo tên bản chốt (bản chốt gán cả phần bản đồ cho service này) | `geo-tile` vẫn là thành phần triển khai riêng, chỉ đọc |
| `audit-service` | Đổi thành **`blockchain-service`** theo tên bản chốt, nhận thêm trách nhiệm sổ cái | `ADR-005` viết lại |
| Không có `pricing-service`, không có `document-service` | Hai service này **có trong bản chốt**, phải có | Giá đất tách khỏi cấu hình chung; tệp và ký số tách khỏi hồ sơ |
| RabbitMQ, không Kafka | **Cả hai**, có ranh giới | `ADR-006` viết lại |
| Không có Data Lake, không có API Gateway, không có ứng dụng di động | **Có cả ba trong bản chốt** | Bổ sung vào kiến trúc và vào dự toán hạ tầng |

Những quyết định trước đó **không** đổi vì không trái bản chốt: PostGIS với `pg_tileserv` và MapLibre cho bản đồ (`ADR-003`, `ADR-010`), và mô hình một bản triển khai cho một tỉnh (`ADR-013`). Cơ chế lưu mật khẩu cán bộ trong cơ sở dữ liệu của sàn bằng Argon2id (`ADR-014`) **đã đổi** theo bản Technical Design: mật khẩu cán bộ do Keycloak tự host quản lý (`ADR-015`). Việc đổi ngôn ngữ tầng ứng dụng sang .NET và Go ghi ở mục 10.

### 3.5 Rà soát phân rã service theo phạm vi giai đoạn 1

Phạm vi giai đoạn 1 gồm cả năm hình thức giao dịch (chuyển nhượng, thế chấp, tặng cho, thừa kế, cho thuê) và chín nhóm chức năng còn thiếu thiết kế màn hình. Câu hỏi phải trả lời: chín service của bản chốt có đủ chỗ cho toàn bộ phạm vi đó không?

**Kết luận: đủ, không cần service thứ mười.** Chi tiết rà soát:

| Phần phạm vi | Service nhận | Ghi chú |
|---|---|---|
| Năm hình thức giao dịch thay vì một | `transaction-service` | Máy trạng thái khai báo bằng cấu hình (`ADR-009`), nên thêm hình thức giao dịch là thêm bảng chuyển trạng thái và danh mục giấy tờ, không phải thêm service. Tách một service cho mỗi hình thức sẽ nhân bản cùng một logic thời hạn, phân công và ký số ra năm chỗ |
| Một thửa đất được có nhiều hồ sơ mở theo ma trận tương thích 25 cặp | `transaction-service` và `land-parcel-service` | Ràng buộc liên hồ sơ trên cùng một thửa phải thực thi **ở cơ sở dữ liệu**. Đây là lý do hai service này dùng **chung một lược đồ PostgreSQL** — đã quyết ở D-03 ([kế hoạch thực thi](13-ke-hoach-thuc-thi.md) mục 13.2); xem phần hệ quả của `ADR-001`, nơi ghi rõ đánh đổi này |
| Quản lý bản đồ chuyển đổi địa chỉ | `land-parcel-service` | Đã sở hữu `admin_unit` và `admin_unit_mapping` |
| Nhật ký gọi kết nối | `integration-gateway` ghi; `reporting-service` và màn hình quản trị đọc | Không thêm service |
| Quản lý biểu mẫu | `document-service` | Biểu mẫu là tài liệu có phiên bản |
| Quản lý mẫu thông báo | `notification-service` | |
| Quản lý thời hạn lưu trữ | `document-service` | Quét tài liệu đến hạn là job theo lịch của service này |
| Quản lý phiên và thiết bị của cán bộ | `identity-service` | |
| Trang tra cứu mã xác minh cho công dân | `blockchain-service`, qua `api-gateway-public` | **Ngoại lệ cần ghi rõ**: đây là lần duy nhất đường công khai chạm tới `blockchain-service`. Chỉ mở đúng một endpoint chỉ đọc, chỉ trả trạng thái ghi mốc, không trả nội dung hồ sơ; danh sách trắng route ở mục 2.1 phải nêu đúng endpoint này và không nêu gì thêm. Yêu cầu bảo mật ở [bảo mật](09-bao-mat.md) mục 9.11 |
| Màn hình chất lượng dữ liệu | `reporting-service` (số liệu tổng hợp), `integration-gateway` và `land-parcel-service` (danh sách bản ghi lệch) | |
| Báo cáo định kỳ | `reporting-service` | Đếm hạn nộp là job theo lịch của service này |
| Xử lý yêu cầu của chủ thể dữ liệu | `identity-service` | Xem mục 3.3 và rủi ro đã nêu ở đó |
| Chuyên trang tin tức và thông báo chính thức | `notification-service` | Xem mục 3.3 và rủi ro đã nêu ở đó |
| Ba khối AI (định giá, xác thực hồ sơ, gợi ý tìm kiếm) | Không service nào ở giai đoạn 1 | Ngoài phạm vi giai đoạn 1; trên giao diện chỉ là khối trạng thái đang phát triển, không có số và không thao tác được (xem [design system](08-design-system.md) mục 8.7a). Không dựng service, không dựng endpoint, không dựng bảng cho ba khối này |

---

## 4. Quyết định kiến trúc (ADR)

Mỗi ADR nêu bối cảnh, quyết định, phương án đã loại, hệ quả. ADR là bản ghi quyết định, không phải hướng dẫn; khi đổi quyết định thì thêm ADR mới, không sửa ADR cũ.

### ADR-001 — Microservices với chín service theo bản chốt của chủ đầu tư

**Bối cảnh.** Tài liệu phân tích xây dựng Sàn giao dịch Đất đai cấp Tỉnh — bản đã chốt của chủ đầu tư — quy định kiến trúc microservices với chín service có tên cụ thể (mục 3.2) và bảy tầng công nghệ (mục 3.1). Phiên bản trước của chương này đề xuất modular monolith với 5 đơn vị triển khai; đó là đề xuất của đơn vị tư vấn, không phải quyết định của chủ đầu tư, và nó trái bản chốt. ADR này hoàn nguyên theo bản chốt.

Các yếu tố đã biết và vẫn đúng: nghiệp vụ có giao dịch chặt (duyệt hồ sơ phải đồng thời ghi kết quả kiểm Điều 55, ghi nhật ký kiểm toán và phát sự kiện); một thửa đất được có nhiều hồ sơ mở theo ma trận tương thích 25 cặp, phải thực thi ở cơ sở dữ liệu; lưu lượng cổng quản trị thấp (dưới trăm cán bộ đồng thời). Những yếu tố này không bác bỏ quyết định của chủ đầu tư, nhưng chúng quyết định cách hiện thực và được ghi vào phần hệ quả.

**Quyết định (bản chốt).** Kiến trúc **microservices**, chín service nghiệp vụ: `identity-service`, `land-parcel-service`, `transaction-service`, `pricing-service`, `blockchain-service`, `notification-service`, `reporting-service`, `document-service`, `integration-gateway`. Mỗi service là một đơn vị triển khai riêng trên Kubernetes, có vòng đời phát hành riêng, đứng sau tầng API Gateway (Kong hoặc Apache APISIX). Tầng ứng dụng, **theo bản Technical Design** (xác nhận 10/12/2026, [kế hoạch thực thi](13-ke-hoach-thuc-thi.md) mục 13.1 và 13.3): sáu service `identity-service`, `land-parcel-service`, `transaction-service`, `pricing-service`, `reporting-service`, `document-service` viết bằng .NET 10 (C# 14, NativeAOT, EF Core 10, CQRS); ba service `blockchain-service`, `notification-service`, `integration-gateway` viết bằng Go. Gọi đồng bộ giữa service bằng gRPC (`ADR-006`). Bảng gán ngôn ngữ ở mục 3.2.

**Phương án đã loại.**
- *Modular monolith: một mã nguồn, một lược đồ, 5 đơn vị triển khai* — **loại.** Đây là phương án tài liệu này từng đề xuất, nay bị loại vì trái bản chốt của chủ đầu tư. Ghi nhận để đối chiếu: phương án này rẻ hơn về vận hành và giữ được giao dịch cơ sở dữ liệu cho mọi thao tác, nhưng nó không cho phép phát hành từng miền độc lập, và nó gộp những miền mà bản chốt yêu cầu tách (giá đất, tài liệu và ký số, sổ cái).
- *Monolith một khối, không ranh giới module* — loại vì không tách được phần chịu tải công khai khỏi phần xử lý hồ sơ, và không đáp ứng bất kỳ cách đóng gói nào trong bản chốt.
- *Microservices với mỗi service một cơ sở dữ liệu riêng hoàn toàn* — loại ở giai đoạn 1 vì ràng buộc liên hồ sơ trên cùng một thửa đất (ma trận tương thích 25 cặp) phải thực thi bằng ràng buộc cơ sở dữ liệu. Cách tách dữ liệu thực tế nằm ở phần hệ quả dưới đây.

**Hệ quả.**

1. **Tách lược đồ, không tách cụm.** Một cụm PostgreSQL (HA bằng Patroni + PgBouncer theo bản chốt), mỗi service một lược đồ riêng và một tài khoản cơ sở dữ liệu riêng. Bản Technical Design quy định database-per-service; quyết định D-03 ([kế hoạch thực thi](13-ke-hoach-thuc-thi.md) mục 13.2, ngày 10/12/2026) giữ database-per-service cho mọi service trừ ngoại lệ ở hệ quả 2. Mỗi lược đồ có thư mục di chuyển riêng `db/<schema>/migrations/` (task `T0.3`). Service chỉ được `SELECT`, `INSERT`, `UPDATE` trên lược đồ của mình; dữ liệu của service khác đọc qua gRPC hoặc qua sự kiện, không đọc trực tiếp bảng. `[CẦN CHỐT]` "Database-per-service" của bản Technical Design hiểu là mỗi service một lược đồ trong cùng cụm (như đề xuất ở đây) hay mỗi service một cơ sở dữ liệu vật lý riêng. Ai trả lời: chủ đầu tư.
2. **Một ngoại lệ có chủ ý — đã quyết ở D-03.** Quyết định D-03 ([kế hoạch thực thi](13-ke-hoach-thuc-thi.md) mục 13.2, ngày 10/12/2026): theo ADR này, không theo database-per-service tuyệt đối của bản Technical Design cho cặp service dưới đây. `transaction-service` và `land-parcel-service` dùng **chung một vùng lược đồ** cho các bảng mà ma trận tương thích 25 cặp phải ràng buộc, vì quyết định nghiệp vụ (QĐ-5) đòi ràng buộc này thực thi ở cơ sở dữ liệu, không ở tầng ứng dụng. Đây là đánh đổi: hai service mất khả năng đổi lược đồ độc lập với nhau, và mọi di chuyển lược đồ chạm vùng chung phải phát hành đồng thời. Đổi lại, không có trạng thái "hai hồ sơ xung đột cùng được mở" nào lọt qua được. Ngoại lệ này phải được ghi trong kiểm thử: có bài kiểm thử chứng minh ràng buộc nằm ở cơ sở dữ liệu chứ không ở mã nguồn.
3. **Không saga cho đường duyệt hồ sơ.** Việc duyệt hồ sơ vẫn là một giao dịch cơ sở dữ liệu trong `transaction-service`: kiểm quyền, kiểm điều kiện vào, ghi hồ sơ, ghi lịch sử trạng thái, ghi `outbox_event`. Những việc ra ngoài service — ghi sổ cái, gửi thông báo, gọi hệ thống ngoài — là **bất đồng bộ qua hàng đợi**, theo mẫu transactional outbox (`ADR-006`), không nằm trong đường phản hồi của thao tác duyệt.
4. **Chi phí vận hành tăng, phải nhận.** Chín service cộng hai gateway cộng Kafka cộng Data Lake cộng mạng Besu là nhiều thành phần phải giám sát, vá lỗi và sao lưu hơn hẳn phương án monolith. Bộ giám sát bắt buộc theo bản chốt: Prometheus, Grafana, Loki hoặc ELK, Jaeger hoặc OpenTelemetry. Chỉ tiêu giám sát ở [phi chức năng](10-phi-chuc-nang.md) mục 10.6.
5. **Mã nguồn vẫn là một monorepo.** Chín service nằm trong một kho mã nguồn, dùng chung hợp đồng trong `contracts/` (`.proto`, schema sự kiện, OpenAPI, Solidity) và thư viện hạ tầng chung trong `libs/dotnet/` và `libs/go/`, nhưng build và phát hành riêng. Lý do giữ một kho: `ADR-013` yêu cầu một mã nguồn dùng chung cho mọi bản triển khai của mọi tỉnh. Cấu trúc ở mục 7.
6. **Gọi chéo service phải khai báo.** Mọi lời gọi đồng bộ giữa hai service đi qua client gRPC sinh từ `contracts/proto/`; mọi sự kiện có schema trong `contracts/events/`; cấm gọi bằng đường dẫn tự viết. Kiểm bằng kiểm tra tĩnh trong CI.

### ADR-002 — Đồng bộ iLIS: pull theo lịch là bắt buộc, push theo sự kiện là tăng cường

**Bối cảnh.** VNPT iLIS là hệ thống của bên thứ ba, sàn không kiểm soát. Màn hình Tích hợp hệ thống đã chốt lịch: đồng bộ toàn bộ 02:00 hằng ngày, đồng bộ thay đổi mỗi 2 giờ. Dữ liệu địa chính thay đổi chậm nhưng văn bản ngăn chặn thì không được chậm: một quyết định kê biên đến muộn có thể làm hồ sơ đã sang bước công chứng.

**Quyết định.** Kiến trúc kép.
1. `ilis-connector` chạy hai loại job: `ilis_full` (02:00) và `ilis_delta` (mỗi 2 giờ), ghi vào `sync_job`, lệch dữ liệu đẩy vào `sync_error_queue`.
2. Bổ sung đường đọc theo yêu cầu (`read-through`): khi hồ sơ chuyển sang bước xác thực pháp lý và trước mỗi lần chuyển bước từ bước 5 trở lên, `transaction-service` gọi `ilis-connector` đọc trực tiếp thửa đất và danh sách ngăn chặn, không dùng bản sao cũ. Kết quả ghi vào `verification_check.source_snapshot`.
3. Nếu iLIS cung cấp webhook thì bật, nhưng không thiết kế phụ thuộc vào nó. `[CẦN CHỐT]` VNPT iLIS có cung cấp webhook hoặc hàng đợi thay đổi không, hay chỉ có API đọc? Ai trả lời: VNPT và Văn phòng Đăng ký đất đai TP Cần Thơ.

**Phương án đã loại.**
- *Chỉ pull theo lịch*: loại vì khoảng trễ tối đa 2 giờ là không chấp nhận được ở bước xác thực và bước công chứng.
- *Chỉ đọc trực tiếp iLIS, không giữ bản sao*: loại vì cổng công dân phải tra cứu không cần đăng nhập, bản đồ phải vẽ được hàng nghìn thửa trong một khung nhìn, và iLIS không chịu được tải đó. Ngoài ra sàn phải hoạt động được khi iLIS gián đoạn.

**Hệ quả.** Có hai đường dữ liệu nên phải phân biệt rõ trong lược đồ: `land_parcel.synced_at` (bản sao theo lịch) và `verification_check.checked_at` (đọc trực tiếp tại thời điểm quyết định). Khi hai đường lệch nhau, `land_parcel.sync_status` chuyển `mismatched_*` và `land_parcel.trade_status` chuyển `locked`.

### ADR-003 — PostgreSQL 16 + PostGIS cho cả dữ liệu nghiệp vụ và dữ liệu không gian

**Bối cảnh.** Cần truy vấn trộn nghiệp vụ và không gian trong một câu, ví dụ "các tin rao bán đã xác thực, đất ở, dưới 3 tỷ, nằm trong khung nhìn bản đồ, không thuộc lớp quy hoạch thu hồi". Đội đã có năng lực PostgreSQL.

**Quyết định.** Một cụm PostgreSQL 16 với extension `postgis` 3.4 và `pgcrypto`. Hình học thửa đất lưu trong `parcel_geometry.geom` kiểu `geometry(MultiPolygon, 4326)`, có thêm `geom_3405` (VN-2000 múi 3 độ, EPSG:3405) để tính diện tích và khoảng cách. `[CẦN CHỐT]` Hệ quy chiếu và kinh tuyến trục mà dữ liệu địa chính Cần Thơ, Sóc Trăng, Hậu Giang cũ đang dùng sau hợp nhất ba cơ sở dữ liệu nguồn — nếu khác nhau thì phải chuẩn hoá khi nhập. Ai trả lời: Văn phòng Đăng ký đất đai TP Cần Thơ và VNPT.

**Phương án đã loại.**
- *Tách cơ sở dữ liệu không gian riêng (ví dụ chỉ GeoServer đọc shapefile)*: loại vì mất khả năng join với dữ liệu nghiệp vụ, và phải tự đồng bộ hai nguồn.
- *MongoDB cho nghiệp vụ, PostGIS cho không gian*: loại vì nghiệp vụ hồ sơ cần giao dịch nhiều bảng và ràng buộc khoá ngoài.

**Hệ quả.** Phải chú ý tải đọc nặng từ bản đồ. Giảm thiểu bằng `geo-tile` đọc trên replica, chỉ mục GiST, và bảng tổng hợp cho mức thu nhỏ (xem mục 8.3 chương 03).

### ADR-004 — ClickHouse riêng cho báo cáo, nạp bằng CDC Debezium qua Kafka và Data Lake

**Bối cảnh.** Màn hình Báo cáo và thống kê cần tổng hợp theo kỳ, theo 103 phường xã, theo 28 khu vực đăng ký, theo địa bàn trước sắp xếp đơn vị hành chính, kèm xu hướng 12 tháng. Chạy các truy vấn này trên PostgreSQL nghiệp vụ sẽ cạnh tranh tài nguyên với luồng xử lý hồ sơ.

**Quyết định (bản chốt mục 3.1).** ClickHouse là nơi phục vụ báo cáo (OLAP). Đường nạp theo bản chốt gồm bốn chặng: **Debezium** đọc WAL của PostgreSQL, đẩy sang **Apache Kafka**, từ Kafka ghi vào **Data Lake** (Hadoop hoặc MinIO), rồi **ETL bằng Spark hoặc dbt** từ Data Lake sang ClickHouse. Bảng ClickHouse dùng `ReplacingMergeTree` theo khoá nghiệp vụ, phân vùng theo tháng (đề xuất của tài liệu này, bản chốt không nêu cách tổ chức bảng).

Phiên bản trước của chương này ghi CDC đẩy qua RabbitMQ; đó là đề xuất trái bản chốt, nay sửa thành Kafka. Chương [mô hình dữ liệu](03-mo-hinh-du-lieu.md) đã sửa theo ADR này (không còn exchange CDC trên RabbitMQ).

**Phương án đã loại.**
- *Chạy báo cáo thẳng trên replica PostgreSQL*: loại vì truy vấn gom nhóm 12 tháng trên hàng triệu bản ghi với lọc nhiều chiều cho độ trễ không ổn định; nhưng vẫn giữ replica cho báo cáo chi tiết theo hồ sơ.
- *Đẩy dữ liệu bằng job SQL theo lịch*: loại vì mất bản ghi khi job lỗi và không có độ trễ thấp cho màn hình Tổng quan.
- *Nạp thẳng từ Kafka vào ClickHouse, không qua Data Lake*: loại vì bản chốt có tầng Data Lake, và vì Data Lake là nơi giữ dữ liệu thô để dựng lại ClickHouse khi đổi cách tổng hợp. Nếu chủ đầu tư bỏ Data Lake khỏi phạm vi giai đoạn 1 thì phương án này quay lại.

**Hệ quả.** Thêm ba thành phần phải vận hành (Kafka, Data Lake, công cụ ETL) so với một thành phần ở phương án cũ. Số liệu trên màn hình báo cáo là số gần thực thời và phải ghi rõ mốc "tổng hợp lúc" trên giao diện.

`[CẦN CHỐT]` Độ trễ cho phép từ lúc dữ liệu thay đổi ở PostgreSQL đến lúc hiện trên màn hình báo cáo. Đường nạp bốn chặng có độ trễ cao hơn hẳn đường nạp một chặng, nên đây là chỉ tiêu phải chốt trước khi thiết kế chu kỳ ETL. Ai trả lời: Sở Nông nghiệp và Môi trường.

`[CẦN CHỐT]` Chọn Hadoop hay MinIO cho Data Lake, và chọn Spark hay dbt cho ETL. Bản chốt nêu hai lựa chọn mỗi bên, chưa chọn. Ai trả lời: chủ đầu tư.

### ADR-005 — Sổ cái: mạng Hyperledger Besu riêng của thành phố, theo lộ trình hybrid hai pha

**Bối cảnh.** Nguyên tắc NT-4 buộc ghi mốc mọi thao tác duyệt, từ chối, sửa dữ liệu pháp lý, và không có cấu hình tắt. Bản chốt của chủ đầu tư (mục 4.5 và 4.6) quy định dựng **mạng Hyperledger Besu riêng cấp tỉnh**, theo lộ trình hybrid hai pha, với đường di trú sang NDAChain về sau. Bản chốt viết cho một tỉnh; với bản triển khai này, cấp tương ứng là **thành phố Cần Thơ, thành phố trực thuộc trung ương**, nên chương này dùng cách gọi "cấp thành phố".

Phiên bản trước của chương này kết luận "không dùng Hyperledger Besu, chỉ ghi mốc NDAChain". Kết luận đó do đơn vị tư vấn tự đưa ra, ghi đè mục 4.5 và 4.6 của bản chốt, và chủ đầu tư đã xác nhận lại bản chốt. ADR này hoàn nguyên theo bản chốt.

**Quyết định (bản chốt mục 4.5 và 4.6).** Dựng mạng Hyperledger Besu riêng cấp thành phố làm sổ cái, theo lộ trình hybrid hai pha dưới đây. `blockchain-service` thiết kế theo pattern **Adapter/Strategy**: một interface sổ cái duy nhất, nhiều cài đặt thay nhau được (Local Hash Store, Besu, NDAChain), đổi cài đặt bằng cấu hình và **không service nào khác phải sửa mã**.

| Pha | Mốc thời gian theo bản chốt | Nội dung |
|---|---|---|
| Phase 1 | Tháng 1–6 | **Local Hash Store** làm sổ cái: bảng `transaction_hash_chain` trong PostgreSQL, mỗi bản ghi chứa hash của bản ghi trước, cộng nhật ký ghi trước (WAL) và job kiểm toàn vẹn theo lịch. Ký số PKI qua CA được công nhận và dấu thời gian qua **TSA theo RFC 3161**. Song song dựng **Besu testnet 4 node** để các cơ quan làm quen và đào tạo vận hành |
| Phase 2a | Tháng 7–9 | Besu lên môi trường vận hành. **Ghi kép (dual-write)**: Local Hash Store là sổ cái chính, Besu là sổ cái phụ. Kiểm chứng tính đúng đắn bằng đối chiếu hai bên |
| Phase 2b | Tháng 10–12 | **Chuyển đổi (cutover)**: Besu thành sổ cái chính, Local Hash Store thành sổ cái dự phòng. Từ mốc này mới có decentralized trust thật giữa các cơ quan |
| Phase 3 trở đi | Sau giai đoạn 1 | Di trú Besu sang NDAChain: deploy lại smart contract (đổi địa chỉ hợp đồng, đổi cấu hình gas), xuất cây Merkle từ Besu rồi verify và replay lên NDAChain, tầng ứng dụng chỉ đổi RPC endpoint và chain ID. Besu giữ lại làm **archive node** lưu lịch sử |

Chú thích thuật ngữ: chương này gọi các pha theo đúng tên trong bản chốt là Phase 1, Phase 2a, Phase 2b, Phase 3; chương [bảo mật](09-bao-mat.md) mục 9.6 gọi cùng các pha đó là Pha 1, Pha 2a, Pha 2b, Pha 3, và chia sổ cái thành ba lớp. Hai cách gọi chỉ cùng một lộ trình.

**Vì sao Besu, theo bản chốt mục 4.6.** NDAChain dùng kiến trúc **EVM-compatible**, smart contract Solidity, JSON-RPC chuẩn Ethereum. Trong bốn nền tảng được bản chốt đánh giá, chỉ Besu chia sẻ cùng ngăn xếp công nghệ với NDAChain, nên smart contract viết cho Besu deploy lại lên NDAChain với thay đổi tối thiểu. Bản chốt gọi đây là **điều kiện tiên quyết chiến lược để thành phố không phải đầu tư lại toàn bộ khi NDAChain mở rộng đến cấp tỉnh**.

**Phương án đã loại.**

- *Hyperledger Fabric*: loại vì Chaincode viết bằng Go, không tương thích EVM, nên smart contract phải viết lại từ đầu khi di trú sang NDAChain; thêm nữa IBM Blockchain Platform ngừng hỗ trợ từ tháng 4/2023.
- *R3 Corda*: loại vì mô hình UTXO và ngôn ngữ Kotlin không tái sử dụng được cho NDAChain, phí giấy phép cao nhất trong bốn nền tảng, và không có tiền lệ áp dụng cho đất đai ở châu Á.
- *ConsenSys Quorum*: loại vì ConsenSys đã chuyển trọng tâm sang Linea, và Azure Blockchain Service ngừng từ tháng 9/2021.
- *Chỉ dùng chuỗi băm nội bộ, không có mạng phân tán*: loại vì hai lý do. Thứ nhất, một bảng băm nối chuỗi nằm trong cơ sở dữ liệu do một đơn vị vận hành thì **không có decentralized trust**: tính bất biến phụ thuộc vào chính đơn vị giữ cơ sở dữ liệu, nên không chứng minh được với một cơ quan khác hay với toà rằng bản ghi chưa bị thay. Thứ hai, phương án này không tạo được đường di trú EVM sang NDAChain: không có smart contract nào để deploy lại, nên khi NDAChain mở rộng đến cấp tỉnh thì phải làm lại từ đầu. Chuỗi băm nội bộ vẫn được dùng, nhưng là **Local Hash Store ở Phase 1 và sổ cái dự phòng từ Phase 2b**, không phải phương án cuối.

**Topology mạng Besu cấp thành phố (bản chốt mục 4.5).** 4 validator + 1 boot node, đồng thuận **IBFT 2.0**.

| Node | Cơ quan vận hành | Vai trò |
|---|---|---|
| Validator 1 | Sở Nông nghiệp và Môi trường | Validator + RPC endpoint cho sàn |
| Validator 2 | Văn phòng Đăng ký đất đai | Validator + đồng bộ sổ địa chính |
| Validator 3 | UBND thành phố Cần Thơ (Văn phòng điện tử) | Validator + kiểm soát chính sách |
| Validator 4 | Chi cục Thuế | Validator + xác thực nghĩa vụ tài chính |
| Boot node | Đơn vị vận hành sàn | Discovery, giám sát, **không tham gia đồng thuận** |

Cấu hình tối thiểu mỗi validator theo bản chốt: **4 vCPU, 16 GB RAM, 500 GB SSD, Ubuntu 22.04, Besu v24.x**. Với 4 validator, IBFT 2.0 cần ít nhất **3 node online** để đạt đồng thuận, tức **chịu lỗi 1 node**. Chỉ tiêu sẵn sàng và vận hành node ở [phi chức năng](10-phi-chuc-nang.md) mục 10.3 và 10.6.

`[CẦN CHỐT]` Bản chốt viết tên cơ quan trước khi sắp xếp đơn vị hành chính (Sở Tài nguyên và Môi trường, UBND tỉnh, Cục Thuế tỉnh). Bảng trên đã cập nhật theo bộ máy hiện tại, cần chủ đầu tư xác nhận đúng bốn cơ quan vận hành validator theo bộ máy mới, và xác nhận từng cơ quan có đội kỹ thuật vận hành node hay thuê ngoài. Ai trả lời: chủ đầu tư, Sở Nông nghiệp và Môi trường TP Cần Thơ.

**Chính sách ghi mốc, áp cho sổ cái của pha đang chạy.** Hai lớp, không đổi theo pha:

- *Lớp lô*: mỗi 10 phút (`anchor_batch_interval_seconds = 600` trong `system_setting`; **đề xuất D-06, chờ xác nhận** — bản Technical Design ghi chu kỳ mỗi 100 khối, xem [kế hoạch thực thi](13-ke-hoach-thuc-thi.md) mục 13.2), `blockchain-service` gom các bản ghi chưa ghi mốc thành cây Merkle, ghi một giao dịch chứa Merkle root lên sổ cái, lưu `blockchain_anchor` kèm `merkle_root`, `event_count`, `tx_hash`, `block_number`, `chain_id`, và lưu bằng chứng thuộc lô của từng bản ghi vào `anchor_record_link` (`leaf_index`, `merkle_proof`, `hash_chain_seq`). Cách tổ chức cột và ràng buộc của ba bảng này là của [mô hình dữ liệu](03-mo-hinh-du-lieu.md) và lược đồ chuẩn `../db/blockchain/migrations/`, không của chương này.
- *Phân biệt sổ cái theo pha ở mức dữ liệu*: cột `blockchain_anchor.network` nhận giá trị `local_hash_chain`, `besu` hoặc `ndachain`; cột `anchor_role` nhận `primary`, `secondary` hoặc `archive`. Hai cột này là chỗ thể hiện lộ trình hybrid trong dữ liệu: ở Phase 2a, mỗi lô có một bản ghi `primary` trên chuỗi băm nội bộ và một bản ghi `secondary` trên Besu, cùng `anchor_group_id`; kết quả đối chiếu hai bên ghi vào `cross_check_status`. Ở Phase 2b, vai trò đảo lại. Không được suy ra sổ cái đang dùng từ cấu hình ứng dụng: mỗi bản ghi tự nói nó thuộc sổ cái nào.
- *Lớp tức thời*: các loại sự kiện trong danh sách `anchor_immediate` ghi riêng một giao dịch, không chờ lô. Hai giá trị `batch` và `immediate` là enum `anchor_mode`; danh sách đóng các loại bản ghi được ghi lên sổ cái là enum `ledger_record_type`. Cả hai enum lấy từ lược đồ chuẩn `../db/blockchain/migrations/` và [mô hình dữ liệu](03-mo-hinh-du-lieu.md); chương này không thêm giá trị nào.
- Ghi mốc là bất đồng bộ và có thử lại; hành động nghiệp vụ **không chờ** ghi mốc thành công. Khi mạng sổ cái gián đoạn thì `blockchain_anchor.status` ở `pending`, hàng đợi tiếp tục, và màn hình Tích hợp hệ thống báo tồn.

**Bốn rủi ro bản chốt đã nêu, phải giữ trong kế hoạch.**

| Rủi ro | Nội dung theo bản chốt | Việc phải làm |
|---|---|---|
| Vận hành | Mỗi cơ quan vận hành validator cần đội kỹ thuật hoặc hợp đồng thuê ngoài; mỗi validator cần quản lý khoá, nâng cấp phiên bản, giám sát | Quy chế vận hành chung, phân công đầu mối kỹ thuật ở từng cơ quan, chỉ tiêu giám sát node ở [phi chức năng](10-phi-chuc-nang.md) mục 10.6 |
| Chi phí | 4–5 máy ảo, mỗi node khoảng 100–200 USD/tháng nếu dùng hạ tầng cho thuê, tổng hạ tầng sổ cái khoảng **500–1.000 USD/tháng, chưa tính nhân sự** | Đưa vào dự toán hạ tầng, xem [phi chức năng](10-phi-chuc-nang.md) mục 10.2 |
| Hành chính | Cần văn bản chỉ đạo của UBND để các cơ quan tham gia vận hành node, và cần ban hành quy chế vận hành chung | Việc hành chính, không phải việc kỹ thuật; phải có trước mốc Phase 2a |
| Hội tụ với hạ tầng quốc gia | Khi NDAChain sẵn sàng, Bộ Công an có thể yêu cầu dùng NDAChain theo Chỉ thị 05/CT-TTg. Mạng riêng lúc đó phải **hội tụ**, không tồn tại song song | Đường di trú Phase 3 ở bảng lộ trình trên; pattern Adapter/Strategy là điều kiện để làm được việc đó mà không viết lại nghiệp vụ |

**Chain ID, mốc EVM và quy trình vận hành sổ cái** — đề xuất của tài liệu (task T5.4), không phải bản chốt. Chain ID của mạng Besu thành phố chưa chốt (`[CẦN CHỐT]` `CC-215`); đề xuất: một số chưa có trong danh sách chain ID công khai, khác chain ID mạng thử `92612`, không đổi trong suốt đời mạng. Genesis bật ít nhất London, hợp đồng biên dịch `evmVersion` London cho tới khi biết mốc EVM của NDAChain (`CC-10`); chi tiết ở [bảo mật](09-bao-mat.md) mục 9.6 "Hợp đồng ghi mốc trên lớp chuỗi khối". Quy trình cutover, di trú NDAChain, thay khoá ký và khôi phục mạng ở `docs/runbooks/` ([cutover](runbooks/cutover-besu.md), [di trú NDAChain](runbooks/di-tru-ndachain.md), [khoá ghi mốc](runbooks/khoa-ghi-moc.md)).

**Thư viện phía service.** `blockchain-service` viết bằng Go theo bản Technical Design. Adapter Besu dùng go-ethereum — **đề xuất D-04, chờ xác nhận**: bản Technical Design mục 2.3 ghi `BesuAdapter` dùng Web3j (thư viện Java), trong khi mục 1.3 cùng văn bản ghi go-ethereum và service viết bằng Go. Smart contract Solidity đặt ở `contracts/solidity/`.

**Hệ quả.** Phải cài thư viện Merkle và lưu bằng chứng Merkle; phải có công cụ kiểm chứng độc lập cho kiểm toán. Thời điểm ghi mốc trễ tối đa 10 phút với sự kiện thường, cần nói rõ với đơn vị kiểm toán. Phải viết và kiểm thử smart contract Solidity, một năng lực mà đội phát triển chưa có — đây là rủi ro nhân sự phải nêu trong kế hoạch. Giao diện hiển thị cho công dân và cán bộ phải nói đúng tên sổ cái đang dùng theo pha, không hiển thị tên sổ cái của pha chưa tới.

### ADR-006 — Giao tiếp giữa service: gRPC cho gọi đồng bộ, Apache Kafka cho sự kiện và CDC, RabbitMQ cho tác vụ nền

**Bối cảnh.** Bản chốt (mục 3.1) nêu tầng Integration gồm **RabbitMQ và Apache Kafka**, và nêu CDC bằng Debezium đẩy sang Kafka. Bản Technical Design (xác nhận 10/12/2026, xem [kế hoạch thực thi](13-ke-hoach-thuc-thi.md) mục 13.1 và 13.3) cụ thể hoá thêm ba điểm: gọi đồng bộ giữa service bằng **gRPC** với tệp `.proto` dùng chung; **Kafka 3.7** mang sự kiện nghiệp vụ và CDC; **RabbitMQ** mang tác vụ nền và gửi thông báo. Phiên bản đầu của chương này ghi "RabbitMQ, không dùng Kafka"; phiên bản sau đặt sự kiện nghiệp vụ trên RabbitMQ và chỉ dùng Kafka cho CDC. Cả hai đều trái bản Technical Design, nay sửa.

Nhu cầu thực tế trong hệ thống có ba loại:
- **Hỏi đáp đồng bộ** trong lúc xử lý một yêu cầu: `transaction-service` cần dữ liệu thửa đất, giá tham chiếu, liên kết giấy tờ, phạm vi dữ liệu của cán bộ ngay trong đường phản hồi.
- **Sự kiện nghiệp vụ và luồng dữ liệu**: một thay đổi có nhiều bên đọc (ghi mốc sổ cái, báo cáo, chỉ mục tìm kiếm), cần giữ lại để phát lại; CDC từ PostgreSQL sang Data Lake rồi ClickHouse.
- **Tác vụ**: có đúng một bên nhận, có thể thất bại và cần người xử lý thủ công — gửi thông báo cho công dân, lệnh đồng bộ iLIS, đối soát Kho bạc, nhắc SLA.

**Quyết định (theo bản Technical Design; phân định chi tiết là đề xuất của tài liệu này).**

| Hạ tầng | Dùng cho | Không dùng cho |
|---|---|---|
| **gRPC** — theo bản Technical Design | Gọi đồng bộ giữa hai service khi bên gọi cần câu trả lời để xử lý tiếp: tra thửa, giá tham chiếu, liên kết giấy tờ, kiểm phạm vi dữ liệu, và `AnchorService` theo bản Technical Design mục 9.4. Tệp `.proto` dùng chung ở `contracts/proto/` (task `T0.5`), kiểm bằng `buf lint` và `buf breaking` trong CI | Không dùng để gây hiệu ứng phụ ra ngoài service trong giao dịch duyệt hồ sơ (gửi thông báo, gọi hệ thống ngoài). Không gọi từ trình duyệt: đường từ ngoài vào là HTTP qua API Gateway |
| **Apache Kafka 3.7** — theo bản Technical Design | Sự kiện nghiệp vụ giữa các service, phát qua outbox; CDC: Debezium đọc WAL PostgreSQL ghi vào Kafka; từ Kafka ghi vào Data Lake; luồng dữ liệu phục vụ phân tích và ETL sang ClickHouse | Không dùng cho tác vụ cần dead letter và xử lý thủ công từng bản ghi |
| **RabbitMQ** — theo bản Technical Design | Tác vụ nền và gửi thông báo: thông báo Zalo, SMS, Email, trong ứng dụng; lệnh đồng bộ; đối soát; nhắc SLA. Dead letter cho tác vụ lỗi | Không dùng cho CDC. Không dùng làm nơi lưu lịch sử sự kiện dài hạn |

Quy tắc phân định, **đề xuất của tài liệu này**, dùng khi không rõ chọn đường nào: **nếu bên gọi cần câu trả lời ngay để làm tiếp, thì đó là gọi đồng bộ, đi gRPC. Nếu một thay đổi dữ liệu có nhiều bên đọc và cần giữ lại để phát lại, thì đó là sự kiện, đi Kafka. Nếu một thông điệp có đúng một bên phải làm một việc và việc đó có thể thất bại cần người xử lý, thì đó là tác vụ, đi RabbitMQ.** Danh sách sự kiện cụ thể, topic, khoá phân vùng, hàng đợi và dead letter là hợp đồng ở `contracts/events/` (task `T0.4`), không định nghĩa ở chương này.

Ranh giới bắt buộc với ghi mốc sổ cái (ràng buộc NT-4 và `ADR-005`): thao tác duyệt, từ chối, sửa dữ liệu pháp lý ghi `outbox_event` trong cùng giao dịch nghiệp vụ, rồi sự kiện đi Kafka tới `blockchain-service`. Thao tác duyệt **không chờ** một lời gọi gRPC tới `AnchorService` thành công; nếu sổ cái hoặc `blockchain-service` không khả dụng thì bản ghi nằm chờ, nghiệp vụ vẫn chạy. Phương thức nào của `AnchorService` gọi đồng bộ (ví dụ tra trạng thái ghi mốc) do `contracts/proto/` định nghĩa.

Chi tiết Kafka và RabbitMQ (đề xuất, hợp đồng ở `contracts/events/catalog.yaml` và `rabbitmq.yaml`): sự kiện nghiệp vụ đi topic `gddd.domain.<tiền tố>`, tiêu thụ lỗi quá số lần thử thì sang dead letter topic `gddd.domain.dlt.<service>`; RabbitMQ (bản 4.1, hàng đợi quorum) chỉ còn exchange tác vụ `gddd.tasks` (gửi thông báo) và dead letter exchange `gddd.dlx`; mỗi hàng đợi khai delivery_limit theo `rabbitmq.yaml` (5 lần giao lại rồi sang dead letter, khớp QT-E2). Tác vụ đồng bộ với hệ thống ngoài lỗi thì `integration-gateway` ghi vào `sync_error_queue` để hiện trên màn hình Tích hợp hệ thống; ai đọc hàng đợi dead letter của RabbitMQ là `[CẦN CHỐT]` EV-05 ([API](04-api.md) mục 4.2 QT-E2). Mẫu **transactional outbox** giữ nguyên và là bắt buộc: service ghi `outbox_event` trong cùng giao dịch nghiệp vụ, rồi một job của chính service đó đọc và publish. Mẫu này cần cho cả Kafka và RabbitMQ, vì cả hai đều nằm ngoài giao dịch cơ sở dữ liệu.

**Phương án đã loại.**
- *Chỉ RabbitMQ, không Kafka*: loại vì trái bản chốt và bản Technical Design, và vì CDC qua RabbitMQ mất khả năng phát lại dòng thay đổi để dựng lại Data Lake và ClickHouse.
- *Chỉ Kafka, bỏ RabbitMQ*: loại vì trái bản chốt và bản Technical Design, và vì Kafka không có dead letter theo từng thông điệp với giao diện cho cán bộ xử lý thủ công — đó là yêu cầu của màn hình Tích hợp hệ thống.
- *Gọi đồng bộ cho mọi việc giữa các service*: loại vì gửi Zalo hoặc ghi mốc sổ cái chậm sẽ kéo theo thời gian phản hồi của thao tác duyệt hồ sơ. gRPC chỉ dùng cho hỏi đáp cần câu trả lời ngay.
- *HTTP/JSON tự viết cho gọi nội bộ*: loại vì trái bản Technical Design, và vì không có hợp đồng sinh mã kiểm được bằng CI như `.proto`.

**Hệ quả.** Ba cơ chế giao tiếp phải vận hành, giám sát và sao lưu. Phải có hợp đồng quy định rõ mỗi loại sự kiện đi đường nào (`contracts/events/`), nếu không sẽ có sự kiện đi hai đường và xử lý hai lần. Mọi consumer phải idempotent, vì cả Kafka và RabbitMQ đều giao thông điệp ít nhất một lần. Lời gọi gRPC phải có thời hạn chờ và xử lý lỗi tường minh; thay đổi phá tương thích trong `.proto` bị CI chặn bằng `buf breaking`.

`[CẦN CHỐT]` Thành phố đã có cụm Kafka dùng chung chưa, hay dự án phải dựng riêng. Điều này ảnh hưởng dự toán hạ tầng và cách phân quyền topic. Ai trả lời: đơn vị quản trị hạ tầng của Sở Nông nghiệp và Môi trường.

### ADR-007 — Tệp giấy tờ lưu trên MinIO tương thích S3; chữ ký số theo PAdES, sàn chỉ lưu băm và CMS

**Bối cảnh.** Mỗi hồ sơ có 4 đến 8 tệp (bản scan Giấy chứng nhận, đơn đề nghị, trích lục bản đồ, giấy xác nhận tình trạng hôn nhân, giấy uỷ quyền công chứng). Màn hình Chi tiết hồ sơ hiển thị phiên bản tệp, trạng thái chữ ký số (hợp lệ, hết hạn chứng thư), và độ tin cậy OCR. Cán bộ duyệt hồ sơ phải ký số cá nhân, không dùng mật khẩu.

**Quyết định.**
- Tệp lưu trên MinIO (S3 API), bucket `gddd-case-docs`, bật versioning và object lock chế độ compliance cho tệp của hồ sơ đã tiếp nhận (tài liệu lưu trữ nhà nước, không xoá theo yêu cầu).
- Trong cơ sở dữ liệu chỉ lưu `case_document.storage_key`, `sha256`, `version_no`, `signature_status`, `signature_info` (JSONB chứa chủ thể chứng thư, tổ chức cấp, hiệu lực, thời điểm ký), `ocr_confidence`.
- Chữ ký số trên tệp PDF theo chuẩn PAdES. Chữ ký dùng **hạ tầng khoá công khai (PKI) qua tổ chức cung cấp dịch vụ chứng thực chữ ký số được công nhận** theo **Nghị định 130/2018/NĐ-CP** — bản chốt nêu VNPT-CA, Viettel-CA, BKAV-CA. `document-service` xác minh chuỗi chứng thư theo danh sách CA công cộng Việt Nam và kiểm CRL/OCSP khi nhận tệp, lưu kết quả vào `signature_info`.
- **Dấu thời gian chống chối bỏ: dịch vụ TSA theo RFC 3161** (bản chốt mục 4.5). Mọi chữ ký số trên chứng từ của hồ sơ phải kèm dấu thời gian của TSA, không dùng giờ máy chủ của sàn làm thời điểm ký. Lý do: khi tranh chấp về thời điểm, giờ máy chủ của một bên không có giá trị chứng minh, còn dấu thời gian của TSA thì có. Dấu thời gian lưu cùng `signature_info`.
- Ký số của cán bộ khi duyệt: ký trên "phiếu quyết định" sinh ra từ dữ liệu hồ sơ (PDF), dùng USB token hoặc ký số từ xa qua VNeID; `case_state_history.signature_id` trỏ tới bản ghi chữ ký.
- Truy cập tệp qua presigned URL thời hạn 5 phút do `document-service` phát, không bao giờ để client gọi MinIO trực tiếp bằng khoá cố định.

**Phương án đã loại.**
- *Lưu tệp vào PostgreSQL dạng `bytea`*: loại vì làm phình cơ sở dữ liệu, sao lưu và khôi phục chậm.
- *Lưu trên hạ tầng lưu trữ đám mây công cộng ngoài nước*: loại vì dữ liệu hồ sơ đất đai gắn dữ liệu cá nhân, chịu Nghị định 13/2023/NĐ-CP và yêu cầu lưu trữ trong nước.

**Hệ quả.** Phải vận hành lưu trữ đối tượng có nhân bản, và phải hợp đồng dịch vụ TSA — thêm một phụ thuộc bên ngoài trong đường ký số. Nếu TSA gián đoạn thì không ký được chứng từ mới; phải thiết kế thông báo rõ cho cán bộ thay vì để thao tác ký treo.

`[CẦN CHỐT]` Chọn tổ chức cung cấp dịch vụ chứng thực chữ ký số trong số các CA được công nhận theo Nghị định 130/2018/NĐ-CP (bản chốt nêu VNPT-CA, Viettel-CA, BKAV-CA nhưng không chọn), và cơ chế ký số từ xa mà thành phố đang dùng cho cán bộ. Ai trả lời: chủ đầu tư, Sở Nông nghiệp và Môi trường và đơn vị quản trị chứng thư số của thành phố.

`[CẦN CHỐT]` Dịch vụ TSA theo RFC 3161 lấy ở đâu (cùng CA cấp chữ ký hay dịch vụ riêng), và chi phí theo lượt hay theo năm. Ai trả lời: chủ đầu tư.

### ADR-008 — Idempotency cho thanh toán: khoá idempotency bắt buộc, trạng thái chuyển một chiều, đối soát là chốt cuối

**Bối cảnh.** Tiền đi qua Cổng thanh toán Dịch vụ công quốc gia và vào tài khoản Kho bạc Nhà nước. Sàn không giữ tiền nhưng phải biết đúng ai đã nộp bao nhiêu. Màn hình Tài chính và đặt cọc cho thấy đã có 4 trường hợp lệch khi đối soát: 3 do người nộp ghi sai nội dung chuyển khoản, 1 do thiếu 50.000 đồng. Webhook từ cổng thanh toán có thể đến trùng, đến muộn, hoặc không đến.

**Quyết định.**
1. Mọi lệnh tạo (`POST`) đơn nộp tiền, giao dịch thanh toán, hoàn trả đều yêu cầu header `Idempotency-Key`. Lưu `payment_transaction.idempotency_key` với `UNIQUE`. Gọi lại cùng khoá trả về đúng kết quả lần đầu, mã HTTP 200, không tạo bản ghi mới.
2. `payment_transaction.status` chỉ chuyển theo một chiều `created → pending → succeeded|failed|expired`; `succeeded` là trạng thái cuối, mọi webhook đến sau bị ghi nhận vào `payment_transaction.raw_callback` và bỏ qua về mặt nghiệp vụ.
3. Webhook từ cổng thanh toán phải có chữ ký; `integration-gateway` xác minh chữ ký, lưu `provider_txn_ref` với `UNIQUE` để chống xử lý lại.
4. Nguồn sự thật cuối cùng là đối soát Kho bạc, không phải webhook. Job `treasury_reconcile` chạy 06:00 và 18:00 ghi `treasury_reconciliation`; khi lệch thì **không** tự sửa số tiền, mà tạo bản ghi `sync_error_queue` mã `e_treasury_ref` cho cán bộ gán thủ công.
5. Hồ sơ chỉ chuyển bước khi khoản phải nộp của **cả hai bên** ở trạng thái `paid` đã đối soát.

**Phương án đã loại.**
- *Tin webhook là đủ*: loại vì webhook không đảm bảo tiền đã vào tài khoản Kho bạc.
- *Tự khớp số tiền lệch nhỏ cho đỡ việc*: loại vì sàn không có thẩm quyền điều chỉnh số thu ngân sách.

**Hệ quả.** Có khoảng thời gian 1 đến 2 ngày làm việc giữa lúc công dân chuyển khoản và lúc hồ sơ chuyển bước (đúng như màn hình Nộp nghĩa vụ tài chính đang nói). Giao diện phải nói rõ điều này.

### ADR-009 — Máy trạng thái hồ sơ khai báo bằng cấu hình, không viết cứng trong mã

**Bối cảnh.** SLA từng bước, ngưỡng duyệt hai cấp, quy tắc tự động đều là cấu hình trên màn hình Cài đặt và sẽ đổi (đã có ví dụ: nâng ngưỡng duyệt hai cấp từ 8 lên 10 tỷ đồng ngày 06/12). Năm hình thức giao dịch (chuyển nhượng, thế chấp, tặng cho, thừa kế, cho thuê) có thành phần hồ sơ, bước bỏ qua và nghĩa vụ thuế khác nhau.

**Quyết định.** Định nghĩa máy trạng thái dưới dạng dữ liệu: bảng chuyển trạng thái khai báo dạng dữ liệu trong `services/transaction/` (đề xuất của tài liệu này về vị trí; phiên bản trước đặt ở gói TypeScript dùng chung, nay đổi vì `transaction-service` viết bằng .NET theo bản Technical Design), tham số thời hạn và ngưỡng đọc từ `system_setting`. Tập trạng thái giữ đúng enum `case_state` theo quyết định D-02. Mỗi lần chuyển trạng thái đi qua một hàm duy nhất `CaseStateMachine.Transition()` làm đúng 5 việc trong một giao dịch cơ sở dữ liệu: kiểm quyền, kiểm điều kiện vào, ghi `transaction_case`, ghi `case_state_history`, ghi `outbox_event` gồm sự kiện `case.state_changed` **và** sự kiện audit.entry_recorded mang bản ghi kiểm toán (người quyết định, căn cứ, `anchor_mode`, bản ghi cần ghi mốc). Hàm này không có tham số hay nhánh nào bỏ được sự kiện kiểm toán. `blockchain-service` tiêu thụ sự kiện kiểm toán, ghi `audit_log` và chuỗi băm rồi ghi mốc (NT-4). Bản trước ghi "6 việc" với `audit_log` ghi thẳng; đã đổi ở task T0.7 vì `audit_log` thuộc schema `blockchain`, ghi thẳng là ghi chéo schema.

**Phương án đã loại.** *`if/else` theo trạng thái rải trong controller*: loại vì không thể chứng minh được tập chuyển trạng thái hợp lệ, và mỗi lần thêm hình thức giao dịch là sửa nhiều nơi.

**Hệ quả.** Phải viết kiểm thử theo bảng cho toàn bộ ma trận chuyển trạng thái, với cả năm hình thức giao dịch. Đổi SLA không cần phát hành phiên bản mới.

### ADR-010 — Bản đồ: MapLibre GL phía trình duyệt, pg_tileserv sinh tile vector, không dùng GeoServer

**Bối cảnh.** Màn hình Bản đồ đất đai cần 5 lớp (thửa rao bán, ranh giới phường xã, quy hoạch, giá theo vùng, ảnh vệ tinh), pin giá và cụm gom thửa, lọc động theo loại đất, giá, diện tích. Lọc động là then chốt: tile phải phản ánh bộ lọc.

**Quyết định.** `pg_tileserv` phục vụ Mapbox Vector Tile trực tiếp từ hàm PostgreSQL (`ST_AsMVT`), mỗi lớp một hàm nhận tham số lọc. Lớp nền ảnh vệ tinh lấy từ dịch vụ ngoài. Cụm gom thửa tính phía server bằng `ST_ClusterDBSCAN` ở các mức thu nhỏ. Cache tile ở Redis và ở CDN theo khoá gồm cả tham số lọc, TTL 5 phút cho lớp tin rao bán, 24 giờ cho lớp ranh giới.

**Phương án đã loại.**
- *GeoServer*: loại vì cấu hình lớp theo tham số lọc động phức tạp hơn, và thêm một runtime Java phải vận hành.
- *Sinh tile tĩnh trước (tile seeding)*: loại vì bộ lọc động làm số tổ hợp tile bùng nổ.

**Hiện thực (đề xuất, task T1.9 và T1.C5).** `pg_tileserv` đăng nhập bằng một tài khoản chỉ có quyền gọi các hàm sinh MVT trong schema geo_tile (`infra/geo-tile/`); hàm chạy bằng quyền chủ hàm, cố định biến phiên ở đường công khai, và chỉ đọc dữ liệu qua bốn view công khai đọc dưới vai trò gddd_public_read: shared.public_land_parcel, transaction.public_listing, land_parcel.public_parcel_geometry (hình học của đúng các thửa công khai) và land_parcel.public_admin_unit (ranh giới phường, xã mọi phiên bản, lọc theo ngày hiệu lực). Không cấp quyền đọc cột trên bảng gốc cho `pg_tileserv`. Danh sách cột công khai còn `CẦN CHỐT: T1.C1-PUBLIC-COLUMNS`. Để mỗi tile dùng chỉ mục GiST mà không lộ hình học của thửa bị che (đề xuất, task T1.C8): hình học thửa lọc theo khung tile qua một hàm `SECURITY DEFINER` nhận khung (view hình học thửa tự lọc dòng nên giữ thuộc tính chặn đẩy điều kiện của PostgreSQL, và thuộc tính này làm điều kiện `&&` không dùng được chỉ mục); ranh giới lọc `&&` thẳng trên land_parcel.public_admin_unit vì view này không tự lọc dòng. Tên hàm, phân tích an toàn và phép thử ở [mô hình dữ liệu](03-mo-hinh-du-lieu.md) mục đường công khai và `db/README.md` mục "Thay đổi ở T1.C8".

**Hệ quả.** Tải đọc đổ vào PostgreSQL. Bắt buộc `geo-tile` đọc trên read replica, và giới hạn tần suất ở ingress. `[CẦN CHỐT]` Nguồn ảnh vệ tinh và lớp nền được phép dùng cho cổng dịch vụ công của tỉnh (bản quyền và điều kiện sử dụng). Ai trả lời: Sở Nông nghiệp và Môi trường.

### ADR-011 — Dữ liệu cá nhân: mã hoá ở mức cột, tra cứu bằng băm có muối, không lưu ảnh giấy tờ

**Bối cảnh.** Nghị định 13/2023/NĐ-CP. Hệ thống cần tra cứu theo số định danh cá nhân (để khớp chủ sử dụng với Giấy chứng nhận và để đối soát nội dung chuyển khoản) nhưng không được để lộ số định danh nếu cơ sở dữ liệu bị sao chép. Giao diện chỉ hiển thị dạng che một phần (`0920•••••417`).

**Quyết định.**
- Số định danh cá nhân, số điện thoại, email lưu mã hoá đối xứng ở mức cột bằng `pgcrypto` (`pgp_sym_encrypt`), khoá nằm ngoài cơ sở dữ liệu (biến môi trường nạp từ hệ quản lý khoá). Cột mã hoá kiểu `bytea`, hậu tố `_enc`.
- Song song lưu `*_hash` kiểu `bytea` là `digest(value || pepper, 'sha256')` để tra cứu và so khớp bằng `=`, có chỉ mục.
- Lưu thêm `*_masked` kiểu `text` (ví dụ `0920•••••417`) để hiển thị, tránh phải giải mã khi chỉ cần hiện danh sách.
- Không lưu ảnh Căn cước, không lưu dữ liệu sinh trắc. Khi cần đối chiếu nhân thân thì gọi `vneid-connector` và chỉ lưu kết quả xác thực (đạt hay không, thời điểm, mã phiên).

**Phương án đã loại.**
- *Mã hoá toàn bộ ổ đĩa là đủ*: loại vì không bảo vệ trước truy cập hợp lệ vào cơ sở dữ liệu, mà rủi ro lớn nhất theo màn hình Người dùng và phân quyền chính là một cán bộ xem được dữ liệu toàn thành phố.
- *Lưu số định danh dạng rõ cho dễ truy vấn*: loại vì mâu thuẫn trực tiếp với yêu cầu bảo vệ dữ liệu cá nhân.

**Hệ quả.** Không join được theo số định danh dạng rõ; phải join theo `*_hash`. Không tìm được theo tiền tố số điện thoại. Đổi `pepper` là việc phải lập kế hoạch nạp lại dữ liệu.

### ADR-012 — Khoá chính UUID v7 cho bảng nghiệp vụ, mã nghiệp vụ là cột riêng

**Bối cảnh.** Có nhiều nguồn sinh bản ghi (API, job đồng bộ, nhập tay), cần sinh khoá không tập trung. Đồng thời mã hồ sơ `CT-NK-025-148` là mã nghiệp vụ mà cán bộ và công dân đọc, in trên giấy tờ, ghi vào nội dung chuyển khoản.

**Quyết định.** Khoá chính là `uuid` sinh theo UUID v7 ở tầng ứng dụng (tăng dần theo thời gian nên chỉ mục B-tree không bị phân mảnh như UUID v4). Mã nghiệp vụ là cột riêng có `UNIQUE`: `transaction_case.case_code`, `complaint.complaint_code`, `payment_order.order_code`. Bảng danh mục dùng mã tự nhiên làm khoá chính (`land_type.code`, `admin_unit.code`).

**Phương án đã loại.**
- *`bigserial`*: loại vì làm lộ thứ tự và khối lượng nghiệp vụ qua đường dẫn công khai, và khó gộp dữ liệu từ ba cơ sở dữ liệu nguồn.
- *UUID v4*: loại vì phân mảnh chỉ mục và làm chậm chèn trên bảng lớn như `audit_log`.

**Hệ quả.** PostgreSQL 16 không có hàm sinh UUID v7 sẵn; sinh ở tầng ứng dụng (.NET 10: `Guid.CreateVersion7()`; Go: thư viện UUID có hỗ trợ v7 — đề xuất). `gen_random_uuid()` chỉ dùng làm mặc định dự phòng cho bản ghi do job nền tạo.

### ADR-013 — Nhân bản sang tỉnh khác: một bản triển khai cho một tỉnh, không đa tỉnh trong một cơ sở dữ liệu

**Bối cảnh.** Nhân bản hệ thống sang tỉnh khác là **yêu cầu của hợp đồng hiện tại**, không còn là định hướng. Hệ quả: phải có bộ dữ liệu của một địa phương thứ hai để kiểm thử, phải có tiêu chí nghiệm thu riêng cho khả năng nhân bản, và phải loại mọi giả định cứng là Cần Thơ trong mô hình dữ liệu, cấu hình và biểu mẫu. Danh sách các điểm bắt buộc tham số hoá nằm ở [phi chức năng](10-phi-chuc-nang.md) mục 10.8 và là **yêu cầu**, không phải khuyến nghị.

Câu hỏi kiến trúc: nhân bản nghĩa là một hệ thống phục vụ nhiều tỉnh, hay nhiều bản triển khai mỗi bản một tỉnh?

**Quyết định.** **Một bản triển khai cho một tỉnh.** Mỗi tỉnh có cụm hạ tầng riêng, cơ sở dữ liệu riêng, khoá riêng, tên miền riêng. Mã nguồn là một, dùng chung cho mọi tỉnh. Nhân bản nghĩa là triển khai một bản mới với bộ tham số mới, không phải thêm một tỉnh vào một hệ thống đang chạy. Không có cột `province_id` hay `tenant_id` trên các bảng nghiệp vụ.

**Lý do.**

- Dữ liệu đất đai thuộc **thẩm quyền quản lý của từng tỉnh**. Cơ quan chủ quản của bản triển khai là Sở của tỉnh đó, và cơ quan đó chịu trách nhiệm pháp lý về dữ liệu trong hệ thống của mình. Một cơ sở dữ liệu chứa dữ liệu của nhiều tỉnh thì không có một cơ quan nào là chủ quản của toàn bộ dữ liệu đó.
- Trộn dữ liệu nhiều tỉnh trong một cơ sở dữ liệu tạo rủi ro phạm vi dữ liệu nghiêm trọng hơn hẳn: hiện phạm vi dữ liệu là theo đơn vị hành chính trong một tỉnh, và sai sót làm một cán bộ thấy dữ liệu ngoài địa bàn trong cùng tỉnh. Nếu đa tỉnh thì cùng một sai sót làm cán bộ tỉnh này thấy dữ liệu đất đai của tỉnh khác, là vượt thẩm quyền cơ quan, không chỉ là vượt quyền người dùng.
- Nguồn dữ liệu gốc khác nhau theo tỉnh: mỗi tỉnh nối tới hệ thống đăng ký đất đai của tỉnh mình, và có tỉnh không dùng iLIS. Một cơ sở dữ liệu chung thì mỗi bản ghi lại phải nhớ nó đến từ đầu nối nào của tỉnh nào.
- Nghĩa vụ bảo vệ dữ liệu cá nhân theo Nghị định 13/2023/NĐ-CP gắn với bên kiểm soát dữ liệu. Mỗi tỉnh là một bên kiểm soát dữ liệu riêng, nên việc tách bản triển khai làm ranh giới trách nhiệm trùng với ranh giới kỹ thuật.
- Sự cố ở một tỉnh không lan sang tỉnh khác: rò rỉ cơ sở dữ liệu, rò rỉ khoá, hay lỗi vận hành đều khoanh trong một bản triển khai. Xem [bảo mật](09-bao-mat.md) mục 9.12 về việc tách khoá.

**Phương án đã loại.**

- *Multi-tenant trong một cơ sở dữ liệu (một cột định danh tỉnh trên mọi bảng nghiệp vụ, chính sách lọc theo tỉnh)*: loại vì bốn lý do trên. Thêm vào đó, khi đã có hai chiều giới hạn là quyền theo hành động và phạm vi dữ liệu theo đơn vị hành chính thì thêm chiều thứ ba theo tỉnh làm mọi truy vấn và mọi bài kiểm thử phức tạp hơn, mà lợi ích duy nhất là tiết kiệm hạ tầng — một khoản không đáng kể vì phần dữ liệu quan hệ nhỏ (xem [phi chức năng](10-phi-chuc-nang.md) mục 10.2).
- *Multi-tenant bằng lược đồ riêng cho mỗi tỉnh trong cùng một cụm cơ sở dữ liệu*: loại vì vẫn dùng chung một tiến trình cơ sở dữ liệu, một bản sao lưu và một tài khoản quản trị hạ tầng, nên không giải quyết được vấn đề thẩm quyền và không khoanh được sự cố. Giữ được phần tiết kiệm hạ tầng nhưng giữ cả phần rủi ro.
- *Mỗi tỉnh một bản sao mã nguồn (nhánh riêng, chỉnh sửa riêng)*: loại vì sau vài tỉnh thì các bản phân kỳ và mỗi lần sửa lỗi phải sửa ở nhiều nơi. Mã nguồn phải là một.

**Hệ quả.**

Phải phân biệt rõ ba loại thứ, và kỷ luật này phải giữ bằng kiểm thử:

| Loại | Gồm những gì | Nằm ở đâu |
|---|---|---|
| **Mã nguồn dùng chung** | Toàn bộ `services/`, `services-go/`, `contracts/`, `db/`, `libs/`, `mobile/`, phần dùng chung của `infra/`, định nghĩa máy trạng thái, quy tắc tính thời hạn, quy tắc kiểm điều kiện Điều 55, quy tắc che dữ liệu, lược đồ cơ sở dữ liệu; mã nguồn frontend web ở repo riêng `Milkyway94/GeoAIOT.LandExchange.Frontend` (tách ngày 21/12/2026) | Monorepo (backend, hợp đồng, lược đồ, hạ tầng, tài liệu, `mobile/`) cộng repo frontend riêng; một ảnh container cho mọi tỉnh. Không có nhánh riêng theo tỉnh |
| **Dữ liệu và cấu hình theo tỉnh** | Danh mục hành chính theo phiên bản, bản đồ chuyển đổi địa chỉ, cơ cấu đơn vị nghiệp vụ và quan hệ phường xã với chi nhánh, bảng giá đất và hệ số K theo kỳ, thời hạn từng bước, ngưỡng kiểm soát, biểu mẫu và mẫu thông báo, danh mục lý do từ chối, danh mục thời hạn lưu trữ, nhận diện và nội dung giới thiệu, điều khoản sử dụng, dải IP mạng cơ quan, chính sách mật khẩu, địa chỉ và khoá của từng đầu nối, số tài khoản Kho bạc và cơ cấu khoản thu | Trong cơ sở dữ liệu của bản triển khai, nhập được qua màn hình Cài đặt; phần hạ tầng nằm trong cấu hình triển khai và hệ quản lý khoá |
| **Cấu hình hạ tầng theo bản triển khai** | Tên miền, chứng thư, kích thước cụm, dung lượng, chính sách sao lưu, địa chỉ hệ quản lý khoá, điểm nối trục liên thông | Tệp giá trị Helm riêng của bản triển khai trong `infra/helm/` và ứng dụng ArgoCD trong `infra/argocd/` (đề xuất cách tổ chức ở mục 6.3), không trong cơ sở dữ liệu |

> **Từ 21/12/2026**: frontend web (React 18 + Next.js 14) tách sang repo riêng `https://github.com/Milkyway94/GeoAIOT.LandExchange.Frontend` (giữ lịch sử git của `web/`). Gốc repo frontend gồm `src/`, `public/`, `tests/`, `scripts/`, ảnh chụp `contracts/openapi/`, `Dockerfile` ở gốc (build arg `PORTAL` cho `citizen-web`/`admin-web`), `.dockerignore`, CI và `README`. Monorepo giữ backend, `contracts/`, `db/`, `infra/`, `docs/`, `mobile/`; compose dựng hai ảnh web từ repo frontend qua `FRONTEND_DIR` (mặc định thư mục `GeoAIOT.LandExchange.Frontend` cạnh repo này).

Quy tắc kèm theo: **không một giá trị nào của một tỉnh cụ thể xuất hiện trong mã nguồn**, kể cả làm giá trị mặc định, kể cả trong dữ liệu mẫu của môi trường phát triển. Tên tỉnh, số đơn vị cấp xã, số chi nhánh, hệ số K, ngưỡng tiền, tên cơ quan chủ quản đều là dữ liệu nạp vào. Bộ kiểm thử dùng bộ dữ liệu địa phương thứ hai để chứng minh điều đó, xem [phi chức năng](10-phi-chuc-nang.md) mục 10.8.

Hệ quả về báo cáo: không có báo cáo liên tỉnh trong hệ thống. Nếu về sau cần, tổng hợp ở một tầng phân tích riêng nhận số liệu đã khử nhận dạng từ từng bản triển khai, không bằng cách gộp cơ sở dữ liệu.

### ADR-014 — Xác thực cán bộ bằng tài khoản nội bộ của sàn, đặt sau interface `OfficerIdentityProvider`

> **Đã bị thay một phần bởi `ADR-015`** (theo bản Technical Design, xác nhận 10/12/2026, và D-08 ở [kế hoạch thực thi](13-ke-hoach-thuc-thi.md) mục 13.2): mật khẩu cán bộ không còn lưu trong cơ sở dữ liệu của sàn mà do Keycloak tự host quản lý. Nội dung dưới đây giữ nguyên làm bản ghi quyết định cũ; phần còn hiệu lực ghi ở `ADR-015`.

**Bối cảnh.** Nguyên tắc NT-2 nói danh tính công dân và tổ chức lấy từ VNeID. Nguyên tắc đó **không** quy định cách xác thực cán bộ, và bản thiết kế giao diện trước đây có bốn đường đăng nhập khác nhau cho cổng quản trị, trong đó có cả VNeID. Điểm phải quyết định: cán bộ đăng nhập bằng gì.

Thứ cần xác thực ở phía cán bộ không giống phía công dân. Phía công dân là danh tính pháp lý của một con người, đã có một nguồn duy nhất do nhà nước cấp. Phía cán bộ là thẩm quyền đang được cơ quan phân công, và thông tin đó nằm ở quyết định hành chính của cơ quan chứ không nằm ở VNeID.

**Quyết định.** Cán bộ đăng nhập cổng quản trị bằng **tài khoản nội bộ do sàn cấp, mật khẩu lưu trong cơ sở dữ liệu của chính sàn**, kèm xác thực hai yếu tố bắt buộc và giới hạn dải IP mạng cơ quan. Không dùng VNeID cho cán bộ. Không liên kết thư mục người dùng của cơ quan ở giai đoạn 1. Cổng quản trị bỏ đường đăng nhập qua Cổng Dịch vụ công quốc gia.

Cổng công dân **không đổi**: vẫn chỉ VNeID mức 2, vẫn không có bảng mật khẩu cho công dân, vẫn không có chức năng quên mật khẩu. Hai cổng có hai cách xác thực khác nhau một cách có chủ ý.

Toàn bộ phần xác thực cán bộ đặt **sau một interface** tên `OfficerIdentityProvider`, với ba cài đặt có thể thay nhau: cơ sở dữ liệu của sàn (chọn cho giai đoạn 1), thư mục người dùng của cơ quan, và hệ thống đăng nhập một lần của thành phố. Ranh giới interface, danh sách phép toán, những thứ cố ý nằm ngoài interface, và các ràng buộc kiểm thử nằm ở [phân quyền](06-phan-quyen.md) mục 5.3.

**Phương án đã loại.**

- *Dùng VNeID cho cán bộ*: loại theo quyết định của chủ đầu tư. Ghi nhận thêm lý do kỹ thuật: VNeID xác minh được một người là ai nhưng không nói được người đó còn công tác ở đơn vị nào, nên dù dùng VNeID thì vẫn phải có bảng phân công trong sàn; VNeID cũng chưa có cơ chế cho cơ quan vô hiệu quyền của một cán bộ.
- *Liên kết thư mục người dùng của cơ quan ở giai đoạn 1*: loại theo quyết định của chủ đầu tư. Đây là phương án đơn vị tư vấn đã khuyến nghị, với lý do thu hồi quyền theo nhân sự là tự động. Giữ làm cài đặt thứ hai của interface để chuyển sang sau mà không viết lại nghiệp vụ.
- *Đăng nhập một lần của thành phố*: loại cho giai đoạn 1 vì chưa xác định được thành phố đã có hệ thống đó hay chưa. Giữ làm cài đặt thứ ba.
- *Chỉ mật khẩu, không yếu tố thứ hai*: loại tuyệt đối. Tài khoản cán bộ duyệt được hồ sơ đất đai của người khác; mật khẩu một mình không đủ, và khi sàn tự giữ mật khẩu thì càng không đủ.

**Hệ quả và đánh đổi, ghi rõ.**

| Hệ quả | Nội dung |
|---|---|
| Sàn có bảng mật khẩu | Cơ sở dữ liệu của sàn chứa mật khẩu đã băm của người có quyền duyệt hồ sơ đất đai. Mức nghiêm trọng của sự cố rò rỉ cơ sở dữ liệu cao hơn trước. Bắt buộc: Argon2id với tham số chi phí, muối riêng từng bản ghi, khoá phụ dùng chung lưu ngoài cơ sở dữ liệu trong hệ quản lý khoá. Xem [bảo mật](09-bao-mat.md) mục 9.1 đường tấn công số 9 |
| Thu hồi quyền không tự động | Hệ thống không tự biết cán bộ đã chuyển công tác hay nghỉ việc. Thu hồi là một quy trình hành chính phải có người thực hiện. Đây là điểm yếu chính của phương án và là lý do phải có tài khoản có thời hạn (`AC-070`) cùng rà soát quyền định kỳ. Xem [phân quyền](06-phan-quyen.md) mục 5.8 |
| Sàn nhận thêm nghĩa vụ vận hành | Quay vòng khoá phụ, nâng tham số băm khi khuyến nghị thay đổi, đặt lại mật khẩu, xử lý mất thiết bị chứa yếu tố thứ hai. Là chi phí vận hành thường xuyên, phải có trong kế hoạch vận hành |
| Ký số không đổi | Đăng nhập bằng mật khẩu **không** làm giảm yêu cầu ký số cá nhân khi duyệt hồ sơ. Đăng nhập là để vào hệ thống; ký số là để chịu trách nhiệm về một quyết định hành chính. Hai việc tách nhau |
| Khoá đổi được | Nếu sau này chuyển sang thư mục cơ quan hoặc đăng nhập một lần, công việc là đổi cấu hình cài đặt và nạp lại dữ liệu định danh. Điều kiện để làm được: bảng tài khoản cán bộ có sẵn hai cột định danh ngoài và nguồn danh tính từ đầu (`AC-063`), dù giai đoạn 1 chưa dùng |

### ADR-015 — Keycloak tự host làm máy chủ xác thực: realm cán bộ, và realm công dân chỉ có VNeID làm IdP môi giới

**Bối cảnh.** Bản Technical Design (xác nhận 10/12/2026, [kế hoạch thực thi](13-ke-hoach-thuc-thi.md) mục 13.1) đặt Keycloak làm máy chủ định danh. Bộ tài liệu có ràng buộc cứng: **VNeID là cách đăng nhập duy nhất của công dân**, không đăng ký email và mật khẩu, không KYC riêng. Điểm khác này là D-08 ở [kế hoạch thực thi](13-ke-hoach-thuc-thi.md) mục 13.2; chủ đầu tư đã chốt ngày 10/12/2026: cán bộ dùng Keycloak tự host, công dân chỉ đăng nhập VNeID. ADR này thay phần "mật khẩu lưu trong cơ sở dữ liệu của chính sàn" của `ADR-014`; các phần khác của `ADR-014` (interface `OfficerIdentityProvider`, hai yếu tố bắt buộc, giới hạn dải IP, không dùng VNeID cho cán bộ, ký số tách khỏi đăng nhập) giữ nguyên.

**Quyết định (theo bản Technical Design và D-08).**
- Keycloak **tự host** trong hạ tầng của bản triển khai, không dùng dịch vụ định danh đám mây. Cấu hình realm dạng mã ở `infra/keycloak/` (task `T2.1`).
- **Realm cán bộ**: tài khoản cán bộ, mật khẩu, xác thực hai yếu tố bắt buộc, giới hạn dải IP mạng cơ quan, khoá tài khoản khi sai nhiều lần. Mật khẩu cán bộ do Keycloak lưu và băm, **không** nằm trong lược đồ nghiệp vụ của sàn. Vai trò cán bộ theo D-01: bốn vai trò `receiving_officer`, `verification_officer`, `unit_leader`, `system_admin` cùng 93 mã quyền (90 mã ban đầu, ba mã thêm ở task T3.C1); phạm vi dữ liệu theo đơn vị hành chính vẫn do `identity-service` quản lý và thực thi ở tầng truy vấn, không đặt trong Keycloak.
- **Realm công dân**: VNeID mức 2 là **IdP môi giới duy nhất**. Không có form tên đăng nhập và mật khẩu, không có tự đăng ký, không có quên mật khẩu, không có OTP SMS làm yếu tố chính. Keycloak chỉ chuyển tiếp xác thực sang VNeID và phát token cho sàn.
- Đường nối tới VNeID: giả lập ở `infra/mocks/vneid/` cho môi trường phát triển.

**Phương án đã loại.**
- *Tài khoản cán bộ và mật khẩu lưu trong cơ sở dữ liệu của sàn, băm Argon2id* (cài đặt giai đoạn 1 cũ của `ADR-014`): loại vì trái bản Technical Design.
- *Realm công dân có form mật khẩu hoặc tự đăng ký bên cạnh VNeID*: loại tuyệt đối, trái ràng buộc "VNeID là cách đăng nhập duy nhất của công dân".
- *Keycloak dịch vụ đám mây hoặc máy chủ định danh thương mại thuê ngoài*: loại vì bản Technical Design ghi tự host, và vì dữ liệu tài khoản cán bộ phải nằm trong hạ tầng của bản triển khai (`ADR-013`).

**Hệ quả.**
- Thêm một thành phần phải vận hành, sao lưu và giám sát (Keycloak cùng cơ sở dữ liệu của nó). Keycloak gián đoạn thì không ai đăng nhập mới được; mức dự phòng ở [phi chức năng](10-phi-chuc-nang.md) mục 10.3.
- Chỉ số đăng nhập và tài khoản cán bộ ([phi chức năng](10-phi-chuc-nang.md) mục 10.6) lấy từ sự kiện của Keycloak.
- Lược đồ đã khớp ở task T0.7: enum `officer_identity_source` có giá trị `keycloak` làm mặc định, `officer.external_id` bắt buộc, sàn không còn cột mật khẩu hay bảng mã dự phòng ([mô hình dữ liệu](03-mo-hinh-du-lieu.md) mục 5.3).
- Cài đặt `OfficerIdentityProvider` của giai đoạn 1 là cài đặt đọc từ Keycloak; hai cài đặt thư mục cơ quan và đăng nhập một lần của thành phố giữ làm phương án về sau như `ADR-014`.

### ADR-016 — Elasticsearch 8 cho tìm kiếm toàn văn; PostgreSQL vẫn là nguồn sự thật

**Bối cảnh.** Bản Technical Design (xác nhận 10/12/2026, [kế hoạch thực thi](13-ke-hoach-thuc-thi.md) mục 13.3) đưa Elasticsearch 8 vào tầng dữ liệu. Cổng công dân cần tìm thửa đất và tin rao bán theo địa chỉ tiếng Việt có dấu và không dấu, gồm cả địa chỉ cũ trước 01/7/2025.

**Quyết định.** Elasticsearch 8 có trong stack **theo bản Technical Design**. Phần dưới đây là **đề xuất của tài liệu này**:
- Dùng làm chỉ mục tìm kiếm cho thửa đất, địa chỉ (cả địa chỉ theo danh mục hành chính cũ qua `admin_unit_mapping`) và tin rao bán đã công bố. `land-parcel-service` đánh chỉ mục thửa đất và địa chỉ (task `T1.6`).
- PostgreSQL là nguồn sự thật. Chỉ mục nạp từ sự kiện trên Kafka và dựng lại được toàn bộ từ PostgreSQL; không quyết định nghiệp vụ nào đọc từ Elasticsearch.
- Chỉ mục phục vụ đường công khai không chứa dữ liệu cá nhân chưa che (số định danh, số điện thoại, tên chủ sử dụng), theo `ADR-011`.
- Truy vấn không gian vẫn chạy trên PostGIS (`ADR-003`).

**Phương án đã loại.** *Chỉ dùng tìm kiếm toàn văn của PostgreSQL*: loại vì trái bản Technical Design. Ghi nhận để đối chiếu: phương án này bớt một thành phần vận hành.

**Hệ quả.** Thêm một cụm phải vận hành và giám sát. Độ trễ từ lúc dữ liệu đổi đến lúc tìm được phụ thuộc đường sự kiện; giao diện không được coi kết quả tìm kiếm là trạng thái pháp lý hiện thời của thửa đất.

Tài liệu đã đề nghị chủ đầu tư cân nhắc lại việc giữ Elasticsearch hay dùng tìm kiếm có sẵn của PostgreSQL (đề xuất của tài liệu, [việc cần chốt](12-viec-can-chot.md) `CC-138`); tới khi có trả lời, quyết định trên giữ nguyên theo bản chốt.

---

## 5. Luồng dữ liệu chính

### 5.1 Công dân nộp hồ sơ giao dịch

```mermaid
sequenceDiagram
  autonumber
  actor CD as Công dân
  participant WEB as citizen-web
  participant AGW as api-gateway-public
  participant IDS as identity-service
  participant CAS as transaction-service
  participant PRS as land-parcel-service
  participant PRC as pricing-service
  participant GW as integration-gateway
  participant ILIS as VNPT iLIS
  participant KFK as Kafka
  participant MQ as RabbitMQ
  participant AUD as blockchain-service

  CD->>WEB: Đăng nhập VNeID (qua Keycloak, realm công dân, VNeID là IdP môi giới — ADR-015)
  WEB->>AGW: POST /api/v1/auth/vneid/callback
  AGW->>IDS: Đổi mã uỷ quyền của realm công dân lấy token ở Keycloak (định danh VNeID mức 2 trong token)
  IDS-->>AGW: access_token + refresh_token
  CD->>WEB: Mở "Thửa đất của tôi"
  WEB->>AGW: GET /api/v1/me/parcels
  AGW->>PRS: Thửa đất theo citizen_id_hash
  PRS-->>AGW: 4 thửa kèm trade_status, parcel_restriction
  CD->>WEB: Chọn thửa, khai loại giao dịch, giá, tuỳ chọn công bố
  WEB->>AGW: POST /api/v1/cases (Idempotency-Key)
  AGW->>CAS: Tạo hồ sơ nháp
  CAS->>PRS: gRPC — đọc thửa, Giấy chứng nhận, ngăn chặn
  CAS->>GW: gRPC — đọc trực tiếp iLIS để tiền kiểm
  GW->>ILIS: GET parcel + restrictions
  ILIS-->>GW: Dữ liệu địa chính hiện thời
  CAS->>CAS: Tiền kiểm 4 điều kiện Điều 55, ghi verification_check (is_preliminary=true)
  CAS->>PRC: gRPC — hỏi giá tham chiếu của thửa đất
  PRC-->>CAS: Giá tham chiếu từ land_price_table × k_coefficient và mức lệch
  CAS->>CAS: Gắn case_risk_flag nếu mức lệch vượt ngưỡng
  CAS-->>AGW: case_code, kết quả tiền kiểm
  CD->>WEB: Tải giấy tờ, xem phí tạm tính, ký số và gửi
  WEB->>AGW: POST /api/v1/cases/{id}/submit
  AGW->>CAS: transition(draft → submitted)
  CAS->>CAS: Tự phân công theo registry_branch của phường, xã nơi có đất
  CAS->>KFK: case.state_changed, case.assigned, audit.entry_recorded (qua outbox)
  KFK->>AUD: Ghi audit_log từ audit.entry_recorded + xếp anchor
  CAS->>MQ: Tác vụ gửi thông báo (qua outbox)
  MQ-->>CD: notification-service gửi Zalo, SMS, Email
```

Cách đọc các sơ đồ trong mục 5: mũi tên ghi "gRPC" là gọi đồng bộ giữa service; sự kiện đi Kafka qua outbox; tác vụ gửi thông báo đi RabbitMQ (`ADR-006`). Loại sự kiện nào đi đường nào là hợp đồng ở `contracts/events/`, sơ đồ chỉ minh hoạ. Bước đăng nhập đi qua Keycloak làm IdP môi giới cho VNeID (`ADR-015`); đường dẫn callback ở bước 2 đã đối chiếu ở task T0.7: `code` là mã của realm công dân, `identity-service` đổi mã đó ở điểm token của Keycloak, không gọi thẳng VNeID ([đặc tả API](04-api.md) mục 2.1).

Quy tắc nghiệp vụ gắn với luồng này:

| Quy tắc | Nội dung |
|---|---|
| QT-01 | Tiền kiểm Điều 55 ở bước khai là **sơ bộ**, `verification_check.is_preliminary = true`. Kết quả chính thức do cán bộ xác thực ghi ở bước 3 với `is_preliminary = false`. |
| QT-02 | Nếu `system_setting.block_submit_when_article55_failed = true` thì không cho `submit` khi còn điều kiện `fail`. Mặc định bật. |
| QT-03 | Giá khai thấp hơn `land_price_table × k_coefficient` quá ngưỡng `price_underreport_pct` (mặc định 10%) thì vẫn cho gửi nhưng gắn `case_risk_flag` mã `low_price`. |
| QT-04 | Giấy tờ nhân thân hai bên không được yêu cầu nộp; lấy từ VNeID. Giấy tờ duy nhất phải nộp ngoài hồ sơ nghiệp vụ là văn bản uỷ quyền đã công chứng. |
| QT-05 | Phân công tự động: `registry_branch` phụ trách `admin_unit` của thửa đất, rồi chọn cán bộ `verification_officer` có ít hồ sơ đang xử lý nhất trong chi nhánh. |

### 5.2 Cán bộ xác thực pháp lý và duyệt

```mermaid
sequenceDiagram
  autonumber
  actor CB as Cán bộ xác thực
  participant AW as admin-web
  participant AGW as api-gateway-internal
  participant CAS as transaction-service
  participant PRS as land-parcel-service
  participant GW as integration-gateway
  participant ILIS as VNPT iLIS
  participant SIGN as document-service — CA và TSA RFC 3161
  participant KFK as Kafka
  participant AUD as blockchain-service
  participant LED as Sổ cái — Besu từ Phase 2

  CB->>AW: Mở hàng chờ xác thực
  AW->>AGW: GET /api/v1/admin/verifications?status=pending
  AGW->>CAS: Lọc theo officer_data_scope của cán bộ
  CAS-->>AW: Danh sách hồ sơ trong địa bàn phụ trách
  CB->>AW: Mở hồ sơ CT-NK-025-148
  AW->>AGW: GET /api/v1/admin/cases/{id}
  AGW->>CAS: Chi tiết hồ sơ
  CAS->>GW: gRPC — đọc lại iLIS tại thời điểm xác thực
  GW->>ILIS: GET parcel + certificate + restrictions
  ILIS-->>GW: Ảnh dữ liệu hiện thời
  CAS->>PRS: gRPC — đọc parcel_restriction đang hiệu lực
  CAS-->>AW: 4 điều kiện Điều 55 kèm nguồn và thời điểm đối chiếu
  alt Thiếu giấy tờ
    CB->>AGW: POST /api/v1/admin/cases/{id}/request-supplement
    AGW->>CAS: transition(verifying → awaiting_supplement)
    CAS->>CAS: Tạo supplement_request, hạn 15 ngày, dừng đếm SLA
  else Có tranh chấp hoặc ngăn chặn
    CB->>AGW: POST /api/v1/admin/cases/{id}/suspend
    AGW->>CAS: transition(verifying → suspended), dừng đếm SLA
  else Không đủ điều kiện
    CB->>AGW: POST /api/v1/admin/cases/{id}/reject (reject_reason_code)
    AGW->>CAS: Bắt buộc có reject_reason_code + legal_basis
  else Đủ điều kiện
    CB->>AW: Ký số quyết định
    AW->>SIGN: Ký PDF phiếu quyết định (PAdES + dấu thời gian TSA)
    SIGN-->>AW: Chữ ký kèm dấu thời gian
    CB->>AGW: POST /api/v1/admin/cases/{id}/approve (signature)
    AGW->>CAS: Kiểm ngưỡng duyệt hai cấp
    alt Giá trị > ngưỡng two_level_approval_vnd
      CAS->>CAS: Chuyển chờ lãnh đạo đơn vị duyệt thêm
    else
      CAS->>CAS: transition(verifying → published)
      CAS->>CAS: Tạo listing nếu công dân chọn công bố
    end
  end
  CAS->>KFK: case.state_changed, audit.entry_recorded (qua outbox)
  KFK->>AUD: audit_log (anchor_immediate)
  AUD->>LED: Ghi mốc giao dịch
  LED-->>AUD: tx_hash, block_number
```

Quy tắc nghiệp vụ gắn với luồng này:

| Quy tắc | Nội dung |
|---|---|
| QT-06 | SLA bước 3 là 3 ngày làm việc, tính theo lịch ngày làm việc trong `system_setting.working_calendar`. Thời gian ở trạng thái `awaiting_supplement` và `suspended` không tính vào SLA (`transaction_case.sla_paused_seconds`). |
| QT-07 | Từ chối bắt buộc chọn `reject_reason.code` và hệ thống tự điền `reject_reason.legal_basis` vào quyết định. Công dân có 30 ngày khiếu nại kể từ `rejected_at`. |
| QT-08 | Yêu cầu bổ sung đặt `supplement_request.due_at = now + 15 ngày`. Quá hạn không phản hồi thì job `case_supplement_expiry` chuyển hồ sơ sang `returned`. |
| QT-09 | Giá trị hồ sơ vượt ngưỡng `two_level_approval_vnd` (cấu hình của bản triển khai trong `system_setting`; không có giá trị khởi tạo trong lược đồ — task T4.C6, NB-04; còn chưa đặt thì duyệt trả `503 INTEGRATION_NOT_CONNECTED`) phải có thêm quyết định của `unit_leader`; ghi hai dòng `case_state_history` với `actor_officer_id` khác nhau. |
| QT-10 | Duyệt và từ chối bắt buộc có chữ ký số cá nhân. Không chấp nhận xác nhận bằng mật khẩu. |
| QT-11 | Khi `parcel_restriction` mới được ghi nhận cho thửa đất, job `restriction_applied` tự chuyển mọi hồ sơ đang mở của thửa đó sang `suspended` và thông báo cán bộ phụ trách. Không chờ cán bộ phát hiện. |

### 5.3 Thanh toán và giữ tiền đặt cọc

```mermaid
sequenceDiagram
  autonumber
  actor CD as Công dân
  participant WEB as citizen-web
  participant AGW as api-gateway-public
  participant PAY as transaction-service / thanh toán
  participant CAS as transaction-service / hồ sơ
  participant GW as integration-gateway
  participant TAX as Chi cục Thuế
  participant PG as Cổng thanh toán DVC quốc gia
  participant KB as Kho bạc Nhà nước
  participant KFK as Kafka

  CAS->>KFK: case.state_changed (→ registering)
  KFK->>PAY: Sinh khoản phải nộp
  PAY->>GW: Hỏi nghĩa vụ tài chính
  GW->>TAX: Xác định thuế TNCN, lệ phí trước bạ
  TAX-->>GW: Thông báo nghĩa vụ tài chính
  PAY->>PAY: Ghi fee_item theo từng khoản và từng người nộp
  CD->>WEB: Mở trang nộp nghĩa vụ tài chính
  WEB->>AGW: POST /api/v1/payment-orders (Idempotency-Key)
  AGW->>PAY: Tạo payment_order gom các fee_item đã chọn
  PAY-->>WEB: order_code, số tiền, nội dung chuyển khoản
  alt Thanh toán trực tuyến
    WEB->>PG: Chuyển sang cổng thanh toán
    PG-->>GW: Webhook kết quả (có chữ ký)
    GW->>PAY: Xác minh chữ ký, khớp provider_txn_ref (UNIQUE)
    PAY->>PAY: payment_transaction → succeeded, phát biên lai điện tử
  else Chuyển khoản theo mã hồ sơ
    CD->>KB: Chuyển khoản, nội dung = case_code + số định danh
    GW->>KB: Job treasury_reconcile 06:00 và 18:00
    KB-->>GW: Sao kê thu ngân sách
    PAY->>PAY: Ghi treasury_reconciliation
    alt Khớp
      PAY->>PAY: fee_item → paid
    else Lệch
      PAY->>PAY: sync_error_queue mã e_treasury_ref, chờ cán bộ gán thủ công
    end
  end
  PAY->>KFK: payment.settled
  KFK->>CAS: Kiểm đủ nghĩa vụ của cả hai bên
  CAS->>CAS: transition nếu đủ
  Note over PAY,KB: Đặt cọc (bước 5): escrow_deposit → holding, giữ 30 ngày
  PAY->>PAY: Hết 30 ngày chưa ký hợp đồng → escrow_status = overdue, cảnh báo cán bộ
  PAY->>PAY: Hợp đồng công chứng xong → escrow_movement release_out trong 2 ngày làm việc
  PAY->>PAY: Hồ sơ chuyển suspended → tiền giữ nguyên tại Kho bạc, không tự refund_out (QD-COC-01)
```

Quy tắc nghiệp vụ gắn với luồng này:

| Quy tắc | Nội dung |
|---|---|
| QT-12 | Sàn không có quyền rút tiền. `escrow_movement` chỉ ghi nhận biến động đã xảy ra ở Kho bạc, không phải lệnh chuyển tiền. Mỗi bản ghi phải có `treasury_ref`. |
| QT-13 | Tiền cọc của hồ sơ có tranh chấp không tự hoàn trả: `escrow_status = disputed`, giữ nguyên tại Kho bạc đến khi hai bên thoả thuận hoặc có phán quyết của toà. Sàn không phán quyết. Hồ sơ chuyển `suspended` vì bất kỳ lý do nào cũng không tự hoàn trả cọc (quyết định của người điều hành dự án ngày 10/12/2026, [kế hoạch thực thi](13-ke-hoach-thuc-thi.md) mục 13.2 mã `QD-COC-01`); xử lý sau tạm dừng theo `CC-121`, `CC-30`. |
| QT-14 | Biên lai điện tử lưu vĩnh viễn trong tài khoản công dân, không xoá theo yêu cầu rút lại sự đồng ý (tài liệu lưu trữ nhà nước). |
| QT-15 | Số tiền do Chi cục Thuế xác định. Sàn không tự tính lại; nếu công dân không đồng ý thì gửi kiến nghị qua `complaint` loại `feedback`, thời hạn trả lời 15 ngày. |

---

## 6. Mô hình triển khai

### 6.1 Môi trường

| Môi trường | Mục đích | Dữ liệu | Namespace Kubernetes |
|---|---|---|---|
| `dev` | Phát triển, tích hợp liên tục | Dữ liệu sinh tự động, không có dữ liệu thật | `gddd-dev` |
| `staging` | Kiểm thử nghiệm vụ, diễn tập, kết nối môi trường thử của các hệ thống ngoài | Dữ liệu đã làm mờ, không có số định danh thật | `gddd-staging` |
| `prod` | Vận hành | Dữ liệu thật | `gddd-prod-public`, `gddd-prod-internal`, `gddd-prod-data` |

Ba namespace ở `prod` là cách tách mạng ở mức Kubernetes. Mạng sổ cái Besu **không** nằm trong Kubernetes của sàn: bốn validator do bốn cơ quan khác nhau vận hành trên máy ảo riêng (`ADR-005`), sàn chỉ gọi tới RPC endpoint của validator 1.

| Namespace | Workload | NetworkPolicy |
|---|---|---|
| `gddd-prod-public` | `citizen-web`, `api-gateway-public`, `geo-tile` | Nhận vào từ ingress công khai. Ra: chỉ tới các service nghiệp vụ được khai báo trong danh sách trắng route và tới `gddd-prod-data` (PostgreSQL replica, Redis, lưu trữ đối tượng). Cấm mọi kết nối tới `api-gateway-internal`. |
| `gddd-prod-internal` | `admin-web`, `api-gateway-internal`, chín service nghiệp vụ, Keycloak (đề xuất đặt ở đây; chỉ các đường đăng nhập của realm công dân được mở ra ingress công khai, realm cán bộ chỉ mở qua ingress nội bộ) | Nhận vào: từ `api-gateway-public` theo danh sách trắng, và từ ingress nội bộ với dải IP mạng cơ quan. Ra: tới `gddd-prod-data`, tới RPC endpoint của mạng Besu, và tới các hệ thống ngoài qua proxy có danh sách trắng tên miền. |
| `gddd-prod-data` | PostgreSQL (primary + 2 replica, Patroni + PgBouncer), Redis Sentinel, RabbitMQ 3 node, Kafka 3 node, Debezium connect, Elasticsearch, Data Lake, ClickHouse 2 node | Chỉ nhận vào từ hai namespace trên. Không có ingress. |

`[CẦN CHỐT]` Số node Kafka và cấu hình Data Lake cho môi trường vận hành. Số 3 node Kafka ở bảng trên là **đề xuất** theo thông lệ (chịu được mất một node), chưa có số liệu tải để tính. Ai trả lời: đơn vị quản trị hạ tầng, sau khi có các tham số quy mô ở [phi chức năng](10-phi-chuc-nang.md) mục 10.2.

Mọi lưu lượng giữa các pod dùng mTLS (service mesh hoặc chứng thư cấp bởi cert-manager nội bộ). `[CẦN CHỐT]` Tỉnh có sẵn service mesh hay không; nếu không thì giai đoạn 1 dùng NetworkPolicy + mTLS ở tầng ứng dụng cho các lời gọi ra ngoài. Ai trả lời: đơn vị quản trị hạ tầng của Sở Nông nghiệp và Môi trường.

### 6.2 Nơi đặt hệ thống

`[CẦN CHỐT]` Hệ thống đặt tại Trung tâm dữ liệu thành phố Cần Thơ, hay thuê hạ tầng của doanh nghiệp trong nước đã đạt tiêu chuẩn phục vụ cơ quan nhà nước? Quyết định này ảnh hưởng tới: thiết kế phương án dự phòng, cách kết nối trục liên thông, và việc đặt MinIO. Ai trả lời: Sở Nông nghiệp và Môi trường TP Cần Thơ, cùng đơn vị quản lý trung tâm dữ liệu của thành phố.

`[CẦN CHỐT]` Hệ thống kết nối tới VNPT iLIS, VNeID, Kho bạc, Chi cục Thuế qua trục liên thông (NGSP/LGSP) của thành phố hay qua kênh riêng? Điều này quyết định cách `integration-gateway` xác thực và định tuyến. Ai trả lời: đơn vị quản trị LGSP thành phố.

`[CẦN CHỐT]` Dự phòng thảm hoạ: có site thứ hai không, chỉ tiêu RPO và RTO là bao nhiêu? Chưa có số thì không viết số. Ai trả lời: chủ quản dự án.

### 6.3 Phát hành

Công cụ theo bản Technical Design: Kubernetes, Helm, ArgoCD, GitHub Actions, Harbor. Cách dùng dưới đây là đề xuất của tài liệu này.

- Đóng gói: mỗi service một Helm chart trong `infra/helm/`; giá trị chung dùng cho mọi bản triển khai, giá trị riêng của từng bản triển khai đặt trong tệp giá trị riêng, không sửa chart theo tỉnh.
- GitOps: ArgoCD đọc cấu hình trong `infra/argocd/`, mỗi môi trường một `ApplicationSet`.
- GitHub Actions (`.github/`): kiểm tra tĩnh, build và kiểm thử .NET, Go và web; `buf lint` và `buf breaking` cho `contracts/proto/`; kiểm thử tích hợp với PostgreSQL, Kafka và RabbitMQ trong container; nạp toàn bộ `db/<schema>/migrations/` lên PostgreSQL 16 + PostGIS thật; dựng ảnh, ký ảnh (cosign), đẩy ảnh lên Harbor, cập nhật thẻ ảnh cho ArgoCD.
- Di chuyển lược đồ: tệp SQL trong `db/<schema>/migrations/`, đặt tên `V<số>__<mô tả>.sql` (ví dụ `V001__init.sql`), chạy bằng một công cụ duy nhất ở bước riêng trước khi phát hành, không chạy khi ứng dụng khởi động. Chọn công cụ chạy (Flyway hoặc công cụ tương đương đọc cùng quy ước tên tệp) là đề xuất, chưa chốt; EF Core 10 dùng cho truy cập dữ liệu, không dùng để sinh di chuyển lược đồ, để lược đồ có một nguồn duy nhất là `db/`.
- Phát hành theo kiểu `rolling update` cho hai thực thể API Gateway, `geo-tile` và các service nghiệp vụ chỉ phục vụ yêu cầu đồng bộ. Với service có job theo lịch, việc tránh hai bản cùng chạy một job do cơ chế chọn một bản chạy đảm nhiệm (mục 3.1), không bằng cách dừng rồi dựng lại.
- Di chuyển lược đồ: mỗi service di chuyển lược đồ của mình; vùng lược đồ dùng chung giữa `transaction-service` và `land-parcel-service` (`ADR-001` hệ quả 2) phải di chuyển ở một bước riêng, phát hành đồng thời hai service đó.
- Smart contract Solidity có vòng đời phát hành riêng, không theo nhịp phát hành ứng dụng: deploy hợp đồng mới là một thao tác có ghi nhật ký kiểm toán và không thể hoàn tác; địa chỉ hợp đồng nằm trong cấu hình của `blockchain-service`. Mã thao tác của deploy, thêm và bớt người ghi, chuyển quyền quản trị (`ledger.contract.*`) và cách `blockchain-service` ghi chúng ở [bảo mật](09-bao-mat.md) mục 9.5 (đề xuất, task T5.4). Đổi địa chỉ hợp đồng trên môi trường đã có lô ghi mốc phải chờ `blockchain-service` có đầu nối lưu trữ cho hợp đồng cũ ([di trú NDAChain](runbooks/di-tru-ndachain.md) mục 6). GitHub Actions job `solidity` (`.github/workflows/contracts.yml`) kiểm `forge test`, `forge fmt --check`, ABI khớp mã nguồn, véc-tơ Merkle khớp mã lớp 1, binding `abigen` của `blockchain-service` khớp ABI.

### 6.4 Triển khai một bản mới cho một tỉnh

Theo `ADR-013`, mỗi tỉnh là một bản triển khai riêng. Quy trình dưới đây là quy trình bắt buộc, và là cơ sở cho tiêu chí nghiệm thu khả năng nhân bản ở [phi chức năng](10-phi-chuc-nang.md) mục 10.8. Quy trình này phải **không chứa bước sửa mã nguồn** — nếu một bước nào đó cần sửa mã thì chỗ đó chưa được tham số hoá và phải sửa trước khi nghiệm thu.

| Bước | Việc | Đầu ra kiểm được |
|---|---|---|
| 1 | Dựng hạ tầng cho bản triển khai: cụm Kubernetes hoặc không gian tên riêng, cơ sở dữ liệu, bộ nhớ đệm, hàng đợi, lưu trữ đối tượng, kho phân tích, hệ quản lý khoá | Ba không gian tên theo mô hình ở mục 6.1, chính sách mạng đã áp |
| 2 | Tạo tệp giá trị Helm và ứng dụng ArgoCD mới cho bản triển khai trong `infra/helm/` và `infra/argocd/`, không sửa chart dùng chung | Một bộ giá trị mới, khác bản Cần Thơ chỉ ở giá trị |
| 3 | Sinh toàn bộ khoá và bí mật **riêng** cho bản triển khai, nạp vào hệ quản lý khoá của bản đó | Không khoá nào trùng với bản triển khai khác, xem [bảo mật](09-bao-mat.md) mục 9.12 |
| 4 | Chạy di chuyển lược đồ bằng đúng ảnh container dùng chung | Lược đồ giống hệt bản Cần Thơ, không có cột riêng của tỉnh nào |
| 5 | Nạp dữ liệu danh mục của tỉnh: danh mục hành chính theo phiên bản, bản đồ chuyển đổi địa chỉ, cơ cấu đơn vị nghiệp vụ và quan hệ phường xã với chi nhánh, loại đất | Nạp bằng chức năng nhập danh mục trên màn hình Cài đặt, không bằng câu lệnh SQL viết tay |
| 6 | Nạp cấu hình nghiệp vụ: bảng giá đất và hệ số K theo kỳ, thời hạn từng bước, ngưỡng kiểm soát, danh mục giấy tờ theo từng hình thức giao dịch, danh mục lý do từ chối, danh mục thời hạn lưu trữ | Nhập qua màn hình Cài đặt |
| 7 | Nạp biểu mẫu, mẫu thông báo, điều khoản sử dụng, thông báo xử lý dữ liệu cá nhân của tỉnh | Phát hành qua luồng soạn và phát hành tách người (`AC-006`) |
| 8 | Nạp nhận diện và nội dung giới thiệu: tên hệ thống, cơ quan chủ quản, địa chỉ, tổng đài, ảnh địa phương | Không ảnh hưởng mã nguồn |
| 9 | Cấu hình đầu nối: adapter hệ thống đăng ký đất đai của tỉnh (iLIS hoặc hệ thống khác), địa chỉ và khoá của từng đầu nối, số tài khoản Kho bạc và cơ cấu khoản thu | Chọn adapter bằng cấu hình, xem điểm 7 ở [phi chức năng](10-phi-chuc-nang.md) mục 10.8 |
| 10 | Cấu hình bảo mật theo tỉnh: dải IP mạng cơ quan, chính sách mật khẩu, phương án yếu tố thứ hai | Nạp vào cấu hình, không viết cứng |
| 11 | Khởi tạo tài khoản quản trị đầu tiên theo `AC-069`, rồi tạo tài khoản cán bộ theo phân công của tỉnh | Không tài khoản nào có mật khẩu mặc định |
| 12 | Dựng sổ cái cho bản triển khai mới theo `ADR-005`: khoá và cấu hình `blockchain-service` riêng, và chọn cài đặt sổ cái theo pha mà tỉnh đó đang ở (Local Hash Store, hoặc mạng Besu riêng của tỉnh đó với 4 validator + 1 boot node) | Chọn cài đặt bằng cấu hình, không sửa mã nguồn. Không bản triển khai nào dùng chung mạng sổ cái với bản khác, vì mỗi tỉnh là một bên kiểm soát dữ liệu riêng |
| 13 | Chạy bộ kiểm thử nghiệm thu khả năng nhân bản trên bản triển khai mới | Toàn bộ bộ kiểm thử xanh, không bài nào phải sửa theo tỉnh |

Hai điều phải giữ xuyên suốt quy trình: ảnh container là **cùng một ảnh** với bản Cần Thơ (cùng thẻ, cùng chữ ký cosign), và Helm chart dùng chung trong `infra/helm/` không bị sửa. Nếu phải dựng ảnh riêng cho một tỉnh thì có giá trị của tỉnh đó đã lọt vào mã nguồn.

---

## 7. Cấu trúc mã nguồn

Một monorepo cho chín service (lý do giữ một kho: `ADR-001` hệ quả 5 và `ADR-013`). Phân chia thư mục cấp một theo ngôn ngữ và vai trò lấy **theo bản Technical Design** như tóm tắt ở [kế hoạch thực thi](13-ke-hoach-thuc-thi.md) mục 13.3: service .NET trong `services/`, service Go trong `services-go/`, hợp đồng trong `contracts/`, lược đồ trong `db/<schema>/migrations/`, di động trong `mobile/`. Cây chi tiết bên trong từng thư mục là **đề xuất của tài liệu này**. **Từ 21/12/2026**, frontend web (React 18 + Next.js 14) nằm ở repo riêng `Milkyway94/GeoAIOT.LandExchange.Frontend` (gốc repo: `src/`, `public/`, `tests/`, `scripts/`, ảnh chụp `contracts/openapi/`, `Dockerfile` ở gốc, CI riêng; hai đơn vị build `citizen-web`/`admin-web` theo build arg `PORTAL`), không còn trong monorepo; monorepo giữ backend, `contracts/`, `db/`, `infra/`, `docs/` và `mobile/`.

Mỗi phần build bằng công cụ của ngôn ngữ đó (đề xuất): .NET dùng một solution chung kèm cấu hình build dùng chung; Go dùng Go workspace; phần TypeScript (repo frontend `GeoAIOT.LandExchange.Frontend` và `mobile/`) dùng pnpm workspace, có thể kèm Turborepo nếu số gói TypeScript tăng. pnpm và Turborepo **chỉ áp cho phần TypeScript**; đường dẫn hợp đồng chuẩn là `contracts/`, không phải một gói npm.

```
gddd-cantho/
├── services/                         # sáu service .NET 10 (C# 14, NativeAOT, EF Core 10, CQRS) — theo bản Technical Design
│   ├── identity/                     # identity-service: hồ sơ công dân, cán bộ, vai trò, phạm vi dữ liệu, đồng ý
│   │   ├── src/Domain/               # thực thể, quy tắc nghiệp vụ, không phụ thuộc framework
│   │   ├── src/Application/          # lệnh và truy vấn theo CQRS
│   │   ├── src/Infrastructure/       # EF Core 10, client gRPC, outbox
│   │   │   └── IdentityProvider/     # cài đặt OfficerIdentityProvider: Keycloak (giai đoạn 1), thư mục cơ quan, SSO thành phố
│   │   ├── src/Api/                  # HTTP cho API Gateway, server gRPC, phân quyền
│   │   ├── src/Jobs/                 # job theo lịch của service này
│   │   └── tests/
│   ├── land-parcel/                  # land-parcel-service; truy vấn PostGIS, hàm SQL sinh MVT, chỉ mục Elasticsearch
│   ├── transaction/                  # transaction-service; máy trạng thái khai báo dạng dữ liệu (ADR-009)
│   ├── pricing/                      # pricing-service; không có Python ở giai đoạn 1 (đề xuất D-05)
│   ├── reporting/                    # reporting-service
│   └── document/                     # document-service; ký số PAdES, xác minh chứng thư, TSA RFC 3161
├── services-go/                      # ba service Go — theo bản Technical Design
│   ├── blockchain/                   # blockchain-service
│   │   └── internal/ledger/          # interface sổ cái + 3 cài đặt: local hash store, besu (go-ethereum, đề xuất D-04), ndachain
│   ├── notification/                 # notification-service
│   └── integration-gateway/          # integration-gateway
│       ├── cmd/gateway/
│       └── internal/connectors/{ilis,vneid,paymentgw,treasury,tax,notary,court,bizreg}/
├── contracts/                        # hợp đồng dùng chung — chỉ subagent contract-owner được sửa
│   ├── proto/                        # .proto cho gọi gRPC giữa service, buf.yaml (ADR-006)
│   ├── events/                       # schema sự kiện: topic Kafka, khoá phân vùng, phiên bản; hàng đợi RabbitMQ, dead letter
│   ├── openapi/                      # OpenAPI 3.1 tách theo service, khớp chương 04
│   └── solidity/                     # smart contract ghi mốc + kiểm thử hợp đồng (ADR-005)
├── db/
│   ├── <schema>/migrations/          # mỗi lược đồ một thư mục: common, identity, land_parcel, transaction,
│   │                                 # pricing, blockchain, document, notification, reporting; V001__init.sql ...
│   ├── shared/migrations/            # vùng dùng chung transaction + land-parcel (ADR-001 hệ quả 2)
│   ├── thu-tu-nap.txt, nap-thu.sh    # thứ tự nạp và nạp thử; gop-schema.sh sinh specs/schema.sql
│   └── README.md                     # nguồn chuẩn enum và lược đồ (từ T0.7)
├── libs/
│   ├── dotnet/                       # outbox, mã lỗi, bộ lọc phạm vi dữ liệu, OpenTelemetry, client gRPC sinh từ contracts/proto
│   └── go/                           # cấu hình, log, OpenTelemetry, Kafka, RabbitMQ, server gRPC
├── mobile/                           # React Native — theo bản Technical Design
├── infra/
│   ├── compose/                      # môi trường phát triển trên máy
│   ├── mocks/                        # giả lập hệ thống ngoài: iLIS, VNeID, Cổng DVCQG, Kho bạc, Thuế, công chứng, CA, TSA, Zalo, SMS
│   ├── gateway/                      # route và plugin Kong hoặc APISIX, cả hai thực thể
│   ├── keycloak/                     # realm dạng mã: realm cán bộ, realm công dân chỉ VNeID (ADR-015)
│   ├── geo-tile/                     # pg_tileserv + hàm SQL sinh MVT
│   ├── etl/                          # Debezium, topic CDC, ETL Data Lake sang ClickHouse
│   ├── besu/                         # mạng Besu 4 validator + 1 boot node cho môi trường thử
│   ├── helm/                         # Helm chart mỗi service; giá trị riêng theo bản triển khai (ADR-013)
│   └── argocd/                       # ApplicationSet theo môi trường
├── specs/                            # schema.sql, openapi.yaml: bản gộp sinh tự động từ db/ và contracts/openapi/ (nguồn chuẩn), không sửa tay; kiểm thử ràng buộc
├── .github/                          # GitHub Actions
└── docs/
```

Repo frontend `GeoAIOT.LandExchange.Frontend` (trước là `web/`) là một ứng dụng Next.js chứa cả ba nhóm route. Gốc repo:

```
GeoAIOT.LandExchange.Frontend/
├── src/                              # React 18 + Next.js 14 — theo bản Technical Design
│   ├── app/(public)/                 # trang không cần đăng nhập: tra cứu, bản đồ, giá đất, hướng dẫn
│   ├── app/(citizen)/                # trang cần VNeID: hồ sơ, thửa đất, thanh toán, tài khoản
│   ├── app/(admin)/                  # cổng quản trị
│   └── design/                       # token và thành phần theo design system chương 08
├── public/
├── tests/
├── scripts/
├── contracts/openapi/                # ảnh chụp hợp đồng OpenAPI
├── Dockerfile                        # build arg PORTAL: citizen-web hoặc admin-web
└── .dockerignore, CI, README
```

Đề xuất của tài liệu này: build thành hai đơn vị triển khai `citizen-web` (nhóm `(public)` và `(citizen)`) và `admin-web` (nhóm `(admin)`) để giữ tách mạng ở mục 2.1 — cổng quản trị không được có mặt trên ingress công khai.

Quy ước đặt tên (đề xuất của tài liệu này, trừ chỗ ghi khác):

| Đối tượng | Quy ước | Ví dụ |
|---|---|---|
| Thư mục service | `kebab-case`, tên service bản chốt bỏ hậu tố `-service`, theo [kế hoạch thực thi](13-ke-hoach-thuc-thi.md) | `services/transaction/` cho `transaction-service`, `services-go/integration-gateway/` |
| Namespace .NET | `PascalCase` theo chuẩn .NET | `Gddd.Transaction.Domain` |
| Lớp, phương thức C# | `PascalCase` | `TransactionCaseService`, `Article55Checker` |
| Package Go | chữ thường một từ theo chuẩn Go | `ledger`, `connectors` |
| Tệp `.proto` | gói theo miền và phiên bản | `gddd.landparcel.v1` |
| Tên sự kiện | `<miền>.<việc đã xảy ra>` ở thể quá khứ | `case.state_changed`, `payment.settled` |
| Bảng và trường | `snake_case` tiếng Anh, số ít cho bảng | `transaction_case`, `verification_check` |
| Tệp di chuyển lược đồ | `V<số>__<mô tả>.sql` trong `db/<schema>/migrations/` | `V001__init.sql` |
| Biến môi trường | `SCREAMING_SNAKE_CASE`, tiền tố theo nhóm | `GDDD_PG_URL`, `GDDD_ILIS_BASE_URL`, `GDDD_BESU_RPC_URL` |
| Topic Kafka cho CDC | `<nguồn>.<lược đồ>.<bảng>` theo quy ước Debezium | `gddd.shared.transaction_case` (bảng `transaction_case` nằm ở schema `shared`) |
| Topic Kafka cho sự kiện nghiệp vụ | `gddd.domain.<tiền tố tên sự kiện>`, đề xuất, hợp đồng ở `contracts/events/catalog.yaml` | `gddd.domain.case`, `gddd.domain.audit` |
| Smart contract | `PascalCase`, một hợp đồng một tệp `.sol` | `AuditAnchor.sol` |

Hai kỷ luật kiểm bằng CI:

1. **Không gọi chéo ngoài hợp đồng.** Mã trong một service chỉ được tham chiếu mã của chính service đó và `libs/` cùng ngôn ngữ. Gọi service khác phải qua client gRPC sinh từ `contracts/proto/`; phát và nhận sự kiện theo schema trong `contracts/events/`; không tự viết đường dẫn.
2. **Không đọc bảng của service khác.** Mỗi service dùng tài khoản cơ sở dữ liệu riêng chỉ có quyền trên lược đồ của mình; vi phạm sẽ lỗi ở tầng cơ sở dữ liệu, không chỉ ở lint. Ngoại lệ duy nhất là vùng lược đồ dùng chung giữa `transaction` và `land_parcel` ở `ADR-001` hệ quả 2 (quyết định D-03), và ngoại lệ đó phải khai báo tường minh trong `db/`.

---

## 8. Công nghệ sử dụng

Mục này chia làm hai phần vì hai phần có hiệu lực khác nhau. Mục 8.1 là **quyết định của chủ đầu tư**, lấy từ bản Technical Design (xác nhận 10/12/2026) và từ bảng công nghệ của bản chốt ở những chỗ bản Technical Design không nói khác. Mục 8.2 là **đề xuất của tài liệu này** về số phiên bản cụ thể mà hai văn bản không nêu, **chưa được chủ đầu tư chốt**. Không được trộn hai bảng này thành một.

### 8.1 Stack theo bản chốt và bản Technical Design của chủ đầu tư

Nguồn: bản Technical Design (bản 05/12/2026, chủ đầu tư xác nhận 10/12/2026; tóm tắt ở [kế hoạch thực thi](13-ke-hoach-thuc-thi.md) mục 13.3) cho techstack, ngôn ngữ từng service và giao tiếp nội bộ; tài liệu phân tích đã chốt (bản chốt), mục 3.1 và 4.5, cho phần còn lại. Cột "Nguồn" nói rõ dòng nào lấy từ văn bản nào. Bảng chỉ sắp lại theo tầng, không thêm công nghệ ngoài hai văn bản.

| Tầng | Công nghệ | Nguồn | Chỗ còn để mở |
|---|---|---|---|
| Presentation — web | React 18 + Next.js 14, repo `GeoAIOT.LandExchange.Frontend` (tách 21/12/2026) | Bản Technical Design | — |
| Presentation — di động | React Native, thư mục `mobile/` | Bản Technical Design (bản chốt nêu React Native hoặc Flutter) | — |
| API Gateway | Kong **hoặc** Apache APISIX, làm xác thực, rate limiting, routing, logging; OpenAPI tách theo service ở `contracts/openapi/` | Bản chốt; bản Technical Design giữ hai lựa chọn | Kong hay APISIX — `[CẦN CHỐT]` mục 2.1 |
| Application — service nghiệp vụ | .NET 10, C# 14, NativeAOT, EF Core 10, mẫu CQRS cho `identity-service`, `land-parcel-service`, `transaction-service`, `pricing-service`, `reporting-service`, `document-service`; thư mục `services/<tên>/` | Bản Technical Design | — |
| Application — service hạ tầng | Go cho `blockchain-service`, `notification-service`, `integration-gateway`; thư mục `services-go/<tên>/`. Thư viện Ethereum: go-ethereum | Bản Technical Design | go-ethereum cho adapter Besu là **đề xuất D-04, chờ xác nhận** (mục 2.3 và mục 1.3 của bản Technical Design nói khác nhau) |
| Application — Python ở `pricing-service` | Bản Technical Design ghi pricing "+ Python" cho mô hình học máy | Bản Technical Design | Không có Python ở giai đoạn 1 — **đề xuất D-05, chờ xác nhận** (khối AI ngoài phạm vi giai đoạn 1) |
| Giao tiếp nội bộ đồng bộ | gRPC, `.proto` dùng chung ở `contracts/proto/` | Bản Technical Design | — |
| Integration | Apache Kafka 3.7 (sự kiện nghiệp vụ, CDC bằng Debezium) **và** RabbitMQ (tác vụ nền, gửi thông báo); schema ở `contracts/events/` | Bản chốt nêu cả hai; bản Technical Design phân vai | — (ranh giới ở `ADR-006`) |
| Data — OLTP | PostgreSQL 16 + PostGIS, HA bằng Patroni + PgBouncer; lược đồ ở `db/<schema>/migrations/` | Bản Technical Design; Patroni + PgBouncer theo bản chốt | Cách tách cơ sở dữ liệu: D-03 đã quyết (`ADR-001`) |
| Data — tìm kiếm | Elasticsearch 8 | Bản Technical Design | — (`ADR-016`) |
| Data — cache | Redis 7 | Bản Technical Design | — |
| Data — lưu trữ đối tượng | MinIO | Bản Technical Design | — (`ADR-007`) |
| Data — OLAP | ClickHouse 24 | Bản Technical Design | — |
| Data — Data Lake | Hadoop **hoặc** MinIO | Bản chốt | Hadoop hay MinIO — `[CẦN CHỐT]` dưới đây |
| Data — ETL | Spark **hoặc** dbt, từ Data Lake sang ClickHouse | Bản chốt | Spark hay dbt — `[CẦN CHỐT]` dưới đây |
| Xác thực | Keycloak tự host; realm cán bộ; realm công dân chỉ có VNeID làm IdP môi giới, không có form mật khẩu; cấu hình ở `infra/keycloak/` | Bản Technical Design; D-08 do chủ đầu tư chốt 10/12/2026 | — (`ADR-015`) |
| Blockchain | Node Hyperledger Besu, đồng thuận IBFT 2.0, smart contract Solidity ở `contracts/solidity/`, mạng thử ở `infra/besu/`; NDAChain SDK từ Phase 3 | Bản chốt mục 4.5; khớp bản Technical Design mục 1.3 và 9.4 | Chu kỳ gom Merkle 10 phút là **đề xuất D-06, chờ xác nhận** (bản Technical Design ghi mỗi 100 khối) |
| Infrastructure | Kubernetes, Helm, ArgoCD, GitHub Actions, Harbor; thư mục `infra/helm/`, `infra/argocd/`, `.github/` | Bản chốt (Kubernetes, ArgoCD, GitHub Actions); bản Technical Design thêm Helm và Harbor | — |
| Giám sát | Prometheus, Grafana, Loki **hoặc** ELK, Jaeger **hoặc** OpenTelemetry | Bản chốt | Loki hay ELK; Jaeger hay OpenTelemetry — `[CẦN CHỐT]` dưới đây |
| Định danh và ký số | VNeID SSO qua Keycloak môi giới; eKYC qua CCCD gắn chip NFC; ký số PKI qua CA được công nhận theo Nghị định 130/2018/NĐ-CP (VNPT-CA, Viettel-CA, BKAV-CA); dấu thời gian TSA theo RFC 3161 | Bản chốt; Keycloak theo bản Technical Design | Chọn CA — `[CẦN CHỐT]` ở `ADR-007`; phạm vi eKYC NFC — `[CẦN CHỐT]` ở mục 3.2 |

`[CẦN CHỐT]` Bốn lựa chọn còn để mở: Kong hay APISIX; Hadoop hay MinIO cho Data Lake; Spark hay dbt; Loki hay ELK cùng Jaeger hay OpenTelemetry. Lựa chọn React Native hay Flutter đã đóng theo bản Technical Design. [Kế hoạch thực thi](13-ke-hoach-thuc-thi.md) mục 13.10 task `T4.1` ghi đường nạp "Debezium → Kafka → MinIO → dbt → ClickHouse"; tài liệu này chưa đối chiếu được đó là lựa chọn của bản Technical Design hay giả định của kế hoạch, nên chưa đóng hai câu hỏi Data Lake và ETL. Mỗi lựa chọn đều ảnh hưởng dự toán và năng lực vận hành, nên phải chốt trước khi lập dự toán hạ tầng chi tiết. Ai trả lời: chủ đầu tư, tham vấn đơn vị quản trị hạ tầng của Sở Nông nghiệp và Môi trường.

Hai công nghệ **không có trong bảng của hai văn bản trên** nhưng vẫn giữ, vì không trái văn bản nào và có căn cứ riêng trong tài liệu này:

| Công nghệ | Căn cứ giữ lại |
|---|---|
| `pg_tileserv`, MapLibre GL JS | Bản chốt giao phần bản đồ cho `land-parcel-service` nhưng không nêu công nghệ bản đồ. Lý do chọn ở `ADR-003` và `ADR-010`: bộ lọc động trên bản đồ buộc tile phải sinh từ truy vấn có tham số |
| Một bản triển khai cho một tỉnh | `ADR-013`, là yêu cầu hợp đồng về khả năng nhân bản. Bản chốt viết cho một tỉnh nên không bàn về nhiều bản triển khai |

Argon2id cho mật khẩu cán bộ lưu trong cơ sở dữ liệu của sàn, trước đây nằm trong bảng này, **đã bỏ**: mật khẩu cán bộ nay do Keycloak quản lý (`ADR-015`).

### 8.2 Phiên bản cụ thể đề xuất `[CẦN CHỐT]`

**Mọi dòng có cột "Nguồn" ghi "đề xuất" là đề xuất của tài liệu này, chưa được chủ đầu tư chốt.** Dòng ghi "bản Technical Design" hoặc "bản chốt" là số phiên bản văn bản đó đã nêu, chép lại để bảng đủ. Mỗi dòng đề xuất có lý do, để người quyết định có căn cứ đối chiếu với năng lực vận hành của thành phố.

| Thành phần | Phiên bản | Nguồn | Lý do hoặc ghi chú |
|---|---|---|---|
| .NET | 10 | Bản Technical Design | Sáu service nghiệp vụ |
| C# | 14 | Bản Technical Design | Đi cùng .NET 10 |
| EF Core | 10 | Bản Technical Design | Truy cập dữ liệu; lược đồ vẫn lấy từ `db/` |
| NativeAOT | theo .NET 10 | Bản Technical Design | Thư viện nào không tương thích biên dịch trước phải thay hoặc ghi rõ ngoại lệ. Ghi chú (T1.C5): EF Core 10, Npgsql.EntityFrameworkCore.PostgreSQL, Confluent.Kafka chưa qua được bản phát hành NativeAOT; người điều hành dự án quyết tạm cho service .NET chạy JIT (`QD-AOT-01`, [kế hoạch thực thi](13-ke-hoach-thuc-thi.md) mục 13.2), chủ đầu tư quyết lại ở [việc cần chốt](12-viec-can-chot.md) `CC-126`. Quyết định NativeAOT của bản Technical Design giữ nguyên ở đây |
| Go | 1.23 trở lên | Đề xuất | `blockchain-service`, `notification-service`, `integration-gateway`: mức dùng bộ nhớ ổn định, nhiều kết nối ra ngoài, dễ đóng gói tĩnh |
| go-ethereum | bản hiện hành tương thích Besu v24.x | Đề xuất D-04, chờ xác nhận | Client JSON-RPC và ABI cho adapter Besu |
| gRPC, Protocol Buffers | proto3; `buf` cho lint và kiểm phá tương thích | Đề xuất (gRPC theo bản Technical Design) | Hợp đồng ở `contracts/proto/` |
| Node.js | 22 LTS | Đề xuất | Chỉ cho build và chạy repo `GeoAIOT.LandExchange.Frontend`, công cụ của `mobile/`; không còn service nghiệp vụ nào chạy Node.js |
| TypeScript | 5.6 | Đề xuất | `GeoAIOT.LandExchange.Frontend` và `mobile/` |
| React | 18 | Bản Technical Design | `GeoAIOT.LandExchange.Frontend` |
| Next.js | 14 | Bản Technical Design | Render phía server cho trang công khai (tra cứu, chi tiết thửa) để tra cứu được bằng công cụ tìm kiếm và tải nhanh trên mạng chậm |
| React Native | bản hiện hành | Đề xuất (React Native theo bản Technical Design) | `mobile/` |
| PostgreSQL | 16 | Bản Technical Design | `ADR-003`. Có `MERGE`, phân vùng tốt, replica logic cho CDC |
| PostGIS | 3.4 | Đề xuất | Hàm `ST_AsMVT`, `ST_ClusterDBSCAN` dùng ở `ADR-010` |
| pgcrypto | theo PostgreSQL 16 | Đề xuất | Mã hoá mức cột ở `ADR-011` |
| Patroni + PgBouncer | bản hiện hành | Đề xuất (công cụ theo bản chốt) | PgBouncer cần vì chín service nhân nhiều bản sẽ mở nhiều kết nối |
| Keycloak | bản hiện hành có hỗ trợ dài hạn | Đề xuất (Keycloak theo bản Technical Design) | `ADR-015`. Băm mật khẩu cán bộ theo chính sách của Keycloak; tham số do task `T0.2` ghi ở [bảo mật](09-bao-mat.md) |
| Elasticsearch | 8 | Bản Technical Design | `ADR-016` |
| pg_tileserv | 1.0 | Đề xuất | Sinh ô ảnh vector từ hàm SQL, `ADR-010` |
| ClickHouse | 24 (đề xuất bản 24.8 LTS) | Bản Technical Design; số bản nhỏ là đề xuất | `ADR-004` |
| Redis | 7 (đề xuất bản 7.4) | Bản Technical Design; số bản nhỏ là đề xuất | Cache ô ảnh và tra cứu, giới hạn tần suất |
| RabbitMQ | 4.1 | Đề xuất | `ADR-006`, phần tác vụ nền và gửi thông báo. Hàng đợi quorum, mỗi hàng đợi khai delivery_limit tường minh (5 với hàng đợi có dead letter, -1 với hàng đợi đọc dead letter) theo `contracts/events/rabbitmq.yaml`, không dựa vào mặc định 20 lần giao lại của bản 4.x |
| Apache Kafka | 3.7, chạy chế độ KRaft | Bản Technical Design; KRaft là đề xuất | `ADR-006`. KRaft để không phải vận hành thêm ZooKeeper |
| Debezium | 2.7 | Đề xuất | CDC PostgreSQL sang Kafka |
| MinIO | RELEASE.2024-08 trở lên | Đề xuất (MinIO theo bản Technical Design) | Lưu tệp tương thích S3, có object lock, `ADR-007` |
| Hyperledger Besu | v24.x | Bản chốt | `ADR-005` |
| Solidity | 0.8.x | Đề xuất | Tương thích EVM, là điều kiện di trú sang NDAChain |
| Ubuntu cho validator | 22.04 LTS | Bản chốt | Cấu hình node theo `ADR-005` |
| Kubernetes | 1.30 | Đề xuất | Nền triển khai, hỗ trợ NetworkPolicy đầy đủ |
| Helm | 3 | Đề xuất (Helm theo bản Technical Design) | Chart mỗi service ở `infra/helm/` |
| ArgoCD | 2.12 | Đề xuất | GitOps |
| Harbor | bản hiện hành | Đề xuất (Harbor theo bản Technical Design) | Kho ảnh container nội bộ, quét lỗ hổng, lưu chữ ký cosign |
| GitHub Actions | — | Bản chốt | Tích hợp liên tục |
| MapLibre GL JS | 4.x | Đề xuất | Bản đồ phía trình duyệt, giấy phép mở |
| Be Vietnam Pro | — | Design system | Phông chữ hỗ trợ đủ dấu tiếng Việt |
| Prometheus + Grafana + Loki + OpenTelemetry | — | Đề xuất chọn trong hai cặp lựa chọn của bản chốt | Chọn Loki và OpenTelemetry vì nhẹ hơn ELK và vì OpenTelemetry là chuẩn thu thập chung, Jaeger chỉ là một bộ hiển thị trace. Nếu chủ đầu tư chọn ELK thì vẫn phải tách cụm nhật ký kỹ thuật khỏi cụm Elasticsearch phục vụ tìm kiếm nghiệp vụ (`ADR-016`) |

`[CẦN CHỐT]` Chủ đầu tư xác nhận hoặc thay các dòng "đề xuất" của bảng 8.2. Cần chốt trước khi dựng môi trường `dev`, vì đổi phiên bản lớn sau khi đã có mã nguồn là việc tốn kém. Ai trả lời: chủ đầu tư, tham vấn đơn vị quản trị hạ tầng.

### 8.3 Ánh xạ yêu cầu an toàn thông tin

Yêu cầu an toàn theo TCVN 11930:2017 và ISO/IEC 27001 được cụ thể hoá thành: xác thực hai yếu tố bắt buộc cho mọi tài khoản cán bộ trong realm cán bộ của Keycloak tự host, mật khẩu cán bộ do Keycloak quản lý và không nằm trong lược đồ nghiệp vụ của sàn (`ADR-015`), giới hạn dải IP mạng cơ quan cho cổng quản trị, ký số PKI qua CA được công nhận theo Nghị định 130/2018/NĐ-CP kèm dấu thời gian TSA theo RFC 3161 khi duyệt, phê duyệt trước khi kết xuất quá 500 bản ghi, rà soát quyền định kỳ 6 tháng, tài khoản cán bộ có thời hạn hiệu lực, nhật ký kiểm toán bất biến có ghi mốc lên sổ cái, mã hoá dữ liệu cá nhân ở mức cột. Các biện pháp này đã có chỗ trong [mô hình dữ liệu](03-mo-hinh-du-lieu.md) và [đặc tả API](04-api.md).

---

## 9. Ghi chú về quyết định giao diện có ảnh hưởng tới kiến trúc

Cổng quản trị dùng cỡ chữ 11px ở các bảng dày. Đây là **quyết định có chủ ý**: cán bộ xác thực xử lý hàng trăm hồ sơ mỗi ngày trên màn hình lớn, và việc thấy nhiều dòng cùng lúc giảm số lần cuộn và số lần mở lại hồ sơ.

Rủi ro phải nêu rõ: nếu thành phố áp chuẩn tiếp cận chung (ví dụ yêu cầu cỡ chữ tối thiểu theo WCAG 2.1 AA cho mọi hệ thống dùng ngân sách nhà nước) thì cổng quản trị không đạt. Phương án dự phòng đã tính trong kiến trúc giao diện: `GeoAIOT.LandExchange.Frontend/src/design/` khai báo mật độ bảng bằng biến `--table-density` với ba mức (`compact` 11px, `default` 13px, `comfortable` 15px), lưu theo từng tài khoản cán bộ trong `officer.ui_preferences`. Đổi chuẩn thì đổi giá trị mặc định, không phải viết lại giao diện.

`[CẦN CHỐT]` Thành phố có áp chuẩn tiếp cận cho cổng quản trị nội bộ hay chỉ cho cổng công dân? Ai trả lời: Sở Nông nghiệp và Môi trường, tham chiếu quy định về tiếp cận thông tin của thành phố.

---

## 10. Lịch sử thay đổi

| Ngày | Thay đổi | Căn cứ |
|---|---|---|
| 10/12/2026 | Đổi stack tầng ứng dụng từ NestJS/TypeScript, Go và Java Spring Boot sang .NET 10 (C# 14, NativeAOT, EF Core 10, CQRS) cho sáu service nghiệp vụ và Go cho `blockchain-service`, `notification-service`, `integration-gateway`. Trước đây tài liệu đề xuất NestJS cho sáu service và Java Spring Boot cho `document-service`; nay bỏ cả hai | Theo bản Technical Design của chủ đầu tư, xác nhận 10/12/2026 ([kế hoạch thực thi](13-ke-hoach-thuc-thi.md) mục 13.1, 13.3), task `T0.1` |
| 10/12/2026 | Thêm gRPC cho gọi đồng bộ giữa service; Kafka mang sự kiện nghiệp vụ và CDC, RabbitMQ mang tác vụ nền và gửi thông báo (`ADR-006` viết lại) | Theo bản Technical Design |
| 10/12/2026 | Thêm Keycloak tự host (`ADR-015`, thay phần lưu mật khẩu của `ADR-014`) và Elasticsearch 8 (`ADR-016`) | Theo bản Technical Design; D-08 |
| 10/12/2026 | Ứng dụng di động chốt React Native; web React 18 + Next.js 14; thêm Helm và Harbor | Theo bản Technical Design |
| 10/12/2026 | Cây mã nguồn mục 7 đổi sang `services/`, `services-go/`, `contracts/`, `db/<schema>/migrations/`, `libs/`, `infra/`, `web/`, `mobile/`; bỏ `apps/`, `platform/`, `packages/`, `deploy/` và công cụ di chuyển lược đồ chạy trên Node.js | Thư mục cấp một theo [kế hoạch thực thi](13-ke-hoach-thuc-thi.md) mục 13.3; cây chi tiết là đề xuất |
| 10/12/2026 | Ghi kết quả D-02, D-03 vào `ADR-009`, `ADR-001`; ghi D-04, D-05, D-06 là đề xuất chờ xác nhận | [Kế hoạch thực thi](13-ke-hoach-thuc-thi.md) mục 13.2 |
| 21/12/2026 | Frontend web tách sang repo riêng `Milkyway94/GeoAIOT.LandExchange.Frontend` (giữ lịch sử git); `web/` và `infra/web/` rời monorepo. Gốc repo frontend gồm `src/`, `public/`, `tests/`, `scripts/`, ảnh chụp `contracts/openapi/`, `Dockerfile` (build arg `PORTAL` cho `citizen-web`/`admin-web`), `.dockerignore`, CI, `README`; compose dựng web từ repo đó qua `FRONTEND_DIR`. Các mục 10/12/2026 ở trên giữ nguyên làm bản ghi lịch sử | Tách repo ngày 21/12/2026 (quyết định vận hành; không đổi nội dung thiết kế) |
