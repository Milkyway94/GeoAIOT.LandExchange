# Chương 01 — Nghiệp vụ và quy trình

File này trả lời câu hỏi: hồ sơ giao dịch đi qua những bước nào, hình thức giao dịch nào bỏ bước nào, ai làm gì ở mỗi bước, trạng thái nào chuyển sang trạng thái nào với điều kiện gì, khi nào một thửa đất được có nhiều hồ sơ mở cùng lúc, thời hạn tính thế nào, và hệ thống tự làm gì khi vượt ngưỡng kiểm soát. Người cần đọc: cán bộ nghiệp vụ để nghiệm thu, lập trình viên và công cụ sinh mã để hiện thực. Mọi quyết định có thể lập trình được đánh số `BR-nnn` ở mục 11 để mã nguồn tham chiếu.

Khái niệm và tên gọi dùng trong file này lấy từ [chương tổng quan](00-tong-quan.md) mục Thuật ngữ.

---

## 1. Quy trình 7 bước và năm hình thức giao dịch

Giai đoạn 1 làm cả **năm hình thức giao dịch**: chuyển nhượng (`transfer`), tặng cho (`gift`), thừa kế (`inheritance`), thế chấp (`mortgage`), cho thuê (`lease`). Bảy bước dưới đây mô tả hình thức **chuyển nhượng**, là hình thức đi đủ cả bảy bước và được dùng làm đường tham chiếu. Bốn hình thức còn lại dùng chung bộ bước và chung tập trạng thái, nhưng bỏ một số bước: bảng so sánh ở cuối mục này nói rõ hình thức nào qua bước nào. Trường phân biệt là `transaction_case.case_type`.

Bảy bước dưới đây là quy trình nghiệp vụ chính thức. Lưu ý về cách đánh số: trang chủ (`Main.dc.html`, dòng "8 bước hoàn tất giao dịch"), giao diện công dân (`CitizenCaseDetail.dc.html`, `TransactionTypeSelect.dc.html`) và giao diện quản trị (`CaseDetail.dc.html`, `TransactionCases.dc.html`) hiển thị **8 bước**. Đây là hai cách đếm của **cùng một quy trình**, không phải hai quy trình: phần khai của bước 1 thành bước hiển thị 1; việc gửi (cuối bước 1) cùng bước 2 tiếp nhận thành bước hiển thị 2; bước 3 đến bước 7 giữ số; trạng thái hoàn tất của bước 7 thành bước hiển thị 8. Số bước nghiệp vụ vẫn là **7**; bảng ánh xạ chính thức giữa bước hiển thị và `case_state` ở [mô hình dữ liệu](03-mo-hinh-du-lieu.md) mục 6.1, trường `transaction_case.step_no` lưu **bước hiển thị** 1 đến 8 theo bảng đó. Bảng dưới đây ghép thêm cột bước nghiệp vụ.

| Bước hiển thị | Nhãn trên `Main`, `CaseDetail`, `TransactionCases` | Nhãn trên `CitizenCaseDetail`, `TransactionTypeSelect` | Bước nghiệp vụ (mục này) | `case_state` khi hồ sơ đang ở bước hiển thị đó |
|---|---|---|---|---|
| 1 | Nháp | Lập hồ sơ | Bước 1 — phần khai | `draft` |
| 2 | Gửi duyệt | Cơ quan tiếp nhận | Cuối bước 1 (ký số và gửi) và bước 2 — tiếp nhận | `submitted`, `received` |
| 3 | Xác thực PL | Xác thực pháp lý | Bước 3 | `verifying`, `pending_leader_approval` |
| 4 | Đăng sàn | Công bố trên sàn, công bố tin rao bán | Bước 4 | `published` |
| 5 | Đặt cọc | Đặt cọc, đặt cọc qua sàn | Bước 5 | `deposit_held` |
| 6 | Ký hợp đồng | Công chứng hợp đồng | Bước 6 | `contract_signing` |
| 7 | Đăng bộ | Nộp thuế và đăng bộ | Bước 7 — phần nộp nghĩa vụ tài chính, đăng bộ | `registering` |
| 8 | Hoàn tất | Nhận GCN mới | Bước 7 — kết quả | `completed` |

Năm trạng thái còn lại không phải bước hiển thị: `awaiting_supplement` (bước nghiệp vụ 2 hoặc 3, hiển thị tại bước 2 hoặc 3 kèm nhãn chờ bổ sung), `suspended` (tại bước đang dừng), và ba trạng thái đóng `rejected`, `returned`, `cancelled` (tại bước nơi hồ sơ đóng, kèm nhãn riêng; không gộp `rejected` với `returned`). Bốn hình thức không phải chuyển nhượng bỏ bước 4 và bước 5 (mục 3.5); `TransactionTypeSelect.dc.html` đánh số lại thành 6 bước cho các hình thức này, đó là việc của giao diện, `step_no` và số bước nghiệp vụ không đổi. Hai bộ nhãn khác nhau cho cùng một bước hiển thị là việc phải chốt ở `CC-118` ([việc cần chốt](12-viec-can-chot.md)); bảng ánh xạ trên không phụ thuộc kết quả của mục đó.

### Bước 1 — Công dân khai và gửi hồ sơ

| Khoản mục | Nội dung |
|---|---|
| Ai làm | Công dân, người đại diện tổ chức, hoặc người được uỷ quyền |
| Đầu vào | Thửa đất chọn từ danh sách thửa đất đứng tên (lấy từ VNPT iLIS; riêng thừa kế là mã thửa trên Giấy chứng nhận của người để lại di sản kèm số định danh người đó, xem "Người lập hồ sơ theo hình thức" cuối mục này), hình thức giao dịch, giá đề nghị, bên nhận, giấy tờ kèm theo, lựa chọn công khai tin |
| Hệ thống làm | Tự kiểm 4 điều kiện Điều 55 theo dữ liệu hiện có (kết quả sơ bộ), đối chiếu giá đề nghị với bảng giá đất nhân hệ số K, lưu nháp tự động |
| Đầu ra | `transaction_case` trạng thái `submitted`, có bản ký số của người gửi |
| Thời hạn | Không có thời hạn. Hồ sơ nháp giữ vô thời hạn `[CẦN CHỐT]` — hồ sơ nháp có bị tự xoá sau bao lâu không hoạt động. Ai trả lời: Văn phòng Đăng ký đất đai thành phố |
| Điều kiện chuyển bước | Đã ký số; 4 điều kiện Điều 55 không có điều kiện nào ở mức `fail`; đã chọn đủ thành phần hồ sơ bắt buộc của hình thức giao dịch tương ứng |
| Ngoại lệ | Nếu kiểm sơ bộ có điều kiện `fail`, hệ thống chặn gửi và chỉ rõ điều kiện nào, kèm hướng dẫn xử lý (ví dụ hướng dẫn giải chấp). Nếu có điều kiện `manual_check`, vẫn cho gửi, hồ sơ sẽ cần cán bộ tra cứu thủ công ở bước 3 |

### Bước 2 — Tiếp nhận hồ sơ

| Khoản mục | Nội dung |
|---|---|
| Ai làm | Cán bộ tiếp nhận của UBND cấp xã, qua Trung tâm Phục vụ hành chính công |
| Đầu vào | Hồ sơ trạng thái `submitted` thuộc địa bàn đơn vị |
| Hệ thống làm | Tự phân công hồ sơ về chi nhánh Văn phòng Đăng ký đất đai phụ trách phường, xã nơi có đất (`BR-021`) |
| Đầu ra | Trạng thái `received`; sinh giấy tiếp nhận điện tử công dân tải được |
| Thời hạn | 1 ngày làm việc kể từ khi công dân gửi |
| Điều kiện chuyển bước | Thành phần hồ sơ đủ về mặt hình thức |
| Ngoại lệ | Thiếu thành phần hồ sơ về hình thức: chuyển `awaiting_supplement`. Hồ sơ không thuộc thẩm quyền: chuyển `rejected` với mã lý do thuộc nhóm thẩm quyền |

### Bước 3 — Xác thực pháp lý

| Khoản mục | Nội dung |
|---|---|
| Ai làm | Cán bộ xác thực của chi nhánh Văn phòng Đăng ký đất đai khu vực được phân công |
| Đầu vào | Hồ sơ trạng thái `received`, kết quả kiểm sơ bộ 4 điều kiện, giấy tờ kèm theo, dữ liệu đối chiếu từ iLIS |
| Hệ thống làm | Chạy lại kiểm 4 điều kiện Điều 55 chính thức; hiển thị điều kiện nào tự động kết luận được, điều kiện nào chờ xác nhận thủ công; gắn cờ rủi ro nếu vượt ngưỡng kiểm soát |
| Đầu ra | Trạng thái `published` (nếu duyệt), hoặc `awaiting_supplement`, `rejected`, `pending_leader_approval` |
| Thời hạn | 3 ngày làm việc kể từ khi tiếp nhận |
| Điều kiện chuyển bước | Cả 4 điều kiện Điều 55 ở mức `pass`; giấy tờ kèm theo hợp lệ; nếu giá trị giao dịch trên 10 tỷ đồng thì phải có thêm phê duyệt của lãnh đạo đơn vị (giá trị giao dịch của từng hình thức: `BR-060`) |
| Ngoại lệ | Có điều kiện `manual_check` không tra cứu được: xử lý theo `BR-014`. Thửa đất bị ngăn chặn trong lúc đang xác thực: hệ thống tự chuyển `suspended` (`BR-030`). Cán bộ có thể chuyển hồ sơ cho cán bộ khác cùng khu vực, hoặc ghi chú nội bộ không gửi công dân |

### Bước 4 — Công bố tin trên sàn

**Chỉ áp dụng cho `transfer`.** Bốn hình thức còn lại không sinh tin rao bán: thế chấp và cho thuê theo quyết định của chủ đầu tư, tặng cho và thừa kế vì bên nhận đã xác định ngay từ bước 1 nên không có gì để rao. Với các hình thức này, `publish_listing` luôn là `false` (`BR-088`) và hồ sơ đi thẳng từ trạng thái duyệt sang bước 6.

| Khoản mục | Nội dung |
|---|---|
| Ai làm | Hệ thống tự động sau khi hồ sơ được duyệt; cán bộ xác thực chịu trách nhiệm nội dung |
| Đầu vào | Hồ sơ `published`; lựa chọn công khai tin của công dân ở bước 1 |
| Hệ thống làm | Sinh `listing` từ dữ liệu hồ sơ và thửa đất, ẩn thông tin cá nhân không được phép công khai, gắn nhãn đã xác thực pháp lý kèm ngày và đơn vị xác thực |
| Đầu ra | `listing` trạng thái `published`, hiển thị trên tra cứu và bản đồ |
| Thời hạn | 1 ngày làm việc kể từ khi duyệt |
| Điều kiện chuyển bước | Công dân chọn công khai tin. Nếu công dân bỏ chọn công khai (đã có người mua), bỏ qua việc sinh tin rao bán nhưng hồ sơ vẫn chuyển sang bước 5 |
| Ngoại lệ | Tin bị gỡ khi hồ sơ chuyển `suspended`, `cancelled` hoặc `rejected` |

### Bước 5 — Đặt cọc, giữ tiền tại Kho bạc

**Chỉ áp dụng cho `transfer`.** Thế chấp và cho thuê không có bước đặt cọc theo quyết định của chủ đầu tư; tặng cho và thừa kế không có đặt cọc vì không có giá chuyển nhượng giữa hai bên. Với bốn hình thức này, hồ sơ không sinh `escrow_deposit` và mọi lời gọi tạo cọc bị từ chối (`BR-089`).

| Khoản mục | Nội dung |
|---|---|
| Ai làm | Bên nhận chuyển nhượng nộp cọc; Kho bạc Nhà nước giữ tiền |
| Đầu vào | Hồ sơ `published`; số tiền cọc theo thoả thuận hai bên |
| Hệ thống làm | Tạo đơn nộp tiền cọc (`payment_order`, mã đơn theo `CC-200`) với nội dung chuyển khoản chứa mã hồ sơ, chuyển người nộp sang Cổng thanh toán Dịch vụ công quốc gia hoặc hướng dẫn chuyển khoản theo nội dung chuẩn; kết quả từ Cổng thanh toán chỉ là tạm tin; đối soát với Kho bạc hai lần mỗi ngày lúc 06:00 và 18:00. Chưa đối soát khớp thì **chưa có** bản ghi `escrow_deposit`: màn hình hiển thị đơn nộp đang chờ (đề xuất của tài liệu, task T3.C1, [API](04-api.md) `QT-F19`) |
| Đầu ra | `escrow_deposit` trạng thái `holding` (sinh khi đối soát khớp); hồ sơ chuyển `deposit_held` |
| Thời hạn | Giữ tiền 30 ngày kể từ ngày đối soát khớp |
| Điều kiện chuyển bước | Đối soát Kho bạc khớp mã hồ sơ và số tiền |
| Ngoại lệ | Người nộp ghi sai nội dung chuyển khoản: bản ghi vào hàng đợi `e_treasury_ref`, cán bộ gán thủ công. Quá 30 ngày chưa ký hợp đồng: `BR-042`. Hình thức thanh toán ngoài sàn: hồ sơ không có `escrow_deposit`, chuyển bước 6 ngay, nhưng hệ thống ghi rõ sàn không giữ tiền và không có cơ chế bảo vệ cọc |

### Bước 6 — Công chứng hợp đồng

| Khoản mục | Nội dung |
|---|---|
| Ai làm | Tổ chức công chứng; hai bên giao dịch |
| Đầu vào | Hồ sơ `deposit_held` (hoặc `published` nếu không đặt cọc qua sàn) |
| Hệ thống làm | Liên thông dữ liệu hồ sơ tới tổ chức công chứng (ai gửi, lúc nào, chọn tổ chức nào: `CC-203`); kiểm lại văn bản ngăn chặn ngay trước khi gửi; nhận lại số hợp đồng công chứng và bản hợp đồng có chữ ký số qua `integration-gateway` (sự kiện `notary.result_received`, đề xuất của tài liệu, task T3.C1). Không có đường cán bộ nhập tay kết quả công chứng (`CC-199`) |
| Đầu ra | Trạng thái `contract_signing`; lệnh giải ngân cọc cho bên chuyển nhượng, đề nghị Kho bạc trong `system_setting.escrow_release_due_working_days` ngày làm việc (mặc định 2, `BR-041`) |
| Thời hạn | `[CẦN CHỐT]` Thời hạn bước công chứng. Tài liệu nguồn không nêu; màn hình `TransactionCases.dc.html` hiển thị định mức 7 ngày cho bước ký hợp đồng. Câu hỏi: 7 ngày là định mức nội bộ để theo dõi hay thời hạn quy định, và tính theo ngày làm việc hay ngày lịch. Ai trả lời: Sở Nông nghiệp và Môi trường |
| Điều kiện chuyển bước | Nhận được xác nhận công chứng từ tổ chức công chứng |
| Ngoại lệ | Sau khi công chứng, công dân không còn quyền rút hồ sơ (`BR-007`). Giải ngân cọc cho bên chuyển nhượng trong 2 ngày làm việc (`BR-041`) |

### Bước 7 — Đăng bộ, sang tên, cấp Giấy chứng nhận mới

| Khoản mục | Nội dung |
|---|---|
| Ai làm | Cán bộ xác thực của chi nhánh Văn phòng Đăng ký đất đai; cơ quan thuế xác định nghĩa vụ tài chính |
| Đầu vào | Hồ sơ `contract_signing`; thông báo nghĩa vụ tài chính từ cơ quan thuế |
| Hệ thống làm | Gửi tờ khai sang cơ quan thuế và nhận thông báo nghĩa vụ tài chính bất đồng bộ (sự kiện `tax.notice_received`, đề xuất của tài liệu, task T3.C1); hiển thị các khoản phải nộp và người nộp từng khoản; thu qua Cổng thanh toán Dịch vụ công quốc gia; gửi dữ liệu đăng ký biến động sang iLIS; đối chiếu địa chỉ cũ trên Giấy chứng nhận với đơn vị hành chính hiện hành. Cán bộ có quyền `case.register` bấm bắt đầu và hoàn tất đăng ký, hoàn tất có ký số ([API](04-api.md) `QT-F14`, `QT-F15`) |
| Đầu ra | Trạng thái `completed`; Giấy chứng nhận mới với `transfer`, `gift`, `inheritance` (thế chấp và cho thuê chỉ đăng ký biến động, không cấp Giấy chứng nhận mới); biên lai điện tử; sự kiện `case.completed` cho cả năm hình thức, `new_certificate_id` null với thế chấp và cho thuê |
| Thời hạn | 10 ngày làm việc |
| Điều kiện chuyển bước | Hai bên hoàn thành nghĩa vụ tài chính; iLIS xác nhận cập nhật biến động |
| Ngoại lệ | Địa chỉ cũ không xác định được đơn vị hành chính mới: bản ghi vào hàng đợi `e_addr_unresolved`, cán bộ địa chính chọn đơn vị, thời hạn tạm dừng đếm. Quá hạn nộp nghĩa vụ tài chính: tính tiền chậm nộp theo quy định về quản lý thuế, hệ thống chỉ cảnh báo, không tự tính tiền chậm nộp |

### Bảng so sánh năm hình thức giao dịch

Ô `qua` nghĩa là bước đó bắt buộc với hình thức này. Ô `bỏ` nghĩa là hệ thống không tạo bước đó và không chờ bước đó.

| Bước | `transfer` chuyển nhượng | `gift` tặng cho | `inheritance` thừa kế | `mortgage` thế chấp | `lease` cho thuê |
|---|---|---|---|---|---|
| 1. Khai và gửi hồ sơ | qua | qua | qua | qua | qua |
| 2. Tiếp nhận (1 ngày làm việc) | qua | qua | qua | qua | qua |
| 3. Xác thực pháp lý (3 ngày làm việc) | qua | qua | qua | qua | qua |
| 4. Công bố tin rao bán | qua | **bỏ** | **bỏ** | **bỏ** | **bỏ** |
| 5. Đặt cọc giữ tại Kho bạc | qua | **bỏ** | **bỏ** | **bỏ** | **bỏ** |
| 6. Công chứng hợp đồng hoặc văn bản | qua | qua | qua | qua | `[CẦN CHỐT]` |
| 7. Đăng ký biến động | qua | qua | qua | qua | qua |

Khác biệt ở từng hình thức, ngoài việc bỏ bước:

| Hình thức | Bên tham gia bắt buộc | Văn bản ở bước 6 | Kết quả ở bước 7 | Nghĩa vụ tài chính chính |
|---|---|---|---|---|
| `transfer` | `transferor`, `transferee` | Hợp đồng chuyển nhượng đã công chứng | Giấy chứng nhận mới cho bên nhận | Thuế thu nhập cá nhân, lệ phí trước bạ, phí đăng ký biến động, phí thẩm định |
| `gift` | `donor`, `donee` | Hợp đồng tặng cho đã công chứng | Giấy chứng nhận mới cho bên nhận | Lệ phí trước bạ, phí đăng ký biến động. Miễn thuế thu nhập cá nhân nếu quan hệ giữa hai bên thuộc diện được miễn `[CẦN CHỐT]` |
| `inheritance` | `decedent` (người để lại di sản), một hoặc nhiều `heir` | Văn bản khai nhận hoặc văn bản phân chia di sản đã công chứng | Giấy chứng nhận mới; nếu nhiều người nhận thì theo đúng tỷ lệ hoặc phần diện tích đã khai | Lệ phí trước bạ, phí đăng ký biến động. Miễn thuế thu nhập cá nhân nếu thuộc diện được miễn `[CẦN CHỐT]` |
| `mortgage` | `mortgagor` (bên thế chấp), `mortgagee` (tổ chức tín dụng) | Hợp đồng thế chấp đã công chứng | Đăng ký thế chấp, ghi nhận vào Giấy chứng nhận đang có. **Không cấp Giấy chứng nhận mới, không đổi chủ sử dụng** | Phí đăng ký thế chấp, phí thẩm định |
| `lease` | `lessor` (bên cho thuê), `lessee` (bên thuê) | Hợp đồng thuê quyền sử dụng đất `[CẦN CHỐT]` có bắt buộc công chứng hay không | Đăng ký biến động về cho thuê. **Không đổi chủ sử dụng** | Phí đăng ký biến động, phí thẩm định. Thuế của bên cho thuê do cơ quan thuế xác định |

`[CẦN CHỐT]` Hợp đồng cho thuê quyền sử dụng đất có bắt buộc công chứng hoặc chứng thực hay không, và trường hợp nào được miễn. Việc này quyết định bước 6 của hình thức `lease` là bắt buộc hay tuỳ chọn, nên phải chốt trước khi lập trình máy trạng thái. Ai trả lời: Sở Nông nghiệp và Môi trường, có ý kiến pháp chế và Sở Tư pháp.

`[CẦN CHỐT]` Hình thức `gift` và `inheritance` được tài liệu này xác định là bỏ bước 4 và bước 5, theo lập luận không có tin rao bán và không có tiền cọc giữa hai bên. Quyết định của chủ đầu tư chỉ nêu rõ điều này với `mortgage` và `lease`. Câu hỏi: xác nhận bỏ hai bước này với tặng cho và thừa kế. Ai trả lời: Văn phòng Đăng ký đất đai thành phố.

`[CẦN CHỐT]` Trường hợp được miễn thuế thu nhập cá nhân với tặng cho và thừa kế giữa những người có quan hệ thân thuộc: danh mục quan hệ được miễn, và giấy tờ chứng minh quan hệ mà công dân phải nộp hoặc hệ thống lấy được từ Cơ sở dữ liệu quốc gia về dân cư. Ai trả lời: cơ quan thuế, qua đầu nối `tax`.

### Danh mục giấy tờ bắt buộc theo từng hình thức

Danh mục thành phần hồ sơ là **dữ liệu cấu hình**, lưu ở bảng `document_type` với cột `applies_to_case_types`; không viết cứng trong mã nguồn. Bảng dưới đây là phần suy ra được từ thủ tục hành chính đã có trong bộ tài liệu; phần chưa có thì ghi `[CẦN CHỐT]` và không được để công cụ sinh mã tự điền.

| Giấy tờ | `transfer` | `gift` | `inheritance` | `mortgage` | `lease` | Nguồn |
|---|---|---|---|---|---|---|
| Giấy chứng nhận quyền sử dụng đất (bản scan) | bắt buộc | bắt buộc | bắt buộc | bắt buộc | bắt buộc | Công dân nộp |
| Đơn đề nghị đăng ký biến động | bắt buộc | bắt buộc | bắt buộc | bắt buộc | bắt buộc | Biểu mẫu trên sàn, ký số |
| Trích lục bản đồ địa chính | bắt buộc | bắt buộc | bắt buộc | bắt buộc | bắt buộc | Công dân nộp hoặc lấy từ iLIS |
| Giấy xác nhận tình trạng hôn nhân | bắt buộc | bắt buộc | `[CẦN CHỐT]` | `[CẦN CHỐT]` | `[CẦN CHỐT]` | Công dân nộp |
| Văn bản uỷ quyền đã công chứng | khi nộp hộ | khi nộp hộ | khi nộp hộ | khi nộp hộ | khi nộp hộ | Công dân nộp. Là giấy tờ duy nhất sàn yêu cầu nộp mà không có trong cơ sở dữ liệu quốc gia |
| Văn bản giải chấp | khi thửa còn thế chấp | khi thửa còn thế chấp | `[CẦN CHỐT]` | không | không | Tổ chức tín dụng cấp |
| Hợp đồng đã công chứng | bắt buộc ở bước 6 | bắt buộc ở bước 6 | — | bắt buộc ở bước 6 | `[CẦN CHỐT]` | Tổ chức công chứng, liên thông về sàn |
| Văn bản khai nhận hoặc phân chia di sản thừa kế | — | — | bắt buộc | — | — | Tổ chức công chứng |
| Giấy chứng tử của người để lại di sản | — | — | bắt buộc | — | — | `[CẦN CHỐT]` lấy từ Cơ sở dữ liệu quốc gia về dân cư hay công dân nộp |
| Giấy tờ chứng minh quan hệ với người để lại di sản | — | `[CẦN CHỐT]` | `[CẦN CHỐT]` | — | — | `[CẦN CHỐT]` |
| Văn bản của tổ chức tín dụng về khoản vay được bảo đảm | — | — | — | `[CẦN CHỐT]` | — | Tổ chức tín dụng |
| Giấy tờ nhân thân của các bên | không nộp | không nộp | không nộp | không nộp | không nộp | Lấy tự động từ VNeID (`BR-004`) |

`[CẦN CHỐT]` Thành phần hồ sơ đầy đủ của bốn hình thức ngoài chuyển nhượng, theo danh mục thủ tục hành chính đã công bố của thành phố: tên từng giấy tờ, giấy tờ nào bắt buộc, giấy tờ nào phải công chứng, giấy tờ nào phải có chữ ký số. Đây là dữ liệu nạp vào `document_type`, không phải mã nguồn, nhưng phải có trước khi bật hình thức tương ứng trên môi trường thật. Ai trả lời: Văn phòng Đăng ký đất đai thành phố.

### Người lập hồ sơ theo hình thức

**Đề xuất của tài liệu** (task T3.C2, từ báo cáo T3.4), chờ `CC-207` ([việc cần chốt](12-viec-can-chot.md)); không phải bản chốt.

Bốn hình thức `transfer`, `gift`, `mortgage`, `lease`: người lập hồ sơ là **chủ sử dụng đang đứng tên** trên Giấy chứng nhận (đối chiếu băm số định danh với `parcel_owner`), hoặc người được chủ sử dụng uỷ quyền đang hiệu lực ([API](04-api.md) `QT-C2`). Người lập hồ sơ nhận vai bên có quyền: `transferor`, `donor`, `mortgagor`, `lessor`.

Hình thức `inheritance` **không thể** theo quy tắc trên: người đứng tên đã chết, người lập hồ sơ là người thừa kế và chưa đứng tên trên thửa nào. Quy tắc riêng:

| Khoản mục | Nội dung |
|---|---|
| Ai lập | Một người thừa kế bất kỳ (theo di chúc hoặc theo pháp luật), đăng nhập VNeID; hoặc người được những người thừa kế uỷ quyền đang hiệu lực có `submit_case`. Người lập hồ sơ nhận vai `heir` |
| Thay cho "chủ sử dụng hiện tại" | Người lập hồ sơ khai số định danh của **người để lại di sản** khi tạo hồ sơ. Hệ thống băm (cùng muối với `parcel_owner`) và đối chiếu với chủ sử dụng đang đứng tên của thửa: phải khớp đúng một dòng `parcel_owner` đang hiệu lực. Khớp thì hệ thống tự tạo dòng `case_party` vai `decedent` từ dữ liệu chủ sử dụng (họ tên, băm số định danh); người lập hồ sơ không tự khai dòng này. Không khớp: trả lời như người không có quyền lập hồ sơ trên thửa (không cho biết số định danh sai hay thửa không thuộc người đó, để không dò được ai đứng tên thửa nào) |
| Căn cứ người để lại di sản đã chết | Giấy chứng tử. Lấy từ Cơ sở dữ liệu quốc gia về dân cư hay công dân nộp: `[CẦN CHỐT]` ở bảng giấy tờ trên. Tới khi chốt, giấy chứng tử là thành phần hồ sơ bắt buộc do công dân tải lên (`document_type`), cán bộ xác thực đối chiếu ở bước 3; hệ thống không tự kết luận người đứng tên đã chết |
| Căn cứ quyền thừa kế | Di chúc (khi `basis = will`, số văn bản bắt buộc) hoặc quan hệ theo pháp luật (khai ở `relation_to_subject` của từng dòng `heir`). Văn bản khai nhận hoặc phân chia di sản đã công chứng là văn bản của bước 6, không phải điều kiện để lập nháp |
| Những người thừa kế khác | Người lập hồ sơ khai đủ các dòng `heir` (họ tên do VNeID trả, số định danh, phần nhận); họ gắn với tài khoản theo mục 3.6. Tổng phần nhận theo `BR-081` |
| Kiểm ở bước 3 | Cán bộ xác thực đối chiếu giấy chứng tử, di chúc hoặc giấy tờ chứng minh quan hệ, và kiểm 4 điều kiện Điều 55 như mọi hình thức. Thiếu căn cứ thì yêu cầu bổ sung hoặc từ chối theo mẫu lý do (ràng buộc 7) |

Rủi ro đã biết, thuộc `CC-207`: người biết mã thửa và số định danh của chủ sử dụng tạo được nháp thừa kế và xem thông tin thửa trên nháp đó khi người đứng tên còn sống; nháp không giữ thửa và không qua được bước 3 nếu không có giấy chứng tử.

---

## 2. Sơ đồ luồng chính

Sơ đồ này là luồng của hình thức **chuyển nhượng**. Luồng của bốn hình thức bỏ bước ở mục 3.5.

```mermaid
flowchart TD
    A["Công dân chọn thửa đất<br/>từ danh sách đứng tên"] --> B{"Kiểm sơ bộ<br/>4 điều kiện Điều 55"}
    B -->|"Có điều kiện fail"| B1["Chặn gửi, chỉ rõ điều kiện<br/>và hướng dẫn xử lý"]
    B -->|"pass hoặc manual_check"| C["Khai thông tin, tải giấy tờ,<br/>ký số và gửi"]
    C --> D["Bước 2: Tiếp nhận<br/>UBND cấp xã — 1 ngày làm việc"]
    D -->|"Thiếu thành phần"| S1["Yêu cầu bổ sung — 15 ngày"]
    D -->|"Không thuộc thẩm quyền"| R["Từ chối theo mẫu lý do chuẩn"]
    D -->|"Đủ"| E["Bước 3: Xác thực pháp lý<br/>chi nhánh VPĐKĐĐ — 3 ngày làm việc"]
    E -->|"Cần bổ sung"| S1
    E -->|"Không đủ điều kiện"| R
    E -->|"Giá trị > 10 tỷ"| E2["Lãnh đạo đơn vị duyệt<br/>(duyệt hai cấp)"]
    E2 --> F
    E -->|"Đủ 4/4 điều kiện"| F["Bước 4: Công bố tin trên sàn<br/>1 ngày làm việc"]
    F --> G["Bước 5: Đặt cọc<br/>giữ tại Kho bạc — 30 ngày"]
    G --> H["Bước 6: Công chứng hợp đồng<br/>liên thông tổ chức công chứng"]
    H --> I["Giải ngân cọc cho bên chuyển nhượng<br/>trong 2 ngày làm việc"]
    I --> J["Bước 7: Nộp nghĩa vụ tài chính,<br/>đăng bộ, sang tên — 10 ngày làm việc"]
    J --> K["Hoàn tất: cấp GCN mới"]
    S1 -->|"Nộp lại trong hạn"| E
    S1 -->|"Quá 15 ngày không phản hồi"| R2["Trả lại hồ sơ"]
    R --> Q["Công dân khiếu nại trong 30 ngày"]
    X["Có văn bản ngăn chặn<br/>hoặc tranh chấp"] -.->|"tự tạm dừng mọi<br/>hồ sơ đang mở"| Y["Tạm dừng; tiền cọc nếu có<br/>giữ nguyên tại Kho bạc"]
```

---

## 3. Máy trạng thái hồ sơ giao dịch

**Một tập trạng thái chung cho cả năm hình thức giao dịch.** Enum `case_state` không có giá trị riêng cho từng hình thức; khác biệt giữa các hình thức nằm ở **đường đi** qua tập trạng thái đó, quyết định bởi `transaction_case.case_type`. Mục 3.1 và 3.2 viết cho `transfer`; mục 3.5 nêu đường đi của các hình thức bỏ bước. Lý do giữ một tập chung: báo cáo, bộ lọc hàng chờ, quy tắc đếm thời hạn và phân quyền theo trạng thái đều dùng chung một enum, thêm giá trị theo hình thức sẽ nhân số nhánh trong mã nguồn mà không thêm thông tin nghiệp vụ nào.

Một lưu ý về cách đọc tên trạng thái: với bốn hình thức không có bước công bố tin, `published` có nghĩa là **đã duyệt, chờ công chứng**, không có tin rao bán nào được sinh. Giao diện phải hiển thị nhãn theo nghĩa đó chứ không dùng chữ "đang công bố". Tên enum giữ nguyên để không phải thêm giá trị mới.

### 3.1 Danh sách trạng thái

| Trạng thái | Bước | Ý nghĩa |
|---|---|---|
| `draft` | 1 | Công dân đang khai, lưu nháp tự động, chưa gửi |
| `submitted` | 1 | Đã ký số và gửi, chờ cơ quan tiếp nhận |
| `received` | 2 | Cơ quan đã tiếp nhận, đã phân công chi nhánh |
| `verifying` | 3 | Cán bộ xác thực đang xử lý |
| `pending_leader_approval` | 3 | Cán bộ xác thực đã kết luận đủ điều kiện, chờ lãnh đạo đơn vị duyệt vì giá trị vượt ngưỡng |
| `awaiting_supplement` | 2 hoặc 3 | Đã yêu cầu công dân bổ sung, đang chờ, thời hạn xử lý tạm dừng đếm |
| `rejected` | 2, 3 hoặc 7 | Bị **từ chối về nội dung**, có mã lý do và căn cứ pháp lý; công dân khiếu nại trong 30 ngày |
| `returned` | 2 hoặc 3 | Bị **trả lại** vì quá hạn bổ sung hồ sơ. Không phải quyết định từ chối về nội dung: công dân nộp lại hồ sơ mới, không phải khiếu nại |
| `published` | 4 | Đã duyệt và công bố, chờ đặt cọc |
| `deposit_held` | 5 | Cọc đã vào tài khoản Kho bạc và đã đối soát khớp |
| `contract_signing` | 6 | Hợp đồng đã công chứng |
| `registering` | 7 | Đang nộp nghĩa vụ tài chính và đăng bộ sang tên |
| `completed` | 7 | Đã cấp Giấy chứng nhận mới, hồ sơ đóng |
| `cancelled` | trước 6, trạng thái cụ thể `[CẦN CHỐT: CC-119]` | Công dân rút hồ sơ |
| `suspended` | bất kỳ | Tạm dừng do ngăn chặn, tranh chấp hoặc lệch dữ liệu với iLIS |

Trạng thái đóng (không còn hành động nghiệp vụ): `completed`, `rejected`, `returned`, `cancelled`. Hồ sơ `suspended` là trạng thái mở, vẫn tính vào tồn.

`[CẦN CHỐT]` Trạng thái `pending_leader_approval` do tài liệu này đề xuất, vì ngưỡng duyệt hai cấp trên 10 tỷ đồng cần một trạng thái chờ riêng mà bản thiết kế chưa thể hiện. Câu hỏi: chấp nhận thêm trạng thái này, hay thể hiện bằng một cờ `requires_two_level_approval` trên trạng thái `verifying`. Ai trả lời: Văn phòng Đăng ký đất đai thành phố cùng kiến trúc giải pháp.

### 3.2 Bảng chuyển trạng thái

Cột tác dụng phụ dưới đây nhắc hai việc luôn đi kèm mỗi bước có tính chất quyết định hành chính: **ghi nhật ký kiểm toán** và **ghi mốc sổ cái**. Về nghiệp vụ, điều này nghĩa là: mốc xử lý hồ sơ được ghi lên một sổ cái điện tử **do nhiều cơ quan cùng vận hành và cùng xác nhận**, nên sau khi đã ghi thì không cơ quan nào, kể cả cơ quan ra quyết định, sửa hoặc xoá được mốc đó về sau. Công dân nhận một mã xác minh và tra lại được. Kỹ thuật của sổ cái không thuộc chương này: xem [tổng quan](00-tong-quan.md) nguyên tắc NT-04 và [kế hoạch](11-ke-hoach.md) mục 11.4a.

| Từ | Đến | Ai được phép | Điều kiện | Tác dụng phụ |
|---|---|---|---|---|
| — | `draft` | Công dân, tổ chức, người được uỷ quyền | Có thửa đất đứng tên hoặc được uỷ quyền | Sinh `transaction_case`, chạy kiểm sơ bộ Điều 55 |
| `draft` | `submitted` | Công dân | Đã ký số; không điều kiện nào `fail`; đủ thành phần hồ sơ bắt buộc | Sinh mã hồ sơ, bắt đầu đếm SLA bước 2, ghi nhật ký, ghi mốc sổ cái |
| `draft` | `cancelled` | Công dân | — | Không ghi mốc sổ cái (chưa phải quyết định hành chính) |
| `submitted` | `received` | Cán bộ tiếp nhận | Đủ thành phần hồ sơ về hình thức; thuộc địa bàn phụ trách | Sinh giấy tiếp nhận, phân công chi nhánh, bắt đầu đếm SLA bước 3, thông báo công dân, ghi nhật ký và ghi mốc sổ cái |
| `submitted` | `awaiting_supplement` | Cán bộ tiếp nhận | Thiếu thành phần hồ sơ | Đặt hạn phản hồi 15 ngày, tạm dừng đếm SLA, thông báo công dân |
| `submitted` | `rejected` | Cán bộ tiếp nhận | Không thuộc thẩm quyền hoặc hồ sơ không hợp lệ về hình thức | Bắt buộc `reject_reason_code`; sinh văn bản trả lời; mở quyền khiếu nại 30 ngày; ghi nhật ký và ghi mốc sổ cái |
| `received` | `verifying` | Cán bộ xác thực | Hồ sơ đã được phân công cho cán bộ | Chạy kiểm chính thức Điều 55, gắn cờ rủi ro nếu có |
| `verifying` | `published` | Cán bộ xác thực | 4/4 điều kiện `pass`; giấy tờ hợp lệ; giá trị giao dịch không vượt 10 tỷ đồng | Bắt buộc ký số; sinh `listing` nếu công dân chọn công khai; bắt đầu đếm SLA bước 4; ghi nhật ký và ghi mốc sổ cái |
| `verifying` | `pending_leader_approval` | Cán bộ xác thực | 4/4 điều kiện `pass`; giá trị giao dịch trên 10 tỷ đồng | Đưa vào hàng chờ duyệt của lãnh đạo đơn vị; SLA tiếp tục đếm |
| `pending_leader_approval` | `published` | Lãnh đạo đơn vị | Đã xem kết luận của cán bộ xác thực | Bắt buộc ký số của lãnh đạo; ghi nhật ký và ghi mốc sổ cái kèm cả hai người quyết định |
| `pending_leader_approval` | `verifying` | Lãnh đạo đơn vị | Lãnh đạo trả lại để xác thực thêm `[CẦN CHỐT: CC-120]` | Bắt buộc ghi lý do trả lại |
| `pending_leader_approval` | `rejected` | Lãnh đạo đơn vị | Lãnh đạo từ chối trực tiếp `[CẦN CHỐT: CC-120]` | Bắt buộc `reject_reason_code` và căn cứ pháp lý; ký số của lãnh đạo; mở quyền khiếu nại 30 ngày; ghi nhật ký và ghi mốc sổ cái |
| `verifying` | `awaiting_supplement` | Cán bộ xác thực | Thiếu hoặc không hợp lệ giấy tờ cụ thể | Đặt hạn 15 ngày, tạm dừng đếm SLA, nêu rõ giấy tờ nào và vì sao |
| `verifying` | `rejected` | Cán bộ xác thực | Có điều kiện Điều 55 ở mức `fail`, hoặc giấy tờ không hợp lệ không khắc phục được | Bắt buộc `reject_reason_code` và căn cứ pháp lý; ký số; mở quyền khiếu nại 30 ngày; ghi nhật ký và ghi mốc sổ cái |
| `awaiting_supplement` | `verifying` | Công dân (nộp lại) | Nộp đủ giấy tờ trong 15 ngày; yêu cầu bổ sung phát sinh ở bước xác thực (`verifying`) `[CẦN CHỐT: CC-122]` | Tiếp tục đếm SLA từ chỗ đã dừng; thông báo cán bộ phụ trách |
| `awaiting_supplement` | `submitted` | Công dân (nộp lại) | Nộp đủ giấy tờ trong 15 ngày; yêu cầu bổ sung phát sinh ở bước tiếp nhận (`submitted`). Đề xuất của tài liệu `[CẦN CHỐT: CC-122]` | Tiếp tục đếm SLA bước 2 từ chỗ đã dừng; hồ sơ quay về hàng chờ tiếp nhận; thông báo cán bộ tiếp nhận |
| `awaiting_supplement` | `returned` | Hệ thống | Quá 15 ngày không phản hồi | Trả lại hồ sơ, **không phải quyết định từ chối về nội dung**: công dân nộp lại hồ sơ mới mà không phải khiếu nại. Thông báo công dân; ghi nhật ký và ghi mốc sổ cái. Không có mẫu lý do từ chối nào cho trường hợp này: cán bộ không từ chối được hồ sơ "vì quá hạn bổ sung" (task T2.C12, [mô hình dữ liệu](03-mo-hinh-du-lieu.md) mục 3.10, [API](04-api.md) `QT-AC10a`) |
| `published` | `deposit_held` | Hệ thống | Đối soát Kho bạc khớp mã hồ sơ và số tiền cọc | `escrow_deposit.status = holding`; đặt mốc giữ 30 ngày; `listing.status = reserved` |
| `published` | `contract_signing` | Hệ thống | Hình thức thanh toán không qua sàn và tổ chức công chứng đã trả kết quả | Ghi rõ hồ sơ không có cọc giữ tại Kho bạc |
| `published` | `cancelled` | Công dân | Chưa có cọc; tập trạng thái được rút `[CẦN CHỐT: CC-119]` | Gỡ tin rao bán; phí đã nộp không hoàn |
| `deposit_held` | `contract_signing` | Hệ thống | Tổ chức công chứng trả kết quả có số hợp đồng và bản ký số | Sinh lệnh giải ngân cọc cho bên chuyển nhượng, hạn 2 ngày làm việc; bắt đầu đếm SLA bước 7 |
| `deposit_held` | `cancelled` | Công dân | Trước khi công chứng; cả hai bên xác nhận `[CẦN CHỐT]` xem ghi chú ngay sau bảng | Hoàn trả cọc theo `BR-043` |
| `contract_signing` | `registering` | Cán bộ xác thực | Đã có thông báo nghĩa vụ tài chính từ cơ quan thuế | Thông báo công dân các khoản phải nộp và hạn nộp |
| `registering` | `completed` | Cán bộ xác thực | Hai bên đã hoàn thành nghĩa vụ tài chính; iLIS xác nhận cập nhật biến động và cấp Giấy chứng nhận mới | Đóng hồ sơ; `listing.status = delisted`; cập nhật chủ sử dụng từ iLIS; ghi nhật ký và ghi mốc sổ cái |
| `registering` | `rejected` | Cán bộ xác thực | iLIS từ chối cập nhật biến động | Bắt buộc `reject_reason_code`; mở quyền khiếu nại 30 ngày |
| bất kỳ trạng thái mở (`submitted`, `received`, `verifying`, `pending_leader_approval`, `awaiting_supplement`, `published`, `deposit_held`, `contract_signing`, `registering`; theo định nghĩa hồ sơ mở ở [mô hình dữ liệu](03-mo-hinh-du-lieu.md) mục 6.14 và `BR-030`) | `suspended` | Hệ thống | Thửa đất có văn bản ngăn chặn mới, hoặc có tranh chấp đang được thụ lý, hoặc lệch dữ liệu với iLIS | Gỡ tin rao bán; dừng đếm SLA; tiền cọc nếu đang giữ thì **giữ nguyên tại Kho bạc, hệ thống không tự hoàn trả** (quyết định của người điều hành dự án ngày 10/12/2026, [kế hoạch thực thi](13-ke-hoach-thuc-thi.md) mục 13.2 mã `QD-COC-01`); xử lý tiền cọc sau tạm dừng theo `CC-121`, `CC-30`; thông báo cán bộ phụ trách; cơ quan phải ra văn bản trả lời công dân trong 3 ngày làm việc |
| `suspended` | trạng thái trước đó `[CẦN CHỐT: CC-121]` | Cán bộ xác thực | Căn cứ tạm dừng đã được giải quyết và cán bộ xác nhận gỡ chặn | Bắt buộc ghi căn cứ gỡ; tiếp tục đếm SLA; ghi nhật ký và ghi mốc sổ cái |
| `suspended` | `rejected` | Cán bộ xác thực | Căn cứ tạm dừng làm hồ sơ không còn đủ điều kiện | Bắt buộc `reject_reason_code` |

Quy tắc chung: không có đường nào ra khỏi `completed`, `rejected`, `returned`, `cancelled`. Mọi chuyển trạng thái do cán bộ thực hiện đều phải ghi `actor_officer_id`, `actor_role_code`, `admin_unit_code`, thời điểm, và lý do nếu bảng trên yêu cầu.

`[CẦN CHỐT: CC-119]` Công dân được rút hồ sơ ở những trạng thái nào: bảng trên chỉ có `draft`, `published`, `deposit_held`; [mô hình dữ liệu](03-mo-hinh-du-lieu.md) mục 6.1 lại có `submitted` và không có `deposit_held`; mục 3.1 ghi "trước bước 6", tức gồm cả khi cơ quan đang xử lý. Đề xuất của tài liệu cho tới khi có trả lời: chỉ mở `draft → cancelled` và `published → cancelled`, tập trạng thái được rút để trong cấu hình. Ai trả lời: Văn phòng Đăng ký đất đai thành phố ([việc cần chốt](12-viec-can-chot.md) `CC-119`).

`[CẦN CHỐT: CC-120]` Ở `pending_leader_approval`, lãnh đạo đơn vị có những lựa chọn nào ngoài duyệt: trả lại cán bộ xác thực (`→ verifying`), từ chối trực tiếp (`→ rejected`), hay cả hai. [Phân quyền](06-phan-quyen.md) mục 2.1 cấp `case.reject` cho `unit_leader`, còn [API](04-api.md) chỉ có `/leader-approve` cho lãnh đạo. Cho tới khi có trả lời, hai sơ đồ ở mục 3.3, 3.5 và [mô hình dữ liệu](03-mo-hinh-du-lieu.md) mục 6.1 cùng vẽ cả hai cạnh, đánh dấu chưa chốt. Ai trả lời: Văn phòng Đăng ký đất đai thành phố ([việc cần chốt](12-viec-can-chot.md) `CC-120`).

`[CẦN CHỐT: CC-121]` Gỡ tạm dừng đưa hồ sơ về đâu: bảng trên ghi "trạng thái trước đó", hai sơ đồ chỉ vẽ `suspended → verifying`. Hồ sơ tạm dừng từ `published`, `deposit_held`, `contract_signing` hay `registering` mà quay về `verifying` là xác thực lại từ đầu. Tiền cọc không hoàn trả lúc tạm dừng (quyết định của người điều hành dự án ngày 10/12/2026, [kế hoạch thực thi](13-ke-hoach-thuc-thi.md) mục 13.2 mã `QD-COC-01`), nên câu hỏi còn lại là tiền cọc đang giữ đi tiếp thế nào khi gỡ tạm dừng hoặc khi hồ sơ từ `suspended` chuyển `rejected`, và mốc giữ 30 ngày (`hold_until`) có dừng đếm trong lúc tạm dừng không. Đề xuất của tài liệu cho tới khi có trả lời: về trạng thái trước đó (lấy từ `case_state_history`), sơ đồ vẽ đại diện bằng cạnh `suspended → verifying`. Ai trả lời: Văn phòng Đăng ký đất đai thành phố ([việc cần chốt](12-viec-can-chot.md) `CC-121`).

`[CẦN CHỐT: CC-122]` Công dân nộp bổ sung xong thì hồ sơ quay về đâu khi yêu cầu bổ sung phát sinh lúc tiếp nhận (`submitted → awaiting_supplement`): đi thẳng `verifying` là bỏ qua bước tiếp nhận và phân công (`received`), trái điều kiện của `received → verifying`. Đề xuất của tài liệu cho tới khi có trả lời: quay về trạng thái nơi yêu cầu phát sinh, tức `submitted` (tiếp nhận lại) hoặc `verifying`. Ai trả lời: Văn phòng Đăng ký đất đai thành phố ([việc cần chốt](12-viec-can-chot.md) `CC-122`).

`[CẦN CHỐT: CC-30]` Rút hồ sơ sau khi đã đặt cọc: màn hình `CitizenCaseDetail.dc.html` nói công dân được rút hồ sơ trước khi công chứng hợp đồng, nhưng không nói ai được quyết định khi bên đặt cọc không đồng ý rút. Câu hỏi: bên chuyển nhượng rút đơn phương có được không, hay phải có xác nhận của bên đặt cọc, và cọc xử lý thế nào trong trường hợp đó. Ai trả lời: Sở Nông nghiệp và Môi trường, có ý kiến pháp chế.

### 3.3 Sơ đồ máy trạng thái

```mermaid
stateDiagram-v2
    [*] --> draft
    draft --> submitted: công dân ký số và gửi
    draft --> cancelled: công dân xoá nháp
    submitted --> received: cán bộ tiếp nhận
    submitted --> awaiting_supplement: thiếu thành phần
    submitted --> rejected: không thuộc thẩm quyền
    received --> verifying: cán bộ xác thực nhận việc
    verifying --> published: 4/4 điều kiện đạt, dưới ngưỡng
    verifying --> pending_leader_approval: giá trị trên 10 tỷ
    verifying --> awaiting_supplement: yêu cầu bổ sung
    verifying --> rejected: không đủ điều kiện
    pending_leader_approval --> published: lãnh đạo duyệt
    pending_leader_approval --> verifying: lãnh đạo trả lại [CẦN CHỐT CC-120]
    pending_leader_approval --> rejected: lãnh đạo từ chối [CẦN CHỐT CC-120]
    awaiting_supplement --> verifying: nộp lại trong 15 ngày [CẦN CHỐT CC-122]
    awaiting_supplement --> submitted: nộp lại, bổ sung từ bước tiếp nhận [CẦN CHỐT CC-122]
    awaiting_supplement --> returned: quá 15 ngày không phản hồi
    published --> deposit_held: đối soát Kho bạc khớp
    published --> contract_signing: thanh toán ngoài sàn
    published --> cancelled: công dân rút [CẦN CHỐT CC-119]
    deposit_held --> contract_signing: tổ chức công chứng trả kết quả
    deposit_held --> cancelled: rút trước công chứng [CẦN CHỐT CC-30]
    contract_signing --> registering: có thông báo nghĩa vụ tài chính
    registering --> completed: iLIS cập nhật, cấp GCN mới
    registering --> rejected: iLIS từ chối biến động
    submitted --> suspended: ngăn chặn hoặc tranh chấp
    received --> suspended: ngăn chặn hoặc tranh chấp
    verifying --> suspended: ngăn chặn hoặc tranh chấp
    pending_leader_approval --> suspended: ngăn chặn hoặc tranh chấp
    awaiting_supplement --> suspended: ngăn chặn hoặc tranh chấp
    published --> suspended: ngăn chặn hoặc tranh chấp
    deposit_held --> suspended: ngăn chặn hoặc tranh chấp
    contract_signing --> suspended: ngăn chặn hoặc tranh chấp
    registering --> suspended: ngăn chặn hoặc tranh chấp
    suspended --> verifying: cán bộ xác nhận gỡ chặn [CẦN CHỐT CC-121]
    suspended --> rejected: không còn đủ điều kiện
    completed --> [*]
    returned --> [*]
    rejected --> [*]
    cancelled --> [*]
```

### 3.4 Ma trận tương thích hồ sơ trên cùng một thửa đất

Một thửa đất **được** có nhiều hồ sơ mở đồng thời, nhưng chỉ với những cặp hình thức tương thích. Quy tắc cũ "một thửa chỉ một hồ sơ mở" không còn áp dụng; `BR-006` đã được viết lại theo ma trận này.

Hàng và cột là năm hình thức. Ô trả lời câu hỏi: trên một thửa đất đã có một hồ sơ mở của hình thức ở hàng, có được mở thêm một hồ sơ của hình thức ở cột hay không. Ma trận đối xứng: ô (A, B) luôn bằng ô (B, A).

| Đã mở ↓ / Mở thêm → | `transfer` | `gift` | `inheritance` | `mortgage` | `lease` |
|---|---|---|---|---|---|
| `transfer` | **KHÔNG** — hai hồ sơ chuyển nhượng cùng thửa thì không xác định được ai là bên chuyển nhượng hợp pháp ở thời điểm đăng bộ | **KHÔNG** — tặng cho loại trừ mọi hình thức khác | **KHÔNG** — thừa kế loại trừ mọi hình thức khác | **KHÔNG** — phải giải chấp trước khi chuyển nhượng | **KHÔNG** — hai hồ sơ cùng làm biến động trên một thửa, thứ tự đăng bộ không xác định `[CẦN CHỐT]` |
| `gift` | **KHÔNG** | **KHÔNG** — một thửa chỉ tặng cho một lần tại một thời điểm | **KHÔNG** | **KHÔNG** — phải giải chấp trước khi tặng cho | **KHÔNG** |
| `inheritance` | **KHÔNG** | **KHÔNG** | **KHÔNG** — di sản của một người để lại chỉ phân chia một lần | **KHÔNG** | **KHÔNG** |
| `mortgage` | **KHÔNG** | **KHÔNG** | **KHÔNG** | **KHÔNG** ở giai đoạn 1 — chưa mô hình hoá thứ tự ưu tiên giữa nhiều bên nhận thế chấp `[CẦN CHỐT]` | **ĐƯỢC** — thế chấp một phần và cho thuê một phần, với điều kiện hai phần diện tích không chồng lấn |
| `lease` | **KHÔNG** | **KHÔNG** | **KHÔNG** | **ĐƯỢC** | **ĐƯỢC** — nhiều hợp đồng thuê trên các phần diện tích khác nhau, với điều kiện các phần không chồng lấn |

Hai ô `ĐƯỢC` đều kèm điều kiện về diện tích: cả hai hồ sơ phải là hồ sơ **một phần** (`is_partial = true`), phải ghi rõ phần diện tích và vị trí phần đó, và tổng diện tích các phần đang bị ràng buộc không được vượt diện tích thửa (`BR-084`). Hồ sơ thế chấp hoặc cho thuê **toàn bộ thửa** loại trừ mọi hồ sơ khác, kể cả hồ sơ cùng hình thức.

**Ràng buộc này thực thi ở cơ sở dữ liệu, không chỉ ở tầng ứng dụng.** Hai hồ sơ nộp đồng thời bởi hai người ở hai phiên khác nhau là trường hợp có thật, và kiểm tra ở tầng ứng dụng theo kiểu đọc rồi ghi sẽ để lọt. Ma trận lưu thành bảng tra `transaction_type_compatibility`, cộng một trigger chặn ở mức giao dịch cơ sở dữ liệu, cộng một chỉ mục duy nhất một phần cho nhóm hình thức loại trừ lẫn nhau. Cách thực thi cụ thể ở [mô hình dữ liệu](03-mo-hinh-du-lieu.md) mục 6.3.

Tác động lên trạng thái thửa đất: `land_parcel.trade_status = in_case` chỉ nói thửa đang có hồ sơ mở, không còn đồng nghĩa với chặn mọi hồ sơ mới. Giao diện phải nêu rõ đang có hồ sơ nào mở, hình thức nào, phần diện tích nào, để công dân biết mình còn mở được hồ sơ gì.

"Hồ sơ mở" ở đây **không** gồm hồ sơ nháp (`draft`) chưa nộp: hồ sơ nháp không giữ thửa, không làm thửa chuyển `in_case`. Đề xuất của tài liệu (task T2.C3, theo hiện thực T2.6b mã `T2.6b-DRAFT-HOLD`), không phải bản chốt: nếu hồ sơ nháp giữ thửa thì bất kỳ ai tạo nháp trên thửa của mình cũng chặn được hình thức không tương thích của người đồng sở hữu mà không qua bước tiếp nhận nào. Thửa chuyển `in_case` từ khi hồ sơ được nộp (`submitted`).

`[CẦN CHỐT]` Toàn bộ ma trận trên cần Văn phòng Đăng ký đất đai thành phố duyệt trước khi nạp vào `transaction_type_compatibility`. Năm nguyên tắc đã được chủ đầu tư chốt (hai hồ sơ chuyển nhượng: không; chuyển nhượng và thế chấp: không; thế chấp và cho thuê: được; nhiều hợp đồng thuê trên các phần khác nhau: được; thừa kế hoặc tặng cho đồng thời với bất kỳ hình thức nào: không). Bốn ô còn lại do tài liệu này suy ra và cần xác nhận: `transfer` với `lease`, `mortgage` với `mortgage`, `lease` với `lease` khi cho thuê toàn bộ thửa, và cách xác định hai phần diện tích có chồng lấn hay không khi phần cho thuê chỉ được mô tả bằng lời chứ không có ranh giới trên bản đồ. Ai trả lời: Văn phòng Đăng ký đất đai thành phố.

**Ba trạng thái hiển thị của một ô** (đề xuất của tài liệu, task T3.C4, từ báo cáo V3 ghi nhận G-12; đối chiếu artboard `C-17` `TransactionTypeSelect`, bảng trên và dữ liệu khởi tạo `shared` V001). Artboard `C-17` khớp bảng trên từng ô: "Được" ở ba ô `mortgage`→`lease`, `lease`→`mortgage`, `lease`→`lease` (hai nguyên tắc đã chốt); "Chờ duyệt" ở hai cặp tài liệu suy ra `transfer`↔`lease` và `mortgage`↔`mortgage` (trong lúc chờ, hệ thống tạm chặn, `is_compatible = false`); còn lại "Không". Giao diện bản T3.10 lấy "chờ duyệt" là mọi ô `approved_at` rỗng; vì cả 25 ô đang rỗng (chờ Văn phòng Đăng ký đất đai duyệt cả ma trận), ba ô "Được" hiện thành "Chờ duyệt" trong khi cơ sở dữ liệu cho mở cùng lúc thật. Bên đúng là artboard. Quy tắc hiển thị:

| Trạng thái ô | Điều kiện |
|---|---|
| Được (mở được cùng lúc) | `is_compatible = true` |
| Chờ duyệt (tạm chặn) | `is_compatible = false`, `approved_at` rỗng, và cặp là một trong hai cặp tài liệu suy ra: `transfer`↔`lease`, `mortgage`↔`mortgage` |
| Không | Còn lại |

Danh sách hai cặp chờ duyệt là dữ liệu của tài liệu này, không phải của bảng: bảng chưa có cột phân biệt "ô theo nguyên tắc đã chốt" với "ô tài liệu suy ra". Khi Văn phòng Đăng ký đất đai duyệt (ghi `approved_at`) thì ô theo `is_compatible`. Ô "Chờ duyệt" không được thể hiện giống ô "Được" (`UI-24`). Có thêm cột vào bảng thay cho danh sách cố định không: đi cùng câu hỏi duyệt ma trận ở đoạn `[CẦN CHỐT]` trên (`CC-24`).

### 3.5 Đường đi theo từng hình thức giao dịch

Đường đi của `transfer` là sơ đồ ở mục 3.3. Bốn hình thức còn lại bỏ bước 4 và bước 5, nên ngắn hơn. Sơ đồ dưới đây là đường đi của `mortgage`; `lease` đi đúng đường này, chỉ khác văn bản ở bước 6 và kết quả ở bước 7. `gift` và `inheritance` cũng đi đường này, với văn bản và kết quả của mình.

```mermaid
stateDiagram-v2
    [*] --> draft
    draft --> submitted: công dân ký số và gửi
    draft --> cancelled: công dân xoá nháp
    submitted --> received: cán bộ tiếp nhận
    submitted --> awaiting_supplement: thiếu thành phần
    submitted --> rejected: không thuộc thẩm quyền
    received --> verifying: cán bộ xác thực nhận việc
    verifying --> published: duyệt, KHÔNG sinh tin rao bán
    verifying --> pending_leader_approval: giá trị trên ngưỡng
    verifying --> awaiting_supplement: yêu cầu bổ sung
    verifying --> rejected: không đủ điều kiện
    pending_leader_approval --> published: lãnh đạo duyệt
    pending_leader_approval --> verifying: lãnh đạo trả lại [CẦN CHỐT CC-120]
    pending_leader_approval --> rejected: lãnh đạo từ chối [CẦN CHỐT CC-120]
    awaiting_supplement --> verifying: nộp lại trong 15 ngày [CẦN CHỐT CC-122]
    awaiting_supplement --> submitted: nộp lại, bổ sung từ bước tiếp nhận [CẦN CHỐT CC-122]
    awaiting_supplement --> returned: quá 15 ngày không phản hồi
    published --> contract_signing: hợp đồng thế chấp đã công chứng
    published --> cancelled: công dân rút trước công chứng [CẦN CHỐT CC-119]
    contract_signing --> registering: đăng ký thế chấp
    registering --> completed: đã ghi nhận thế chấp trên Giấy chứng nhận
    registering --> rejected: iLIS từ chối biến động
    submitted --> suspended: ngăn chặn hoặc tranh chấp
    received --> suspended: ngăn chặn hoặc tranh chấp
    verifying --> suspended: ngăn chặn hoặc tranh chấp
    pending_leader_approval --> suspended: ngăn chặn hoặc tranh chấp
    awaiting_supplement --> suspended: ngăn chặn hoặc tranh chấp
    published --> suspended: ngăn chặn hoặc tranh chấp
    contract_signing --> suspended: ngăn chặn hoặc tranh chấp
    registering --> suspended: ngăn chặn hoặc tranh chấp
    suspended --> verifying: cán bộ xác nhận gỡ chặn [CẦN CHỐT CC-121]
    suspended --> rejected: không còn đủ điều kiện
    completed --> [*]
    returned --> [*]
    rejected --> [*]
    cancelled --> [*]
```

Hai khác biệt so với đường của `transfer`, cần chú ý khi hiện thực:

- Không có `deposit_held`. Đường duy nhất ra khỏi `published` theo nghiệp vụ là `contract_signing`. Mã nguồn không được giả định mọi hồ sơ đều đi qua `deposit_held` trước khi công chứng.
- Không có `listing` nào được sinh, nên không có tin để gỡ khi hồ sơ bị tạm dừng hoặc bị từ chối. Các tác dụng phụ liên quan tới tin rao bán ở bảng mục 3.2 chỉ chạy khi `publish_listing = true`.

Bước 7 của `mortgage` và `lease` **không đổi chủ sử dụng và không cấp Giấy chứng nhận mới**: kết quả là một bản ghi đăng ký biến động và nội dung ghi nhận trên Giấy chứng nhận đang có. Khi hoàn tất hồ sơ `mortgage`, thửa đất phát sinh một `parcel_restriction` loại `mortgage` đang hiệu lực, và từ đó mọi hồ sơ `transfer` hoặc `gift` trên thửa này bị chặn ở kiểm `EC-05` cho tới khi có văn bản giải chấp (`BR-085`).

---

### 3.6 Gắn bên giao dịch với tài khoản công dân

Đề xuất của tài liệu (task T3.C1), chờ `CC-204` ([việc cần chốt](12-viec-can-chot.md)); không phải bản chốt.

Người lập hồ sơ khai các bên còn lại (bên nhận chuyển nhượng, bên nhận tặng cho, người thừa kế, bên nhận thế chấp là cá nhân, bên thuê) bằng họ tên và số định danh. Người được khai thường chưa đăng nhập sàn nên dòng `case_party` của họ chưa có `citizen_id`: họ không thấy hồ sơ, không nộp được khoản của mình, không theo dõi được bước công chứng. Sàn không cho đăng ký tài khoản ngoài VNeID (ràng buộc 4), nên việc gắn đi theo đăng nhập VNeID:

1. Khi công dân đăng nhập VNeID và gọi `transaction-service`, hệ thống lấy băm số định danh của công dân từ `identity-service` (băm có muối bí mật dùng chung, cùng cách gắn chủ sử dụng thửa đất ở [API](04-api.md) `QT-P1a`), không nhận số định danh từ trình duyệt.
2. Mọi dòng `case_party` chưa gắn, có cùng băm, thuộc hồ sơ chưa kết thúc (khác `completed`, `rejected`, `returned`, `cancelled`) được gắn với công dân đó; ghi thời điểm gắn và cách gắn (`citizen_linked_at`, `citizen_link_method`).
3. Mỗi lần gắn ghi nhật ký kiểm toán và gửi thông báo trong ứng dụng cho công dân vừa được gắn. Dòng đã gắn với công dân khác không bị ghi đè.

Rủi ro đã biết: người lập hồ sơ khai nhầm số định danh thì người bị khai nhầm thấy hồ sơ của người lạ. Có cần bước công dân xác nhận tham gia trước khi thấy hồ sơ không là câu hỏi của `CC-204`.

## 4. Máy trạng thái tin rao bán

`listing.status`:

| Trạng thái | Ý nghĩa | Vào từ | Ra tới |
|---|---|---|---|
| `pending_verification` | Hồ sơ đã duyệt, đang chờ sinh tin trong 1 ngày làm việc | hồ sơ chuyển `published` | `published` |
| `published` | Tin đang hiển thị công khai, nhận quan tâm và đặt cọc | `pending_verification`, `restricted` | `deposited`, `restricted`, `delisted`, `expired` |
| `deposited` | Đã có bên đặt cọc, không nhận thêm | hồ sơ chuyển `deposit_held` | `published` (cọc hoàn trả), `completed`, `delisted` |
| `restricted` | Tạm ẩn do thửa đất bị ngăn chặn hoặc hồ sơ bị tạm dừng | hồ sơ chuyển `suspended` | `published`, `delisted` |
| `completed` | Giao dịch đã hoàn tất, tin khép lại | hồ sơ chuyển `completed` | — |
| `delisted` | Đã gỡ: hồ sơ bị từ chối hoặc công dân rút | nhiều | — |
| `expired` | Hết thời hạn hiển thị mà chưa có bên đặt cọc | `published` | `published` (công dân gia hạn), `delisted` |

`[CẦN CHỐT]` Thời hạn hiển thị của một tin rao bán trước khi chuyển `expired`, và công dân có được gia hạn hay không, gia hạn mấy lần. Tài liệu nguồn và bản thiết kế không nêu. Ai trả lời: Văn phòng Đăng ký đất đai thành phố.

Quy tắc hiển thị: tin `published` và `deposited` hiện trên tra cứu và bản đồ. Tin `pending_verification`, `restricted`, `completed`, `delisted`, `expired` không hiện công khai; chỉ người đăng và cán bộ trong phạm vi dữ liệu xem được.

---

## 5. Trạng thái thửa đất

`land_parcel.trade_status`, enum `parcel_trade_status` (tên chuẩn theo [mô hình dữ liệu](03-mo-hinh-du-lieu.md) mục 11):

| Trạng thái | Ý nghĩa | Nguồn xác định | Hiển thị cho công dân |
|---|---|---|---|
| `tradable` | Đủ điều kiện giao dịch: có Giấy chứng nhận, không ngăn chặn, không thế chấp, không thuộc quy hoạch thu hồi, còn thời hạn sử dụng | Kiểm 4 điều kiện Điều 55 đều `pass` | "Đủ điều kiện giao dịch", cho phép nộp hồ sơ |
| `restricted` | Bị ngăn chặn hoặc hạn chế quyền: có văn bản kê biên, thế chấp, quyết định toà án, hoặc thuộc quy hoạch thu hồi đang hiệu lực | Có `parcel_restriction` đang hiệu lực | "Chưa thể giao dịch", nêu rõ loại văn bản, cơ quan ban hành, ngày và hướng xử lý |
| `locked` | Tạm khoá do lệch dữ liệu với iLIS, hoặc địa chỉ cũ chưa xác định được đơn vị hành chính mới | Hàng đợi lỗi đồng bộ `e_mismatch_owner`, `e_area_diff`, `e_addr_unresolved` | "Tạm khoá giao dịch", nêu lý do và cơ quan đang xử lý |
| `in_case` | Đang có ít nhất một hồ sơ giao dịch mở trên thửa đất này. **Không đồng nghĩa với chặn hồ sơ mới**: còn mở thêm được hồ sơ hay không do ma trận tương thích ở mục 3.4 quyết định | Tồn tại `transaction_case` ở trạng thái mở | "Đang có hồ sơ xử lý", liệt kê từng hồ sơ đang mở kèm hình thức và phần diện tích, liên kết tới hồ sơ |
| `not_digitized` | Thửa đất chưa số hoá trên hồ sơ địa chính, không nộp được hồ sơ | Không có bản ghi tương ứng trên iLIS | "Chưa số hoá", kèm hướng dẫn liên hệ chi nhánh |

Trạng thái này là trạng thái dẫn xuất, tính lại mỗi khi có thay đổi về `parcel_restriction`, kết quả đồng bộ iLIS, hoặc hồ sơ giao dịch. Thứ tự ưu tiên khi nhiều điều kiện cùng đúng: `not_digitized` > `restricted` > `locked` > `in_case` > `tradable`.

```mermaid
stateDiagram-v2
    [*] --> not_digitized
    not_digitized --> tradable: đã số hoá và đồng bộ khớp iLIS
    tradable --> restricted: có văn bản ngăn chặn đang hiệu lực
    tradable --> locked: lệch dữ liệu với iLIS
    tradable --> in_case: có hồ sơ giao dịch mở
    in_case --> tradable: đã đóng hồ sơ mở cuối cùng
    in_case --> in_case: mở thêm hồ sơ tương thích (mục 3.4)
    in_case --> restricted: có văn bản ngăn chặn
    restricted --> tradable: cán bộ xác nhận gỡ chặn
    locked --> tradable: cán bộ địa chính xử lý xong lệch dữ liệu
```

---

## 6. Kiểm 4 điều kiện Điều 55

Bốn điều kiện theo Điều 55 Luật Kinh doanh bất động sản 2023. Mỗi điều kiện trả về một trong ba mức: `pass`, `fail`, `manual_check`.

| Mã | Điều kiện | Kiểm bằng cách nào | Nguồn dữ liệu | Khi nào `manual_check` |
|---|---|---|---|---|
| `EC-01` | Có Giấy chứng nhận quyền sử dụng đất | Đối chiếu số Giấy chứng nhận, tên chủ sử dụng, diện tích, số tờ bản đồ, số thửa giữa hồ sơ khai và hồ sơ địa chính | VNPT iLIS | Đầu nối iLIS không phản hồi; thửa đất chưa số hoá; lệch thông tin chủ sử dụng hoặc diện tích đưa vào hàng đợi lỗi |
| `EC-02` | Không có tranh chấp đang được cơ quan có thẩm quyền thụ lý | Tra cứu văn bản tranh chấp, đơn khiếu nại và quyết định của toà án liên quan tới thửa đất | `parcel_restriction` nguồn Toà án nhân dân; `complaint` loại khiếu nại gắn thửa đất | **Luôn có khả năng `manual_check`** vì đầu nối Toà án nhân dân chưa kết nối, dữ liệu đang nhập tay |
| `EC-03` | Quyền sử dụng đất không bị kê biên, không bị áp dụng biện pháp khác để bảo đảm thi hành án | Tra cứu quyết định kê biên và văn bản áp dụng biện pháp bảo đảm thi hành án | `parcel_restriction` loại `seizure`, nguồn Cơ quan Thi hành án dân sự (tự động qua trục liên thông); `parcel_restriction` nguồn Toà án nhân dân (nhập tay) | Phần từ Toà án nhân dân chưa liên thông |
| `EC-04` | Còn trong thời hạn sử dụng đất | So sánh `land_parcel.term_end_date` với ngày hiện tại; thửa đất có `term_type = indefinite` (ghi "Lâu dài") thì luôn `pass` | VNPT iLIS | Trường thời hạn trống hoặc không đọc được trên hồ sơ địa chính |

### 6.1 Khác biệt giữa thiết kế và luật — phải xử lý

Bản thiết kế thể hiện 4 điều kiện không trùng với 4 khoản của Điều 55:

| Nguồn | Điều kiện 1 | Điều kiện 2 | Điều kiện 3 | Điều kiện 4 |
|---|---|---|---|---|
| Điều 55 (và tài liệu này) | Có Giấy chứng nhận | Không tranh chấp đang thụ lý | Không bị kê biên, không bị biện pháp bảo đảm thi hành án | Còn thời hạn sử dụng đất |
| `OfficerVerify.dc.html`, `PropertyDetail.dc.html` | Có Giấy chứng nhận | Không tranh chấp / kê biên (gộp) | Không hạn chế quyền | Trong thời hạn sử dụng đất |
| `Restrictions.dc.html` | — | — | Khoản 3 là "không bị kê biên" | Khoản 4 là "không bị hạn chế quyền" |
| `SubmitTransaction.dc.html` | Có Giấy chứng nhận | Không tranh chấp | Không bị kê biên | Trong thời hạn, không bị hạn chế quyền (gộp) |

`[CẦN CHỐT]` Thiết kế gộp "không tranh chấp" với "không bị kê biên" và tách riêng "không bị hạn chế quyền" thành một điều kiện. "Không bị hạn chế quyền" (thế chấp, quy hoạch thu hồi) là điều kiện thực tế quan trọng nhưng không phải một trong 4 khoản của Điều 55. Câu hỏi: giữ đúng 4 điều kiện theo luật và đưa "không bị hạn chế quyền" thành một kiểm bổ sung thứ năm hiển thị riêng, hay giữ cách gộp trên thiết kế. Khuyến nghị của tài liệu này: giữ 4 điều kiện đúng theo luật (`EC-01` đến `EC-04`) và thêm `EC-05` "không bị hạn chế quyền" như kiểm bổ sung, vì văn bản từ chối phải dẫn chiếu đúng khoản của Điều 55. Ai trả lời: Sở Nông nghiệp và Môi trường, có ý kiến pháp chế, trước khi lập trình khối kiểm.

Trong khi chờ chốt, mã nguồn hiện thực `EC-01` đến `EC-05` với `EC-05` là kiểm bổ sung không thuộc Điều 55:

| Mã | Điều kiện bổ sung | Nguồn dữ liệu |
|---|---|---|
| `EC-05` | Không bị hạn chế quyền chuyển nhượng | `parcel_restriction` loại `mortgage` từ đăng ký thế chấp trên iLIS; `parcel_restriction` loại `planning_recovery` từ lớp quy hoạch |

### 6.2 Xử lý khi kết quả là `manual_check`

| Ngữ cảnh | Hành vi hệ thống |
|---|---|
| Bước 1, công dân khai hồ sơ | Vẫn cho gửi hồ sơ. Hiển thị rõ điều kiện nào chưa xác định được và vì sao, kèm câu "cán bộ sẽ xác thực lại chính thức ở bước 3". Không được hiển thị `manual_check` thành `pass` |
| Bước 3, cán bộ xác thực | Điều kiện `manual_check` chuyển sang hàng việc tra cứu thủ công. Cán bộ phải kết luận `pass` hoặc `fail` bằng thao tác có ký số, kèm căn cứ: số văn bản, cơ quan ban hành, ngày, hoặc ghi rõ "đã tra cứu, không có văn bản" |
| Không được duyệt khi còn `manual_check` | Hồ sơ không được chuyển `published` nếu còn bất kỳ điều kiện ở mức `manual_check` (`BR-013`) |
| Đầu nối lỗi tạm thời | Thử lại tự động theo chính sách của đầu nối. Nếu sau thời gian ngưỡng vẫn lỗi, chuyển thành việc tra cứu thủ công và ghi lý do `connector_unavailable`, đồng thời dừng đếm SLA bước 3 cho phần thời gian chờ đầu nối `[CẦN CHỐT]` — có được dừng đếm SLA vì lỗi đầu nối hay không, vì đây là lỗi của cơ quan chứ không phải của công dân. Ai trả lời: Sở Nông nghiệp và Môi trường |
| Điều kiện `EC-02` và phần Toà án của `EC-03` | Mặc định `manual_check` cho tới khi cán bộ tra cứu thủ công và kết luận. Đây là rủi ro đã biết, xem mục 9 |

Lưu trữ kết quả: mỗi lần kiểm sinh một bản ghi `verification_check` gắn `case_id`, `condition_code`, `result`, `source`, `checked_at`, `checked_by` (rỗng nếu tự động), `evidence_note`, `note`. Bản ghi không bị ghi đè; mỗi lần kiểm lại là một bản ghi mới, để truy được vì sao kết luận thay đổi.

---

## 7. SLA và quy tắc đếm thời hạn

### 7.1 Bảng SLA

| Bước | Thời hạn | Đơn vị | Cấu hình tại |
|---|---|---|---|
| Bước 2 — Tiếp nhận hồ sơ | 1 | ngày làm việc | `system_setting.sla_step2_receive_days` |
| Bước 3 — Xác thực pháp lý | 3 | ngày làm việc | `system_setting.sla_step3_verify_days` |
| Bước 4 — Công bố trên sàn | 1 | ngày làm việc | `system_setting.sla_step4_publish_days` |
| Bước 7 — Đăng bộ, sang tên | 10 | ngày làm việc | `system_setting.sla_step7_register_days` |
| Công dân bổ sung hồ sơ | 15 | ngày | `system_setting.supplement_response_days` |
| Giữ tiền đặt cọc | 30 | ngày | `system_setting.escrow_hold_days` |
| Giải ngân cọc sau công chứng | 2 | ngày làm việc | `[CẦN CHỐT]` chưa có khoá trong `system_setting` |
| Trả lời phản ánh, kiến nghị | 15 | ngày | `system_setting.complaint_feedback_days` |
| Trả lời khiếu nại | 30 | ngày | `system_setting.complaint_appeal_days` |
| Trả lời tố cáo | 30 | ngày | `system_setting.complaint_denunciation_days` |
| Văn bản trả lời công dân khi hồ sơ bị tạm dừng do ngăn chặn | 3 | ngày làm việc | `[CẦN CHỐT]` chưa có khoá trong `system_setting` |
| Bước 5 — Đặt cọc | không có thời hạn xử lý của cơ quan | — | — |
| Bước 6 — Công chứng | `[CẦN CHỐT]` xem bước 6 mục 1 | — | — |

Mọi giá trị trên là mặc định cấu hình được: không có bảng thời hạn riêng, mỗi thời hạn là một khoá `system_setting` thuộc nhóm `sla`, sửa trên màn hình Cài đặt (`Settings.dc.html`) và mọi thay đổi ghi vào `system_setting_history` cùng nhật ký kiểm toán kèm người thực hiện. `[CẦN CHỐT]` Hai thời hạn "giải ngân cọc sau công chứng" và "văn bản trả lời khi hồ sơ bị tạm dừng" chưa có khoá cấu hình trong `system_setting`; cần chốt tên khoá và giá trị mặc định rồi bổ sung vào dữ liệu nạp `system_setting` ở `db/transaction/migrations/` (bản gộp `specs/schema.sql` mục 12.9). Ai trả lời: Sở Nông nghiệp và Môi trường cùng Kho bạc Nhà nước TP Cần Thơ.

### 7.2 Quy tắc đếm

| Mã | Quy tắc |
|---|---|
| `BR-050` | Thời hạn ghi "ngày làm việc" không tính thứ Bảy, Chủ nhật và ngày nghỉ lễ theo quy định. Thời hạn ghi "ngày" tính theo ngày lịch |
| `BR-051` | Mốc bắt đầu đếm là thời điểm hồ sơ vào trạng thái của bước đó. Nếu vào sau giờ làm việc, tính từ đầu giờ làm việc của ngày làm việc tiếp theo `[CẦN CHỐT]` — khung giờ làm việc chính thức áp dụng cho hệ thống. Ai trả lời: Sở Nông nghiệp và Môi trường |
| `BR-052` | Tạm dừng đếm khi hồ sơ ở `awaiting_supplement`. Đồng hồ dừng tại thời điểm yêu cầu bổ sung, chạy lại từ đúng chỗ đã dừng khi công dân nộp lại. Thời gian công dân giữ hồ sơ không tính vào thời hạn xử lý của cơ quan |
| `BR-053` | Tạm dừng đếm khi hồ sơ ở `suspended` |
| `BR-054` | Cảnh báo cấp một tới cán bộ phụ trách khi còn 1 ngày làm việc so với hạn. Với bước 7 (10 ngày) cảnh báo khi còn 2 ngày làm việc |
| `BR-055` | Cảnh báo cấp hai tới lãnh đạo đơn vị tại thời điểm quá hạn |
| `BR-056` | Leo thang cấp ba tới lãnh đạo Sở khi quá hạn vượt 50 phần trăm thời hạn của bước (ví dụ bước 3 quá 1,5 ngày làm việc) `[CẦN CHỐT]` — ngưỡng leo thang 50 phần trăm là đề xuất của tài liệu này, chưa được chốt. Ai trả lời: Sở Nông nghiệp và Môi trường |
| `BR-057` | Hồ sơ quá hạn vẫn phải xử lý, hệ thống không tự đóng và không tự duyệt |
| `BR-058` | Quá hạn là căn cứ để công dân gửi phản ánh; màn hình chi tiết hồ sơ phải hiển thị quyền này khi hồ sơ quá hạn |

Hệ thống không có bảng đồng hồ SLA riêng. Mốc bắt đầu của từng bước lấy từ các cột thời điểm trên `transaction_case` (`submitted_at`, `received_at`, `verified_at`, `published_at`), hạn của bước đang xử lý lưu ở `transaction_case.current_step_due_at`, thời gian tạm dừng cộng dồn ở `transaction_case.sla_paused_seconds` (phần do chờ bổ sung lấy từ `supplement_request.sla_pause_seconds`), và kết quả quá hạn ở `transaction_case.sla_breached` cùng `sla_breach_days`. Không tính lại thời hạn bằng cách trừ ngày ở tầng giao diện.

---

## 8. Ngưỡng kiểm soát

| Mã | Ngưỡng | Giá trị mặc định | Hành vi hệ thống khi vượt ngưỡng |
|---|---|---|---|
| `BR-060` | Giá trị giao dịch cần duyệt hai cấp | trên 10 tỷ đồng | Hồ sơ không chuyển `published` trực tiếp. Cán bộ xác thực kết luận rồi chuyển `pending_leader_approval`; lãnh đạo đơn vị ký số duyệt. Nhật ký kiểm toán và mốc sổ cái ghi cả hai người quyết định. **Giá trị giao dịch theo hình thức** (đề xuất của tài liệu, task T3.C2, chờ `CC-208`): `transfer` giá khai; `gift`, `inheritance` giá khai nếu có, không khai thì giá tham chiếu (bảng giá đất nhân hệ số K nhân diện tích, `reference_price_vnd`); `mortgage` số tiền nghĩa vụ được bảo đảm (`secured_amount_vnd`); `lease` tổng tiền thuê cả thời hạn (`lump_sum` là `rent_amount_vnd`; chu kỳ khác là `rent_amount_vnd` nhân số kỳ trong `[lease_from, lease_to)`, kỳ lẻ tính tròn một kỳ). Không xác định được giá trị (không giá khai, không giá tham chiếu) thì không coi là vượt ngưỡng và ghi lịch sử nội bộ để cán bộ biết |
| `BR-061` | Khai giá thấp hơn bảng giá đất nhân hệ số K | quá 10 phần trăm | Gắn `risk_flag_code = low_price` kèm tỷ lệ chênh lệch. Hồ sơ hiện trong bộ lọc "Giá bất thường". Không tự từ chối; cán bộ phải xem và kết luận. Cảnh báo công dân ngay ở bước khai rằng cơ quan thuế có thể ấn định lại giá |
| `BR-062` | Cùng thửa đất giao dịch lại | dưới 6 tháng kể từ giao dịch hoàn tất trước đó | Gắn `risk_flag_code = quick_resale` kèm mã hồ sơ giao dịch trước. Hiển thị cho cán bộ xác thực trong khối lịch sử thửa đất |
| `BR-063` | Một cá nhân nhận chuyển nhượng nhiều thửa | trên 5 thửa trong 12 tháng | Gắn `risk_flag_code = land_accumulation` lên hồ sơ và lên bên nhận. Hiển thị danh sách các thửa đã nhận trong kỳ cho cán bộ xác thực |
| `BR-064` | Kết xuất dữ liệu | trên 500 bản ghi | Yêu cầu phê duyệt của lãnh đạo đơn vị trước khi sinh tệp. Tệp chỉ tải được sau khi có phê duyệt. Ghi nhật ký kiểm toán cả yêu cầu, người duyệt và số bản ghi thực tế |

Quy tắc chung cho cờ rủi ro: cờ rủi ro không tự từ chối hồ sơ và không tự chuyển trạng thái. Cờ rủi ro làm hai việc: buộc cán bộ phải xem và ghi nhận kết luận trước khi duyệt, và đưa hồ sơ vào báo cáo giám sát. Mọi ngưỡng đều cấu hình được trên màn hình Cài đặt; thay đổi ghi nhật ký kiểm toán.

Giá tham chiếu dùng để so sánh ở `BR-061` là giá bảng nhân hệ số K của vùng giá trị tương ứng: bảng giá hiện hành áp dụng từ 01/01/2026, hệ số K đất ở đô thị 1,15, đất nông nghiệp 1,00, 486 vùng giá trị. Mức chênh lệch giữa giá giao dịch thực tế và bảng giá hiện khoảng 9 phần trăm theo đánh giá trên màn hình Cài đặt; con số này là số liệu quan sát, không dùng làm ngưỡng tự động.

`[CẦN CHỐT]` Hệ số K cho các loại đất ngoài đất ở đô thị và đất nông nghiệp (đất thương mại dịch vụ, đất sản xuất kinh doanh). Tài liệu nguồn chỉ nêu hai hệ số. Ai trả lời: phòng giá đất của Sở.

---

## 9. Ngăn chặn và hạn chế quyền

### 9.1 Nguồn tiếp nhận

| Nguồn | Cơ chế | Loại văn bản | Trạng thái đầu nối |
|---|---|---|---|
| Cơ quan Thi hành án dân sự | Tự động qua trục liên thông | Quyết định kê biên (`seizure`) | Đã kết nối |
| Đăng ký thế chấp ngân hàng | Tự động từ VNPT iLIS | Hợp đồng thế chấp (`mortgage`) | Đã kết nối |
| Lớp quy hoạch | Tự động từ cơ sở dữ liệu quy hoạch | Quyết định quy hoạch thu hồi (`planning_recovery`) | Đã kết nối |
| Toà án nhân dân | Nhập tay từ văn bản giấy | Bản án, quyết định áp dụng biện pháp khẩn cấp tạm thời, văn bản ngăn chặn (`court_order`) | **Chưa kết nối** |

Mỗi `parcel_restriction` lưu: `restriction_type`, `document_no`, `issuing_authority`, `parcel_id`, `effective_from`, `effective_to` (có thể trống, ví dụ "chưa xác định" hoặc "đến khi có bản án", ghi rõ ở `effective_to_note`), `status` (`active`, `expiring`, `expired`, `released`, `pending_review`), `impact` (`block_all`, `partial_limit`, `informational`), `source` (`ilis_sync`, `enforcement_agency`, `planning_db`, `court_manual`, `bank_manual`, `officer_manual`), `entered_by`, `created_at`, `scanned_document_key`.

### 9.2 Tác động lên hồ sơ đang mở

| Mã | Quy tắc |
|---|---|
| `BR-030` | Khi ghi nhận một `parcel_restriction` mới đang hiệu lực trên một thửa đất, hệ thống tự chuyển mọi `transaction_case` đang mở của thửa đất đó sang `suspended`, không chờ cán bộ phát hiện |
| `BR-031` | Đồng thời: gỡ tin rao bán về `suspended`, dừng đếm SLA, thông báo cán bộ phụ trách và lãnh đạo khu vực, và tạo việc "ra văn bản trả lời công dân trong 3 ngày làm việc" |
| `BR-032` | Nếu hồ sơ đang có tiền cọc giữ tại Kho bạc, tiền cọc **giữ nguyên**, hệ thống không tự hoàn trả và không tự sinh lệnh `refund_out` (quyết định của người điều hành dự án ngày 10/12/2026, [kế hoạch thực thi](13-ke-hoach-thuc-thi.md) mục 13.2 mã `QD-COC-01`). Xử lý tiền cọc sau tạm dừng theo `CC-121`, `CC-30` `[CẦN CHỐT]`, Văn phòng Đăng ký đất đai thành phố trả lời |
| `BR-033` | Văn bản hết hiệu lực **không tự gỡ chặn**. Hệ thống chuyển `parcel_restriction.status = expired` và đưa vào danh sách cần rà; cán bộ phải xác nhận gỡ trước khi thửa đất trở lại `tradable` |
| `BR-034` | Hệ thống cảnh báo trước 30 ngày với các văn bản sắp hết hiệu lực |
| `BR-035` | Loại `planning_recovery` có thể ở mức hạn chế một phần (`impact = partial_limit`): thửa đất vẫn giao dịch được nhưng hồ sơ phải ghi rõ phần diện tích thuộc quy hoạch (`affected_area_m2`) và cán bộ phải xác nhận riêng |
| `BR-036` | Văn bản nhập tay từ nguồn Toà án phải có người nhập, thời điểm nhập, và tệp quét văn bản gốc. Không cho lưu nếu thiếu tệp quét |

### 9.3 Rủi ro đầu nối Toà án chưa kết nối

Đây là rủi ro nghiệp vụ lớn nhất của hệ thống, phải nêu trong hồ sơ rủi ro dự án:

- Quyết định áp dụng biện pháp khẩn cấp tạm thời hoặc bản án có thể tới cơ quan sau khi hồ sơ đã sang bước công chứng. Khi đó hợp đồng đã công chứng trong khi thửa đất lẽ ra đã bị ngăn chặn.
- Điều kiện `EC-02` và một phần `EC-03` phụ thuộc hoàn toàn vào việc cán bộ nhập tay kịp thời.

Biện pháp giảm thiểu bắt buộc hiện thực:

| Mã | Biện pháp |
|---|---|
| `BR-037` | Trước khi chuyển hồ sơ sang bước 6, hệ thống hiển thị khối xác nhận bắt buộc: cán bộ phải khẳng định đã tra cứu lại nguồn Toà án trong vòng 24 giờ gần nhất, có ký số |
| `BR-038` | Hồ sơ có giá trị trên ngưỡng duyệt hai cấp phải tra cứu lại nguồn Toà án lần thứ hai trước khi chuyển bước 7 |
| `BR-039` | Báo cáo hằng tuần liệt kê số văn bản nguồn Toà án nhập tay, độ trễ giữa ngày ban hành và ngày nhập, gửi lãnh đạo Sở |

`[CẦN CHỐT]` Thời hạn cam kết kết nối đầu nối Toà án nhân dân và đầu nối Cơ sở dữ liệu quốc gia về doanh nghiệp. Hai đầu nối này quyết định việc có thể bỏ các biện pháp giảm thiểu thủ công hay không. Ai trả lời: Sở Nông nghiệp và Môi trường, làm việc với Toà án nhân dân thành phố và đơn vị quản trị trục liên thông.

---

## 10. Đặt cọc và dòng tiền

### 10.1 Nguyên tắc

Tiền đặt cọc nằm tại tài khoản của Kho bạc Nhà nước thành phố Cần Thơ. Sàn không giữ tiền và không có quyền rút tiền. Giải ngân và hoàn trả đều do Kho bạc thực hiện, căn cứ trạng thái hồ sơ trên hệ thống. Đối soát tự động hằng ngày lúc 06:00 và 18:00.

### 10.2 Trạng thái tiền cọc

`escrow_deposit.status`:

| Trạng thái | Ý nghĩa |
|---|---|
| `holding` | Đã đối soát khớp, đang giữ, có mốc `hold_until` |
| `overdue` | Quá 30 ngày giữ mà chưa ký hợp đồng |
| `disputed` | Hai bên tranh chấp về tiền cọc. Giữ nguyên tại Kho bạc, không có đường chuyển trực tiếp sang `released` hoặc `refunded` |
| `released` | Kho bạc đã giải ngân |
| `refunded` | Kho bạc đã hoàn trả |

Giai đoạn trước khi tiền về và các lệnh về tiền không phải trạng thái của `escrow_deposit`: chưa nộp tiền thì chưa có bản ghi `escrow_deposit`, trạng thái nộp tiền theo dõi ở `payment_order.status` và `payment_transaction.status`; lệnh giải ngân và lệnh hoàn trả ghi thành bản ghi `escrow_movement` loại `release_out` và `refund_out`, mỗi bản ghi bắt buộc có `ordered_by_officer_id`.

### 10.3 Quy tắc

| Mã | Quy tắc |
|---|---|
| `BR-040` | Số tiền cọc do hai bên thoả thuận. Hệ thống không ấn định mức cọc `[CẦN CHỐT]` — có áp mức cọc tối thiểu hoặc tối đa theo tỷ lệ giá trị giao dịch không. Ai trả lời: Sở Nông nghiệp và Môi trường |
| `BR-041` | Ký hợp đồng công chứng thành công: sinh lệnh giải ngân cho bên chuyển nhượng, thực hiện trong 2 ngày làm việc |
| `BR-042` | Quá 30 ngày giữ mà chưa ký hợp đồng: chuyển `overdue`, hệ thống cảnh báo, cán bộ liên hệ hai bên trước khi xử lý. Hệ thống **không tự** giải ngân cũng **không tự** hoàn trả |
| `BR-043` | Hồ sơ chuyển `suspended` vì bất kỳ lý do nào (văn bản ngăn chặn, tranh chấp đang thụ lý, lệch dữ liệu với iLIS): tiền cọc giữ nguyên tại Kho bạc, hệ thống không tự hoàn trả (quyết định của người điều hành dự án ngày 10/12/2026, [kế hoạch thực thi](13-ke-hoach-thuc-thi.md) mục 13.2 mã `QD-COC-01`; thay quy tắc cũ "giao dịch bị dừng do tranh chấp hoặc ngăn chặn: hoàn trả nguyên vẹn"). Khi có lệnh hoàn trả theo kết quả `CC-121`, `CC-30` thì hoàn trả nguyên vẹn cho bên đặt cọc, không trừ phí |
| `BR-044` | Hai bên không thống nhất về tiền cọc: chuyển `disputed`. Tiền giữ nguyên tại Kho bạc đến khi có thoả thuận giữa hai bên hoặc phán quyết của cơ quan có thẩm quyền. Sàn không phán quyết |
| `BR-045` | Ra khỏi `disputed` chỉ bằng hai đường: văn bản thoả thuận của hai bên có công chứng, hoặc bản án, quyết định của toà án. Cả hai đường đều do cán bộ ghi nhận kèm tệp văn bản và ký số |
| `BR-046` | Giao dịch nộp tiền không khớp mã hồ sơ: vào hàng đợi `e_treasury_ref`, cán bộ gán thủ công, ghi nhật ký kiểm toán |
| `BR-047` | Phí đã nộp không được hoàn khi công dân rút hồ sơ |
| `BR-048` | Sàn không tính tiền chậm nộp. Khi quá hạn nghĩa vụ tài chính, hệ thống chỉ cảnh báo và dẫn chiếu quy định về quản lý thuế |

### 10.4 Các khoản thu

Bảng dưới đây là các khoản của hình thức **chuyển nhượng**. Khoản thu của bốn hình thức còn lại ở bảng so sánh tại mục 1; số thuế và mức phí của từng hình thức do cơ quan thuế và Hội đồng nhân dân thành phố xác định, sàn chỉ hiển thị và thu hộ.

| Khoản | Người nộp | Cơ sở tính |
|---|---|---|
| Thuế thu nhập cá nhân chuyển nhượng | Bên chuyển nhượng | 2 phần trăm trên giá chuyển nhượng |
| Lệ phí trước bạ | Bên nhận chuyển nhượng | 0,5 phần trăm |
| Phí đăng ký biến động đất đai | Bên chuyển nhượng | Theo mức phí của Hội đồng nhân dân thành phố |
| Phí thẩm định hồ sơ | Bên chuyển nhượng | Theo mức phí của Hội đồng nhân dân thành phố, nộp ở bước 1 |

Số thuế do cơ quan thuế xác định; sàn hiển thị số tạm tính ở bước khai hồ sơ và số chính thức khi có thông báo nghĩa vụ tài chính. Bên nhận chuyển nhượng nộp lệ phí trước bạ riêng, không tính vào đơn nộp của bên chuyển nhượng.

**Khoản phí theo mức của Hội đồng nhân dân thành phố** (đề xuất của tài liệu, task T3.C2, chờ `CC-209`, `CC-210`; mức phí chờ `CC-51`). Phí đăng ký biến động, phí đăng ký thế chấp, phí thẩm định hồ sơ không phải nghĩa vụ thuế: cơ quan thuế không ra thông báo cho các khoản này, nên thế chấp và cho thuê (không có thông báo thuế, [API](04-api.md) `QT-F14`) không có nguồn nào khác để sinh khoản. Quy tắc `BR-090`:

| Khoản mục | Nội dung |
|---|---|
| Ai sinh | `transaction-service`, `fee_item.determined_by = platform_schedule` |
| Khi nào | Trong cùng giao dịch với bước bắt đầu đăng ký biến động (`contract_signing` → `registering`), cho cả năm hình thức. Khoản cùng `fee_type` đã có (từ thông báo thuế, hoặc đã sinh trước đó) thì không sinh lại |
| Khoản nào | `transfer`, `gift`, `inheritance`, `lease`: phí đăng ký biến động (`change_registration_fee`) và phí thẩm định (`appraisal_fee`). `mortgage`: phí đăng ký thế chấp (`mortgage_registration_fee`) và phí thẩm định |
| Mức | Đọc `system_setting.fee_schedule_hdnd` (`change_registration_fee_vnd`, `mortgage_registration_fee_vnd`, `appraisal_fee_vnd`) tại thời điểm sinh. Mức null: không sinh khoản đó, ghi lịch sử nội bộ "chưa có mức phí theo nghị quyết", không chặn bước đăng ký, không tự đặt số (`QT-F25`) |
| Ai nộp | Đề xuất của tài liệu, mặc định đang áp (`CC-210` giữ câu hỏi, cùng mặc định này; thống nhất ở task T3.C3): bên có quyền sử dụng đất (`transferor`, `donor`, `mortgagor`, `lessor`); thừa kế là người thừa kế lập hồ sơ (`heir`), một khoản, chưa chia theo phần nhận. Chỉ áp cho khoản theo mức Hội đồng nhân dân; khoản từ thông báo thuế theo bên nộp ghi trên thông báo (`payer_role` của `tax.notice_received`). Đổi theo câu trả lời `CC-210` |
| Hạn nộp | Trước khi hoàn tất đăng ký: `complete-registration` chặn khi còn `fee_item` ở `unpaid` hoặc `pending_settlement` có `amount_vnd > 0` (`QT-F15`; khoản 0 đồng theo `BR-092`, sửa ở task T3.C4, đề xuất) |

**Khoản 0 đồng trên thông báo thuế** (đề xuất của tài liệu, task T3.C4, từ báo cáo V3 lỗi L3; chờ `CC-219`, cùng câu hỏi miễn thuế thu nhập cá nhân cho tặng cho và thừa kế ở "Bảng so sánh năm hình thức giao dịch"). Thông báo nghĩa vụ tài chính có thể ghi một khoản 0 đồng: người được miễn thuế thu nhập cá nhân khi tặng cho hoặc thừa kế giữa người thân, hoặc căn cứ tính bằng 0. Bản trước ghi khoản đó là `unpaid`; khoản 0 đồng không nộp được (đơn nộp tiền từ chối khoản `amount_vnd <= 0`), mà hoàn tất đăng ký lại đòi mọi khoản đã thu, nên hồ sơ kẹt vĩnh viễn ở `registering` và cán bộ không có thao tác nào gỡ. Quy tắc `BR-092`:

| Khoản mục | Nội dung |
|---|---|
| Khoản có lý do miễn | Dòng của thông báo có `waive_reason` thì ghi `fee_item.status = waived`, `waive_reason` lấy nguyên văn từ thông báo, bất kể số tiền (như trước) |
| Khoản 0 đồng không kèm lý do | Ghi `status = waived`, `waive_reason` = "Số phải nộp 0 đồng theo thông báo của cơ quan thuế" kèm số thông báo. Sàn không tự suy ra căn cứ miễn: câu này chỉ ghi lại con số do cơ quan thuế xác định |
| Khoản lớn hơn 0 đồng không kèm lý do | `status = unpaid` như trước |
| Chặn hoàn tất | `complete-registration` chỉ chặn khi còn khoản `unpaid` hoặc `pending_settlement` có `amount_vnd > 0`. Khoản `unpaid` 0 đồng ghi theo quy tắc cũ (hồ sơ đã kẹt trước khi sửa) không chặn |
| Thao tác tay của cán bộ | Không có. Cán bộ không miễn, không huỷ, không sửa số tiền của khoản (sàn không có thẩm quyền điều chỉnh số thu ngân sách, như quy tắc đối soát). Có cần thao tác miễn hoặc huỷ khoản thủ công cho trường hợp khác không: `CC-219` |

---

## 11. Phản ánh, khiếu nại, tố cáo

| Loại | `complaint_type` | Khi nào dùng | Thời hạn trả lời | Đặc thù xử lý |
|---|---|---|---|---|
| Phản ánh, kiến nghị | `feedback` | Góp ý về cách phục vụ, thủ tục rườm rà, xử lý chậm. Không nhằm thay đổi một quyết định cụ thể | 15 ngày | Chuyển đơn vị liên quan giải trình |
| Khiếu nại | `appeal` | Cho rằng một quyết định hành chính xâm phạm quyền lợi của mình, ví dụ hồ sơ bị từ chối. Phải gửi trong 30 ngày kể từ ngày nhận quyết định | 30 ngày | Người giải quyết không được là người ra quyết định bị khiếu nại (`BR-071`). Nếu không đồng ý kết quả, công dân được khiếu nại lần hai hoặc khởi kiện hành chính |
| Tố cáo | `denunciation` | Phát hiện cán bộ có hành vi vi phạm pháp luật | 30 ngày | Danh tính người tố cáo được bảo vệ: không hiển thị cho cán bộ bị tố cáo và cho cán bộ cùng đơn vị (`BR-072`) |

### 11.1 Luồng xử lý

```mermaid
flowchart LR
    A["Công dân gửi<br/>có cam đoan nội dung"] --> B["Hệ thống sinh giấy biên nhận<br/>có mã tra cứu"]
    B --> C["Phân loại và chuyển<br/>đơn vị có trách nhiệm"]
    C --> D["Đơn vị giải trình<br/>trong thời hạn theo loại"]
    D --> E["Ra văn bản trả lời<br/>nêu rõ căn cứ pháp lý"]
    E --> F["Gửi công dân, đính kèm<br/>vào hồ sơ phản ánh"]
    F -->|"Không đồng ý<br/>và là khiếu nại"| G["Khiếu nại lần hai<br/>hoặc khởi kiện hành chính"]
```

### 11.2 Quy tắc

| Mã | Quy tắc |
|---|---|
| `BR-070` | Mỗi văn bản gửi đi phải sinh giấy biên nhận điện tử có mã tra cứu ngay khi gửi. Mã dạng `PA-yyyy-nnnnn` cho phản ánh, `KN-yyyy-nnnnn` cho khiếu nại, `TC-yyyy-nnnnn` cho tố cáo `[CẦN CHỐT]` — tiền tố và quy tắc sinh mã. Bản thiết kế dùng `PA-` và `KN-` nhưng gắn `KN-2026-00112` với nhãn "Kiến nghị", không nhất quán. Ai trả lời: bộ phận tiếp công dân của Sở |
| `BR-071` | Người giải quyết khiếu nại không được là người đã ra quyết định bị khiếu nại. Hệ thống chặn gán việc cho chính người đó |
| `BR-072` | Với tố cáo, hệ thống ẩn danh tính người tố cáo khỏi mọi giao diện trừ bộ phận được phân công giải quyết; mọi lần truy cập danh tính đều ghi nhật ký kiểm toán |
| `BR-073` | Thời hạn trả lời tính theo ngày lịch kể từ ngày gửi |
| `BR-074` | Khiếu nại gửi quá 30 ngày kể từ ngày nhận quyết định: hệ thống vẫn nhận nhưng ghi rõ đã quá thời hiệu và chuyển bộ phận xem xét. Đặc tả API theo quy tắc này từ task T4.C2 ([API](04-api.md) `QT-K2`, trường `filed_after_deadline`); số ngày của thời hiệu `[CẦN CHỐT]` `CC-232` |
| `BR-075` | Phản ánh gắn với một hồ sơ cụ thể không làm thay đổi trạng thái hồ sơ đó và không dừng đếm SLA của hồ sơ |
| `BR-076` | Tệp đính kèm: ảnh hoặc PDF, tối đa 10 MB mỗi tệp |

---

## 12. Bảng quy tắc nghiệp vụ

Bảng tổng hợp để mã nguồn tham chiếu. Các quy tắc `BR-030` trở lên đã nêu chi tiết ở các mục trên; bảng này nêu các quy tắc còn lại và nhắc lại tiêu đề của toàn bộ.

| Mã | Quy tắc | Mục chi tiết |
|---|---|---|
| `BR-001` | Công dân chỉ nộp hồ sơ cho thửa đất mình đứng tên trên Giấy chứng nhận, hoặc thửa đất được uỷ quyền hợp pháp bằng văn bản công chứng còn hiệu lực | 1, [06](06-phan-quyen.md) |
| `BR-002` | Hệ thống không cho gửi hồ sơ nếu có điều kiện Điều 55 ở mức `fail` | 1, 6 |
| `BR-003` | Hồ sơ phải được ký số bởi người gửi trước khi chuyển `submitted` | 3.2 |
| `BR-004` | Giấy tờ nhân thân hai bên lấy tự động từ VNeID; hệ thống không dựng trường tải lên cho loại giấy tờ này | [00](00-tong-quan.md) NT-06 |
| `BR-005` | Văn bản uỷ quyền đã công chứng là giấy tờ duy nhất công dân phải nộp mà không có trong cơ sở dữ liệu quốc gia | [00](00-tong-quan.md) NT-06 |
| `BR-006` | Một thửa đất **được** có nhiều `transaction_case` ở trạng thái mở, nhưng mọi cặp hình thức của các hồ sơ đang mở phải tương thích theo bảng `transaction_type_compatibility`. Hệ thống chặn hồ sơ mới khi có một cặp không tương thích, và chặn ở mức cơ sở dữ liệu chứ không chỉ ở tầng ứng dụng | 3.4 |
| `BR-007` | Công dân được rút hồ sơ trước khi hợp đồng được công chứng. Sau công chứng không rút được | 3.2 |
| `BR-008` | Phí đã nộp không hoàn khi rút hồ sơ | 10.3 |
| `BR-009` | Mọi lần từ chối phải có `reject_reason_code` thuộc danh mục mẫu lý do chuẩn, kèm căn cứ pháp lý, kèm ký số của người từ chối | [00](00-tong-quan.md) NT-05 |
| `BR-010` | Công dân có quyền khiếu nại trong 30 ngày kể từ ngày nhận quyết định từ chối | 11 |
| `BR-011` | Yêu cầu bổ sung phải nêu rõ giấy tờ nào, vì sao không dùng được, và nơi cấp lại | 1 bước 3 |
| `BR-012` | Yêu cầu bổ sung đặt hạn 15 ngày và tạm dừng đếm thời hạn xử lý | 7.2 |
| `BR-013` | Không duyệt hồ sơ khi còn điều kiện Điều 55 ở mức `manual_check` | 6.2 |
| `BR-014` | Điều kiện `manual_check` phải được cán bộ kết luận thủ công kèm căn cứ và ký số | 6.2 |
| `BR-015` | Mỗi lần kiểm điều kiện sinh một bản ghi `verification_check` mới, không ghi đè bản ghi cũ | 6.2 |
| `BR-016` | Kết quả kiểm ở bước 1 là sơ bộ, phải hiển thị rõ như vậy cho công dân | 1 bước 1 |
| `BR-017` | Hệ thống không ghi đè dữ liệu trên VNPT iLIS trong bất kỳ trường hợp nào | [00](00-tong-quan.md) NT-02 |
| `BR-018` | Lệch dữ liệu giữa sàn và iLIS: tạm khoá giao dịch thửa đất và đưa vào hàng đợi lỗi đồng bộ, không tự chọn bên nào đúng | 5, [00](00-tong-quan.md) NT-02 |
| `BR-019` | Địa chỉ cũ tách vào nhiều đơn vị hành chính mới: hệ thống không tự chọn, chuyển cán bộ địa chính quyết định | [00](00-tong-quan.md) NT-07 |
| `BR-020` | Danh mục đơn vị hành chính không bao giờ sửa tại chỗ; mỗi lần sắp xếp là một phiên bản mới có `valid_from`, `valid_to` | [00](00-tong-quan.md) NT-07 |
| `BR-021` | Tự phân công hồ sơ về chi nhánh phụ trách phường, xã nơi có đất | 1 bước 2 |
| `BR-022` | Tự cân đối tải: chuyển hồ sơ sang cán bộ ít việc hơn trong cùng khu vực khi một cán bộ vượt 120 hồ sơ đang xử lý |  |
| `BR-023` | Mọi thay đổi cấu hình SLA, ngưỡng kiểm soát, bảng giá đất, danh mục hành chính đều ghi nhật ký kiểm toán kèm người thực hiện và giá trị cũ, giá trị mới | [00](00-tong-quan.md) NT-04 |
| `BR-024` | Mọi thao tác duyệt, từ chối, sửa dữ liệu pháp lý ghi mốc lên sổ cái; không có cờ cấu hình nào tắt được. Sổ cái không khả dụng thì bản ghi nằm chờ trong hàng đợi, nghiệp vụ vẫn chạy, không hiển thị mã giả cho công dân | [00](00-tong-quan.md) NT-04 |
| `BR-025` | Tin rao bán chỉ công bố sau khi hồ sơ được duyệt; tin phải mang nhãn đã xác thực pháp lý kèm ngày và đơn vị xác thực | 1 bước 4 |
| `BR-026` | Tin rao bán không hiển thị số điện thoại của công dân nếu công dân không chọn hiển thị | 4 |
| `BR-027` | Công bố giá giao dịch sau khi hoàn tất chỉ khi công dân đồng ý, và không kèm thông tin cá nhân | 4 |
| `BR-028` | Hồ sơ đã nộp không xoá theo yêu cầu của chủ thể dữ liệu, vì là tài liệu lưu trữ nhà nước. Quyền rút lại đồng ý chỉ áp dụng cho mục đích không bắt buộc | [00](00-tong-quan.md) mục 5 |
| `BR-029` | Thông báo loại "yêu cầu bổ sung hồ sơ" luôn bật, công dân không tắt được, vì có thời hạn phản hồi | 1 bước 3 |
| `BR-030` đến `BR-039` | Ngăn chặn và hạn chế quyền | 9 |
| `BR-040` đến `BR-048` | Đặt cọc và dòng tiền | 10 |
| `BR-050` đến `BR-058` | SLA và đếm thời hạn | 7 |
| `BR-060` đến `BR-064` | Ngưỡng kiểm soát | 8 |
| `BR-070` đến `BR-076` | Phản ánh, khiếu nại, tố cáo | 11 |
| `BR-080` | Hồ sơ `mortgage` và `lease` không đi qua bước 4 và bước 5. Hồ sơ `gift` và `inheritance` cũng vậy `[CẦN CHỐT]` xem mục 1. Mã nguồn không được giả định mọi hồ sơ đều qua `published` có tin rao bán rồi `deposit_held` | 1, 3.5 |
| `BR-081` | Thừa kế nhiều người nhận: hồ sơ có nhiều dòng `case_party` vai `heir`, mỗi dòng ghi tỷ lệ phần nhận. **Tổng tỷ lệ phần nhận của mọi dòng vai `heir` phải bằng đúng 100%**, kiểm ở bước gửi hồ sơ và kiểm lại ở bước 3; sai thì chặn, không làm tròn hộ. Nếu các bên chia theo diện tích thì ghi diện tích từng phần và tổng phải bằng diện tích thửa | 1, [03](03-mo-hinh-du-lieu.md) |
| `BR-082` | Thời hạn thuê phải nằm trong thời hạn sử dụng đất còn lại: `case_lease_detail.lease_to` không được vượt `land_parcel.term_end_date`. Thửa đất ghi thời hạn "Lâu dài" thì không áp ràng buộc này. `lease_to` phải lớn hơn `lease_from` | 1 |
| `BR-083` | Thế chấp hoặc cho thuê **một phần** thửa đất phải xác định được phần nào: diện tích phần đó, mô tả vị trí, và căn cứ xác định (trích đo, bản vẽ kèm hợp đồng). Không cho lưu hồ sơ một phần mà chỉ ghi diện tích không kèm mô tả | 1, 3.4 |
| `BR-084` | Hai hồ sơ tương thích trên cùng thửa phải trên các phần diện tích không chồng lấn. Tổng diện tích các phần đang bị ràng buộc bởi các hồ sơ mở và các văn bản ngăn chặn một phần không được vượt diện tích thửa. Khi phần chỉ được mô tả bằng lời, hệ thống kiểm tổng diện tích và buộc cán bộ xác nhận riêng việc không chồng lấn | 3.4 |
| `BR-085` | Không mở được hồ sơ `transfer` hoặc `gift` trên thửa đất còn `parcel_restriction` loại `mortgage` đang hiệu lực. Phải có văn bản giải chấp trước. Đây là kiểm `EC-05` | 3.4, 6.1 |
| `BR-086` | Hồ sơ `inheritance` và `gift` loại trừ mọi hồ sơ mở khác trên cùng thửa, kể cả hồ sơ cùng hình thức | 3.4 |
| `BR-087` | Mỗi hình thức giao dịch có danh mục thành phần hồ sơ riêng, lấy từ `document_type.applies_to_case_types`. Hệ thống chặn gửi hồ sơ khi thiếu giấy tờ bắt buộc của hình thức đó. Danh mục là dữ liệu cấu hình, không viết cứng | 1 |
| `BR-088` | `publish_listing` buộc là `false` với `mortgage`, `lease`, `gift`, `inheritance`; API từ chối giá trị `true` cho các hình thức này | 1 bước 4 |
| `BR-089` | Hồ sơ không thuộc hình thức có bước đặt cọc thì không sinh `escrow_deposit`; mọi lời gọi tạo cọc trên hồ sơ đó bị từ chối | 1 bước 5, 10 |
| `BR-090` | Đề xuất của tài liệu (task T3.C2, `CC-209`). Khoản phí theo mức của Hội đồng nhân dân thành phố (phí đăng ký biến động, phí đăng ký thế chấp, phí thẩm định) do sàn sinh từ `fee_schedule_hdnd` khi hồ sơ bắt đầu đăng ký biến động, cho cả năm hình thức; mức trống thì không sinh và ghi lịch sử nội bộ | 10.4 |
| `BR-091` | Đề xuất của tài liệu (task T3.C2, `CC-207`). Hồ sơ `inheritance` do người thừa kế lập, không do chủ sử dụng đứng tên: người lập hồ sơ khai số định danh người để lại di sản, hệ thống đối chiếu với chủ sử dụng đang đứng tên và tự tạo dòng `decedent` | 1 (Người lập hồ sơ theo hình thức) |
| `BR-092` | Đề xuất của tài liệu (task T3.C4, `CC-219`). Khoản trên thông báo nghĩa vụ tài chính có lý do miễn hoặc số tiền 0 đồng ghi `waived` kèm lý do (lý do trên thông báo, không có thì "Số phải nộp 0 đồng theo thông báo của cơ quan thuế"). Hoàn tất đăng ký chỉ chặn khoản `unpaid` hoặc `pending_settlement` lớn hơn 0 đồng. Cán bộ không có thao tác miễn, huỷ khoản | 10.4 |

Quy tắc `BR-006` đã được thay bằng ma trận tương thích theo quyết định của chủ đầu tư; việc còn lại là Văn phòng Đăng ký đất đai duyệt từng ô của ma trận, ghi ở mục 3.4.
