# Chương 07 — Danh sách màn hình, route và điều hướng

File này trả lời câu hỏi: hệ thống có những màn hình nào, mỗi màn hình đặt ở đường dẫn nào, vai trò nào vào được, gọi những API nào, và phải xử lý trạng thái rỗng cùng trạng thái lỗi ra sao. Người cần đọc: lập trình viên giao diện, người viết đặc tả API, và người nghiệm thu từng màn hình theo thiết kế đã chốt.

Tên vai trò và mã quyền lấy từ [chương phân quyền](06-phan-quyen.md), bộ mã quyền chuẩn ở mục 2.8 của chương đó. Trạng thái hồ sơ và điều kiện hành động lấy từ [chương nghiệp vụ](01-nghiep-vu.md).

**Đường dẫn API trong chương này khớp một đối một với `../specs/openapi.yaml`.** Trước đợt này chương này dùng một bộ đường dẫn quy ước riêng (tiền tố `/public/`, `/me/cases/:case_code`, `/admin/cases/:case_code/eligibility/:condition_code/decide`), lệch với đặc tả ở 154 chỗ. Đã sửa toàn bộ theo `../specs/openapi.yaml`, vì tệp đó và [chương đặc tả API](04-api.md) vừa được đối chiếu khớp 1-1. Quy ước viết: đường dẫn API đặt tham số trong ngoặc nhọn đúng như đặc tả, còn route của giao diện đặt tham số sau dấu hai chấm theo cú pháp bộ định tuyến phía trình duyệt. Hợp đồng chi tiết (tham số, kiểu dữ liệu, mã lỗi) thuộc [chương đặc tả API](04-api.md); chương này chỉ nói màn hình nào gọi endpoint nào.

---

## 1. Kiểm kê màn hình

Thiết kế đã chốt gồm **43 màn hình máy tính có artboard (22 cổng công dân + 21 cổng quản trị) và 15 bản điện thoại**. Bản điện thoại là bản thu gọn của màn hình cổng công dân tương ứng, không phải màn hình nghiệp vụ mới. Chương này kiểm kê **45 màn hình nghiệp vụ máy tính phải hiện thực và nghiệm thu** (23 cổng công dân + 22 cổng quản trị): 43 màn có artboard, cộng hai màn chưa có artboard là **C-23 Sổ cái minh bạch** (`/so-cai`, đề xuất của tài liệu từ thiết kế 2026-12-18) và **A-22 Xử lý phản ánh, kiến nghị, khiếu nại, tố cáo** (`/admin/phan-anh`, đề xuất của tài liệu, chờ artboard theo `CC-236`).

Bộ thiết kế có đủ 58 tệp `.dc.html`: 43 màn hình máy tính và 15 bản điện thoại. Mọi màn hình trong chương này đều đã có tệp thiết kế, không còn màn hình nào thiếu tệp, trừ hai màn chưa có artboard là C-23 và A-22 nói trên. Bốn bản điện thoại từng thiếu (`M-MapSearch.dc.html`, `M-Guide.dc.html`, `M-Complaints.dc.html`, `M-Legal.dc.html`) đã được thiết kế bổ sung.

15 màn hình của chín nhóm chức năng bổ sung (QĐ-6) đã thiết kế xong trong đợt này và **đã có trong bảng kiểm kê dưới đây**: 9 màn hình cổng quản trị (`A-13` đến `A-21`) và 6 màn hình cổng công dân (`C-17` đến `C-22`). Xem [tổng quan](00-tong-quan.md) và [kế hoạch](11-ke-hoach.md) mục 11.1. Các endpoint của chín nhóm đó (`/admin/privacy-requests`, `/admin/retention-policies`, `/admin/retention-due-items`, `/admin/news`, `/admin/periodic-reports`, `/admin/data-quality/thresholds`, `/admin/me/sessions`) thuộc 15 màn hình này; chúng không còn là endpoint chưa có màn hình. Màn `C-23` là màn thêm riêng theo thiết kế Sổ cái minh bạch, không thuộc 15 màn hình của chín nhóm.

Hồ sơ thiết kế còn một artboard rỗng do người dùng tự tạo (`Artboard-w923`) chỉ tồn tại trong tệp canvas, không có tệp `.dc.html` và không phải màn hình nghiệp vụ. Chương này không kiểm kê artboard đó, nên 59 artboard trên canvas tương ứng 58 tệp thiết kế.

---

## 2. Cổng công dân (23 màn hình)

Thanh điều hướng 7 mục: Trang chủ (`/`), Tra cứu (`/tra-cuu`), Bản đồ (`/ban-do`), Sổ cái (`/so-cai`), Thửa đất của tôi (`/thua-dat-cua-toi`), Hồ sơ của tôi (`/ho-so`), Hướng dẫn (`/huong-dan`). Màn hình Tài khoản vào từ khối người dùng ở góc phải, không chiếm một mục trên thanh điều hướng. Route `/ho-so` của mục thứ sáu là đề xuất của tài liệu (task T1.C2), xem `C-07` bên dưới. Mục “Sổ cái” (`/so-cai`) là thay đổi theo yêu cầu chủ dự án ngày 21/12/2026.

Ba trang công khai mới là Tin tức và thông báo (`C-22`), Tra cứu mã xác minh (`C-21`) và Sổ cái minh bạch (`C-23`): `C-22` và `C-21` không chiếm mục trên thanh điều hướng (vào từ trang chủ, từ chân trang, và `C-23` còn từ liên kết trong phần giải thích của `/tra-cuu-ma-xac-minh`); `C-23` có mục “Sổ cái” trên thanh điều hướng chính của cổng công dân (máy tính; dưới 1024px thanh ngang ẩn theo thiết kế điện thoại, vẫn vào được từ liên kết trong `C-21` và chân trang), đồng thời giữ lối vào từ `C-21` và chân trang. Thay đổi này theo yêu cầu chủ dự án ngày 21/12/2026. Bốn màn hình nộp hồ sơ theo hình thức giao dịch (`C-09`, `C-18`, `C-19`, `C-20`) chỉ vào được qua màn hình chọn hình thức giao dịch (`C-17`).

| # | Tệp thiết kế | Màn hình | Route | Vai trò vào được | Mã quyền chính |
|---|---|---|---|---|---|
| C-01 | `Main.dc.html` | Trang chủ | `/` | Công khai | `listing.read_public`, `news.read_public` |
| C-02 | `Search.dc.html` | Tra cứu tin rao bán | `/tra-cuu` | Công khai | `listing.read_public` |
| C-03 | `MapSearch.dc.html` | Bản đồ đất đai | `/ban-do` | Công khai | `listing.read_public` |
| C-04 | `PropertyDetail.dc.html` | Chi tiết thửa đất và tin rao bán | `/tin/:id` | Công khai | `listing.read_public`, `parcel.read` |
| C-05 | `Login.dc.html` | Đăng nhập | `/dang-nhap` | Công khai | — (trang công khai, không kiểm quyền) |
| C-06 | `Onboarding.dc.html` | Hoàn thiện hồ sơ lần đầu | `/hoan-thien-ho-so` | `citizen`, `organization_rep` chưa hoàn thiện | `account.identity.read`, `account.contact.update`, `authorization.manage` |
| C-07 | `CitizenDashboard.dc.html` | Bảng điều khiển công dân; danh sách Hồ sơ của tôi | `/tong-quan`, `/ho-so` | `citizen`, `organization_rep` | `case.list` |
| C-08 | `MyParcels.dc.html` | Thửa đất của tôi | `/thua-dat-cua-toi` | `citizen`, `organization_rep` | `parcel.read` |
| C-09 | `SubmitTransaction.dc.html` | Nộp hồ sơ chuyển nhượng và tặng cho | `/ho-so/tao` | `citizen`, `organization_rep` | `case.create` |
| C-10 | `CitizenCaseDetail.dc.html` | Chi tiết hồ sơ của tôi | `/ho-so/:case_code` | `citizen`, `organization_rep` (chủ hồ sơ hoặc được uỷ quyền) | `case.read`, `case.document.download`, `case.withdraw` |
| C-11 | `Payment.dc.html` | Nộp nghĩa vụ tài chính và đặt cọc | `/ho-so/:case_code/thanh-toan` | `citizen`, `organization_rep` | `payment.submit`, `escrow.read` |
| C-12 | `LandPriceLookup.dc.html` | Tra giá đất | `/gia-dat` | Công khai | — (trang công khai, không kiểm quyền) |
| C-13 | `Guide.dc.html` | Hướng dẫn và thủ tục | `/huong-dan` | Công khai | `news.read_public` |
| C-14 | `Complaints.dc.html` | Phản ánh, kiến nghị, khiếu nại | `/phan-anh` | `citizen`, `organization_rep` | `complaint.create` |
| C-15 | `Account.dc.html` | Tài khoản | `/tai-khoan` | `citizen`, `organization_rep` | `account.identity.read`, `account.contact.update`, `privacy.data.read`, `privacy.data.export`, `privacy.consent.withdraw`, `privacy.data.erase_request`, `privacy.request.list`, `authorization.manage`, `session.read_own`, `session.revoke_own` |
| C-16 | `Legal.dc.html` | Điều khoản và chính sách | `/dieu-khoan` | Công khai | — (trang công khai, không kiểm quyền) |
| C-17 | `TransactionTypeSelect.dc.html` | Chọn hình thức giao dịch | `/ho-so/chon-hinh-thuc` | `citizen`, `organization_rep` | `case.create`, `parcel.read` |
| C-18 | `SubmitMortgage.dc.html` | Nộp hồ sơ thế chấp | `/ho-so/tao/the-chap` | `citizen`, `organization_rep` | `case.create` |
| C-19 | `SubmitInheritance.dc.html` | Nộp hồ sơ thừa kế | `/ho-so/tao/thua-ke` | `citizen`, `organization_rep` | `case.create` |
| C-20 | `SubmitLease.dc.html` | Nộp hồ sơ cho thuê | `/ho-so/tao/cho-thue` | `citizen`, `organization_rep` | `case.create` |
| C-21 | `VerifyCode.dc.html` | Tra cứu mã xác minh | `/tra-cuu-ma-xac-minh` | Công khai, không cần đăng nhập | — (không có mã quyền, xem [phân quyền](06-phan-quyen.md) mục 2.7) |
| C-22 | `News.dc.html` | Tin tức và thông báo | `/tin-tuc`, `/tin-tuc/:slug` | Công khai | `news.read_public` |
| C-23 | — (chưa có artboard; đề xuất của tài liệu từ thiết kế Sổ cái minh bạch, 2026-12-18) | Sổ cái minh bạch | `/so-cai` | Công khai, không cần đăng nhập | — (không có mã quyền, xem [phân quyền](06-phan-quyen.md) mục 2.7) |

### Tám bước hiển thị và bảy bước nghiệp vụ

Trang chủ (`C-01`, dòng "8 bước hoàn tất giao dịch"), `C-10`, `C-17` và hai màn quản trị `A-02`, `A-03` hiển thị tiến trình hồ sơ thành **8 bước**, còn [nghiệp vụ](01-nghiep-vu.md) mục 1 mô tả **quy trình 7 bước**. Hai cách đếm là của cùng một quy trình; số bước nghiệp vụ không đổi. Bảng dưới đây chép từ [nghiệp vụ](01-nghiep-vu.md) mục 1, gốc ánh xạ bước hiển thị và `case_state` là [mô hình dữ liệu](03-mo-hinh-du-lieu.md) mục 6.1; giao diện tính bước hiển thị từ `case_state` (và `step_no`) trả về trong phản hồi, không tự suy luận.

| Bước hiển thị | Nhãn trên `Main`, `CaseDetail`, `TransactionCases` | Nhãn trên `CitizenCaseDetail`, `TransactionTypeSelect` | Bước nghiệp vụ ([nghiệp vụ](01-nghiep-vu.md) mục 1) | `case_state` khi hồ sơ đang ở bước hiển thị đó |
|---|---|---|---|---|
| 1 | Nháp | Lập hồ sơ | Bước 1 — phần khai | `draft` |
| 2 | Gửi duyệt | Cơ quan tiếp nhận | Cuối bước 1 (ký số và gửi) và bước 2 — tiếp nhận | `submitted`, `received` |
| 3 | Xác thực PL | Xác thực pháp lý | Bước 3 | `verifying`, `pending_leader_approval` |
| 4 | Đăng sàn | Công bố trên sàn, công bố tin rao bán | Bước 4 | `published` |
| 5 | Đặt cọc | Đặt cọc, đặt cọc qua sàn | Bước 5 | `deposit_held` |
| 6 | Ký hợp đồng | Công chứng hợp đồng | Bước 6 | `contract_signing` |
| 7 | Đăng bộ | Nộp thuế và đăng bộ | Bước 7 — phần nộp nghĩa vụ tài chính, đăng bộ | `registering` |
| 8 | Hoàn tất | Nhận GCN mới | Bước 7 — kết quả | `completed` |

`awaiting_supplement`, `suspended` hiển thị tại bước nơi hồ sơ đang dừng kèm nhãn trạng thái; `rejected`, `returned`, `cancelled` hiển thị tại bước nơi hồ sơ đóng, mỗi trạng thái một nhãn riêng. Bốn hình thức không phải chuyển nhượng không có bước 4 và bước 5; giao diện đánh số lại thành 6 bước như `TransactionTypeSelect.dc.html`. Chọn bộ nhãn nào cho cổng nào là `CC-118` ở [việc cần chốt](12-viec-can-chot.md); tới khi chốt, mỗi màn dùng đúng bộ nhãn trên artboard của nó.

### Chi tiết từng màn hình

**C-01 — Trang chủ (`/`)**
Mục đích: cửa vào công khai. Ô tra cứu theo địa chỉ, số tờ bản đồ và số thửa, hoặc mã hồ sơ; lối tắt tới 6 nhóm dịch vụ; tin rao bán mới; số liệu tổng hợp.
API, khớp một đối một với `../specs/openapi.yaml` (đường dẫn gốc `/api/v1`):

```http
GET /api/v1/listings?sort=-published_at&page_size=6
GET /api/v1/news?category=announcement&page_size=3
GET /api/v1/digitization-coverage
```
Khối "Phạm vi triển khai" (theo ba địa bàn trước sắp xếp và theo phường, xã có tỷ lệ số hoá cao nhất) và ba chỉ số của khối số liệu tổng hợp (thửa đất đã số hoá, phường và xã triển khai, tỷ lệ số hoá) lấy từ `GET /api/v1/digitization-coverage` của `reporting-service`; endpoint này là đề xuất của tài liệu, thêm ở task T1.C2. Mẫu số của tỷ lệ số hoá còn `[CẦN CHỐT]` theo D-07 và `CC-39`: tới khi chốt, tỷ lệ hiển thị dấu gạch, không hiển thị con số minh hoạ của artboard. Chỉ số "giao dịch trên sàn" chưa có định nghĩa nên chưa có endpoint (`CC-131` ở [việc cần chốt](12-viec-can-chot.md)), xem mục 2 của bảng endpoint còn thiếu ở cuối mục này. Trang chủ không gọi `GET /api/v1/market-prices`: artboard `Main.dc.html` không có khối giá giao dịch; giá giao dịch thực tế nằm ở `C-12`.
Trạng thái rỗng: không có tin rao bán nào thì ẩn khối tin mới, không hiển thị khối trống. Số liệu tổng hợp chưa tính được thì hiển thị dấu gạch, không hiển thị số 0.
Trạng thái lỗi: API số liệu lỗi thì vẫn dựng trang và ô tra cứu, chỉ khối số liệu báo không tải được kèm nút thử lại. Không để lỗi một khối làm trắng cả trang.

**C-02 — Tra cứu tin rao bán (`/tra-cuu`)**
Mục đích: tìm tin rao bán theo phường hoặc xã, loại đất, khoảng giá, khoảng diện tích. Bộ lọc phường, xã nhóm theo địa bàn trước sáp nhập để người dân quen địa danh cũ tìm được.
API, khớp một đối một với `../specs/openapi.yaml` (đường dẫn gốc `/api/v1`):

```http
GET /api/v1/listings
GET /api/v1/map/geocode
GET /api/v1/admin-units
GET /api/v1/land-types
```

Danh sách lựa chọn phường, xã (nhóm theo địa bàn trước sắp xếp) và loại đất của bộ lọc lấy từ hai danh mục công khai `GET /api/v1/admin-units` và `GET /api/v1/land-types` của `land-parcel-service` (đề xuất của tài liệu, task T1.C6); `/admin-units` là đường dẫn công khai, không thuộc cổng quản trị. Toàn bộ tham số lọc, sắp xếp và phân trang của `GET /api/v1/listings` nằm ở [đặc tả API](04-api.md) mục 3.3; chương này không nhắc lại. Hai điểm màn hình cần biết: bộ lọc nhóm phường, xã theo địa bàn trước sắp xếp là một tham số của chính endpoint này, không phải một endpoint riêng; và bộ lọc chỉ lấy tin đã đạt đủ 4 điều kiện Điều 55 cũng là một tham số.
Trạng thái rỗng: không có kết quả thì nêu rõ bộ lọc nào đang áp và gợi ý nới lỏng, kèm nút xoá bộ lọc. Không hiển thị bảng trống.
Trạng thái lỗi: lỗi tải kết quả thì giữ nguyên bộ lọc đã chọn và báo lỗi tại vùng kết quả, không đặt lại bộ lọc.

**C-03 — Bản đồ đất đai (`/ban-do`)**
Mục đích: xem thửa đất đang rao bán trên bản đồ với 5 lớp bật tắt được: thửa đất đang rao bán, ranh giới phường và xã, quy hoạch sử dụng đất, bản đồ giá đất theo vùng, ảnh vệ tinh. Hiển thị pin giá, gom cụm khi nhiều thửa gần nhau, chú giải 4 mức trạng thái.
API, khớp một đối một với `../specs/openapi.yaml` (đường dẫn gốc `/api/v1`):

```http
GET /api/v1/tiles/listings/{z}/{x}/{y}.mvt
GET /api/v1/tiles/admin-units/{z}/{x}/{y}.mvt
GET /api/v1/tiles/planning/{z}/{x}/{y}.mvt
GET /api/v1/tiles/price-zones/{z}/{x}/{y}.mvt
GET /api/v1/tiles/parcels/{z}/{x}/{y}.mvt
GET /api/v1/map/clusters
GET /api/v1/map/geocode
GET /api/v1/listings/{id}
GET /api/v1/land-types
```

Ba lớp tin rao bán, ranh giới phường xã và hình học thửa do pg_tileserv phục vụ qua gateway; lớp quy hoạch và lớp vùng giá chưa có nguồn tile ([đặc tả API](04-api.md) mục 1.9, đoạn "Tile bản đồ"), nên tới khi chốt hai lớp đó hiển thị là không tải được theo trạng thái lỗi dưới đây, không vẽ dữ liệu minh hoạ. Chú giải trạng thái của pin và cụm lấy từ trạng thái tin trong phản hồi `GET /api/v1/map/clusters` ([đặc tả API](04-api.md) mục 3.4, QT-M5). Lớp ảnh vệ tinh là lớp nền của dịch vụ bản đồ ngoài, không phải endpoint của sàn.
Trạng thái rỗng: khung nhìn không có thửa đất nào thì hiển thị nhắc thu nhỏ hoặc di chuyển bản đồ, không để bản đồ im lặng.
Trạng thái lỗi: một lớp lỗi thì tắt lớp đó và ghi rõ lớp nào không tải được, các lớp còn lại vẫn hiển thị. Lớp nền lỗi thì hiển thị khung xám kèm thông báo, không để màn hình trắng.

**C-04 — Chi tiết thửa đất và tin rao bán (`/tin/:id`)**
Mục đích: thông tin pháp lý thửa đất, kết quả 4 điều kiện Điều 55 kèm ngày và đơn vị xác thực, tiến trình giao dịch, mốc ghi trên chuỗi khối, liên hệ người đăng.
API, khớp một đối một với `../specs/openapi.yaml` (đường dẫn gốc `/api/v1`):

```http
GET /api/v1/listings/{id}
GET /api/v1/listings/{id}/similar
POST /api/v1/listings/{id}/views
GET /api/v1/parcels/{parcel_code}
GET /api/v1/map/parcels/{parcel_code}/planning
GET /api/v1/verification-codes/{verification_code}
```

Route dùng `id` của tin (uuid), không dùng mã tin: bảng `listing` không có cột mã tin, và đường dẫn API là `GET /api/v1/listings/{id}` (task T1.C6). Kết quả 4 điều kiện Điều 55, kiểm bổ sung thứ năm "không bị hạn chế quyền" (mảng riêng, không cộng vào số khoản đạt) và mốc ghi trên chuỗi khối nằm **trong phản hồi** của `GET /api/v1/listings/{id}`, không có endpoint riêng. Khối mốc dùng lược đồ công khai chỉ gồm trạng thái, mã xác minh và thời điểm ghi mốc ([đặc tả API](04-api.md) mục 3.3, QT-L5): chưa ghi mốc thì mã xác minh rỗng và màn hình hiện "đang chờ ghi mốc", **không bao giờ hiển thị mã giả**; nguồn của mã xác minh còn `CC-103`. Cổng công dân có màn riêng `C-23` Sổ cái minh bạch (`/so-cai`) xem số khối, `tx_hash` và `merkle_root` của lô Besu đã xác nhận theo bộ trường công khai đã lọc ([API](04-api.md) mục 3.13b); khối mốc trên trang chi tiết tin vẫn chỉ ba trường và vẫn cấm nội dung hồ sơ/PII/người thực hiện. Khối tin tương đồng dùng `/similar` với điều kiện lọc cố định, **không** phải gợi ý tìm kiếm bằng mô hình (QĐ-2).
Trạng thái rỗng: tin đã gỡ hoặc đã hết hạn thì hiển thị trang với nhãn "tin không còn hiệu lực" và lối sang tra cứu, không trả lỗi 404 trần.
Trạng thái lỗi: không tra được mốc chuỗi khối thì hiển thị mã xác minh kèm ghi chú chưa đối chiếu được, không ẩn khối đi. Không bao giờ hiển thị điều kiện `manual_check` thành đã đạt.

**C-05 — Đăng nhập (`/dang-nhap`)**
Mục đích: đăng nhập bằng VNeID. Theo bản chốt D-08, Keycloak tự host làm IdP môi giới: nút đăng nhập chuyển sang realm công dân của Keycloak, realm này chuyển thẳng sang VNeID, công dân không thấy form nào của Keycloak ([API](04-api.md) mục 2.1).
API, khớp một đối một với `../specs/openapi.yaml` (đường dẫn gốc `/api/v1`):

```http
GET  /api/v1/auth/vneid/authorize-url
POST /api/v1/auth/vneid/callback
POST /api/v1/auth/refresh
POST /api/v1/auth/logout
```
Quay về sau đăng nhập (đề xuất của tài liệu, task T2.C12, [API](04-api.md) `QT-VR1`–`QT-VR4`): `redirect_uri` gửi cho `authorize-url` luôn là `<origin>/dang-nhap/xu-ly`, không kèm tham số; trang `/dang-nhap/xu-ly` nhận `code`, `state`, so `state`, gọi `callback`, rồi chuyển tới đích quay lại đã lưu phía trình duyệt cùng `state` (đích lấy từ tham số `quay_lai` của `/dang-nhap`, chỉ nhận đường dẫn nội bộ, không đạt thì `/tong-quan`).
Trạng thái lỗi: VNeID không phản hồi thì nêu rõ đây là lỗi của hệ thống định danh, kèm thời điểm thử lại, và không gợi ý cách đăng nhập khác. Mức định danh thấp hơn mức 2 thì chặn và hướng dẫn nâng mức trên ứng dụng VNeID. Không có đường "quên mật khẩu", không có đường đăng ký bằng email.
Artboard `Login.dc.html` còn vẽ bốn đường đăng nhập. Theo bản chốt D-08 ([phân quyền](06-phan-quyen.md) mục 5.1): cổng công dân chỉ có đường VNeID; đường VNeID và đường Cổng Dịch vụ công quốc gia bỏ khỏi cổng quản trị; cán bộ đăng nhập trên trang của realm cán bộ trên Keycloak, không qua màn hình nào của sàn và không qua đường dẫn API nào của sàn; chữ ký số và USB Token là công cụ ký, không phải đường đăng nhập. Khi dựng màn hình, chỉ dựng đường VNeID.

**C-06 — Hoàn thiện hồ sơ lần đầu (`/hoan-thien-ho-so`)**
Mục đích: ba bước — xác thực VNeID (đã xong), khai liên hệ và tư cách tham gia (cá nhân, người đại diện tổ chức, người được uỷ quyền), xác nhận điều khoản và đồng ý xử lý dữ liệu cá nhân.
API, khớp một đối một với `../specs/openapi.yaml` (đường dẫn gốc `/api/v1`):

```http
GET   /api/v1/me
POST  /api/v1/me/onboarding
PATCH /api/v1/me/contact
GET   /api/v1/me/consents
POST  /api/v1/me/consents
POST  /api/v1/me/delegations
```

Thông tin định danh và tổ chức mà người đó đại diện nằm trong phản hồi của `GET /api/v1/me`; kênh nhận thông báo đặt bằng `PATCH /api/v1/me/contact`. Không có endpoint riêng cho hai việc này.
Trạng thái rỗng: không phát hiện tổ chức nào trên VNeID thì ẩn lựa chọn người đại diện tổ chức và nêu rõ lý do.
Trạng thái lỗi: không đọc được thông tin định danh thì chặn tiếp tục, vì toàn bộ luồng dựa trên dữ liệu này. Trường định danh luôn ở chế độ chỉ đọc, kèm câu chỉ dẫn sửa trên ứng dụng VNeID. Thông báo loại "yêu cầu bổ sung hồ sơ" luôn bật, không cho tắt (`BR-029`).

**C-07 — Bảng điều khiển công dân (`/tong-quan`)**
Mục đích: số hồ sơ theo nhóm trạng thái, việc cần làm có hạn, hồ sơ gần đây, thông báo, lối tắt thao tác nhanh.
API, khớp một đối một với `../specs/openapi.yaml` (đường dẫn gốc `/api/v1`):

```http
GET /api/v1/cases?page_size=5
GET /api/v1/complaints
GET /api/v1/me/privacy-requests
```

Số hồ sơ theo nhóm trạng thái lấy từ `meta` của `GET /api/v1/cases`. Việc cần làm có hạn hiện nay suy ra từ ba nguồn: yêu cầu bổ sung trong `GET /api/v1/cases/{id}/supplements`, hạn trả lời khiếu nại trong `GET /api/v1/complaints`, hạn 72 giờ trong `GET /api/v1/me/privacy-requests`. Xem `[CẦN CHỐT]` ở cuối mục 2 về khối thông báo và khối việc cần làm.
Trạng thái rỗng: người dùng mới chưa có hồ sơ thì thay bảng hồ sơ bằng khối chỉ dẫn ba bước đầu tiên, kèm nút nộp hồ sơ và nút tra cứu.
Trạng thái lỗi: lỗi từng khối hiển thị độc lập; khối việc cần làm lỗi thì phải báo rõ, vì việc cần làm có thời hạn và người dân có thể mất quyền nếu không biết.

**C-07 — Danh sách Hồ sơ của tôi (`/ho-so`)** — đề xuất của tài liệu, task T1.C2
Mục đích: đích của mục "Hồ sơ của tôi" trên thanh điều hướng và của liên kết "Xem tất cả" ở khối giao dịch gần đây trên `CitizenDashboard.dc.html`; cũng là trang cha trong đường dẫn phân cấp "Hồ sơ của tôi / mã hồ sơ" của `CitizenCaseDetail.dc.html`. Không có artboard riêng: trang dùng lại bảng giao dịch gần đây của `CitizenDashboard.dc.html` (mã hồ sơ, thửa đất, địa chỉ, giá, trạng thái) ở dạng đầy đủ, có phân trang và bộ lọc nhóm trạng thái, mỗi dòng dẫn sang `C-10`. Việc có cần vẽ artboard riêng hay không là `CC-116` ở [việc cần chốt](12-viec-can-chot.md).
API, khớp một đối một với `../specs/openapi.yaml` (đường dẫn gốc `/api/v1`):

```http
GET /api/v1/cases
```

Không thêm endpoint mới: `GET /api/v1/cases` của `transaction-service` đã là danh sách hồ sơ của chính người đăng nhập, lọc theo `state`, phân trang theo trang, kèm việc cần làm và hạn. Cột trạng thái và bước hiện tại hiển thị theo bảng ánh xạ bước hiển thị ở [mô hình dữ liệu](03-mo-hinh-du-lieu.md) mục 6.1.
Trạng thái rỗng: chưa có hồ sơ nào thì nêu rõ và đưa nút sang `/ho-so/chon-hinh-thuc`; bộ lọc không cho kết quả thì nêu bộ lọc đang áp, kèm nút xoá bộ lọc.
Trạng thái lỗi: giữ nguyên bộ lọc và báo lỗi tại vùng danh sách, không làm trắng trang.

**C-08 — Thửa đất của tôi (`/thua-dat-cua-toi`)**
Mục đích: danh sách thửa đất đứng tên, lấy từ VNPT iLIS, kèm trạng thái khả năng giao dịch và lý do khi chưa giao dịch được, giá tham chiếu nhà nước, nút nộp hồ sơ.
API, khớp một đối một với `../specs/openapi.yaml` (đường dẫn gốc `/api/v1`):

```http
GET  /api/v1/me/parcels
GET  /api/v1/me/parcels/{parcel_code}
GET  /api/v1/me/parcels/{parcel_code}/allowed-case-types
GET  /api/v1/land-prices/parcel/{parcel_code}
POST /api/v1/me/parcels/reconcile-request
```

`allowed-case-types` trả hình thức giao dịch còn mở được trên thửa đất theo ma trận tương thích (QĐ-5), kèm lý do với hình thức không mở được. Không thấy thửa đất của mình thì gửi `reconcile-request`, không gọi đồng bộ trực tiếp: sàn không ghi về iLIS.
Trạng thái rỗng: không có thửa đất nào đứng tên thì nêu rõ dữ liệu lấy từ hệ thống đăng ký đất đai của thành phố, hướng dẫn liên hệ chi nhánh Văn phòng Đăng ký đất đai nếu thiếu thửa đất, và nêu tỷ lệ thửa đất đã số hoá để người dân hiểu vì sao có thể thiếu.
Trạng thái lỗi: đầu nối iLIS lỗi thì hiển thị dữ liệu đã đồng bộ lần cuối kèm thời điểm, nhãn rõ là dữ liệu cũ, và chặn nút nộp hồ sơ. Không bao giờ hiển thị danh sách trống khi thực ra là lỗi đầu nối.

**C-09 — Nộp hồ sơ chuyển nhượng và tặng cho (`/ho-so/tao`)**
Mục đích: 5 bước — chọn thửa đất, khai thông tin giao dịch, tải giấy tờ kèm theo, xem lại và phí, ký số và gửi. Lưu nháp tự động. Hiển thị đối chiếu giá khai với bảng giá nhân hệ số K và kết quả kiểm sơ bộ 4 điều kiện Điều 55. Màn hình này phục vụ hai hình thức chuyển nhượng và tặng cho; ba hình thức còn lại có màn hình riêng là `C-18`, `C-19`, `C-20`. Vào màn hình này từ `C-17`, không vào trực tiếp từ thanh điều hướng.
API, khớp một đối một với `../specs/openapi.yaml` (đường dẫn gốc `/api/v1`):

```http
GET    /api/v1/me/parcels?trade_status=tradable
GET    /api/v1/me/parcels/{parcel_code}/allowed-case-types
GET    /api/v1/transaction-type-compatibility
POST   /api/v1/cases
PATCH  /api/v1/cases/{id}
PUT    /api/v1/cases/{id}/mortgage-detail
PUT    /api/v1/cases/{id}/lease-detail
PUT    /api/v1/cases/{id}/inheritance-detail
POST   /api/v1/cases/{id}/precheck
GET    /api/v1/land-prices/parcel/{parcel_code}
POST   /api/v1/cases/{id}/documents
DELETE /api/v1/cases/{id}/documents/{doc_id}
GET    /api/v1/cases/{id}/fee-estimate
POST   /api/v1/signing-requests
GET    /api/v1/signing-requests/{id}
POST   /api/v1/cases/{id}/submit
```

Bước 5 "Ký số và gửi" (đề xuất của tài liệu, task T2.C11, `CC-169`, `CC-189` còn mở; [API](04-api.md) mục 3.6a, `QT-SR9`): dựng đối tượng được ký của `POST /cases/{id}/submit` (`action_code = case.submit`, `target_type = transaction_case`, `target_id` là `id` hồ sơ, `target_version = null`, `body` là thân gửi đi bỏ khối `signature`), gọi `POST /signing-requests`, hiện "Đang chờ xác nhận trên ứng dụng ký số" kèm thời gian còn lại, thăm dò `GET /signing-requests/{id}` theo `poll_after_seconds`, khi `signed` thì gửi `submit` với `signature_id`, `certificate_serial` vừa nhận. `422 SIGNER_CERTIFICATE_NOT_REGISTERED` thì hướng dẫn đăng ký dịch vụ ký số với nhà cung cấp hoặc nộp tại quầy. `403 AUTH_SIGNATURE_INVALID` với `details[].issue = signer_identity_unverifiable` (task T2.C12, [API](04-api.md) `QT-SIG6`) thì nêu rõ chứng thư số đã dùng không mang số định danh cá nhân nên không xác định được là của công dân, hướng dẫn dùng chứng thư số cá nhân có số định danh hoặc nộp tại quầy; `signer_mismatch` thì nêu rõ chứng thư không phải của công dân đang đăng nhập. **Câu cam đoan trước khi ký** (đề xuất của tài liệu, task T2.C12, theo câu web đang dùng; chưa có nội dung do cơ quan duyệt, cần Văn phòng Đăng ký đất đai duyệt cùng `CC-189`): ô đánh dấu bắt buộc "Tôi cam đoan thông tin đã khai và giấy tờ đã tải lên là đúng sự thật."; chưa đánh dấu thì không cho gửi yêu cầu ký. Câu này chỉ là thao tác giao diện, không là một trường của thân `submit` và không vào đối tượng được ký. Artboard `SubmitTransaction.dc.html` chỉ vẽ nhãn bước "Ký số và gửi", không vẽ chi tiết bước ký; bố cục bước chờ dùng khung của `UI-11`. Ba màn `C-18`, `C-19`, `C-20` làm giống hệt.

Ba endpoint `*-detail` **không gọi ở màn hình này**: chúng thuộc ba màn hình nộp theo hình thức là `C-18` (thế chấp), `C-20` (cho thuê), `C-19` (thừa kế) theo QĐ-3; danh sách trên giữ lại để thấy toàn bộ tập endpoint của luồng nộp hồ sơ. Danh mục thành phần hồ sơ theo hình thức giao dịch chưa có endpoint phía công dân, xem `[CẦN CHỐT]` ở cuối mục 2.
Trạng thái rỗng: không có thửa đất nào đủ điều kiện thì chặn luồng ngay ở bước 1 và dẫn sang màn hình Thửa đất của tôi để xem lý do từng thửa.
Trạng thái lỗi: kiểm sơ bộ có điều kiện `fail` thì chặn gửi, nêu rõ điều kiện nào và hướng xử lý (ví dụ hướng dẫn giải chấp). Có điều kiện `manual_check` thì vẫn cho gửi nhưng phải hiển thị rõ chưa xác định được, không hiển thị thành đạt. Giá khai thấp hơn bảng giá quá 10 phần trăm thì cảnh báo trước khi gửi, không chặn. Ký số thất bại thì giữ nguyên toàn bộ dữ liệu đã khai. Tải tệp quá dung lượng hoặc sai định dạng thì báo tại chính dòng tệp đó. Không dựng trường tải lên cho giấy tờ nhân thân (`BR-004`).

**C-10 — Chi tiết hồ sơ của tôi (`/ho-so/:case_code`)**
Mục đích: tiến độ theo mốc, việc cần làm kèm hạn và hậu quả nếu quá hạn, thông tin giao dịch, các khoản phải nộp, danh sách giấy tờ đã nộp kèm trạng thái từng giấy, diễn biến xử lý, cơ quan đang xử lý, mã xác minh trên chuỗi khối, và quyền của công dân.
API, khớp một đối một với `../specs/openapi.yaml` (đường dẫn gốc `/api/v1`):

```http
GET  /api/v1/cases/{id}
GET  /api/v1/cases/{id}/timeline
GET  /api/v1/cases/{id}/documents
GET  /api/v1/cases/{id}/supplements
POST /api/v1/cases/{id}/supplements/{sup_id}/fulfil
GET  /api/v1/cases/{id}/fees
POST /api/v1/cases/{id}/cancel
GET  /api/v1/me/receipts
GET  /api/v1/me/receipts/{id}/download
GET  /api/v1/verification-codes/{verification_code}
```

Nộp bổ sung đi qua endpoint `fulfil` của một yêu cầu bổ sung, không phải một endpoint nộp lại từng tệp. Rút hồ sơ là `POST /api/v1/cases/{id}/cancel`, chỉ gọi được khi hồ sơ còn ở `draft` hoặc `submitted`.
Trạng thái rỗng: hồ sơ mới gửi chưa có diễn biến nào ngoài mốc gửi thì vẫn hiển thị dòng thời gian với các bước chưa tới ở trạng thái mờ, để công dân thấy toàn bộ lộ trình.
Trạng thái lỗi: không tra được mốc chuỗi khối thì vẫn hiện mã xác minh kèm ghi chú. Hồ sơ không thuộc người đang đăng nhập và không có uỷ quyền thì trả 404 (xem [chương phân quyền](06-phan-quyen.md) mục 7.1). Nút rút hồ sơ phải ẩn khi hồ sơ đã qua bước công chứng (`BR-007`); nếu người dùng vẫn gọi thì API trả 409.

**C-11 — Nộp nghĩa vụ tài chính và đặt cọc (`/ho-so/:case_code/thanh-toan`)**
Mục đích: danh sách khoản phải nộp kèm người nộp từng khoản, chọn cách nộp (trực tuyến qua Cổng thanh toán Dịch vụ công quốc gia, chuyển khoản theo mã hồ sơ, nộp tại quầy), biên lai điện tử.
API, khớp một đối một với `../specs/openapi.yaml` (đường dẫn gốc `/api/v1`):

```http
GET  /api/v1/cases/{id}/fees
POST /api/v1/payment-orders
GET  /api/v1/payment-orders/{id}
POST /api/v1/payment-orders/{id}/transactions
GET  /api/v1/cases/{id}/escrow
POST /api/v1/cases/{id}/escrow
GET  /api/v1/me/receipts
GET  /api/v1/me/receipts/{id}/download
```

Thông tin tài khoản Kho bạc và nội dung chuyển khoản chuẩn nằm trong phản hồi của `GET /api/v1/payment-orders/{id}`. Danh sách điểm nộp tại quầy chưa có endpoint công khai, xem `[CẦN CHỐT]` ở cuối mục 2.
Khung "Biên lai điện tử" (kết luận ở task T4.C0 khi đối chiếu artboard, từ báo cáo V3 lần 2 ghi nhận G-19): `Payment.dc.html` liệt kê biên lai **của mọi hồ sơ** của công dân từ `GET /api/v1/me/receipts`, không chỉ hồ sơ đang xem. Artboard có dòng "Phí thẩm định hồ sơ" của hồ sơ đang xem và dòng "Thuế TNCN — hồ sơ CT-TA-010-032" của hồ sơ khác, kèm liên kết "Xem tất cả hồ sơ". Vì vậy biên lai của hồ sơ khác phải ghi mã hồ sơ sau tên khoản ("— hồ sơ <case_code>"), biên lai của hồ sơ đang xem thì không. Hiện thực đang làm đúng như vậy, không phải lỗi. Bản điện thoại `M-Payment.dc.html` chỉ vẽ một biên lai của hồ sơ đang xem, nên không đủ căn cứ để suy ra cách lọc trên điện thoại. Đề xuất của tài liệu: bản điện thoại dùng cùng quy tắc với `C-11`.
Trạng thái rỗng: chưa có thông báo nghĩa vụ tài chính từ cơ quan thuế thì hiển thị số tạm tính kèm nhãn "chưa đến hạn, tạm tính", và vô hiệu hoá nút nộp.
Trạng thái lỗi: cổng thanh toán lỗi thì giữ nguyên đơn nộp và hướng người dân sang chuyển khoản theo mã hồ sơ hoặc nộp tại quầy. Thanh toán ở trạng thái chưa rõ kết quả thì hiển thị "đang chờ xác nhận", không hiển thị thành công và không cho nộp lại cùng khoản. Chuyển khoản sai nội dung thì nêu rõ sẽ chậm 1 đến 2 ngày làm việc để đối soát.

**C-12 — Tra giá đất (`/gia-dat`)**
Mục đích: ba cách tra — giá đất theo khu vực và vị trí, quy hoạch của một thửa đất cụ thể, giá giao dịch thực tế đã công bố. Hiển thị giá bảng và giá sau hệ số K.
API, khớp một đối một với `../specs/openapi.yaml` (đường dẫn gốc `/api/v1`):

```http
GET /api/v1/admin-units
GET /api/v1/land-types
GET /api/v1/land-prices
GET /api/v1/land-prices/zones
GET /api/v1/land-prices/compare
GET /api/v1/land-prices/parcel/{parcel_code}
GET /api/v1/land-prices/export
GET /api/v1/map/parcels/{parcel_code}/planning
GET /api/v1/market-prices
GET /api/v1/market-prices/export
```

Luồng tra theo khu vực: chọn phường, xã từ `GET /api/v1/admin-units`, chọn đường từ `GET /api/v1/land-prices/zones`, chọn loại đất từ `GET /api/v1/land-types`, rồi gọi `GET /api/v1/land-prices`; lựa chọn "tất cả các đường" gọi `GET /api/v1/land-prices/compare`. Tham số và lược đồ ở [đặc tả API](04-api.md) mục 3.10. Kỳ bảng giá đang áp dụng và ngày hiệu lực nằm trong `meta` (và `period`) của `GET /api/v1/land-prices`. Chưa xác định được giá tham chiếu của một thửa thì API trả lỗi `PRICE_REFERENCE_UNAVAILABLE` và màn hình nêu rõ chưa có giá, không hiển thị số thay thế. Danh sách kỳ bảng giá chỉ có ở cổng quản trị (`GET /api/v1/admin/land-prices/periods`).
Trạng thái rỗng: tuyến đường chưa có trong bảng giá thì nêu rõ và hướng sang tra theo thửa đất hoặc trên bản đồ. Chưa có giao dịch thực tế nào được công bố cho khu vực thì nêu rõ, kèm giải thích việc công bố giá cần sự đồng ý của người giao dịch (`BR-027`).
Trạng thái lỗi: luôn hiển thị kỳ bảng giá đang áp dụng và ngày hiệu lực; nếu không xác định được kỳ thì chặn hiển thị số, vì một con số giá không rõ kỳ là thông tin sai.

**C-13 — Hướng dẫn và thủ tục (`/huong-dan`)**
Mục đích: bốn phần — thủ tục hành chính với đầy đủ thành phần hồ sơ, thời hạn và mức phí; hướng dẫn sử dụng sàn; câu hỏi thường gặp; điểm tiếp nhận hồ sơ.
API, khớp một đối một với `../specs/openapi.yaml` (đường dẫn gốc `/api/v1`):

```http
GET /api/v1/news?category=guide
GET /api/v1/news/{slug}
```

Bốn phần của màn hình này hiện chỉ có nguồn là chuyên trang tin tức loại `guide`. Danh mục thủ tục hành chính, câu hỏi thường gặp, biểu mẫu tải về và điểm tiếp nhận hồ sơ chưa có bảng dữ liệu trong lược đồ nên chưa có endpoint; đặc tả không đặt endpoint khi chưa có nguồn (`CC-132` ở [việc cần chốt](12-viec-can-chot.md)). Điểm tiếp nhận trên artboard là Trung tâm Phục vụ hành chính công cấp xã, không phải 28 chi nhánh Văn phòng Đăng ký đất đai, nên không dùng danh mục chi nhánh thay thế.
Trạng thái rỗng: lĩnh vực được chọn chưa có thủ tục nào công bố thì nêu rõ, không hiển thị danh sách trống.
Trạng thái lỗi: tải biểu mẫu lỗi thì vẫn giữ phần mô tả thành phần hồ sơ, vì đây là nội dung phải công khai theo quy định.

**C-14 — Phản ánh, kiến nghị, khiếu nại (`/phan-anh`)**
Mục đích: gửi mới theo ba loại với thời hạn trả lời khác nhau, gắn với hồ sơ cụ thể hoặc không, tải tài liệu kèm theo, cam đoan nội dung; xem danh sách đã gửi kèm hạn trả lời và kết quả.
API, khớp một đối một với `../specs/openapi.yaml` (đường dẫn gốc `/api/v1`):

```http
GET  /api/v1/cases
POST /api/v1/complaints
GET  /api/v1/complaints
GET  /api/v1/complaints/{id}
POST /api/v1/complaints/{id}/appeal
```

Tệp kèm theo gửi cùng `POST /api/v1/complaints` dạng `multipart/form-data`, không có endpoint tải tệp riêng. Giấy biên nhận kèm mã tra cứu nằm trong phản hồi `201` của chính lần gửi. Lưu nháp chưa có endpoint, xem `[CẦN CHỐT]` ở cuối mục 2.
Trạng thái rỗng: chưa gửi văn bản nào thì chỉ hiện biểu mẫu gửi mới và khối phân biệt ba loại.
Trạng thái lỗi: gửi thất bại thì giữ nguyên nội dung đã nhập và tệp đã tải. Khiếu nại gửi quá 30 ngày kể từ ngày nhận quyết định thì vẫn nhận nhưng cảnh báo rõ đã quá thời hiệu (`BR-074`). Tệp quá 10 MB thì báo tại chính dòng tệp.

**C-15 — Tài khoản (`/tai-khoan`)**
Mục đích: sáu phần — thông tin định danh chỉ đọc từ VNeID, dữ liệu của tôi theo Nghị định 13/2023/NĐ-CP, thông báo, tin đã lưu, uỷ quyền, bảo mật.
API, khớp một đối một với `../specs/openapi.yaml` (đường dẫn gốc `/api/v1`):

```http
GET    /api/v1/me
PATCH  /api/v1/me/contact
GET    /api/v1/me/consents
POST   /api/v1/me/consents
DELETE /api/v1/me/consents/{purpose}
GET    /api/v1/me/data-export
POST   /api/v1/me/deletion-request
GET    /api/v1/me/privacy-requests
POST   /api/v1/me/privacy-requests
GET    /api/v1/me/privacy-requests/{id}
GET    /api/v1/me/saved-listings
PUT    /api/v1/me/saved-listings/{listing_id}
DELETE /api/v1/me/saved-listings/{listing_id}
GET    /api/v1/me/delegations
POST   /api/v1/me/delegations
DELETE /api/v1/me/delegations/{id}
```

Yêu cầu xem, sửa, xoá, hạn chế xử lý dữ liệu đều đi qua `/me/privacy-requests` với `request_type` tương ứng, và đều có **thời hạn trả lời 72 giờ liên tục** là thời hạn luật định. `/me/data-export` và `/me/deletion-request` là hai đường rút gọn, tạo đúng một bản ghi trong cùng hàng đợi đó. Phần bảo mật của màn hình (danh sách phiên của công dân) và danh sách dữ liệu hệ thống đang lưu về mình chưa có endpoint, xem `[CẦN CHỐT]` ở cuối mục 2.
Trạng thái rỗng: chưa có uỷ quyền nào thì hiện khối giải thích uỷ quyền phải có văn bản công chứng và đây là giấy tờ duy nhất phải nộp. Chưa lưu tin nào thì hướng sang tra cứu.
Trạng thái lỗi: yêu cầu xoá dữ liệu phải luôn kèm giải thích hồ sơ đã nộp thuộc diện lưu trữ nhà nước nên không xoá được (`BR-028`); không được để người dân gửi yêu cầu rồi mới biết bị từ chối. Không cho sửa trường định danh trong mọi tình huống.

**C-16 — Điều khoản và chính sách (`/dieu-khoan`)**
Mục đích: ba phần — điều khoản sử dụng (6 điều, trong đó điều 4 nêu giới hạn trách nhiệm của sàn), chính sách bảo mật, thông báo xử lý dữ liệu cá nhân. Có phiên bản và ngày hiệu lực, tải được bản PDF.
API, khớp một đối một với `../specs/openapi.yaml` (đường dẫn gốc `/api/v1`):

```http
GET /api/v1/news?category=policy
GET /api/v1/news/{slug}
GET /api/v1/news/{slug}?version_no={version_no}
```

Điều khoản sử dụng, chính sách bảo mật và thông báo xử lý dữ liệu cá nhân hiện lưu như ba tin loại `policy`, nên có phiên bản và người phát hành khác người soạn. Lịch sử phiên bản đã phát hành nằm trong phản hồi của `GET /api/v1/news/{slug}`, và tham số `version_no` mở một phiên bản cũ (đề xuất của tài liệu, task T1.C6). Ngày hiệu lực của văn bản, đơn vị phát hành và bản PDF đã khai trong đặc tả nhưng chưa có cột nguồn trong lược đồ (`CC-134`): tới khi chốt API trả rỗng, màn hình ghi "chưa công bố ngày hiệu lực" thay vì lấy ngày phát hành, và ẩn nút tải PDF.
Trạng thái rỗng: không áp dụng, nội dung luôn có.
Trạng thái lỗi: không tải được bản hiện hành thì không được hiển thị bản cũ mà không ghi rõ phiên bản. Khi điều khoản thay đổi, hệ thống thông báo trước ít nhất 15 ngày và không áp dụng hồi tố với hồ sơ đã nộp.

**C-17 — Chọn hình thức giao dịch (`/ho-so/chon-hinh-thuc`)**
Mục đích: bước 0 trước khi khai hồ sơ. Công dân chọn một thửa đất của mình, rồi chọn một trong năm hình thức giao dịch (QĐ-3). Mỗi hình thức hiển thị cơ quan giải quyết, danh mục giấy tờ chính phải nộp, số bước phải qua, và kết luận mở được hay không mở được trên thửa đất đang chọn theo ma trận tương thích (QĐ-5). Màn hình này **không tạo hồ sơ**; hồ sơ chỉ được tạo ở màn hình nộp tương ứng.
API, khớp một đối một với `../specs/openapi.yaml` (đường dẫn gốc `/api/v1`):

```http
GET /api/v1/me/parcels
GET /api/v1/me/parcels/{parcel_code}
GET /api/v1/me/parcels/{parcel_code}/allowed-case-types
GET /api/v1/transaction-type-compatibility
```

Quan hệ điều hướng: vào màn hình này từ `C-07` và `C-08`; từ đây rẽ sang năm hình thức trên bốn màn hình nộp — chuyển nhượng và tặng cho sang `C-09` (`/ho-so/tao`), thế chấp sang `C-18`, thừa kế sang `C-19`, cho thuê sang `C-20`. Không có màn hình nộp riêng cho hình thức tặng cho; nó dùng chung `C-09` với hình thức chuyển nhượng. Lý do mở được hay không mở được của từng hình thức nằm trong phản hồi của `allowed-case-types`; ma trận tương thích đầy đủ lấy từ `GET /api/v1/transaction-type-compatibility`. Cơ quan giải quyết, danh mục giấy tờ chính và thời hạn từng bước theo hình thức chưa có endpoint phía công dân, xem `[CẦN CHỐT]` ở cuối mục 2.
Trạng thái rỗng: không có thửa đất nào đứng tên thì không hiển thị thẻ hình thức nào, nêu rõ dữ liệu lấy từ hệ thống đăng ký đất đai và dẫn sang `C-08` để xem lý do từng thửa.
Trạng thái lỗi: không đọc được `allowed-case-types` thì vô hiệu hoá toàn bộ nút khai hồ sơ, vì để công dân khai xong mới bị chặn ở bước gửi là mất công của dân. Cặp hình thức còn chờ Văn phòng Đăng ký đất đai duyệt phải hiển thị đúng trạng thái chờ duyệt và chuyển cán bộ xét riêng, không hiển thị thành mở được. Hình thức thừa kế do người nhận di sản khai, nên với thửa đất đang đứng tên người đang đăng nhập phải hiển thị rõ là không áp dụng, không hiển thị như lỗi dữ liệu.

**C-18 — Nộp hồ sơ thế chấp (`/ho-so/tao/the-chap`)**
Mục đích: 5 bước khai — chọn thửa đất, khai thông tin thế chấp (bên nhận thế chấp, số tiền vay, thời hạn vay, phạm vi thế chấp toàn bộ thửa hoặc một phần thửa kèm diện tích và vị trí), tải giấy tờ kèm theo, xem lại và phí, ký số và gửi. Quy trình xử lý gồm 6 bước, **không có bước đặt cọc và không có bước công bố tin rao bán** (QĐ-3).
API, khớp một đối một với `../specs/openapi.yaml` (đường dẫn gốc `/api/v1`):

```http
GET    /api/v1/me/parcels?trade_status=tradable
GET    /api/v1/me/parcels/{parcel_code}/allowed-case-types
GET    /api/v1/transaction-type-compatibility
POST   /api/v1/cases
PATCH  /api/v1/cases/{id}
PUT    /api/v1/cases/{id}/mortgage-detail
POST   /api/v1/cases/{id}/precheck
POST   /api/v1/cases/{id}/documents
DELETE /api/v1/cases/{id}/documents/{doc_id}
GET    /api/v1/cases/{id}/fee-estimate
POST   /api/v1/signing-requests
GET    /api/v1/signing-requests/{id}
POST   /api/v1/cases/{id}/submit
```

Phạm vi thế chấp, diện tích và mô tả ranh giới phần đất thế chấp đặt bằng `PUT /api/v1/cases/{id}/mortgage-detail`, không có endpoint riêng cho phần đất. Danh mục tổ chức tín dụng đã kết nối với sàn chưa có endpoint, xem `[CẦN CHỐT]` ở cuối mục 2.
Trạng thái rỗng: không có thửa đất nào mở được hình thức thế chấp thì chặn ngay ở bước 1 và dẫn về `C-17`.
Trạng thái lỗi: thửa đất đang có hồ sơ chuyển nhượng mở thì chặn gửi và nêu rõ phải giải chấp trước khi chuyển nhượng, đây là cặp hình thức không mở cùng lúc (QĐ-5); hồ sơ chuyển nhượng còn ở `draft` thì giữ nguyên bản nháp, không xoá. Thế chấp một phần mà diện tích phần thế chấp lớn hơn diện tích còn trống của thửa thì chặn ngay ở bước khai. Phí đăng ký biện pháp bảo đảm do cán bộ xác định ở bước tiếp nhận, nên hiển thị nhãn chưa xác định, không hiển thị số 0. Thuế thu nhập cá nhân và lệ phí trước bạ không phát sinh với hình thức này: ghi rõ không phát sinh, không để trống. Không dựng trường tải lên cho giấy tờ nhân thân (`BR-004`).

**C-19 — Nộp hồ sơ thừa kế (`/ho-so/tao/thua-ke`)**
Mục đích: 5 bước khai, trọng tâm là danh sách người nhận di sản và phần được nhận của từng người. Khai được theo tỷ lệ phần trăm hoặc theo diện tích; tổng phần được nhận phải bằng đúng 100 phần trăm diện tích thửa đất mới gửi được hồ sơ (QĐ-3). Quy trình xử lý gồm 6 bước, có bước thẩm định phần được nhận.
API, khớp một đối một với `../specs/openapi.yaml` (đường dẫn gốc `/api/v1`):

```http
GET    /api/v1/me
GET    /api/v1/me/parcels
GET    /api/v1/me/parcels/{parcel_code}/allowed-case-types
POST   /api/v1/cases
PATCH  /api/v1/cases/{id}
PUT    /api/v1/cases/{id}/inheritance-detail
POST   /api/v1/cases/{id}/precheck
POST   /api/v1/cases/{id}/documents
DELETE /api/v1/cases/{id}/documents/{doc_id}
GET    /api/v1/cases/{id}/fee-estimate
POST   /api/v1/signing-requests
GET    /api/v1/signing-requests/{id}
POST   /api/v1/cases/{id}/submit
```

Danh sách người nhận và phần được nhận gửi trong `parties` của `PATCH /api/v1/cases/{id}` (dòng vai `heir`, giữ dòng đã lưu bằng `id` theo [API](04-api.md) `QT-C9f`); `PUT /api/v1/cases/{id}/inheritance-detail` chỉ mang căn cứ thừa kế, cách chia, ngày mất và nơi thường trú cuối (`QT-ID3b`, `QT-ID6b`; sửa ở task T3.C2, bản trước ghi người nhận gửi trong `PUT`). Chọn thửa di sản (đề xuất của tài liệu, task T3.C2, `QT-C2a`, chờ `CC-207`): người khai không đứng tên thửa nên thửa không có trong `/me/parcels`; màn hình cho nhập mã thửa và số định danh của người để lại di sản rồi gọi `POST /api/v1/cases` với `decedent_national_id`. Không có endpoint tra thửa theo người đứng tên cho công dân (tránh dò ai đứng tên thửa nào); không khớp thì `403`, hiển thị một câu chung "Không lập được hồ sơ thừa kế cho thửa này với thông tin đã nhập". Dòng của người khai nhận bằng `is_me`; cờ "Chưa đủ 18 tuổi" lấy từ `is_minor`, "Đang ở nước ngoài" từ `resides_abroad`. Bảng bên tham gia đỡ được nhiều người nhận trên cùng một thửa (xem [mô hình dữ liệu](03-mo-hinh-du-lieu.md)). Ràng buộc tổng bằng 100 phần trăm **thực thi ở cơ sở dữ liệu**, không chỉ ở trình duyệt. Thông tin người để lại di sản và quan hệ gia đình đối chiếu với dữ liệu dân cư, công dân không khai lại.
Trạng thái rỗng: chưa thêm người nhận nào thì khối tổng hiển thị 0 phần trăm kèm nhắc phải đủ 100 phần trăm, nút gửi ở trạng thái khoá.
Trạng thái lỗi: tổng thiếu hoặc vượt 100 phần trăm thì nêu rõ thiếu hoặc thừa bao nhiêu phần trăm và bao nhiêu mét vuông, khoá nút gửi; nếu vẫn gọi API thì trả `422 CASE_INHERITANCE_SHARE_INVALID` ([API](04-api.md) `QT-C9d`; sửa ở task T3.C2, bản trước ghi 409). Người nhận chưa đủ 18 tuổi hoặc đang ở nước ngoài thì vẫn gửi được nhưng phải hiển thị rõ hồ sơ cần cán bộ xét riêng và thời gian xử lý dài hơn, không hiển thị như hồ sơ thường. Hồ sơ thừa kế không mở cùng lúc với bất kỳ hình thức nào khác trên cùng thửa (QĐ-5), nên có hồ sơ khác đang mở thì chặn ngay ở bước 1. Màn hình **không tự kết luận diện miễn thuế**; thuế thu nhập cá nhân và lệ phí trước bạ do cơ quan thuế xác định theo quan hệ của từng người nhận.

**C-20 — Nộp hồ sơ cho thuê (`/ho-so/tao/cho-thue`)**
Mục đích: 5 bước khai — chọn thửa đất, khai thông tin cho thuê (bên thuê là tổ chức hoặc cá nhân, phần đất cho thuê, thời hạn thuê, giá thuê, kỳ trả tiền, mục đích sử dụng trong thời gian thuê), tải giấy tờ kèm theo, xem lại và phí, ký số và gửi. Quy trình xử lý gồm 6 bước, **không có bước đặt cọc và không có bước công bố tin rao bán** (QĐ-3). Trên một thửa mở được nhiều hợp đồng thuê ở các phần đất khác nhau.
API, khớp một đối một với `../specs/openapi.yaml` (đường dẫn gốc `/api/v1`):

```http
GET    /api/v1/me/parcels?trade_status=tradable
GET    /api/v1/me/parcels/{parcel_code}
GET    /api/v1/me/parcels/{parcel_code}/allowed-case-types
GET    /api/v1/transaction-type-compatibility
POST   /api/v1/cases
PATCH  /api/v1/cases/{id}
PUT    /api/v1/cases/{id}/lease-detail
POST   /api/v1/cases/{id}/precheck
POST   /api/v1/cases/{id}/documents
DELETE /api/v1/cases/{id}/documents/{doc_id}
GET    /api/v1/cases/{id}/fee-estimate
POST   /api/v1/signing-requests
GET    /api/v1/signing-requests/{id}
POST   /api/v1/cases/{id}/submit
```

Phần đất đang thế chấp, phần đã cho thuê và phần còn trống nằm trong phản hồi của `GET /api/v1/me/parcels/{parcel_code}`; phần đất cho thuê, thời hạn và giá thuê đặt bằng `PUT /api/v1/cases/{id}/lease-detail`. Đối chiếu mã số doanh nghiệp của bên thuê với Cơ sở dữ liệu quốc gia về đăng ký doanh nghiệp chưa có endpoint phía công dân, xem `[CẦN CHỐT]` ở cuối mục 2.
Trạng thái rỗng: thửa đất không còn phần đất trống thì khoá lựa chọn cho thuê toàn bộ thửa và nêu rõ diện tích đang thế chấp, diện tích đã cho thuê kèm ngày hết hạn từng hợp đồng.
Trạng thái lỗi: phần đất và khoảng thời gian chồng lấn với một hợp đồng thuê đang hiệu lực, dù một mét vuông hay một ngày, thì chặn ngay ở bước khai, không chờ cán bộ xét. Thời hạn thuê vượt thời hạn sử dụng đất còn lại của thửa thì chặn. Cho thuê phần đất đang thế chấp thì bắt buộc nộp văn bản đồng ý của bên nhận thế chấp. Đầu nối Cơ sở dữ liệu quốc gia về đăng ký doanh nghiệp hiện **chưa kết nối** (xem [tích hợp](05-tich-hop.md)), nên thông tin tổ chức thuê phải ở trạng thái chưa đối chiếu được và chuyển cán bộ kiểm thủ công, không hiển thị thành đã đối chiếu khớp.

**C-21 — Tra cứu mã xác minh (`/tra-cuu-ma-xac-minh`)**
Mục đích: **trang công khai, không cần đăng nhập**. Bất kỳ ai có mã ghi mốc in trên biên nhận đều tra được một mốc xử lý hồ sơ. Người dùng dự kiến: người đang giao dịch kiểm tra biên nhận; tổ chức tín dụng và tổ chức công chứng đối chiếu một mốc bên kia xuất trình; cơ quan kiểm tra xác minh một mốc đã công bố mà không cần quyền truy cập dữ liệu hồ sơ.
API, khớp một đối một với `../specs/openapi.yaml` (đường dẫn gốc `/api/v1`):

```http
GET /api/v1/verification-codes/{verification_code}
```

Trang này **không trả nội dung hồ sơ**. Nó chỉ xác nhận một mốc có thật và chưa bị sửa: mã băm tính lại từ bản ghi hiện có có khớp với mã băm đã ghi mốc trên **lớp sổ cái đang là primary** hay không. Phản hồi là **lược đồ đóng đúng bốn trường** theo [API](04-api.md) mục 3.16: mã có hợp lệ hay không, thời điểm ghi mốc, loại sự kiện ở mức danh mục, và trạng thái toàn vẹn. Không có mã hồ sơ, không có đơn vị quyết định, không có tên người giao dịch, không có giá, không có giấy tờ, không có mã băm, không có `tx_hash`, không có số khối, và **không có tên lớp sổ cái**; nội dung hồ sơ không được đưa lên chuỗi khối, chỉ ghi mã băm.

Trạng thái toàn vẹn là **kết luận hợp nhất** của lớp đang là primary, nên trang hoạt động như nhau ở cả ba lớp của lộ trình và không cần sửa khi đổi lớp. Người tra cứu không được biết hệ thống đang ở pha nào: trang không nêu lớp sổ cái, không nêu cơ chế đồng thuận, không nêu số validator. Màn hình **không có mã quyền** vì không cần đăng nhập (xem [phân quyền](06-phan-quyen.md) mục 2.7); yêu cầu bảo mật riêng của trang, trong đó có giới hạn tần suất gọi để trang không thành công cụ dò mã, xem [bảo mật](09-bao-mat.md).
Trạng thái rỗng: ô nhập trống thì không gọi API, chỉ hiển thị chỉ dẫn tìm mã ở đâu — trên biên nhận cơ quan trả khi tiếp nhận hồ sơ, trong khối mốc của từng bước ở `C-10`, hoặc trong tệp kết quả hồ sơ.
Trạng thái lỗi: mã không tra được thì hiển thị trạng thái không tìm thấy kèm ba nguyên nhân thường gặp — sao chép thiếu hoặc thừa ký tự, mốc vừa phát sinh và chưa tới chu kỳ ghi mốc nên chưa có mã băm gốc để đối chiếu, hoặc mã không do sàn này sinh ra. Giao diện **không phân biệt** "mã không tồn tại" với "mã không được tra cứu": hai nhánh cho cùng một màn hình, cùng một câu, cùng một thời gian phản hồi. Không được diễn giải trạng thái không tìm thấy thành mốc giả. Mã băm tính lại không khớp mã băm đã ghi mốc thì báo sai lệch và chuyển cảnh báo cho bộ phận kiểm toán nội bộ, không im lặng và không hiển thị thành đã xác minh. Trang phải nói rõ việc tra cứu thành công không chứng minh giao dịch đã hoàn tất.

**C-22 — Tin tức và thông báo (`/tin-tuc`, `/tin-tuc/:slug`)**
Mục đích: **trang công khai, không cần đăng nhập**. Danh sách tin đã phát hành theo bốn loại (thông báo của cơ quan, văn bản mới, hướng dẫn, thông tin đấu giá), mỗi tin ghi rõ đơn vị phát hành và ngày phát hành; trang toàn văn một tin; khối văn bản pháp luật liên quan; khối đăng ký nhận thông báo.
API, khớp một đối một với `../specs/openapi.yaml` (đường dẫn gốc `/api/v1`):

```http
GET /api/v1/news
GET /api/v1/news/{slug}
```

Loại tin, đơn vị phát hành, cách sắp xếp và trạng thái thu hồi đều là tham số hoặc trường của hai endpoint này, không có endpoint riêng cho từng loại tin. Loại tin lọc bằng tham số `category` theo enum `news_category`: `policy`, `guide`, `announcement`, `price_notice`. Bốn thẻ trên artboard ("Thông báo của cơ quan", "Văn bản mới", "Hướng dẫn", "Thông tin đấu giá") không khớp một đối một với bốn giá trị đó: thẻ "Thông tin đấu giá" chưa có giá trị enum và `price_notice` chưa có thẻ, xem `CC-117` ở [việc cần chốt](12-viec-can-chot.md). Tới khi chốt, giao diện chỉ dựng thẻ cho bốn giá trị enum đang có. Nội dung do cán bộ soạn và phát hành ở `A-21`, với người soạn và người phát hành là hai người khác nhau (`AC-006`). Tin đã phát hành **không bị xoá**: tin đã thu hồi biến khỏi danh sách nhưng đường dẫn cũ vẫn mở được và phải hiển thị dải thông báo đã thu hồi kèm ngày thu hồi, lý do và người quyết định (`AC-007`). Tìm theo từ khoá, sắp xếp mới nhất hoặc cũ nhất trước, và số tin theo từng loại trên thẻ là tham số và trường của `GET /api/v1/news` (đề xuất của tài liệu, task T1.C6). Sắp xếp "theo đơn vị phát hành" chờ cột đơn vị phát hành (`CC-134`). Người quyết định thu hồi nằm trong phản hồi của `GET /api/v1/news/{slug}`. Đăng ký và bỏ nhận thông báo cho người chưa đăng nhập chưa có bảng dữ liệu nên chưa có endpoint (`CC-135`), xem `[CẦN CHỐT]` ở cuối mục 2.
Trạng thái rỗng: loại tin được chọn chưa có tin nào đã phát hành thì nêu rõ, không hiển thị danh sách trống.
Trạng thái lỗi: không tải được danh sách thì giữ nguyên bộ lọc loại tin và báo lỗi tại vùng danh sách, không làm trắng cả trang. Bản nháp và tin chờ duyệt không bao giờ xuất hiện trên trang này. Số lượt xem là số liệu quản trị, chỉ hiển thị ở `A-21`, không hiển thị trên cổng công dân.

**C-23 — Sổ cái minh bạch (`/so-cai`)**
Mục đích: **trang công khai, không cần đăng nhập** (đề xuất của tài liệu từ thiết kế Sổ cái minh bạch, 2026-12-18; chưa có artboard riêng, bố cục theo [design system](08-design-system.md)). Công dân xem các lô đã ghi trên mạng Besu thử nghiệm: mã giao dịch, gốc Merkle, số khối, số bản ghi, chain ID và thời điểm xác nhận. Trang chỉ chứa bằng chứng kỹ thuật đã lọc của lớp Besu; không chứa nội dung hồ sơ hay thông tin cá nhân; kết quả tra cứu là bằng chứng kỹ thuật, không phải giá trị pháp lý của giao dịch. Lối vào: mục “Sổ cái” trên thanh điều hướng chính của cổng công dân (máy tính; thanh tab dưới điện thoại vẫn 5 tab; thay đổi theo yêu cầu chủ dự án ngày 21/12/2026), liên kết trong phần giải thích của `C-21` (`/tra-cuu-ma-xac-minh`) và từ chân trang.
API, khớp một đối một với `../specs/openapi.yaml` (đường dẫn gốc `/api/v1`):

```http
GET /api/v1/ledger/anchors
GET /api/v1/ledger/anchors/{tx_hash}
```

`GET /api/v1/ledger/anchors` nhận tham số phân trang chung (mặc định 20, tối đa 50), lọc chính xác theo số khối hoặc mã giao dịch; `GET /api/v1/ledger/anchors/{tx_hash}` trả một lô hoặc `404 NOT_FOUND`. Nguồn dữ liệu chỉ gồm lô `confirmed` của lớp `besu`; không bao giờ hiển thị lô `pending`, `submitted` hay `failed` và không bịa số khi chưa có dữ liệu.

Màn hình gồm: tiêu đề "Sổ cái minh bạch" và đoạn giải thích ngắn; thẻ tổng hợp (số lô đã ghi, lô gần nhất theo số khối, thời điểm cập nhật), nút làm mới và nút "Mở Blockscout" (ẩn khi chưa cấu hình `EXPLORER_BASE_URL`, đọc lúc chạy qua `runtimeConfig.explorerBaseUrl`, không dùng tiền tố `NEXT_PUBLIC_`); ô tìm kiếm theo mã giao dịch hoặc số khối; bảng phân trang các cột Khối, Thời gian, Mã giao dịch (rút gọn kèm nút sao chép), Gốc Merkle (rút gọn kèm nút sao chép), Số bản ghi và nút mở Blockscout (tab mới, `rel="noopener noreferrer"`, ẩn khi chưa cấu hình). Bấm một dòng mở chi tiết: `tx_hash`, `block_number`, `merkle_root`, `event_count`, `confirmed_at` theo giờ Việt Nam (`Asia/Ho_Chi_Minh`), `chain_id`, liên kết Blockscout và nút sao chép. Trạng thái rỗng, đang tải và lỗi nêu rõ; lỗi có nút thử lại; không hiển thị liên kết nội bộ tới hồ sơ nào.

Trường hiển thị và trả về chỉ gồm bộ bảy trường công khai của `PublicLedgerAnchor` ở [API](04-api.md) mục 3.13b: `network` (luôn `besu`), `block_number`, `tx_hash`, `merkle_root`, `event_count`, `chain_id`, `confirmed_at`. Cấm tuyệt đối trên màn hình và API công khai: `id`, `anchor_group_id`, `anchor_mode`, `anchor_role`, `record_hash`, người thực hiện, target/mã hồ sơ, nội dung hồ sơ, PII.

### Endpoint màn hình cổng công dân cần nhưng đặc tả chưa có

Mười chỗ dưới đây là màn hình đã chốt thiết kế nhưng `../specs/openapi.yaml` và [đặc tả API](04-api.md) chưa định nghĩa endpoint. Chương này **không tự đặt tên endpoint mới**, để không sinh ra một tên thứ hai lệch với tên sẽ chốt ở đặc tả. Toàn bộ đường dẫn của đặc tả (218 đường dẫn lúc rà; nay nguồn chuẩn là `../contracts/openapi/` với 212 đường dẫn sau D-08) đã được rà lại trong đợt đó; không có mục nào trong bảng dưới đây đã được bổ sung, nên không mục nào bị xoá khỏi bảng. Task T1.C2 thêm `GET /api/v1/digitization-coverage` (213 đường dẫn), đóng một phần mục 2; phần còn lại của mục 2 giữ trong bảng. Task T1.C6 thêm `GET /api/v1/admin-units` và `GET /api/v1/land-types` (đóng mục 1) cùng lớp `GET /api/v1/tiles/parcels/{z}/{x}/{y}.mvt` (216 đường dẫn); mục 1 giữ trong bảng với ghi chú đã đóng để giữ số thứ tự.

| # | Màn hình | Thiếu gì | Ảnh hưởng nếu không chốt |
|---|---|---|---|
| 1 | C-01, C-02 | **Đã đóng ở task T1.C6** (đề xuất của tài liệu): `GET /api/v1/admin-units` và `GET /api/v1/land-types` của `land-parcel-service` | — |
| 2 | C-01 | Chỉ số "giao dịch trên sàn" của khối số liệu tổng hợp ở trang chủ: chưa có định nghĩa (hồ sơ đã nộp, tin đã công bố hay giao dịch đã hoàn tất) và chưa có endpoint (`CC-131`). Ứng dụng điện thoại (`M-Main`, task T4.6) gặp cùng chỗ thiếu; ghi lại ở task T4.C2, không mở mục mới. Ba chỉ số còn lại của khối và khối "Phạm vi triển khai" đã có nguồn là `GET /api/v1/digitization-coverage` (task T1.C2) | Thẻ "giao dịch trên sàn" hiển thị dấu gạch; không được bịa số (quy tắc dữ liệu giả ở [design system](08-design-system.md)) |
| 3 | C-07, C-15 | Thông báo của công dân: danh sách, đếm chưa đọc, đánh dấu đã đọc. Bảng `notification` đã có trong lược đồ nhưng chưa có endpoint | Khối thông báo và lối tắt việc cần làm không dựng được, trong khi thông báo loại yêu cầu bổ sung có thời hạn 15 ngày |
| 4 | C-09, C-17, C-18, C-19, C-20 | **Đã đóng ở task T2.C3** (đề xuất của tài liệu): `GET /api/v1/document-types?case_type=` (`document-service`) cho thành phần hồ sơ và `GET /api/v1/case-procedures?case_type=` (`transaction-service`) cho các bước và thời hạn; cơ quan đang giải quyết một hồ sơ cụ thể ở `handling_agency` của `GET /api/v1/cases/{id}` | — |
| 5 | C-11 | Danh sách điểm nộp tiền tại quầy theo đơn vị hành chính | Người dân chọn nộp tại quầy mà không biết nộp ở đâu |
| 6 | C-13 | Danh mục thủ tục hành chính, câu hỏi thường gặp, biểu mẫu tải về, điểm tiếp nhận hồ sơ; lược đồ chưa có bảng nguồn (`CC-132`). Ghi ở task T4.C2 (từ báo cáo T4.6, `M-Guide`): mức phí trong `GET /api/v1/case-procedures` cũng chưa có vì mức phí chưa có số liệu (`CC-51`) và thủ tục chưa có bảng nguồn (`CC-132`); không thêm trường phí tới khi hai mục chốt. Số điện thoại cơ quan xử lý của một hồ sơ **đã có** ở task T4.C2: `handling_agency.registry_branch.phone` của `GET /api/v1/cases/{id}` (`RegistryBranchContact`, đề xuất) | Nội dung phải công khai theo quy định không có nguồn dữ liệu |
| 7 | C-15 | Phần phiên **đã đóng ở task T2.C3** (đề xuất): `GET /api/v1/me/sessions`; đăng xuất từ xa phiên công dân chờ `CC-155`. Còn lại: Danh sách phiên của **công dân** (`session.read_own` của bên dân) và danh sách dữ liệu hệ thống đang lưu về mình (`privacy.data.read`). Bảng `personal_data_field_catalog` đã có trong lược đồ nhưng chưa có endpoint phía công dân | Hai mã quyền đã chốt ở [phân quyền](06-phan-quyen.md) mục 2.6 và 2.7 không có endpoint nào thực thi |
| 8 | C-18 | Danh mục tổ chức tín dụng đã kết nối với sàn, dùng làm bên nhận thế chấp. Danh mục do Văn phòng Đăng ký đất đai thành phố quản lý | Công dân không chọn được bên nhận thế chấp từ danh mục; nếu nhập tự do thì bước đăng ký biện pháp bảo đảm không đối chiếu được tên tổ chức |
| 9 | C-20 | Đối chiếu mã số doanh nghiệp của bên thuê với Cơ sở dữ liệu quốc gia về đăng ký doanh nghiệp, ở vùng công dân | Thông tin tổ chức thuê không đối chiếu được tự động. Đầu nối này cũng chưa được cấp quyền truy cập (xem [tích hợp](05-tich-hop.md)), nên phải có đường kiểm thủ công |
| 10 | C-22 | Đăng ký và bỏ nhận thông báo tin tức cho người **chưa đăng nhập**, theo loại tin và theo phường, xã; lược đồ chưa có bảng nguồn (`CC-135`) | Khối đăng ký nhận thông báo trên trang tin không có nguồn. Dữ liệu liên hệ thu ở đây là dữ liệu cá nhân, phải có mục đích và cơ chế rút lại theo Nghị định 13/2023/NĐ-CP |

`[CẦN CHỐT]` Mười nhóm endpoint trên thuộc giai đoạn 1 hay giai đoạn sau; nếu thuộc giai đoạn 1 thì bổ sung vào [đặc tả API](04-api.md) và `../contracts/openapi/` (rồi sinh lại bản gộp `../specs/openapi.yaml`) **trước** khi dựng các màn hình liên quan. Ai trả lời: người viết đặc tả API cùng chủ nhiệm thiết kế.

---

## 3. Cổng quản trị (21 màn hình có artboard, cộng `A-22` chưa có artboard)

Thanh điều hướng 11 mục cộng mục Cài đặt: Tổng quan, Hồ sơ giao dịch, Xác thực pháp lý, Ngăn chặn và hạn chế, Thửa đất và Giấy chứng nhận, Tài chính và đặt cọc, Người dùng, Báo cáo và thống kê, Nhật ký kiểm toán, Tích hợp hệ thống, Cài đặt.

Nút "Đăng xuất" của cán bộ: không artboard nào của cổng quản trị vẽ nút này. Đề xuất của tài liệu (task T3.C0, hiện trạng từ task T2.13i), **chờ người chịu trách nhiệm thiết kế xác nhận** ([việc cần chốt](12-viec-can-chot.md) mục `P5-24`): đặt nút có icon kèm nhãn truy cập "Đăng xuất" ở khối người dùng cuối thanh điều hướng dọc, cạnh nút đổi giao diện; bấm thì thu hồi phiên ở sàn rồi chuyển tới trang đăng xuất của realm cán bộ, quay về `/admin` ([API](04-api.md) `QT-SS10`, `QT-VR5`). Web hiện thu hồi bằng `GET /api/v1/admin/me/sessions` cộng `POST /api/v1/admin/me/sessions/{sid}/revoke`; khi có `POST /api/v1/admin/auth/logout` thì dùng đường này.

Chín màn hình mới (`A-13` đến `A-21`) **không thêm mục nào vào thanh điều hướng**: theo thiết kế, chúng là màn hình con vào từ màn hình cha tương ứng — Thửa đất và Giấy chứng nhận dẫn sang `A-13` và `A-19`, Tích hợp hệ thống dẫn sang `A-14`, Cài đặt dẫn sang `A-15` và `A-21`, Người dùng dẫn sang `A-16`, Nhật ký kiểm toán dẫn sang `A-17`, Cài đặt và `A-17` dẫn sang `A-18`, Báo cáo và thống kê dẫn sang `A-20`. Sơ đồ ở mục 5.2 ghi đủ các cạnh này.

| # | Tệp thiết kế | Màn hình | Route | Vai trò vào được | Mã quyền chính |
|---|---|---|---|---|---|
| A-01 | `AdminDashboard.dc.html` | Tổng quan hệ thống | `/admin` | Tất cả vai trò cán bộ, nội dung lọc theo phạm vi dữ liệu | `report.read` |
| A-02 | `TransactionCases.dc.html` | Danh sách hồ sơ giao dịch | `/admin/ho-so` | `receiving_officer`, `verification_officer`, `unit_leader` | `case.list`, `case.bulk_assign`, `export.small`, `export.large` |
| A-03 | `CaseDetail.dc.html` | Chi tiết hồ sơ (quản trị) | `/admin/ho-so/:case_code` | `receiving_officer`, `verification_officer`, `unit_leader` | `case.read`, `case.document.download`, `case.intake`, `case.reassign`, `case.internal_note`, `case.print`, `parcel.admin_unit.resolve` |
| A-04 | `OfficerVerify.dc.html` | Xác thực pháp lý | `/admin/xac-thuc` và `/admin/xac-thuc/:case_code` | `verification_officer`, `unit_leader` | `case.verify.claim`, `case.eligibility.decide`, `case.approve`, `case.approve.dual`, `case.reject`, `case.request_supplement`, `case.suspend` |
| A-05 | `Restrictions.dc.html` | Ngăn chặn và hạn chế quyền | `/admin/ngan-chan` | `verification_officer`, `unit_leader` | `parcel.read`, `restriction.create`, `restriction.release` |
| A-06 | `LandParcelManagement.dc.html` | Quản lý thửa đất và hồ sơ pháp lý | `/admin/thua-dat` | `verification_officer`, `unit_leader` | `parcel.read`, `parcel.legal.update`, `parcel.sync.trigger`, `parcel.sync.resolve`, `admin_unit_mapping.read`, `data_quality.read` |
| A-07 | `Escrow.dc.html` | Tài chính và đặt cọc | `/admin/tai-chinh` | `verification_officer`, `unit_leader` | `escrow.read`, `escrow.release_order`, `escrow.refund_order`, `escrow.dispute.record` (ghi nhận tranh chấp tiền cọc, thêm ở task T3.C1, đề xuất), `escrow.manual_match`, `treasury.reconcile.run`, `treasury.reconcile.read` |
| A-08 | `UserManagement.dc.html` | Người dùng và phân quyền | `/admin/nguoi-dung` | `system_admin`; `unit_leader` chỉ xem danh sách trong phạm vi | `user.list`, `user.manage`, `user.scope.assign`, `user.review.open`, `session.read_any`, `session.revoke_any` |
| A-09 | `Reports.dc.html` | Báo cáo và thống kê | `/admin/bao-cao` | Tất cả vai trò cán bộ, nội dung lọc theo phạm vi dữ liệu | `report.read`, `export.small`, `export.large`, `export.approve`, `periodic_report.read` |
| A-10 | `AuditLog.dc.html` | Nhật ký kiểm toán và bảo mật | `/admin/nhat-ky` | `unit_leader` (phạm vi), `system_admin` | `audit.read`, `audit.export`, `security.alert.read` |
| A-11 | `Integrations.dc.html` | Tích hợp hệ thống | `/admin/tich-hop` | `system_admin` cấu hình đầu nối và xem nhật ký gọi, không xử lý hàng đợi lỗi; `verification_officer`, `unit_leader` xử lý hàng đợi lỗi đồng bộ trong phạm vi (`parcel.sync.resolve`); `unit_leader` xem nhật ký gọi trong phạm vi và lịch sử phiên đồng bộ toàn thành phố (`integration.log.read`; phiên đồng bộ không có địa bàn, không chứa hồ sơ, đề xuất của task T2.C6, `CC-184`). Sửa ở task T2.C3 theo ma trận quyền chương 06 mục 2.2, 2.6 (bản trước ghi `unit_leader` chỉ xem) | `config.integration`, `integration.read` (xem danh sách và trạng thái đầu nối, thêm ở task T3.C1, đề xuất), `integration.log.read`, `integration.log.verbose_enable`, `integration.log.export`, `parcel.sync.resolve`, `data_quality.read`, `data_quality.resolve` |
| A-12 | `Settings.dc.html` | Cài đặt hệ thống | `/admin/cai-dat` | `system_admin` | `config.business_rule`, `config.automation`, `config.admin_unit`, `config.land_price`, `config.template`, `template.read`, `template.draft`, `template.publish` |
| A-13 | `AddressMapping.dc.html` | Bản đồ chuyển đổi địa chỉ hành chính | `/admin/ban-do-dia-chi` | `receiving_officer`, `verification_officer`, `unit_leader` theo phạm vi; `system_admin` | `admin_unit_mapping.read`, `admin_unit_mapping.update`, `admin_unit_mapping.import`, `parcel.admin_unit.resolve` |
| A-14 | `ApiCallLog.dc.html` | Nhật ký gọi kết nối | `/admin/nhat-ky-ket-noi` | `unit_leader` (phạm vi), `system_admin` | `integration.log.read`, `integration.log.export`, `integration.log.verbose_enable` |
| A-15 | `FormTemplates.dc.html` | Biểu mẫu và mẫu thông báo | `/admin/bieu-mau` | Tất cả vai trò cán bộ chỉ xem; `system_admin` soạn nháp; `unit_leader` phát hành | `template.read`, `template.draft`, `template.publish`, `config.template` |
| A-16 | `OfficerSessions.dc.html` | Phiên và thiết bị của cán bộ | `/admin/phien-dang-nhap` | Mọi vai trò cán bộ với phiên của chính mình; `unit_leader` (phạm vi) và `system_admin` với phiên của tài khoản khác | `session.read_own`, `session.revoke_own`, `session.read_any`, `session.revoke_any`, `security.alert.read`, `user.manage` |
| A-17 | `DataSubjectRequests.dc.html` | Yêu cầu của chủ thể dữ liệu | `/admin/yeu-cau-du-lieu` | `verification_officer` (theo phân công), `unit_leader` (phạm vi); `system_admin` không vào được (`AC-008a`) | `privacy.request.list`, `privacy.request.handle`, `privacy.request.refuse` |
| A-18 | `RetentionPolicy.dc.html` | Thời hạn lưu trữ dữ liệu | `/admin/thoi-han-luu-tru` | `verification_officer`, `unit_leader` theo phạm vi; `system_admin` | `retention.read`, `retention.policy.update`, `retention.destroy.confirm` |
| A-19 | `DataQuality.dc.html` | Chất lượng dữ liệu địa chính | `/admin/chat-luong-du-lieu` | Tất cả vai trò cán bộ theo phạm vi; `statistics_officer` chỉ số liệu tổng hợp | `data_quality.read`, `data_quality.resolve`, `data_quality.threshold.update` |
| A-20 | `PeriodicReports.dc.html` | Báo cáo định kỳ theo biểu mẫu | `/admin/bao-cao-dinh-ky` | `receiving_officer`, `verification_officer`, `unit_leader` theo phạm vi; `statistics_officer`; `system_admin` | `periodic_report.read`, `periodic_report.prepare`, `periodic_report.finalize`, `periodic_report.schedule.update` |
| A-21 | `NewsAdmin.dc.html` | Quản lý tin tức và thông báo | `/admin/tin-tuc` | `unit_leader` soạn và phát hành; `system_admin` soạn nháp, không phát hành (`AC-008`) | `news.read_public`, `news.draft`, `news.publish` |
| A-22 | Chưa có artboard (`CC-236`) | Xử lý phản ánh, kiến nghị, khiếu nại, tố cáo | `/admin/phan-anh` | `receiving_officer`, `verification_officer`, `unit_leader` theo phạm vi và phân công; `system_admin` không vào được (`AC-010`) | `complaint.handle` |

### Chi tiết từng màn hình

**A-01 — Tổng quan hệ thống (`/admin`)**
Mục đích: khối lượng giao dịch kỳ, số hồ sơ chờ xác thực và thời gian xử lý trung bình, số người dùng, tổng giá trị; phân bố theo địa bàn với lựa chọn xem theo địa bàn trước sáp nhập; top phường và xã; trạng thái thành phần hệ thống; hoạt động gần đây.
API, khớp một đối một với `../specs/openapi.yaml` (đường dẫn gốc `/api/v1`):

```http
GET /api/v1/admin/dashboard
GET /api/v1/admin/reports/by-admin-unit
GET /api/v1/admin/audit-logs/summary
GET /api/v1/admin/audit-logs
GET /api/v1/admin/integrations
```

Xem theo địa bàn trước sắp xếp là tham số `legacy_province_code` của `GET /api/v1/admin/reports/by-admin-unit`, không phải một endpoint riêng. Khối trạng thái thành phần hệ thống lấy từ `GET /api/v1/admin/integrations`.

Nguồn từng khối (đề xuất của tài liệu, task T1.C2; trường chi tiết ở [đặc tả API](04-api.md) mục 3.12 và 3.13):

| Khối trên `AdminDashboard.dc.html` | Nguồn |
|---|---|
| Bốn thẻ số liệu: giao dịch trong kỳ, chờ xác thực và thời gian xử lý trung bình, người dùng, tổng giá trị | `GET /api/v1/admin/dashboard`, kèm giá trị kỳ trước để giao diện tính mức thay đổi |
| Dòng "Số hoá đất đai" ở chân màn | `GET /api/v1/admin/dashboard`, khối số hoá; mẫu số `[CẦN CHỐT]` theo D-07 và `CC-39` |
| Giao dịch theo địa bàn, theo địa bàn trước sáp nhập | `GET /api/v1/admin/reports/by-admin-unit`, nhóm theo địa bàn trước sắp xếp |
| Top phường, xã | `GET /api/v1/admin/reports/by-admin-unit`, nhóm theo phường, xã, sắp xếp giảm dần theo số giao dịch |
| Trạng thái hệ thống | `GET /api/v1/admin/integrations` |
| Hoạt động gần đây | `GET /api/v1/admin/audit-logs` (vài bản ghi mới nhất). `GET /api/v1/admin/audit-logs/summary` chỉ trả bốn số đếm của `A-10` |

`GET /api/v1/admin/dashboard` mở cho cả ba vai trò nghiệp vụ, còn hai endpoint nhật ký kiểm toán chỉ mở cho `unit_leader` và `system_admin`: với cán bộ tiếp nhận và cán bộ xác thực, khối hoạt động gần đây báo không có quyền xem tại chỗ, các khối khác vẫn hiển thị.
Trạng thái rỗng: cán bộ phụ trách địa bàn chưa có hồ sơ nào trong kỳ thì hiển thị số 0 kèm nhãn kỳ, vì ở đây số 0 là thông tin có nghĩa.
Trạng thái lỗi: khối trạng thái hệ thống lỗi thì hiển thị "không xác định", không hiển thị "hoạt động". Tuyệt đối không hiển thị số liệu suy đoán khi nguồn lỗi.

**A-02 — Danh sách hồ sơ giao dịch (`/admin/ho-so`)**
Mục đích: phân bố hồ sơ theo bước quy trình bấm được để lọc; cảnh báo hồ sơ quá hạn; bộ lọc theo nhóm (tất cả, quá hạn, chờ bổ sung, có tranh chấp, giá bất thường, chưa phân công), theo địa bàn, theo cán bộ, theo hình thức giao dịch; bảng nhiều cột kèm cột thời hạn và hành động theo ngữ cảnh; khối lượng công việc theo cán bộ; thời gian xử lý trung bình theo bước.
API, khớp một đối một với `../specs/openapi.yaml` (đường dẫn gốc `/api/v1`):

```http
GET  /api/v1/admin/cases
GET  /api/v1/admin/cases/summary
GET  /api/v1/admin/workload
POST /api/v1/admin/workload/rebalance
GET  /api/v1/admin/reports/processing-time
POST /api/v1/admin/cases/bulk-assign
POST /api/v1/admin/exports
```

Phân bố theo bước và số quá hạn nằm trong `GET /api/v1/admin/cases/summary`; nhóm lọc hồ sơ quá hạn là tham số `sla_breached` của `GET /api/v1/admin/cases`, không phải endpoint riêng.
Trạng thái rỗng: bộ lọc không ra kết quả thì nêu bộ lọc đang áp và nút xoá. Không có hồ sơ chưa phân công thì ẩn nhóm lọc đó.
Trạng thái lỗi: xuất danh sách vượt 500 bản ghi thì không tải tệp ngay mà chuyển sang luồng chờ phê duyệt của lãnh đạo, có thông báo rõ (`AC-032`, `BR-064`). Phân công hàng loạt thất bại một phần thì báo rõ hồ sơ nào không phân công được và vì sao, không coi là thành công toàn bộ.

**A-03 — Chi tiết hồ sơ, góc nhìn quản trị (`/admin/ho-so/:case_code`)**
Mục đích: toàn bộ dữ liệu hồ sơ, thông tin thửa đất và Giấy chứng nhận kèm cảnh báo lệch địa chỉ cũ sau sắp xếp đơn vị hành chính, các bên tham gia với trạng thái xác thực VNeID, giấy tờ, lịch sử xử lý, khối mốc trên sổ cái (`UI-13`), và các hành động theo trạng thái: in hồ sơ, phân công lại, can thiệp.
API, khớp một đối một với `../specs/openapi.yaml` (đường dẫn gốc `/api/v1`):

```http
GET  /api/v1/admin/cases/{id}
GET  /api/v1/admin/cases/{id}/history
POST /api/v1/admin/cases/{id}/receive
GET  /api/v1/admin/cases/{id}/risk-flags
POST /api/v1/admin/cases/{id}/risk-flags/{flag_id}/review
POST /api/v1/admin/cases/{id}/assign
POST /api/v1/admin/cases/{id}/notes
GET  /api/v1/admin/parcels/{id}
POST /api/v1/admin/parcels/{id}/confirm-admin-unit
GET  /api/v1/admin/admin-units/mappings/resolve
```

**Thao tác "Tiếp nhận hồ sơ" (bước 2) trên màn hình này** (đề xuất của tài liệu, task T2.C12, từ báo cáo V2 lần 3 lỗi L7; `[CẦN CHỐT]` `CC-195`). Hồ sơ `submitted` thuộc phạm vi của người xem, người xem có `case.intake` (`receiving_officer`, `unit_leader`) và hình thức giao dịch được giao: màn hình hiện nút "Tiếp nhận hồ sơ", gọi `POST /api/v1/admin/cases/{id}/receive` với `If-Match` là `version` vừa đọc; thành công thì tải lại hồ sơ, trạng thái `received`. Hai đường còn lại của bước 2 ([nghiệp vụ](01-nghiep-vu.md) mục 3.2: thiếu thành phần hồ sơ thì yêu cầu bổ sung, không thuộc thẩm quyền hay không hợp lệ về hình thức thì từ chối theo mẫu) đặt cạnh nút này khi người xem có `case.request_supplement`, `case.reject`, và dùng cùng hộp thoại với `A-04` (từ chối qua `UI-11`, ký số). Không có trạng thái `submitted` hoặc thiếu quyền thì không hiện nút (không hiện nút tắt). Lỗi `409 CONFLICT_STALE_VERSION` thì báo hồ sơ vừa thay đổi và tải lại; `403 CASE_TYPE_NOT_ASSIGNED` nêu rõ hình thức chưa được giao. `/receive` hiện không có khối `signature` ([API](04-api.md) mục 3.6 "Kiểm chữ ký số của thao tác"); khi thêm thì nút này đi qua `UI-11` như duyệt và từ chối.

Lý do chọn nút thay cho "tiếp nhận tự động": artboard `CaseDetail.dc.html` (khách đã chốt) ghi ở dòng nộp hồ sơ "tiếp nhận tự động, phân công cán bộ theo địa bàn", nhưng [nghiệp vụ](01-nghiep-vu.md) bước 2 giao việc tiếp nhận cho **cán bộ tiếp nhận** của UBND cấp xã, kèm hai ngoại lệ cần người quyết (thiếu thành phần, không thuộc thẩm quyền); hai artboard khác cũng coi tiếp nhận là một bước có thời hạn tính bằng ngày làm việc (`Settings.dc.html` "Bước 2 — Tiếp nhận hồ sơ", `TransactionCases.dc.html` "Gửi duyệt → tiếp nhận 0,4 / 1 ngày"), và [phân quyền](06-phan-quyen.md) mục 2.1 có mã quyền `case.intake` riêng. Đề xuất đọc câu trên artboard là **phân công tự động** (`BR-021`, hệ thống tự chuyển hồ sơ về chi nhánh phụ trách khi tiếp nhận), còn quyết định tiếp nhận do cán bộ bấm. Nếu chủ đầu tư chốt tiếp nhận tự động thì `transaction-service` tự chuyển `submitted → received` dưới tác nhân `system` và nút này bỏ đi; chờ trả lời ở `CC-195` ([việc cần chốt](12-viec-can-chot.md), mâu thuẫn `P5-23`).

Các bên tham gia và danh sách giấy tờ nằm **trong phản hồi** của `GET /api/v1/admin/cases/{id}`, không có endpoint riêng. Xác nhận đơn vị hành chính cho địa chỉ cũ là thao tác trên thửa đất (`confirm-admin-unit`), không phải trên hồ sơ. Chức năng in hồ sơ chưa có endpoint, xem `[CẦN CHỐT]` ở cuối mục 3.

**Khối mốc trên sổ cái (`UI-13`) trên màn hình này.** Bản ghi ghi mốc nằm trong phản hồi của `GET /api/v1/admin/cases/{id}`, trường `blockchain_anchor`; không có endpoint riêng cho hồ sơ. Khối hiển thị: mã xác minh (chính là `tx_hash` trên lớp primary), liên kết tra cứu công khai, **tên lớp sổ cái đã ghi mốc** (`local_hash_chain`, `besu` hoặc `ndachain`, hiển thị bằng nhãn tiếng Việt qua bảng ánh xạ chung của `UI-02`), trạng thái đã ghi hay đang chờ, và — vì đây là cổng cán bộ — số khối, số sự kiện trong lô và số validator đã xác nhận, đúng như artboard `CaseDetail.dc.html`. Số khối và số validator chỉ có khi lớp là mạng blockchain; với lớp chuỗi băm nội bộ thì hiển thị dấu gạch. Đối chiếu kỹ thuật sâu hơn (bằng chứng Merkle, đối chiếu hai lớp khi ghi kép) vẫn ở `A-10`. Khối `UI-13` ở cổng công dân không hiển thị số khối hay số validator; số khối của lô Besu đã xác nhận chỉ hiện ở màn `C-23` Sổ cái minh bạch (bộ trường công khai đã lọc), không kèm nội dung hồ sơ/PII/người thực hiện. Số validator không công khai ở cổng công dân.

Khối này **không có thao tác nào**: không có nút ghi mốc lại, không có nút bỏ qua, không có công tắc. Ghi mốc là tác vụ bất đồng bộ của hệ thống, không phải một hành động của cán bộ xử lý hồ sơ.

Trạng thái rỗng: hồ sơ chưa có giấy tờ nào do công dân nộp (giấy tờ nhân thân lấy từ VNeID) thì nêu rõ nguồn từng giấy tờ, không để trống. Hồ sơ chưa phát sinh mốc nào (hồ sơ nháp) thì khối `UI-13` nêu rõ chưa có mốc, không hiển thị khối rỗng và không hiển thị dấu gạch như thể đã có mốc nhưng thiếu dữ liệu.
Trạng thái lỗi: khi địa chỉ trên Giấy chứng nhận ghi đơn vị hành chính cũ, màn hình phải hiển thị khối cảnh báo và chặn chuyển bước 7 cho tới khi cán bộ xác nhận đơn vị hiện hành (`BR-019`). Mốc còn ở trạng thái chờ ghi thì khối `UI-13` hiển thị **đang chờ ghi mốc**, không bao giờ hiển thị đã ghi (`AC-054`); trạng thái chờ **không** chặn cán bộ xử lý hồ sơ, vì hành động nghiệp vụ không chờ ghi mốc thành công. Bản ghi ngoài phạm vi dữ liệu trả 404.

**A-04 — Xác thực pháp lý (`/admin/xac-thuc`, `/admin/xac-thuc/:case_code`)**
Mục đích: hàng chờ xác thực của cán bộ; khối kiểm 4 điều kiện Điều 55 với nguồn dữ liệu và trạng thái từng điều kiện; danh sách hồ sơ đính kèm; năm hành động: duyệt, yêu cầu bổ sung, từ chối, chuyển cán bộ, ghi chú.
API, khớp một đối một với `../specs/openapi.yaml` (đường dẫn gốc `/api/v1`):

```http
GET   /api/v1/admin/verifications
GET   /api/v1/admin/cases/{id}/verification
POST  /api/v1/admin/cases/{id}/verification/refresh
PATCH /api/v1/admin/cases/{id}/verification/{condition_code}
POST  /api/v1/admin/cases/{id}/approve
POST  /api/v1/admin/cases/{id}/leader-approve
POST  /api/v1/admin/cases/{id}/reject
POST  /api/v1/admin/cases/{id}/request-supplement
POST  /api/v1/admin/cases/{id}/suspend
POST  /api/v1/admin/cases/{id}/resume
POST  /api/v1/admin/cases/{id}/assign
POST  /api/v1/admin/cases/{id}/notes
GET   /api/v1/admin/reject-reasons
POST  /api/v1/admin/signing-requests
GET   /api/v1/admin/signing-requests/{id}
```

Bước ký số của duyệt, từ chối, trình lãnh đạo duyệt (đề xuất của tài liệu, task T2.C11; [API](04-api.md) mục 3.6a, `QT-SR9`): hộp thoại `UI-11` dựng đối tượng được ký của chính thao tác (`action_code` theo `QT-SIG1`, `target_version` là `If-Match` đã chuẩn hoá, `body` bỏ khối `signature`), gọi `POST /admin/signing-requests`, thăm dò tới `signed`, rồi gửi thao tác. Cán bộ chưa có chứng thư được khai (`422 SIGNER_CERTIFICATE_NOT_REGISTERED`) thì hộp thoại nêu rõ phải đề nghị quản trị hệ thống khai chứng thư, không đóng hộp thoại. Cùng cách ký áp cho mọi màn có `UI-11` (`A-03`, `A-05`, `A-06`, `A-07`, `A-11`).

**Danh sách hồ sơ đính kèm không có giấy tờ nhân thân** (CLAUDE.md ràng buộc 8, `BR-004`). Artboard `OfficerVerify.dc.html` liệt kê tệp "CMND_chu_so_huu.pdf" trong tài liệu kèm theo; đó là lỗi của artboard (mâu thuẫn `P5-22` ở [việc cần chốt](12-viec-can-chot.md), chờ chủ thiết kế sửa), không phải yêu cầu. Màn hình này và `A-03` **không** hiển thị dòng, ô tải lên hay nút tải xuống nào cho chứng minh nhân dân, căn cước, hộ khẩu: danh sách chỉ gồm giấy tờ trả về trong `documents` của `GET /api/v1/admin/cases/{id}` (danh mục `document_type` không có loại giấy tờ nhân thân), còn thông tin nhân thân của các bên hiển thị từ dữ liệu VNeID ở khối các bên tham gia kèm nhãn nguồn VNeID.

Ghi kết luận chính thức cho một điều kiện Điều 55 là `PATCH /api/v1/admin/cases/{id}/verification/{condition_code}`. Lời gọi này gửi `If-Match` là `version` của hồ sơ vừa đọc, không phải `version` của dòng kiểm (task T2.C13, [API](04-api.md) `QT-VD1`); gặp `409 CONFLICT_STALE_VERSION` thì tải lại khối kiểm và hồ sơ. **Kiểm bổ sung thứ năm "Không bị hạn chế quyền" không có nút ghi riêng và không có endpoint ghi riêng** (đề xuất của tài liệu, task T2.C13, `QT-V55-6`): đường dẫn `PATCH` trên chỉ nhận bốn khoản Điều 55. Màn hình hiện kết quả kiểm bổ sung (`supplementary_checks` của `GET .../verification`) trong khối riêng của `UI-04`, cho cán bộ chọn kết luận của mình ở khối đó, giữ lựa chọn phía trình duyệt, và gửi trong `supplementary_check_results` của `POST /api/v1/admin/cases/{id}/approve`, tức đi cùng thao tác duyệt và cùng chữ ký số của thao tác duyệt. Kết luận kiểm bổ sung không vào `passed_count`, không hiện là khoản thứ năm. Không đạt thì chặn duyệt hay chỉ cảnh báo: `CC-167`. Chương này trước đây ghi `POST .../eligibility/{condition_code}/decide`, là một đường dẫn không có trong đặc tả; đã sửa theo `../specs/openapi.yaml`. Nút trình lãnh đạo duyệt khi vượt ngưỡng giá trị gọi `leader-approve`, không gọi `approve`.
Trạng thái rỗng: hàng chờ trống thì nêu rõ không có hồ sơ chờ xử lý trong phạm vi phụ trách, không hiển thị danh sách giả.
Trạng thái lỗi: còn điều kiện `manual_check` thì nút duyệt phải bị vô hiệu hoá kèm lý do; nếu vẫn gọi API thì trả 409 (`BR-013`). Từ chối mà chưa chọn mã lý do thì không cho gửi (`BR-009`). Ký số thất bại thì không thay đổi trạng thái hồ sơ và giữ nguyên nội dung cán bộ đã nhập. Giá trị giao dịch vượt ngưỡng thì nút duyệt chuyển thành "trình lãnh đạo duyệt" (`BR-060`). Thửa đất bị ngăn chặn trong lúc đang xác thực thì màn hình phải hiển thị ngay và chặn mọi hành động duyệt (`BR-030`).

**A-05 — Ngăn chặn và hạn chế quyền (`/admin/ngan-chan`)**
Mục đích: cảnh báo hồ sơ đang mở có thửa đất vừa bị ngăn chặn; số liệu văn bản đang hiệu lực, thửa đất bị ảnh hưởng, mới nhận và sắp hết hiệu lực; bộ lọc theo loại và cơ quan ban hành; bảng văn bản; khối nguồn tiếp nhận với trạng thái từng nguồn; khối tác động lên Điều 55; danh sách sắp hết hiệu lực cần rà.
API, khớp một đối một với `../specs/openapi.yaml` (đường dẫn gốc `/api/v1`):

```http
GET   /api/v1/admin/restrictions
GET   /api/v1/admin/restrictions/summary
GET   /api/v1/admin/restrictions/sources
GET   /api/v1/admin/restrictions/{id}
PATCH /api/v1/admin/restrictions/{id}
POST  /api/v1/admin/restrictions
POST  /api/v1/admin/restrictions/{id}/release
GET   /api/v1/admin/cases
```

Danh sách sắp hết hiệu lực là `GET /api/v1/admin/restrictions?status=expiring`. Hồ sơ bị ảnh hưởng tra bằng `GET /api/v1/admin/cases` lọc theo thửa đất, không có endpoint riêng.
Trạng thái rỗng: không có hồ sơ nào bị ảnh hưởng thì ẩn khối cảnh báo đầu trang. Không có văn bản sắp hết hiệu lực thì nêu rõ.
Trạng thái lỗi: nhập văn bản thiếu tệp quét thì không cho lưu (`BR-036`). Văn bản hết hiệu lực không tự gỡ chặn; màn hình phải thể hiện rõ cần cán bộ xác nhận (`BR-033`). Khối nguồn tiếp nhận phải hiển thị nguồn Toà án nhân dân ở trạng thái chưa kết nối kèm cảnh báo rủi ro, không được làm nhẹ đi.

**A-06 — Quản lý thửa đất và hồ sơ pháp lý (`/admin/thua-dat`)**
Mục đích: số liệu thửa đất và tỷ lệ số hoá; trạng thái và thời điểm đồng bộ iLIS; khối chuyển đổi địa chỉ sau sắp xếp đơn vị hành chính với ba nhóm (đã đối chiếu tự động, cần xác minh thủ công, không khớp) và ví dụ trường hợp cần xác minh; bộ lọc địa bàn, loại đất, trạng thái Giấy chứng nhận; bảng thửa đất.
API, khớp một đối một với `../specs/openapi.yaml` (đường dẫn gốc `/api/v1`):

```http
GET   /api/v1/admin/parcels
GET   /api/v1/admin/parcels/{id}
PATCH /api/v1/admin/parcels/{id}
GET   /api/v1/admin/parcels/{id}/allowed-case-types
POST  /api/v1/admin/parcels/{id}/resync
POST  /api/v1/admin/parcels/{id}/confirm-admin-unit
GET   /api/v1/admin/parcels/address-resolution
GET   /api/v1/admin/admin-units/mappings/resolve
POST  /api/v1/admin/sync-jobs
GET   /api/v1/admin/data-quality/summary
```

Sửa dữ liệu pháp lý thửa đất là `PATCH /api/v1/admin/parcels/{id}`, có ký số bắt buộc; không có endpoint `/legal` riêng. Hàng chờ đối chiếu địa chỉ là `GET /api/v1/admin/parcels/address-resolution`; toàn bộ bảng ánh xạ và các ca một địa bàn cũ tách vào nhiều đơn vị hiện hành xử lý ở màn hình riêng `A-13`, còn số liệu chất lượng dữ liệu đầy đủ ở `A-19`; màn hình này chỉ hiển thị ba nhóm tổng hợp và dẫn sang hai màn đó. Số liệu thửa đất và tỷ lệ số hoá lấy từ `meta` của `GET /api/v1/admin/parcels` và từ `GET /api/v1/admin/data-quality/summary`. Nhập thửa đất theo lô chưa có endpoint, xem `[CẦN CHỐT]` ở cuối mục 3.
Trạng thái rỗng: không còn bản ghi cần xác minh thủ công thì nêu rõ, vì đây là số liệu lãnh đạo theo dõi.
Trạng thái lỗi: đầu nối iLIS lỗi thì vô hiệu hoá nút đồng bộ thủ công và nêu thời điểm đồng bộ thành công cuối. Sửa dữ liệu pháp lý luôn phải ký số và ghi nhật ký kèm giá trị cũ và giá trị mới; hệ thống không ghi đè dữ liệu gốc trên iLIS (`BR-017`).

**A-07 — Tài chính và đặt cọc (`/admin/tai-chinh`)**
Mục đích: bốn phần — tiền đặt cọc, thu ngân sách, đối soát Kho bạc, hoàn trả. Cảnh báo giao dịch lệch khi đối soát; bảng tiền cọc theo trạng thái; cơ cấu thu ngân sách theo khoản; thông tin tài khoản tạm giữ; quy tắc xử lý tiền cọc.
API, khớp một đối một với `../specs/openapi.yaml` (đường dẫn gốc `/api/v1`):

```http
GET  /api/v1/admin/escrow
GET  /api/v1/admin/escrow/summary
POST /api/v1/admin/escrow/{id}/movements
GET  /api/v1/admin/reconciliations
POST /api/v1/admin/reconciliations/run
POST /api/v1/admin/reconciliations/{id}/resolve
GET  /api/v1/admin/reports/revenue
POST /api/v1/admin/exports
```

Lệnh giải ngân và lệnh hoàn trả là hai loại biến động của cùng endpoint `POST /api/v1/admin/escrow/{id}/movements`, phân biệt bằng `movement_type`; mỗi lệnh phải ký số. **Chưa có giao diện ghi biến động tiền cọc** (task T3.C3, từ báo cáo T3.10; [việc cần chốt](12-viec-can-chot.md) mục `P5-26`): artboard `Escrow.dc.html` chỉ vẽ bảng tiền cọc theo trạng thái, không vẽ nút, hộp thoại hay trường nhập cho giải ngân, hoàn trả (`POST /api/v1/admin/escrow/{id}/movements`), nên web ở T3.10 không dựng thao tác này và không tự nghĩ bố cục. Cho tới khi có artboard, biến động tiền cọc chỉ ghi được qua API (lãnh đạo đơn vị, ký số, `Idempotency-Key`); màn A-07 chỉ hiển thị trạng thái. Khi có artboard, hộp thoại dùng `UI-11` (hành động cần ký số), và vẫn không hiện cho khoản `disputed` (`BR-044`). Giao dịch lệch khi đối soát xử lý bằng `POST /api/v1/admin/reconciliations/{id}/resolve`.
Trạng thái rỗng: không có giao dịch lệch thì ẩn khối cảnh báo và hiển thị kết quả đối soát gần nhất với số giao dịch khớp.
Trạng thái lỗi: đầu nối Kho bạc lỗi thì vô hiệu hoá nút chạy đối soát và nêu rõ thời điểm đối soát thành công cuối. Tiền cọc ở `disputed` không được hiện nút giải ngân và nút hoàn trả (`BR-044`). Mọi lệnh về tiền phải ký số; Kho bạc là bên thực hiện, giao diện phải nói rõ sàn chỉ ra lệnh theo trạng thái hồ sơ.

**A-08 — Người dùng và phân quyền (`/admin/nguoi-dung`)**
Mục đích: số liệu người dùng theo nhóm; hai thẻ cán bộ nội bộ và công dân; bộ lọc theo vai trò, đơn vị, trạng thái; bảng người dùng với hành động sửa và mở khoá; ma trận vai trò và quyền hạn; cấu hình phạm vi dữ liệu theo đơn vị hành chính cho từng vai trò; chính sách bảo mật tài khoản cán bộ; trạng thái rà soát quyền định kỳ.
API, khớp một đối một với `../specs/openapi.yaml` (đường dẫn gốc `/api/v1`):

```http
GET   /api/v1/admin/users
POST  /api/v1/admin/users
GET   /api/v1/admin/users/{id}
PATCH /api/v1/admin/users/{id}
POST  /api/v1/admin/users/{id}/lock
POST  /api/v1/admin/users/{id}/unlock
POST  /api/v1/admin/users/{id}/reset-password
POST  /api/v1/admin/users/{id}/second-factor/reset
PUT   /api/v1/admin/users/{id}/assigned-case-types
GET   /api/v1/admin/users/{id}/sessions
POST  /api/v1/admin/users/{id}/sessions/{sid}/revoke
POST  /api/v1/admin/users/{id}/sessions/revoke-all
GET   /api/v1/admin/roles
GET   /api/v1/admin/access-reviews
POST  /api/v1/admin/access-reviews
POST  /api/v1/admin/access-reviews/{id}/close
POST  /api/v1/admin/users/{id}/access-review
GET   /api/v1/admin/settings
PUT   /api/v1/admin/settings/{key}
GET   /api/v1/admin/signer-bindings
POST  /api/v1/admin/signer-bindings
POST  /api/v1/admin/signer-bindings/{id}/revoke
```

Chứng thư ký số cá nhân của từng cán bộ (đề xuất của tài liệu, task T2.C11, `CC-176` còn mở; [API](04-api.md) `QT-SB1`–`QT-SB5`): quản trị hệ thống khai tài khoản ký ở nhà cung cấp cho một cán bộ, hệ thống tự lấy số sê-ri, tổ chức cấp, hiệu lực từ chứng thư; thu hồi có lý do. Không khai cho chính mình. Artboard `UserManagement.dc.html` chỉ có dòng chính sách "Ký số khi duyệt hồ sơ — Chữ ký số cá nhân, không dùng mật khẩu", không vẽ khối khai chứng thư; khối này đặt trong trang sửa tài khoản cán bộ, dùng bảng và trường theo hệ thiết kế, không thêm màn riêng.

Ma trận vai trò và quyền hạn nằm trong `GET /api/v1/admin/roles`, không có endpoint `/permissions` riêng. Phạm vi dữ liệu và vai trò đặt bằng `PATCH /api/v1/admin/users/{id}`. Chính sách bảo mật tài khoản là các khoá cấu hình nhóm `security`, đọc và sửa qua `/admin/settings`. Mở đợt rà soát quyền là `POST /api/v1/admin/access-reviews`, danh sách đợt là `GET` cùng đường dẫn (task T2.C3); đánh dấu từng tài khoản đã rà soát và đóng đợt thêm ở task T2.C5 (đề xuất). Thẻ "công dân" của màn này: không có endpoint danh sách công dân cho cổng quản trị, vì [phân quyền](06-phan-quyen.md) không có mã quyền nào cho cán bộ hay quản trị hệ thống xem danh sách tài khoản công dân và ràng buộc 9 cấm quản trị hệ thống xem dữ liệu cá nhân của công dân; thẻ hiển thị gì: `[CẦN CHỐT]` `CC-183`, tới khi chốt giao diện hiển thị dấu gạch.
Trạng thái rỗng: đơn vị chưa có cán bộ nào thì nêu rõ, vì đây có thể là thiếu sót cần xử lý.
Trạng thái lỗi: không cho lưu khi gán hai vai trò xung đột (`AC-012`), khi tạo hai tài khoản cán bộ cùng số định danh (`AC-039`), hoặc khi đặt phạm vi dữ liệu rỗng cho vai trò nghiệp vụ. Khoá tài khoản khi cán bộ còn giữ hồ sơ đang xử lý thì buộc phân công lại trước (`AC-038`). Màn hình phải hiển thị cảnh báo đã có trong thiết kế: nếu không giới hạn phạm vi thì một cán bộ cấp xã xem được dữ liệu đất đai của toàn thành phố.

**A-09 — Báo cáo và thống kê (`/admin/bao-cao`)**
Mục đích: lọc theo khoảng thời gian, địa bàn (theo khu vực đăng ký, theo phường và xã, và theo địa bàn trước sáp nhập), hình thức giao dịch; chỉ số tổng hợp; xu hướng 12 tháng; phân tích theo địa bàn; xuất Excel và PDF.
API, khớp một đối một với `../specs/openapi.yaml` (đường dẫn gốc `/api/v1`):

```http
GET  /api/v1/admin/reports/case-volume
GET  /api/v1/admin/reports/by-admin-unit
GET  /api/v1/admin/reports/by-case-type
GET  /api/v1/admin/reports/article55-pass-rate
GET  /api/v1/admin/reports/processing-time
GET  /api/v1/admin/reports/revenue
GET  /api/v1/admin/periodic-reports
POST /api/v1/admin/exports
GET  /api/v1/admin/exports/{id}
POST /api/v1/admin/exports/{id}/approve
GET  /api/v1/admin/exports/{id}/download
```

Xu hướng 12 tháng nằm trong `GET /api/v1/admin/reports/case-volume`. Màn hình này là báo cáo quản trị, xem bất kỳ lúc nào, không có kỳ và không có hạn nộp; báo cáo phải nộp theo biểu mẫu của cơ quan cấp trên là màn hình riêng `A-20`, dùng chung nguồn số liệu nhưng chốt số theo mốc kỳ. Ba cách nhóm theo địa bàn (theo khu vực đăng ký, theo phường và xã, theo địa bàn trước sắp xếp) đều là tham số của `GET /api/v1/admin/reports/by-admin-unit`, không phải ba endpoint.
Trạng thái rỗng: kỳ được chọn không có dữ liệu thì hiển thị số 0 kèm nhãn kỳ và địa bàn, không ẩn khối.
Trạng thái lỗi: xuất vượt 500 bản ghi chuyển sang luồng chờ phê duyệt (`BR-064`). Báo cáo đang tính dở thì hiển thị trạng thái đang xử lý, không hiển thị số liệu một phần như số liệu đầy đủ.

**A-10 — Nhật ký kiểm toán và bảo mật (`/admin/nhat-ky`)**
Mục đích: số liệu sự kiện trong ngày, đăng nhập thất bại, cảnh báo bất thường, thao tác nhạy cảm; bộ lọc theo loại hành động và **theo lớp sổ cái**; bảng sự kiện với thời gian, người dùng, hành động, đối tượng, địa chỉ IP, kết quả; danh sách cảnh báo bảo mật; khối trạng thái sổ cái ba lớp.
API, khớp một đối một với `../specs/openapi.yaml` (đường dẫn gốc `/api/v1`):

```http
GET  /api/v1/admin/audit-logs
GET  /api/v1/admin/audit-logs/summary
GET  /api/v1/admin/audit-logs/security-alerts
GET  /api/v1/admin/audit-logs/{id}/proof
GET  /api/v1/admin/anchors
GET  /api/v1/admin/ledger/status
POST /api/v1/admin/audit-logs/export
```

Kết xuất nhật ký đi qua endpoint riêng `POST /api/v1/admin/audit-logs/export`, không qua `/admin/exports`; vẫn áp đúng luồng phê duyệt vượt 500 bản ghi. Hàng chờ ghi mốc đọc ở `GET /api/v1/admin/anchors`, lọc được theo lớp bằng tham số `network`. Ghi nhận đã xem một cảnh báo bảo mật chưa có endpoint, xem `[CẦN CHỐT]` ở cuối mục 3.

**Khối trạng thái sổ cái — phải thấy được lớp nào đang là primary.** Nguồn: `GET /api/v1/admin/ledger/status`. Khối hiển thị **ba dòng, luôn đủ ba dòng**, một dòng cho mỗi lớp, kể cả lớp chưa kết nối:

| Cột | Nội dung |
|---|---|
| Lớp | Nhãn tiếng Việt của `network`: chuỗi băm nội bộ (`local_hash_chain`), mạng Besu riêng của thành phố (`besu`), NDAChain (`ndachain`) |
| Vai trò | Nhãn của `role`, lấy đúng enum `anchor_role` **ba giá trị**: **đang là chính** (`primary`), đang ghi song song (`secondary`), giữ lịch sử và vẫn ghi (`archive`). Lớp chưa có vai trò nào trong pha hiện tại trả `role = null`: hiển thị **theo lộ trình**, không hiển thị dấu gạch như thể thiếu dữ liệu. Dòng `primary` phải **nổi bật nhất** của khối, không trộn lẫn với hai dòng còn lại. Không có nhãn nào nghĩa là "đã tắt": `archive` vẫn ghi |
| Trạng thái | Lấy đúng enum `integration_status` **bốn giá trị**: `healthy`, `degraded`, `down`, `not_connected`, dùng đúng bảng ánh xạ nhãn và màu của `UI-02`. Enum không có giá trị `failing` |
| Cơ chế đồng thuận | Thuộc **lớp Besu**: hiển thị `IBFT 2.0` kèm **số validator là 4**. Với lớp chuỗi băm nội bộ và lớp NDAChain chưa kết nối thì hiển thị **dấu gạch**, không hiển thị số 0 và không để trống. Trường này từng bị bỏ khỏi đặc tả và nay hoàn nguyên: nó là thuộc tính của một lớp, không phải thuộc tính của toàn hệ thống |
| Ghi mốc gần nhất | Thời điểm ghi mốc thành công gần nhất trên lớp đó, hoặc dấu gạch với lớp chưa ghi lần nào |
| Chờ ghi mốc | Số bản ghi còn chờ ghi mốc trên lớp đó, kèm thời điểm của bản ghi chờ cũ nhất. Bằng 0 thì ghi rõ "không còn bản ghi chờ", không để trống |

Khối này **chỉ đọc**. Không có nút đổi lớp primary trên màn hình nhật ký; thao tác đó ở `A-12` và cần phê duyệt của lãnh đạo đơn vị. Không có nút nào tắt ghi mốc, ở màn hình này hay bất kỳ màn hình nào.

Bảng sự kiện có cột lớp sổ cái của mốc tương ứng, và bộ lọc theo lớp. Một bản ghi ghi mốc trên hai lớp cùng lúc (Phase 2a, dual-write) thì cột này hiển thị **cả hai lớp**, không chỉ lớp primary, và không nhân dòng sự kiện thành hai.

Trạng thái rỗng: không có cảnh báo bảo mật thì nêu rõ, không ẩn khối, vì việc không có cảnh báo là thông tin có giá trị. Lớp NDAChain ở `role = null` và `status = not_connected` thì nêu rõ là theo lộ trình, chưa kết nối; không ẩn dòng đó khỏi khối, vì biết lộ trình còn một bước nữa là thông tin có giá trị với người kiểm toán.
Trạng thái lỗi: hàng đợi ghi mốc còn bản ghi chưa ghi thành công thì phải hiển thị số lượng và thời điểm cũ nhất, không hiển thị chỉ số khối mới nhất như thể mọi thứ đã ghi xong (`AC-054`). Lớp Besu có số validator online xuống dưới 3 thì mạng không đạt đồng thuận: khối phải hiển thị cảnh báo mức cao, không chỉ chuyển trạng thái sang `degraded` cho qua. Hai lớp cùng ở `role = primary` là lỗi dữ liệu, không phải một trạng thái hợp lệ: hiển thị trạng thái lỗi của khối (`UI-18`), không tự chọn một lớp để hiện. Xuất nhật ký cần phê duyệt (`AC-032`).

**Hai thẻ của A-10.** Đề xuất của tài liệu: `/admin/nhat-ky` có hai thẻ — "Nhật ký kiểm toán" (mặc định) và "Sổ cái Blockchain"; thẻ đang chọn nằm ở tham số truy vấn `muc=so-cai` (không có `muc` hoặc giá trị khác là thẻ nhật ký) để dẫn lại được. Cả hai thẻ chỉ đọc: không có nút sửa, xoá mốc, gửi lại bằng tay hay tắt ghi mốc.

**Thẻ "Sổ cái Blockchain" (`?muc=so-cai`)** — đề xuất của tài liệu, chỉ đọc, dùng lại `GET /api/v1/admin/anchors` và `GET /api/v1/admin/ledger/status`, không thêm endpoint hay mã quyền.
Nguồn: `GET /api/v1/admin/anchors` có phân trang, lọc phía máy chủ **chỉ** theo `network`; lọc theo trạng thái lô và tìm kiếm từ khoá làm phía trình duyệt trên các dòng đã tải. Trình duyệt tải tối đa 10 trang × 100 lô (1.000 lô); nếu còn trang chưa tải hoặc chạm trần mà `meta` vắng mặt/không có tổng số lô thì hiển thị cảnh báo dữ liệu chưa đầy đủ kèm số lô đã tải (và tổng số lô nếu có), nêu rõ có thể còn lô chưa tải, gợi ý lọc theo lớp hoặc tìm trong các lô đã tải, không trình bày như toàn bộ sổ cái. `GET /api/v1/admin/ledger/status` cung cấp lớp ghi kép hiện tại và khối trạng thái ba lớp.
Bảng danh sách hiển thị lớp sổ cái và vai trò của lớp (`network`, `anchor_role`), trạng thái lô (`status`) kèm trạng thái đối chiếu (`cross_check_status`, bỏ qua `not_applicable`), số khối (`block_number`), mã giao dịch (`tx_hash`), gốc Merkle (`merkle_root`), số bản ghi (`event_count`), thời điểm xác nhận (`confirmed_at`) và nút "Chi tiết". Tìm kiếm phía trình duyệt chạy trên các trường kỹ thuật của lô (mã lô, mã nhóm lô, chế độ, lớp, vai trò, mã giao dịch, gốc Merkle, chain ID, số khối, số bản ghi, trạng thái, đối chiếu, thời điểm, lỗi gần nhất). Khối tổng hợp cho biết tổng số lô ghi mốc (total_items trong `meta`; thiếu thì dấu gạch), số bản ghi chờ ghi mốc cộng từ pending_by_network trong `meta` (giá trị không phải số, âm hoặc không hữu hạn thì hiển thị dấu gạch kèm "Chưa đọc được số liệu", không quy về 0; bằng 0 thì ghi rõ "Không còn bản ghi chờ"), lớp đang là chính (primary_network trong `meta`) và lớp ghi kép (secondary_network của `/api/v1/admin/ledger/status`; không có thì "Không ghi kép"); đọc `/api/v1/admin/ledger/status` lỗi thì hiển thị dấu gạch kèm "Không đọc được trạng thái lớp", không hiển thị "Không ghi kép".
Hàng `pending` hoặc `failed` không bao giờ được hiển thị mã giao dịch hay số khối thay thế; trường vắng hoặc `null` hiển thị dấu gạch. Lô `pending` nêu rõ chưa được lớp sổ cái xác nhận nên chưa có mã giao dịch hay số khối, bản ghi đang trong hàng đợi ghi mốc và nghiệp vụ không bị chặn; lô `failed` nêu rõ lần gửi gần nhất thất bại, hệ thống giữ lô trong hàng đợi và tự thử lại, không hiển thị mã thay thế.
Hộp thoại "Chi tiết" hiển thị toàn bộ trường kỹ thuật của `AnchorRef`: lớp sổ cái, vai trò của lớp, trạng thái, đối chiếu, chế độ (`anchor_mode`), số khối, chain ID, số bản ghi, mã lô (`id`), mã nhóm lô (`anchor_group_id`), mã giao dịch, gốc Merkle, thời điểm gửi (`submitted_at`), xác nhận (`confirmed_at`), đối chiếu (`cross_checked_at`), ghi chú đối chiếu (`cross_check_note`), số lần thử lại (`retry_count`) và lỗi gần nhất (`last_error`) khi có; các giá trị kỹ thuật chính (mã lô, mã nhóm lô, mã giao dịch, gốc Merkle) có nút sao chép. Với `local_hash_chain`, mã giao dịch, chain ID và số khối là không có và hiển thị dấu gạch (mã giao dịch ghi rõ lớp chuỗi băm nội bộ không có mã giao dịch). Hộp thoại chỉ chứa dữ liệu kỹ thuật, không có nội dung hồ sơ, dữ liệu cá nhân hay giá giao dịch.
Nút "Kiểm tra dữ liệu lô" chỉ rà cấu trúc tối thiểu trên **các lô đã tải**: trạng thái lô phải có và thuộc enum hợp lệ; lô có `id` phải có `anchor_group_id`, `anchor_mode`, `network`, `anchor_role` và `cross_check_status` hợp lệ, lô `confirmed` phải có `merkle_root`; lớp chuỗi khối (`besu`, `ndachain`) ở trạng thái `confirmed` phải có `tx_hash` và `block_number`, trong đó `tx_hash` của Besu phải đúng dạng `0x` + 64 chữ số hex; lớp `local_hash_chain` không được mang `tx_hash`, `block_number` hay `chain_id`; lô `anchor_role = secondary` không được có `cross_check_status = not_applicable`; lô không có `id` phải có trạng thái `pending` và không mang trường của lô đã ghi (`merkle_root`, `tx_hash`, `block_number`, `chain_id`, `network`, `anchor_role`, `cross_check_status`, `event_count`, `submitted_at`, `retry_count`, `last_error`). Kết quả nêu số lô đã kiểm, các lô vi phạm cấu trúc tối thiểu kèm lý do và số lô lệch đối chiếu (`mismatched`) kèm cảnh báo dừng cutover; nếu có cả hai loại thì báo cả hai. Nút này **không** phải phép kiểm toàn chuỗi định kỳ; việc đó do `blockchain-service` thực hiện và màn hình nêu rõ điều này.
Trạng thái rỗng: chưa có lô nào thì nêu rõ; có lô nhưng không khớp bộ lọc thì nêu rõ và gợi ý đổi từ khoá, lớp hoặc trạng thái. Trạng thái lỗi: đọc lô thất bại thì báo lỗi kèm nút thử lại, không hiển thị số liệu tổng hợp như đã đầy đủ.

**Bằng chứng ghi mốc của một dòng nhật ký.** Đề xuất của tài liệu: bảng nhật ký kiểm toán có cột "Bằng chứng"; dòng có `anchor_status` khác `not_applicable` hiện nút "Bằng chứng" (dòng `not_applicable` hiện dấu gạch), mở hộp thoại gọi `GET /api/v1/admin/audit-logs/{id}/proof`, không thêm endpoint hay mã quyền. Hộp thoại hiển thị loại bản ghi (`record_type`, nhãn tiếng Việt theo enum), `record_hash`, `hash_chain_seq`, `anchor_group_id`, primary_network và trạng thái ghi mốc (`anchor_status = anchored` và có ít nhất một lô `confirmed` hiển thị "Đã vào lô ghi mốc"; `anchor_status = anchored` nhưng không có lô `confirmed` nào, ví dụ chỉ có lô `pending`/`submitted`, hiển thị "Đang chờ xác nhận lô"; trường hợp khác (`pending`) hiển thị "Đang chờ ghi mốc"). Trước khi hiển thị, hộp thoại kiểm dạng phản hồi; dữ liệu không hợp lệ (ví dụ thiếu hoặc sai `anchors`, `anchor_status = anchored` mà `anchors` rỗng, giá trị `anchor_status` không hợp lệ, `merkle_proof` không phải mảng, thiếu `record_type`/`record_hash`/primary_network) hiển thị "Dữ liệu bằng chứng không hợp lệ: <lý do>. Không hiển thị giá trị thay thế." thay vì dựng giao diện. Với mỗi phần tử của `anchors[]` (một phần tử cho mỗi lớp đã ghi mốc; ghi kép có nhiều phần tử), hiển thị lớp, vai trò của lớp, trạng thái, trạng thái đối chiếu, chế độ, số khối, chain ID, mã giao dịch, gốc Merkle, số bản ghi, vị trí lá (`leaf_index`), thời điểm gửi/xác nhận/đối chiếu, ghi chú đối chiếu khi lệch (`mismatched`) và đường dẫn Merkle (`merkle_proof`). `merkle_proof` thiếu hoặc `null` hiển thị cảnh báo máy chủ không trả đường dẫn Merkle và không thể tự kiểm chứng. `merkle_proof` rỗng với `leaf_index` bằng 0 hoặc vắng mặt và `event_count = 1` là lô một lá hợp lệ: hiển thị "Lô một bản ghi: đường dẫn Merkle rỗng, lá chính là gốc Merkle (vị trí 0)." khi `anchor_mode = immediate`, còn các chế độ khác (kể cả `batch`) hiển thị "Lô có một bản ghi (event_count = 1): đường dẫn Merkle rỗng, lá chính là gốc Merkle (vị trí 0).". Cùng trường hợp `leaf_index` bằng 0 hoặc vắng mặt nhưng `event_count > 1` hiển thị cảnh báo thiếu dữ liệu chứng minh; thiếu `event_count` hiển thị ghi chú chưa thể xác nhận lô một bản ghi; `merkle_proof` rỗng với `leaf_index` khác 0 hiển thị cảnh báo dữ liệu không nhất quán. Các giá trị băm và mã có nút sao chép; verification_hint hiển thị khi API trả về.
Danh sách `anchors[]` được hiển thị mỗi khi mảng có phần tử, kể cả khi `anchor_status = pending` (máy chủ có thể trả các lô thật của lớp archive/secondary trong khi lớp đang là chính chưa có lô); khi đó hiển thị các lô kèm trạng thái riêng của từng lô và ghi chú "Chưa có lô trên lớp đang là chính; các lô ghi mốc đã biết ở lớp khác được liệt kê bên dưới.". Chỉ khi `anchors` rỗng mới hiển thị thông điệp "Bản ghi đã nối chuỗi băm nội bộ nhưng chưa thuộc lô nào trên lớp đang là chính…", kèm hiển thị "Đang chờ ghi mốc" và không có mã giao dịch hay số khối thay thế. Không bao giờ sinh mã giả. Hộp thoại không chứa nội dung hồ sơ, dữ liệu cá nhân, số tiền hay người thực hiện.
Lỗi: `404 LEDGER_RECORD_NOT_APPLICABLE` hiển thị "Bản ghi này không thuộc diện ghi mốc lên sổ cái."; `403` (không có quyền) hoặc `404` (không thấy hoặc ngoài phạm vi) hiển thị "Không có quyền xem bằng chứng ghi mốc của bản ghi này."; phản hồi không có dữ liệu thì nêu rõ máy chủ chưa trả bằng chứng. Hộp thoại chỉ đọc, không có thao tác sửa hay xoá.

**A-11 — Tích hợp hệ thống (`/admin/tich-hop`)**
Mục đích: trạng thái 8 đầu nối với độ trễ, thời điểm đồng bộ cuối và số lỗi chờ; hàng đợi lỗi đồng bộ theo mã lỗi với hành động xử lý tương ứng; khối hai đầu nối còn thiếu kèm rủi ro; lịch đồng bộ; nhật ký gọi API; chạy đồng bộ thủ công.
API, khớp một đối một với `../specs/openapi.yaml` (đường dẫn gốc `/api/v1`):

```http
GET    /api/v1/admin/integrations
GET    /api/v1/admin/integrations/{code}
PATCH  /api/v1/admin/integrations/{code}
GET    /api/v1/admin/sync-jobs
POST   /api/v1/admin/sync-jobs
GET    /api/v1/admin/sync-errors
GET    /api/v1/admin/sync-errors/{id}
POST   /api/v1/admin/sync-errors/{id}/resolve
GET    /api/v1/admin/integrations/api-calls
GET    /api/v1/admin/integrations/api-calls/{id}
POST   /api/v1/admin/integrations/api-calls/export
POST   /api/v1/admin/integrations/{code}/verbose-logging
DELETE /api/v1/admin/integrations/{code}/verbose-logging
```

Nhật ký gọi kết nối là `/admin/integrations/api-calls`; màn hình này chỉ hiển thị khối tóm lược, còn bảng đầy đủ kèm bộ lọc theo đầu nối, mã kết quả và khoảng thời gian ở màn hình riêng `A-14`. Lịch đồng bộ sửa bằng `PATCH /api/v1/admin/integrations/{code}`, không có endpoint `/schedule` riêng. Bật ghi tạm nội dung thông điệp tối đa 60 phút, cần người phê duyệt khác người thực hiện, và tự tắt khi hết hạn.
Trạng thái rỗng: hàng đợi lỗi trống thì nêu rõ.
Trạng thái lỗi: đầu nối chưa kết nối phải hiển thị trạng thái "chưa kết nối" và dấu gạch ở độ trễ, không hiển thị số 0 ms. Mã lỗi `e_mismatch_owner`, `e_area_diff`, `e_addr_unresolved`, `e_treasury_ref` mỗi mã có hành động xử lý riêng, không dùng một nút chung. Hệ thống không tự ghi đè dữ liệu gốc khi xử lý hàng đợi (`BR-018`).

**A-12 — Cài đặt hệ thống (`/admin/cai-dat`)**
Mục đích: sáu nhóm — quy tắc nghiệp vụ và thời hạn từng bước, danh mục hành chính theo phiên bản, bảng giá đất và hệ số K, biểu mẫu và văn bản, thông báo gửi công dân, và **lớp sổ cái**. Kèm khối quy tắc tự động bật tắt được, và lịch sử thay đổi cấu hình.
API, khớp một đối một với `../specs/openapi.yaml` (đường dẫn gốc `/api/v1`):

```http
GET   /api/v1/admin/settings
GET   /api/v1/admin/settings/{key}
PUT   /api/v1/admin/settings/{key}
GET   /api/v1/admin/settings/history
GET   /api/v1/admin/admin-units
GET   /api/v1/admin/admin-units/versions
GET   /api/v1/admin/admin-units/mappings
POST  /api/v1/admin/admin-units/mappings
PATCH /api/v1/admin/admin-units/mappings/{id}
POST  /api/v1/admin/admin-units/mappings/import
GET   /api/v1/admin/land-prices/periods
POST  /api/v1/admin/land-prices/periods
GET   /api/v1/admin/k-coefficients
PUT   /api/v1/admin/k-coefficients/{id}
GET   /api/v1/admin/templates
GET   /api/v1/admin/templates/{code}
POST  /api/v1/admin/templates/{code}/drafts
PATCH /api/v1/admin/templates/{code}/drafts/{draft_id}
POST  /api/v1/admin/templates/{code}/drafts/{draft_id}/preview
POST  /api/v1/admin/templates/{code}/drafts/{draft_id}/publish
POST  /api/v1/admin/templates/{code}/versions/{version_no}/withdraw
GET   /api/v1/admin/transaction-type-compatibility
PUT   /api/v1/admin/transaction-type-compatibility/{type_a}/{type_b}
GET   /api/v1/admin/reject-reasons
PUT   /api/v1/admin/reject-reasons/{code}
GET   /api/v1/admin/document-types
GET   /api/v1/admin/ledger/status
```

Cấu hình không còn chia theo nhóm bằng đường dẫn: mọi khoá đọc và sửa qua `/admin/settings` và `/admin/settings/{key}`, nhóm phân biệt bằng `group_code`. Biểu mẫu **không sửa trực tiếp**: soạn bản nháp rồi phát hành bằng hai endpoint và hai mã quyền khác nhau, và người phát hành không được là người soạn bản nháp đó. Màn hình phải thể hiện đúng hai bước này, không được có một nút "lưu và phát hành". Toàn bộ nghiệp vụ biểu mẫu nằm ở màn hình riêng `A-15`, nghiệp vụ tin tức ở `A-21`, thời hạn lưu trữ ở `A-18`; nhóm Biểu mẫu và văn bản của màn hình này chỉ là lối vào ba màn đó.
**Nhóm "Lớp sổ cái" — cho chọn lớp primary, không cho tắt.** Mã quyền: **`config.automation`** để sửa (hai khoá cấu hình nằm trong `group_code = 'automation'`; không có mã quyền riêng cho lớp sổ cái, xem [phân quyền](06-phan-quyen.md) mục 2.5), `audit.read` để đọc. Nhóm đọc trạng thái ba lớp từ `GET /api/v1/admin/ledger/status` và ghi qua `PUT /api/v1/admin/settings/{key}` với hai khoá `ledger_primary_network` và `ledger_secondary_network`.

| Thành phần trên nhóm | Hành vi |
|---|---|
| Bảng ba lớp, chỉ đọc | Cùng nội dung với khối trạng thái sổ cái ở `A-10`, gồm cả cột cơ chế đồng thuận: **lớp Besu hiển thị `IBFT 2.0` kèm số validator là 4**; hai lớp còn lại hiển thị dấu gạch |
| Ô chọn lớp primary | Một nhóm nút chọn **đúng ba lựa chọn**, không nhiều hơn và không ít hơn: chuỗi băm nội bộ, mạng Besu riêng, NDAChain. Lựa chọn nào không đủ điều kiện cutover thì **vẫn hiển thị đầy đủ nội dung và lý do không chọn được**, chỉ khoá nút — cùng nguyên tắc với `UI-21` |
| **Không có công tắc tắt ghi mốc** | Nhóm này **không có** công tắc bật tắt việc ghi mốc và không có mục nào nhãn là "bật/tắt sổ cái". Ghi mốc thao tác duyệt, từ chối và sửa dữ liệu pháp lý là hành vi cố định của hệ thống, không phải khoá cấu hình, nên không có khoá nào để hiển thị hay để khoá lại. Đề xuất của tài liệu: nếu cần cho cán bộ biết, dùng một dòng chú thích chỉ đọc, không phải một công tắc đã bật. Khoá `anchor_immediate` hiển thị ba loại `case_approval`, `case_rejection`, `legal_data_change` ở dạng bắt buộc, không bỏ chọn được; chỉ thêm được loại khác |
| Nút đổi lớp | Mở hộp thoại `UI-11`: tóm tắt việc sắp làm, trường lý do bắt buộc (`change_note`), và nêu rõ ba điều kiện cutover cùng trạng thái từng điều kiện. Sau khi gửi, yêu cầu ở trạng thái **chờ lãnh đạo đơn vị phê duyệt** (`requires_leader_approval = true`); màn hình không được hiển thị như đã áp dụng |
| Lớp cũ sau cutover | Giao diện phải nói rõ lớp vừa thôi làm primary chuyển sang `anchor_role = 'archive'` — **giữ lịch sử và vẫn ghi**, không ngừng ghi. Không có lựa chọn nào ngừng ghi một lớp |
| Ô chọn lớp ghi kép | Khoá `ledger_secondary_network`, **bốn lựa chọn**: không ghi kép (`none`) và ba lớp. Không cho chọn lớp trùng với lớp primary |
| Lịch sử | Mỗi lần đổi hiện trong lịch sử thay đổi cấu hình kèm lớp cũ, lớp mới, người đề nghị, người phê duyệt và thời điểm hiệu lực |

Trạng thái rỗng: chưa có kỳ bảng giá kế tiếp thì nêu rõ và hiện nút nhập bảng giá kỳ mới. Nhóm Lớp sổ cái **không có trạng thái rỗng**: ba lớp luôn có mặt, và luôn có đúng một lớp là primary.
Trạng thái lỗi: quy tắc tự động "tự ghi mốc xử lý lên sổ cái" **không có công tắc tắt**; giao diện thể hiện là bắt buộc, không phải lựa chọn (`BR-024`). Quy tắc này không đổi theo lớp: đổi lớp primary được, tắt ghi mốc thì không, và không có công tắc tắt ghi mốc cho thao tác duyệt, từ chối hay sửa dữ liệu pháp lý trên cả ba lớp. Yêu cầu đổi lớp không đạt điều kiện cutover trả `LEDGER_CUTOVER_NOT_READY` (409): hiện rõ điều kiện nào chưa đạt — lớp đích chưa `healthy`, còn bản ghi chờ ghi mốc, hoặc lớp đích chưa kết nối — không hiện một thông điệp lỗi chung. Lưu cấu hình thất bại thì không áp dụng một phần; toàn bộ nhóm cấu hình phải lưu theo kiểu tất cả hoặc không. Mọi thay đổi ghi nhật ký kiểm toán kèm người thực hiện, giá trị cũ và giá trị mới (`BR-023`).

Hai khoá `ledger_primary_network` và `ledger_secondary_network` đã có trong bản nạp `system_setting` của `../db/transaction/migrations/V001__init.sql`, kèm ràng buộc miền giá trị ở cơ sở dữ liệu; nhóm cấu hình này không cần khoá mới nào.

**A-13 — Bản đồ chuyển đổi địa chỉ hành chính (`/admin/ban-do-dia-chi`)**
Mục đích: tra địa chỉ ghi trên Giấy chứng nhận cấp trước 01/7/2025 ra phường, xã hiện hành. Số liệu bản ghi địa chỉ cũ, số đã khớp tự động, số cần cán bộ xử lý, số ca một đơn vị cũ tách vào nhiều đơn vị hiện hành; bảng ánh xạ lọc theo ba địa bàn hợp nhất và theo trạng thái đối chiếu; khối xử lý một ca một–nhiều theo tờ bản đồ và số thửa; lịch sử phiên bản danh mục đơn vị hành chính.
API, khớp một đối một với `../specs/openapi.yaml` (đường dẫn gốc `/api/v1`):

```http
GET   /api/v1/admin/admin-units
GET   /api/v1/admin/admin-units/versions
GET   /api/v1/admin/admin-units/mappings
GET   /api/v1/admin/admin-units/mappings/{id}
PATCH /api/v1/admin/admin-units/mappings/{id}
POST  /api/v1/admin/admin-units/mappings
POST  /api/v1/admin/admin-units/mappings/import
GET   /api/v1/admin/admin-units/mappings/resolve
GET   /api/v1/admin/parcels/address-resolution
POST  /api/v1/admin/parcels/{id}/confirm-admin-unit
GET   /api/v1/admin/data-quality/summary
```

Danh mục đơn vị hành chính lưu theo phiên bản, không sửa bản ghi cũ: mỗi bản ghi có mốc hiệu lực từ và hiệu lực đến, đơn vị cũ giữ lại để tra cứu. Khi tra cứu, hệ thống đọc ánh xạ theo **ngày cấp Giấy chứng nhận**, không theo ngày tra cứu. Nhập một phiên bản ánh xạ mới theo lô là `POST /api/v1/admin/admin-units/mappings/import`, quyền `admin_unit_mapping.import`, chỉ `system_admin`.
Trạng thái rỗng: không còn ca một–nhiều nào chờ xử lý thì nêu rõ, vì đây là số liệu lãnh đạo theo dõi; không ẩn khối.
Trạng thái lỗi: ca một đơn vị cũ tách vào nhiều đơn vị hiện hành **không được gán tự động**; màn hình phải buộc cán bộ địa chính quyết định theo tờ bản đồ và số thửa. Phần bản ghi nằm trên vùng bị ranh giới mới cắt qua thì chuyển chi nhánh xác định từng thửa, hệ thống không đoán và không sửa bản ghi địa chính. Giấy chứng nhận đã cấp giữ nguyên văn địa chỉ gốc: màn hình chỉ gắn thêm ánh xạ, không được thể hiện như in lại địa chỉ mới. Mỗi thao tác gán và xác nhận ánh xạ ghi nhật ký kiểm toán kèm cán bộ thực hiện.

**A-14 — Nhật ký gọi kết nối (`/admin/nhat-ky-ket-noi`)**
Mục đích: lượt gọi giữa sàn và tám hệ thống bên ngoài. Số lượt gọi trong kỳ, tỷ lệ thành công, độ trễ ở mức phân vị 95, số lượt bị từ chối; bộ lọc theo đầu nối, theo mã kết quả, theo khoảng thời gian; bảng lượt gọi với thời điểm, đầu nối, thao tác, hồ sơ liên quan, mã kết quả, độ trễ, số lần thử lại; khối hai đầu nối chưa được cấp quyền truy cập; thống kê theo đầu nối; bật ghi tạm nội dung thông điệp.
API, khớp một đối một với `../specs/openapi.yaml` (đường dẫn gốc `/api/v1`):

```http
GET    /api/v1/admin/integrations
GET    /api/v1/admin/integrations/api-calls
GET    /api/v1/admin/integrations/api-calls/{id}
POST   /api/v1/admin/integrations/api-calls/export
POST   /api/v1/admin/integrations/{code}/verbose-logging
DELETE /api/v1/admin/integrations/{code}/verbose-logging
GET    /api/v1/admin/retention-policies
```

Nhật ký **không chứa dữ liệu cá nhân nguyên bản**: không số định danh, không họ tên, không số điện thoại, không nội dung giấy tờ; chỉ lưu mã tham chiếu (mã hồ sơ, mã thửa đất, mã lượt gọi, mã cán bộ). Thân bản gọi và thân bản trả không lưu; muốn xem nội dung phải mở đúng hồ sơ và lần mở đó cũng ghi nhật ký. Đây là bảng chỉ ghi thêm, không sửa và không xoá từng bản ghi. Bật ghi tạm nội dung thông điệp tối đa 60 phút, cần người phê duyệt khác người thực hiện, tự tắt khi hết hạn; thời hạn lưu của chính nhật ký này đọc từ `GET /api/v1/admin/retention-policies` và hiện chưa có (xem `A-18`).
Trạng thái rỗng: bộ lọc không ra lượt gọi nào thì nêu bộ lọc đang áp và nút xoá bộ lọc.
Trạng thái lỗi: đầu nối chưa được cấp quyền truy cập trả mã 403 thì vẫn ghi nhật ký và phải hiển thị đúng tỷ lệ thành công bằng 0 kèm dấu gạch ở độ trễ, không hiển thị số 0 ms và không ẩn đầu nối đó — nhật ký này là bằng chứng sàn đã cố tra cứu tự động trước khi chuyển sang nhập tay. Lượt gọi vượt hạn mức hoặc quá thời gian chờ thì hiển thị số lần đã thử lại; hết số lần thử lại thì bản ghi chuyển vào hàng đợi lỗi ở `A-11`, màn hình này không xử lý hàng đợi đó. Kết xuất nhật ký cần phê duyệt khi vượt 500 bản ghi (`BR-064`).

**A-15 — Biểu mẫu và mẫu thông báo (`/admin/bieu-mau`)**
Mục đích: hai nhóm mẫu — biểu mẫu hành chính và mẫu thông báo gửi công dân — lưu theo phiên bản. Bảng mẫu với mã mẫu, loại, phiên bản, ngày hiệu lực, người sửa cuối, trạng thái; khối xem trước một mẫu kèm danh sách biến thay thế; danh mục lý do từ chối chuẩn và căn cứ pháp lý đi kèm; lịch sử phiên bản của một mẫu.
API, khớp một đối một với `../specs/openapi.yaml` (đường dẫn gốc `/api/v1`):

```http
GET   /api/v1/admin/templates
GET   /api/v1/admin/templates/{code}
POST  /api/v1/admin/templates/{code}/drafts
PATCH /api/v1/admin/templates/{code}/drafts/{draft_id}
POST  /api/v1/admin/templates/{code}/drafts/{draft_id}/preview
POST  /api/v1/admin/templates/{code}/drafts/{draft_id}/publish
POST  /api/v1/admin/templates/{code}/versions/{version_no}/withdraw
GET   /api/v1/admin/document-templates
POST  /api/v1/admin/document-templates
GET   /api/v1/admin/document-templates/{code}
POST  /api/v1/admin/document-templates/{code}/drafts
PATCH /api/v1/admin/document-templates/{code}/drafts/{draft_id}
POST  /api/v1/admin/document-templates/{code}/drafts/{draft_id}/preview
POST  /api/v1/admin/document-templates/{code}/drafts/{draft_id}/publish
POST  /api/v1/admin/document-templates/{code}/versions/{version_no}/withdraw
GET   /api/v1/admin/reject-reasons
PUT   /api/v1/admin/reject-reasons/{code}
GET   /api/v1/admin/settings
```

Hai nhóm mẫu gọi hai nhóm đường dẫn (task T4.C1, **đề xuất của tài liệu**, `CC-152` còn mở; [API](04-api.md) mục 3.19, `QT-TP9`): nhóm "Mẫu thông báo" dùng `/admin/templates/**` (`notification-service`), nhóm "Biểu mẫu hành chính" dùng `/admin/document-templates/**` (`document-service`). Bảng mẫu gộp hai danh sách và ghi cột loại; mã quyền, hai bước soạn và phát hành, và luật người phát hành khác người soạn giống nhau ở cả hai nhóm.

Mẫu **không sửa trực tiếp**: soạn bản nháp (`template.draft`, chỉ `system_admin`) rồi phát hành (`template.publish`, chỉ `unit_leader`), và người phát hành không được là người soạn bản nháp đó (`AC-006`, `AC-008`). Màn hình không được có một nút gộp hai bước. Mỗi văn bản đã gửi lưu mã mẫu, số phiên bản đã dùng và toàn văn sau khi điền biến, nên khi công dân khiếu nại thì cán bộ mở đúng bản đã gửi, không phải bản mẫu hiện tại. Mẫu từ chối hồ sơ và mẫu trả lại hồ sơ là hai mẫu tách riêng, đúng theo phân biệt `rejected` và `returned`. Cán bộ chọn lý do từ chối từ danh mục chuẩn, không nhập tự do, và căn cứ pháp lý tự điền theo lý do đã chọn (`BR-009`).
Trạng thái rỗng: nhóm mẫu được chọn chưa có mẫu nào thì nêu rõ; không hiển thị bảng trống.
Trạng thái lỗi: không có danh mục biểu mẫu hành chính bắt buộc của Sở nên cột số hiệu văn bản ban hành phải để trống kèm nhãn chờ Sở cung cấp, và màn hình phải nói rõ mã mẫu đang hiển thị là mã nội bộ của sàn, không phải số hiệu biểu mẫu — xem `[CẦN CHỐT]` ở [kế hoạch](11-ke-hoach.md). Phát hành thất bại thì bản nháp giữ nguyên, không mất nội dung. Hai mẫu tham khảo không bắt buộc phải được gắn nhãn rõ, vì sàn không phải một bên trong hợp đồng và không ban hành mẫu hợp đồng.

**A-16 — Phiên và thiết bị của cán bộ (`/admin/phien-dang-nhap`)**
Mục đích: số liệu phiên đang hoạt động, số cán bộ đang đăng nhập, số lần đăng nhập thất bại trong kỳ, số tài khoản đang bị khoá; danh sách cảnh báo đăng nhập cần xử lý; bảng phiên đang hoạt động với cán bộ, đơn vị, địa chỉ IP kèm nhãn trong hay ngoài dải cho phép, thiết bị, thời điểm đăng nhập và hoạt động cuối, nút buộc đăng xuất; dải IP được phép; chính sách phiên; khối rủi ro còn lại của phương án đăng nhập cán bộ qua Keycloak (D-08). Phiên ở đây là `officer_session` của sàn, khoá theo `sid` của Keycloak; buộc đăng xuất thu hồi ở cả sàn và Keycloak.
API, khớp một đối một với `../specs/openapi.yaml` (đường dẫn gốc `/api/v1`):

```http
GET  /api/v1/admin/me
GET  /api/v1/admin/me/sessions
POST /api/v1/admin/me/sessions/{sid}/revoke
GET  /api/v1/admin/users/{id}/sessions
POST /api/v1/admin/users/{id}/sessions/{sid}/revoke
POST /api/v1/admin/users/{id}/sessions/revoke-all
POST /api/v1/admin/users/{id}/unlock
GET  /api/v1/admin/audit-logs
GET  /api/v1/admin/audit-logs/security-alerts
GET  /api/v1/admin/settings
PUT  /api/v1/admin/settings/{key}
```

Xem phiên của **chính mình** và xem phiên của **tài khoản khác** là hai mã quyền khác nhau và không suy ra lẫn nhau (`PM-2`): phần của chính mình dùng `/admin/me/sessions`, phần của người khác dùng `/admin/users/{id}/sessions`. Chính sách phiên (thời hạn phiên, tự đăng xuất khi không hoạt động, số phiên đồng thời, ngưỡng khoá tài khoản, thời gian khoá) và dải IP cho phép là các khoá cấu hình nhóm bảo mật, đọc và sửa qua `/admin/settings`. Cổng công dân không áp giới hạn dải IP và không có đăng nhập mật khẩu. Bảng phiên đang hoạt động của **toàn bộ** tài khoản cán bộ và lệnh buộc đăng xuất toàn hệ thống chưa có endpoint, xem `[CẦN CHỐT]` ở cuối mục 3.
Trạng thái rỗng: không có cảnh báo đăng nhập nào thì nêu rõ, không ẩn khối, vì việc không có cảnh báo là thông tin có giá trị.
Trạng thái lỗi: một tài khoản đăng nhập từ hai dải mạng khác nhau thì hệ thống **không tự đóng phiên**, phải để quản trị quyết định và hiển thị rõ cả hai phiên. Phiên cấp cho địa chỉ ngoài dải cho phép phải hiển thị nhãn ngoài dải kèm phiếu đề nghị mở tạm và thời hạn của phiếu; phiếu hết hiệu lực mà phiên còn sống là một phát hiện phải xử lý. Tài khoản bị khoá tự động thì nút mở khoá phải buộc xác minh với cán bộ trước. Lệnh buộc đăng xuất toàn hệ thống phải có lý do và ghi nhật ký kèm người thực hiện. Màn hình phải nêu thẳng hai rủi ro còn lại của D-08 ([việc cần chốt](12-viec-can-chot.md) mục `P5-21`): Keycloak là điểm phụ thuộc chung, Keycloak ngừng thì không cán bộ nào đăng nhập mới được; và việc thu hồi quyền phụ thuộc quy trình hành chính chứ không tự động theo nhân sự. Số lần đăng nhập thất bại và tài khoản bị khoá lấy từ sự kiện của Keycloak.

**A-17 — Yêu cầu của chủ thể dữ liệu (`/admin/yeu-cau-du-lieu`)**
Mục đích: bốn loại yêu cầu theo Nghị định 13/2023/NĐ-CP — xem dữ liệu, kết xuất bản sao, rút lại đồng ý, yêu cầu xoá. Số liệu từng loại kèm số quá hạn; danh sách yêu cầu với mã yêu cầu, công dân, loại, ngày nhận, hạn trả lời, trạng thái, cán bộ xử lý; khối xác định phạm vi xoá tách rõ phần xoá được và phần không xoá được kèm căn cứ từng nhóm; khối thời hạn trả lời.
API, khớp một đối một với `../specs/openapi.yaml` (đường dẫn gốc `/api/v1`):

```http
GET  /api/v1/admin/privacy-requests
GET  /api/v1/admin/privacy-requests/{id}
POST /api/v1/admin/privacy-requests/{id}/assign
POST /api/v1/admin/privacy-requests/{id}/respond
POST /api/v1/admin/privacy-requests/{id}/refuse
GET  /api/v1/admin/retention-policies
GET  /api/v1/admin/templates
POST /api/v1/admin/exports
```

Hạn trả lời là **72 giờ liên tục** kể từ khi nhận yêu cầu, là thời hạn luật định, không phải tham số do Sở đặt; cấu hình chỉ đặt được mốc nhắc trước hạn. Quyết định từ chối một yêu cầu xoá vì thuộc diện lưu trữ nhà nước là `POST /api/v1/admin/privacy-requests/{id}/refuse` với mã quyền riêng `privacy.request.refuse`, chỉ `unit_leader`. Phần nào xoá được phụ thuộc thời hạn lưu của từng nhóm dữ liệu ở `A-18`; văn bản trả lời dùng mẫu ở `A-15`. Quản trị hệ thống **không** xem được danh sách hay chi tiết yêu cầu (`AC-008a`, ràng buộc 9; sửa ở task T4.C0 theo phân quyền và dữ liệu nạp, bản trước ghi `system_admin` xem danh sách). Cán bộ xác thực chỉ thấy yêu cầu giao cho mình ([API](04-api.md) `QT-PR11`).
Trạng thái rỗng: không có yêu cầu nào quá hạn thì nêu rõ con số 0 kèm nhãn kỳ, vì ở đây số 0 là thông tin có nghĩa.
Trạng thái lỗi: với yêu cầu xoá, màn hình **không được cho trả lời chung chung** là đã xoá hoặc không xoá được: phải tách từng nhóm dữ liệu kèm căn cứ trước khi gửi trả lời (`BR-028`). Dữ liệu thuộc hồ sơ địa chính do VNPT iLIS quản lý thì ghi rõ ngoài thẩm quyền của sàn kèm địa chỉ liên hệ chi nhánh, không hứa xoá. Rút lại đồng ý không làm mất hiệu lực việc xử lý đã thực hiện và không dừng được việc xử lý hồ sơ đã nộp, vì việc đó dựa trên thủ tục hành chính chứ không dựa trên sự đồng ý; giao diện phải nói rõ điều này trước khi công dân gửi. Mọi lần xem và kết xuất dữ liệu của công dân ghi nhật ký ở mức bản ghi (`AC-009`).

**A-18 — Thời hạn lưu trữ dữ liệu (`/admin/thoi-han-luu-tru`)**
Mục đích: danh mục nhóm dữ liệu sàn đang giữ, thời hạn lưu của từng nhóm, căn cứ, và hành động khi hết thời hạn (chuyển lưu trữ, huỷ có biên bản, ẩn danh, giữ nguyên); danh sách tài liệu đã đến hạn; bảng tác vụ định kỳ; danh sách hồ sơ bị khoá không được huỷ; nguyên tắc huỷ dữ liệu.
API, khớp một đối một với `../specs/openapi.yaml` (đường dẫn gốc `/api/v1`):

```http
GET  /api/v1/admin/retention-policies
GET  /api/v1/admin/retention-policies/{code}
PUT  /api/v1/admin/retention-policies/{code}
POST /api/v1/admin/retention-policies
GET  /api/v1/admin/retention-policies/{code}/history
GET  /api/v1/admin/retention-due-items
POST /api/v1/admin/retention-due-items/{id}/confirm-destruction
GET  /api/v1/admin/retention-legal-holds
POST /api/v1/admin/retention-legal-holds
POST /api/v1/admin/retention-legal-holds/{id}/release
GET  /api/v1/admin/templates
GET  /api/v1/admin/document-templates
```

Từ task T4.C1 (**đề xuất của tài liệu**, [API](04-api.md) `QT-RT5a`–`QT-RT12`): **đề nghị tiêu huỷ là việc của tác vụ nền, duyệt là việc của lãnh đạo đơn vị** (`QT-RT7`); màn hình không có nút cán bộ đề nghị tiêu huỷ một tài liệu chưa đến hạn. Khối "hồ sơ bị khoá không được huỷ" đọc `/admin/retention-legal-holds`; đặt và gỡ cờ là hai nút của `unit_leader`, đều buộc nhập lý do, không có nút gộp. Lịch sử sửa một dòng danh mục mở từ `/admin/retention-policies/{code}/history`. Danh mục thêm bằng `POST /admin/retention-policies` khi Sở cung cấp thời hạn (`QT-RT6a`). `system_admin` xem và sửa danh mục nhưng danh sách tài liệu đến hạn và danh sách cờ giữ lại của họ luôn rỗng (`QT-RT12`, ràng buộc 9; `CC-227`).

Xác nhận tiêu huỷ tài liệu đến hạn là `POST /api/v1/admin/retention-due-items/{id}/confirm-destruction`, mã quyền `retention.destroy.confirm`, bước phê duyệt của `unit_leader`; **không tác vụ nào được huỷ dữ liệu mà không có người duyệt**, tác vụ chỉ lập danh sách đề nghị. Cờ khoá huỷ (`legal_hold`) đặt ở mức hồ sơ và lan sang toàn bộ giấy tờ đính kèm, thông báo đã gửi và nhật ký của hồ sơ đó.
Trạng thái rỗng: chưa có nhóm nào đến hạn thì danh sách đề nghị huỷ để trống và nêu rõ, không hiển thị như lỗi.
Trạng thái lỗi: thời hạn lưu của các nhóm dữ liệu **chưa có**, nên mọi ô thời hạn để trống kèm nhãn chờ Sở Nông nghiệp và Môi trường xác định theo danh mục hồ sơ lưu trữ, và tác vụ chạy ở chế độ chỉ rà soát, không huỷ bản ghi nào. Hệ thống **không tự đặt con số thay Sở**, màn hình không được hiển thị một thời hạn mặc định. Hồ sơ đang có khiếu nại hoặc toà đã thụ lý thì không huỷ, kể cả khi đến hạn, và cờ khoá chỉ bỏ được bằng thao tác có ghi lý do. Nhật ký của chính việc huỷ không bị huỷ theo. Huỷ là huỷ không hồi phục, kể cả bản sao lưu, nên biên bản phải ghi rõ các bản sao lưu đang giữ. `[CẦN CHỐT]` ba câu hỏi gắn với màn hình này — thời hạn lưu của từng nhóm theo danh mục nào, hồ sơ hết thời hạn chuyển sang kho lưu trữ nào và theo định dạng gì, biên bản huỷ cần cấp nào duyệt — ai trả lời: Sở Nông nghiệp và Môi trường và bộ phận pháp chế của Sở.

**A-19 — Chất lượng dữ liệu địa chính (`/admin/chat-luong-du-lieu`)**
Mục đích: tỷ lệ thửa đất đủ thông tin bắt buộc và tỷ lệ từng mục thông tin; bảng loại lỗi dữ liệu với số bản ghi, mức ảnh hưởng (chặn giao dịch, cảnh báo, chỉ ghi nhận) và cách xử lý; danh sách bản ghi lệch theo từng loại lỗi; bảng tác vụ kiểm tra định kỳ; địa bàn cần ưu tiên; ngưỡng gắn cờ lệch dữ liệu.
API, khớp một đối một với `../specs/openapi.yaml` (đường dẫn gốc `/api/v1`):

```http
GET  /api/v1/admin/data-quality/summary
GET  /api/v1/admin/data-quality/issues
GET  /api/v1/admin/data-quality/issues/{id}
POST /api/v1/admin/data-quality/issues/{id}/resolve
GET  /api/v1/admin/data-quality/thresholds
PUT  /api/v1/admin/data-quality/thresholds/{code}
GET  /api/v1/admin/sync-errors
GET  /api/v1/admin/parcels
POST /api/v1/admin/exports
```

Phạm vi trách nhiệm phải thể hiện rõ: VNPT iLIS là nguồn dữ liệu gốc, sàn **chỉ báo lệch và lập phiếu đề nghị hiệu chỉnh** gửi chi nhánh phụ trách địa bàn, cán bộ sửa trên iLIS, sàn đọc lại ở đợt đồng bộ tiếp theo và tự đóng lỗi (`BR-017`, `BR-018`). Bốn mã lỗi đồng bộ (`e_mismatch_owner`, `e_area_diff`, `e_addr_unresolved`, `e_treasury_ref`) nằm ở hàng đợi của `A-11`; màn hình này không lặp lại việc xử lý đó, chỉ hiển thị số lượng và dẫn sang. Nhóm địa chỉ cũ chưa ánh xạ được xử lý ở `A-13`. Ngưỡng gắn cờ lệch sửa bằng `PUT /api/v1/admin/data-quality/thresholds/{code}`, mã quyền `data_quality.threshold.update`, chỉ `system_admin`.
Trạng thái rỗng: một loại lỗi không còn bản ghi nào thì nêu rõ, không ẩn dòng, vì xu hướng giảm về 0 là thông tin lãnh đạo theo dõi.
Trạng thái lỗi: lỗi mức chặn giao dịch thì thửa đất bị tạm khoá, không nộp được hồ sơ mới trên thửa đó cho tới khi cán bộ xác minh; màn hình phải nói rõ hệ quả này, vì nó chặn quyền của công dân. Trường hợp trùng số thửa trong cùng tờ bản đồ thì khoá cả hai bản ghi cho tới khi chi nhánh kết luận, không tự chọn bản ghi nào đúng. Lỗi mức chỉ ghi nhận không hiển thị cho công dân. Đầu nối iLIS lỗi thì vô hiệu hoá nút chạy kiểm tra và nêu thời điểm đồng bộ thành công cuối.

**A-20 — Báo cáo định kỳ theo biểu mẫu (`/admin/bao-cao-dinh-ky`)**
Mục đích: báo cáo phải nộp theo biểu mẫu của cơ quan cấp trên, khác báo cáo quản trị ở `A-09`. Số kỳ đang theo dõi, số đã nộp, số chưa lập, số quá hạn; bảng kỳ báo cáo với biểu mẫu, kỳ, hạn nộp, trạng thái, người lập; khối xem trước một báo cáo đã lập; quy tắc chốt số liệu; cấu hình kỳ và thời hạn nộp.
API, khớp một đối một với `../specs/openapi.yaml` (đường dẫn gốc `/api/v1`):

```http
GET  /api/v1/admin/periodic-reports
GET  /api/v1/admin/periodic-reports/{id}
POST /api/v1/admin/periodic-reports/{id}/prepare
POST /api/v1/admin/periodic-reports/{id}/finalize
GET  /api/v1/admin/periodic-report-schedules
PUT  /api/v1/admin/periodic-report-schedules/{code}
GET  /api/v1/admin/sync-errors
POST /api/v1/admin/exports
```

Lập và chỉnh số liệu một kỳ (`periodic_report.prepare`) tách khỏi chốt kỳ và ký phát hành (`periodic_report.finalize`), theo `PM-3`; cấu hình kỳ và thời hạn nộp là `periodic_report.schedule.update`, chỉ `system_admin`. Hai màn hình `A-09` và `A-20` dùng **cùng một nguồn số liệu**; khác biệt là báo cáo định kỳ chốt số theo mốc kỳ và không đổi sau khi lập.
Trạng thái rỗng: kỳ chưa lập thì để trống cột người lập và hiển thị nút lập báo cáo, không hiển thị số liệu của kỳ trước.
Trạng thái lỗi: danh mục biểu mẫu báo cáo và số hiệu từng biểu mẫu **chưa được cung cấp**, nên cột biểu mẫu để trống kèm nhãn chờ Sở cung cấp, và màn hình phải nói rõ bố cục đang theo cấu trúc nội bộ, sẽ ánh xạ lại từng chỉ tiêu khi có biểu mẫu chính thức. Hạn nộp đang hiển thị theo mốc Sở tạm đặt trong hệ thống, không phải hạn đã được xác nhận: phải gắn nhãn đúng như vậy. Kỳ chưa biết hạn nộp thì để dấu gạch, không tự đặt hạn. Báo cáo đã nộp thì khoá chỉ đọc; cần sửa thì lập bản đính chính, không sửa bản cũ. Kỳ quá hạn phải nêu nguyên nhân cụ thể và dẫn sang nơi xử lý, ví dụ giao dịch chưa đối soát được với Kho bạc đang nằm ở hàng đợi lỗi đồng bộ ở `A-11`. `[CẦN CHỐT]` cách nộp báo cáo — xuất tệp rồi nộp, nhập tay vào hệ thống của cơ quan cấp trên, hay kết nối trực tiếp — quyết định phần kết xuất và chữ ký số của màn hình này. Ai trả lời: Sở Nông nghiệp và Môi trường.

**A-21 — Quản lý tin tức và thông báo (`/admin/tin-tuc`)**
Mục đích: soạn, duyệt, phát hành và thu hồi tin của cơ quan theo bốn loại (thông báo của cơ quan, văn bản mới, hướng dẫn, thông tin đấu giá). Số tin đã phát hành, số bản nháp, số chờ duyệt, số lượt xem trong kỳ; bộ lọc theo loại tin, trạng thái, người viết; bảng tin với người viết, người duyệt, ngày phát hành, lượt xem; vòng bốn trạng thái nháp, chờ duyệt, đã phát hành, đã thu hồi; danh mục lý do thu hồi.
API, khớp một đối một với `../specs/openapi.yaml` (đường dẫn gốc `/api/v1`):

```http
GET   /api/v1/admin/news
POST  /api/v1/admin/news/drafts
PATCH /api/v1/admin/news/drafts/{id}
POST  /api/v1/admin/news/drafts/{id}/publish
POST  /api/v1/admin/news/{id}/withdraw
```

`GET /api/v1/admin/news` trả cả bản nháp và tin đã thu hồi, nên không cần endpoint riêng cho từng trạng thái. Người soạn **không tự phát hành được** tin của chính mình, kể cả khi tài khoản đó có cả hai quyền; hệ thống chặn ở tầng quyền, không chỉ ẩn nút (`AC-006`). `system_admin` soạn được bản nháp nhưng không phát hành; phát hành là quyền của `unit_leader` (`AC-008`). Mỗi lần phát hành hoặc thu hồi ghi nhật ký kiểm toán với cả hai người, người soạn và người phát hành (`AC-007`). Bốn thao tác còn thiếu endpoint — gửi duyệt một bản nháp, từ chối và rút về nháp, xoá bản nháp, danh mục loại tin — xem `[CẦN CHỐT]` ở cuối mục 3.
Trạng thái rỗng: không có tin nào chờ duyệt thì nêu rõ, không ẩn khối, vì tin chờ duyệt quá 3 ngày làm việc phải nhắc người duyệt và báo lãnh đạo đơn vị.
Trạng thái lỗi: **không có chức năng xoá tin đã phát hành**. Tin đã phát hành là thông báo chính thức, công dân có thể đã đọc, đã lưu hoặc đã dẫn lại trong hồ sơ hoặc văn bản khiếu nại; chỉ có thu hồi, và thu hồi bắt buộc chọn lý do từ danh mục. Khi thu hồi, đường dẫn cũ vẫn mở được và hiện rõ dải thông báo đã thu hồi kèm ngày, lý do và người quyết định; người đã đăng ký nhận thông báo được gửi tin thu hồi. Bản nháp và tin chờ duyệt thì xoá được, vì chưa ra khỏi cơ quan. Tin đã phát hành không sửa trực tiếp: sửa nghĩa là tạo bản nháp phiên bản mới rồi phát hành lại, bản cũ giữ trong lịch sử (`AC-007`).

**A-22 — Xử lý phản ánh, kiến nghị, khiếu nại, tố cáo (`/admin/phan-anh`)**
Đề xuất của tài liệu (task T4.C3, từ báo cáo T4.7), **không có artboard**: mã màn, route và vị trí điều hướng dưới đây là đề xuất, bố cục do web tự dựng theo design system ([design system](08-design-system.md)), chờ người chịu trách nhiệm thiết kế xác nhận (`[CẦN CHỐT]` `CC-236`). Route dùng cùng đoạn `phan-anh` với màn công dân `C-14` để dễ đối chiếu. Màn không thêm mục vào thanh điều hướng 11 mục (giữ như `A-13`–`A-21`): vào từ `A-01` (khối việc cần làm, số văn bản sắp đến hạn trả lời) và từ `A-03` khi hồ sơ có văn bản phản ánh, khiếu nại gắn với hồ sơ.
Mục đích: danh sách văn bản trong phạm vi đơn vị, lọc theo loại, trạng thái và quá hạn; phân công đơn vị giải trình (lãnh đạo đơn vị); trả lời bằng văn bản có căn cứ pháp lý. Người giải quyết khiếu nại không được là người đã ra quyết định bị khiếu nại (`BR-071`), máy chủ kiểm khi phân công. Danh tính người tố cáo ẩn theo `QT-K3`, `QT-K7`.
API, khớp một đối một với `../specs/openapi.yaml` (đường dẫn gốc `/api/v1`):

```http
GET  /api/v1/admin/complaints
POST /api/v1/admin/complaints/{id}/assign
POST /api/v1/admin/complaints/{id}/responses
```

Trạng thái rỗng: không có văn bản nào trong phạm vi thì nêu rõ, không ẩn khối.
Trạng thái lỗi: sàn không phán quyết tranh chấp (ràng buộc 5); màn này chỉ ghi nhận, phân công và trả lời theo thẩm quyền hành chính của cơ quan, không có nút nào hàm ý sàn xử tranh chấp dân sự.

### Endpoint màn hình cổng quản trị cần nhưng đặc tả chưa có

Bảy chỗ dưới đây là màn hình đã chốt thiết kế nhưng `../specs/openapi.yaml` chưa định nghĩa endpoint. Đã rà lại toàn bộ đường dẫn của đặc tả trong đợt đó (218 đường dẫn lúc rà; nay 212 sau D-08, nguồn chuẩn `../contracts/openapi/`); không mục nào trong bảng được bổ sung, nên không mục nào bị xoá khỏi bảng. Ba mục mới (5, 6, 7) phát sinh từ chín màn hình bổ sung.

| # | Màn hình | Thiếu gì | Ảnh hưởng nếu không chốt |
|---|---|---|---|
| 1 | A-03 | Kết xuất bản in của một hồ sơ (`case.print`). Mẫu bản in chưa có: `[CẦN CHỐT]` `CC-170` (task T2.C3) | Mã quyền `case.print` đã chốt nhưng không có endpoint nào thực thi |
| 2 | A-06 | Nhập thửa đất theo lô từ tệp. Định dạng tệp, nguồn và việc có cho nhập ngoài iLIS hay không: `[CẦN CHỐT]` `CC-173` (task T2.C3) | Không có đường nạp dữ liệu ban đầu ngoài đồng bộ iLIS |
| 3 | A-08 | **Đã đóng ở task T2.C3** (đề xuất của tài liệu): `GET /api/v1/admin/access-reviews`, bảng `access_review` | — |
| 4 | A-10, A-16 | **Đã đóng ở task T2.C3** (đề xuất của tài liệu): `POST /api/v1/admin/audit-logs/security-alerts/{id}/acknowledge`, bảng `security_alert_review` | — |
| 5 | A-16 | Danh sách phiên đang hoạt động của **toàn bộ** tài khoản cán bộ, và lệnh buộc đăng xuất toàn hệ thống. Hiện chỉ có phiên của chính mình (`GET /api/v1/admin/me/sessions`) và phiên của một tài khoản (`GET /api/v1/admin/users/{id}/sessions`) | Bảng phiên toàn hệ thống không dựng được; không có đường thực hiện lệnh đóng toàn bộ phiên khi nghi có sự cố an toàn thông tin |
| 6 | A-18, A-19 | Lịch sử các lần chạy tác vụ định kỳ và lệnh chạy ngay một tác vụ (rà soát thời hạn lưu, kiểm chất lượng dữ liệu), cùng xu hướng theo tháng của kết quả | Hai màn hình hiển thị bảng tác vụ với lần chạy gần nhất, kết quả và nút chạy ngay mà không có nguồn dữ liệu |
| 7 | A-21 | Gửi duyệt một bản nháp tin, từ chối và rút về nháp, xoá bản nháp, danh mục loại tin. Hiện chỉ có soạn nháp, sửa nháp, phát hành và thu hồi. Đề xuất của tài liệu đang áp (task T4.C0, [API](04-api.md) `QT-NW10`): phát hành bởi người khác người soạn và người sửa là bước duyệt, chưa có trạng thái chờ duyệt; có cần trạng thái riêng hay không: `CC-225`. Danh mục lý do thu hồi: `CC-224` | Trạng thái chờ duyệt trong vòng bốn trạng thái của tin không có endpoint nào tạo ra, nên vòng duyệt phải làm ngoài hệ thống |

`[CẦN CHỐT]` Bảy endpoint trên thuộc giai đoạn 1 hay giai đoạn sau. Ai trả lời: người viết đặc tả API cùng Văn phòng Đăng ký đất đai thành phố.

---

## 4. Bản điện thoại (15 màn hình)

Năm thẻ ở thanh dưới: Trang chủ, Tra cứu, Thửa đất, Hồ sơ, Tài khoản. Bản điện thoại dùng **cùng route** với màn hình máy tính tương ứng; không có route riêng cho điện thoại.

| # | Tệp thiết kế | Màn hình máy tính tương ứng | Route | Tệp thiết kế đã có |
|---|---|---|---|---|
| M-01 | `M-Main.dc.html` | C-01 Trang chủ | `/` | Có |
| M-02 | `M-Login.dc.html` | C-05 Đăng nhập | `/dang-nhap` | Có |
| M-03 | `M-Search.dc.html` | C-02 Tra cứu tin rao bán | `/tra-cuu` | Có |
| M-04 | `M-MapSearch.dc.html` | C-03 Bản đồ đất đai | `/ban-do` | Có |
| M-05 | `M-PropertyDetail.dc.html` | C-04 Chi tiết thửa đất và tin rao bán | `/tin/:id` | Có |
| M-06 | `M-CitizenDashboard.dc.html` | C-07 Bảng điều khiển công dân | `/tong-quan` | Có |
| M-07 | `M-MyParcels.dc.html` | C-08 Thửa đất của tôi | `/thua-dat-cua-toi` | Có |
| M-08 | `M-SubmitTransaction.dc.html` | C-09 Nộp hồ sơ chuyển nhượng và tặng cho | `/ho-so/tao` | Có |
| M-09 | `M-CitizenCaseDetail.dc.html` | C-10 Chi tiết hồ sơ của tôi | `/ho-so/:case_code` | Có |
| M-10 | `M-Payment.dc.html` | C-11 Nộp nghĩa vụ tài chính | `/ho-so/:case_code/thanh-toan` | Có |
| M-11 | `M-LandPriceLookup.dc.html` | C-12 Tra giá đất | `/gia-dat` | Có |
| M-12 | `M-Guide.dc.html` | C-13 Hướng dẫn và thủ tục | `/huong-dan` | Có |
| M-13 | `M-Complaints.dc.html` | C-14 Phản ánh, kiến nghị, khiếu nại | `/phan-anh` | Có |
| M-14 | `M-Account.dc.html` | C-15 Tài khoản | `/tai-khoan` | Có |
| M-15 | `M-Legal.dc.html` | C-16 Điều khoản và chính sách | `/dieu-khoan` | Có |

Mười lăm bản điện thoại trên phủ 15 trong 23 màn hình cổng công dân. Tám màn hình còn lại — `C-06`, sáu màn hình mới `C-17` đến `C-22` và `C-23` — **chưa có bản thiết kế điện thoại riêng**. Chúng dùng cùng route và phải tự thích ứng theo ràng buộc ở mục 6.2; đây không phải màn hình thiếu tệp thiết kế mà là màn hình chưa có bản thu gọn riêng. Hai màn hình nộp theo hình thức có bảng nhiều dòng (`C-19` danh sách người nhận thừa kế, `C-20` phần đất cho thuê) là hai chỗ cần kiểm kỹ nhất trên khung 390px.

Bản điện thoại gọi cùng tập API với màn hình máy tính tương ứng. Khác biệt duy nhất được phép là số bản ghi mỗi trang và mức độ chi tiết của bảng; không có endpoint riêng cho điện thoại.

Cổng quản trị không có bản điện thoại. Cán bộ dùng máy tính; bảng nhiều cột và thao tác ký số không phù hợp với khung 390px.

---

## 5. Sơ đồ điều hướng

### 5.1 Cổng công dân

```mermaid
flowchart TD
    HOME["/ Trang chủ"]
    SEARCH["/tra-cuu Tra cứu tin rao bán"]
    MAP["/ban-do Bản đồ đất đai"]
    DETAIL["/tin/:id Chi tiết thửa đất"]
    PRICE["/gia-dat Tra giá đất"]
    GUIDE["/huong-dan Hướng dẫn và thủ tục"]
    NEWS["/tin-tuc Tin tức và thông báo"]
    VERIFY["/tra-cuu-ma-xac-minh Tra cứu mã xác minh"]
    SOCAI["/so-cai Sổ cái minh bạch"]
    LEGAL["/dieu-khoan Điều khoản và chính sách"]
    LOGIN["/dang-nhap Đăng nhập VNeID"]
    ONBOARD["/hoan-thien-ho-so Hoàn thiện hồ sơ"]
    DASH["/tong-quan Bảng điều khiển"]
    CASES["/ho-so Hồ sơ của tôi"]
    PARCELS["/thua-dat-cua-toi Thửa đất của tôi"]
    TYPESEL["/ho-so/chon-hinh-thuc Chọn hình thức giao dịch"]
    SUBMIT["/ho-so/tao Nộp chuyển nhượng, tặng cho"]
    SUBMORT["/ho-so/tao/the-chap Nộp thế chấp"]
    SUBINHERIT["/ho-so/tao/thua-ke Nộp thừa kế"]
    SUBLEASE["/ho-so/tao/cho-thue Nộp cho thuê"]
    CASE["/ho-so/:case_code Chi tiết hồ sơ"]
    PAY["/ho-so/:case_code/thanh-toan Nộp tiền"]
    FEEDBACK["/phan-anh Phản ánh và khiếu nại"]
    ACCOUNT["/tai-khoan Tài khoản"]

    HOME --> SEARCH
    HOME --> MAP
    HOME --> PRICE
    HOME --> GUIDE
    HOME --> NEWS
    HOME --> VERIFY
    HOME --> SOCAI
    HOME --> LOGIN
    HOME --> LEGAL
    SEARCH --> DETAIL
    MAP --> DETAIL
    PRICE --> MAP
    DETAIL --> LOGIN
    DETAIL --> VERIFY
    NEWS --> GUIDE
    GUIDE --> TYPESEL
    VERIFY --> SOCAI
    LOGIN --> ONBOARD
    ONBOARD --> DASH
    LOGIN --> DASH
    DASH --> PARCELS
    DASH --> CASES
    CASES --> CASE
    DASH --> CASE
    DASH --> ACCOUNT
    DASH --> TYPESEL
    PARCELS --> TYPESEL
    TYPESEL -->|chuyển nhượng| SUBMIT
    TYPESEL -->|tặng cho| SUBMIT
    TYPESEL -->|thế chấp| SUBMORT
    TYPESEL -->|thừa kế| SUBINHERIT
    TYPESEL -->|cho thuê| SUBLEASE
    SUBMIT --> CASE
    SUBMORT --> CASE
    SUBINHERIT --> CASE
    SUBLEASE --> CASE
    CASE --> PAY
    CASE --> FEEDBACK
    CASE --> VERIFY
    ACCOUNT --> FEEDBACK
    ACCOUNT --> LEGAL
```

Luồng nộp hồ sơ: không vào trực tiếp màn hình khai hồ sơ. Công dân luôn qua `/ho-so/chon-hinh-thuc` trước, rồi rẽ sang một trong năm hình thức giao dịch trên bốn màn hình nộp — chuyển nhượng và tặng cho dùng chung `/ho-so/tao`, ba hình thức còn lại có màn hình riêng. Lý do đặt bước 0: năm hình thức khác nhau về số bước, danh mục giấy tờ và cơ quan giải quyết, nên chọn sai hình thức là khai lại từ đầu.

Quy tắc chặn: các route `/tong-quan`, `/thua-dat-cua-toi`, `/ho-so` và `/ho-so/*` (kể cả `/ho-so/chon-hinh-thuc` và ba route nộp theo hình thức), `/phan-anh`, `/tai-khoan` yêu cầu phiên đăng nhập. Chưa đăng nhập thì chuyển sang `/dang-nhap` kèm tham số quay lại. Đã đăng nhập nhưng chưa hoàn thiện hồ sơ thì chuyển sang `/hoan-thien-ho-so`, trừ route `/tai-khoan` và `/dieu-khoan`. Ba route `/tin-tuc`, `/tra-cuu-ma-xac-minh` và `/so-cai` là route công khai, không bao giờ chuyển sang `/dang-nhap`.

### 5.2 Cổng quản trị

```mermaid
flowchart TD
    ADASH["/admin Tổng quan hệ thống"]
    ACASES["/admin/ho-so Danh sách hồ sơ"]
    ACASE["/admin/ho-so/:case_code Chi tiết hồ sơ"]
    AVERIFY["/admin/xac-thuc Xác thực pháp lý"]
    ARESTR["/admin/ngan-chan Ngăn chặn và hạn chế"]
    APARCEL["/admin/thua-dat Thửa đất và GCN"]
    AESCROW["/admin/tai-chinh Tài chính và đặt cọc"]
    AUSER["/admin/nguoi-dung Người dùng và phân quyền"]
    AREPORT["/admin/bao-cao Báo cáo và thống kê"]
    AAUDIT["/admin/nhat-ky Nhật ký kiểm toán"]
    AINTEG["/admin/tich-hop Tích hợp hệ thống"]
    ASET["/admin/cai-dat Cài đặt hệ thống"]
    AADDR["/admin/ban-do-dia-chi Bản đồ chuyển đổi địa chỉ"]
    ADQ["/admin/chat-luong-du-lieu Chất lượng dữ liệu"]
    AAPILOG["/admin/nhat-ky-ket-noi Nhật ký gọi kết nối"]
    ATPL["/admin/bieu-mau Biểu mẫu và mẫu thông báo"]
    ASESS["/admin/phien-dang-nhap Phiên và thiết bị"]
    ADSR["/admin/yeu-cau-du-lieu Yêu cầu chủ thể dữ liệu"]
    ARET["/admin/thoi-han-luu-tru Thời hạn lưu trữ"]
    APER["/admin/bao-cao-dinh-ky Báo cáo định kỳ"]
    ANEWS["/admin/tin-tuc Quản lý tin tức"]
    ACOMPL["/admin/phan-anh Xử lý phản ánh, khiếu nại"]

    ADASH --> ACASES
    ADASH --> AVERIFY
    ADASH --> ARESTR
    ADASH --> AREPORT
    ACASES --> ACASE
    ACASES --> AVERIFY
    ACASE --> AVERIFY
    ACASE --> APARCEL
    ACASE --> AESCROW
    AVERIFY --> ACASE
    AVERIFY --> ARESTR
    ARESTR --> ACASE
    ARESTR --> APARCEL
    APARCEL --> AINTEG
    APARCEL --> AADDR
    APARCEL --> ADQ
    AADDR --> ADQ
    ADQ --> AINTEG
    AESCROW --> AINTEG
    AINTEG --> AAPILOG
    AAPILOG --> ARET
    AUSER --> AAUDIT
    AUSER --> ASESS
    ASESS --> AAUDIT
    AAUDIT --> ADSR
    ADSR --> ARET
    ADSR --> ATPL
    ARET --> ATPL
    ASET --> AAUDIT
    ASET --> ATPL
    ASET --> ANEWS
    ANEWS --> AAUDIT
    AINTEG --> APARCEL
    AREPORT --> ACASES
    AREPORT --> APER
    APER --> AINTEG
    ADASH --> ACOMPL
    ACASE --> ACOMPL
```

Quy tắc chặn: toàn bộ `/admin/*` yêu cầu phiên cán bộ đã qua xác thực hai lớp và địa chỉ IP thuộc dải cho phép. `/admin/nguoi-dung`, `/admin/cai-dat`, `/admin/tich-hop`, `/admin/nhat-ky-ket-noi` chỉ `system_admin` sửa được; `/admin/bieu-mau` và `/admin/tin-tuc` tách hai quyền soạn và phát hành theo `AC-006` và `AC-008`. `system_admin` bị chặn ở `/admin/ho-so/*`, `/admin/xac-thuc`, `/admin/tai-chinh` theo nguyên tắc tách biệt quyền (xem [chương phân quyền](06-phan-quyen.md) mục 4). Chín route mới không thêm mục nào vào thanh điều hướng; vào từ màn hình cha như sơ đồ trên.

---

## 6. Quy ước route và khuyến nghị về bản điện thoại

### 6.1 Quy ước route

| Quy ước | Nội dung |
|---|---|
| Tiền tố | Cổng công dân ở gốc `/`. Cổng quản trị ở `/admin`. API ở `/api/v1` |
| Cùng nguồn qua gateway | Đề xuất của tài liệu (task T2.C13, hiện trạng từ task T2.23; quy tắc đầy đủ ở [kiến trúc](02-kien-truc.md) mục 2.1). Trình duyệt chỉ gọi origin của gateway: gateway công khai là ingress của `citizen-web` (trang công dân, `/api/v1`, `/realms/citizens` cùng một origin), gateway quản trị là ingress của `admin-web` (`/admin`, `/api/v1/admin`, `/realms/officers` cùng một origin). `/api`, `/realms`, `/resources` thuộc gateway, đường dẫn còn lại tới web; ingress công khai trả 404 cho `/admin/**`. Client API mặc định `/api/v1` tương đối, không cấu hình origin API riêng; CORS của gateway không bật credentials nên `next dev` cổng 3000 khác nguồn không đăng nhập được ([API](04-api.md) `QT-VR1`). Chuyển hướng, kiểm cùng nguồn và cờ `Secure` của cookie dựng từ `X-Forwarded-Host`, `X-Forwarded-Proto` do gateway ghi đè (`GeoAIOT.LandExchange.Frontend/src/lib/publicOrigin.ts`), không từ địa chỉ máy chủ Next đang nghe. Lời gọi API phía máy chủ web dùng `API_INTERNAL_URL` tới gateway đúng cụm. `redirect_uri` của hai cổng: [API](04-api.md) `QT-VR1`, `QT-VR5`, `QT-VR6` |
| Ngôn ngữ đường dẫn | Đường dẫn giao diện viết tiếng Việt không dấu, nối bằng dấu gạch nối, ví dụ `/thua-dat-cua-toi`. Đường dẫn API viết tiếng Anh, ví dụ `/api/v1/me/parcels` |
| Khoá trong đường dẫn | Dùng mã nghiệp vụ đọc được khi người dân cần dẫn lại (`:case_code`), dùng khoá nội bộ khi chỉ cán bộ dùng (`:parcel_id`, `:user_id`). Ngoại lệ: chi tiết tin rao bán dùng `:id` (uuid của tin), vì bảng `listing` không có mã tin đọc được và đặc tả chỉ có `GET /api/v1/listings/{id}` (task T1.C6, đề xuất của tài liệu) |
| Không lộ khoá tăng dần | Mã hồ sơ và mã tin không được là số tăng dần đoán được |
| Phiên bản API | Đặt trong đường dẫn: `/api/v1`. Thay đổi phá vỡ tương thích thì lên `v2`, không sửa `v1` |
| Danh sách và chi tiết | `GET /api/v1/<tài nguyên>` cho danh sách, `GET /api/v1/<tài nguyên>/:id` cho chi tiết, `POST /api/v1/<tài nguyên>/:id/<hành động>` cho hành động nghiệp vụ không phải CRUD |
| Tách rõ ba vùng API | Vùng công khai không cần đăng nhập đặt thẳng ở gốc `/api/v1`, ví dụ `/api/v1/listings`, `/api/v1/news`, `/api/v1/verification-codes/{verification_code}`, `/api/v1/ledger/anchors`. **Không có** vùng đường dẫn mang tiền tố `public` trong đặc tả. `/api/v1/me/*` là dữ liệu của chính người đăng nhập; `/api/v1/admin/*` dành cho cán bộ. Vùng công khai nhận biết bằng danh sách endpoint ở `../specs/openapi.yaml`, không bằng tiền tố đường dẫn, nên cổng API phải cấu hình theo danh sách đó |
| Trang lỗi | `/404`, `/500`, `/bao-tri` dùng chung cho cả hai cổng, giữ nhận diện của sàn |

### 6.2 Khuyến nghị: một ứng dụng web tự thích ứng, không làm ứng dụng di động riêng

**Hiện trạng (ghi ở task T4.C2).** Kiến trúc theo bản chốt của chủ đầu tư có ứng dụng di động ([kiến trúc](02-kien-truc.md) mục 3.4: "Có cả ba trong bản chốt", gồm ứng dụng di động), và bản Technical Design chọn React Native ([kế hoạch thực thi](13-ke-hoach-thuc-thi.md) bảng 13.3). Khi khuyến nghị dưới đây khác bản chốt thì bản chốt thắng, nên ứng dụng React Native **đã được dựng** ở task T4.6 (`mobile/`, 15 màn `M-*`). Khuyến nghị dưới đây giữ lại làm lập luận của tài liệu, không phải quyết định; cổng web vẫn tự thích ứng theo các ràng buộc dưới vì tám màn hình chưa có bản điện thoại (mục 4) và các bước ký số, nộp hồ sơ ứng dụng đang chuyển sang cổng web (mã `MOB-02`). Câu hỏi còn mở cho chủ đầu tư: `CC-231` ở [việc cần chốt](12-viec-can-chot.md).

Khuyến nghị của tài liệu này: hiện thực cổng công dân là một ứng dụng web Next.js tự thích ứng, dùng cùng route cho máy tính và điện thoại. Không làm ứng dụng di động riêng cho giai đoạn thí điểm.

Lý do:

1. Luồng nghiệp vụ bắt buộc đi qua VNeID. Việc đăng nhập và ký số đã phải chuyển sang ứng dụng VNeID, nên một ứng dụng di động riêng không giảm được số lần chuyển ứng dụng mà còn thêm một lớp phải bảo trì.
2. Mười lăm bản thiết kế điện thoại đã có đều là bản thu gọn của màn hình máy tính tương ứng, không có chức năng mới. Chi phí hiện thực hai nền tảng không đổi lấy thêm giá trị nghiệp vụ nào.
3. Thông tin pháp lý và biểu mẫu phải công khai và dẫn lại được bằng đường dẫn. Trang web làm việc này tự nhiên; ứng dụng di động cần thêm cơ chế liên kết sâu.
4. Phát hành bản sửa trên web có hiệu lực ngay. Với hệ thống còn nhiều điểm chưa chốt và một đầu nối quan trọng chưa kết nối, khả năng sửa nhanh là yếu tố quyết định.
5. Nghị định 13/2023/NĐ-CP đặt thêm nghĩa vụ với dữ liệu lưu trên thiết bị. Không lưu dữ liệu nghiệp vụ trên thiết bị là cách giảm phạm vi rủi ro đơn giản nhất.

Ràng buộc kỹ thuật khi hiện thực tự thích ứng:

| Ràng buộc | Nội dung |
|---|---|
| Điểm ngắt | Khung điện thoại tham chiếu 390px. Ba điểm ngắt: dưới 768px (điện thoại), 768px đến 1279px (máy tính bảng), từ 1280px (máy tính) |
| Chữ và vùng chạm | Trên điện thoại: chữ tối thiểu 13px, vùng chạm tối thiểu 44px |
| Bảng dữ liệu | Bảng nhiều cột trên điện thoại chuyển thành danh sách thẻ, giữ nguyên các cột quan trọng nhất; không cho cuộn ngang bảng rộng |
| Bản đồ | Trên điện thoại, bộ lọc bản đồ là một tấm trượt từ dưới lên, không phải cột bên |
| Điều hướng | Trên điện thoại dùng 5 thẻ ở thanh dưới; trên máy tính dùng thanh ngang 7 mục |

`[CẦN CHỐT]` (`CC-231`) Ứng dụng di động đã dựng theo bản chốt (task T4.6); còn phải chốt: nền tảng phát hành (iOS, Android hoặc cả hai), đơn vị đứng tên phát hành trên cửa hàng ứng dụng, cơ chế cập nhật, địa chỉ gateway công khai cho ứng dụng (mã `MOB-03`), và ký số trên ứng dụng hay chuyển sang cổng web (mã `MOB-02`). Ai trả lời: Sở Nông nghiệp và Môi trường.

### 6.3 Quyết định có chủ ý về mật độ bảng ở cổng quản trị

Cổng quản trị dùng cỡ chữ 11px ở các bảng dày. Đây là quyết định có chủ ý: cán bộ xác thực xử lý hàng trăm hồ sơ mỗi ngày trên màn hình lớn và cần thấy nhiều dòng cùng lúc; theo thiết kế, một cán bộ có thể đang giữ trên một trăm hồ sơ, nên số dòng thấy được trong một khung nhìn ảnh hưởng trực tiếp tới năng suất.

Rủi ro phải nêu rõ với chủ quản: nếu thành phố áp chuẩn tiếp cận chung cho hệ thống thông tin của cơ quan nhà nước (ví dụ cỡ chữ tối thiểu, độ tương phản, khả năng phóng to tới 200 phần trăm mà không mất nội dung), cỡ chữ 11px có thể không đạt. Biện pháp giảm thiểu đề xuất:

- Cung cấp công tắc mật độ bảng với ba mức: gọn (11px), vừa (12px), thoáng (14px). Lưu theo từng tài khoản cán bộ.
- Mặc định là mức gọn cho vai trò `verification_officer`, mức vừa cho các vai trò còn lại.
- Cổng công dân không dùng cỡ chữ dưới 13px trong mọi trường hợp.

`[CẦN CHỐT]` Thành phố có áp chuẩn tiếp cận cụ thể nào cho hệ thống này không, và nếu có thì theo văn bản nào. Việc này quyết định cỡ chữ mặc định của cổng quản trị có phải đổi hay không. Ai trả lời: Sở Nông nghiệp và Môi trường cùng Sở Khoa học và Công nghệ thành phố.

---

## 7. Thành phần giao diện dùng lại được

Suy ra từ 43 bản thiết kế màn hình máy tính. Mỗi thành phần dùng ở từ hai màn hình trở lên nên phải xây một lần. `UI-19` đến `UI-27` là các thành phần rút ra từ 15 màn hình bổ sung trong đợt này. `UI-28` rút ra từ đợt sửa theo mô hình sổ cái ba lớp.

| Mã | Thành phần | Nội dung và hành vi | Dùng ở |
|---|---|---|---|
| `UI-01` | Bảng dữ liệu có lọc, sắp xếp và phân trang | Cột cấu hình được, lọc nhiều tiêu chí, phân trang phía máy chủ, chọn nhiều dòng để thao tác hàng loạt, trạng thái rỗng và trạng thái lỗi riêng, công tắc mật độ (mục 6.3) | A-02, A-05, A-06, A-07, A-08, A-10, C-02 |
| `UI-02` | Thẻ trạng thái | Nhãn màu theo enum trạng thái, dùng bảng ánh xạ duy nhất từ enum sang nhãn tiếng Việt và sang màu; không viết màu rải rác trong từng màn hình | Toàn bộ |
| `UI-03` | Dòng thời gian các bước giao dịch | Hiển thị mốc đã qua với ngày, mốc đang xử lý, mốc chưa tới ở trạng thái mờ; hiển thị cảnh báo quá hạn tại mốc đang xử lý | C-04, C-10, A-03 |
| `UI-04` | Khối kiểm 4 điều kiện Điều 55 | Mỗi điều kiện một dòng: tên điều kiện, nguồn dữ liệu, kết quả ba mức `pass`, `fail`, `manual_check`. Mức `manual_check` có hình thức thể hiện riêng, không được trông giống `pass`. Ở cổng quản trị có thêm nút kết luận thủ công cho từng khoản (`PATCH .../verification/{condition_code}` kèm `If-Match`). Kiểm bổ sung thứ năm "Không bị hạn chế quyền" là khối riêng bên dưới, tách khỏi bốn khoản, không cộng vào số khoản đạt; ở cổng quản trị kết luận của nó chọn tại khối này nhưng chỉ gửi đi trong `supplementary_check_results` của thao tác duyệt, không có nút lưu riêng (task T2.C13, [API](04-api.md) `QT-V55-6`) | C-04, C-09, A-04, A-05 |
| `UI-05` | Khối việc cần làm có hạn | Nêu việc, hạn, số ngày còn lại, hậu quả nếu quá hạn, và một hành động chính duy nhất | C-07, C-10, A-01, A-02 |
| `UI-06` | Bảng đối soát | Hai cột số liệu để so sánh (sàn và bên ngoài), dòng lệch được tô riêng, mỗi dòng lệch có hành động xử lý | A-07, A-11 |
| `UI-07` | Khung bản đồ | MapLibre GL với các lớp bật tắt được, chú giải, gom cụm, pin giá, tấm thông tin khi chọn một thửa. Trên điện thoại bộ lọc là tấm trượt từ dưới | C-03, C-04, C-12, A-06 |
| `UI-08` | Biểu mẫu tải giấy tờ | Kéo thả hoặc chọn tệp, kiểm định dạng và dung lượng trước khi gửi, trạng thái từng tệp (đang tải, hợp lệ, cần nộp lại), nhãn phân biệt giấy tờ hệ thống tự lấy với giấy tờ công dân nộp | C-09, C-10, C-14, A-05 |
| `UI-09` | Khối số liệu tổng hợp | Nhóm thẻ số liệu với nhãn, giá trị, thay đổi so với kỳ trước; giá trị không xác định hiển thị dấu gạch, không hiển thị số 0 | C-07, A-01, A-02, A-05, A-07, A-08, A-09, A-10, A-11 |
| `UI-10` | Bộ lọc địa bàn | Chọn phường và xã trong 103 đơn vị, nhóm theo địa bàn trước sáp nhập để tra theo địa danh quen; chỉ hai cấp, không có cấp trung gian | C-02, C-03, C-12, A-02, A-06, A-09 |
| `UI-11` | Hộp thoại hành động cần ký số | Tóm tắt việc sắp làm, trường lý do bắt buộc khi nghiệp vụ yêu cầu, chọn mã lý do từ danh mục mẫu chuẩn, bước ký số, và kết quả. Không đóng hộp thoại khi ký số thất bại | A-03, A-04, A-05, A-06, A-07 |
| `UI-12` | Khối kết xuất dữ liệu | Chọn phạm vi và định dạng, đếm trước số bản ghi, chuyển sang luồng chờ phê duyệt khi vượt 500, theo dõi trạng thái tệp | A-02, A-07, A-09, A-10 |
| `UI-13` | Khối mốc trên sổ cái | Mã xác minh, liên kết tra cứu, **nhãn lớp sổ cái đã ghi mốc** (chuỗi băm nội bộ, mạng Besu riêng, hoặc NDAChain — qua bảng ánh xạ nhãn chung của `UI-02`), và trạng thái đã ghi mốc hoặc đang chờ ghi mốc. Ghi mốc trên hai lớp cùng lúc thì hiện cả hai nhãn, không nhân đôi khối. Không bao giờ hiển thị đã ghi khi hàng đợi còn bản ghi chờ. **Không có thao tác nào**: không nút ghi lại, không nút bỏ qua, không công tắc. Cổng công dân chỉ xem số khối, `tx_hash` và `merkle_root` của lô Besu đã xác nhận ở màn `C-23` Sổ cái minh bạch (bộ trường công khai đã lọc, [API](04-api.md) mục 3.13b); khối `UI-13` không hiển thị mã băm, `tx_hash` hay số khối; vẫn cấm nội dung hồ sơ/PII/người thực hiện | C-04, C-10, A-03, A-10 |
| `UI-28` | Bảng trạng thái ba lớp sổ cái | Ba dòng, luôn đủ ba dòng kể cả lớp chưa kết nối: lớp, vai trò (`primary` nổi bật nhất), trạng thái, **cơ chế đồng thuận — thuộc lớp Besu, hiển thị `IBFT 2.0` kèm số validator là 4; hai lớp còn lại hiển thị dấu gạch**, ghi mốc gần nhất, số bản ghi chờ kèm thời điểm cũ nhất. Chỉ đọc ở `A-10`; ở `A-12` kèm ô chọn lớp primary nhưng **không có công tắc tắt**. Hai lớp cùng `primary` là lỗi dữ liệu, hiển thị trạng thái lỗi của khối chứ không tự chọn một lớp | A-10, A-12 |
| `UI-14` | Khối so sánh giá với bảng giá | Giá khai, giá bảng nhân hệ số K, tỷ lệ chênh lệch, và nhận định ngắn về tỷ lệ đó theo ngưỡng `BR-061` | C-09, C-10, C-12, A-03 |
| `UI-15` | Khối trạng thái đầu nối | Tên hệ thống, trạng thái, độ trễ, thời điểm đồng bộ cuối, số lỗi chờ. Đầu nối chưa kết nối hiển thị dấu gạch ở độ trễ | A-01, A-06, A-11 |
| `UI-16` | Khối thông báo và nhắc hạn | Danh sách thông báo chưa đọc, nhóm theo loại, có loại không tắt được | C-07, C-15 |
| `UI-17` | Trạng thái rỗng | Khung chung: một dòng nêu không có dữ liệu, một dòng giải thích vì sao, và tối đa một hành động gợi ý. Không dùng ảnh minh hoạ | Toàn bộ |
| `UI-18` | Trạng thái lỗi của một khối | Khung chung: nêu khối nào không tải được, nút thử lại, và không làm sập các khối còn lại của trang | Toàn bộ |
| `UI-19` | Bảng ánh xạ một–nhiều | Một dòng nguồn ứng nhiều dòng đích, mỗi dòng đích kèm số bản ghi và cách xác định; kiểu ánh xạ một–một, nhiều–một, một–nhiều hiển thị khác nhau; dòng chưa xác định được phải ở trạng thái riêng, không gán tự động | A-06, A-13 |
| `UI-20` | Khối kiểm tổng phần trăm phải đủ 100 phần trăm | Hiển thị tổng hiện tại theo phần trăm và theo diện tích tương ứng; thiếu hoặc vượt thì nêu rõ lệch bao nhiêu và khoá hành động gửi; ràng buộc kiểm lại ở máy chủ và ở cơ sở dữ liệu, không chỉ ở trình duyệt | C-19, A-04 |
| `UI-21` | Thẻ chọn hình thức giao dịch | Mỗi hình thức một thẻ: mô tả, cơ quan giải quyết, giấy tờ chính, số bước, kết luận mở được hay không mở được kèm lý do; thẻ không mở được vẫn hiển thị đầy đủ nội dung, chỉ khoá nút | C-08, C-17 |
| `UI-22` | Ô nhập mã tra cứu | Dán nguyên chuỗi, không phân biệt chữ hoa chữ thường, chấp nhận cả tiền tố; ba trạng thái kết quả: đã xác minh, không tìm thấy kèm nguyên nhân thường gặp, và sai lệch mã băm. Trạng thái không tìm thấy không được diễn giải thành giả mạo | C-01, C-21 |
| `UI-23` | Khối soạn và phát hành tách người | Hai bước và hai mã quyền khác nhau trên cùng một đối tượng; không có nút gộp "lưu và phát hành"; chặn ở tầng quyền khi người phát hành là người soạn bản nháp đó; lịch sử phiên bản kèm người soạn và người phát hành từng bản | A-12, A-15, A-21 |
| `UI-24` | Bảng ma trận tương thích hình thức giao dịch | Ma trận năm nhân năm với ba trạng thái ô: mở được cùng lúc, không mở được cùng lúc, chờ Văn phòng Đăng ký đất đai duyệt. Ô chờ duyệt không được thể hiện giống ô mở được. Cách tính trạng thái từng ô từ dữ liệu `GET /api/v1/transaction-type-compatibility`: [nghiệp vụ](01-nghiep-vu.md) mục 3.4 đoạn "Ba trạng thái hiển thị của một ô" (đề xuất, task T3.C4): `is_compatible = true` là "Được" kể cả khi `approved_at` rỗng; "Chờ duyệt" chỉ ở hai cặp `transfer`↔`lease`, `mortgage`↔`mortgage` khi `approved_at` rỗng | C-17, C-18, C-19, C-20, A-12 |
| `UI-25` | Khối phần đất và kiểm chồng lấn | Chia thửa thành phần đang thế chấp, phần đã cho thuê, phần còn trống kèm diện tích và vị trí; kiểm chồng lấn cả diện tích và khoảng thời gian, chặn ngay ở bước khai khi chồng lấn | C-18, C-20 |
| `UI-26` | Bảng phiên và thiết bị | Mỗi dòng: người dùng, thiết bị, địa chỉ IP kèm nhãn trong hay ngoài dải cho phép, thời điểm đăng nhập, hoạt động cuối, nút buộc đăng xuất. Phiên của chính mình và phiên của tài khoản khác dùng hai nguồn dữ liệu và hai mã quyền khác nhau | C-15, A-08, A-16 |
| `UI-27` | Bảng tác vụ định kỳ | Mỗi dòng: tên tác vụ, tần suất, lần chạy gần nhất, kết quả bằng câu nêu rõ đã xử lý bao nhiêu bản ghi; nêu lần chạy tới; tác vụ ở chế độ chỉ rà soát phải ghi rõ là chỉ rà soát, không hiển thị như đã xử lý | A-18, A-19 |

Quy tắc chung cho mọi thành phần: dùng đúng bộ token màu và phông chữ của hệ thống thiết kế đã chốt; không thêm gradient, không dùng emoji thay biểu tượng, không hiển thị số liệu không có nguồn, không thêm trợ lý hội thoại.

`[CẦN CHỐT]` Thư viện thành phần dùng sẵn hay tự xây. Hệ thống thiết kế đã có bộ token màu, phông Be Vietnam Pro và chế độ tối qua `data-theme`, nhưng chưa chốt thư viện nền. Câu hỏi: dùng thư viện nào làm nền cho các thành phần phức tạp (bảng dữ liệu, hộp thoại, tấm trượt), và ai sở hữu thư viện thành phần sau khi dự án kết thúc. Ai trả lời: khách hàng (QuyetHS) với vai trò kiến trúc giải pháp.
