# 11. Kế hoạch xây dựng, kiểm thử và nghiệm thu

Chương này trả lời câu hỏi: chia hệ thống thành những khối công việc nào, làm theo thứ tự nào và vì sao, giao được gì ở mỗi giai đoạn, rủi ro nào đáng lo, và căn cứ gì để nói "đã xong". Người đọc chính là người quản lý dự án, trưởng nhóm phát triển và hội đồng nghiệm thu.

Chương này **không ghi số tuần, số người-tháng hay ngày hoàn thành**, vì chưa có dữ liệu về quy mô (số thửa đất, số hồ sơ, số người dùng — xem [phi chức năng](10-phi-chuc-nang.md) mục 10.2), chưa có thông tin về quy mô đội, và chưa có tài liệu API của phần lớn đối tác. Thứ tự và phụ thuộc thì chốt được ngay, và đó là nội dung chính ở đây.

## 11.0. Kiến trúc microservices và cách nó ảnh hưởng tới kế hoạch

Theo bản chốt của chủ đầu tư, kiến trúc hệ thống là **microservices gồm chín service**, không phải một khối modular monolith. Chín tên service dưới đây lấy đúng từ bản chốt (mục 3.2): `identity-service`, `land-parcel-service`, `transaction-service`, `pricing-service`, `blockchain-service`, `notification-service`, `reporting-service`, `document-service`, `integration-gateway`.

Khối công việc trong chương này vẫn đánh mã `M-nn` và vẫn là **đơn vị chia việc**, không phải đơn vị triển khai: một service được xây dần qua nhiều khối công việc, và một khối công việc thường chạm vào hai đến ba service. Bảng ánh xạ dưới đây là **đề xuất của tài liệu này**, cần kiến trúc giải pháp xác nhận; tên chín service là theo bản chốt.

| Service (theo bản chốt) | Khối công việc xây nên nó |
|---|---|
| `identity-service` | M-03 (VNeID, tài khoản công dân), M-04 (người dùng, vai trò, phân quyền, phiên) |
| `land-parcel-service` | M-02 (danh mục hành chính theo phiên bản), M-05 (đồng bộ iLIS, thửa đất), M-06 (ngăn chặn, hạn chế quyền), M-07 (tra cứu, bản đồ) |
| `transaction-service` | M-08 (hồ sơ phía công dân), M-09 (xử lý phía cán bộ), M-19 (bốn hình thức còn lại), phần máy trạng thái của M-11 |
| `pricing-service` | phần giá của M-07 (bảng giá đất, hệ số K, 486 vùng giá trị), phần đối chiếu giá của M-09 |
| `blockchain-service` | M-12 (ghi mốc sổ cái, chuỗi băm, mã xác minh), M-23 (mạng Besu cấp thành phố) |
| `notification-service` | phần thông báo của M-08, M-09, M-13 (mẫu thông báo), M-16 |
| `reporting-service` | M-14 (báo cáo, thống kê), M-15 (bảng điều khiển tích hợp) |
| `document-service` | phần giấy tờ và ký số của M-08, M-09, M-11; phần lưu trữ của M-21 |
| `integration-gateway` | phần đầu nối của M-05, M-10, M-11, M-15, M-20 |

Bốn hệ quả lên kế hoạch, so với cách chia việc cho một khối monolith:

1. **M-01 nặng hơn.** Khung của một khối monolith là một mã nguồn, một lần cấu hình triển khai. Khung của chín service phải có thêm: API Gateway (Kong hoặc Apache APISIX theo bản chốt) với xác thực, giới hạn tần suất, định tuyến và ghi log tập trung; thư viện dùng chung cho nhật ký kiểm toán, kiểm quyền, mã lỗi và truy vết; bus sự kiện RabbitMQ cùng Apache Kafka; CDC Debezium đẩy thay đổi sang Kafka; giám sát Prometheus, Grafana, Loki hoặc ELK, Jaeger hoặc OpenTelemetry; một quy trình phát hành và một bộ cấu hình ArgoCD cho **mỗi** service. Phần việc này phải xong trước khi service thứ hai bắt đầu, nếu không mỗi service sẽ tự dựng một kiểu.
2. **Thêm một lớp kiểm thử.** Giữa chín service có hợp đồng gọi nhau, nên ngoài kiểm thử đơn vị và kiểm thử tích hợp phải có **kiểm thử hợp đồng** giữa các service: xem mục 11.7.
3. **Thứ tự xây dựng không đổi nhiều, nhưng ranh giới bắt buộc chốt sớm hơn.** Thứ tự ở mục 11.2 đi theo phụ thuộc nghiệp vụ nên vẫn đúng. Khác biệt là ranh giới dữ liệu giữa các service phải chốt ngay ở M-01 và M-02: với một khối monolith, chuyển một bảng từ nhóm này sang nhóm khác là việc sửa mã nguồn; với chín service, đó là việc đổi hợp đồng API và đổi đường di trú dữ liệu.
4. **Giao dịch phân tán phải xử lý tường minh.** Một hồ sơ đi qua `transaction-service`, `document-service`, `blockchain-service` và `integration-gateway`, nên không còn một giao dịch cơ sở dữ liệu duy nhất bao trọn. Quy ước áp dụng: ghi nhật ký kiểm toán **cùng giao dịch** với hành vi nghiệp vụ trong chính service quyết định, còn các bước liên service đi qua hàng đợi có khoá idempotency và có đường bù trừ. Ghi mốc sổ cái là bất đồng bộ theo đúng nguyên tắc NT-04, nhưng **không có cờ nào tắt được**.

## 11.1. Phân rã công việc theo module

### M-01 — Nền tảng kỹ thuật

**Phạm vi:** khung mã nguồn frontend và khung cho chín service backend theo bản chốt; **API Gateway** (Kong hoặc Apache APISIX) với xác thực, giới hạn tần suất, định tuyến, ghi log tập trung; design token và thư viện thành phần theo [design system](08-design-system.md); thư viện dùng chung cho xác thực, phân quyền, nhật ký kiểm toán, mã lỗi và truy vết phân tán; khung gọi đầu nối (interface chung + adapter); bus sự kiện RabbitMQ và Apache Kafka, CDC Debezium; **Blockchain Service đặt sau pattern Adapter/Strategy** với phần hiện thực đầu tiên là chuỗi băm nội bộ; khung ký số PKI qua tổ chức chứng thực được công nhận và dấu thời gian TSA theo RFC 3161; quy trình tích hợp và triển khai liên tục cho từng service (GitHub Actions, ArgoCD); giám sát Prometheus, Grafana, Loki hoặc ELK, Jaeger hoặc OpenTelemetry; môi trường phát triển, thử nghiệm, sản xuất; khung ghi log tuân thủ quy tắc không chứa dữ liệu cá nhân.

**Phụ thuộc:** không.

**Màn hình:** không có màn hình nghiệp vụ. Có một trang mẫu trình bày toàn bộ thành phần (component gallery) để rà soát giao diện.

**Tiêu chí hoàn thành đo được:**
- Toàn bộ 21 biến CSS ở [design system](08-design-system.md) mục 8.1 và 8.2 khai báo được ở cả hai chế độ sáng và tối; chuyển chế độ bằng `data-theme` hoạt động trên trang mẫu.
- Thư viện thành phần có đủ các thành phần ở mục 8.5, mỗi thành phần có đủ các trạng thái gồm nghỉ, trỏ chuột, tiêu điểm, vô hiệu, đang tải, lỗi.
- Trang mẫu đạt toàn bộ checklist Anti AI Slop ở mục 8.6.
- Một dịch vụ mẫu đi hết đường: đăng nhập, qua API Gateway, gọi API có kiểm quyền, ghi một bản ghi nhật ký kiểm toán, ghi mốc lên sổ cái, thấy được trên hệ thống theo dõi, và truy vết được một yêu cầu đi qua hai service bằng một mã truy vết duy nhất.
- Mỗi service có đường phát hành riêng: đổi một dòng mã trong một service chỉ triển khai lại service đó, không triển khai lại cả hệ thống.
- Blockchain Service đổi được phần hiện thực bằng cấu hình (chuỗi băm nội bộ, Besu, NDAChain) mà không sửa mã của service nào khác; chứng minh bằng một phần hiện thực giả lập thứ hai.
- Triển khai tự động từ nhánh chính lên môi trường thử nghiệm, không thao tác tay.
- Bộ lọc log chứng minh được: gửi một yêu cầu có số định danh cá nhân, log không chứa giá trị đó.

### M-02 — Danh mục hành chính theo phiên bản

**Phạm vi:** 103 đơn vị hành chính cấp xã (31 phường, 72 xã) theo Nghị quyết 1668/NQ-UBTVQH15 hiệu lực 01/7/2025; phiên bản danh mục trước 01/7/2025; bản đồ chuyển đổi địa chỉ cũ sang mới; 28 chi nhánh Văn phòng Đăng ký đất đai khu vực I–XXVIII và quan hệ phường, xã thuộc chi nhánh nào; API tra cứu danh mục; màn hình quản trị danh mục và bản đồ chuyển đổi.

**Phụ thuộc:** M-01.

**Màn hình:** tab "Danh mục hành chính" của màn hình Cài đặt, và màn hình quản lý bản đồ chuyển đổi địa chỉ.

**Tiêu chí hoàn thành đo được:**
- Tra được 103 đơn vị hành chính hiện hành và danh mục phiên bản trước 01/7/2025.
- Nhập một địa chỉ cũ bất kỳ trên Giấy chứng nhận cấp trước 01/7/2025, hệ thống trả về đơn vị hành chính hiện hành, hoặc trả về "nhiều khả năng" kèm danh sách khi địa chỉ cũ tách vào nhiều đơn vị mới.
- Mỗi phường, xã xác định được đúng một chi nhánh phụ trách.
- Không có chỗ nào trong mã nguồn viết cứng tên hoặc mã đơn vị hành chính.
- Sắp xếp danh sách 103 đơn vị theo thứ tự chữ cái tiếng Việt đúng.

### M-03 — Định danh VNeID và tài khoản công dân

**Phạm vi:** đăng nhập bằng VNeID (cách duy nhất); hoàn thiện hồ sơ (liên hệ, đồng ý xử lý dữ liệu theo mục đích); quản lý phiên; trang tài khoản gồm định danh chỉ đọc, thông tin liên hệ, "Dữ liệu của tôi" theo bốn quyền của Nghị định 13/2023/NĐ-CP, uỷ quyền, tin đã lưu; điều khoản và chính sách lưu theo phiên bản; quy tắc che dữ liệu khi hiển thị.

**Phụ thuộc:** M-01. Phụ thuộc bên ngoài: tài liệu kết nối VNeID và văn bản cho phép kết nối.

**Màn hình:** Đăng nhập VNeID, Hoàn thiện hồ sơ, Tài khoản, Điều khoản và chính sách.

**Tiêu chí hoàn thành đo được:**
- Không tồn tại đường nào tạo tài khoản bằng email và mật khẩu; không có chức năng quên mật khẩu; kiểm tra bằng rà soát mã nguồn và bằng thử API.
- Đăng nhập bằng VNeID mức 2 thành công, dữ liệu định danh hiển thị ở dạng chỉ đọc, có chỉ dẫn sửa trên ứng dụng VNeID.
- Đồng ý ghi nhận theo từng mục đích; rút đồng ý một mục đích không ảnh hưởng mục đích khác; bản ghi đồng ý chỉ thêm, không sửa.
- Bốn quyền chạy được: xem dữ liệu đang lưu kèm mục đích, yêu cầu kết xuất, quản lý đồng ý, gửi yêu cầu xoá. Yêu cầu xoá hiển thị rõ ngoại lệ lưu trữ nhà nước **trước khi** gửi.
- Số định danh cá nhân, ngày sinh, số điện thoại hiển thị ở dạng đã che; API không trả về giá trị đầy đủ khi không có quyền.
- Thêm uỷ quyền yêu cầu văn bản công chứng; đây là giấy tờ duy nhất phải nộp.

### M-04 — Người dùng, vai trò và phân quyền

**Phạm vi:** 4 vai trò cán bộ; ma trận quyền theo hành động; phạm vi dữ liệu theo đơn vị hành chính; đăng ký chứng thư số của cán bộ; quy trình duyệt kết xuất trên 500 bản ghi; đợt rà soát quyền định kỳ.

**Phạm vi quản lý tài khoản cán bộ.** Theo bản chốt (D-08, [kế hoạch thực thi](13-ke-hoach-thuc-thi.md) mục 13.2): cán bộ đăng nhập cổng quản trị qua **Keycloak tự host**, realm riêng cho cán bộ, xác thực hai yếu tố bắt buộc, giới hạn dải IP mạng cơ quan; không dùng VNeID. Mật khẩu, yếu tố thứ hai, mã dự phòng và chính sách mật khẩu nằm trong Keycloak và cơ sở dữ liệu riêng của Keycloak, **không** nằm trong cơ sở dữ liệu của sàn ([phân quyền](06-phan-quyen.md) mục 5, [bảo mật](09-bao-mat.md) mục 9.2, [việc cần chốt](12-viec-can-chot.md) `P5-21`). Phần dưới là việc module này phải làm, đề xuất của tài liệu theo [phân quyền](06-phan-quyen.md) mục 5.3 đến 5.8:

- Phần xác thực cán bộ đặt **sau một interface** (`OfficerIdentityProvider`), hiện thực bằng Keycloak, để sau đổi sang thư mục người dùng của cơ quan hoặc SSO thành phố mà không phải viết lại nghiệp vụ. Mã nghiệp vụ chỉ nhận token đã xác minh, không tự kiểm mật khẩu hay mã yếu tố thứ hai.
- Sàn **không lưu** mật khẩu, giá trị băm mật khẩu, khoá yếu tố thứ hai hay mã dự phòng của cán bộ. Thuật toán băm là cấu hình chính sách mật khẩu của realm cán bộ ([phân quyền](06-phan-quyen.md) mục 5.4). Không có đường nào đọc lại mật khẩu, kể cả với quản trị hệ thống; quản trị chỉ yêu cầu đặt lại qua `identity-service`.
- **Xác thực hai yếu tố bắt buộc** trong luồng xác thực của realm cán bộ; mật khẩu không được là yếu tố duy nhất. Không có cấu hình nào tắt được 2FA cho một tài khoản.
- Giới hạn **dải IP mạng cơ quan** cho cổng quản trị và các đường dẫn của realm cán bộ, chặn ở gateway và lớp ứng dụng, lấy từ `admin_ip_allowlist` ([phân quyền](06-phan-quyen.md) mục 5.6).
- Chính sách mật khẩu và chống dò (độ mạnh tối thiểu, khoá tài khoản sau n lần đăng nhập sai, buộc đổi mật khẩu lần đầu, đổi định kỳ, không dùng lại n mật khẩu gần nhất) là cấu hình của realm cán bộ trên Keycloak, không phải mã hay cột của sàn (`AC-035`, `AC-064` đến `AC-067`).
- **Thu hồi quyền ngay** khi cán bộ chuyển công tác hoặc nghỉ việc: khoá tài khoản, vô hiệu mọi phiên đang mở, chuyển hồ sơ đang phụ trách sang cán bộ khác, ghi nhật ký kiểm toán. Có màn hình cho việc này, không làm bằng câu lệnh trực tiếp trên cơ sở dữ liệu.
- Màn hình quản lý phiên và thiết bị của cán bộ (thuộc M-20) đọc dữ liệu phiên của module này.

Chi tiết biện pháp và rủi ro còn lại ở [phân quyền](06-phan-quyen.md) và [bảo mật](09-bao-mat.md).

`[CẦN CHỐT]` Chính sách mật khẩu cụ thể của Sở, áp vào realm cán bộ trên Keycloak (`CC-04`): độ dài tối thiểu, yêu cầu về ký tự, số lần sai trước khi khoá, chu kỳ đổi định kỳ. Ai trả lời: đơn vị chuyên trách an toàn thông tin của Sở.

`[CẦN CHỐT]` Yếu tố thứ hai dùng gì: ứng dụng sinh mã một lần, thiết bị khoá vật lý, hay tin nhắn. Việc này quyết định phần hiện thực và chi phí thiết bị cho 47 tài khoản cán bộ. Ai trả lời: đơn vị chuyên trách an toàn thông tin của Sở cùng Văn phòng Đăng ký đất đai.

**Phụ thuộc:** M-01, M-02 (phạm vi dữ liệu tham chiếu danh mục hành chính).

**Màn hình:** Người dùng và phân quyền.

**Tiêu chí hoàn thành đo được:**
- Cán bộ chi nhánh khu vực X truy vấn thửa đất thuộc khu vực Y nhận lỗi không có quyền; kiểm tra bằng gọi API trực tiếp, không chỉ bằng giao diện.
- Vai trò cán bộ thống kê không trả về thông tin cá nhân chủ sử dụng ở bất kỳ endpoint nào.
- Vai trò quản trị hệ thống không đọc được nội dung hồ sơ nghiệp vụ.
- Tài khoản không bật 2FA không đăng nhập được vào cổng quản trị; không có cờ cấu hình nào miễn 2FA cho một tài khoản.
- Đăng nhập cổng quản trị từ địa chỉ IP ngoài allowlist bị chặn.
- 5 lần đăng nhập sai liên tiếp (tính cả sai yếu tố thứ hai) làm Keycloak khoá tài khoản tự động và sàn sinh cảnh báo bảo mật (`AC-035`); số lần là giá trị đang dùng, còn chờ `CC-04`.
- Không có endpoint nào, không có màn hình nào và không có truy vấn nào trả về mật khẩu hoặc giá trị băm mật khẩu; kiểm bằng rà soát mã nguồn và thử API với vai quản trị hệ thống.
- Cơ sở dữ liệu của sàn không có cột hay bảng nào chứa mật khẩu, giá trị băm mật khẩu, khoá yếu tố thứ hai hay mã dự phòng của cán bộ; kiểm bằng `specs/kiem-thu-rang-buoc.sql` T19 và T9–T10 (tài khoản nguồn `platform_db` bị chặn).
- Đổi một tài khoản sang trạng thái đã thu hồi: mọi phiên đang mở của tài khoản đó bị vô hiệu trong vòng một yêu cầu tiếp theo, và hồ sơ đang phụ trách xuất hiện trong hàng chờ phân công lại.
- Thay thế hiện thực `OfficerIdentityProvider` bằng một hiện thực giả lập không làm đổi bất kỳ dòng nào trong mã nghiệp vụ; chứng minh bằng việc chạy bộ kiểm thử với hiện thực giả lập.
- Mở được đợt rà soát quyền, theo dõi được tài khoản chưa rà soát, kết thúc được đợt.
- Thay đổi quyền của một tài khoản làm vô hiệu phiên đang mở của tài khoản đó.

### M-05 — Đồng bộ iLIS và dữ liệu thửa đất

**Phạm vi:** adapter `ilis`; `ilis_full` 02:00 hằng ngày; `ilis_delta` mỗi 2 giờ; tra cứu theo yêu cầu; bảng thửa đất, Giấy chứng nhận, chủ sử dụng; hình học thửa trong PostGIS; cơ chế tạm khoá giao dịch thửa đất; hàng đợi lỗi đồng bộ với 4 loại lỗi; nguyên tắc không ghi đè nguồn gốc.

**Phụ thuộc:** M-01, M-02. Phụ thuộc bên ngoài: **tài liệu API của VNPT iLIS** và môi trường thử nghiệm.

**Màn hình:** Quản lý thửa đất và hồ sơ pháp lý; Thửa đất của tôi.

**Tiêu chí hoàn thành đo được:**
- Chạy `ilis_full` trên bộ dữ liệu giả lập, số bản ghi đọc và cập nhật khớp với số bản ghi nguồn; `sync_job` ghi đủ thông tin.
- `ilis_delta` chỉ xử lý bản ghi có biến động, dùng con trỏ đồng bộ đúng.
- Không có đường nào trong mã nguồn cho phép `UPDATE` trường đã đồng bộ từ iLIS qua giao diện cán bộ; kiểm tra bằng rà soát mã nguồn và bằng thử API.
- Sinh được cả 4 loại lỗi hàng đợi từ bộ dữ liệu giả lập; mỗi loại hiển thị đủ dữ liệu đối chiếu và đủ hành động cán bộ như mô tả ở [tích hợp](05-tich-hop.md) mục 5.10.
- Khi có lỗi `data_conflict`, thửa đất bị tạm khoá và mọi hồ sơ đang mở trên thửa đó bị tạm dừng, đồng hồ thời hạn dừng đếm.
- Mỗi quyết định xử lý lỗi ghi nhật ký kiểm toán kèm người quyết định và căn cứ.

### M-06 — Ngăn chặn và hạn chế quyền

**Phạm vi:** bảng văn bản ngăn chặn từ 4 nguồn (Thi hành án dân sự, đăng ký thế chấp qua iLIS, lớp quy hoạch, Toà án nhập tay); nhập tay có hai người xác nhận; tác động lên khoản 2, 3, 4 Điều 55; tự tạm dừng hồ sơ đang mở khi có văn bản mới; theo dõi văn bản sắp hết hiệu lực và xác nhận gỡ chặn; hai điểm kiểm lại trước công chứng và trước đăng bộ.

**Phụ thuộc:** M-01, M-02, M-05.

**Màn hình:** Ngăn chặn và hạn chế quyền.

**Tiêu chí hoàn thành đo được:**
- Thêm một văn bản kê biên trên một thửa đất đang có hồ sơ mở: hồ sơ tự chuyển trạng thái tạm dừng, không chờ cán bộ.
- Nhập tay văn bản nguồn Toà án không có hiệu lực chặn cho đến khi người thứ hai xác nhận; cả hai người ghi nhật ký.
- Văn bản hết hiệu lực không tự gỡ chặn; thửa đất chỉ mở lại sau khi cán bộ xác nhận.
- Danh sách văn bản sắp hết hiệu lực trong 30 ngày tới chạy đúng.
- Mọi bản ghi nguồn Toà án gắn `data_source = manual_entry` và hiển thị rõ trên giao diện.
- Hai điểm kiểm lại (`recheck_before_notary`, `recheck_before_registration`) chạy tự động và lưu bản ghi kết quả có thời điểm.

### M-07 — Tra cứu và bản đồ đất đai

**Phạm vi:** tra cứu tin rao bán với bộ lọc theo phường xã, loại đất, giá, diện tích; bản đồ với các lớp thửa rao bán, ranh giới phường xã, quy hoạch, giá theo vùng, ảnh vệ tinh; pin giá và cụm gom thửa; chi tiết thửa đất cho công dân (có che dữ liệu cá nhân); tra giá đất theo bảng giá, hệ số K, 486 vùng giá trị và giá giao dịch thực tế; đồng bộ lớp quy hoạch 22:00 thứ Sáu.

**Phụ thuộc:** M-01, M-02, M-05.

**Màn hình:** Tra cứu tin rao bán; Bản đồ đất đai; Chi tiết thửa đất; Tra giá đất.

**Tiêu chí hoàn thành đo được:**
- Bộ lọc trả kết quả đúng với từng tổ hợp điều kiện; phân trang hoạt động; có trạng thái rỗng, đang tải và lỗi.
- Mỗi lớp bản đồ có chú giải, nguồn dữ liệu và thời điểm cập nhật.
- Chi tiết thửa đất **không** hiển thị thông tin cá nhân chủ sử dụng cho người không có thẩm quyền; kiểm tra bằng gọi API ở trạng thái chưa đăng nhập và ở trạng thái công dân khác.
- Đạt chỉ tiêu hiệu năng ở [phi chức năng](10-phi-chuc-nang.md) mục 10.1 cho tra cứu danh sách và tải lớp bản đồ.
- Mọi thông tin chỉ có trên bản đồ đều truy cập được bằng bàn phím hoặc có dạng danh sách thay thế.
- Lớp ảnh vệ tinh không bật mặc định.

### M-08 — Hồ sơ giao dịch phía công dân

**Phạm vi:** nộp hồ sơ giao dịch **hình thức chuyển nhượng** (chọn thửa, bên nhận, giá, tải giấy tờ) với tự kiểm 4 điều kiện Điều 55 ngay ở bước khai; bốn hình thức còn lại thuộc M-19; lưu nháp; bảng điều khiển công dân (hồ sơ đang xử lý, việc cần làm, thông báo); chi tiết hồ sơ theo 7 bước kèm hạn, giấy tờ, nhật ký, mã xác minh sổ cái; bổ sung hồ sơ trong 15 ngày; rút hồ sơ trước khi công chứng.

**Phụ thuộc:** M-01, M-02, M-03, M-05, M-06.

**Màn hình:** Nộp hồ sơ giao dịch; Bảng điều khiển công dân; Chi tiết hồ sơ (công dân).

**Tiêu chí hoàn thành đo được:**
- Hồ sơ trên thửa đất không đủ một trong 4 điều kiện Điều 55 bị chặn ngay ở bước nộp, kèm nêu rõ điều kiện nào không đạt.
- Hệ thống không yêu cầu nộp giấy tờ nhân thân của hai bên; dữ liệu lấy từ VNeID.
- Việc cần làm và hạn hiển thị đúng ở mỗi bước; quá 15 ngày không bổ sung thì hồ sơ bị trả lại, và thời hạn xử lý dừng đếm trong lúc chờ.
- Rút hồ sơ được trước bước công chứng, và thông báo rõ phí đã nộp không hoàn.
- Mất kết nối giữa lúc nhập không mất dữ liệu đã nhập.

### M-09 — Xử lý hồ sơ phía cán bộ

**Phạm vi:** xử lý hồ sơ **hình thức chuyển nhượng**; danh sách hồ sơ với bộ lọc, phân công và thao tác hàng loạt theo quyền; chi tiết hồ sơ phía quản trị; màn hình xác thực pháp lý kiểm 4 điều kiện Điều 55 với các hành động duyệt, từ chối theo mẫu lý do kèm căn cứ pháp lý, yêu cầu bổ sung, chuyển cán bộ, ghi chú; ký số khi duyệt; duyệt hai cấp với giao dịch trên 10 tỷ đồng; tự phân công theo địa bàn; tự cân đối tải khi một người vượt 120 hồ sơ; đồng hồ thời hạn và cảnh báo quá hạn; tổng quan quản trị.

**Phụ thuộc:** M-01, M-02, M-04, M-05, M-06, M-08.

**Màn hình:** Hồ sơ giao dịch; Chi tiết hồ sơ (quản trị); Xác thực pháp lý; Tổng quan.

**Tiêu chí hoàn thành đo được:**
- Duyệt hồ sơ chỉ thực hiện được khi có chữ ký số hợp lệ; không có đường nào duyệt bằng mật khẩu.
- Giao dịch trên 10 tỷ đồng không hoàn tất bước 3 cho đến khi lãnh đạo đơn vị duyệt thêm.
- Từ chối hồ sơ buộc chọn lý do theo mẫu chuẩn kèm căn cứ pháp lý; công dân nhận được văn bản nêu rõ lý do và được thông báo quyền khiếu nại trong 30 ngày.
- Tự phân công đúng chi nhánh phụ trách phường, xã nơi có đất; hồ sơ chưa xác định được phường, xã nằm ở trạng thái chờ phân công thay vì phân sai.
- Hồ sơ gắn cờ rủi ro đúng với cả bốn quy tắc: khai giá thấp hơn bảng giá trên 10%, sang tay lại dưới 6 tháng, một cá nhân nhận trên 5 thửa trong 12 tháng, giao dịch trên 10 tỷ đồng.
- Mọi thao tác duyệt, từ chối, sửa dữ liệu pháp lý ghi nhật ký kiểm toán và ghi mốc sổ cái, không tắt được.
- Đồng hồ thời hạn tính theo ngày làm việc, đúng với cả bốn bước có thời hạn (1, 3, 1, 10 ngày làm việc).

### M-10 — Tài chính: thanh toán, thuế, tiền cọc, đối soát

**Phạm vi:** adapter `payment_gateway` và webhook; adapter `tax` (bất đồng bộ); adapter `treasury`; khoản phải thu; tiền đặt cọc giữ tại Kho bạc; đối soát 06:00 và 18:00; xử lý lệch khi đối soát và gán thủ công; đề nghị giải ngân và hoàn trả; quy tắc 2 ngày làm việc giải ngân, cảnh báo quá 30 ngày, giữ nguyên tiền tại Kho bạc khi hồ sơ tạm dừng hoặc tranh chấp, không tự hoàn trả (quyết định của người điều hành dự án ngày 10/12/2026, [kế hoạch thực thi](13-ke-hoach-thuc-thi.md) mục 13.2 mã `QD-COC-01`; xử lý tiền cọc sau tạm dừng theo `CC-121`, `CC-30` `[CẦN CHỐT]`), hoàn trả nguyên vẹn khi có lệnh của cán bộ có thẩm quyền; cơ cấu thu ngân sách.

**Phụ thuộc:** M-01, M-08, M-09. Phụ thuộc bên ngoài: tài liệu kết nối của Cổng thanh toán Dịch vụ công quốc gia, Kho bạc Nhà nước và Chi cục Thuế.

**Màn hình:** Thanh toán; Tài chính và đặt cọc.

**Tiêu chí hoàn thành đo được:**
- Webhook thanh toán idempotent: gửi lại cùng thông báo không tạo bản ghi thu thứ hai.
- Khoản thu chỉ chuyển sang trạng thái đã đối soát sau khi khớp sao kê Kho bạc, không chỉ dựa vào webhook.
- Sàn không có endpoint nào rút tiền; giải ngân và hoàn trả chỉ sinh đề nghị gửi Kho bạc.
- Lệch khi đối soát sinh bản ghi `e_treasury_ref`; gán thủ công ghi căn cứ và ghi nhật ký; không gán được khi không có dòng sao kê đối ứng.
- Mốc 30 ngày giữ cọc tính từ thời điểm tiền vào tài khoản Kho bạc theo sao kê.
- Giao dịch dừng do tranh chấp: hệ thống không tự giải ngân cho bên nào, tiền ở trạng thái giữ nguyên.
- Gọi `tax` không chặn phản hồi của công dân; màn hình hiển thị trạng thái chờ cơ quan thuế.

### M-11 — Công chứng và đăng bộ

**Phạm vi:** adapter `notary`; chuyển hồ sơ sang tổ chức công chứng kèm kết quả kiểm Điều 55 và kết quả kiểm lại ngăn chặn; nhận hợp đồng đã công chứng và kiểm tra chữ ký số; bước đăng bộ, sang tên, cấp Giấy chứng nhận mới trong 10 ngày làm việc; ghi trả biến động về iLIS.

**Phụ thuộc:** M-05, M-06, M-09, M-10. Phụ thuộc bên ngoài: tài liệu liên thông công chứng của Sở Tư pháp; quyết định về chiều ghi trả iLIS.

**Màn hình:** không thêm màn hình mới; mở rộng Chi tiết hồ sơ ở cả hai cổng.

**Tiêu chí hoàn thành đo được:**
- Không gửi được hồ sơ sang công chứng khi thửa đất đang bị ngăn chặn hoặc đang bị tạm khoá giao dịch.
- Kiểm lại ngăn chặn chạy ngay trước khi gửi, và kết quả kèm thời điểm gửi sang tổ chức công chứng.
- Hợp đồng nhận về được kiểm tra chữ ký số; kết quả kiểm tra lưu lại kèm chuỗi chứng thư và dấu thời gian.
- Kiểm lại ngăn chặn lần hai chạy trước bước đăng bộ.
- Kết quả đăng bộ ghi trả iLIS (hoặc tạo nhiệm vụ đối chiếu lại nếu không được phép ghi), không ghi đè dữ liệu khác.

### M-12 — Nhật ký kiểm toán và ghi mốc sổ cái

**Phạm vi:** nhật ký kiểm toán chỉ thêm, chuỗi băm, bộ lọc theo nhóm hành động; cảnh báo bảo mật theo ba mẫu đã thiết kế; **lớp sổ cái thứ nhất của lộ trình** — bảng `transaction_hash_chain` trong PostgreSQL, mỗi bản ghi chứa hash bản ghi trước, cộng tác vụ định kỳ kiểm toàn vẹn chuỗi; ký số PKI qua tổ chức chứng thực được công nhận theo Nghị định 130/2018/NĐ-CP và dấu thời gian TSA theo RFC 3161; ghi mốc sổ cái bất đồng bộ qua hàng đợi, xử lý khi sổ cái không khả dụng; mã xác minh cho công dân và chức năng kiểm tra lại. Phần mạng Hyperledger Besu và việc chuyển lớp sổ cái nằm ở **M-23**; M-12 chỉ chịu trách nhiệm cho `blockchain-service` và giao diện phía người dùng của sổ cái.

**Phụ thuộc:** M-01. Dùng bởi mọi module khác, nên khung phải có từ M-01 và module này hoàn thiện phần giao diện và phần kiểm tra lại. M-23 phụ thuộc M-12: phải có interface và lớp thứ nhất chạy đúng trước khi gắn Besu vào.

**Màn hình:** Nhật ký kiểm toán và bảo mật.

**Tiêu chí hoàn thành đo được:**
- Không có đường nào `UPDATE` hoặc `DELETE` trên bảng nhật ký; tài khoản cơ sở dữ liệu của ứng dụng chỉ có `INSERT` và `SELECT`.
- Sửa một bản ghi nhật ký trực tiếp trong cơ sở dữ liệu làm vỡ chuỗi băm và tác vụ kiểm tra phát hiện được.
- Ba mẫu cảnh báo bảo mật sinh đúng: 5 lần đăng nhập sai, đăng nhập ngoài giờ từ IP lạ, kết xuất hàng loạt bất thường.
- **Sổ cái không khả dụng** (mất kết nối, lớp sổ cái đang bảo trì): nghiệp vụ vẫn chạy bình thường, bản ghi ở trạng thái chờ ghi mốc, giao diện hiển thị "đang chờ ghi mốc" chứ không hiển thị mã giả; khi sổ cái trở lại thì ghi mốc hết theo thứ tự thời gian quyết định. Phân biệt rõ với việc **tắt ghi mốc**: không có cờ cấu hình, biến môi trường hay đường mã nguồn nào tắt được việc ghi mốc đối với thao tác duyệt, từ chối và sửa dữ liệu pháp lý; chứng minh bằng một phép thử khẳng định rằng mọi đường chuyển trạng thái loại đó đều sinh một bản ghi chờ ghi mốc.
- Đổi phần hiện thực của Blockchain Service bằng cấu hình, không sửa mã nghiệp vụ: chạy đúng với lớp chuỗi băm nội bộ và với một lớp giả lập thứ hai.
- Mỗi quyết định hành chính có dấu thời gian TSA theo RFC 3161 và chữ ký số kiểm tra lại được cùng chuỗi chứng thư.
- Công dân tra được mã xác minh và kết quả kiểm tra khớp.
- Nhật ký không chứa dữ liệu cá nhân nguyên bản; kiểm tra bằng rà soát mẫu bản ghi.

### M-13 — Cấu hình hệ thống

**Phạm vi:** thời hạn từng bước; ngưỡng kiểm soát; quy tắc tự động; bảng giá đất, hệ số K, 486 vùng giá trị, nhập bảng giá kỳ mới; biểu mẫu và văn bản theo phiên bản; mẫu thông báo gửi công dân; lịch sử thay đổi cấu hình; cơ chế không áp dụng hồi tố.

**Phụ thuộc:** M-01, M-02, M-04.

**Màn hình:** Cài đặt (các tab ngoài tab danh mục hành chính thuộc M-02).

**Tiêu chí hoàn thành đo được:**
- Đổi một thời hạn hoặc một ngưỡng: hồ sơ **đã nộp** vẫn xử lý theo giá trị cũ; hồ sơ nộp sau đó theo giá trị mới. Kiểm tra bằng một hồ sơ nộp trước và một hồ sơ nộp sau.
- Mỗi thay đổi cấu hình ghi nhật ký kiểm toán kèm người thực hiện; lịch sử thay đổi xem lại được.
- Nhập bảng giá kỳ mới không cần sửa mã nguồn; tra lại được giá của một kỳ cũ.
- Không có giá trị nào trong bảng 12 điểm tham số hoá ở [phi chức năng](10-phi-chuc-nang.md) mục 10.8 còn viết cứng trong mã nguồn.

### M-14 — Báo cáo và thống kê

**Phạm vi:** đường dẫn dữ liệu từ PostgreSQL sang ClickHouse đã khử nhận dạng; báo cáo theo khoảng thời gian, địa bàn (gồm cả lọc theo địa bàn trước sắp xếp), loại giao dịch; chỉ số khối lượng, giá trị, thời gian xử lý, tỷ lệ đạt điều kiện Điều 55; xu hướng 12 tháng; xếp hạng theo phường, xã; kết xuất Excel và PDF kèm kiểm soát ngưỡng 500 bản ghi và đóng dấu người kết xuất.

**Phụ thuộc:** M-01, M-02, M-04, M-09.

**Màn hình:** Báo cáo và thống kê.

**Tiêu chí hoàn thành đo được:**
- Dữ liệu trong ClickHouse không chứa họ tên, số định danh cá nhân, ngày sinh, địa chỉ chi tiết; kiểm tra bằng rà soát lược đồ.
- Lọc theo địa bàn trước sắp xếp trả kết quả đúng, dựa trên danh mục hành chính theo phiên bản.
- Kết xuất trên 500 bản ghi chuyển sang chờ phê duyệt; tệp sinh ra mang dấu nhận dạng người kết xuất.
- Số liệu báo cáo khớp với số liệu đếm trực tiếp trên cơ sở dữ liệu nghiệp vụ, sai lệch bằng 0 với một kỳ đã đóng.
- Đạt chỉ tiêu hiệu năng báo cáo ở [phi chức năng](10-phi-chuc-nang.md) mục 10.1.

### M-15 — Bảng điều khiển tích hợp

**Phạm vi:** `integration_endpoint`, `sync_job`, `sync_error_queue`; màn hình trạng thái 8 đầu nối, độ trễ, lịch đồng bộ, hàng đợi lỗi; chạy đồng bộ thủ công; nhật ký gọi API; cảnh báo độ trễ vượt 1.000 ms; chính sách thử lại theo phân loại lỗi.

**Phụ thuộc:** M-01, M-05, M-06, M-10.

**Màn hình:** Tích hợp hệ thống.

**Tiêu chí hoàn thành đo được:**
- 8 đầu nối hiển thị đúng trạng thái, gồm 2 đầu nối ở trạng thái chưa kết nối.
- Mô phỏng từng loại lỗi (`transport`, `rate_limit`, `auth`, `contract`, `data_conflict`): số lần thử lại và khoảng giãn cách đúng chính sách; chỉ `data_conflict` vào hàng đợi cán bộ.
- Lịch đồng bộ chạy đúng 5 mốc: 02:00 hằng ngày, mỗi 2 giờ, 06:00 và 18:00, 22:00 thứ Sáu, realtime.
- Một `sync_job` theo lịch không chạy đúng giờ sinh cảnh báo.
- Nhật ký gọi API không chứa thân thông điệp.

### M-16 — Phản ánh, kiến nghị, khiếu nại

**Phạm vi:** 3 loại với thời hạn khác nhau (khiếu nại 30 ngày, phản ánh và kiến nghị 15 ngày, tố cáo 30 ngày); luồng tiếp nhận, phân công, trả lời; theo dõi thời hạn trả lời; liên kết với hồ sơ bị khiếu nại.

**Phụ thuộc:** M-01, M-03, M-04, M-09.

**Màn hình:** Phản ánh, kiến nghị, khiếu nại.

**Tiêu chí hoàn thành đo được:**
- Ba loại có ba thời hạn riêng, đếm đúng.
- Khiếu nại gắn được với hồ sơ bị từ chối, và truy được quyết định từ chối cùng căn cứ pháp lý.
- Sắp hết thời hạn trả lời thì cảnh báo cán bộ phụ trách và lãnh đạo.

### M-17 — Trang công khai và nội dung hướng dẫn

**Phạm vi:** trang chủ (ảnh thực tế về Cần Thơ, ô tra cứu, tin mới, số liệu công khai); hướng dẫn và thủ tục với thành phần hồ sơ, thời hạn, phí của từng thủ tục hành chính, câu hỏi thường gặp, điểm tiếp nhận; quản trị nội dung các trang này.

**Phụ thuộc:** M-01, M-02, M-07.

**Màn hình:** Trang chủ; Hướng dẫn và thủ tục.

**Tiêu chí hoàn thành đo được:**
- Số liệu trên trang chủ lấy từ dữ liệu thật, không phải số viết cứng; áp ngưỡng tối thiểu khi công bố theo [phi chức năng](10-phi-chuc-nang.md) mục 10.5.
- Nội dung hướng dẫn sửa được qua quản trị, không sửa mã nguồn.
- Không có quốc huy, con dấu hoặc logo cơ quan tự tạo; không có thông tin bảo trợ chưa xác thực.
- Trang chủ không có hero chiếm toàn màn hình, đạt checklist Anti AI Slop.

### M-18 — Bản điện thoại cho công dân

**Phạm vi:** 15 màn hình bản điện thoại với 5 tab (Trang chủ, Tra cứu, Thửa đất, Hồ sơ, Tài khoản); tối ưu băng thông thấp; vùng chạm 44px; cỡ chữ sàn 13px.

**Phụ thuộc:** các module nghiệp vụ tương ứng đã xong (M-03, M-05, M-07, M-08, M-10, M-16, M-17).

**Màn hình:** 15 màn hình M-Main, M-Login, M-Search, M-MapSearch, M-PropertyDetail, M-CitizenDashboard, M-MyParcels, M-SubmitTransaction, M-CitizenCaseDetail, M-Payment, M-LandPriceLookup, M-Guide, M-Complaints, M-Account, M-Legal.

**Tiêu chí hoàn thành đo được:**
- Mọi phần tử bấm được có vùng chạm tối thiểu 44×44px; đo bằng công cụ.
- Không còn cỡ chữ dưới 13px (xem `[CẦN CHỐT]` ở [design system](08-design-system.md) mục 8.7).
- Bản điện thoại tổ chức lại nội dung theo tác vụ, không phải thu nhỏ bản máy tính.
- Dùng được ở mức băng thông thấp theo chỉ tiêu ở [phi chức năng](10-phi-chuc-nang.md) mục 10.7.

### M-19 — Bốn hình thức giao dịch ngoài chuyển nhượng

**Phạm vi:** tặng cho, thừa kế, thế chấp, cho thuê. Cụ thể: mở rộng máy trạng thái theo `case_type` (bỏ bước 4 và bước 5 với các hình thức này); bảng `case_mortgage_detail`, `case_lease_detail`, `case_inheritance_detail`; các vai mới trong `case_party` kèm tỷ lệ hoặc diện tích phần nhận cho thừa kế nhiều người nhận; danh mục giấy tờ riêng từng hình thức trong `document_type`; **ma trận tương thích `transaction_type_compatibility` và các trigger thực thi ở cơ sở dữ liệu**; mở rộng màn hình nộp hồ sơ và màn hình xác thực pháp lý theo hình thức; khoản thu và nghĩa vụ tài chính riêng từng hình thức.

**Phụ thuộc:** M-08 và M-09 đã chạy đúng với chuyển nhượng. Lý do: máy trạng thái, ký số, phân công, đếm thời hạn và ghi nhật ký phải đúng trên một hình thức trước khi nhân ra năm hình thức, nếu không sẽ phải sửa năm chỗ cho mỗi lỗi nền. M-10 cho phần nghĩa vụ tài chính.

**Màn hình:** không thêm màn hình mới. Màn hình Nộp hồ sơ giao dịch, Chi tiết hồ sơ (hai cổng) và Xác thực pháp lý nhận thêm các khối theo hình thức.

**Tiêu chí hoàn thành đo được:**
- Mỗi hình thức chạy được đầu-cuối trên dữ liệu giả lập, đúng theo bảng so sánh bước ở [nghiệp vụ](01-nghiep-vu.md) mục 1.
- Hồ sơ thế chấp và cho thuê **không** sinh tin rao bán và **không** sinh tiền đặt cọc; gọi API tạo cọc trên hồ sơ đó bị từ chối.
- Hồ sơ thừa kế với ba người nhận: tổng tỷ lệ phần nhận khác 100% bị chặn ở bước gửi, nêu rõ tổng đang là bao nhiêu.
- Thời hạn thuê vượt thời hạn sử dụng đất còn lại bị chặn, nêu rõ hai mốc thời gian.
- Hồ sơ thế chấp một phần không ghi diện tích và mô tả phần đó thì không lưu được.
- Ma trận tương thích chạy đúng với **cả 25 cặp**: kiểm bằng cách mở một hồ sơ của từng hình thức rồi thử mở thêm lần lượt năm hình thức, so với bảng ở [nghiệp vụ](01-nghiep-vu.md) mục 3.4.
- Ràng buộc tương thích chặn được **hai hồ sơ nộp đồng thời**: kiểm bằng hai yêu cầu song song trên cùng một thửa đất, một yêu cầu phải thất bại với mã lỗi nghiệp vụ, không phải lỗi 500.
- Xoá một dòng của bảng `transaction_type_compatibility` làm hệ thống **chặn** hồ sơ liên quan, không phải cho qua.
- Danh mục giấy tờ của từng hình thức đọc từ cấu hình; đổi danh mục không cần sửa mã nguồn.

### M-20 — Quản trị hệ thống và chất lượng dữ liệu

Thuộc nhóm chín nhóm chức năng trước đây thiếu thiết kế, nay trong phạm vi.

**Phạm vi, 6 màn hình:** quản lý bản đồ chuyển đổi địa chỉ (công cụ xử lý `e_addr_unresolved`); nhật ký gọi đầu nối; quản lý biểu mẫu và văn bản theo phiên bản; quản lý mẫu thông báo gửi công dân; quản lý phiên và thiết bị của cán bộ; màn hình chất lượng dữ liệu (số thửa thiếu hình học, thiếu thông tin Giấy chứng nhận, địa chỉ chưa chuyển đổi được, bản ghi lệch theo từng loại, xu hướng theo thời gian).

**Phụ thuộc:** M-02 và M-05 cho bản đồ chuyển đổi địa chỉ và chất lượng dữ liệu; M-04 cho phiên và thiết bị; M-13 cho biểu mẫu và mẫu thông báo; M-15 cho nhật ký gọi đầu nối.

**Tiêu chí hoàn thành đo được:**
- Một địa chỉ cũ tách vào nhiều đơn vị mới: cán bộ chọn được đơn vị trên màn hình, quyết định ghi nhật ký kiểm toán kèm căn cứ, thửa đất ra khỏi trạng thái tạm khoá.
- Nhật ký gọi đầu nối **không chứa thân thông điệp** và không chứa dữ liệu cá nhân.
- Sửa một biểu mẫu sinh phiên bản mới, không ghi đè bản cũ; hồ sơ đã nộp vẫn in ra bản đúng phiên bản lúc nộp.
- Cán bộ thấy được danh sách phiên đang mở của chính mình; quản trị thấy được của mọi tài khoản và huỷ được một phiên; huỷ phiên có hiệu lực ngay.
- Số liệu trên màn hình chất lượng dữ liệu khớp với đếm trực tiếp trên cơ sở dữ liệu, sai lệch bằng 0.

### M-21 — Quyền của chủ thể dữ liệu, lưu trữ và nội dung công khai

Thuộc nhóm chín nhóm chức năng trước đây thiếu thiết kế, nay trong phạm vi.

**Phạm vi, 9 màn hình:** trang tra cứu mã xác minh sổ cái cho công dân; tiếp nhận và xử lý yêu cầu của chủ thể dữ liệu, gồm danh sách yêu cầu và màn hình xử lý một yêu cầu; quản lý chính sách thời hạn lưu trữ và danh sách chờ xét tiêu huỷ; chuyên trang tin tức và thông báo chính thức, gồm danh sách tin, chi tiết tin, quản trị danh sách tin, soạn và duyệt tin có đặt lịch công bố và gỡ tin.

**Phụ thuộc:** M-12 cho mã xác minh sổ cái; M-03 và M-04 cho yêu cầu của chủ thể dữ liệu; M-17 cho nội dung công khai.

**Tiêu chí hoàn thành đo được:**
- Công dân nhập mã xác minh của một quyết định và nhận lại kết quả kiểm khớp, không cần đăng nhập; mã sai thì nói rõ là không khớp, không hiển thị nội dung hồ sơ.
- Yêu cầu xoá dữ liệu của công dân đến được hàng việc của cán bộ, có thời hạn trả lời đếm đúng, và văn bản trả lời nêu rõ ngoại lệ lưu trữ nhà nước khi từ chối.
- Hết thời hạn lưu trữ, bản ghi vào danh sách chờ xét tiêu huỷ chứ **không tự xoá**; mỗi lần xét có người quyết định và ghi nhật ký.
- Đặt lịch công bố một thông báo chính thức: tin xuất hiện đúng thời điểm, và lưu lại được bằng chứng đã công bố từ thời điểm nào tới thời điểm nào.
- Thông báo sửa đổi điều khoản công bố trước 15 ngày theo [bảo mật](09-bao-mat.md); hệ thống chặn công bố điều khoản mới sớm hơn mốc đó.

### M-22 — Khả năng nhân bản sang địa phương khác

Yêu cầu hợp đồng, không phải việc làm thêm nếu còn thời gian.

**Phạm vi:** rà soát và loại mọi giả định cứng về Cần Thơ trong mã nguồn, cấu hình, biểu mẫu, dữ liệu khởi tạo; bộ dữ liệu của **một địa phương thứ hai** để kiểm thử; quy trình dựng một bản triển khai mới gồm các bước nạp dữ liệu theo tỉnh ở [mô hình dữ liệu](03-mo-hinh-du-lieu.md) mục 15; tài liệu triển khai cho bản mới.

**Phụ thuộc:** chạy xuyên suốt dự án, không phải một pha ở cuối. Mỗi module khi hoàn thành phải không thêm giả định cứng mới. Kiểm thử nhân bản chạy được khi đã có M-02, M-05, M-07, M-08, M-09.

**Màn hình:** không có màn hình riêng.

**Tiêu chí hoàn thành đo được:**
- Dựng được một bản triển khai bằng bộ dữ liệu của địa phương thứ hai **mà không sửa một dòng mã nguồn nào** và không sửa lược đồ cơ sở dữ liệu; chỉ nạp dữ liệu và đổi cấu hình.
- Số đơn vị hành chính, số chi nhánh đăng ký, tiền tố mã hồ sơ, số vùng giá trị của bản thứ hai khác bản Cần Thơ, và hệ thống chạy đúng.
- Mã hồ sơ của bản thứ hai mang tiền tố của địa phương đó, và ràng buộc dạng mã không chặn.
- Tra cứu địa chỉ cũ của bản thứ hai chạy đúng theo danh mục hành chính của địa phương đó.
- Không có giá trị nào trong 12 điểm phải tham số hoá ở [phi chức năng](10-phi-chuc-nang.md) mục 10.8 còn viết cứng; chứng minh bằng bản triển khai thứ hai, không chỉ bằng rà soát mã nguồn.
- Biểu mẫu, văn bản trả lời, tệp kết xuất của bản thứ hai không còn chữ nào về Cần Thơ.

`[CẦN CHỐT]` Địa phương thứ hai dùng để kiểm thử là tỉnh nào, và lấy dữ liệu danh mục hành chính, chi nhánh đăng ký, bảng giá đất ở đâu. Nếu không có dữ liệu thật của một tỉnh khác thì phải dựng bộ dữ liệu giả lập của một tỉnh giả định, và việc đó phải nằm trong khối lượng công việc. Ai trả lời: chủ đầu tư.

### M-23 — Mạng Hyperledger Besu cấp thành phố

Khối công việc này **không chỉ là lập trình**: phần lớn khối lượng là hạ tầng, đào tạo và thủ tục hành chính. Nó có mã riêng để không bị lẫn vào M-12 và để theo dõi được bằng mốc riêng.

**Phạm vi:**
- **Pha 1:** dựng **Besu testnet bốn node** (bốn validator cộng một boot node theo topology bản chốt, đồng thuận IBFT 2.0), cấu hình genesis, cấu hình mạng và giám sát node; viết và kiểm thử smart contract Solidity cho việc ghi mốc; **đào tạo vận hành node cho bốn cơ quan** gồm dựng lại node, nâng cấp phiên bản, đọc chỉ số, xử lý node mất đồng bộ; **quản lý khoá validator** gồm cách sinh, cách giữ, cách sao lưu, cách thay khoá và ai được thay; làm thủ tục xin **văn bản chỉ đạo của UBND thành phố** và **ban hành quy chế vận hành chung** (`CC-102`), xác nhận bốn cơ quan vận hành validator (`CC-101`).
- **Pha 2a:** đưa Besu lên môi trường thật; ghi song song với chuỗi băm nội bộ là bản chính, Besu là bản thứ hai; công cụ đối chiếu hai lớp và báo cáo lệch.
- **Pha 2b:** chuyển đổi Besu thành bản chính, chuỗi băm nội bộ thành bản dự phòng; diễn tập tình huống mất một node và mất hai node.
- **Pha 3 trở đi, ngoài phạm vi giai đoạn 1 nhưng phải không chặn:** đường migrate sang NDAChain (deploy lại smart contract, đối chiếu và ghi lại lịch sử, đổi điểm kết nối và mã chuỗi), Besu giữ làm node lưu trữ lịch sử.

**Phụ thuộc:** M-01 (pattern Adapter/Strategy của Blockchain Service) và M-12 (lớp sổ cái thứ nhất chạy đúng). Phụ thuộc bên ngoài: `CC-101` và `CC-102`. Không có hai câu trả lời đó thì dựng được testnet bằng node do đơn vị thực hiện tự vận hành, nhưng **không lên được môi trường thật**, vì mạng ở môi trường thật đòi hỏi mỗi validator do một cơ quan vận hành.

**Màn hình:** không có màn hình nghiệp vụ mới. Trạng thái node và tình trạng ghi mốc hiển thị trên màn hình Tích hợp hệ thống (M-15) và màn hình Nhật ký kiểm toán và bảo mật (M-12).

**Tiêu chí hoàn thành đo được:**
- Bốn validator và một boot node chạy, mỗi validator đạt cấu hình tối thiểu theo bản chốt (4 vCPU, 16 GB RAM, 500 GB SSD, Besu v24.x); boot node **không tham gia đồng thuận**.
- Diễn tập đồng thuận: tắt một validator, mạng vẫn ghi được khối; tắt hai validator, mạng dừng ghi và hệ thống chuyển sang trạng thái chờ ghi mốc chứ không mất bản ghi nào và không chặn nghiệp vụ.
- Smart contract ghi mốc có bộ kiểm thử tự động; mã ghi mốc tra lại được từ trang tra cứu mã xác minh của công dân.
- Ghi song song ở Pha 2a: 100% bản ghi mốc có mặt ở cả hai lớp trong một chu kỳ đối chiếu; báo cáo lệch bằng không trước khi chuyển đổi.
- Sau chuyển đổi ở Pha 2b: hoàn nguyên được về lớp chuỗi băm nội bộ bằng cấu hình, trong một mốc thời gian đã diễn tập và có biên bản.
- Mỗi cơ quan vận hành node có **ít nhất hai người** đã qua đào tạo, có biên bản đào tạo và một tài liệu vận hành node bằng tiếng Việt; người vận hành tự dựng lại được một node từ đầu trong buổi kiểm tra.
- Khoá validator: có quy trình sinh, giữ, sao lưu và thay khoá đã được bộ phận an toàn thông tin của Sở thông qua; khoá không nằm trong mã nguồn, không nằm trong ảnh máy ảo, có diễn tập thay khoá một validator.
- **Văn bản chỉ đạo của UBND thành phố đã ban hành** và **quy chế vận hành chung đã ban hành** trước khi Besu lên môi trường thật ở Pha 2a. Đây là điều kiện hành chính bắt buộc theo bản chốt, không phải việc làm song song cho đủ thủ tục.

`[CẦN CHỐT]` Chi phí hạ tầng của mạng sổ cái do ai chi và chi theo đầu mục nào: mỗi cơ quan tự bố trí máy ảo và nhân lực cho validator của mình, hay dự án bố trí tập trung rồi giao cho cơ quan vận hành. Bản chốt nêu mức khoảng 100–200 USD một tháng cho mỗi node nếu dùng cloud, tổng hạ tầng khoảng 500–1.000 USD một tháng, chưa tính nhân sự; nhưng ai chi thì chưa có câu trả lời. Ai trả lời: chủ đầu tư, cùng UBND thành phố Cần Thơ trong văn bản chỉ đạo ở `CC-102`.

## 11.2. Thứ tự xây dựng đề xuất

Thứ tự: **M-01 → M-02 → M-03 và M-04 (song song) → M-05 → M-06 → M-07 → M-08 → M-09 → M-10 → M-11 → M-19 → M-12 (phần giao diện) → M-13 → M-20 → M-14 → M-15 → M-16 → M-17 → M-21 → M-18.** M-22 (khả năng nhân bản) chạy xuyên suốt, không có vị trí riêng trong hàng. M-23 (mạng Hyperledger Besu cấp thành phố) cũng không nằm trong hàng tuần tự: nó đi theo lộ trình sổ cái ở mục 11.4a, bắt đầu ngay từ Pha 1 song song với các khối nghiệp vụ đầu tiên.

Lý giải từng bước chuyển, theo nguyên tắc nền móng trước:

**Vì sao M-02 (danh mục hành chính) trước mọi thứ nghiệp vụ.** Mọi thực thể trong hệ thống đều gắn với một phường, xã: thửa đất, hồ sơ, phạm vi dữ liệu của cán bộ, chi nhánh phụ trách, bảng giá đất, báo cáo. Nếu làm danh mục sau, mọi module đã làm đều phải sửa. Thêm nữa, do Cần Thơ đã bỏ cấp huyện từ 01/7/2025 và hợp nhất với Hậu Giang và Sóc Trăng, hệ thống **buộc** phải lưu danh mục theo phiên bản ngay từ đầu để tra được địa chỉ cũ trên Giấy chứng nhận cấp trước thời điểm đó. Cơ chế này không thể thêm sau mà không làm lại mô hình dữ liệu.

**Vì sao M-03 (VNeID) sớm và song song M-04 (phân quyền).** VNeID là cách đăng nhập duy nhất của công dân, nên không có nó thì không kiểm thử được bất cứ luồng nào của công dân. Đây cũng là đầu nối cần nhiều thời gian xin phép kết nối nhất, nên phải khởi động sớm. M-04 độc lập với M-03 về mặt kỹ thuật (cán bộ đăng nhập theo cách khác) nên làm song song được, và phải có trước khi làm dữ liệu thửa đất, vì phạm vi dữ liệu theo đơn vị hành chính là biện pháp bảo vệ quan trọng nhất của hệ thống.

**Vì sao M-05 (đồng bộ iLIS) trước mọi thứ về hồ sơ giao dịch.** iLIS là nguồn dữ liệu gốc. Không có dữ liệu thửa đất thì không nộp được hồ sơ, không kiểm được 4 điều kiện Điều 55, không dựng được bản đồ, không tính được giá. Nguyên tắc "sàn không ghi đè iLIS" và cơ chế tạm khoá giao dịch khi lệch dữ liệu là nguyên tắc nền, phải cài vào tầng dữ liệu trước khi có nghiệp vụ đè lên.

**Vì sao M-06 (ngăn chặn) trước M-08 và M-09.** Hai trong bốn điều kiện Điều 55 phụ thuộc văn bản ngăn chặn. Tự kiểm 4 điều kiện ở bước nộp hồ sơ cần dữ liệu ngăn chặn đã có.

**Vì sao M-07 (tra cứu, bản đồ) trước M-08.** Nộp hồ sơ bắt đầu bằng chọn thửa đất, nên cần tra cứu và chi tiết thửa đất. Ngoài ra M-07 là phần dùng được thật đầu tiên cho công dân, giao được sớm.

**Vì sao M-08 trước M-09.** Phải có hồ sơ mới có việc cho cán bộ xử lý. Làm ngược lại thì phải tạo hồ sơ bằng dữ liệu nhập tay vào cơ sở dữ liệu, kiểm thử không phản ánh thực tế.

**Vì sao M-10 (tài chính) sau M-09.** Khoản thu và tiền cọc gắn với trạng thái hồ sơ: thu phí ở bước nào, đặt cọc ở bước 5, giải ngân sau khi hợp đồng công chứng. Không có luồng hồ sơ thì không có mốc để gắn.

**Vì sao M-11 (công chứng, đăng bộ) gần cuối.** Đây là hai bước cuối của quy trình 7 bước, và là bước phụ thuộc nhiều nhất vào đối tác bên ngoài (Sở Tư pháp cho công chứng, VNPT cho chiều ghi trả iLIS). Làm cuối để có thời gian hoàn tất thủ tục kết nối.

**Vì sao M-12 (nhật ký, sổ cái) có khung ở M-01 nhưng hoàn thiện ở đây.** Khung ghi nhật ký và ghi mốc phải có từ M-01, vì mọi module đều ghi vào đó và thêm sau thì sẽ thiếu nhật ký cho những hành vi đã làm. Phần giao diện nhật ký, cảnh báo bảo mật và kiểm tra lại mã xác minh thì làm sau khi đã có hành vi thật để xem.

**Vì sao M-13 (cấu hình) sau phần nghiệp vụ.** Cấu hình hoá một quy tắc đòi hỏi biết quy tắc đó hoạt động thế nào. Nhưng chú ý: giá trị cấu hình (thời hạn, ngưỡng) phải đọc từ cấu hình **ngay từ khi làm module nghiệp vụ**, không viết cứng rồi sửa sau. M-13 là phần giao diện quản trị và lịch sử thay đổi, không phải phần đưa giá trị ra ngoài mã nguồn.

**Vì sao M-14 (báo cáo) sau cùng nhóm nghiệp vụ.** Báo cáo đọc dữ liệu đã có. Làm sớm thì báo cáo trên dữ liệu rỗng, không kiểm thử được gì.

**Vì sao M-19 (bốn hình thức còn lại) sau M-11, không làm song song với chuyển nhượng.** Chuyển nhượng vẫn làm trước. Năm hình thức dùng chung máy trạng thái, chung cơ chế ký số, chung phân công, chung đếm thời hạn và chung nhật ký; mỗi lỗi ở tầng nền sẽ phải sửa năm chỗ nếu làm song song. Chỉ bắt đầu M-19 khi quy trình chuyển nhượng đã chạy đúng đầu-cuối trên dữ liệu giả lập, gồm cả các nhánh từ chối, bổ sung, tạm dừng. Ngoại lệ: **ma trận tương thích và các trigger thực thi ở cơ sở dữ liệu phải có từ M-08**, dù lúc đó chỉ có một hình thức, vì thêm ràng buộc này sau khi đã có hồ sơ thật nghĩa là phải làm sạch dữ liệu đang vi phạm.

**Vì sao M-20 sau M-13 và M-21 sau M-17.** Hai module này là màn hình quản trị và màn hình nội dung cho những cơ chế đã có ở các module trước: biểu mẫu và mẫu thông báo là dữ liệu của M-13, phiên cán bộ là của M-04, nhật ký gọi đầu nối là của M-15, mã xác minh sổ cái là của M-12, trang nội dung là của M-17. Làm trước thì không có gì để hiển thị.

**Vì sao M-22 (nhân bản) không ở cuối.** Loại một giả định cứng ngay khi viết thì gần như không mất công; loại sau khi đã có mười tám module viết dựa trên nó thì phải sửa khắp nơi. Kiểm thử bằng bộ dữ liệu địa phương thứ hai chạy được từ khi có M-07, và phải chạy lại ở mỗi lần giao, không để đến đợt nghiệm thu mới phát hiện.

**Vì sao M-23 (mạng Besu) bắt đầu sớm dù giá trị của nó chỉ đến ở cuối.** Ba phần việc của M-23 có thời gian chờ dài và không rút ngắn được bằng cách tăng người: văn bản chỉ đạo của UBND thành phố, quy chế vận hành chung, và việc bốn cơ quan bố trí được người vận hành node rồi qua đào tạo. Nếu để đến khi phần nghiệp vụ xong mới khởi động thì mạng Besu không thể lên môi trường thật trong giai đoạn này, và hệ thống chỉ còn lớp chuỗi băm nội bộ, tức là không có xác nhận phân tán giữa các cơ quan như bản chốt đặt ra. Ngược lại, khởi động sớm gần như không mất công của đội lập trình, vì phần kỹ thuật của Pha 1 chỉ là dựng testnet và viết smart contract ghi mốc, còn phần nặng là thủ tục và đào tạo do đơn vị khác làm.

**Vì sao M-18 (bản điện thoại) cuối.** Bản điện thoại dùng cùng API với bản máy tính. Làm sau khi API đã ổn định tránh phải sửa hai lần.

## 11.3. Sơ đồ phụ thuộc module

```mermaid
graph TD
    M01["M-01 Nền tảng kỹ thuật"]
    M02["M-02 Danh mục hành chính"]
    M03["M-03 VNeID và tài khoản"]
    M04["M-04 Người dùng, phân quyền"]
    M05["M-05 Đồng bộ iLIS, thửa đất"]
    M06["M-06 Ngăn chặn, hạn chế quyền"]
    M07["M-07 Tra cứu và bản đồ"]
    M08["M-08 Hồ sơ phía công dân"]
    M09["M-09 Xử lý hồ sơ phía cán bộ"]
    M10["M-10 Tài chính, cọc, đối soát"]
    M11["M-11 Công chứng và đăng bộ"]
    M12["M-12 Nhật ký và sổ cái"]
    M13["M-13 Cấu hình hệ thống"]
    M14["M-14 Báo cáo, thống kê"]
    M15["M-15 Bảng điều khiển tích hợp"]
    M16["M-16 Phản ánh, khiếu nại"]
    M17["M-17 Trang công khai, hướng dẫn"]
    M18["M-18 Bản điện thoại công dân"]
    M19["M-19 Bốn hình thức giao dịch còn lại"]
    M20["M-20 Quản trị và chất lượng dữ liệu"]
    M21["M-21 Chủ thể dữ liệu, lưu trữ, nội dung"]
    M23["M-23 Mạng Besu cấp thành phố"]

    M01 --> M02
    M01 --> M03
    M01 --> M04
    M01 --> M12
    M02 --> M04
    M02 --> M05
    M02 --> M07
    M02 --> M13
    M02 --> M17
    M04 --> M05
    M04 --> M13
    M04 --> M14
    M04 --> M16
    M05 --> M06
    M05 --> M07
    M05 --> M08
    M05 --> M11
    M05 --> M15
    M06 --> M08
    M06 --> M09
    M06 --> M11
    M06 --> M15
    M03 --> M08
    M03 --> M16
    M03 --> M18
    M07 --> M08
    M07 --> M17
    M07 --> M18
    M08 --> M09
    M08 --> M18
    M09 --> M10
    M09 --> M11
    M09 --> M14
    M09 --> M16
    M10 --> M11
    M10 --> M15
    M10 --> M18
    M16 --> M18
    M17 --> M18
    M09 --> M19
    M10 --> M19
    M11 --> M19
    M04 --> M20
    M13 --> M20
    M15 --> M20
    M05 --> M20
    M12 --> M21
    M12 --> M23
    M03 --> M21
    M17 --> M21
```

Ba module không nằm trên đường găng và có thể chen vào khi một nhóm bị chặn vì chờ tài liệu đối tác: M-16, M-17 và phần giao diện của M-12. M-20 và M-21 cũng chen vào được, vì không phụ thuộc đối tác bên ngoài nào.

M-23 có trong sơ đồ nhưng chỉ có một phụ thuộc kỹ thuật (M-12). Phụ thuộc thật của nó là hai mục hành chính `CC-101` và `CC-102`, không biểu diễn được bằng một nút công việc của đội phát triển.

M-22 không có trong sơ đồ vì không phải một nút trong hàng công việc: nó là một ràng buộc áp lên mọi nút, cộng một đợt kiểm thử dựng lại hệ thống bằng bộ dữ liệu địa phương thứ hai.

## 11.4. Giai đoạn triển khai

Bốn giai đoạn, mỗi giai đoạn giao được một thứ dùng được thật, không phải bản trình diễn.

M-22 (khả năng nhân bản) và M-23 (mạng Hyperledger Besu cấp thành phố) không nằm trong bốn giai đoạn này: M-22 là ràng buộc áp lên mọi giai đoạn, còn M-23 đi theo lộ trình sổ cái ở mục 11.4a.

### Giai đoạn 1 — Nền dữ liệu và tra cứu công khai

**Module:** M-01, M-02, M-05, M-07, một phần M-17.

**Giao được gì dùng được thật:** công dân tra cứu được thửa đất và xem bản đồ đất đai với lớp thửa, ranh giới 103 phường xã và lớp quy hoạch; tra được giá đất theo bảng giá, hệ số K và 486 vùng giá trị; tra được địa chỉ cũ trên Giấy chứng nhận cấp trước 01/7/2025 ra đơn vị hành chính hiện hành. Cán bộ xem được dữ liệu thửa đất đồng bộ từ iLIS và xử lý được hàng đợi lỗi đồng bộ.

*Ghi chú:* tiêu chí "cán bộ xử lý được hàng đợi lỗi đồng bộ" nghiệm thu ở V2 (Mốc 2) theo `QD-V1-01` (chương 13 mục 13.2), vì cần đăng nhập cán bộ, quyền `parcel.sync.resolve` và phạm vi phường xã. Đây là quyết định của người điều hành dự án, không phải của chủ đầu tư; nội dung tiêu chí không đổi.

Đây là giai đoạn có giá trị độc lập: ngay cả khi dự án dừng sau giai đoạn này, thành phố vẫn có một công cụ tra cứu đất đai dùng được, và việc chuyển đổi địa chỉ sau sắp xếp đơn vị hành chính đã được giải quyết.

**Phụ thuộc bên ngoài phải có trước:** tài liệu API và môi trường thử nghiệm của VNPT iLIS; dữ liệu danh mục hành chính và bản đồ chuyển đổi địa chỉ; dữ liệu bảng giá đất và vùng giá trị.

### Giai đoạn 2 — Giao dịch đầu-cuối đến bước công bố

**Module:** M-03, M-04, M-06, M-08, M-09, M-12 (giao diện).

**Giao được gì dùng được thật:** công dân đăng nhập bằng VNeID, xem thửa đất của mình, nộp hồ sơ giao dịch với tự kiểm 4 điều kiện Điều 55, theo dõi hồ sơ qua các bước. Cán bộ tiếp nhận (1 ngày làm việc), xác thực pháp lý (3 ngày làm việc) có ký số, và công bố tin trên sàn (1 ngày làm việc). Nhật ký kiểm toán và ghi mốc sổ cái hoạt động. Phạm vi dữ liệu theo đơn vị hành chính có hiệu lực.

Đây là giai đoạn chạy được 4 trong 7 bước của quy trình, đủ để thí điểm với một số chi nhánh. Phần còn lại (đặt cọc, công chứng, đăng bộ) vẫn làm theo quy trình hiện hành ngoài hệ thống.

**Phụ thuộc bên ngoài phải có trước:** văn bản cho phép kết nối và tài liệu VNeID; chứng thư số cho cán bộ tham gia thí điểm; quyết định về cấp độ an toàn hệ thống thông tin.

### Giai đoạn 3 — Dòng tiền và hoàn tất quy trình 7 bước

**Module:** M-10, M-11, M-15, M-19.

**Giao được gì dùng được thật:** toàn bộ 7 bước chạy trên hệ thống: thanh toán phí, lệ phí, thuế qua Cổng thanh toán Dịch vụ công quốc gia; đặt cọc giữ tại Kho bạc; đối soát 06:00 và 18:00; liên thông công chứng; đăng bộ, sang tên, cấp Giấy chứng nhận mới. Bảng điều khiển tích hợp theo dõi 8 đầu nối. Cuối giai đoạn này, **cả năm hình thức giao dịch chạy được**: chuyển nhượng hoàn chỉnh trước, rồi tặng cho, thừa kế, thế chấp, cho thuê theo M-19.

**Phụ thuộc bên ngoài phải có trước:** tài liệu và môi trường thử nghiệm của Cổng thanh toán Dịch vụ công quốc gia, Kho bạc Nhà nước, Chi cục Thuế, liên thông công chứng; quyết định về chiều ghi trả biến động vào iLIS; với phần sổ cái: văn bản chỉ đạo của UBND thành phố và quy chế vận hành chung (`CC-102`) cùng xác nhận bốn cơ quan vận hành validator (`CC-101`), vì Pha 2a của lộ trình sổ cái rơi vào quãng này. Đây là giai đoạn phụ thuộc bên ngoài nhiều nhất, nên là giai đoạn có rủi ro chậm cao nhất.

### Giai đoạn 4 — Vận hành, báo cáo và bản điện thoại

**Module:** M-13, M-14, M-16, phần còn lại của M-17, M-20, M-21, M-18.

**Giao được gì dùng được thật:** quản trị tự cấu hình được thời hạn, ngưỡng, bảng giá kỳ mới, biểu mẫu mà không cần đội phát triển; báo cáo và thống kê phục vụ lãnh đạo; luồng phản ánh, kiến nghị, khiếu nại; màn hình quản trị và chất lượng dữ liệu; quyền của chủ thể dữ liệu và chuyên trang thông báo chính thức; bản điện thoại cho công dân.

Giai đoạn này là điều kiện để chuyển giao vận hành: không có M-13, mỗi lần tỉnh ban hành bảng giá đất mới hoặc điều chỉnh thời hạn đều phải gọi đội phát triển.

`[CẦN CHỐT]` Thời lượng từng giai đoạn và quy mô đội. Ai trả lời: chủ đầu tư cùng đơn vị thực hiện, sau khi có (a) các tham số quy mô ở [phi chức năng](10-phi-chuc-nang.md) mục 10.2, (b) thông tin về việc từng đối tác có môi trường thử nghiệm hay không và thủ tục xin mất bao lâu, (c) quy mô đội thực tế. Tài liệu này không đưa con số vì bất kỳ con số nào lúc này cũng là đoán, và tiến độ của giai đoạn 3 gần như do thủ tục liên ngành quyết định, không do năng lực lập trình quyết định.

## 11.4a. Lộ trình sổ cái hybrid hai pha

Lộ trình dưới đây là **bản chốt của chủ đầu tư**, không phải đề xuất của tài liệu này. Mốc tháng tính từ tháng khởi động dự án. Lưu ý cách gọi tên để không lẫn: **Pha 1, Pha 2a, Pha 2b, Pha 3** là các pha của riêng lộ trình sổ cái; **Giai đoạn 1 đến 4** ở mục 11.4 là các giai đoạn giao sản phẩm của cả hệ thống.

| Pha | Mốc | Sổ cái đang dùng | Việc phải xong trong pha |
|---|---|---|---|
| Pha 1 | Tháng 1–6 | Chuỗi băm nội bộ trong PostgreSQL là sổ cái đang dùng, cộng ký số PKI qua tổ chức chứng thực được công nhận và dấu thời gian TSA theo RFC 3161 | M-12 xong lớp thứ nhất. M-23: dựng Besu testnet bốn node, viết smart contract ghi mốc, đào tạo vận hành node cho bốn cơ quan, dựng quy trình quản lý khoá validator, xin văn bản chỉ đạo của UBND thành phố và ban hành quy chế vận hành chung |
| Pha 2a | Tháng 7–9 | Ghi song song: chuỗi băm nội bộ là bản chính, Besu là bản thứ hai | Besu lên môi trường thật với bốn validator do bốn cơ quan vận hành; công cụ đối chiếu hai lớp; báo cáo lệch về không |
| Pha 2b | Tháng 10–12 | Chuyển đổi: Besu là bản chính, chuỗi băm nội bộ là bản dự phòng | Diễn tập mất một node và mất hai node; diễn tập hoàn nguyên về lớp chuỗi băm nội bộ. Từ đây mới có xác nhận phân tán thật giữa các cơ quan |
| Pha 3 trở đi | Sau giai đoạn này | NDAChain | Migrate: deploy lại smart contract, đối chiếu và ghi lại lịch sử, tầng ứng dụng đổi điểm kết nối và mã chuỗi. Besu giữ làm node lưu trữ lịch sử. Phụ thuộc `CC-10` |

Ba điều kiện để lộ trình này đi được, cả ba không nằm trong tay đội phát triển:

1. Bốn cơ quan vận hành validator được xác nhận theo bộ máy sau sắp xếp — `CC-101`. Bản chốt ghi tên theo bộ máy trước sắp xếp, nay là Sở Nông nghiệp và Môi trường, Văn phòng Đăng ký đất đai thành phố, UBND thành phố Cần Thơ, Chi cục Thuế; boot node do đơn vị vận hành sàn giữ và không tham gia đồng thuận.
2. Văn bản chỉ đạo của UBND thành phố và quy chế vận hành chung — `CC-102`. Điều kiện hành chính bắt buộc theo bản chốt, phải có **trước** khi lên môi trường thật ở Pha 2a.
3. Mỗi cơ quan có người vận hành node đã qua đào tạo, ít nhất hai người cho mỗi node để không phụ thuộc một cá nhân.

Quan hệ với bốn giai đoạn ở mục 11.4: Pha 1 của sổ cái chạy song song với Giai đoạn 1 và Giai đoạn 2, vì nghiệp vụ ở Giai đoạn 2 đã cần ghi mốc thật; Pha 2a và Pha 2b rơi vào quãng Giai đoạn 3 và Giai đoạn 4. Quan hệ này là **đề xuất của tài liệu này** suy từ phụ thuộc công việc.

Smart contract ghi mốc của Pha 1 đã viết và kiểm thử ở task T5.1 (`contracts/solidity/`, hợp đồng `AnchorRegistry`). Việc có smart contract là theo bản chốt; thiết kế hợp đồng là **đề xuất của tài liệu**, mô tả ở [bảo mật](09-bao-mat.md) mục 9.6 "Hợp đồng ghi mốc trên lớp chuỗi khối": chỉ ghi `anchor_group_id`, `merkle_root` và số bản ghi của lô, không sửa, không xoá, không tạm dừng được, không thu được người ghi cuối cùng. Một điều kiện phải có trước khi deploy lên môi trường thật ở Pha 2a: ai giữ quyền quản trị hợp đồng (`CC-213`).

Quy trình cutover ở Pha 2b, di trú sang NDAChain ở Pha 3, thay khoá ký ghi mốc và khôi phục mạng sau mất đồng thuận đã viết ở task T5.4, đặt ở `docs/runbooks/` ([cutover](runbooks/cutover-besu.md), [di trú NDAChain](runbooks/di-tru-ndachain.md), [khoá ghi mốc](runbooks/khoa-ghi-moc.md)). Đó là **đề xuất của tài liệu**; quy trình thật phải được bộ phận an toàn thông tin của Sở thông qua và ghi vào quy chế vận hành chung (`CC-102`). Các mục còn phải chốt: `CC-214` đến `CC-218`.

`[CẦN CHỐT]` Tổng thời lượng của giai đoạn này có đúng 12 tháng như mốc tháng của lộ trình sổ cái hàm ý hay không, và tháng 1 của lộ trình tính từ ngày nào: ngày hợp đồng có hiệu lực, hay ngày khởi động dự án. Nếu tổng thời lượng khác 12 tháng thì các mốc của lộ trình sổ cái phải được chủ đầu tư đặt lại, vì chúng là mốc của bản chốt chứ không phải con số tài liệu tự suy ra. Ai trả lời: chủ đầu tư.

## 11.5. Rủi ro dự án

| Mã | Rủi ro | Khả năng | Tác động | Mức | Cách giảm thiểu |
|---|---|---|---|---|---|
| R-01 | **Toà án nhân dân chưa kết nối.** Quyết định áp dụng biện pháp khẩn cấp tạm thời có thể đến sau khi hồ sơ đã sang bước công chứng. 48 văn bản nguồn này đang nhập tay | Cao (đã xảy ra, đang là hiện trạng) | Rất cao — hợp đồng được công chứng trên thửa đất đang bị ngăn chặn, phát sinh tranh chấp dân sự mà sàn không có thẩm quyền phán quyết | **Rất cao** | Bảy biện pháp cụ thể ở [tích hợp](05-tich-hop.md) mục 5.12, trọng tâm là hai điểm kiểm lại ngăn chặn (trước công chứng, trước đăng bộ) và nhập tay có hai người xác nhận. Song song: đưa việc đề nghị kết nối với Toà án vào văn bản trình UBND TP ngay từ giai đoạn 1, vì thủ tục liên ngành mất thời gian dài hơn thời gian lập trình. Ghi rõ giới hạn trách nhiệm trong Điều khoản sử dụng |
| R-02 | **Dữ liệu địa chính lệch sau sắp xếp đơn vị hành chính.** Địa chỉ cũ tách vào nhiều phường, xã mới; tên chủ sử dụng lệch do thừa kế chưa cập nhật; diện tích lệch giữa trích lục và Giấy chứng nhận | Cao (đã xảy ra: 23 bản ghi trong hàng đợi lỗi) | Cao — thửa đất bị tạm khoá giao dịch, hồ sơ tạm dừng, công dân không giao dịch được | **Cao** | Danh mục hành chính theo phiên bản và bản đồ chuyển đổi địa chỉ làm từ M-02. Hàng đợi lỗi với 4 loại lỗi, dữ liệu đối chiếu đầy đủ và hành động rõ cho cán bộ. Nguyên tắc không ghi đè iLIS. Trước khi mở rộng, chạy `ilis_full` trên toàn bộ dữ liệu để đo trước khối lượng lệch, thay vì phát hiện dần khi đã có công dân chờ |
| R-03 | **Phụ thuộc tài liệu API của đối tác.** Hiện chưa có tài liệu API của iLIS, Kho bạc, Chi cục Thuế, liên thông công chứng; chưa có văn bản cho phép kết nối VNeID và CSDL doanh nghiệp | Cao | Cao — chặn M-05, M-10, M-11, tức là chặn giai đoạn 1 và giai đoạn 3 | **Cao** | Đặt mọi đầu nối sau một interface nội bộ chung, viết adapter riêng, phần nghiệp vụ không phụ thuộc hình dạng API đối tác. Phát triển trên dịch vụ giả lập để không chờ. Gửi văn bản xin tài liệu **và** xin môi trường thử nghiệm cùng lúc, ngay từ đầu dự án. Lập bảng theo dõi từng đối tác: đã gửi văn bản, đã nhận tài liệu, đã có môi trường thử nghiệm, đã kiểm thử tích hợp. Chấp nhận rằng tiến độ giai đoạn 3 do thủ tục quyết định |
| R-04 | **Năng lực cán bộ cấp xã sau khi nhận thẩm quyền mới.** Nghị định 151/2025/NĐ-CP chuyển thẩm quyền đất đai về cấp xã; cán bộ ở 103 phường, xã có thể chưa quen nghiệp vụ tiếp nhận hồ sơ đất đai và chưa quen hệ thống | Cao | Cao — hồ sơ tiếp nhận sai, quá thời hạn 1 ngày làm việc ở bước 2, công dân phải đi lại nhiều lần; hệ thống bị cho là nguyên nhân | **Cao** | Thiết kế bước 2 ít thao tác nhất có thể, tự kiểm 4 điều kiện Điều 55 ngay ở bước công dân khai để giảm hồ sơ sai đến tay cán bộ. Lý do từ chối theo mẫu chuẩn kèm căn cứ pháp lý, cán bộ chọn thay vì tự viết. UAT với cán bộ cấp xã thật từ giai đoạn 2, không để đến cuối. Hướng dẫn ngay trong màn hình, không chỉ trong tài liệu rời. Triển khai theo nhóm chi nhánh, không mở đồng loạt 103 phường, xã |
| R-05 | **Thay đổi văn bản pháp luật trong lúc đang làm.** Luật Đất đai 2024 và các nghị định hướng dẫn còn đang được hoàn thiện; bảng giá đất, hệ số K, thời hạn, mức phí có thể thay đổi | Trung bình đến cao | Trung bình — phải sửa quy tắc đang chạy; cao nếu thay đổi chạm vào quy trình 7 bước hoặc 4 điều kiện Điều 55 | **Cao** | Tham số hoá 12 điểm ở [phi chức năng](10-phi-chuc-nang.md) mục 10.8. Quy tắc nghiệp vụ (thời hạn, ngưỡng, biểu mẫu, bảng giá) là dữ liệu cấu hình, không phải mã nguồn, từ đầu. Cấu hình lưu theo phiên bản và **không áp dụng hồi tố** với hồ sơ đã nộp; mỗi hồ sơ ghi phiên bản cấu hình đã áp dụng. Danh mục lý do từ chối và căn cứ pháp lý là dữ liệu. Có đầu mối pháp chế trong dự án theo dõi văn bản mới |
| R-06 | **Cán bộ chưa có chứng thư số.** Ký số là điều kiện bắt buộc để duyệt hồ sơ; 47 tài khoản cán bộ chưa biết bao nhiêu người đã có chứng thư | Trung bình | Cao — không duyệt được hồ sơ, thời hạn 3 ngày làm việc vẫn đếm | **Trung bình** | Kiểm kê chứng thư số của cán bộ ngay ở giai đoạn 1 và đưa việc cấp chứng thư vào kế hoạch triển khai, trước khi bật yêu cầu ký số. Hệ thống theo dõi ngày hết hạn chứng thư và cảnh báo trước |
| R-07 | **Cổng quản trị chỉ truy cập được từ mạng cơ quan,** nhưng một số điểm tiếp nhận cấp xã có thể không nằm trong mạng cơ quan | Trung bình | Trung bình đến cao — cán bộ cấp xã không vào được hệ thống | **Trung bình** | Kiểm kê hạ tầng mạng tại 103 điểm tiếp nhận và 28 chi nhánh ở giai đoạn 1 (`[CẦN CHỐT]` ở [bảo mật](09-bao-mat.md) mục 9.8). Nếu có điểm dùng Internet thường, chốt giải pháp thay thế (kênh riêng hoặc xác thực thiết bị bằng chứng thư) trước giai đoạn 2 |
| R-08 | **Chưa có số liệu quy mô** (số thửa đất, số hồ sơ mỗi năm, số người dùng đồng thời) | Cao (hiện trạng) | Trung bình — không lập được dự toán hạ tầng, không đặt được chỉ tiêu hiệu năng có cơ sở | **Trung bình** | Công thức tính dung lượng theo tham số ở [phi chức năng](10-phi-chuc-nang.md) mục 10.2. Yêu cầu tỉnh cung cấp tám tham số. Thiết kế hạ tầng mở rộng ngang được, để điều chỉnh khi có số thật |
| R-09 | **Chuẩn tiếp cận áp chung cho cả hai cổng,** buộc nâng cỡ chữ bảng quản trị từ 11px và bớt cột | Trung bình | Trung bình — làm lại các màn hình bảng nhiều cột | **Trung bình** | Chốt `[CẦN CHỐT]` ở [design system](08-design-system.md) mục 8.7 **trước** khi lập trình cổng quản trị. Thiết kế bảng có cột tuỳ chọn người dùng tự bật từ đầu, để nếu phải bớt cột thì không phải làm lại cấu trúc |
| R-10 | **Chưa được cấp quyền ghi mốc lên NDAChain** đúng lúc cần | Trung bình | Thấp đến trung bình trong giai đoạn này — sổ cái của giai đoạn này là chuỗi băm nội bộ rồi mạng Besu cấp thành phố, nên nghiệp vụ không chặn; tác động thật là lộ trình hội tụ về hạ tầng quốc gia ở Pha 3 bị lùi | **Trung bình** | Làm thủ tục đăng ký từ Pha 1, không chờ tới khi cần (`CC-10`). Blockchain Service đặt sau pattern Adapter/Strategy nên đổi giữa chuỗi băm nội bộ, Besu và NDAChain bằng cấu hình. Chọn Besu chính vì nó tương thích EVM với NDAChain, nên smart contract viết cho Besu deploy lại được với thay đổi tối thiểu |
| R-17 | **Vận hành mạng Besu vượt năng lực của các cơ quan.** Mỗi validator cần người quản lý khoá, nâng cấp phiên bản, giám sát và xử lý node mất đồng bộ; bốn cơ quan vận hành node là bốn đội khác nhau, không thuộc dự án | Trung bình đến cao | Cao — mạng bốn validator cần ít nhất ba node trực tuyến; hai node bỏ trống thì mạng dừng ghi khối, bản ghi dồn vào hàng đợi chờ ghi mốc | **Cao** | Đào tạo vận hành node từ Pha 1 trên testnet, mỗi cơ quan ít nhất hai người, có tài liệu vận hành bằng tiếng Việt và biên bản đào tạo (M-23). Quy chế vận hành chung quy định rõ trách nhiệm và thời hạn khắc phục khi một node ngừng. Giám sát tập trung cảnh báo khi một node mất đồng bộ, không chờ cơ quan tự phát hiện. Giữ lớp chuỗi băm nội bộ làm bản dự phòng sau khi chuyển đổi, và diễn tập hoàn nguyên |
| R-18 | **Chi phí hạ tầng của mạng sổ cái chưa có chủ.** Bản chốt nêu khoảng 100–200 USD một tháng cho mỗi node nếu dùng cloud, tổng hạ tầng khoảng 500–1.000 USD một tháng, chưa tính nhân sự; nhưng chưa rõ mỗi cơ quan tự chi hay dự án chi tập trung | Trung bình | Trung bình — không có kinh phí thì một hoặc hai validator không dựng được, mạng không đủ số node để có ý nghĩa phân tán | **Trung bình** | Đưa đầu mục kinh phí hạ tầng sổ cái vào văn bản chỉ đạo của UBND thành phố (`CC-102`) chứ không để thành việc thoả thuận riêng với từng cơ quan. Nêu rõ `[CẦN CHỐT]` ở M-23. Nếu chưa có kinh phí phân tán thì Pha 2a vẫn chạy được với số node tối thiểu do đơn vị vận hành sàn bố trí, nhưng phải ghi rõ đó là trạng thái tạm, không phải trạng thái đích |
| R-19 | **Điều kiện hành chính của mạng sổ cái chưa đủ.** Besu lên môi trường thật đòi hỏi văn bản chỉ đạo của UBND thành phố và quy chế vận hành chung đã ban hành; thủ tục liên ngành không rút ngắn được bằng cách tăng người | Trung bình đến cao | Cao — không có hai văn bản này thì Pha 2a không bắt đầu, lộ trình sổ cái dừng ở lớp chuỗi băm nội bộ và hệ thống không có xác nhận phân tán giữa các cơ quan | **Cao** | Khởi động `CC-101` và `CC-102` từ đầu Pha 1, cùng đợt công văn với `CC-10`, `CC-08`, `CC-19`, `CC-03`. Theo dõi hai mục này như hạng mục chặn phát hành, không phải việc thủ tục phụ. Phần kỹ thuật vẫn đi trước trên testnet để khi có văn bản là lên được ngay |
| R-20 | **Hội tụ với hạ tầng quốc gia.** Khi NDAChain sẵn sàng, Bộ Công an có thể yêu cầu dùng NDAChain theo Chỉ thị 05/CT-TTg; mạng Besu cấp thành phố lúc đó phải hội tụ, không được tồn tại song song như một hệ thống riêng | Trung bình | Trung bình — nếu nền tảng không tương thích thì phải viết lại toàn bộ phần sổ cái và ghi lại lịch sử | **Trung bình** | Đây chính là lý do bản chốt chọn Besu: NDAChain tương thích EVM, smart contract Solidity viết cho Besu deploy lại lên NDAChain với thay đổi tối thiểu. Giữ smart contract không dùng tính năng riêng của Besu ngoài chuẩn EVM. Tầng ứng dụng chỉ phụ thuộc điểm kết nối và mã chuỗi, đặt trong cấu hình. Chuẩn bị sẵn đường export và ghi lại lịch sử, kiểm thử trên testnet trước khi cần dùng thật |
| R-11 | **Đầu nối Chi cục Thuế chậm** (1.840 ms, vượt ngưỡng cảnh báo 1.000 ms) | Cao (hiện trạng) | Trung bình — nếu gọi đồng bộ thì công dân chờ lâu và dễ hết thời gian chờ | **Trung bình** | Gọi `tax` bất đồng bộ qua hàng đợi, không nằm trong đường phản hồi của người dùng. Giao diện hiển thị trạng thái chờ. Làm việc với Chi cục Thuế về mức dịch vụ kỹ thuật |
| R-12 | **Dữ liệu địa chính thật bị dùng trong môi trường phát triển** | Trung bình | Cao — vi phạm bảo vệ dữ liệu cá nhân, khó khắc phục | **Trung bình** | Quy tắc cứng: không dùng dữ liệu địa chính thật và dữ liệu dân cư thật khi phát triển. Bộ dữ liệu giả lập dựng từ đầu dự án. Không chuyển bản sao lưu môi trường thật xuống môi trường thử nghiệm mà chưa khử nhận dạng. Kiểm soát bằng rà soát mã nguồn và rà soát cấu hình |
| R-13 | **CSDL quốc gia về doanh nghiệp chưa kết nối,** tổ chức phải kiểm tra thủ công giấy đăng ký kinh doanh | Cao (hiện trạng) | Thấp đến trung bình — chậm xử lý hồ sơ của tổ chức; rủi ro xác thực sai pháp nhân | **Thấp** | Ghi nhận kết quả kiểm tra thủ công vào hồ sơ kèm người kiểm tra, gắn `data_source = manual_entry` để đối chiếu lại khi đầu nối hoạt động. Gửi văn bản đề nghị kết nối |
| R-14 | **Tài khoản cán bộ bị chiếm.** Theo bản chốt D-08, mật khẩu và yếu tố thứ hai của cán bộ nằm trong Keycloak tự host, ở cơ sở dữ liệu riêng của Keycloak; cơ sở dữ liệu của sàn không chứa mật khẩu cán bộ (thay QĐ-4, xem [việc cần chốt](12-viec-can-chot.md) `P5-21`). Rò rỉ cơ sở dữ liệu của Keycloak hoặc bị chiếm quyền quản trị Keycloak vẫn là **rò rỉ tài khoản của những người có quyền duyệt hồ sơ đất đai** | Thấp đến trung bình | Rất cao — kẻ có tài khoản cán bộ xác thực có thể duyệt hoặc từ chối hồ sơ, xem dữ liệu cá nhân trong phạm vi dữ liệu của tài khoản đó | **Cao** | Biện pháp bù (đề xuất của tài liệu, [phân quyền](06-phan-quyen.md) mục 5.4 đến 5.8): cơ sở dữ liệu của Keycloak tách khỏi các lược đồ nghiệp vụ, không service nghiệp vụ nào có quyền truy cập; xác thực hai yếu tố bắt buộc nên mật khẩu một mình không đủ để đăng nhập; giới hạn dải IP mạng cơ quan cho cổng quản trị và realm cán bộ; ký số cá nhân cho mọi thao tác duyệt và từ chối nên lấy được mật khẩu vẫn chưa ra được quyết định hành chính; cảnh báo đăng nhập bất thường; quản trị hạ tầng Keycloak tách khỏi vai trò `system_admin` của sàn và mọi sự kiện quản trị Keycloak vào nhật ký kiểm toán (`KC-05`); phần xác thực đặt sau `OfficerIdentityProvider` để chuyển sang thư mục người dùng của cơ quan hoặc SSO thành phố khi có điều kiện. Nêu rõ rủi ro còn lại ở [bảo mật](09-bao-mat.md) mục 9.2 |
| R-15 | **Thu hồi quyền phụ thuộc quy trình hành chính, không tự động theo nhân sự.** Sàn không liên kết thư mục người dùng của cơ quan nên không biết cán bộ đã chuyển công tác hay nghỉ việc; tài khoản chỉ bị khoá khi có người báo và có người thao tác | Trung bình đến cao | Cao — tài khoản của người đã chuyển công tác vẫn duyệt được hồ sơ trong phạm vi dữ liệu cũ | **Cao** | Quy trình bắt buộc: đơn vị tổ chức cán bộ thông báo cho quản trị hệ thống trong cùng ngày có quyết định điều động hoặc nghỉ việc. Hệ thống hỗ trợ: màn hình thu hồi làm được một lần cả việc khoá tài khoản, vô hiệu phiên và chuyển hồ sơ đang phụ trách; đợt rà soát quyền định kỳ 6 tháng có danh sách tài khoản không đăng nhập trong 60 ngày để soát thủ công; cảnh báo khi một tài khoản không hoạt động quá lâu rồi đăng nhập lại. `[CẦN CHỐT]` ai là đầu mối thông báo nhân sự cho quản trị hệ thống, và thời hạn cam kết thông báo — Sở Nông nghiệp và Môi trường trả lời |
| R-16 | **Năm hình thức giao dịch trong cùng một giai đoạn.** Phạm vi giai đoạn 1 gồm cả tặng cho, thừa kế, thế chấp, cho thuê; thành phần hồ sơ của bốn hình thức này chưa có danh mục đầy đủ, và ma trận tương thích chưa được duyệt | Cao (hiện trạng) | Trung bình đến cao — không bật được hình thức nào thiếu danh mục giấy tờ; nếu đoán danh mục thì hồ sơ bị trả lại ở bước sau | **Cao** | Làm chuyển nhượng xong và chạy đúng trước, rồi mới mở từng hình thức. Danh mục giấy tờ và ma trận tương thích là **dữ liệu cấu hình**, nên phần mềm xong trước, dữ liệu nạp sau mà không phải sửa mã nguồn. Theo dõi hai `[CẦN CHỐT]` ở [nghiệp vụ](01-nghiep-vu.md) mục 1 và mục 3.4 như hạng mục chặn phát hành, không phải việc phụ |

## 11.6. Tiêu chí nghiệm thu

Nghiệm thu theo sáu nhóm. Một hạng mục không đạt bất kỳ nhóm nào thì chưa nghiệm thu.

### A. Chức năng

1. Mỗi khối công việc M-01 đến M-23 đạt toàn bộ tiêu chí hoàn thành đo được ở mục 11.1.
2. Toàn bộ **58 màn hình** được triển khai (43 màn hình đã thiết kế trước, cộng 15 màn hình của chín nhóm chức năng bổ sung ở M-20 và M-21), và mỗi màn hình có đủ trạng thái: bình thường, đang tải, rỗng, lỗi, không có quyền.
3. Quy trình 7 bước chạy được đầu-cuối trên dữ liệu giả lập **với cả năm hình thức giao dịch**, với đủ các nhánh: duyệt, từ chối, yêu cầu bổ sung (và quá hạn 15 ngày), chuyển cán bộ, duyệt hai cấp trên 10 tỷ đồng, rút hồ sơ, giao dịch dừng do ngăn chặn, giao dịch dừng do tranh chấp tiền cọc. Với bốn hình thức bỏ bước thì chạy đúng đường đi của hình thức đó, gồm cả việc không sinh tin rao bán và không sinh tiền cọc.
4. Mọi thời hạn đếm đúng: 1, 3, 1, 10 ngày làm việc cho bốn bước có thời hạn; 15 ngày bổ sung hồ sơ; 30 ngày giữ cọc; 30 / 15 / 30 ngày cho khiếu nại, phản ánh và kiến nghị, tố cáo.
5. Mọi ngưỡng kiểm soát hoạt động: 10 tỷ đồng, 10% khai giá thấp, 6 tháng sang tay, 5 thửa trong 12 tháng, 500 bản ghi kết xuất, 120 hồ sơ cân đối tải.
6. Ma trận tương thích chạy đúng với cả 25 cặp hình thức, và chặn được hai hồ sơ nộp đồng thời trên cùng một thửa đất.
7. Không có nút không hoạt động, không có số liệu viết cứng, không có chức năng không gắn nghiệp vụ.
8. Mọi khối AI ở trạng thái đang phát triển, trên tám màn hình `Main`, `Login`, `Search`, `PropertyDetail`, `M-PropertyDetail`, `CaseDetail`, `CitizenDashboard`, `AdminDashboard`. Kiểm từng khối theo sáu quy tắc ở [design system](08-design-system.md) mục 8.7a, trong đó hai điều phải kiểm bằng script chứ không bằng mắt: (a) khối **không chứa chữ số, dấu phần trăm hay tên mô hình nào**, trừ chữ số trong chính câu "Ngoài phạm vi giai đoạn 1."; (b) khối **không có** `<button>`, `<a>`, `<input>`, `<select>`, `onclick` hay `cursor:pointer`. Không còn tên và phiên bản mô hình, không còn số độ tin cậy, không còn nhãn "AI-Powered" ở bất cứ đâu.
9. **Sổ cái đi đúng lộ trình ở mục 11.4a.** Lớp đang dùng tại thời điểm nghiệm thu đúng pha của lộ trình; mạng Besu bốn validator chạy với bốn cơ quan vận hành; có biên bản diễn tập mất một node, mất hai node và hoàn nguyên về lớp chuỗi băm nội bộ; văn bản chỉ đạo của UBND thành phố và quy chế vận hành chung đã ban hành; mỗi cơ quan vận hành node có ít nhất hai người đã qua đào tạo kèm biên bản.
10. **Ghi mốc không tắt được.** Chứng minh bằng phép thử, không bằng rà soát mã nguồn: mọi đường chuyển trạng thái thuộc nhóm duyệt, từ chối và sửa dữ liệu pháp lý đều sinh bản ghi ghi mốc; không có cờ cấu hình, biến môi trường hay đường mã nguồn nào bỏ qua được bước này. Sổ cái không khả dụng thì bản ghi nằm chờ, nghiệp vụ không chặn, và giao diện không hiển thị mã giả.
11. **Kiến trúc đúng bản chốt.** Chín service theo bản chốt tồn tại thật, mỗi service có đường phát hành riêng; đổi một dòng mã trong một service chỉ triển khai lại service đó. Mọi lời gọi từ ngoài vào đi qua API Gateway. Blockchain Service đổi được phần hiện thực bằng cấu hình.

### B. Phi chức năng

1. Đạt chỉ tiêu hiệu năng ở [phi chức năng](10-phi-chuc-nang.md) mục 10.1, đo bằng kiểm thử tải trên dữ liệu có quy mô tương đương quy mô dự kiến.
2. Đạt mục tiêu SLA, RPO, RTO ở mục 10.3, chứng minh bằng diễn tập: tắt một nút dịch vụ, tắt bản chính của cơ sở dữ liệu, và phục hồi từ sao lưu.
3. Kiểm thử phục hồi từ sao lưu thành công, có biên bản ghi RTO và RPO đo được.
4. Không có giá trị nào trong 12 điểm tham số hoá ở mục 10.8 còn viết cứng trong mã nguồn. Chứng minh theo nhóm F dưới đây, không chỉ bằng rà soát mã nguồn.
5. Hệ thống chạy đúng trên các trình duyệt và thiết bị ở mục 10.7; tiếng Việt có dấu đúng ở mọi nơi gồm sắp xếp, tìm kiếm không dấu, kết xuất, in ấn.
6. Mọi biểu mẫu cần in có bản in A4 đúng thể thức.

### C. Bảo mật — có kiểm định

1. **Hồ sơ đề xuất cấp độ an toàn hệ thống thông tin được phê duyệt** trước khi vận hành chính thức.
2. **Kiểm tra, đánh giá an toàn thông tin theo cấp độ đã phê duyệt** do đơn vị được phép thực hiện; mọi phát hiện mức cao và nghiêm trọng đã được khắc phục.
3. **Kiểm thử xâm nhập** đã thực hiện; mọi phát hiện mức cao và nghiêm trọng đã được khắc phục; có báo cáo kiểm thử lại.
4. **Hồ sơ đánh giá tác động xử lý dữ liệu cá nhân** đã lập theo Nghị định 13/2023/NĐ-CP.
5. Chứng minh được bằng thử nghiệm: vượt quyền theo đối tượng bị chặn; vượt phạm vi dữ liệu theo địa bàn bị chặn; vai trò cán bộ thống kê không lấy được dữ liệu cá nhân; vai trò quản trị hệ thống không đọc được nội dung hồ sơ; kết xuất trên 500 bản ghi phải qua phê duyệt; log không chứa dữ liệu cá nhân nguyên bản; nhật ký kiểm toán không sửa được và chuỗi băm phát hiện được can thiệp; sổ cái không khả dụng không chặn nghiệp vụ.
6. Diễn tập xử lý sự cố an toàn thông tin mức `critical` đã thực hiện, có biên bản.
7. `[CẦN CHỐT]` Chứng nhận ISO/IEC 27001 cho đơn vị vận hành, nếu thành phố yêu cầu — xem [bảo mật](09-bao-mat.md) mục 9.7.

### D. Tiếp cận

1. Đạt WCAG 2.2 mức AA với toàn bộ màn hình công dân, kiểm bằng công cụ tự động **và** kiểm tay theo mục 8.8 của [design system](08-design-system.md).
2. Mọi vùng chạm trên bản điện thoại đạt tối thiểu 44×44px.
3. Mọi tương phản màu đạt ngưỡng ở cả chế độ sáng và chế độ tối.
4. Mọi thao tác làm được bằng bàn phím, kể cả thao tác trên bản đồ hoặc có đường thay thế.
5. Không có thông tin nào chỉ truyền đạt bằng màu.
6. Mọi trường biểu mẫu có nhãn hiển thị; thông báo lỗi đặt tại trường bị lỗi.
7. `[CẦN CHỐT]` Kiểm định tiếp cận của đơn vị bên ngoài, nếu thành phố yêu cầu.

### E. Anti AI Slop

Mỗi màn hình trong 58 màn hình qua **toàn bộ** checklist ở [design system](08-design-system.md) mục 8.6, gồm 7 điều về màu sắc và hiệu ứng, 8 điều về bố cục, 8 điều về thành phần, 7 điều về nội dung, 10 tiêu chí rà soát tổng thể và 10 điều cấm ở tầng triển khai. Kết quả rà soát lập thành biên bản cho từng màn hình, có người rà soát ký. Đây là tiêu chí nghiệm thu, không phải khuyến nghị.

### F. Khả năng nhân bản sang địa phương khác

Nhóm riêng vì là yêu cầu hợp đồng, và vì không chứng minh được bằng rà soát mã nguồn mà phải chứng minh bằng một bản triển khai thật.

1. **Dựng được một bản triển khai thứ hai** bằng bộ dữ liệu của một địa phương khác, trên hạ tầng sạch, không sửa một dòng mã nguồn nào và không sửa lược đồ cơ sở dữ liệu. Có biên bản ghi các bước đã làm và thời gian thực hiện.
2. Bản thứ hai có **số đơn vị hành chính, số chi nhánh đăng ký, số vùng giá trị và tiền tố mã hồ sơ khác** bản Cần Thơ, và chạy đúng toàn bộ quy trình 7 bước trên dữ liệu giả lập của địa phương đó.
3. Nạp đủ danh mục dữ liệu theo tỉnh ở [mô hình dữ liệu](03-mo-hinh-du-lieu.md) mục 15; thiếu một mục nào thì hệ thống báo lỗi rõ ràng chứ không chạy với giá trị mặc định của Cần Thơ.
4. Tra cứu địa chỉ cũ của bản thứ hai chạy đúng theo danh mục hành chính của địa phương đó.
5. Biểu mẫu, quyết định, văn bản trả lời công dân và tệp kết xuất của bản thứ hai không còn chữ nào về Cần Thơ.
6. Tài liệu triển khai cho bản mới đủ để một đội khác dựng lại được mà không hỏi lại đội phát triển.

## 11.7. Chiến lược kiểm thử

### Tầng kiểm thử

| Tầng | Phạm vi | Ai làm | Tiêu chí |
|---|---|---|---|
| Kiểm thử đơn vị | Hàm tính thời hạn theo ngày làm việc; quy tắc kiểm 4 điều kiện Điều 55; tính giá theo bảng giá và hệ số K; quy tắc gắn cờ rủi ro; quy tắc che dữ liệu; phân loại lỗi và chính sách thử lại; tuần tự hoá chuẩn để băm | Lập trình viên | `[CẦN CHỐT]` mức bao phủ yêu cầu. Đề xuất: bắt buộc bao phủ 100% các nhánh của quy tắc nghiệp vụ nêu trong cột phạm vi, vì đây là chỗ sai gây hậu quả pháp lý |
| Kiểm thử tích hợp nội bộ | Luồng qua nhiều dịch vụ: nộp hồ sơ, duyệt có ký số, ghi nhật ký, ghi mốc sổ cái; đồng bộ iLIS sinh lỗi hàng đợi; đối soát Kho bạc | Lập trình viên | Mọi luồng chính và mọi nhánh lỗi có kịch bản tự động |
| Kiểm thử hợp đồng API | Giữa frontend và backend; giữa adapter và interface đầu nối nội bộ | Lập trình viên | Đổi API mà không cập nhật hợp đồng thì quy trình tích hợp liên tục báo lỗi |
| Kiểm thử hợp đồng giữa các service | Mọi cặp service gọi nhau trong chín service theo bản chốt, mọi sự kiện nghiệp vụ đi qua Kafka và mọi tác vụ nền, thông báo đi qua RabbitMQ (ranh giới theo `ADR-006` ở [kiến trúc](02-kien-truc.md); sự kiện nghiệp vụ không đi RabbitMQ): hình dạng thông điệp, mã lỗi, hành vi khi bên kia không trả lời | Lập trình viên | Tầng này chỉ có với kiến trúc microservices và **không thay được bằng kiểm thử tích hợp**: đổi hợp đồng ở một service mà service gọi tới chưa cập nhật thì quy trình tích hợp liên tục của **cả hai** bên báo lỗi. Mỗi sự kiện có kiểm thử cho trường hợp nhận trùng, chứng minh khoá idempotency hoạt động |
| Kiểm thử mạng sổ cái | Đồng thuận IBFT 2.0 khi mất một và mất hai validator; ghi song song hai lớp ở Pha 2a; chuyển đổi và hoàn nguyên ở Pha 2b; smart contract ghi mốc | Lập trình viên cùng người vận hành node của bốn cơ quan | Chạy trên testnet trước khi chạy ở môi trường thật. Mỗi phép thử có biên bản, vì đây là tiêu chí nghiệm thu nhóm A mục 9 và 10 |
| Kiểm thử đầu-cuối | 7 bước quy trình, các nhánh ở mục 11.6 nhóm A; luồng công dân trên bản điện thoại | Kỹ sư kiểm thử | Chạy tự động mỗi lần triển khai lên môi trường thử nghiệm |
| Kiểm thử phân quyền | Mọi endpoint, với mọi vai trò, trong và ngoài phạm vi dữ liệu | Kỹ sư kiểm thử | Ma trận vai trò × endpoint phủ hết; **kiểm ở tầng API, không qua giao diện** |
| Kiểm thử tải | Theo chỉ tiêu hiệu năng mục 10.1, ở quy mô dự kiến | Kỹ sư kiểm thử | Đạt p95 và p99 |
| Kiểm thử bảo mật | Rà soát mã nguồn tự động, quét phụ thuộc, quét ảnh container, kiểm thử xâm nhập | Đội an toàn thông tin và đơn vị bên ngoài | Không còn phát hiện mức cao và nghiêm trọng |
| Kiểm thử tiếp cận | Công cụ tự động trên mọi trang, cộng kiểm tay bằng bàn phím và trình đọc màn hình trên các luồng chính | Kỹ sư kiểm thử | Đạt nhóm D mục 11.6 |
| Rà soát giao diện | Checklist Anti AI Slop từng màn hình | Người rà soát thiết kế | Biên bản từng màn hình |
| Kiểm thử khả năng nhân bản | Dựng bản triển khai với bộ dữ liệu của địa phương thứ hai, trên hạ tầng sạch | Kỹ sư kiểm thử | Đạt nhóm F mục 11.6. Chạy lại ở mỗi đợt giao, không chỉ một lần trước nghiệm thu |
| Kiểm thử ràng buộc ở cơ sở dữ liệu | Ma trận tương thích, tổng phần nhận thừa kế, thời hạn thuê, diện tích phần | Lập trình viên | Kiểm bằng câu lệnh SQL trực tiếp, **không qua API**: ràng buộc phải chặn ngay cả khi tầng ứng dụng bị bỏ qua. Có kịch bản hai giao dịch đồng thời |

### Dữ liệu thử

**Quy tắc cứng: không dùng dữ liệu địa chính thật và không dùng dữ liệu dân cư thật khi phát triển.** Lý do: dữ liệu địa chính gắn với người cụ thể, lọt ra là vi phạm bảo vệ dữ liệu cá nhân và tạo nguy cơ bị dùng cho mục đích đầu cơ. Bản sao lưu môi trường thật không được chuyển xuống môi trường thử nghiệm khi chưa khử nhận dạng.

**Cần một bộ dữ liệu giả lập** dựng ngay từ M-01, có các đặc tính sau để kiểm thử được thực tế:
- Đủ 103 đơn vị hành chính cấp xã (31 phường, 72 xã) với tên thật của đơn vị hành chính (tên đơn vị hành chính là thông tin công khai, không phải dữ liệu cá nhân) nhưng **thửa đất, chủ sử dụng, số Giấy chứng nhận đều là dữ liệu giả**.
- Đủ 28 chi nhánh và quan hệ phường xã thuộc chi nhánh nào.
- Thửa đất có hình học, để kiểm thử lớp bản đồ và kiểm thử truy vấn không gian.
- Địa chỉ cũ trước 01/7/2025, trong đó có địa chỉ tách vào nhiều đơn vị mới, để sinh được `e_addr_unresolved`.
- Thửa đất có tên chủ sử dụng lệch so với dữ liệu phía sàn, để sinh `e_mismatch_owner`.
- Thửa đất có diện tích lệch trên 0,5% giữa trích lục và Giấy chứng nhận, để sinh `e_area_diff`.
- Dòng sao kê Kho bạc ghi sai nội dung chuyển khoản và dòng thiếu tiền, để sinh `e_treasury_ref`.
- Thửa đất ở đủ các tình trạng ngăn chặn: kê biên, thế chấp, quy hoạch, văn bản Toà án; văn bản đang hiệu lực, sắp hết hiệu lực và đã hết hiệu lực.
- Hồ sơ đủ các trạng thái của 7 bước, gồm hồ sơ quá hạn, hồ sơ chờ bổ sung sắp hết 15 ngày, hồ sơ trên 10 tỷ đồng, hồ sơ gắn cờ rủi ro theo cả bốn quy tắc.
- Tài khoản cán bộ đủ 4 vai trò, ở nhiều chi nhánh khác nhau, để kiểm thử phạm vi dữ liệu.
- Hồ sơ của **cả năm hình thức giao dịch**: chuyển nhượng, tặng cho, thừa kế (có hồ sơ ba người nhận chia theo tỷ lệ và hồ sơ chia theo diện tích), thế chấp (có hồ sơ thế chấp toàn bộ và hồ sơ thế chấp một phần), cho thuê (có hợp đồng còn trong thời hạn sử dụng đất và hợp đồng vượt thời hạn để kiểm `BR-082`).
- Thửa đất đang có một hồ sơ thế chấp một phần và một hồ sơ cho thuê một phần cùng mở, để kiểm ô `ĐƯỢC` của ma trận tương thích; và các tổ hợp bị chặn, để kiểm ô `KHÔNG`.
- Tổ chức tín dụng giả lập làm bên nhận thế chấp.
- Tên người trong dữ liệu giả phải có đủ dấu tiếng Việt và các tổ hợp dấu khó, để kiểm thử sắp xếp, tìm kiếm và in ấn.

Bộ dữ liệu giả lập là **sản phẩm giao nộp của dự án**, có mã nguồn sinh dữ liệu để dựng lại được, không phải một tệp sao lưu rời.

**Bộ dữ liệu của địa phương thứ hai là hạng mục bắt buộc, không phải việc làm thêm.** Khả năng nhân bản là yêu cầu hợp đồng, và cách duy nhất chứng minh được là dựng hệ thống bằng dữ liệu của một địa phương khác. Bộ dữ liệu này phải khác bản Cần Thơ ở những chỗ dễ bị viết cứng nhất: số đơn vị hành chính cấp xã, tên và mã đơn vị, số chi nhánh đăng ký, tiền tố mã hồ sơ, số vùng giá trị, bảng giá đất, hệ số K, danh mục giấy tờ. Dữ liệu thửa đất và chủ sử dụng vẫn là dữ liệu giả. Bộ dữ liệu này cũng là sản phẩm giao nộp, có mã nguồn sinh dữ liệu.

`[CẦN CHỐT]` Địa phương thứ hai lấy danh mục của tỉnh thật nào, hay dựng một tỉnh giả định. Nếu dùng tỉnh thật thì cần dữ liệu danh mục hành chính, chi nhánh đăng ký và bảng giá đất của tỉnh đó. Ai trả lời: chủ đầu tư. Xem M-22.

### Kiểm thử tích hợp với đối tác

| Bước | Nội dung |
|---|---|
| 1 | Phát triển trên dịch vụ giả lập do đội tự viết, có cấu hình sinh đủ các loại lỗi |
| 2 | Kiểm thử trên môi trường thử nghiệm của đối tác, nếu có. Kiểm cả đường thành công và đường lỗi, gồm timeout, 401, dữ liệu sai lược đồ |
| 3 | Kiểm thử đầu-cuối có đối tác tham gia, trên môi trường thử nghiệm: một hồ sơ đi hết 7 bước với sự tham gia thật của cán bộ thuế, cán bộ Kho bạc, tổ chức công chứng |
| 4 | Kiểm thử trên môi trường thật với số lượng hạn chế, giám sát chặt, có đường quay lui |

Ưu tiên có môi trường thử nghiệm thật: `vneid` và `payment_gateway` cao nhất (đăng nhập và dòng tiền), rồi `treasury` và `ilis`. Xem [tích hợp](05-tich-hop.md) mục 5.14.

`[CẦN CHỐT]` Đối tác nào có môi trường thử nghiệm, xin mất bao lâu? Ai trả lời: Sở Nông nghiệp và Môi trường tổng hợp từ các đối tác. Chưa có câu trả lời thì chưa lập được tiến độ giai đoạn 3.

### UAT với cán bộ thật

Nguyên tắc: UAT làm **từ giai đoạn 2**, không để đến cuối dự án.

| Nhóm | Thành phần | Nội dung kiểm thử |
|---|---|---|
| Cán bộ tiếp nhận cấp xã | Tối thiểu `[CẦN CHỐT: bao nhiêu?]` người từ các phường và các xã khác nhau, gồm cả xã xa trung tâm | Bước 2 tiếp nhận hồ sơ trong 1 ngày làm việc; tra cứu địa chỉ cũ; xử lý hồ sơ thiếu giấy tờ. Đây là nhóm quan trọng nhất vì vừa nhận thẩm quyền mới (R-04) |
| Cán bộ xác thực chi nhánh | Tối thiểu `[CẦN CHỐT]` người từ các chi nhánh khác nhau | Bước 3 kiểm 4 điều kiện Điều 55 trong 3 ngày làm việc; ký số; từ chối theo mẫu lý do; xử lý hàng đợi lỗi đồng bộ; nhập tay văn bản Toà án có hai người xác nhận |
| Lãnh đạo đơn vị | Tối thiểu 2 người | Duyệt cấp hai trên 10 tỷ đồng; duyệt kết xuất trên 500 bản ghi; xem báo cáo và cảnh báo quá hạn |
| Quản trị hệ thống | Tối thiểu 2 người | Cấu hình thời hạn, ngưỡng, bảng giá kỳ mới; quản lý người dùng và phạm vi dữ liệu; mở đợt rà soát quyền; xử lý cảnh báo bảo mật |
| Công dân | Tối thiểu `[CẦN CHỐT]` người, trong đó có người cao tuổi và người ít kinh nghiệm công nghệ | Tra cứu, bản đồ, nộp hồ sơ, theo dõi hồ sơ, thanh toán, bản điện thoại, hiểu được lý do khi bị từ chối hoặc yêu cầu bổ sung |

UAT trên **dữ liệu giả lập**, không trên dữ liệu thật. Mỗi phiên UAT ghi lại: tác vụ, người thực hiện, thời gian hoàn thành, số lần cần trợ giúp, lỗi gặp phải, nhận xét. Tiêu chí đạt: `[CẦN CHỐT]` — đề xuất, mỗi tác vụ chính được hoàn thành bởi tối thiểu 80% người tham gia mà không cần trợ giúp. Ai trả lời: chủ đầu tư.

## 11.8. Những việc chưa làm trong thiết kế hiện tại

Sau đợt này bộ thiết kế có **58 màn hình**: 43 màn hình đã thiết kế trước, cộng 15 màn hình của chín nhóm chức năng bổ sung.

**Chín nhóm chức năng trước đây nằm trong danh sách này đã ra khỏi danh sách.** Chủ đầu tư đã xác định chúng nằm trong hợp đồng hiện tại và chúng đang được thiết kế trong đợt này: quản lý bản đồ chuyển đổi địa chỉ, nhật ký gọi đầu nối, quản lý biểu mẫu và mẫu thông báo, trang tra cứu mã xác minh sổ cái cho công dân, quản lý phiên và thiết bị của cán bộ, xử lý yêu cầu của chủ thể dữ liệu, quản lý thời hạn lưu trữ, chuyên trang tin tức và thông báo chính thức, màn hình chất lượng dữ liệu. Chúng là M-20 và M-21 ở mục 11.1, và nằm trong 58 màn hình phải nghiệm thu.

Những việc sau **vẫn chưa có trong thiết kế** và phải làm tiếp trước khi hệ thống đủ để vận hành. Liệt kê ở đây để không bị bỏ sót khi lập dự toán và tiến độ.

### 1. Bản điện thoại cho cán bộ — chưa có

Thiết kế có 15 màn hình điện thoại, **toàn bộ dành cho công dân**. Không có màn hình điện thoại nào cho cán bộ.

Vấn đề cần quyết: cán bộ cấp xã ở các xã xa trung tâm có cần xử lý hồ sơ trên điện thoại hay không. Lưu ý điều này gắn với nguyên tắc cổng quản trị chỉ truy cập được từ mạng cơ quan (xem [bảo mật](09-bao-mat.md) mục 9.8): nếu cán bộ dùng điện thoại cá nhân ngoài mạng cơ quan thì nguyên tắc đó bị phá, và phải có giải pháp xác thực thiết bị.

`[CẦN CHỐT]` Có làm bản điện thoại cho cán bộ không, cho những tác vụ nào (đề xuất: chỉ xem danh sách việc cần làm và nhận thông báo, không duyệt hồ sơ), và giải quyết vấn đề mạng cơ quan như thế nào? Ai trả lời: Sở Nông nghiệp và Môi trường cùng Văn phòng Đăng ký đất đai.

### 2. Quản trị bảng giá đất và vùng giá trị — chưa có

Màn hình Cài đặt có tab bảng giá đất với hệ số K và số vùng giá trị, nhưng **không có giao diện quản trị bảng giá chi tiết**: nhập và sửa giá theo từng vùng giá trị, quản lý 486 vùng giá trị và ranh giới của chúng, nhập bảng giá kỳ mới theo tệp, so sánh giá bảng với giá giao dịch thực tế đã công bố, và chuẩn bị số liệu cho việc đề xuất điều chỉnh hệ số K.

Đây là công cụ quản trị dữ liệu giá do cơ quan ban hành, **không phải định giá tự động**: ba khối AI, gồm định giá bất động sản bằng mô hình, ngoài phạm vi giai đoạn 1 và chỉ hiện trên giao diện ở trạng thái đang phát triển, xem [tổng quan](00-tong-quan.md) mục 2.2.

Nhu cầu đã được chính thiết kế nêu: giá giao dịch thực tế đang cao hơn bảng giá khoảng 9%, và có nhận định nên xem xét điều chỉnh hệ số K cho kỳ 2027. Không có công cụ thì nhận định này không thực hiện được trên hệ thống.

Phạm vi cần thiết kế thêm: màn hình quản lý vùng giá trị (có bản đồ), màn hình nhập bảng giá kỳ mới (nhập theo tệp và kiểm tra dữ liệu trước khi áp dụng), màn hình so sánh giá bảng và giá thực tế theo vùng và theo thời gian.

### 3. Theo dõi tác vụ định kỳ — chưa có màn hình quản trị

Hệ thống có nhiều tác vụ định kỳ: 4 tác vụ đồng bộ theo lịch, ghi mốc sổ cái, tính cảnh báo quá hạn, đóng dấu kỳ báo cáo, xử lý tệp kết xuất hết hạn, nhắc rà soát quyền, nhắc văn bản ngăn chặn sắp hết hiệu lực, tạo phân vùng trước 3 tháng. Màn hình Tích hợp hệ thống chỉ hiển thị phần đồng bộ với đối tác.

Cần thêm: màn hình theo dõi toàn bộ tác vụ định kỳ (tác vụ nào, lịch, lần chạy cuối, kết quả, chạy lại thủ công).

Màn hình chất lượng dữ liệu, trước đây nằm ở mục này, đã thuộc phạm vi và đang được thiết kế trong M-20.

### 4. Báo cáo định kỳ theo mẫu của Bộ — chưa có

Màn hình Báo cáo hiện là báo cáo quản trị do hệ thống tự định hình. Cơ quan quản lý đất đai có nghĩa vụ báo cáo định kỳ theo **biểu mẫu do Bộ quy định**, với cấu trúc cột, chỉ tiêu, kỳ báo cáo và định dạng tệp cố định.

`[CẦN CHỐT]` Danh mục báo cáo định kỳ phải nộp, biểu mẫu từng báo cáo, kỳ báo cáo (tháng, quý, năm), và cách nộp (tệp, hay nhập vào hệ thống của Bộ, hay kết nối API). Ai trả lời: Sở Nông nghiệp và Môi trường, bộ phận tổng hợp. Nếu phải nộp qua hệ thống của Bộ thì đây có thể là **đầu nối thứ 9**, và phải bổ sung vào [tích hợp](05-tich-hop.md).

### 5. Những việc nhỏ hơn nhưng cần làm

| Việc | Lý do |
|---|---|
| Trạng thái đang tải, rỗng, lỗi của mọi bảng và danh sách | Bản thiết kế là bản tĩnh, chưa có ba trạng thái này. Áp cho cả 58 màn hình |
| Trang thông báo bảo trì | Theo [phi chức năng](10-phi-chuc-nang.md) mục 10.3 |
| Khối AI trên tám màn hình đã chuyển sang trạng thái đang phát triển | Đã làm trên bản thiết kế: 10 khối ở `Main` (3), `Login`, `Search`, `PropertyDetail`, `M-PropertyDetail`, `CaseDetail`, `CitizenDashboard`, `AdminDashboard` dùng thành phần `.wip`, không còn số liệu, không thao tác được. Khi lập trình, giữ nguyên trạng thái này, không nối vào dữ liệu nào |
| Khối theo hình thức giao dịch trên màn hình nộp hồ sơ và màn hình xác thực pháp lý | Bản thiết kế viết cho chuyển nhượng. Bốn hình thức còn lại cần khối khai riêng (điều khoản thế chấp, điều khoản thuê, danh sách người nhận thừa kế kèm tỷ lệ, phần diện tích khi là hồ sơ một phần) và cần cách hiển thị danh sách hồ sơ đang mở trên một thửa đất |

`[CẦN CHỐT]` Bốn hạng mục còn lại ở mục 11.8 (bản điện thoại cho cán bộ, quản trị bảng giá đất và vùng giá trị, theo dõi tác vụ định kỳ, báo cáo định kỳ theo mẫu của Bộ) thuộc phạm vi hợp đồng hiện tại hay giai đoạn sau. Chín nhóm trước đây trong danh sách này đã được chủ đầu tư xác định là trong phạm vi; bốn hạng mục này thì chưa. Ai trả lời: chủ đầu tư.
