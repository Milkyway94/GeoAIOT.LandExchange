# Chương 00 — Tổng quan hệ thống

File này trả lời câu hỏi: hệ thống Sàn giao dịch đất đai thành phố Cần Thơ làm gì, không làm gì, ai dùng, dựa trên căn cứ pháp lý nào, và những nguyên tắc nào không được phép thay đổi trong quá trình triển khai. Đọc trước tất cả các chương khác. Người cần đọc: chủ đầu tư, đơn vị nghiệp vụ, kiến trúc giải pháp, trưởng nhóm phát triển, và công cụ sinh mã.

---

## 1. Mục tiêu hệ thống

Sàn giao dịch đất đai thành phố Cần Thơ là nền tảng giao dịch quyền sử dụng đất do nhà nước vận hành, thí điểm trên địa bàn thành phố Cần Thơ. Chủ quản: Sở Nông nghiệp và Môi trường thành phố Cần Thơ. Đơn vị nghiệp vụ trực tiếp: Văn phòng Đăng ký đất đai thành phố và 28 chi nhánh khu vực I–XXVIII.

Năm mục tiêu cụ thể, đo đếm được:

| Mã | Mục tiêu | Cách đo |
|---|---|---|
| MT-01 | Đưa toàn bộ quy trình giao dịch quyền sử dụng đất lên môi trường điện tử, từ khai hồ sơ đến kết quả cuối của từng hình thức (Giấy chứng nhận mới với chuyển nhượng, tặng cho, thừa kế; đăng ký biến động với thế chấp và cho thuê). Cả năm hình thức đều thuộc giai đoạn 1 | Tỷ lệ hồ sơ hoàn tất hoàn toàn trực tuyến trên tổng hồ sơ tiếp nhận, tách theo từng hình thức giao dịch |
| MT-02 | Kiểm tự động 4 điều kiện giao dịch tại Điều 55 Luật Kinh doanh bất động sản 2023 ngay khi công dân khai hồ sơ, giảm hồ sơ bị trả về ở bước sau | Tỷ lệ hồ sơ bị từ chối ở bước xác thực pháp lý vì không đủ điều kiện Điều 55 |
| MT-03 | Công khai thông tin pháp lý thửa đất, bảng giá đất, quy hoạch và giá giao dịch thực tế để giảm bất đối xứng thông tin | Số lượt tra cứu công khai; tỷ lệ tin rao bán đã xác thực pháp lý |
| MT-04 | Bảo đảm thời hạn giải quyết theo quy định, phát hiện và cảnh báo hồ sơ sắp quá hạn trước khi quá hạn | Tỷ lệ hồ sơ đúng hạn theo từng bước; số hồ sơ quá hạn tại bất kỳ thời điểm |
| MT-05 | Ghi nhật ký bất biến mọi quyết định hành chính trên hệ thống, phục vụ giải trình và thanh tra | Tỷ lệ quyết định có mốc ghi nhận thành công trên sổ cái điện tử |

`[CẦN CHỐT]` Chỉ tiêu định lượng cụ thể cho từng mục tiêu (ví dụ MT-01 đạt bao nhiêu phần trăm sau 12 tháng) chưa có trong tài liệu nguồn. Ai trả lời: Sở Nông nghiệp và Môi trường thành phố Cần Thơ, trong quyết định phê duyệt đề án thí điểm.

---

## 2. Phạm vi

### 2.1 Trong phạm vi

| Nhóm | Nội dung |
|---|---|
| Tra cứu công khai | Tin rao bán, bản đồ thửa đất, bảng giá đất và hệ số K, quy hoạch sử dụng đất, giá giao dịch thực tế đã công bố. Không yêu cầu đăng nhập |
| Danh tính | Đăng nhập bằng VNeID; hoàn thiện hồ sơ lần đầu (liên hệ, tư cách tham gia, đồng ý xử lý dữ liệu cá nhân) |
| Hồ sơ giao dịch | Khai, lưu nháp, ký số, gửi, theo dõi, bổ sung, rút hồ sơ. **Cả năm hình thức giao dịch đều thuộc giai đoạn 1**: chuyển nhượng, tặng cho, thừa kế, thế chấp, cho thuê. Mỗi hình thức đi một đường riêng trong máy trạng thái và có danh mục giấy tờ riêng; xem [chương nghiệp vụ](01-nghiep-vu.md) mục 1 |
| Nhiều hồ sơ trên một thửa đất | Một thửa đất được có nhiều hồ sơ mở đồng thời khi các hình thức tương thích với nhau, theo ma trận tương thích; ràng buộc thực thi ở cơ sở dữ liệu, không chỉ ở tầng ứng dụng. Xem [chương nghiệp vụ](01-nghiep-vu.md) mục 3.4 |
| Nghiệp vụ cán bộ | Tiếp nhận, xác thực pháp lý theo 4 điều kiện Điều 55, duyệt, từ chối theo mẫu lý do chuẩn, yêu cầu bổ sung, chuyển cán bộ, phân công và cân đối tải |
| Ngăn chặn | Ghi nhận và quản lý văn bản ngăn chặn, kê biên, thế chấp, quy hoạch thu hồi; tự tạm dừng hồ sơ đang mở khi có văn bản mới |
| Tài chính | Tính tạm nghĩa vụ tài chính, thu qua Cổng thanh toán Dịch vụ công quốc gia, đặt cọc giữ tại Kho bạc Nhà nước, đối soát Kho bạc, giải ngân và hoàn trả theo trạng thái hồ sơ |
| Phản ánh | Phản ánh kiến nghị, khiếu nại, tố cáo với ba thời hạn trả lời khác nhau |
| Quản trị | Người dùng và phân quyền, nhật ký kiểm toán, báo cáo thống kê, cấu hình SLA và ngưỡng kiểm soát, danh mục hành chính theo phiên bản, bảng giá đất |
| Tích hợp | 8 đầu nối với hệ thống bên ngoài, hàng đợi lỗi đồng bộ, lịch đồng bộ, quy tắc xử lý xung đột dữ liệu |
| Tài khoản cán bộ | Cán bộ đăng nhập bằng tài khoản nội bộ do sàn quản lý, bắt buộc xác thực hai yếu tố, giới hạn dải IP mạng cơ quan cho cổng quản trị. Không dùng VNeID cho cán bộ, không liên kết thư mục người dùng của cơ quan. Chi tiết ở [chương phân quyền](06-phan-quyen.md) và [chương bảo mật](09-bao-mat.md) |
| Khả năng nhân bản sang tỉnh khác | **Yêu cầu hợp đồng**, không phải định hướng. Mọi dữ liệu và quy tắc đặc thù địa phương phải là dữ liệu cấu hình, không viết cứng trong mã nguồn; phải dựng được một bản triển khai bằng bộ dữ liệu của địa phương thứ hai, và có tiêu chí nghiệm thu riêng cho việc này. Kiến trúc giữ **một bản triển khai cho một tỉnh**: nhân bản là triển khai bản mới với tham số mới, không phải nhiều tỉnh trong một cơ sở dữ liệu. Xem [kiến trúc](02-kien-truc.md), [phi chức năng](10-phi-chuc-nang.md) mục 10.8 và [kế hoạch](11-ke-hoach.md) |
| Chín nhóm chức năng bổ sung | Chín nhóm trước đây thiếu thiết kế màn hình nay thuộc phạm vi và đang được thiết kế trong đợt này: quản lý bản đồ chuyển đổi địa chỉ; nhật ký gọi đầu nối; quản lý biểu mẫu và mẫu thông báo; trang tra cứu mã xác minh sổ cái cho công dân; quản lý phiên và thiết bị của cán bộ; xử lý yêu cầu của chủ thể dữ liệu; quản lý thời hạn lưu trữ; chuyên trang tin tức và thông báo chính thức; màn hình chất lượng dữ liệu. 15 màn hình, nâng bộ thiết kế từ 43 lên 58 màn hình; xem [kế hoạch](11-ke-hoach.md) mục 11.1 |

### 2.2 Ngoài phạm vi — hệ thống KHÔNG làm

| Không làm | Lý do |
|---|---|
| Không ghi, sửa hoặc xoá dữ liệu hồ sơ địa chính trên VNPT iLIS | iLIS là nguồn dữ liệu gốc. Sàn chỉ đọc và đối chiếu |
| Không cấp tài khoản riêng cho công dân, không tự làm KYC | Danh tính lấy từ VNeID mức 2 theo quy định về định danh và xác thực điện tử |
| Không giữ tiền của công dân trên tài khoản của sàn | Tiền nằm tại tài khoản Kho bạc Nhà nước. Sàn không có quyền rút tiền |
| Không là một bên trong hợp đồng, không bảo lãnh giao dịch, không thu hoa hồng | Sàn là kênh dịch vụ công, không phải sàn môi giới thương mại |
| Không phán quyết tranh chấp dân sự giữa hai bên, kể cả tranh chấp về tiền cọc | Thẩm quyền thuộc toà án và cơ quan có thẩm quyền |
| Không cấp Giấy chứng nhận quyền sử dụng đất | Thẩm quyền thuộc cơ quan đăng ký đất đai; sàn chỉ liên thông hồ sơ và theo dõi tiến độ |
| Không thay thế công chứng | Hợp đồng do tổ chức công chứng thực hiện; sàn liên thông kết quả |
| Không xác định lại nghĩa vụ thuế | Số thuế do cơ quan thuế xác định; sàn hiển thị và thu hộ qua cổng thanh toán |
| Không xoá hồ sơ giao dịch đã nộp theo yêu cầu của chủ thể dữ liệu | Hồ sơ đã nộp là tài liệu lưu trữ nhà nước. Quyền rút lại đồng ý chỉ áp dụng cho mục đích không bắt buộc |
| Không môi giới, không đăng tin của bên thứ ba không phải người có quyền sử dụng đất | Người đăng tin phải là người đứng tên trên Giấy chứng nhận hoặc người được uỷ quyền hợp pháp |
| Không định giá bất động sản tự động bằng mô hình học máy | Tách sang giai đoạn sau. Kết quả định giá tự động hiển thị trên cổng của cơ quan nhà nước sẽ bị hiểu là giá do cơ quan xác định, trong khi cơ quan chỉ có thẩm quyền về bảng giá đất và hệ số K. Giai đoạn 1 chỉ có giá tham chiếu nhà nước tính theo bảng giá nhân hệ số K, và giá giao dịch thực tế đã công bố |
| Không xác thực hồ sơ tự động bằng bóc tách văn bản (OCR, NLP) | Tách sang giai đoạn sau. Kết luận về tính hợp lệ của giấy tờ là quyết định hành chính, phải do cán bộ ký số; giai đoạn 1 không đưa kết quả bóc tách tự động vào đường ra quyết định |
| Không gợi ý tìm kiếm bằng mô hình học máy | Tách sang giai đoạn sau. Tra cứu giai đoạn 1 dùng bộ lọc tường minh (phường xã, loại đất, giá, diện tích) để công dân kiểm chứng được vì sao một kết quả xuất hiện |

Ba khối AI nêu trên **ngoài phạm vi giai đoạn 1**: không lập trình, không có API, không có bảng dữ liệu. Nhưng chủ đầu tư quyết định **vẫn giữ chúng trên giao diện ở trạng thái đang phát triển**, để thể hiện lộ trình.

Hệ quả bắt buộc khi hiện thực: tám màn hình có khối AI (`Main`, `Login`, `Search`, `PropertyDetail`, `M-PropertyDetail`, `CaseDetail`, `CitizenDashboard`, `AdminDashboard`) dùng thành phần dùng chung cho trạng thái đang phát triển, mô tả ở [design system](08-design-system.md) mục 8.7a. Hai điều quan trọng nhất trong sáu quy tắc của thành phần đó: **khối không chứa bất kỳ con số nào** và **không thao tác được**. Tên mô hình, phiên bản mô hình, số độ tin cậy và nhãn "AI-Powered" trên bản thiết kế cũ là số minh hoạ, không phải cam kết, và không được giữ lại dưới bất kỳ hình thức nào — kể cả bên trong khối đang phát triển.

Khi nào bàn tiếp giai đoạn sau thì phải trả lời trước ba việc: nguồn dữ liệu huấn luyện, cơ chế giải trình kết quả cho công dân, và mức trách nhiệm pháp lý khi mô hình sai.

`[CẦN CHỐT]` Phạm vi địa lý thí điểm: toàn bộ 103 đơn vị hành chính cấp xã ngay từ đầu, hay triển khai theo đợt theo khu vực đăng ký I–XXVIII. Ai trả lời: Văn phòng Đăng ký đất đai thành phố.

---

## 3. Các bên liên quan và vai trò

| Bên liên quan | Vai trò trong hệ thống | Tư cách truy cập |
|---|---|---|
| Công dân | Người có quyền sử dụng đất, hoặc bên nhận trong một trong năm hình thức giao dịch (nhận chuyển nhượng, nhận tặng cho, nhận thừa kế, bên thuê). Khai và gửi hồ sơ, đặt cọc nếu hình thức có bước này, nộp nghĩa vụ tài chính, theo dõi tiến độ, gửi phản ánh và khiếu nại | Tài khoản VNeID mức 2 (`citizen`) |
| Tổ chức | Doanh nghiệp, tổ chức tham gia giao dịch thông qua người đại diện. Bắt buộc dùng định danh tổ chức từ 01/7/2025 | Người đại diện đăng nhập VNeID, gắn định danh tổ chức (`organization_rep`) |
| UBND cấp xã | Tiếp nhận hồ sơ, là cơ quan có thẩm quyền đất đai ở cấp xã theo Nghị định 151/2025/NĐ-CP. Thực hiện qua Trung tâm Phục vụ hành chính công | Cán bộ tiếp nhận (`receiving_officer`) |
| Chi nhánh Văn phòng Đăng ký đất đai khu vực I–XXVIII | Xác thực pháp lý, kiểm 4 điều kiện Điều 55, đăng ký biến động, đăng bộ sang tên | Cán bộ xác thực (`verification_officer`) |
| Sở Nông nghiệp và Môi trường | Chủ quản hệ thống. Duyệt hồ sơ vượt ngưỡng, duyệt kết xuất dữ liệu, ban hành cấu hình nghiệp vụ | Lãnh đạo đơn vị (`unit_leader`), Quản trị hệ thống (`system_admin`) |
| Tổ chức công chứng | Công chứng hợp đồng giao dịch, trả kết quả liên thông về sàn | Hệ thống ngoài, không có tài khoản người dùng trên sàn |
| Kho bạc Nhà nước | Giữ tiền đặt cọc và thu ngân sách. Ra lệnh giải ngân và hoàn trả căn cứ trạng thái hồ sơ | Hệ thống ngoài, đối soát hai lần mỗi ngày |
| Cơ quan thuế | Xác định nghĩa vụ tài chính của giao dịch | Hệ thống ngoài |
| Toà án nhân dân | Cung cấp bản án, quyết định áp dụng biện pháp khẩn cấp tạm thời, văn bản ngăn chặn | Hệ thống ngoài, **chưa kết nối**, đang nhập tay |
| Cơ quan Thi hành án dân sự | Cung cấp quyết định kê biên | Hệ thống ngoài, tự động qua trục liên thông |
| Tổ chức tín dụng | Bên nhận thế chấp trong hồ sơ `case_type = mortgage`. Thông tin đăng ký thế chấp về sàn qua VNPT iLIS | Không có tài khoản người dùng trên sàn ở giai đoạn 1; ghi nhận là một bên tham gia hồ sơ (`case_party` vai `mortgagee`) |

`[CẦN CHỐT]` Tổ chức tín dụng tham gia hồ sơ thế chấp theo cách nào: chỉ được cán bộ và công dân khai vào hồ sơ rồi đối chiếu với đăng ký thế chấp trên iLIS, hay cần một tư cách truy cập riêng để ký số xác nhận hợp đồng thế chấp trên sàn. Nếu cần tư cách riêng thì phải bổ sung vai trò, luồng đăng nhập cho tổ chức tín dụng và đầu nối thứ 9. Ai trả lời: Văn phòng Đăng ký đất đai thành phố cùng Ngân hàng Nhà nước chi nhánh khu vực.

`[CẦN CHỐT]` Cơ quan Thi hành án dân sự và Toà án nhân dân được tài liệu nguồn mô tả khác nhau: danh sách 8 đầu nối chỉ liệt kê "Toà án nhân dân", trong khi màn hình `Restrictions.dc.html` tách riêng nguồn "Cơ quan Thi hành án dân sự" đã tự động và nguồn "Toà án nhân dân" chưa nối. Câu hỏi: hai nguồn này là hai đầu nối riêng hay một đầu nối chung qua trục liên thông. Ai trả lời: đơn vị quản trị trục liên thông của thành phố.

---

## 4. Sơ đồ ngữ cảnh hệ thống

```mermaid
flowchart TB
    subgraph NGUOI_DUNG["Người dùng"]
        CD["Công dân / Tổ chức<br/>(cổng công dân, bản điện thoại)"]
        CB["Cán bộ<br/>(cổng quản trị)"]
    end

    SAN["SÀN GIAO DỊCH ĐẤT ĐAI<br/>TP CẦN THƠ<br/>(hồ sơ giao dịch, tin rao bán,<br/>xác thực Điều 55, đặt cọc,<br/>nhật ký kiểm toán)"]

    ILIS["1. VNPT iLIS<br/>Hồ sơ địa chính<br/>NGUỒN GỐC — chỉ đọc"]
    VNEID["2. VNeID / CSDL quốc gia<br/>về dân cư<br/>Danh tính, đăng nhập"]
    PAY["3. Cổng thanh toán<br/>Dịch vụ công quốc gia<br/>Thu phí, lệ phí, thuế, cọc"]
    KB["4. Kho bạc Nhà nước<br/>Giữ cọc, thu ngân sách,<br/>đối soát"]
    THUE["5. Cơ quan thuế<br/>Xác định nghĩa vụ tài chính"]
    CC["6. Tổ chức công chứng<br/>Liên thông hợp đồng"]
    TA["7. Toà án nhân dân<br/>Bản án, ngăn chặn<br/>CHƯA KẾT NỐI — nhập tay"]
    DN["8. CSDL quốc gia về<br/>doanh nghiệp<br/>CHƯA KẾT NỐI"]
    SOCAI["Sổ cái điện tử<br/>Chuỗi băm nội bộ,<br/>mạng Hyperledger Besu<br/>cấp thành phố (4 cơ quan),<br/>NDAChain ở Pha 3 trở đi"]

    CD --> SAN
    CB --> SAN
    SAN <--> ILIS
    SAN <--> VNEID
    SAN <--> PAY
    SAN <--> KB
    SAN <--> THUE
    SAN <--> CC
    TA -.->|"nhập tay từ<br/>văn bản giấy"| SAN
    DN -.->|"kiểm tra thủ công<br/>giấy đăng ký kinh doanh"| SAN
    SAN --> SOCAI
```

Sổ cái điện tử không phải một đầu nối bên ngoài như tám đầu nối trên, nên không đánh số cùng danh sách đó: nó là **ba lớp trong một lộ trình** mà hệ thống ghi mốc lên. Lớp một là chuỗi băm nội bộ trong cơ sở dữ liệu của sàn, cộng ký số qua tổ chức chứng thực được công nhận và dấu thời gian theo RFC 3161. Lớp hai là **mạng Hyperledger Besu riêng cấp thành phố**, bốn node xác thực do bốn cơ quan vận hành cộng một node khởi tạo của đơn vị vận hành sàn. Lớp ba là NDAChain, hạ tầng blockchain quốc gia, ở Pha 3 trở đi. Lộ trình, bốn cơ quan vận hành node và điều kiện hành chính: xem [kế hoạch](11-ke-hoach.md) mục 11.4a; hai việc còn phải chốt là `CC-101` và `CC-102` ở [việc cần chốt](12-viec-can-chot.md).

Chi tiết giao thức, chiều dữ liệu, tần suất đồng bộ và xử lý lỗi của từng đầu nối: xem [chương tích hợp hệ thống](05-tich-hop.md).

---

## 5. Căn cứ pháp lý

| Văn bản | Nội dung liên quan | Ảnh hưởng tới thiết kế |
|---|---|---|
| Luật Đất đai 2024 (số 31/2024/QH15) | Luật nền về quyền sử dụng đất, đăng ký biến động, bảng giá đất cập nhật hằng năm | Mô hình thửa đất, Giấy chứng nhận, đăng ký biến động; bảng giá đất lưu theo kỳ |
| Điều 55 Luật Kinh doanh bất động sản 2023 | 4 điều kiện để quyền sử dụng đất được đưa vào giao dịch | Khối kiểm 4 điều kiện ở bước khai hồ sơ và bước xác thực pháp lý. Xem [chương nghiệp vụ](01-nghiep-vu.md) mục kiểm 4 điều kiện |
| Nghị định 151/2025/NĐ-CP | Chuyển thẩm quyền đất đai về cấp xã | Bước tiếp nhận hồ sơ do UBND cấp xã thực hiện; phạm vi dữ liệu cán bộ gắn với đơn vị hành chính cấp xã |
| Nghị quyết 1668/NQ-UBTVQH15 | Sắp xếp đơn vị hành chính, hiệu lực 01/7/2025: bỏ cấp huyện. Cần Thơ hợp nhất với Hậu Giang và Sóc Trăng, còn 103 đơn vị hành chính cấp xã gồm 31 phường và 72 xã | Danh mục hành chính lưu theo phiên bản; bản đồ chuyển đổi địa chỉ cũ sang đơn vị mới; mọi bộ lọc địa bàn chỉ có hai cấp: thành phố và phường/xã |
| Nghị định 13/2023/NĐ-CP | Bảo vệ dữ liệu cá nhân. Quyền chủ thể dữ liệu: xem, kết xuất, rút lại đồng ý, yêu cầu xoá | Màn hình Tài khoản mục "Dữ liệu của tôi"; thông báo xử lý dữ liệu cá nhân; ngoại lệ không xoá hồ sơ đã nộp vì là tài liệu lưu trữ nhà nước |
| Nghị định 69/2024/NĐ-CP | Định danh và xác thực điện tử; bắt buộc với tổ chức từ 01/7/2025 | Tổ chức phải dùng định danh tổ chức mức 2; không có đường đăng ký email và mật khẩu cho công dân |
| Quy định về đăng nhập cổng dịch vụ công bằng định danh điện tử từ 01/7/2024 | Chỉ cho đăng nhập bằng định danh điện tử | VNeID là cách đăng nhập duy nhất của bên dân. Không thiết kế đăng ký tài khoản bằng email và mật khẩu, không thiết kế KYC riêng |
| TCVN 11930:2017 | Yêu cầu an toàn hệ thống thông tin theo cấp độ | Phân vùng mạng, kiểm soát truy cập, ghi nhật ký, sao lưu. Xem [chương phân quyền](06-phan-quyen.md) |
| ISO/IEC 27001 | Hệ thống quản lý an toàn thông tin | Chính sách tài khoản cán bộ, rà soát quyền định kỳ, quản lý sự cố |
| Quy định về quản lý thuế | Tiền chậm nộp khi quá hạn nghĩa vụ tài chính | Cảnh báo hạn nộp trên màn hình nộp nghĩa vụ tài chính |

`[CẦN CHỐT]` Hệ thống được xác định cấp độ an toàn thông tin mấy theo TCVN 11930:2017, và đã có quyết định phê duyệt cấp độ chưa. Việc này quyết định yêu cầu kiểm soát truy cập, mã hoá và giám sát. Ai trả lời: đơn vị chuyên trách an toàn thông tin của Sở, cùng Sở Khoa học và Công nghệ thành phố.

`[CẦN CHỐT]` Số hiệu và ngày ban hành của quyết định về mức phí, lệ phí của Hội đồng nhân dân thành phố mà màn hình nộp nghĩa vụ tài chính dẫn chiếu. Ai trả lời: phòng tài chính của Sở.

---

## 6. Nguyên tắc thiết kế không thương lượng

Bảy nguyên tắc dưới đây đã được tuyên bố trong thiết kế đã chốt với khách hàng. Không được thay đổi khi triển khai; mọi đề xuất khác phải được chủ quản phê duyệt bằng văn bản.

| Mã | Nguyên tắc | Hệ quả bắt buộc trong mã nguồn |
|---|---|---|
| NT-01 | Sàn không phải một bên trong hợp đồng, không bảo lãnh giao dịch, không phán quyết tranh chấp dân sự | Không có chức năng nào cho cán bộ "quyết định" ai đúng trong tranh chấp. Tiền cọc tranh chấp giữ nguyên tại Kho bạc đến khi hai bên thoả thuận hoặc có phán quyết của toà: trạng thái `escrow_deposit.status = disputed`, không có đường chuyển trực tiếp sang `released` hay `refunded` |
| NT-02 | Hồ sơ địa chính trên VNPT iLIS là nguồn gốc; sàn không ghi đè | Mọi đầu nối tới iLIS chỉ đọc. Khi lệch dữ liệu thì tạm khoá giao dịch thửa đất (`land_parcel.trade_status = 'locked'`) và đẩy bản ghi vào hàng đợi lỗi đồng bộ để cán bộ địa chính quyết định, không tự chọn bên nào đúng |
| NT-03 | VNeID là cách đăng nhập duy nhất **của công dân**. Cán bộ dùng tài khoản nội bộ của sàn, không dùng VNeID | Cổng công dân: không có bảng mật khẩu cho công dân, không có luồng đăng ký, không có luồng quên mật khẩu, không có luồng KYC riêng; danh tính là dữ liệu chỉ đọc lấy từ VNeID, sai sót thì công dân sửa trên ứng dụng VNeID. Cổng quản trị: tài khoản cán bộ lưu trong cơ sở dữ liệu của sàn, đặt sau một interface định danh cán bộ để sau đổi sang thư mục người dùng của cơ quan hoặc SSO thành phố mà không phải viết lại nghiệp vụ; mật khẩu không được là yếu tố duy nhất. Chi tiết ở [chương phân quyền](06-phan-quyen.md) và [chương bảo mật](09-bao-mat.md) |
| NT-04 | Mọi thao tác duyệt, từ chối, sửa dữ liệu pháp lý đều ghi nhật ký kiểm toán kèm người quyết định và ghi mốc lên sổ cái điện tử. Không thể tắt | Ghi nhật ký nằm trong cùng giao dịch cơ sở dữ liệu với hành vi nghiệp vụ. Ghi mốc sổ cái là tác vụ bất đồng bộ có hàng đợi và cơ chế thử lại, không được phép mất. Sổ cái là ba lớp trong một lộ trình (chuỗi băm nội bộ, mạng Hyperledger Besu cấp thành phố, NDAChain ở Pha 3 trở đi) và đặt sau pattern Adapter/Strategy, nên đổi lớp bằng cấu hình mà không sửa nghiệp vụ. Không có cờ cấu hình, biến môi trường hay nhánh mã nào tắt được việc ghi mốc; sổ cái không khả dụng thì bản ghi nằm chờ và giao diện không hiển thị mã giả |
| NT-05 | Từ chối hồ sơ phải chọn lý do theo mẫu chuẩn kèm căn cứ pháp lý; công dân có quyền khiếu nại trong 30 ngày | `reject_reason_code` là bắt buộc và phải thuộc danh mục `reject_reason`, mỗi mã gắn với điều khoản pháp lý. Không cho nhập lý do tự do thay thế |
| NT-06 | Giấy tờ nhân thân hai bên lấy tự động từ VNeID, công dân không phải nộp. Giấy uỷ quyền đã công chứng là giấy tờ duy nhất sàn yêu cầu nộp mà không có trong cơ sở dữ liệu quốc gia | Danh mục thành phần hồ sơ phải đánh dấu loại giấy tờ nào do hệ thống tự lấy, loại nào công dân nộp. Không được dựng trường tải lên cho giấy tờ nhân thân |
| NT-07 | Danh mục hành chính lưu theo phiên bản, tra được địa chỉ cũ trên Giấy chứng nhận cấp trước 01/7/2025 | Bảng `admin_unit` có `valid_from`, `valid_to`, `previous_code`; bảng `admin_unit_mapping` nối đơn vị cũ sang đơn vị mới, cho phép quan hệ một đơn vị cũ sang nhiều đơn vị mới. Không bao giờ sửa tại chỗ bản ghi đơn vị hành chính |

Hai hệ quả trực tiếp cần nhắc lại vì dễ bị làm sai:

- Cần Thơ đã bỏ cấp huyện từ 01/7/2025. Toàn bộ giao diện, báo cáo, bộ lọc và dữ liệu chỉ có hai cấp: thành phố và 103 đơn vị cấp xã (31 phường, 72 xã). Tên cấp huyện cũ chỉ xuất hiện trong một bối cảnh duy nhất: hiển thị địa chỉ lịch sử ghi trên Giấy chứng nhận cấp trước 01/7/2025, kèm nhãn rõ ràng rằng đây là địa chỉ cũ.
- Khi một địa chỉ cũ tách vào nhiều đơn vị mới, hệ thống không tự chọn. Bản ghi vào hàng đợi `e_addr_unresolved` để cán bộ địa chính chọn đơn vị. Đây là nguyên nhân chính làm bước đăng bộ chậm, nên không được rút gọn bằng cách đoán.
- Hai cổng có hai cách đăng nhập khác nhau và không được trộn: cổng công dân chỉ có VNeID, cổng quản trị chỉ có tài khoản nội bộ kèm yếu tố thứ hai. Không có đường nào cho cán bộ đăng nhập cổng quản trị bằng VNeID, và không có đường nào cho công dân đăng nhập bằng mật khẩu.
- Không được viết cứng bất cứ thứ gì đặc thù Cần Thơ: tên và mã đơn vị hành chính, số lượng chi nhánh đăng ký, tiền tố mã hồ sơ, bảng giá đất, hệ số K, vùng giá trị, danh mục giấy tờ, dải IP. Tất cả là dữ liệu nạp khi triển khai. Đây là yêu cầu hợp đồng về khả năng nhân bản, kiểm được bằng việc dựng bản triển khai thứ hai.

---

## 7. Thuật ngữ

Bảng này là nguồn duy nhất về cách đặt tên. Tên bảng, trường, endpoint và enum trong toàn bộ mã nguồn phải lấy từ cột "Tên dùng trong mã".

| Thuật ngữ tiếng Việt | Tên dùng trong mã | Ghi chú |
|---|---|---|
| Thửa đất | `land_parcel` | Không dùng "lô đất" |
| Giấy chứng nhận quyền sử dụng đất | `certificate` | Viết tắt trong giao diện: GCN |
| Hồ sơ giao dịch | `transaction_case` | Không dùng "đơn". Mã hiển thị dạng `CT-xx-nnn-nnn` |
| Hình thức giao dịch | `case_type` | enum `case_type`: `transfer` chuyển nhượng, `gift` tặng cho, `inheritance` thừa kế, `mortgage` thế chấp, `lease` cho thuê. Cả năm đều thuộc giai đoạn 1. Đây là tên trường trong [mô hình dữ liệu](03-mo-hinh-du-lieu.md) và trong [đặc tả API](04-api.md); bản thảo trước dùng tên `transaction_type`, không dùng nữa |
| Chuyển nhượng | `case_type = transfer` | Hình thức đi đủ 7 bước, dùng làm đường tham chiếu |
| Tặng cho | `case_type = gift` | Không có bước đặt cọc. Bên nhận là `donee` |
| Thừa kế | `case_type = inheritance` | Nhiều người nhận trên cùng một hồ sơ, mỗi người một dòng `case_party` vai `heir` kèm tỷ lệ phần nhận |
| Thế chấp | `case_type = mortgage` | Bỏ bước đặt cọc và bỏ bước công bố tin rao bán. Bên nhận thế chấp là tổ chức tín dụng |
| Cho thuê | `case_type = lease` | Bỏ bước đặt cọc và bỏ bước công bố tin rao bán. Có thời hạn thuê từ ngày đến ngày |
| Ma trận tương thích giữa các hình thức | `transaction_type_compatibility` | Bảng tra quyết định hai hồ sơ hình thức nào mở được cùng lúc trên một thửa đất. Xem [chương nghiệp vụ](01-nghiep-vu.md) mục 3.4 và [mô hình dữ liệu](03-mo-hinh-du-lieu.md) |
| Tin rao bán | `listing` | Không dùng từ tiếng Anh trong văn bản tiếng Việt |
| Bước quy trình | `transaction_case.step_no` | 7 bước nghiệp vụ, xem [chương nghiệp vụ](01-nghiep-vu.md) |
| Trạng thái hồ sơ | `case_state` | enum snake_case, một tập trạng thái chung cho cả năm hình thức; xem [chương nghiệp vụ](01-nghiep-vu.md) mục 3 và [mô hình dữ liệu](03-mo-hinh-du-lieu.md) mục 11 |
| Điều kiện giao dịch theo Điều 55 | `verification_check` | 4 điều kiện, mỗi điều kiện có kết quả `pass`, `fail`, `manual_check` |
| Ngăn chặn, hạn chế quyền | `parcel_restriction` | enum loại: `seizure`, `mortgage`, `planning_recovery`, `court_order` |
| Kê biên thi hành án | `restriction_type = seizure` | |
| Ngăn chặn do thế chấp | `restriction_type = mortgage` | Văn bản ghi nhận thửa đất đang thế chấp, khác với hồ sơ giao dịch `case_type = mortgage`; phân biệt bằng ngữ cảnh bảng |
| Quy hoạch thu hồi | `restriction_type = planning_recovery` | |
| Đặt cọc | `escrow_deposit` | Tiền giữ tại Kho bạc Nhà nước. Chỉ có ở `transfer` và `gift`; `mortgage` và `lease` không có bước này |
| Điều khoản thế chấp | `case_mortgage_detail` | Số tiền bảo đảm, thời hạn, phần diện tích thế chấp |
| Điều khoản cho thuê | `case_lease_detail` | Thời hạn thuê, giá thuê, phần diện tích cho thuê |
| Căn cứ thừa kế | `case_inheritance_detail` | Theo di chúc hoặc theo pháp luật, kèm văn bản khai nhận di sản |
| Nghĩa vụ tài chính | `fee_item` | Thuế, lệ phí, phí |
| Biên lai điện tử | `payment_transaction.receipt_no` và `payment_transaction.receipt_document_key` | Không có bảng riêng cho biên lai |
| Đối soát Kho bạc | `treasury_reconciliation` | |
| Đơn vị hành chính | `admin_unit` | enum `admin_unit_level` chỉ hai cấp: `city`, và `ward` (phường) cùng `commune` (xã) |
| Mã đơn vị hành chính | `admin_unit_code` | Khoá dùng cho phạm vi dữ liệu của cán bộ |
| Chi nhánh Văn phòng Đăng ký đất đai | `registry_branch` | 28 chi nhánh khu vực I–XXVIII |
| Phản ánh, kiến nghị | `complaint` | `complaint_type = feedback` |
| Khiếu nại | `complaint_type = appeal` | Thời hạn 30 ngày |
| Tố cáo | `complaint_type = denunciation` | Thời hạn 30 ngày, bảo vệ danh tính người tố cáo |
| Uỷ quyền | `delegation` | Phải có văn bản công chứng |
| Nhật ký kiểm toán | `audit_log` | |
| Mốc ghi trên sổ cái | `blockchain_anchor` | Ghi lên lớp sổ cái đang dùng theo lộ trình: chuỗi băm nội bộ, mạng Hyperledger Besu cấp thành phố, NDAChain ở Pha 3 trở đi |
| Bảng giá đất | `land_price_table` | Theo kỳ, kỳ hiện hành áp dụng từ 01/01/2026 |
| Hệ số K | `k_coefficient` | Đất ở đô thị 1,15; đất nông nghiệp 1,00 |
| Vùng giá trị | `land_price_zone` | 486 vùng |
| Thời hạn xử lý | các khoá nhóm `sla` trong `system_setting` | Không có bảng riêng: thời hạn từng bước lưu thành khoá cấu hình, ví dụ `sla_step3_verify_days`. Xem [chương nghiệp vụ](01-nghiep-vu.md) mục 7.1 |
| Ngưỡng kiểm soát | các khoá nhóm `control_threshold` trong `system_setting` | Cấu hình, xem [chương nghiệp vụ](01-nghiep-vu.md) |
| Cờ rủi ro | `risk_flag_code` | enum: `low_price`, `quick_resale`, `land_accumulation`, `high_value`, `owner_mismatch`, `area_mismatch`. Không có giá trị cho tranh chấp: tranh chấp xử lý bằng `parcel_restriction` và trạng thái `suspended` của hồ sơ |
| Khả năng giao dịch của thửa đất | `trade_status` | enum `parcel_trade_status`: `tradable`, `restricted`, `in_case`, `locked`, `not_digitized`. `in_case` không đồng nghĩa với chặn hồ sơ mới, xem [chương nghiệp vụ](01-nghiep-vu.md) mục 3.4 |

`[CẦN CHỐT]` Quy tắc sinh mã hồ sơ `CT-xx-nnn-nnn`: hai chữ cái sau `CT` trong dữ liệu mẫu trên thiết kế không nhất quán với đơn vị hành chính của thửa đất (ví dụ mã `CT-NK-025-148` gắn với thửa ở Phường Tân An). Câu hỏi: phần `xx` là mã đơn vị hành chính, mã chi nhánh khu vực, hay mã tuỳ ý, và phần số được sinh theo quy tắc nào. Ai trả lời: Văn phòng Đăng ký đất đai thành phố.

---

## 8. Cách đọc bộ tài liệu

| Chương | Trả lời câu hỏi |
|---|---|
| [00 — Tổng quan](00-tong-quan.md) | Hệ thống làm gì, không làm gì, dựa trên căn cứ nào, nguyên tắc nào không đổi |
| [01 — Nghiệp vụ](01-nghiep-vu.md) | Quy trình 7 bước, máy trạng thái, kiểm 4 điều kiện Điều 55, SLA, ngưỡng kiểm soát, quy tắc nghiệp vụ `BR-nnn` |
| [02 — Kiến trúc hệ thống](02-kien-truc.md) | Kiến trúc microservices chín service theo bản chốt, hạ tầng, triển khai |
| [03 — Mô hình dữ liệu](03-mo-hinh-du-lieu.md) | Bảng, trường, quan hệ, chỉ mục |
| [04 — Đặc tả API](04-api.md) | Hợp đồng từng endpoint, tham số, mã lỗi |
| [05 — Tích hợp hệ thống](05-tich-hop.md) | 8 đầu nối, giao thức, xử lý lỗi và xung đột |
| [06 — Phân quyền](06-phan-quyen.md) | Vai trò, ma trận quyền, phạm vi dữ liệu, bảo mật tài khoản cán bộ |
| [07 — Màn hình](07-man-hinh.md) | Danh sách màn hình, route, API gọi tới, điều hướng, thành phần giao diện dùng lại |
| [08 — Hệ thống thiết kế giao diện](08-design-system.md) | Token màu, phông chữ, khoảng cách, tiêu chí nghiệm thu giao diện |
| [09 — Bảo mật và bảo vệ dữ liệu cá nhân](09-bao-mat.md) | Mô hình nguy cơ, biện pháp kiểm soát, nghĩa vụ theo Nghị định 13/2023/NĐ-CP, rủi ro còn lại của tài khoản cán bộ |
| [10 — Yêu cầu phi chức năng](10-phi-chuc-nang.md) | Hiệu năng, khả dụng, sao lưu, lưu trữ, các điểm phải tham số hoá để nhân bản |
| [11 — Kế hoạch xây dựng và nghiệm thu](11-ke-hoach.md) | Phân rã khối công việc, lộ trình sổ cái hybrid hai pha, thứ tự xây dựng, rủi ro, tiêu chí nghiệm thu, chiến lược kiểm thử |
| [12 — Việc cần chốt](12-viec-can-chot.md) | Danh mục `CC-nn`: việc còn chờ cơ quan trả lời, ai trả lời, chặn phần nào |

Thứ tự đọc khuyến nghị: 00 trước, rồi 01, rồi 06, rồi 07. Các chương 02 đến 05 và 08, 09 đọc khi bắt đầu hiện thực. Chương 10 đến 12 đọc khi lập kế hoạch và khi nghiệm thu.

Nguồn chuẩn khi hai chương nói khác nhau: tên bảng, tên cột và giá trị enum lấy theo migration trong `../db/<schema>/migrations/` (mô tả ở [mô hình dữ liệu](03-mo-hinh-du-lieu.md)); đường dẫn và tham số API lấy theo `../contracts/openapi/` (mô tả ở [đặc tả API](04-api.md)). `../specs/schema.sql` và `../specs/openapi.yaml` là bản gộp sinh tự động từ hai nguồn đó (`db/gop-schema.sh`, `contracts/openapi/gop-openapi.py`), để đọc một chỗ; không sửa tay.
