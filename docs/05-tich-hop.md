# 05. Tích hợp hệ thống

Chương này trả lời câu hỏi: sàn trao đổi dữ liệu gì với hệ thống nào, theo giao thức nào, vào lúc nào, và khi đồng bộ thất bại thì ai xử lý ra sao. Người đọc chính là lập trình viên viết lớp đầu nối (integration adapter) và cán bộ vận hành xử lý hàng đợi lỗi; kiến trúc tổng thể xem [kiến trúc](02-kien-truc.md), chi tiết trường xem [mô hình dữ liệu](03-mo-hinh-du-lieu.md), hợp đồng API nội bộ của sàn xem [API](04-api.md).

Phạm vi gồm hai phần. **Phần một: 8 đầu nối với hệ thống của cơ quan bên ngoài** (mục 5.1 đến 5.14), trong đó 6 đã kết nối và 2 chưa kết nối (Toà án nhân dân, CSDL quốc gia về doanh nghiệp). **Phần hai: 5 tích hợp kỹ thuật** (mục 5.15 đến 5.19) không phải đầu nối với một cơ quan nghiệp vụ nhưng vẫn là hệ thống bên thứ ba mà sàn phải nối vào: CDC Debezium sang Kafka, ký số PKI qua tổ chức cung cấp dịch vụ chứng thực chữ ký số được công nhận, dấu thời gian TSA theo RFC 3161, eKYC qua thẻ Căn cước công dân gắn chip, và sổ cái ba lớp trong đó có mạng Hyperledger Besu riêng cấp thành phố.

`[CẦN CHỐT]` Năm tích hợp kỹ thuật ở phần hai có trở thành bản ghi trong bảng `integration_endpoint` (và do đó hiện trên màn hình Tích hợp hệ thống cùng 8 đầu nối) hay theo dõi bằng cơ chế giám sát hạ tầng riêng? Câu trả lời quyết định miền giá trị của `integration_endpoint.code` và số đầu nối hiển thị trên màn hình `A-11`. Ai trả lời: kiến trúc trưởng dự án cùng đơn vị vận hành hạ tầng. Trong lúc chưa có kết luận, tài liệu **vẫn ghi tổng số đầu nối là 8** và không thêm mã nào vào enum.

## 5.1. Tổng quan 8 đầu nối

| Mã đầu nối | Hệ thống đối tác | Cơ quan chủ quản | Trạng thái | Chiều | Tần suất |
|---|---|---|---|---|---|
| `ilis` | VNPT iLIS | Sở Nông nghiệp và Môi trường TP Cần Thơ (hệ thống do VNPT cung cấp) | Đã kết nối | Đọc từ iLIS; ghi trả biến động sau đăng bộ | Toàn bộ 02:00 hằng ngày; thay đổi mỗi 2 giờ |
| `vneid` | VNeID / CSDL quốc gia về dân cư | Bộ Công an | Đã kết nối | Đọc danh tính; không ghi | Realtime theo yêu cầu |
| `payment_gateway` | Cổng thanh toán Dịch vụ công quốc gia | Văn phòng Chính phủ | Đã kết nối | Gửi yêu cầu thu; nhận kết quả | Realtime + webhook |
| `treasury` | Kho bạc Nhà nước TP Cần Thơ | Bộ Tài chính | Đã kết nối | Nhận sao kê, đối soát; gửi đề nghị giải ngân/hoàn trả | Đối soát 06:00 và 18:00 |
| `tax` | Chi cục Thuế | Bộ Tài chính | Đã kết nối, đang chậm | Gửi dữ liệu tính nghĩa vụ; nhận thông báo thuế | Theo hồ sơ (đồng bộ theo yêu cầu) |
| `notary` | Tổ chức công chứng (liên thông) | Sở Tư pháp | Đã kết nối | Gửi hồ sơ đủ điều kiện; nhận hợp đồng đã công chứng | Theo hồ sơ (đồng bộ theo yêu cầu) |
| `court` | Toà án nhân dân | Toà án nhân dân | **Chưa kết nối — nhập tay** | Dự kiến nhận văn bản ngăn chặn, bản án | Chưa có |
| `business_registry` | CSDL quốc gia về doanh nghiệp | Bộ Tài chính (Cục Quản lý đăng ký kinh doanh) | **Chưa kết nối** | Dự kiến đọc để xác thực tổ chức | Chưa có |

Ngoài 8 đầu nối trên, màn hình Ngăn chặn và hạn chế quyền còn thể hiện hai luồng dữ liệu nữa: văn bản kê biên của **Cơ quan Thi hành án dân sự** (nhận tự động qua trục liên thông) và **lớp quy hoạch** (nhận từ CSDL quy hoạch, 22:00 thứ Sáu).

`[CẦN CHỐT]` Hai luồng Thi hành án dân sự và CSDL quy hoạch là đầu nối độc lập thứ 9, thứ 10, hay là kênh dữ liệu đi qua `ilis` / trục LGSP của thành phố? Ai trả lời: Sở Nông nghiệp và Môi trường (đơn vị ký thoả thuận kết nối) cùng đơn vị quản trị trục LGSP TP Cần Thơ. Câu trả lời quyết định số bản ghi trong bảng `integration_endpoint` và việc có cần hợp đồng kết nối riêng hay không.

### Ngưỡng cảnh báo độ trễ

Ngưỡng cảnh báo hiện hành áp dụng chung cho mọi đầu nối: **1.000 ms**. Vượt ngưỡng thì đầu nối chuyển trạng thái `degraded` (nhãn "Chậm") nhưng vẫn phục vụ; hệ thống gửi cảnh báo cho quản trị hệ thống chứ không chặn nghiệp vụ.

Quy tắc đo: độ trễ tính theo phần trăm vị thứ 95 (p95) của thời gian phản hồi trong cửa sổ 15 phút, đo ở phía sàn, kể cả thời gian chờ hàng đợi của đối tác.

Trạng thái đầu nối (enum `integration_status`, **đúng bốn giá trị** theo `../db/land_parcel/migrations/V001__init.sql`): `healthy` (p95 dưới ngưỡng, tỷ lệ lỗi dưới 1%), `degraded` (p95 vượt ngưỡng, hoặc tỷ lệ lỗi từ 1% trở lên, hoặc mất kết nối dưới 15 phút), `down` (mất kết nối trên 15 phút), `not_connected` (chưa có đầu nối). Enum **không có** giá trị `failing`; mức "tỷ lệ lỗi trên 5%" trước đây gán cho `failing` nay thuộc `degraded` kèm cảnh báo mức cao.

`[CẦN CHỐT]` Ngưỡng 1.000 ms có nên khác nhau theo đầu nối? Thực tế đo được cho thấy Chi cục Thuế ở mức 1.840 ms và Kho bạc 620 ms, nên một ngưỡng chung sẽ báo động liên tục với đầu nối thuế. Ai trả lời: Sở Nông nghiệp và Môi trường thống nhất với từng đơn vị đối tác trong thoả thuận mức dịch vụ (SLA kỹ thuật).

## 5.2. `ilis` — VNPT iLIS

**Hệ thống đối tác:** VNPT iLIS (https://ilis.vnpt.vn/), hệ thống đăng ký đất đai đang vận hành tại TP Cần Thơ. Nghiệp vụ trực tiếp: Văn phòng Đăng ký đất đai và 28 chi nhánh khu vực I–XXVIII. Thành phố dùng iLIS, không dùng VBDLIS.

**Trạng thái:** đã kết nối, ổn định, độ trễ đo được 280 ms.

**Mục đích tích hợp:** iLIS là **nguồn dữ liệu gốc** về hồ sơ địa chính. Sàn lấy dữ liệu thửa đất, Giấy chứng nhận, chủ sử dụng và tình trạng hạn chế quyền từ iLIS để (a) hiển thị "Thửa đất của tôi" cho công dân, (b) kiểm 4 điều kiện Điều 55 Luật Kinh doanh bất động sản 2023 ở bước xác thực pháp lý, (c) dựng lớp thửa trên bản đồ.

**Dữ liệu đi hai chiều:**

| Chiều | Nội dung | Ghi chú |
|---|---|---|
| iLIS → sàn | `parcel` (số tờ bản đồ, số thửa, diện tích, loại đất, mục đích sử dụng, thời hạn sử dụng), hình học thửa, `certificate` (số Giấy chứng nhận, ngày cấp, cơ quan cấp), `land_user` (chủ sử dụng), `restriction` (thế chấp, kê biên, hạn chế quyền) | Chỉ đọc. Sàn không ghi đè. |
| sàn → iLIS | Kết quả đăng bộ ở bước 7: biến động chuyển nhượng, chủ sử dụng mới, số Giấy chứng nhận mới | Chỉ sau khi hồ sơ hoàn tất bước 7 và cán bộ ký số |

`[CẦN CHỐT]` Chiều ghi trả biến động vào iLIS có được phép qua API, hay bắt buộc cán bộ nhập trên iLIS rồi sàn chỉ đọc lại? Ai trả lời: Văn phòng Đăng ký đất đai TP Cần Thơ cùng VNPT (đơn vị vận hành iLIS). Nếu không được phép ghi, bước 7 phải có nhiệm vụ "đối chiếu lại iLIS sau khi cán bộ cập nhật" và thời hạn 10 ngày làm việc phải tính thêm thao tác tay này.

**Giao thức và xác thực:** `[CẦN CHỐT]` Chưa có tài liệu API của VNPT iLIS trong bộ tài liệu hiện tại. Cần VNPT cung cấp: danh mục API, phương thức xác thực (OAuth 2.0 client credentials, chứng thư TLS hai chiều, hay API key), định dạng (REST/JSON hay SOAP/XML), giới hạn tần suất gọi, cơ chế phân trang và cơ chế lấy bản ghi thay đổi (change data capture hay truy vấn theo `updated_at`). **Không được tự đặt ra endpoint của iLIS trong code.** Ai trả lời: VNPT, qua đề nghị của Sở Nông nghiệp và Môi trường.

Giả định để thiết kế trước (phải xác nhận lại): lớp đầu nối `ilis` đặt sau một interface nội bộ duy nhất, mọi khác biệt về giao thức xử lý trong adapter, phần nghiệp vụ không phụ thuộc hình dạng API của iLIS.

**Chiều đồng bộ và tần suất:**

| Tác vụ | Mã `sync_job.job_type` | Lịch | Nội dung |
|---|---|---|---|
| Đồng bộ toàn bộ | `ilis_full` | 02:00 hằng ngày | Đối chiếu toàn bộ danh mục thửa đất thuộc 103 phường, xã |
| Đồng bộ thay đổi | `ilis_delta` | Mỗi 2 giờ | Bản ghi có biến động từ lần đồng bộ trước |
| Tra cứu theo yêu cầu | không sinh `sync_job` | Theo thao tác của cán bộ hoặc công dân | Khi cần dữ liệu mới nhất của một thửa cụ thể; adapter gọi trực tiếp, không phải tác vụ đồng bộ theo lô |
| Đồng bộ văn bản thế chấp | `ilis_delta` | Theo `ilis_delta` | Đăng ký thế chấp ngân hàng, đi cùng tác vụ đồng bộ thay đổi |

**Giấy chứng nhận bị thay** (đề xuất của tài liệu, task T4.C1, từ báo cáo V3 lần 2 và lần 3 ghi nhận `G-21`; `[CẦN CHỐT]` `CC-08` vẫn mở vì chưa biết iLIS thật trả lịch sử Giấy chứng nhận thế nào). Sau bước 7, iLIS cấp Giấy chứng nhận mới và giấy cũ chuyển `replaced`. Nếu sàn chỉ nhận giấy mới thì giấy cũ trên sàn vẫn `issued`, thửa có hai giấy `issued` và hồ sơ mới trên thửa đó có `current_certificate_id` rỗng (`QT-F15a`). Hợp đồng đề xuất:

1. Adapter `ilis` của `integration-gateway` đưa **cả giấy hiện hành lẫn giấy đã bị thay mà iLIS còn trả** vào cùng một danh sách: `GetIlisParcelSnapshotResponse.certificates` (`IlisCertificate`) và `payload.certificates` của sự kiện `ilis.parcel_snapshot_synced`. Giấy đã bị thay mang `status = replaced` và trường tuỳ chọn `replaced_by_certificate_no` (số giấy mới), thêm ở cùng task (`.proto` trường 6, schema sự kiện trường không bắt buộc; không phá tương thích). Giả lập `infra/mocks/ilis` trả giấy cũ ở `previous_certificates`; adapter ánh xạ trường đó, không đoán từ dữ liệu khác.
2. Giấy cũ chuyển `issued` → `replaced` theo ảnh dữ liệu của iLIS là **cập nhật từ nguồn gốc**, không phải lệch: không vào `sync_error_queue`, áp theo thứ tự `source_updated_at` như mọi cập nhật khác (mục 5.11 nguyên tắc 4).
3. `land-parcel-service` khi tiêu thụ: giấy có trong ảnh dữ liệu thì ghi `certificate.status` theo iLIS; giấy `replaced` có `replaced_by_certificate_no` trùng một giấy của cùng thửa thì ghi `certificate.replaced_by_id`. Giấy sàn đang có mà ảnh dữ liệu không nhắc tới thì **giữ nguyên**, không tự suy ra là đã bị thay (ràng buộc 3).

**Xử lý lỗi:** xem mục 5.9 (phân loại chung) và 5.10 (hàng đợi lỗi). Riêng với `ilis`, lệch dữ liệu không phải lỗi kỹ thuật mà là lỗi nghiệp vụ, phải vào `sync_error_queue` và **tạm khoá giao dịch thửa đất**, không retry.

## 5.3. `vneid` — VNeID / CSDL quốc gia về dân cư

**Hệ thống đối tác:** nền tảng định danh và xác thực điện tử VNeID, dữ liệu từ CSDL quốc gia về dân cư. **Cơ quan chủ quản:** Bộ Công an.

**Trạng thái:** đã kết nối, ổn định, độ trễ đo được 190 ms.

**Mục đích tích hợp:** VNeID là **cách đăng nhập duy nhất** của công dân trên sàn. Sàn không cấp tài khoản email/mật khẩu, không có luồng KYC riêng. Danh tính lấy từ VNeID mức 2. Căn cứ: từ 01/7/2024 cổng dịch vụ công chỉ cho đăng nhập bằng định danh điện tử; Nghị định 69/2024/NĐ-CP bắt buộc với tổ chức từ 01/7/2025.

Hệ quả thiết kế: giấy tờ nhân thân của cả hai bên giao dịch do hệ thống tự lấy từ VNeID, công dân không phải nộp. Giấy tờ duy nhất sàn yêu cầu nộp là văn bản uỷ quyền có công chứng, vì nội dung uỷ quyền không có trong cơ sở dữ liệu quốc gia.

**Dữ liệu đi hai chiều:**

| Chiều | Nội dung |
|---|---|
| VNeID → sàn | Họ và tên, số định danh cá nhân, ngày sinh, nơi thường trú, mức định danh |
| sàn → VNeID | Không ghi. Sai sót dữ liệu định danh công dân sửa trên ứng dụng VNeID, sàn không được phép sửa. |

**Giao thức và xác thực:** dự kiến OpenID Connect / OAuth 2.0 (authorization code flow kèm PKCE) cho đăng nhập, và API tra cứu thông tin dân cư cho đối chiếu. `[CẦN CHỐT]` Cần văn bản đồng ý kết nối của Trung tâm Dữ liệu quốc gia về dân cư (Bộ Công an) và tài liệu kỹ thuật: danh mục `scope` được cấp, cách cấp `client_id`/`client_secret`, có yêu cầu TLS hai chiều hay không, trường dữ liệu nào được trả về cho một sàn giao dịch đất đai (có được tra cứu công dân khác không, hay chỉ tra cứu chính người đang đăng nhập). Ai trả lời: Bộ Công an, qua hồ sơ đề nghị kết nối của Sở Nông nghiệp và Môi trường.

Điểm phải chốt sớm vì ảnh hưởng nghiệp vụ: bước nộp hồ sơ cần xác thực **bên nhận chuyển nhượng**, người này có thể chưa đăng nhập sàn. Nếu sàn không được tra cứu công dân khác, bên nhận buộc phải tự đăng nhập xác nhận, và luồng nộp hồ sơ ở bước 1 phải thiết kế theo kiểu hai bên cùng xác nhận.

**Địa chỉ quay về sau đăng nhập** (task T4.C2, đề xuất của tài liệu, [API](04-api.md) `QT-VR1`, `QT-VR7`): mỗi cổng công dân một `redirect_uri`, khai cùng giá trị ở ba nơi (`identity-service` `CitizenLogin:AllowedRedirectUris` là danh sách, Valid Redirect URIs của client realm công dân trên Keycloak, client). Cổng web: `<origin cổng công dân>/dang-nhap/xu-ly`. Ứng dụng điện thoại: mặc định `sangddcantho://dang-nhap/xu-ly`, `[CẦN CHỐT]` `CC-228` (lược đồ riêng, App Link/Universal Link `https://`, hay lược đồ tên miền đảo). VNeID chỉ thấy địa chỉ quay về của Keycloak, không thấy địa chỉ của ứng dụng.

**Tần suất:** realtime theo yêu cầu, không có đồng bộ theo lô. Không cache dữ liệu định danh lâu hơn thời gian phiên, trừ trường đã gắn vào hồ sơ đã nộp (lúc đó là dữ liệu của hồ sơ, không phải bản sao danh mục).

## 5.4. `payment_gateway` — Cổng thanh toán Dịch vụ công quốc gia

**Hệ thống đối tác:** Cổng thanh toán của Cổng Dịch vụ công quốc gia. **Cơ quan chủ quản:** Văn phòng Chính phủ.

**Trạng thái:** đã kết nối, ổn định, độ trễ đo được 410 ms.

**Mục đích tích hợp:** thu phí thẩm định hồ sơ, phí đăng ký biến động, lệ phí trước bạ, thuế thu nhập cá nhân và tiền đặt cọc. Sàn không giữ tiền; tiền vào tài khoản của Kho bạc Nhà nước.

**Dữ liệu đi hai chiều:**

| Chiều | Nội dung |
|---|---|
| sàn → cổng | Yêu cầu thanh toán: mã hồ sơ, khoản thu, số tiền, nội dung chuyển khoản chuẩn, thời hạn hiệu lực của yêu cầu |
| cổng → sàn | Kết quả thanh toán (thành công, thất bại, huỷ), mã giao dịch của cổng, thời điểm, phương thức |

**Giao thức và xác thực:** dự kiến REST/JSON có chữ ký trên dữ liệu (message signing) để chống sửa nội dung, kèm webhook nhận kết quả. `[CẦN CHỐT]` Cần tài liệu đặc tả kết nối của Văn phòng Chính phủ: thuật toán và khoá ký, định dạng chữ ký, danh sách IP gửi webhook để đưa vào allowlist, cách xác thực webhook, chính sách idempotency key, quy trình xoay khoá. Ai trả lời: Văn phòng Chính phủ (đơn vị vận hành Cổng Dịch vụ công quốc gia).

**Nguyên tắc bắt buộc với webhook thanh toán:**
- Mọi webhook phải idempotent theo `payment_transaction.idempotency_key`. Nhận lại cùng một thông báo không được tạo hai bản ghi thu.
- Kết quả từ webhook là **tạm tin**. Khoản thu chỉ chuyển `fee_status = paid` sau khi bản ghi `treasury_reconciliation` khớp với sao kê Kho bạc (`reconciliation_status = matched`, mục 5.5).
- Không bao giờ tin tham số trả về trên URL chuyển hướng của trình duyệt để xác nhận đã thu tiền.

**Địa chỉ quay về sau thanh toán** (task T4.C2, đề xuất của tài liệu, [API](04-api.md) `QT-F28`): `return_url` chỉ nhận tiền tố trong danh sách `Payment:AllowedReturnUrlPrefixes` của `transaction-service` (cổng web `<origin>/ho-so/`, ứng dụng `sangddcantho://ho-so/`). Thân yêu cầu không có `return_url` thì dùng khoá `Payment:DefaultReturnUrl` (địa chỉ mặc định của cổng web, đặt theo bản triển khai; task T4.C3, đề xuất của tài liệu), địa chỉ này cũng phải khớp một tiền tố trong danh sách; khoá vắng hoặc không khớp thì không gửi địa chỉ quay về. `[CẦN CHỐT]` `CC-229`: Cổng thanh toán có chấp nhận địa chỉ quay về không phải `https://` không; nếu không, ứng dụng cần App Link/Universal Link trên tên miền của sàn. Kết quả thanh toán không bao giờ đọc từ địa chỉ quay về.

**Tần suất:** realtime (gọi khi công dân bấm thanh toán) và webhook khi có kết quả.

## 5.5. `treasury` — Kho bạc Nhà nước

**Hệ thống đối tác:** Kho bạc Nhà nước TP Cần Thơ. **Cơ quan chủ quản:** Bộ Tài chính.

**Trạng thái:** đã kết nối, ổn định, độ trễ đo được 620 ms. Hiện có 4 bản ghi lỗi chờ xử lý.

**Mục đích tích hợp:** đối soát số tiền thực vào tài khoản Kho bạc với khoản phải thu trên sàn, và đề nghị giải ngân hoặc hoàn trả tiền đặt cọc. Sàn không có quyền rút tiền; giải ngân hoặc hoàn trả đều phải có lệnh của Kho bạc căn cứ trạng thái hồ sơ trên hệ thống.

**Dữ liệu đi hai chiều:**

| Chiều | Nội dung |
|---|---|
| Kho bạc → sàn | Sao kê giao dịch nộp tiền: số tiền, thời điểm, nội dung chuyển khoản, mã giao dịch Kho bạc |
| sàn → Kho bạc | Đề nghị giải ngân cho bên bán khi hợp đồng đã công chứng; đề nghị hoàn trả khi giao dịch dừng; danh sách khoản phải thu để đối chiếu |

**Giao thức và xác thực:** `[CẦN CHỐT]` Chưa có tài liệu API. Cần biết đối soát thực hiện qua API, qua tệp sao kê (SFTP, định dạng gì), hay qua trục liên thông; đề nghị giải ngân có cần ký số của lãnh đạo đơn vị trên văn bản điện tử hay không. Ai trả lời: Kho bạc Nhà nước TP Cần Thơ. Đây là đầu nối có dòng tiền nên không được giả định; nếu đối soát là tệp thì toàn bộ thiết kế `sync_job` cho đầu nối này khác hẳn so với API.

**Chiều đồng bộ và tần suất:**

| Tác vụ | Mã `sync_job.job_type` | Lịch |
|---|---|---|
| Đối soát thu | `treasury_reconcile` | 06:00 và 18:00 hằng ngày |
| Đề nghị giải ngân | không sinh `sync_job`; ghi `escrow_movement` loại `release_out` | Theo hồ sơ, sau khi hợp đồng công chứng được ghi nhận |
| Đề nghị hoàn trả | không sinh `sync_job`; ghi `escrow_movement` loại `refund_out` | Theo lệnh của cán bộ có thẩm quyền. Hồ sơ tạm dừng không tự sinh đề nghị hoàn trả (quyết định của người điều hành dự án ngày 10/12/2026, [kế hoạch thực thi](13-ke-hoach-thuc-thi.md) mục 13.2 mã `QD-COC-01`) |

**Quy tắc tiền đặt cọc (giữ đúng thiết kế, không được viết khác):**
- Ký hợp đồng thành công: giải ngân cho bên bán trong 2 ngày làm việc.
- Quá 30 ngày chưa ký: hệ thống cảnh báo, cán bộ liên hệ hai bên trước khi xử lý.
- Hồ sơ tạm dừng (`suspended`) vì bất kỳ lý do nào (văn bản ngăn chặn, tranh chấp đang thụ lý, lệch dữ liệu với iLIS): tiền **giữ nguyên tại Kho bạc**, sàn không tự đề nghị hoàn trả. Xử lý tiền cọc sau tạm dừng theo `CC-121`, `CC-30` `[CẦN CHỐT]`; khi có lệnh hoàn trả thì hoàn trả nguyên vẹn cho bên đặt cọc. Dòng này thay quy tắc cũ "giao dịch dừng do tranh chấp hoặc ngăn chặn: hoàn trả nguyên vẹn" theo quyết định của người điều hành dự án ngày 10/12/2026, [kế hoạch thực thi](13-ke-hoach-thuc-thi.md) mục 13.2 mã `QD-COC-01`; đây không phải bản chốt của chủ đầu tư.
- Hai bên tranh chấp về tiền cọc: tiền **giữ nguyên tại Kho bạc** đến khi có thoả thuận giữa các bên hoặc phán quyết của cơ quan có thẩm quyền. Sàn không phán quyết.

**Đầu nối Kho bạc phía sàn — đề xuất của tài liệu** (task T2.C8, theo giả lập `infra/mocks/treasury` của task T2.15). **Chưa phải hợp đồng với Kho bạc**: API thật chưa có tài liệu, toàn bộ mục này chờ `[CẦN CHỐT]` `CC-15` (đối soát qua kết nối trực tiếp hay tệp sao kê, có thông báo biến động không, đề nghị chi có kèm văn bản ký số không) và `CC-12` (đi qua trục LGSP hay kênh riêng). Mục này chỉ để `integration-gateway` và giả lập nói cùng một thứ trong lúc chờ; nếu Kho bạc chỉ có tệp sao kê thì đầu nối, giả lập và mục này dựng lại theo tệp. Bộ chuyển đổi Kho bạc đặt sau một interface nội bộ của `integration-gateway`: đổi sang API thật hay tệp thì sửa bộ chuyển đổi, không sửa service gọi. Không có đặc tả OpenAPI cho phía Kho bạc, giống đầu nối CA ở mục 5.16.

| Phương thức | Đường dẫn ở đầu nối Kho bạc (đề xuất) | Nội dung |
|---|---|---|
| POST | `/treasury/v1/holding-accounts` | Mở tài khoản tạm giữ cọc cho một hồ sơ: `{case_code, expected_amount_vnd, client_ref}`, trả số tài khoản (`account_no`, dạng che `account_masked`), số dư, trạng thái. Cùng `client_ref` cùng nội dung trả tài khoản cũ; khác nội dung trả xung đột. |
| GET | `/treasury/v1/holding-accounts/{account_no}` | Số dư, trạng thái (`open`, `closed`: đóng khi số dư về 0 sau giải ngân hoặc hoàn trả) và các bút toán. |
| POST | `/treasury/v1/disbursement-requests` | **Đề nghị** chi: `{request_ref, account_no, kind, amount_vnd, beneficiary_ref, legal_basis}`, `kind` là `release` (giải ngân cho bên bán, ứng với `escrow_movement` loại `release_out`) hoặc `refund` (hoàn trả, `refund_out`). Kho bạc quyết định thực hiện hay từ chối (`status` = `executed` hoặc `rejected` kèm `reject_reason`); sàn không có quyền rút tiền. Cùng `request_ref` trả đề nghị cũ. Số dư không đủ hoặc tài khoản đã đóng: xung đột, không chi. |
| GET | `/treasury/v1/disbursement-requests/{request_id}` | Trạng thái một đề nghị chi. |
| GET | `/treasury/v1/statements?from=&to=` | Sao kê cho tác vụ `treasury_reconcile`: mỗi bút toán `{treasury_ref, account_no, direction, amount_vnd, memo, value_date, occurred_at}`, `direction` là `credit` hoặc `debit`, `value_date` theo giờ Việt Nam. Lệch nội dung chuyển khoản vào hàng đợi `e_treasury_ref` (mục 5.10); lệch số tiền, thiếu bút toán ghi vào `treasury_reconciliation`. |

Quy ước chung (đề xuất, theo giả lập): tiền là số nguyên đồng, số thực bị từ chối; mốc thời gian RFC 3339 kèm múi giờ; lỗi phân loại theo mục 5.9. Cách xác thực với Kho bạc chưa có (giả lập dùng `Authorization: Bearer` chỉ để kiểm đường gọi), chờ `CC-15`. Định dạng nội dung chuyển khoản chuẩn (giả lập dùng `GDDD <case_code> NOP TIEN DAT COC`) chờ `CC-15`. Đầu nối **không** có thao tác nào gửi đề nghị hoàn trả tự động khi hồ sơ `suspended` (`QD-COC-01`), và không có khái niệm tranh chấp: tiền tranh chấp giữ nguyên là việc sàn không gửi đề nghị (CLAUDE.md ràng buộc 5).

## 5.6. `tax` — Chi cục Thuế

**Hệ thống đối tác:** hệ thống quản lý thuế của Chi cục Thuế trên địa bàn. **Cơ quan chủ quản:** Bộ Tài chính.

**Trạng thái:** đã kết nối nhưng **chậm** — độ trễ đo được 1.840 ms, vượt ngưỡng cảnh báo 1.000 ms.

**Mục đích tích hợp:** xác định nghĩa vụ tài chính của giao dịch: thuế thu nhập cá nhân 2% giá chuyển nhượng, lệ phí trước bạ 0,5%. Sàn gửi dữ liệu giao dịch, nhận lại thông báo nghĩa vụ để công dân nộp qua `payment_gateway`.

**Dữ liệu đi hai chiều:**

| Chiều | Nội dung |
|---|---|
| sàn → thuế | Mã hồ sơ, thông tin thửa đất, giá khai, giá theo bảng giá đất và hệ số K, bên chuyển nhượng, bên nhận, loại giao dịch |
| thuế → sàn | Thông báo nghĩa vụ tài chính: từng khoản, số tiền, thời hạn nộp, mã thông báo; trạng thái miễn giảm nếu có |

**Giao thức và xác thực:** `[CẦN CHỐT]` Chưa có tài liệu API. Cần biết: sàn gửi tờ khai điện tử hay chỉ gửi dữ liệu để cơ quan thuế tự tính; thời gian phản hồi cam kết; có kênh bất đồng bộ (gửi rồi nhận kết quả sau) hay không. Ai trả lời: Chi cục Thuế, qua Sở Nông nghiệp và Môi trường.

**Thiết kế bắt buộc do đầu nối đang chậm:** gọi `tax` phải là tác vụ **bất đồng bộ** qua hàng đợi, không gọi đồng bộ trong vòng đời một yêu cầu HTTP của công dân. Màn hình thanh toán hiển thị trạng thái "đang chờ cơ quan thuế xác định nghĩa vụ" chứ không treo chờ. Hạn xử lý hồ sơ không đếm thời gian chờ ngoài hệ thống — cách tính dừng đồng hồ xem [nghiệp vụ](01-nghiep-vu.md).

Về khai giá thấp: giá khai thấp hơn bảng giá quá 10% thì sàn gắn cờ rủi ro và chuyển cảnh báo kèm hồ sơ sang cơ quan thuế. Sàn không tự ấn định lại giá tính thuế.

## 5.7. `notary` — Tổ chức công chứng

**Hệ thống đối tác:** hệ thống liên thông của các tổ chức công chứng trên địa bàn (phòng công chứng, văn phòng công chứng). **Cơ quan chủ quản:** Sở Tư pháp.

**Trạng thái:** đã kết nối, ổn định, độ trễ đo được 350 ms.

**Mục đích tích hợp:** liên thông bước 6 (công chứng hợp đồng). Sàn chuyển hồ sơ đã xác thực sang tổ chức công chứng, nhận lại hợp đồng đã công chứng để chuyển sang bước 7 (đăng bộ).

**Dữ liệu đi hai chiều:**

| Chiều | Nội dung |
|---|---|
| sàn → công chứng | Mã hồ sơ, dữ liệu thửa đất và Giấy chứng nhận, hai bên giao dịch, giá, kết quả kiểm 4 điều kiện Điều 55, trạng thái ngăn chặn tại thời điểm chuyển, văn bản uỷ quyền nếu có |
| công chứng → sàn | Số hợp đồng công chứng, ngày công chứng, tổ chức công chứng, tệp hợp đồng có chữ ký số, kết quả (đã công chứng / từ chối công chứng kèm lý do) |

**Giao thức và xác thực:** `[CẦN CHỐT]` Chưa có tài liệu API. Cần biết: liên thông qua một hệ thống công chứng tập trung của Sở Tư pháp hay qua từng tổ chức công chứng; danh sách tổ chức được kết nối; định dạng và tiêu chuẩn chữ ký số trên tệp hợp đồng (PAdES, XAdES hay CAdES); cách kiểm tra chuỗi chứng thư và dấu thời gian. Ai trả lời: Sở Tư pháp TP Cần Thơ.

**Điểm kiểm soát bắt buộc trước khi chuyển sang công chứng:** kiểm lại tình trạng ngăn chặn của thửa đất ngay trước khi gửi (xem mục 5.12 về rủi ro Toà án).

### 5.7a Hợp đồng nội bộ của bốn đầu nối tài chính, thuế, công chứng (đề xuất của tài liệu, task T3.C1)

Không phải bản chốt; dựng theo bộ chuyển đổi đã hợp nhất ở T3.1 và cổng của `transaction-service` ở T3.2. Đặc tả thật của từng đối tác vẫn chờ `CC-15`, `CC-16`, `CC-17`, `CC-18`; đổi sang API thật chỉ sửa bộ chuyển đổi, không sửa hợp đồng dưới đây.

| Đầu nối | gRPC (`integration-gateway`, `contracts/proto/gddd/integrationgateway/v1/`) | Kết quả về `transaction-service` |
|---|---|---|
| `payment_gateway` | `PaymentGatewayService.CreatePaymentRequest`, `GetPaymentRequest` | Webhook → sự kiện `payment.gateway_result_received` (tạm tin, `QT-F8`) |
| `treasury` | `TreasuryService.ListStatementEntries` (đối soát 06:00, 18:00 và chạy tay), `RequestDisbursement`, `GetDisbursement`, `OpenHoldingAccount`, `GetHoldingAccount` (chỉ dùng nếu `CC-15` chọn mỗi hồ sơ một tài khoản), `QueueTreasuryRefMismatch`, `CloseTreasuryRefMismatch` (hàng đợi `e_treasury_ref`, `BR-046`) | Webhook biến động (nếu có) → `treasury.statement_entry_received` |
| `tax` | `TaxService.SubmitTaxDeclaration`, `GetTaxDeclaration`, `ConfirmTaxPayment` | Tác vụ `tax_obligation` thăm dò bảng `tax_declaration_tracking` (`land_parcel` V013) → `tax.notice_received` |
| `notary` | `NotaryService.SubmitNotaryDossier`, `GetNotaryDossier` | Webhook → `notary.result_received` |

Lỗi gRPC theo `contracts/proto/LOI.md` mục 7 (thêm nhóm `business` cho lời từ chối có chủ đích của đối tác, không thử lại). Không gửi số định danh hay họ tên các bên qua các RPC này: chỉ tham chiếu phía sàn (`case_party.id`); dữ liệu nhân thân đối tác cần và cách lấy chờ `CC-17`, `CC-18`. Sàn không có quyền rút tiền: `RequestDisbursement` chỉ là đề nghị, và không được gọi cho khoản cọc `disputed` (ràng buộc 5).

Bổ sung ở task T3.C2 (đề xuất của tài liệu, từ báo cáo T3.1b, T3.4, T3.6; chỉ thêm trường, `buf breaking` sạch):

| Điểm | Nội dung |
|---|---|
| `SubmitTaxDeclarationRequest.case_id` | Trường 8, `id` hồ sơ. Thay metadata gRPC `x-gddd-case-id` mà T3.1b dùng tạm (`T3.1b-TAX-CASE-ID`); `integration-gateway` đọc trường, bỏ đọc metadata. |
| `declared_price_vnd = 0` | Được phép với tặng cho và thừa kế không khai giá (`T3.4-TAX-ZERO-PRICE`). Cách khai với Chi cục Thuế khi không có giá: `CC-211`. Chuyển nhượng vẫn phải lớn hơn 0. |
| Kết quả kiểm Điều 55 gửi công chứng | `NotaryArticle55Result` (bốn khoản cộng kiểm bổ sung thứ năm, không gộp) mang giá trị của enum `verification_result` của `transaction`: `pass`, `fail`, `manual_check`. Giả lập T3.1 còn dùng `manual_review`: phải đổi sang `manual_check` ở `infra/mocks/` (task infra sau); `integration-gateway` bỏ ánh xạ `manual_review` khi giả lập đã đổi. |
| `channel_name` của cổng thanh toán | Chưa gửi sang cổng (chưa có đặc tả, `CC-16`); kênh thật lấy từ kết quả cổng trả về trong webhook. |
| IP nguồn của webhook | Gateway (Kong/APISIX) chặn theo danh sách IP cho phép của từng đối tác gửi webhook ([API](04-api.md) mục 1.9); dải thật của cổng thanh toán hỏi trong `CC-16` (mã cấu hình `T3.6-WEBHOOK-PAYMENT-CIDR`). Chữ ký vẫn kiểm ở `integration-gateway`. |
| `integration_call_log.result_code` | Danh mục ở [API](04-api.md) `QT-IL10`. |

Bổ sung ở task T3.C3 (đề xuất của tài liệu, từ báo cáo T3.7; yêu cầu với giả lập `infra/mocks/tax`, task infra làm sau):

| Điểm | Nội dung |
|---|---|
| `TaxNoticeItem.payer_role` theo hình thức | Giả lập thuế hiện trả `transferor`, `transferee` cho mọi hình thức, nên `fee_item.payer_role` của tặng cho, thừa kế bị trigger của `transaction` V009 chặn (vai phải trùng `case_party.role` của bên nộp, [mô hình dữ liệu](03-mo-hinh-du-lieu.md) bảng `fee_item`). Giả lập phải trả theo `case_type` của tờ khai: `transfer` — thuế thu nhập cá nhân `transferor`, lệ phí trước bạ `transferee` (như cũ); `gift` — cả hai khoản `donee` (người nhận quà tặng là bất động sản chịu thuế thu nhập cá nhân và lệ phí trước bạ; miễn theo quan hệ do cơ quan thuế xét, giả lập ghi `waive_reason` khi muốn thử nhánh miễn); `inheritance` — cả hai khoản `heir`. `mortgage`, `lease` không có tờ khai thuế (`QT-F14`). Đây là cách giả lập chọn vai để kiểm luồng, **không** phải quy tắc sàn tự định bên nộp: hệ thống thật lấy bên nộp từ thông báo của Chi cục Thuế (`CC-17`). |
| Nhiều người thừa kế | `TaxNoticeItem` chỉ mang vai, không mang tham chiếu bên. `transaction-service` gán `payer_party_id` của khoản vai `heir` cho dòng `heir` của người lập hồ sơ (cùng mặc định `BR-090` "Ai nộp"); chia theo phần nhận chờ `CC-210`. Vai trên thông báo không có dòng `case_party` tương ứng thì không ghi khoản, ghi lịch sử nội bộ và để cán bộ xử lý (không đoán bên nộp). |

Bổ sung ở task T3.C4 (đề xuất của tài liệu, từ báo cáo V3 lỗi L3; chỉ đổi cách `transaction-service` ghi khoản, không đổi `.proto` hay schema sự kiện):

| Điểm | Nội dung |
|---|---|
| Khoản 0 đồng trên thông báo | `TaxNoticeItem.amount_vnd = 0` không kèm `waive_reason` vẫn hợp lệ (cơ quan thuế xác định số 0). `transaction-service` ghi khoản đó `waived` với lý do "Số phải nộp 0 đồng theo thông báo của cơ quan thuế số <`tax_notice_no`>" ([API](04-api.md) `QT-F27`, [nghiệp vụ](01-nghiep-vu.md) `BR-092`). `TaxNotice.exemption` (căn cứ miễn giảm chung) không có trong sự kiện `tax.notice_received` nên không dùng làm lý do; căn cứ miễn của từng khoản đi ở `waive_reason` của khoản. |
| Giả lập `infra/mocks/tax` | Nên trả `waive_reason` cho khoản miễn (tặng cho, thừa kế giữa người thân) thay vì 0 đồng trơn, và vẫn giữ một kịch bản 0 đồng không lý do để thử nhánh mặc định. Giả lập tính trên `max(declared, reference)` nên ra 0 khi thửa chưa có giá tham chiếu; đó là dữ liệu giả lập, không phải quy tắc. |

## 5.8. Hai đầu nối chưa kết nối

### `court` — Toà án nhân dân

**Trạng thái:** chưa kết nối. Văn bản ngăn chặn và bản án đang được **nhập tay** từ văn bản giấy. Hiện có 48 văn bản nguồn Toà án nhập thủ công, so với 142 văn bản từ Thi hành án dân sự (tự động qua trục liên thông), 908 văn bản đăng ký thế chấp (tự động từ iLIS) và 186 văn bản lớp quy hoạch (tự động từ CSDL quy hoạch).

**Mục đích tích hợp khi nối được:** nhận quyết định áp dụng biện pháp khẩn cấp tạm thời, quyết định thụ lý vụ án tranh chấp đất đai, bản án và quyết định có hiệu lực. Ba trong bốn điều kiện tại Điều 55 phụ thuộc nguồn này: không có tranh chấp đang được thụ lý (khoản 2), không bị kê biên hoặc áp dụng biện pháp khác để bảo đảm thi hành án (khoản 3), và hạn chế quyền theo bản án (khoản 4).

**Dữ liệu đi hai chiều (dự kiến):** Toà án → sàn: số văn bản, loại văn bản, toà ban hành, thửa đất hoặc chủ thể bị áp dụng, hiệu lực từ/đến, nội dung hạn chế. Sàn → Toà án: không ghi.

**Giao thức:** `[CẦN CHỐT]` Chưa có đường kết nối, chưa có tài liệu. Cần: Toà án nhân dân xác nhận có kênh trao đổi điện tử cho văn bản ngăn chặn hay không, và nếu có thì qua trục nào. Ai trả lời: Toà án nhân dân TP Cần Thơ và Toà án nhân dân cấp cao, với sự đề nghị của UBND TP Cần Thơ. Đây là rủi ro lớn nhất của hệ thống — phân tích và biện pháp giảm thiểu ở mục 5.12.

### `business_registry` — CSDL quốc gia về doanh nghiệp

**Trạng thái:** chưa kết nối. Việc xác thực tổ chức tham gia giao dịch hiện phải kiểm tra thủ công giấy đăng ký kinh doanh.

**Mục đích tích hợp khi nối được:** xác thực tư cách pháp nhân của tổ chức mua hoặc bán quyền sử dụng đất: mã số doanh nghiệp, tên, trạng thái hoạt động, người đại diện theo pháp luật, ngành nghề nếu cần.

**Dữ liệu đi hai chiều (dự kiến):** CSDL doanh nghiệp → sàn: thông tin doanh nghiệp theo mã số doanh nghiệp. Sàn → CSDL doanh nghiệp: không ghi.

**Giao thức:** `[CẦN CHỐT]` Chưa có tài liệu API và chưa có văn bản cho phép kết nối. Ai trả lời: Cục Quản lý đăng ký kinh doanh (Bộ Tài chính). Lưu ý nghiệp vụ liên quan: Nghị định 69/2024/NĐ-CP bắt buộc định danh điện tử với tổ chức từ 01/7/2025, nên người đại diện tổ chức vẫn đăng nhập bằng VNeID; `business_registry` chỉ bù phần thông tin pháp nhân mà VNeID không có.

**Biện pháp trong lúc chưa nối:** cán bộ tiếp nhận kiểm tra giấy đăng ký kinh doanh bản điện tử do tổ chức nộp, ghi kết quả kiểm tra vào hồ sơ kèm người kiểm tra, và đánh dấu nguồn dữ liệu là `manual_entry` để sau này đối chiếu lại khi đầu nối hoạt động.

## 5.9. Phân loại lỗi, số lần thử lại và điều kiện đưa vào hàng đợi

Mọi đầu nối dùng chung bảng phân loại sau. Đây là phân loại ở tầng adapter để quyết định có thử lại hay không; lược đồ chuẩn không có cột cho nó. Chỉ nhóm `data_conflict` được ghi thành bản ghi `sync_error_queue`, với `error_code` lấy từ enum `sync_error_code`; bốn nhóm lỗi kỹ thuật chỉ đi vào cảnh báo của quản trị hệ thống. Các nhóm phân loại:

| Nhóm lỗi | Nguyên nhân điển hình | Có retry | Chính sách thử lại (đề xuất) | Sau khi hết lần thử |
|---|---|---|---|---|
| `transport` | Timeout, mất kết nối, HTTP 5xx, lỗi DNS | Có | 5 lần, giãn cách tăng dần: 30 giây, 2 phút, 8 phút, 30 phút, 2 giờ, kèm nhiễu ngẫu nhiên (jitter) 0–20% | Chuyển `integration_endpoint` sang `degraded` kèm cảnh báo mức cao cho quản trị hệ thống (enum không có giá trị `failing`). Không đưa vào hàng đợi cán bộ nghiệp vụ |
| `rate_limit` | HTTP 429, đối tác giới hạn tần suất | Có | 5 lần, giãn cách theo header `Retry-After` nếu đối tác trả về, mặc định 5 phút, 15 phút, 30 phút, 1 giờ, 2 giờ | Hoãn tác vụ sang chu kỳ đồng bộ sau, cảnh báo quản trị hệ thống |
| `auth` | HTTP 401, 403, chứng thư hết hạn, khoá bị thu hồi | Không | Không thử lại (thử lại chỉ làm đối tác khoá tài khoản) | Cảnh báo ngay cho quản trị hệ thống, mức `critical` |
| `contract` | Sai lược đồ dữ liệu, trường bắt buộc thiếu, đối tác đổi phiên bản API | Không | Không thử lại | Cảnh báo quản trị hệ thống và dừng `sync_job` liên quan để tránh ghi dữ liệu sai hàng loạt |
| `data_conflict` | Lệch dữ liệu giữa sàn và nguồn gốc, không xác định được đơn vị hành chính, tiền nộp không khớp mã hồ sơ | Không | Không thử lại. Thử lại không giải quyết được vì dữ liệu hai bên thực sự khác nhau | **Đưa vào `sync_error_queue` chờ cán bộ quyết định**, trạng thái `open` |
| `not_connected` | Đầu nối chưa có (Toà án, CSDL doanh nghiệp) | Không áp dụng | Không | Nghiệp vụ chuyển sang luồng nhập tay, xem mục 5.8 và 5.12 |

Nguyên tắc tách biệt: hàng đợi lỗi hiển thị cho cán bộ nghiệp vụ **chỉ chứa** lỗi `data_conflict`. Lỗi kỹ thuật (`transport`, `rate_limit`, `auth`, `contract`) đi vào kênh cảnh báo của quản trị hệ thống. Cán bộ địa chính không phải xem lỗi timeout.

`[CẦN CHỐT]` Số lần thử lại và giãn cách trên là đề xuất theo thông lệ, chưa đối chiếu giới hạn tần suất của từng đối tác. Phải điều chỉnh sau khi có tài liệu API. Ai trả lời: từng đơn vị đối tác, trong thoả thuận kết nối.

## 5.10. Hàng đợi lỗi đồng bộ

Hàng đợi lỗi chứa bản ghi không tự đồng bộ được, cần cán bộ địa chính quyết định cách xử lý. **Hệ thống không tự ghi đè dữ liệu gốc.** Bốn loại lỗi đã thiết kế:

### `e_mismatch_owner` — Lệch tên chủ sử dụng

**Đầu nối:** `ilis`. Thực tế hiện có 11 bản ghi, phát sinh lần đầu 02/12/2026.

**Nguyên nhân:** tên chủ sử dụng trên sàn khác với hồ sơ địa chính, nghi do thay đổi sau thừa kế chưa được cập nhật vào iLIS. Nguyên nhân khác có thể gặp: trùng tên khác số định danh, sai chính tả dấu tiếng Việt, đổi tên theo hộ tịch, hoặc chuyển nhượng trước đây chưa đăng bộ.

**Dữ liệu cần để quyết định:** bản ghi chủ sử dụng trên iLIS (họ tên, số định danh, năm sinh) đặt cạnh dữ liệu từ VNeID của người đang yêu cầu giao dịch; lịch sử biến động của thửa đất trên iLIS; văn bản thừa kế hoặc văn bản khai nhận di sản nếu có; Giấy chứng nhận đang giữ.

**Hành động cán bộ được phép:** (a) xác nhận là cùng một người, ghi căn cứ và mở lại giao dịch cho thửa đất; (b) xác nhận là người khác, giữ khoá giao dịch và yêu cầu công dân làm thủ tục đăng ký biến động trên iLIS trước; (c) yêu cầu công dân bổ sung giấy tờ (thời hạn 15 ngày); (d) chuyển cho cán bộ hoặc chi nhánh khác nếu không thuộc địa bàn. Cán bộ **không được** sửa tên chủ sử dụng trong dữ liệu gốc từ sàn.

**Hệ quả lên hồ sơ đang mở:** mọi hồ sơ đang mở trên thửa đất bị **tạm dừng**, đồng hồ thời hạn xử lý dừng đếm. Nếu hồ sơ đã sang bước 5 (đặt cọc), tiền giữ nguyên tại Kho bạc, kể cả khi kết luận là người khác; hệ thống không tự hoàn trả (quyết định của người điều hành dự án ngày 10/12/2026, [kế hoạch thực thi](13-ke-hoach-thuc-thi.md) mục 13.2 mã `QD-COC-01`). Xử lý tiền cọc sau đó theo `CC-121`, `CC-30` `[CẦN CHỐT]`.

### `e_area_diff` — Lệch diện tích quá 0,5%

**Đầu nối:** `ilis`. Thực tế hiện có 7 bản ghi, phát sinh lần đầu 28/11/2026.

**Nguyên nhân:** diện tích lệch quá 0,5% giữa trích lục bản đồ và Giấy chứng nhận. Thường do đo đạc lại sau khi có bản đồ địa chính mới, hoặc Giấy chứng nhận cấp theo số liệu đo cũ.

**Dữ liệu cần để quyết định:** diện tích trên Giấy chứng nhận; diện tích theo trích lục bản đồ hiện hành; diện tích tính từ hình học thửa; ngày đo đạc của từng nguồn; biên bản đo đạc nếu có; diện tích các thửa liền kề để loại trừ khả năng sai ranh.

**Hành động cán bộ được phép:** (a) ghi nhận lệch trong giới hạn sai số đo đạc, chấp nhận giá trị trên Giấy chứng nhận làm cơ sở giao dịch, ghi rõ căn cứ; (b) kết luận cần đo đạc lại, giữ khoá giao dịch và chuyển sang thủ tục chỉnh lý; (c) yêu cầu bổ sung trích lục mới. Cán bộ **không được** ghi diện tích mới vào dữ liệu gốc từ sàn.

**Hệ quả lên hồ sơ đang mở:** thửa đất bị tạm khoá giao dịch. Nếu hồ sơ đã có giá khai theo đơn giá trên mét vuông, lệch diện tích làm thay đổi giá trị giao dịch và nghĩa vụ tài chính, nên hồ sơ phải quay lại bước xác thực pháp lý sau khi chốt diện tích, không đi tiếp sang công chứng.

`[CẦN CHỐT]` Ngưỡng 0,5% là ngưỡng gắn cờ do thiết kế đặt ra. Sai số đo đạc cho phép theo quy định kỹ thuật đo đạc địa chính phụ thuộc tỷ lệ bản đồ và loại đất, nên ngưỡng một con số duy nhất có thể không đúng. Ai trả lời: Văn phòng Đăng ký đất đai TP Cần Thơ, phòng kỹ thuật đo đạc.

### `e_addr_unresolved` — Địa chỉ cũ không xác định được phường, xã mới

**Đầu nối:** `ilis`. Thực tế hiện có 5 bản ghi, phát sinh lần đầu 15/11/2026.

**Nguyên nhân:** địa chỉ cũ trên Giấy chứng nhận tách vào nhiều đơn vị hành chính mới sau sắp xếp theo Nghị quyết 1668/NQ-UBTVQH15 (hiệu lực 01/7/2025, **bỏ cấp huyện**, còn 103 đơn vị hành chính cấp xã gồm 31 phường và 72 xã), nên hệ thống không tự xác định được phường, xã hiện nay của thửa đất.

**Dữ liệu cần để quyết định:** địa chỉ nguyên văn trên Giấy chứng nhận; danh mục hành chính phiên bản trước 01/7/2025 và phiên bản hiện hành; bản đồ chuyển đổi địa chỉ; hình học thửa đất đặt trên ranh giới hành chính mới; danh sách các đơn vị hành chính mới mà địa chỉ cũ có thể thuộc về.

**Hành động cán bộ được phép:** (a) chọn đơn vị hành chính hiện hành cho thửa đất, căn cứ vị trí hình học; (b) nếu không có hình học, yêu cầu trích lục bản đồ; (c) ghi bổ sung vào bản đồ chuyển đổi địa chỉ để các thửa tương tự sau này tự giải quyết được. Không được sửa địa chỉ in trên Giấy chứng nhận; sàn lưu địa chỉ theo phiên bản để tra được địa chỉ cũ.

**Hệ quả lên hồ sơ đang mở:** chưa xác định được phường, xã thì chưa xác định được chi nhánh Văn phòng Đăng ký đất đai phụ trách, nên quy tắc tự phân công cán bộ theo địa bàn không chạy được. Hồ sơ nằm ở trạng thái chờ phân công, đồng hồ thời hạn dừng đếm, và phải có cán bộ Văn phòng Đăng ký đất đai thành phố xử lý thủ công.

### `e_treasury_ref` — Tiền nộp Kho bạc ghi sai nội dung chuyển khoản

**Đầu nối:** `treasury`. Thực tế hiện có 4 bản ghi, phát sinh lần đầu 06/12/2026. Theo màn hình Tài chính và đặt cọc: 3 trường hợp người nộp ghi sai nội dung chuyển khoản nên không khớp được mã hồ sơ, 1 trường hợp số tiền thiếu 50.000 đồng.

**Nguyên nhân:** người nộp tự chuyển khoản và ghi nội dung không đúng mã hồ sơ, hoặc số tiền nộp lệch so với khoản phải thu.

**Dữ liệu cần để quyết định:** dòng sao kê Kho bạc (số tiền, thời điểm, nội dung chuyển khoản, người nộp); danh sách khoản phải thu đang chờ cùng số tiền hoặc gần đúng số tiền; hồ sơ của người nộp theo số định danh; chênh lệch số tiền.

**Hành động cán bộ được phép:** (a) gán thủ công dòng sao kê vào một khoản phải thu cụ thể, ghi căn cứ gán; (b) với trường hợp thiếu tiền, yêu cầu công dân nộp bổ sung phần chênh lệch, giữ khoản thu ở trạng thái `partially_paid`; (c) với trường hợp nộp thừa hoặc không xác định được chủ, lập đề nghị hoàn trả về Kho bạc. Cán bộ **không được** tự đánh dấu khoản thu là đã thu khi chưa có dòng sao kê đối ứng.

**Hệ quả lên hồ sơ đang mở:** hồ sơ chưa có khoản thu đối soát được thì không đi tiếp sang bước sau; với tiền đặt cọc, mốc 30 ngày giữ cọc tính từ thời điểm tiền thực vào tài khoản Kho bạc theo sao kê, không tính từ thời điểm công dân bấm thanh toán.

### Vòng đời một bản ghi hàng đợi lỗi

```mermaid
stateDiagram-v2
    [*] --> detected: sync_job phát hiện data_conflict
    detected --> pending_officer: ghi sync_error_queue, tạm khoá thửa đất
    pending_officer --> under_review: cán bộ nhận xử lý
    under_review --> pending_officer: chuyển cán bộ khác
    under_review --> waiting_citizen: yêu cầu công dân bổ sung (15 ngày)
    waiting_citizen --> under_review: công dân đã bổ sung
    waiting_citizen --> rejected: quá 15 ngày không phản hồi
    under_review --> resolved_accept: xác nhận dữ liệu sàn đúng, mở lại giao dịch
    under_review --> resolved_source: chấp nhận dữ liệu nguồn gốc, hồ sơ quay lại bước xác thực
    under_review --> escalated: chuyển lãnh đạo đơn vị
    escalated --> resolved_accept
    escalated --> resolved_source
    resolved_accept --> [*]
    resolved_source --> [*]
    rejected --> [*]
```

Mọi chuyển trạng thái ghi nhật ký kiểm toán kèm người quyết định và căn cứ. Xem [phân quyền](06-phan-quyen.md) để biết vai trò nào được thực hiện hành động nào.

**Lệch tái phát sau khi đã đóng** (đề xuất của tài liệu, task T2.C7, `[CẦN CHỐT]` `CC-186`): một đối tượng có nhiều nhất một bản ghi đang mở. Đợt đồng bộ sau còn thấy lệch khi bản ghi cũ đã đóng thì mở bản ghi mới và khoá lại thửa đất, trừ khi quyết định đóng gần nhất là giữ theo sàn (`confirm_platform`) hoặc bỏ qua có lý do (`ignored`) và giá trị hai bên không đổi so với lúc quyết định; khi đó chỉ ghi nhận thêm một lần gặp trên bản ghi đã đóng. Quy tắc đầy đủ ở [mô hình dữ liệu](03-mo-hinh-du-lieu.md) mục 10.5 và [API](04-api.md) `QT-I10`.

## 5.11. Nguyên tắc xử lý xung đột dữ liệu

Ba nguyên tắc sau là tuyên bố thiết kế, code phải thực thi được, không được diễn giải khác:

1. **Hồ sơ địa chính trên VNPT iLIS là nguồn dữ liệu gốc. Sàn không ghi đè.** Bảng dữ liệu thửa đất trên sàn là bản sao đọc (read model) của iLIS. Không có đường dẫn nào trong code cho phép cán bộ sửa trực tiếp giá trị đã đồng bộ từ iLIS. Cán bộ chỉ được ghi **phán quyết về sự lệch** (một bản ghi riêng trong `sync_error_queue` và nhật ký kiểm toán), không sửa giá trị gốc.
2. **Khi lệch dữ liệu, thửa đất bị tạm khoá giao dịch** cho đến khi cán bộ xác minh. Khoá đặt ở mức thửa đất (`land_parcel.trade_status = 'locked'` kèm lý do ở `trade_status_reason` và tham chiếu bản ghi lỗi qua `sync_error_queue.locked_parcel`), không ở mức hồ sơ, vì một thửa có thể liên quan nhiều hồ sơ. Khoá làm dừng việc tạo hồ sơ mới và tạm dừng hồ sơ đang mở.
3. **Mọi quyết định xử lý lỗi ghi vào nhật ký kiểm toán kèm người quyết định**, và ghi mốc lên **lớp sổ cái đang là primary của pha hiện tại** theo cơ chế ở mục 5.19 và [bảo mật](09-bao-mat.md). Không thể tắt tính năng ghi này, trên cả ba lớp.

Nguyên tắc bổ sung để code xử lý được trường hợp cụ thể:

4. **Thời điểm dữ liệu quyết định cách xử lý.** Mỗi bản ghi đồng bộ lưu `source_updated_at` (thời điểm đối tác cập nhật) và `synced_at` (thời điểm sàn lấy về). Khi so sánh, luôn so theo `source_updated_at`. Nếu đối tác không trả về trường này, ghi `[CẦN CHỐT]` trong adapter chứ không suy đoán. Với thửa đất, cột là `land_parcel.source_updated_at` (thêm ở task T2.C1, đề xuất của tài liệu), lấy từ `payload.source_updated_at` của `ilis.parcel_snapshot_synced`; ảnh dữ liệu có `source_updated_at` cũ hơn giá trị đang lưu thì không áp.
5. **Hết hiệu lực không tự gỡ chặn.** Văn bản ngăn chặn hết hiệu lực không làm thửa đất tự mở lại giao dịch; cán bộ phải xác nhận trước. Hiện có 46 văn bản hết hiệu lực trong 30 ngày tới cần rà soát.
6. **Văn bản ngăn chặn mới làm tạm dừng mọi hồ sơ đang mở liên quan**, tự động, không chờ cán bộ phát hiện.

## 5.12. Rủi ro đầu nối Toà án chưa kết nối

Đây là rủi ro lớn nhất của hệ thống, cần nói thẳng trong tài liệu để chủ đầu tư biết và quyết định.

**Bản chất rủi ro.** Điều kiện tại khoản 2 và khoản 3 Điều 55 (không có tranh chấp đang được cơ quan có thẩm quyền thụ lý; không bị kê biên hoặc áp dụng biện pháp khác để bảo đảm thi hành án) phụ thuộc vào văn bản của Toà án. Đầu nối Toà án chưa có, 48 văn bản nguồn này đang nhập tay từ bản giấy. Quyết định áp dụng biện pháp khẩn cấp tạm thời có hiệu lực ngay khi ban hành, nhưng đường đi của nó tới sàn là đường giấy, mất thời gian không kiểm soát được.

**Hệ quả xấu nhất có thể xảy ra.** Hồ sơ được xác thực đủ điều kiện ở bước 3 vào thời điểm T. Toà án ban hành quyết định ngăn chặn tại T+1. Văn bản giấy đến Văn phòng Đăng ký đất đai tại T+5. Trong khoảng T+1 đến T+5, hồ sơ có thể đã qua bước 4 (công bố), bước 5 (đặt cọc) và sang bước 6 (công chứng). Kết quả: hợp đồng được công chứng trên một thửa đất đang bị ngăn chặn, tiền cọc đã nộp, và việc xử lý sau đó rơi vào tranh chấp dân sự mà sàn không có thẩm quyền phán quyết. Hệ thống sẽ bị xem là nguyên nhân, dù nguyên nhân thật là thiếu đường kết nối.

Thời hạn các bước làm khoảng hở này rất dễ xảy ra: bước 3 có 3 ngày làm việc, bước 4 có 1 ngày làm việc, nên từ lúc xác thực đến lúc công bố chỉ cách nhau một ngày; từ công bố đến công chứng phụ thuộc hai bên, có thể chỉ vài ngày.

**Biện pháp giảm thiểu trong lúc chưa nối được đầu nối.** Những biện pháp sau phải được cài vào hệ thống, không phải khuyến nghị quy trình thủ công:

| Mã biện pháp | Nội dung | Vị trí trong luồng |
|---|---|---|
| `recheck_before_notary` | Kiểm lại toàn bộ bản ghi ngăn chặn của thửa đất **ngay trước khi gửi hồ sơ sang tổ chức công chứng**. Kết quả kiểm lại lưu thành bản ghi có thời điểm, hiển thị trên hồ sơ và gửi kèm sang tổ chức công chứng. Nếu có ngăn chặn mới, chặn bước 6 và tạm dừng hồ sơ. | Trước bước 6 |
| `recheck_before_registration` | Kiểm lại lần hai **ngay trước bước đăng bộ, sang tên**. Đây là chốt cuối trước khi phát sinh thay đổi trên hồ sơ địa chính. | Trước bước 7 |
| `manual_entry_two_person` | Nhập tay văn bản Toà án theo nguyên tắc hai người: cán bộ thứ nhất nhập, cán bộ thứ hai đối chiếu với bản giấy và xác nhận. Văn bản chỉ có hiệu lực chặn trên hệ thống sau xác nhận của người thứ hai. Cả hai người được ghi vào nhật ký kiểm toán. Bản scan văn bản giấy lưu kèm. | Màn hình Ngăn chặn và hạn chế quyền |
| `court_source_flag` | Mọi bản ghi ngăn chặn nguồn Toà án gắn `data_source = manual_entry` và hiển thị rõ "nhập tay từ văn bản giấy" trên giao diện cán bộ, để cán bộ biết dữ liệu này không có bảo đảm cập nhật theo thời gian thực. | Toàn hệ thống |
| `court_freshness_warning` | Trên màn hình xác thực pháp lý, cạnh khoản 2 và khoản 3 Điều 55, hiển thị thời điểm cập nhật gần nhất của dữ liệu nguồn Toà án. Nếu quá `[CẦN CHỐT: bao nhiêu ngày?]` thì gắn cảnh báo "dữ liệu Toà án có thể chưa cập nhật". | Bước 3 |
| `notary_disclaimer` | Hồ sơ gửi sang tổ chức công chứng kèm ghi chú: kết quả kiểm khoản 2 và khoản 3 Điều 55 dựa trên dữ liệu nhập tay, cập nhật lần cuối lúc nào. Tổ chức công chứng vẫn phải thực hiện nghĩa vụ kiểm tra của mình. | Bước 6 |
| `periodic_court_request` | Tác vụ định kỳ nhắc Văn phòng Đăng ký đất đai gửi văn bản đề nghị Toà án cung cấp danh sách vụ án và quyết định ngăn chặn liên quan đất đai trên địa bàn, chu kỳ `[CẦN CHỐT: tuần hay tháng?]`. Hệ thống theo dõi đã gửi, đã nhận. | Tác vụ định kỳ |

**Điều hệ thống không thể làm.** Không có biện pháp kỹ thuật nào loại bỏ được rủi ro này. Các biện pháp trên thu hẹp khoảng hở từ "toàn bộ thời gian từ bước 3 đến bước 7" xuống "khoảng thời gian giữa lần kiểm lại cuối cùng và thời điểm công chứng". Đóng hẳn khoảng hở chỉ có một cách: kết nối điện tử với Toà án nhân dân.

**Khuyến nghị.** Đưa việc đề nghị kết nối với Toà án nhân dân vào văn bản trình UBND TP Cần Thơ ngay từ giai đoạn đầu dự án, vì thủ tục liên ngành mất thời gian dài hơn thời gian phát triển phần mềm. Đồng thời ghi rõ trong Điều khoản sử dụng rằng kết quả đối chiếu của sàn không thay thế trách nhiệm kiểm tra của người đăng tin và của tổ chức công chứng, phù hợp với nội dung đã nêu tại Điều 3 và Điều 4 của Điều khoản sử dụng.

`[CẦN CHỐT]` Trong lúc chưa nối Toà án, có cần bổ sung một bước xác nhận bằng văn bản của Văn phòng Đăng ký đất đai về tình trạng ngăn chặn trước khi công chứng không? Ai trả lời: Sở Nông nghiệp và Môi trường cùng Sở Tư pháp. Việc này làm tăng thời gian xử lý nhưng chuyển một phần rủi ro pháp lý khỏi hệ thống.

## 5.13. Mô hình dữ liệu tích hợp (khái niệm)

Ba thực thể chính. Chi tiết trường, kiểu dữ liệu, chỉ mục và ràng buộc xem [mô hình dữ liệu](03-mo-hinh-du-lieu.md).

| Thực thể | Vai trò | Nội dung khái niệm |
|---|---|---|
| `integration_endpoint` | Danh mục đầu nối, một bản ghi cho mỗi đầu nối trong 8 đầu nối | Mã đầu nối, tên hệ thống đối tác, cơ quan chủ quản, trạng thái (`integration_status`), địa chỉ cơ sở theo môi trường, phương thức xác thực, ngưỡng cảnh báo độ trễ, thời điểm đồng bộ cuối, người phụ trách kỹ thuật phía đối tác |
| `sync_job` | Một lần chạy đồng bộ | Loại tác vụ (`job_type`), đầu nối, cách kích hoạt (`trigger_kind`: theo lịch / theo sự kiện / chạy thủ công), thời điểm bắt đầu và kết thúc, kết quả, số bản ghi đọc, số bản ghi cập nhật, số bản ghi lỗi, người kích hoạt nếu chạy thủ công, con trỏ đồng bộ (`cursor_from`, `cursor_to`) để lần sau lấy tiếp |
| `sync_error_queue` | Một bản ghi lỗi `data_conflict` chờ cán bộ | Mã lỗi (`error_code` thuộc enum `sync_error_code`: `e_mismatch_owner`, `e_area_diff`, `e_addr_unresolved`, `e_treasury_ref`, `e_cert_not_found`, `e_other`), đầu nối, `sync_job` phát sinh, đối tượng liên quan (thửa đất, hồ sơ, khoản thu), dữ liệu phía sàn và dữ liệu phía nguồn để cán bộ đối chiếu, trạng thái, cán bộ được phân công, hành động đã chọn, căn cứ, thời điểm phát sinh lần đầu và lần gần nhất, số bản ghi gộp nhóm |

Cần thêm hai bảng phục vụ vận hành, chi tiết cũng ở chương mô hình dữ liệu: `integration_call_log` (nhật ký gọi API, phục vụ nút "Nhật ký gọi API" trên màn hình Tích hợp hệ thống — lưu ý quy tắc không ghi dữ liệu cá nhân nguyên bản vào log, xem [bảo mật](09-bao-mat.md)) và `admin_unit_mapping` (bản đồ chuyển đổi địa chỉ cũ sang 103 phường, xã, phục vụ `e_addr_unresolved`).

Từ task T1.C5 có thêm `integration_webhook_receipt` (biên nhận webhook vào đã xác minh, tham chiếu duy nhất, nội dung đã che; [API](04-api.md) mục 4.1 QT-W2, QT-W4) và cột `sync_error_queue.ilis_parcel_id` (mã thửa phía iLIS, để lỗi của các thửa chưa có trên sàn không gộp làm một). Dữ liệu iLIS sang bản sao của `land-parcel-service` đi bằng sự kiện ilis.parcel_snapshot_synced (đề xuất, `contracts/events/`), **chỉ phát khi thửa đối chiếu không lệch** (task T2.C1, theo hiện thực T1.7b; thửa lệch chỉ vào hàng đợi lỗi, không tự hoà giải); diện tích trong sự kiện ghi vào `area_m2_cadastral`; chủ sử dụng trong sự kiện chỉ ở dạng băm có muối và dạng che; họ tên đầy đủ lấy qua gRPC `IlisService`. Lỗi lệch dữ liệu: `integration-gateway` phát sync.error_queued, `land-parcel-service` khoá thửa và phát `parcel.locked`, `integration-gateway` đánh dấu `locked_parcel` (nguyên tắc 2 mục 5.11).

Thao tác "Chạy đồng bộ thủ công" trên màn hình Tích hợp hệ thống tạo một `sync_job` với `trigger_kind = manual` và `triggered_by` là người bấm; đây là thao tác phải ghi nhật ký kiểm toán.

## 5.14. Môi trường thử nghiệm và cách giả lập đối tác

Vấn đề thực tế: phần lớn 8 đối tác chưa chắc có môi trường thử nghiệm (sandbox) cho sàn, và không thể phát triển bằng cách gọi vào hệ thống thật.

**Khuyến nghị: hai lớp.**

Lớp 1 — **giả lập (mock) do đội tự viết**, dùng cho phát triển hằng ngày và kiểm thử tự động. Mỗi đầu nối có một dịch vụ giả lập chạy trong môi trường phát triển, trả về dữ liệu theo đúng lược đồ đã thống nhất, có thể cấu hình để trả lỗi (timeout, 500, 401, dữ liệu lệch) nhằm kiểm thử đường xử lý lỗi ở mục 5.9. Dịch vụ giả lập phải:
- Dùng **bộ dữ liệu giả lập**, không dùng dữ liệu địa chính thật và không dùng dữ liệu dân cư thật. Xem [kế hoạch](11-ke-hoach.md) mục chiến lược kiểm thử.
- Sinh được đủ bốn loại lỗi hàng đợi để kiểm thử giao diện và quyền của cán bộ.
- Có bộ dữ liệu bao gồm địa chỉ cũ trước 01/7/2025 tách vào nhiều phường, xã mới, để kiểm thử `e_addr_unresolved`.

Lớp 2 — **môi trường thử nghiệm của đối tác**, dùng cho kiểm thử tích hợp trước khi nghiệm thu từng đầu nối. Phải xin trong văn bản đề nghị kết nối, cùng lúc với xin tài liệu API, chứ không xin sau.

**Mức ưu tiên có môi trường thử nghiệm thật:** `vneid` và `payment_gateway` cao nhất, vì liên quan đăng nhập và dòng tiền, giả lập không đủ để tin. `treasury` cao vì có dòng tiền. `ilis` cao vì là nguồn dữ liệu gốc. `tax` và `notary` trung bình. `court` và `business_registry` chưa đặt ra vì chưa có đầu nối.

Với năm tích hợp kỹ thuật ở mục 5.15 đến 5.19, mức ưu tiên khác: **TSA và ký số PKI cao nhất** vì không có chúng thì không có hành động nghiệp vụ nào ký được, nên phải có chứng thư và tài khoản TSA của môi trường kiểm thử ngay từ đầu; **Besu testnet** tự dựng được nên không phụ thuộc đối tác; **eKYC qua thẻ chip** cần thiết bị đọc thật nên không giả lập đủ; **Debezium và Kafka** tự dựng hoàn toàn.

## 5.15. CDC: Debezium sang Kafka

**Mục đích.** Đưa thay đổi dữ liệu từ PostgreSQL (OLTP) sang Kafka để các thành phần khác tiêu thụ, mà **không** bắt service nghiệp vụ phải ghi hai nơi. Bên tiêu thụ CDC là ETL nạp vào Data Lake rồi ClickHouse phục vụ báo cáo và thống kê. `blockchain-service` và `notification-service` **không** lấy việc từ CDC: hai service này nhận sự kiện nghiệp vụ do service nguồn phát qua `outbox_event` lên topic `gddd.domain.*` (xem đoạn "Quan hệ với sự kiện nghiệp vụ" cuối mục), vì sự kiện nghiệp vụ mang người quyết định và căn cứ, còn dòng thay đổi dữ liệu thì không.

**Cơ chế.** Debezium đọc **WAL logic** của PostgreSQL qua slot nhân bản logic, không đọc bảng, không gắn trigger, nên không thêm tải ghi lên đường nghiệp vụ. Mỗi bảng được theo dõi ứng với một topic Kafka.

| Nội dung | Quy tắc |
|---|---|
| Plugin giải mã | `pgoutput` (có sẵn trong PostgreSQL, không cần cài thêm) |
| Mức `REPLICA IDENTITY` | `FULL` với bảng cần biết giá trị **trước** khi sửa (`land_parcel`, `transaction_case`, `system_setting`); `DEFAULT` với các bảng còn lại |
| Đặt tên topic | `gddd.<schema>.<table>`, ví dụ `gddd.shared.transaction_case`. Tiền tố `gddd.domain.` dành riêng cho sự kiện nghiệp vụ, không có schema nào tên `domain` |
| Định dạng thông điệp | JSON kèm lược đồ, hoặc Avro qua Schema Registry. `[CẦN CHỐT]` chọn JSON hay Avro — Avro chặt lược đồ hơn nhưng thêm một thành phần phải vận hành. Ai trả lời: kiến trúc trưởng dự án Hiện trạng (task T4.1, ghi ở task T4.C2 phần D): `infra/etl/debezium` dùng JSON (`JsonConverter`) làm mặc định tới khi chốt. |
| Thứ tự | Bảo đảm trong một phân vùng. Khoá phân vùng là khoá chính của bảng, nên mọi thay đổi của **cùng một bản ghi** luôn đúng thứ tự. Không có bảo đảm thứ tự giữa hai bảng khác nhau |
| Ngữ nghĩa phân phát | **At-least-once**. Mọi bên tiêu thụ phải idempotent theo cặp (`table`, `pk`, `lsn`) |

Bốn quy tắc bắt buộc, vì CDC đọc thẳng dữ liệu gốc nên sai một chỗ là lộ dữ liệu hoặc mất dữ liệu:

| Mã | Quy tắc |
|---|---|
| `cdc_no_pii_topics` | **Không theo dõi** bảng chứa dữ liệu nhân thân nguyên bản bằng CDC: `citizen`, `case_party` và mọi bảng có số định danh. Dữ liệu các bảng này đi sang ClickHouse qua ETL đã khử định danh, không qua Kafka. Lý do: topic Kafka lưu lại theo thời hạn giữ và được nhiều bên đọc, nên đưa số định danh vào topic là nhân bản dữ liệu cá nhân ra ngoài phạm vi mục đích đã khai báo theo NĐ 13/2023. |
| `cdc_audit_read_only` | `audit_log` và `blockchain_anchor` theo dõi được nhưng **chỉ chiều đọc**: không có đường nào từ Kafka ghi trở lại hai bảng này. Trigger cơ sở dữ liệu đã chặn `UPDATE` và `DELETE`; quy tắc này chặn thêm ở tầng kiến trúc. |
| `cdc_slot_monitoring` | Slot nhân bản logic không được tiêu thụ sẽ làm WAL dồn lại và **làm đầy ổ đĩa máy chủ cơ sở dữ liệu**. Bắt buộc giám sát độ trễ slot — so vị trí WAL đã được slot xác nhận với vị trí WAL hiện tại của máy chủ, đọc từ khung nhìn hệ thống của PostgreSQL về slot nhân bản — với ngưỡng cảnh báo `[CẦN CHỐT: bao nhiêu byte hoặc bao nhiêu phút?]`. Ai trả lời: đơn vị vận hành hạ tầng, căn cứ dung lượng ổ đĩa thực tế. Đây là rủi ro làm sập cơ sở dữ liệu, không phải một chỉ số để theo dõi cho biết. |
| `cdc_not_a_source` | Kafka **không** là nguồn dữ liệu gốc của bất kỳ thứ gì. Mất topic thì khởi tạo lại từ snapshot của PostgreSQL. Không có nghiệp vụ nào chỉ tồn tại trong Kafka. |

**Quan hệ với sự kiện nghiệp vụ và RabbitMQ.** Theo bản chốt (bản Technical Design, [kiến trúc](02-kien-truc.md) `ADR-006`), Kafka mang **cả** dòng thay đổi dữ liệu từ CDC **và** sự kiện nghiệp vụ giữa các service; RabbitMQ chỉ mang tác vụ nền và gửi thông báo. Bản trước của đoạn này ghi RabbitMQ chuyển sự kiện nghiệp vụ; đã sửa ở task T0.7. Hai luồng trên Kafka tách bạch (đề xuất của tài liệu, hợp đồng ở `contracts/events/`):

| Luồng | Ai ghi | Topic | Dùng cho |
|---|---|---|---|
| Dòng thay đổi dữ liệu | Debezium đọc WAL | `gddd.<schema>.<table>` | ETL sang Data Lake và ClickHouse. Không service nghiệp vụ nào ra quyết định dựa trên luồng này |
| Sự kiện nghiệp vụ | Service nguồn, qua `outbox_event` trong cùng giao dịch nghiệp vụ | `gddd.domain.<tiền tố>`, dead letter `gddd.domain.dlt.<service>` | Service khác phản ứng; `blockchain-service` ghi `audit_log` và mốc từ sự kiện kiểm toán audit.entry_recorded ([API](04-api.md) mục 4.2 QT-E5) |
| Tác vụ gửi thông báo | `notification-service` và service nguồn | RabbitMQ `gddd.tasks`, dead letter `gddd.dlx` | Gửi Zalo, SMS, Email, trong ứng dụng; thử lại theo từng thông điệp |

**Tài khoản và publication** (đề xuất, task T1.C5): Debezium đăng nhập bằng vai trò gddd_cdc (`REPLICATION`, `BYPASSRLS` vì câu đọc của lần chụp đầu chịu chính sách hàng; chỉ đọc), đọc publication gddd_cdc_publication do migration tạo sẵn. Danh sách bảng `[CẦN CHỐT]` ([việc cần chốt](12-viec-can-chot.md) `CC-125`); chi tiết ở `db/README.md`.

Task T4.C2 phần D (đề xuất của tài liệu, gom báo cáo T4.1): publication thêm `identity.registry_branch` (tên, địa chỉ, số điện thoại chi nhánh, dữ liệu tổ chức) và `land_parcel.sync_error_queue` chỉ với **danh sách cột** không có dữ liệu cá nhân (`common` V007; bỏ `error_message`, `platform_value`, `external_value`, `resolution_note` và cột định danh yêu cầu; quyền `SELECT` của `gddd_cdc` cũng cấp theo cột). `infra/etl/debezium/gddd-postgres.json` phải thêm hai bảng vào `table.include.list`. **Mật khẩu của `gddd_cdc`**: migration tạo vai trò `NOLOGIN`; ở máy phát triển `infra/etl/debezium/mo-dang-nhap-cdc.sh` mở đăng nhập từ biến môi trường, ở môi trường thật xem [phi chức năng](10-phi-chuc-nang.md) (bí mật trong kho bí mật, không trong migration hay Git).

Bảng `outbox_event` của mọi service **không** theo dõi bằng CDC: publisher của chính service đọc bảng đó và đẩy lên topic `gddd.domain.*`, nên theo dõi thêm bằng CDC là phát một sự kiện hai lần.

## 5.16. Ký số PKI qua tổ chức chứng thực được công nhận

**Căn cứ pháp lý.** **Nghị định 130/2018/NĐ-CP** quy định chi tiết thi hành Luật Giao dịch điện tử về chữ ký số và dịch vụ chứng thực chữ ký số. Chữ ký số của cán bộ và của tổ chức trên văn bản điện tử của sàn phải do **tổ chức cung cấp dịch vụ chứng thực chữ ký số công cộng được công nhận** cấp.

**Nhà cung cấp dự kiến:** VNPT-CA, Viettel-CA, BKAV-CA. Hệ thống **không** gắn chặt vào một nhà cung cấp: lớp ký số đặt sau một interface, chọn nhà cung cấp là cấu hình.

| Nội dung | Quy tắc |
|---|---|
| Đối tượng phải ký | Mọi quyết định duyệt, từ chối, sửa dữ liệu pháp lý; văn bản do cơ quan phát hành; dữ liệu trả về iLIS sau đăng bộ. Xem [phân quyền](06-phan-quyen.md) và [API](04-api.md) mục 1.5 mã `AUTH_SIGNATURE_REQUIRED` |
| Hình thức ký | `[CẦN CHỐT]` ký bằng USB token tại máy cán bộ, ký từ xa (remote signing) qua dịch vụ của nhà cung cấp, hay cả hai. Ký từ xa bỏ được việc phát và quản lý token vật lý cho hàng trăm cán bộ ở 28 chi nhánh, nhưng đưa khoá bí mật ra ngoài phạm vi quản lý của cơ quan. Ai trả lời: Sở Nông nghiệp và Môi trường cùng bộ phận an toàn thông tin. Mã `CC-169` (task T2.C3, gồm cả đường lấy `signature_id` cho thân `Signature` của API). **Đang áp đề xuất mặc định** (task T2.C11, câu hỏi vẫn mở): ký từ xa qua nhà cung cấp, `document-service` tạo yêu cầu ký và client thăm dò ([API](04-api.md) mục 3.6a); USB token là hướng thứ hai chưa làm, không bỏ |
| Định dạng chữ ký trên tệp | **PAdES** với tệp PDF (văn bản phát hành, biên nhận, thông báo); **XAdES** với dữ liệu XML trao đổi với hệ thống ngoài. Không dùng chữ ký nội tại riêng của sàn trên tệp phát hành ra ngoài |
| Kiểm chứng thư | Kiểm đủ: chuỗi chứng thư tới chứng thư gốc của nhà cung cấp, thời hạn hiệu lực, **trạng thái thu hồi qua OCSP** (có CRL làm phương án dự phòng khi OCSP không phản hồi), và mục đích sử dụng khoá |
| Lưu bằng chứng | Lưu **toàn bộ** chuỗi chứng thư, phản hồi OCSP và dấu thời gian cùng với chữ ký, không chỉ lưu giá trị chữ ký. Lý do: chứng thư hết hạn sau vài năm, nhưng văn bản phải kiểm chứng được sau nhiều năm |
| Ghi nhật ký | Mỗi lần ký ghi `audit_log` kèm `certificate_serial` và người ký; **không** ghi nội dung khoá, không ghi mã PIN |

**Đầu nối ký từ xa — đề xuất của tài liệu** (task T2.C3, theo hiện thực T2.5b; thêm yêu cầu ký có xác nhận của người ký ở task T2.C11; chưa phải bản chốt vì hình thức ký còn `CC-169`). Giả lập ở `infra/mocks/ca`; nhà cung cấp thật có API khác thì sửa bộ chuyển đổi của `document-service`, không sửa service gọi. `document-service` gọi thẳng đầu nối này, không qua `integration-gateway` (lý do ở [API](04-api.md) mục 3.6a).

| Phương thức | Đường dẫn ở đầu nối CA | Nội dung |
|---|---|---|
| POST | `/ca/v1/signatures` | Gửi mã băm (không gửi tệp) và định danh khoá của người ký; trả `signature_id`. |
| GET | `/ca/v1/signatures/{signature_id}` | Trả `{signature_id, key_id, hash_algorithm, hash, signature, certificate_pem, chain_pem, signed_at}` để `document-service` kiểm chữ ký, đối chiếu mã băm với bản băm dạng chuẩn của thao tác ([bảo mật](09-bao-mat.md) mục 9.4a) và lưu bằng chứng (chuỗi chứng thư, OCSP) theo bảng trên. Sai thì `403 AUTH_SIGNATURE_INVALID`. |
| POST | `/ca/v1/ocsp`, GET `/ca/v1/crl/{name}` | Kiểm trạng thái thu hồi; CRL là dự phòng khi OCSP không phản hồi. |
| POST | `/ca/v1/sign-requests` | Thêm ở task T2.C11. Gửi lời mời ký tới thiết bị người ký: `{signer_ref, hash_algorithm: "SHA-256", hash, display_text, expires_in_seconds}` (`hash` base64 của 32 byte; `signer_ref` là `provider_signer_ref` của cán bộ hoặc số định danh của công dân). Trả `201 {request_id, status: "pending", expires_at}`; không có tài khoản ký cho `signer_ref`: `404`. Khác `POST /ca/v1/signatures`: không ký ngay, chờ người ký xác nhận. |
| GET | `/ca/v1/sign-requests/{request_id}` | Thêm ở task T2.C11. `{request_id, status, signature_id, reason, expires_at}` với `status` thuộc `pending`, `signed`, `rejected`, `expired`; `signature_id` có khi `signed`, rồi lấy bản ghi chữ ký bằng `GET /ca/v1/signatures/{signature_id}`; `reason` có khi `rejected`, `expired` (danh mục dưới bảng); `expires_at` (thêm ở T2.C12, RFC 3339 UTC) là hạn nhà cung cấp giữ lời mời, `document-service` không đặt `signing_request.expires_at` muộn hơn giá trị này (`QT-SR5`). Không có yêu cầu: `404`. |
| POST | `/ca/v1/sign-requests/{request_id}/cancel` | Thêm ở task T2.C11, tuỳ chọn: huỷ lời mời đã quá hạn phía sàn. Phản hồi (bổ sung ở T2.C12): `200` cùng dạng với `GET` ở trên; lời mời còn chờ thành `expired`, `reason = cancelled_by_relying_party`; lời mời đã ở trạng thái cuối giữ nguyên (gọi lại không lỗi, idempotent); không có yêu cầu: `404`. Nhà cung cấp không hỗ trợ huỷ (`404`, `405` hoặc `501` cho đường dẫn này) thì `document-service` bỏ qua, yêu cầu phía sàn vẫn `expired`. |
| GET | `/ca/v1/signers/{signer_ref}` | Thêm ở task T2.C12 (ghi lại đường đã dùng ở T2.5g): tra chứng thư của một tài khoản ký trước khi khai (`QT-SB3`). Trả `{key_id, serial_number, subject, issuer, not_before, not_after, certificate_pem, chain_pem}`; `document-service` chỉ dùng `certificate_pem`, `chain_pem` rồi tự đọc số sê-ri, tổ chức cấp, chủ thể, hiệu lực từ chứng thư (không tin các trường chuỗi của phản hồi) và tự kiểm chuỗi, hiệu lực, mục đích dùng khoá, thu hồi. Không có tài khoản ký cho `signer_ref`: `404`. Chỉ dùng cho tài khoản ký của cán bộ (`provider_signer_ref`); không gọi với số định danh của công dân. Giả lập `infra/mocks/ca` (đường dẫn dựng ở T2.20, đối chiếu lại ở task T2.C13 theo `infra/mocks/ca/signrequests.go` `getSigner`): cùng Bearer như `POST /ca/v1/signatures`, thiếu hoặc sai thì `401`; `200` trả đúng tám trường trên, `key_id` là chính `signer_ref` đã gửi, `serial_number` hệ 16, `subject`, `issuer` dạng RFC 4514, `not_before`, `not_after` RFC 3339 UTC, `chain_pem` là **mảng** PEM gồm chứng thư người ký rồi chứng thư CA phát hành nó (không kèm CA gốc); không có tài khoản ký (hoặc kịch bản `sign_no_account`): `404` vỏ lỗi `{error: {code: "signer_not_found", message, simulated: true}}`; kịch bản `signing_down`: `503`; `sign_timeout`: không phản hồi rồi `504`. Giả lập cũng trả lời với `signer_ref` là số định danh công dân đã có tài khoản ký, và với kịch bản `citizen_no_national_id` thì trả chứng thư không mang số định danh của tài khoản thứ hai: chỉ để kiểm thử, quy tắc của sàn ở câu trên không đổi. Mọi phản hồi của giả lập có `X-Mock-Simulated: true`. Đây là giao diện của giả lập; giao diện thật của nhà cung cấp chưa có. |

**Danh mục `reason` của lời mời ký ở nhà cung cấp và ánh xạ sang `signing_request.status_reason`** (đề xuất của tài liệu, task T2.C12; tên thật của nhà cung cấp chưa có vì `CC-169` còn mở, bộ chuyển đổi của `document-service` ánh xạ tên thật về các mã này):

| `reason` của nhà cung cấp | `status` | `status_reason` của sàn ([API](04-api.md) `QT-SR10`) |
|---|---|---|
| `declined_by_signer` (hoặc `declined`) | `rejected` | `declined_by_signer` |
| `provider_rejected`, mọi giá trị khác chưa có trong bảng | `rejected` | `provider_rejected` |
| `expired_unconfirmed` | `expired` | `expired_unconfirmed` |
| `cancelled_by_relying_party` | `expired` | `cancelled_by_relying_party` |

Mã `provider_mismatch` do sàn tự đặt khi bản ghi chữ ký không khớp (`QT-SR6`), không đến từ nhà cung cấp.

`POST /ca/v1/signatures` (ký ngay, không có bước xác nhận của người) từ T2.C11 chỉ dùng cho khoá tổ chức ký phiếu quyết định (`SignDocument`, `CC-150`); chữ ký cá nhân của cán bộ và công dân đi qua `sign-requests`. Giả lập `infra/mocks/ca` tự xác nhận lời mời sau một khoảng ngắn và có kịch bản người ký từ chối, quá hạn, nhà cung cấp lỗi; chứng thư của công dân giả lập mang số định danh trong thuộc tính UID dạng `CCCD:<12 chữ số>` để kiểm được `QT-SIG6`. Đây chỉ là giả lập; giao diện thật của nhà cung cấp chưa có.

`[CẦN CHỐT]` `CC-176` Gắn chứng thư cá nhân với tài khoản cán bộ: trường nào của chứng thư (số định danh cá nhân trong `subject`, số sê-ri ghi sẵn ở `officer.signing_certificate_serial`, hay cả hai) dùng để khẳng định chữ ký là của chính cán bộ đang gọi API. Ai trả lời: Sở Nông nghiệp và Môi trường cùng bộ phận an toàn thông tin. **Đang áp đề xuất mặc định** (task T2.C11, thay `T2.5b-SIGNER-BINDING`, câu hỏi vẫn mở): quản trị hệ thống khai chứng thư cho từng cán bộ ở bảng `document.signer_certificate_binding` ([mô hình dữ liệu](03-mo-hinh-du-lieu.md) mục 6.4b), có nhật ký kiểm toán; khi kiểm, chứng thư phải trùng tổ chức cấp và số sê-ri của một dòng đang hiệu lực của chính cán bộ ([API](04-api.md) `QT-SIG6`). Chọn bảng khai thay cho so số định danh trong chứng thư vì sàn không lưu số định danh của cán bộ (bảng `officer` không có cột này), và ký từ xa vốn cần biết tài khoản ký của cán bộ ở nhà cung cấp. Cách so số định danh vẫn giữ được: thêm một cách gắn sau interface kiểm gắn của `document-service` mà không đổi API. Với công dân (`CC-189`), đề xuất đối chiếu số định danh từ VNeID với số định danh trong chứng thư (`QT-SIG6`, dạng thuộc tính: `CC-192`); từ task T2.C12 (đề xuất, báo cáo V2 lần 3 ghi nhận G-SEC1) chứng thư của công dân **bắt buộc** mang số định danh (không mang thì `signer_identity_unverifiable`) và chứng thư đang gắn cho một cán bộ không dùng được làm chữ ký công dân.

**Lựa chọn lưu trữ của `document-service` — đề xuất của tài liệu** (task T2.C3 ghi nhận theo hiện thực T2.5b): phiếu quyết định đã ký và bản scan văn bản giấy dùng chung bucket `gddd-case-docs`, tách bằng tiền tố khoá; khoá chống lặp của thao tác tải lên lưu dạng băm trong metadata của đối tượng S3, không có bảng riêng. Hai lựa chọn này đổi được mà không đổi hợp đồng API.

**Quan hệ với đầu nối công chứng.** Mục 5.7 đã có `[CẦN CHỐT]` về tiêu chuẩn chữ ký số trên tệp hợp đồng công chứng (PAdES, XAdES hay CAdES) và cách kiểm chuỗi chứng thư. Hai câu hỏi đó và mục này cùng một việc: đặt một lớp kiểm chữ ký dùng chung, không viết riêng cho từng đầu nối.

## 5.17. Dấu thời gian TSA theo RFC 3161

**Mục đích.** Chống chối bỏ về **thời điểm**. Chữ ký số chứng minh ai ký, không chứng minh ký lúc nào: đồng hồ máy chủ sửa được, và người ký có thể lùi ngày. Dấu thời gian do một bên thứ ba cấp mới làm thời điểm thành bằng chứng.

**Tiêu chuẩn: RFC 3161** (Time-Stamp Protocol). Luồng: sàn tính mã băm của dữ liệu cần đóng dấu, gửi `TimeStampReq` tới máy chủ TSA, nhận `TimeStampResp` chứa `TimeStampToken` đã được TSA ký. **Dữ liệu không bao giờ gửi đi, chỉ gửi mã băm** — đây là tính chất của giao thức và cũng là yêu cầu bảo mật của hệ thống.

| Nội dung | Quy tắc |
|---|---|
| Thuật toán băm trong yêu cầu | SHA-256 hoặc mạnh hơn. Không dùng SHA-1 |
| `nonce` | Bắt buộc có, sinh ngẫu nhiên an toàn, và **phải kiểm khớp** trong phản hồi. Bỏ kiểm `nonce` là mở đường phát lại một token cũ |
| `certReq` | Đặt `true` để TSA trả kèm chứng thư của chính nó, phục vụ kiểm chứng sau này |
| Kiểm phản hồi | Kiểm đủ bốn điều: `status` thành công, `nonce` khớp, mã băm trong token khớp mã băm đã gửi, chữ ký của TSA hợp lệ và chứng thư TSA còn hiệu lực tại thời điểm trong token |
| Đối tượng phải đóng dấu | Mọi chữ ký số ở mục 5.16; mỗi mắt của chuỗi băm nội bộ `transaction_hash_chain` (mục 5.19); mỗi lô `blockchain_anchor` trước khi gửi lên chuỗi khối |
| Lưu token | Lưu `TimeStampToken` nguyên dạng nhị phân cùng bản ghi. Không lưu lại thành một mốc thời gian rồi bỏ token: bỏ token là bỏ bằng chứng |
| TSA không phản hồi | Hành động nghiệp vụ **không bị chặn**. Bản ghi vào hàng đợi chờ đóng dấu, có thử lại, và hiện số tồn trên màn hình Tích hợp hệ thống — cùng cơ chế với hàng đợi ghi mốc ở mục 5.19 |
| TSA không phản hồi — mắt chuỗi băm nội bộ | Đề xuất của tài liệu (task T2.C11, từ báo cáo V2 ghi nhận G8; giá trị pháp lý của cách này: `CC-193`). `blockchain-service` **vẫn ghi ngay** `audit_log` và mắt `transaction_hash_chain` với `tsa_token`, `tsa_authority`, `tsa_timestamp` rỗng (ràng buộc `chk_thc_tsa` cho phép), không giữ sự kiện chờ TSA; nhật ký kiểm toán đọc được ngay trong lúc TSA ngừng. Thời điểm của mắt chuỗi đó được chứng nhận bằng **dấu mức lô**: `blockchain_anchor.tsa_token` đóng dấu `merkle_root` của lô chứa bản ghi, đóng khi TSA trở lại; lô tức thời có `merkle_root` bằng đúng `record_hash` nên dấu lô là dấu của chính bản ghi. Lô `local_hash_chain` chỉ chuyển `confirmed` khi đã có dấu lô, nên mã xác minh chỉ được gán sau khi có dấu (không mã giả, ràng buộc 6). Không đóng dấu bổ sung vào mắt chuỗi đã ghi: bảng chỉ thêm, không sửa. Dấu lô chứng minh bản ghi đã tồn tại **không muộn hơn** thời điểm trên dấu, không chứng minh thời điểm sớm hơn; khoảng cách giữa `occurred_at` và thời điểm dấu lô hiện ở màn hình đối chiếu của cán bộ (`A-10`). Hàng đợi riêng cho mắt chuỗi chờ dấu không cần: lô `pending` chính là hàng đợi đó |
| Tham số vận hành khi TSA ngừng | Đề xuất của tài liệu (task T2.C12, ghi lại cấu hình của task T2.3f), không phải số của chủ đầu tư. `GDDD_TSA_LINK_COOLDOWN` (mặc định `30s`, phải dương): sau một lần TSA lỗi, `blockchain-service` không gọi TSA cho dấu riêng của mắt chuỗi trong khoảng này, để mỗi sự kiện không phải chờ hết `GDDD_TSA_TIMEOUT` (mặc định `10s`) khi TSA treo; mắt chuỗi vẫn ghi ngay không kèm dấu riêng. Tham số này **không** hoãn hay tắt ghi mốc và không áp cho dấu mức lô: lô vẫn thử đóng dấu theo chu kỳ của mình và chỉ `confirmed` khi có dấu. `SubmitAnchorRecord` không trả `UNAVAILABLE` vì TSA ngừng (chú thích `contracts/proto/gddd/blockchain/v1/anchor_service.proto`). Đổi giá trị không cần duyệt của lãnh đạo. [Phi chức năng](10-phi-chuc-nang.md) chưa có bảng tham số vận hành theo service, nên tham số ghi ở đây |

`[CẦN CHỐT]` Dùng TSA của nhà cung cấp nào. Các tổ chức chứng thực chữ ký số công cộng ở mục 5.16 đều có dịch vụ cấp dấu thời gian, nhưng chưa có thoả thuận, chưa biết hạn mức số lần cấp dấu mỗi ngày và chưa biết giá. Ai trả lời: Sở Nông nghiệp và Môi trường, trong cùng hợp đồng dịch vụ chứng thực chữ ký số. Đây là câu hỏi phải trả lời trước Phase 1 vì chuỗi băm nội bộ đã cần dấu thời gian ngay.

`[CẦN CHỐT]` Hạn mức cấp dấu thời gian mỗi ngày so với số hành động cần đóng dấu. Chưa có số liệu dự báo khối lượng giao dịch nên chưa tính được; nếu hạn mức thấp thì phải gộp lô (đóng dấu một `merkle_root` cho nhiều bản ghi) thay vì đóng dấu từng bản ghi. Ai trả lời: Sở Nông nghiệp và Môi trường cùng nhà cung cấp.

## 5.18. eKYC qua thẻ Căn cước công dân gắn chip

**Vị trí trong hệ thống.** Đây **không** phải một cách đăng nhập thứ hai. **VNeID là cách đăng nhập duy nhất của công dân**, cổng công dân không có mật khẩu, và giấy tờ nhân thân lấy từ VNeID nên công dân không phải nộp. eKYC qua thẻ chip chỉ dùng cho **đối chiếu tại quầy**: khi công dân đến trực tiếp Văn phòng Đăng ký đất đai hoặc một trong 28 chi nhánh, cán bộ cần xác nhận người đứng trước mặt đúng là chủ thể của hồ sơ.

**Cơ chế.** Đọc chip trên thẻ Căn cước công dân qua **NFC** bằng đầu đọc nối với máy của cán bộ, hoặc bằng điện thoại có NFC. Luồng: đọc vùng dữ liệu trên chip, xác thực thẻ thật bằng cơ chế xác thực của chip (chống thẻ giả và chống sao chép), đối chiếu ảnh chân dung trên chip với ảnh chụp tại quầy, rồi đối chiếu số định danh với hồ sơ.

| Nội dung | Quy tắc |
|---|---|
| Dữ liệu đọc ra | **Chỉ dùng để đối chiếu tại thời điểm đó.** Không lưu lại vùng dữ liệu đọc từ chip, không lưu ảnh chân dung đọc từ chip, không lưu ảnh chụp tại quầy |
| Kết quả lưu lại | Đúng một bản ghi: đã đối chiếu hay chưa, thời điểm, cán bộ thực hiện, phương thức (đọc chip qua NFC), và kết quả. Ghi vào `audit_log` với `is_sensitive = true`. `[CẦN CHỐT]` mã phương thức đối chiếu chưa có trong enum nào của lược đồ `../db/`; phải thêm ở migration trong `db/` và [mô hình dữ liệu](03-mo-hinh-du-lieu.md) trước khi lập trình. Ai trả lời: kiến trúc trưởng dự án |
| Không có cho công dân tự làm | Không có luồng eKYC nào trên cổng công dân. Công dân tự định danh bằng VNeID, không bằng thẻ chip |
| Không thay VNeID | Đối chiếu bằng thẻ chip **không** tạo ra phiên đăng nhập và **không** thay thế mức định danh VNeID của hồ sơ |
| Thiết bị | Đầu đọc NFC là thiết bị của cơ quan, không phải thiết bị cá nhân của cán bộ |

`[CẦN CHỐT]` Khoá và quyền truy cập cần thiết để xác thực thẻ thật và đọc vùng dữ liệu trên chip Căn cước công dân do Bộ Công an quản lý; sàn có được cấp hay phải đi qua một dịch vụ trung gian của Bộ Công an? Ai trả lời: Bộ Công an (Cục Cảnh sát quản lý hành chính về trật tự xã hội), qua Sở Nông nghiệp và Môi trường. Chưa có câu trả lời thì mục này chưa lập trình được, và việc đối chiếu tại quầy vẫn làm bằng cách xem thẻ bằng mắt.

`[CẦN CHỐT]` Đối chiếu tại quầy bằng thẻ chip là **bắt buộc** với hình thức giao dịch nào, hay là tuỳ cán bộ? Thừa kế và tặng cho có rủi ro mạo danh cao hơn chuyển nhượng. Ai trả lời: Văn phòng Đăng ký đất đai thành phố Cần Thơ.

## 5.19. Sổ cái ba lớp và mạng Hyperledger Besu riêng

Mục này đặc tả **đầu nối kỹ thuật** tới từng lớp sổ cái. Kiến trúc sổ cái và căn cứ lựa chọn nằm ở [kiến trúc](02-kien-truc.md); cơ chế toàn vẹn và nhật ký nằm ở [bảo mật](09-bao-mat.md); hợp đồng API nằm ở [API](04-api.md) mục 3.13 và 3.13a; lộ trình triển khai nằm ở [kế hoạch](11-ke-hoach.md).

Sổ cái có **ba lớp theo một lộ trình**, không phải ba phương án thay thế nhau. `blockchain-service` đặt sau pattern **Adapter/Strategy**: một interface ghi mốc và xác minh, ba implementation; đổi lớp primary là đổi cấu hình, không sửa service nào khác.

| Giá trị `network` | Lớp | Vai trò theo lộ trình | Trạng thái đầu nối |
|---|---|---|---|
| `local_hash_chain` | Chuỗi băm nội bộ trong PostgreSQL | `primary` ở Phase 1 và Phase 2a; `archive` từ Phase 2b, **vẫn ghi** | Trong hệ thống, không phải đầu nối ngoài |
| `besu` | Mạng Hyperledger Besu riêng cấp thành phố | Testnet ở Phase 1; secondary ở Phase 2a; **primary từ Phase 2b** | Tự dựng, không phụ thuộc đối tác |
| `ndachain` | NDAChain, sổ cái quốc gia | Đích đến ở **Phase 3+** | **Chưa kết nối**, chưa có tài liệu kỹ thuật |

### Lớp `local_hash_chain`

Không có giao thức mạng: bảng `transaction_hash_chain` trong chính PostgreSQL của sàn, mỗi bản ghi chứa mã băm của bản ghi trước, cộng WAL và tác vụ định kỳ kiểm toàn vẹn toàn chuỗi. Mỗi mắt chuỗi đóng dấu thời gian TSA theo mục 5.17. Không có `tx_hash`, không có `block_number`.

**Điểm yếu phải nói rõ:** đơn vị vận hành sàn vừa giữ dữ liệu vừa giữ chuỗi băm, nên lớp này **không** tạo ra sự tin cậy phân tán giữa các cơ quan. Nó chứng minh dữ liệu chưa bị sửa **nếu** chuỗi băm và dấu thời gian TSA không bị can thiệp cùng lúc. Đây là lý do lộ trình không dừng ở Phase 1.

### Lớp `besu` — giao thức và cấu hình

**Giao thức: JSON-RPC chuẩn Ethereum** trên HTTP, và WebSocket cho nhận sự kiện. Đây là lý do chọn Besu: NDAChain cũng dùng kiến trúc tương thích EVM, smart contract Solidity và JSON-RPC chuẩn Ethereum, nên smart contract viết cho Besu deploy lại lên NDAChain ở Phase 3+ với thay đổi tối thiểu.

| Nội dung | Giá trị |
|---|---|
| Đồng thuận | **IBFT 2.0** |
| Số validator | **4** validator, cộng **1 boot node** làm discovery và monitoring, **không tham gia đồng thuận** |
| Chịu lỗi | 4 validator cần ít nhất **3 node online** để đạt đồng thuận; chịu lỗi 1 node |
| Cấu hình mỗi validator | 4 vCPU, 16 GB RAM, 500 GB SSD, Ubuntu 22.04, Besu v24.x |
| Smart contract | Solidity |
| Phương thức JSON-RPC dùng tới | `eth_sendRawTransaction` (gửi giao dịch ghi mốc), `eth_getTransactionReceipt` (lấy `block_number` và trạng thái), phương thức gọi hợp đồng ở chế độ chỉ đọc (đọc `merkle_root` đã ghi, không tốn gas), `eth_blockNumber` (theo dõi độ sâu khối), `net_peerCount` và `ibft_getValidatorsByBlockNumber` (giám sát sức khoẻ mạng) |
| Xác thực tới node | `[CẦN CHỐT]` RPC endpoint của validator 1 phơi ra cho sàn theo cơ chế nào: mạng riêng cộng danh sách IP cho phép, hay TLS hai chiều, hay cả hai. Ai trả lời: đơn vị vận hành hạ tầng cùng cơ quan vận hành validator 1 |
| Quản lý khoá ký giao dịch | Khoá của tài khoản mà sàn dùng để gửi giao dịch ghi mốc lưu trong hệ quản lý khoá, **không** lưu trong tệp cấu hình và **không** lưu trong biến môi trường của container |

**Quy tắc đầu nối:**

| Mã | Quy tắc |
|---|---|
| `besu_hash_only` | Chỉ gửi **mã băm** lên chuỗi. Không có dữ liệu cá nhân, không có giá, không có số Giấy chứng nhận, không có toạ độ nào đi lên chuỗi khối. Dữ liệu trên chuỗi riêng vẫn là dữ liệu **không xoá được**, nên đưa dữ liệu cá nhân lên là vi phạm không sửa được theo NĐ 13/2023 |
| `besu_async` | Hành động nghiệp vụ **không chờ** giao dịch vào khối. Bản ghi `blockchain_anchor` ở `status = 'pending'`, chuyển `submitted` khi đã gửi, `confirmed` khi đạt độ sâu khối tối thiểu |
| `besu_finality_depth` | `[CẦN CHỐT]` `CC-214` Số khối tối thiểu để coi là đã hoàn tất. IBFT 2.0 có tính hoàn tất ngay (immediate finality) nên về lý thuyết là 1 khối. **Đề xuất mặc định của tài liệu** (task T5.4, đang áp ở `GDDD_BESU_CONFIRMATIONS`): 1 khối, và lô chỉ `confirmed` khi đọc lại `getAnchor` trên hợp đồng khớp `merkle_root`, `event_count` tại chỗ; giá trị là cấu hình, không viết cứng |
| `besu_retry` | Lỗi mạng và lỗi node thì thử lại với giãn cách tăng dần, tối đa `[CẦN CHỐT]` `CC-214` lần trong một lần gửi, rồi vào hàng đợi chờ. **Đề xuất mặc định của tài liệu** (task T5.4, đang áp ở `GDDD_BESU_RPC_RETRY_BACKOFF`): 3 lần, giãn cách 1 giây, 2 giây, 4 giây; hết thì lô nằm chờ và vòng gửi thử lại theo nhóm `transport` của mục 5.9 (`GDDD_ANCHOR_RETRY_BACKOFF`), **không giới hạn số lần** ([bảo mật](09-bao-mat.md) mục 9.6). Lỗi smart contract từ chối (revert) thì **không** thử lại ngay, xem `besu_revert` |
| `besu_revert` | Đề xuất của tài liệu (task T5.4, ghi lại hiện thực task T5.3). Revert phân ba loại theo lỗi trong ABI của `AnchorRegistry`: (1) `AnchorAlreadyRecorded` là lần gửi lại một lô đã ghi đúng gốc, đọc `getAnchor` và coi là đã ghi, không phải lỗi; (2) `AnchorConflict`, `MerkleRootAlreadyAnchored`, hoặc lô đã có trên hợp đồng với gốc hay số bản ghi khác là **sự cố toàn vẹn** (mục 9.10 của [bảo mật](09-bao-mat.md)); (3) mọi revert khác (ví dụ `NotWriter` khi khoá ký chưa được cấp quyền ghi) là **hợp đồng từ chối, không phải sự cố toàn vẹn**. Loại (2) và (3) đều chuyển lô sang `failed` và phát `audit.anchor_failed` một lần (cảnh báo quản trị hệ thống); lô **không bị bỏ**: vòng gửi kiểm lại theo giãn cách bằng thao tác chỉ đọc (`getAnchor`, ước lượng gas), và khi nguyên nhân hết (ví dụ khoá ký đã được `addWriter`) thì gửi và xác nhận như thường. Loại (2) ngoài ra phải điều tra theo mục 9.10, không tự hoà giải |
| `besu_consensus_alarm` | Giám sát số validator online. Xuống dưới 3 thì mạng **không đạt đồng thuận**: sinh cảnh báo mức cao, và bản ghi ghi mốc dồn vào hàng đợi. Không được âm thầm bỏ qua và không được hiển thị "đã ghi mốc". Khôi phục sau mất đồng thuận không tức thì (thời gian chờ vòng IBFT nhân đôi mỗi vòng); quy trình ở [khoá ghi mốc và khôi phục mạng](runbooks/khoa-ghi-moc.md) mục 5 |
| `besu_validators_online` | Đề xuất của tài liệu (task T5.4), `[CẦN CHỐT]` `CC-216`. Nguồn của `validators_online` trong `GET /api/v1/admin/ledger/status` với lớp `besu`: `blockchain-service` gọi `ibft_getValidatorsByBlockNumber("latest")` và `ibft_getSignerMetrics` trên **RPC vận hành của boot node** (boot node do đơn vị vận hành sàn giữ, không tham gia đồng thuận nên phiếu bầu gửi qua nó không có tác dụng; RPC này chỉ mở trong mạng riêng, `infra/besu/README.md`). Một validator tính là trực tuyến khi đã đề xuất ít nhất một khối trong cửa sổ `2 × số validator` khối gần nhất. Khối mới nhất cũ hơn `3 × blockperiodseconds` (mạng đứng) thì không suy được từ chữ ký khối: trả `null`, lớp `status = down`, và cảnh báo `besu_consensus_alarm` lấy từ Prometheus (khối không tăng trong 10 phút, [phi chức năng](10-phi-chuc-nang.md) mục 10.6). Không mở namespace `IBFT` ở RPC ghi mốc của validator 1. Prometheus `up` của node chỉ nói tiến trình còn chạy, không nói validator còn ký khối, nên không dùng làm nguồn của trường này |
| `besu_no_disable` | Không có cấu hình nào tắt việc ghi mốc. Lớp primary gián đoạn thì bản ghi vào hàng đợi, không bỏ ghi |

**Rủi ro của mạng Besu riêng — phải giữ trong tài liệu, không được lược bỏ:**

| Nhóm | Nội dung |
|---|---|
| Vận hành | Mỗi cơ quan vận hành một validator cần đội kỹ thuật riêng hoặc hợp đồng thuê ngoài. Mỗi validator cần quản lý khoá, nâng cấp phiên bản và giám sát |
| Chi phí | 4 đến 5 máy ảo. Khoảng 100 đến 200 USD mỗi tháng cho một node nếu dùng cloud, tổng hạ tầng khoảng 500 đến 1.000 USD mỗi tháng, **chưa tính nhân sự** |
| Hành chính | Cần văn bản chỉ đạo của UBND thành phố Cần Thơ để các cơ quan tham gia vận hành node, và cần ban hành quy chế vận hành chung |
| Hội tụ với quốc gia | Khi NDAChain sẵn sàng, Bộ Công an có thể yêu cầu dùng NDAChain theo Chỉ thị 05/CT-TTg. Mạng riêng lúc đó phải **hội tụ**, không tồn tại song song |

`[CẦN CHỐT]` Bốn cơ quan vận hành validator theo bộ máy hành chính hiện tại. Tài liệu kiến trúc gốc nêu bốn cơ quan theo tên **trước** sắp xếp đơn vị hành chính (hiệu lực 01/7/2025), nên danh sách phải cập nhật: vai trò tương ứng là cơ quan quản lý nhà nước về đất đai, cơ quan đăng ký đất đai, cơ quan kiểm soát chính sách của chính quyền thành phố, và cơ quan thuế; đơn vị vận hành sàn giữ boot node. Số validator là 4 và đồng thuận là IBFT 2.0 **đã chốt**, chỉ danh sách cơ quan là chưa. Ai trả lời: UBND thành phố Cần Thơ, trên cơ sở đề nghị của Sở Nông nghiệp và Môi trường.

### Lớp `ndachain`

**Chưa kết nối.** Chưa có tài liệu kỹ thuật, nên chưa đặc tả được đầu nối. Lớp này có mặt trong enum `anchor_network` và trong phản hồi `GET /api/v1/admin/ledger/status` ở `role = null`, `status = 'not_connected'`, nhưng **không có luồng ghi** trong giai đoạn 1.

Kế hoạch chuyển ở Phase 3+, theo thứ tự: deploy lại smart contract lên NDAChain (đổi địa chỉ hợp đồng và cấu hình gas), export cây Merkle từ Besu rồi verify và replay lên NDAChain, tầng ứng dụng chỉ đổi RPC endpoint và chain ID. Mạng Besu giữ lại làm **archive node** lưu lịch sử, không tắt. Cách liệt kê lô trên Besu, giữ thời điểm gốc, vai của dòng ghi lại và đầu nối lưu trữ cho mạng cũ là đề xuất của tài liệu ở [quy trình di trú NDAChain](runbooks/di-tru-ndachain.md) (task T5.4, `CC-217`).

`[CẦN CHỐT]` Giao diện kỹ thuật của NDAChain: giao thức, cách xác thực, cách lấy `tx_hash` và `block_number`, hạn mức giao dịch mỗi ngày, và có cần một bước xác thực riêng không. Ai trả lời: đơn vị quản lý NDAChain, qua Sở Nông nghiệp và Môi trường.

### Cutover giữa các lớp

Đổi lớp là thao tác cấu hình qua **hai khoá**: `ledger_primary_network` (ba giá trị) và `ledger_secondary_network` (ba giá trị cộng `none` nghĩa là không ghi kép). Cả hai cần lãnh đạo phê duyệt, và cutover chỉ thực hiện được khi lớp đích đang `healthy` và không còn bản ghi chờ ghi mốc. Lớp đang là primary **chuyển sang `anchor_role = 'archive'`, vẫn ghi, không ngừng**. Mã quyền là `config.automation`, không có mã riêng. Chi tiết quy tắc ở [API](04-api.md) mục 3.15 (`QT-S2a` đến `QT-S2d`); màn hình ở [màn hình](07-man-hinh.md) `A-12`.

Quy trình thao tác (điều kiện trước kèm câu SQL kiểm, các bước, kiểm sau, quay lui, biên bản) là đề xuất của tài liệu ở [quy trình cutover sang Besu](runbooks/cutover-besu.md) (task T5.4); di trú sang NDAChain ở [quy trình di trú NDAChain](runbooks/di-tru-ndachain.md); thay khoá ký và khôi phục mạng ở [khoá ghi mốc](runbooks/khoa-ghi-moc.md).

**Cutover không sửa lược đồ.** Nó chỉ đổi `anchor_role` của các bản ghi mới và đổi hai khoá cấu hình trên. Bản ghi cũ giữ nguyên `anchor_role` của thời điểm ghi: đó là dữ liệu lịch sử, không được cập nhật lại.

Ở Phase 2a hệ thống **dual-write**: một hành động nghiệp vụ sinh hai bản ghi `blockchain_anchor` cùng `anchor_group_id` và cùng `merkle_root`, khác `network` và khác `anchor_role` — `local_hash_chain` là `primary`, `besu` là `secondary`. Mục đích của pha này là **kiểm chứng tính đúng đắn**: hai lớp phải ra cùng `merkle_root` cho cùng dữ liệu, ghi kết quả vào `cross_check_status`. Giá trị `mismatched` là **lỗi phải dừng cutover**, không phải một sai số chấp nhận được.

`[CẦN CHỐT]` Từng đối tác có môi trường thử nghiệm không, thủ tục xin như thế nào, mất bao lâu? Ai trả lời: Sở Nông nghiệp và Môi trường tổng hợp từ các đơn vị đối tác. Đây là đầu vào bắt buộc để lập tiến độ ở [kế hoạch](11-ke-hoach.md); nếu một đối tác không có môi trường thử nghiệm, việc kiểm thử tích hợp đầu nối đó phải lùi tới khi có đường kết nối thật, và tiến độ phải tính theo đó.

**Nguyên tắc chuyển môi trường:** địa chỉ, khoá và chứng thư của từng đầu nối là cấu hình theo môi trường trong `integration_endpoint`, không viết cứng trong code. Không dùng chung khoá giữa môi trường thử nghiệm và môi trường thật. Khi đổi môi trường, không được tự chuyển dữ liệu từ môi trường thật xuống môi trường thử nghiệm mà chưa khử nhận dạng.
