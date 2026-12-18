# 09. Bảo mật và bảo vệ dữ liệu cá nhân

Chương này trả lời câu hỏi: hệ thống bảo vệ cái gì, chống ai, bằng biện pháp nào, và đáp ứng yêu cầu pháp lý nào. Người đọc chính là lập trình viên backend và hạ tầng, quản trị hệ thống, và đơn vị thẩm định an toàn thông tin. Phân vai và ma trận quyền chi tiết xem [phân quyền](06-phan-quyen.md); kiến trúc triển khai xem [kiến trúc](02-kien-truc.md).

## 9.1. Mô hình đe doạ

### Tài sản cần bảo vệ

| Tài sản | Nội dung | Thiệt hại nếu mất |
|---|---|---|
| Dữ liệu cá nhân | Họ tên, số định danh cá nhân, ngày sinh, nơi thường trú, số điện thoại, email của công dân; quan hệ uỷ quyền | Vi phạm Nghị định 13/2023/NĐ-CP; dữ liệu bị dùng để lừa đảo, mạo danh làm thủ tục đất đai |
| Dữ liệu địa chính | Thửa đất, Giấy chứng nhận, chủ sử dụng, tình trạng ngăn chặn, hình học thửa | Rò rỉ phục vụ đầu cơ, gom đất; sửa đổi phục vụ giao dịch trái pháp luật |
| Dòng tiền cọc | Tiền đặt cọc giữ tại tài khoản Kho bạc, lệnh giải ngân và hoàn trả | Chiếm đoạt tiền của công dân; giải ngân cho người không phải bên bán |
| Quyết định hành chính | Phán quyết duyệt hoặc từ chối hồ sơ, kết quả kiểm 4 điều kiện Điều 55, quyết định xử lý lỗi đồng bộ | Hồ sơ không đủ điều kiện được duyệt; không truy được người quyết định |
| Chứng cứ kiểm toán | Nhật ký kiểm toán và mốc ghi trên sổ cái | Mất khả năng chứng minh khi có khiếu nại hoặc điều tra |
| Khoá và chứng thư | Chứng thư số của cán bộ, khoá kết nối với 8 đối tác | Mạo danh cán bộ ký duyệt; mạo danh sàn gọi vào hệ thống đối tác |
| Thông tin đăng nhập của cán bộ | Mật khẩu đã băm, yếu tố thứ hai đã đăng ký, mã dự phòng của tài khoản cán bộ, và khoá ký token của từng realm — lưu trong Keycloak tự host và cơ sở dữ liệu riêng của Keycloak, theo bản chốt D-08 ở [phân quyền](06-phan-quyen.md) mục 5.1. Cơ sở dữ liệu nghiệp vụ của sàn không giữ thông tin đăng nhập của cán bộ | Chiếm tài khoản của người có quyền duyệt hồ sơ đất đai; giả mạo token của bất kỳ cán bộ nào nếu lộ khoá ký token của realm cán bộ |

### Kẻ tấn công giả định

| Loại | Động cơ | Khả năng |
|---|---|---|
| Người ngoài, không có tài khoản | Thu thập dữ liệu thửa đất và chủ sử dụng để kinh doanh thông tin; phá hoại | Quét cổng công dân, thử lỗ hổng ứng dụng web, tấn công từ chối dịch vụ |
| Công dân có tài khoản VNeID | Xem dữ liệu của người khác; sửa hồ sơ của mình; trốn nghĩa vụ tài chính bằng khai giá thấp | Gọi API với token hợp lệ, thử truy cập đối tượng không thuộc mình (IDOR), sửa tham số |
| Cán bộ vượt quyền | Tra cứu thửa đất ngoài địa bàn vì lý do cá nhân; kết xuất dữ liệu bán ra ngoài | Có tài khoản cán bộ, có quyền đọc hợp pháp trong phạm vi của mình |
| Cán bộ bị lợi dụng hoặc thông đồng | Duyệt hồ sơ không đủ điều kiện; gỡ ngăn chặn trái phép; gán thủ công khoản thu sai | Có quyền duyệt, có chứng thư số |
| Người chiếm được tài khoản cán bộ | Mọi hành vi trong phạm vi tài khoản đó | Lừa đảo lấy mật khẩu, lấy mã OTP, chiếm thiết bị |
| Người tấn công qua đối tác | Lợi dụng một trong 8 đầu nối để đưa dữ liệu sai vào sàn | Chiếm được khoá kết nối, hoặc giả mạo webhook thanh toán |
| Người nội bộ ở tầng hạ tầng | Truy cập cơ sở dữ liệu, bản sao lưu, log | Có quyền hệ thống trên máy chủ hoặc cụm Kubernetes |

### Các đường tấn công chính

1. **Vượt quyền theo đối tượng.** Gọi API với mã hồ sơ, mã thửa đất của người khác. Đây là đường dễ xảy ra nhất ở cổng công dân vì mọi người đều đăng nhập được bằng VNeID.
2. **Vượt phạm vi dữ liệu theo địa bàn.** Cán bộ chi nhánh truy vấn thửa đất ngoài địa bàn phụ trách. Nếu không giới hạn phạm vi, một cán bộ cấp xã xem được dữ liệu đất đai của toàn thành phố. Quyền theo hành động không thay thế được giới hạn phạm vi.
3. **Kết xuất dữ liệu hàng loạt.** Dùng quyền đọc hợp pháp để lấy lượng lớn bản ghi. Đã ghi nhận mẫu hành vi bất thường kiểu này trong nhật ký: một tài khoản kết xuất 2.400 bản ghi trong một phiên làm việc.
4. **Chiếm tài khoản cán bộ.** Thử mật khẩu liên tiếp, thử một mật khẩu phổ biến trên nhiều tên đăng nhập, lừa lấy mã xác thực. Nhật ký cho thấy mẫu 5 lần đăng nhập sai liên tiếp từ một địa chỉ IP và đăng nhập ngoài giờ hành chính từ IP lạ. Cán bộ đăng nhập bằng mật khẩu cộng yếu tố thứ hai trên realm cán bộ của Keycloak, nên đường này luôn tồn tại; biện pháp chặn là hai yếu tố, giới hạn dải IP và cấu hình chống dò, xem mục 9.2.
5. **Giả mạo kết quả thanh toán.** Gửi webhook giả để đánh dấu đã thu tiền hoặc đã nộp cọc. Chống bằng xác thực chữ ký webhook và bằng nguyên tắc chỉ tin sau đối soát Kho bạc, xem [tích hợp](05-tich-hop.md).
6. **Đưa dữ liệu sai qua đầu nối nhập tay.** Văn bản ngăn chặn nguồn Toà án đang nhập tay; nhập sai hoặc không nhập là đường tấn công nghiệp vụ. Chống bằng nguyên tắc hai người xác nhận, xem [tích hợp](05-tich-hop.md) mục 5.12.
7. **Tấn công tầng hạ tầng.** Truy cập trực tiếp cơ sở dữ liệu, bản sao lưu, hoặc log chứa dữ liệu cá nhân.
8. **Tấn công ứng dụng web thông thường.** Chèn mã SQL, chèn mã kịch bản (XSS), tải lên tệp độc hại qua chức năng tải giấy tờ, giả mạo yêu cầu liên trang (CSRF), tấn công tải lên tệp nén và tệp PDF có nội dung thực thi.
9. **Rò rỉ cơ sở dữ liệu của Keycloak kéo theo rò rỉ tài khoản có quyền duyệt hồ sơ đất đai.** Theo bản chốt D-08 (ngày 10/12/2026, [kế hoạch thực thi](13-ke-hoach-thuc-thi.md) mục 13.2), cán bộ đăng nhập qua Keycloak tự host, nên mật khẩu đã băm và khoá yếu tố thứ hai của cán bộ nằm trong cơ sở dữ liệu của Keycloak, **không** nằm trong cơ sở dữ liệu nghiệp vụ của sàn (xem [phân quyền](06-phan-quyen.md) mục 5.1 và 5.4). Đường tấn công này không mất đi mà chuyển chỗ: nó gắn với cơ sở dữ liệu của Keycloak và mọi bản sao của nó.

   Một bản sao cơ sở dữ liệu của Keycloak bị lấy đi chứa mật khẩu đã băm của những người **có quyền duyệt hồ sơ, gỡ ngăn chặn và ra lệnh về tiền cọc**. Kẻ lấy được bản sao có thể thử mật khẩu ngoại tuyến không giới hạn số lần, không bị khoá tài khoản, và không để lại dấu vết trong nhật ký. Nếu bản sao chứa cả khoá yếu tố thứ hai dạng sinh mã theo thời gian thì yếu tố thứ hai cũng mất tác dụng. Vì vậy rò rỉ cơ sở dữ liệu của Keycloak phải xếp loại `critical` trong mọi trường hợp theo mục 9.10.

   Các đường dẫn tới bản sao phải tính vào đường tấn công này: bản sao lưu cơ sở dữ liệu của Keycloak, bản dữ liệu nạp cho môi trường kiểm thử, tệp xuất realm của Keycloak (tệp xuất realm có thể chứa thông tin đăng nhập của người dùng), tệp kết xuất của người quản trị cơ sở dữ liệu, và ảnh đĩa của máy chủ.

   Biện pháp giảm thiểu, bắt buộc có đủ:

   | Biện pháp | Tác dụng với đúng đường tấn công này |
   |---|---|
   | **Xác thực hai yếu tố bắt buộc** cho mọi tài khoản cán bộ | Mật khẩu đoán ra được một mình không đủ để đăng nhập. Đây là biện pháp quan trọng nhất. Thiết bị khoá vật lý giữ được tác dụng cả khi bản sao bị lộ, vì cơ sở dữ liệu chỉ giữ khoá công khai; xem `[CẦN CHỐT]` ở [phân quyền](06-phan-quyen.md) mục 5.9 |
   | **Giới hạn dải IP mạng cơ quan** cho cổng quản trị và cho realm cán bộ | Kẻ tấn công ở ngoài mạng cơ quan không dùng được thông tin đăng nhập đã đoán ra, dù đúng cả hai yếu tố |
   | **Thuật toán băm chậm có tham số chi phí** trong chính sách mật khẩu của realm cán bộ | Làm việc thử mật khẩu ngoại tuyến chậm. Thuật toán cụ thể là đề xuất ở [phân quyền](06-phan-quyen.md) mục 5.4. Hàm băm thông thường bị cấm |
   | **Cơ sở dữ liệu của Keycloak tách riêng**, trong vùng dữ liệu, tài khoản truy cập riêng, không service nghiệp vụ nào được cấp quyền | Bản sao cơ sở dữ liệu nghiệp vụ của sàn không còn chứa thông tin đăng nhập của cán bộ. Kẻ tấn công phải lấy được đúng cơ sở dữ liệu của Keycloak |
   | **Chính sách độ mạnh mật khẩu và chặn mật khẩu phổ biến** | Mật khẩu yếu bị đoán ra trước nhất; chặn ở lúc đặt mật khẩu là cách duy nhất có tác dụng ở đây |
   | **Giám sát đăng nhập bất thường** | Đăng nhập thành công từ địa chỉ IP chưa từng ghi nhận, ngoài giờ hành chính, từ thiết bị mới, hoặc bằng mã dự phòng đều phát sinh cảnh báo, từ sự kiện đăng nhập của Keycloak. Mục đích: phát hiện thông tin đăng nhập đã bị dùng, kể cả khi mọi lớp trên đã bị vượt qua |
   | **Mã hoá dữ liệu khi lưu và mã hoá bản sao lưu**, kể cả cơ sở dữ liệu của Keycloak; môi trường kiểm thử không dùng dữ liệu thật và không nạp tệp xuất realm của bản vận hành | Thu hẹp số bản sao có giá trị với kẻ tấn công. Lưu ý: mã hoá ổ đĩa **không** chống được truy cập hợp lệ vào cơ sở dữ liệu, xem `ADR-011` ở [kiến trúc](02-kien-truc.md) |
   | **Buộc đổi toàn bộ mật khẩu cán bộ và đăng ký lại yếu tố thứ hai khi có dấu hiệu rò rỉ** | Phải có sẵn chức năng trong `identity-service` buộc toàn bộ người dùng realm cán bộ đổi mật khẩu, xoá yếu tố thứ hai và thu hồi toàn bộ phiên trong một thao tác, không phải làm từng tài khoản. Đây là hạng mục phải lập trình, không phải quy trình giấy |


## 9.2. Xác thực và phiên

### Công dân: VNeID là cách đăng nhập duy nhất của bên dân

Công dân đăng nhập bằng tài khoản định danh điện tử VNeID. **Không thiết kế đăng ký tài khoản bằng email và mật khẩu. Không thiết kế luồng KYC riêng.** Danh tính lấy từ VNeID mức 2. Sàn chỉ có bước "hoàn thiện hồ sơ" gồm thông tin liên hệ và đồng ý xử lý dữ liệu.

Hệ quả bắt buộc trong code: không có bảng mật khẩu cho công dân, không có chức năng "quên mật khẩu", không có xác nhận email. Thiếu sót dữ liệu định danh được sửa trên ứng dụng VNeID, sàn không được phép sửa.

**Ứng dụng điện thoại** (task T4.C2, đề xuất của tài liệu, [API](04-api.md) `QT-VR7`): cùng một luồng VNeID qua Keycloak, không thêm cách đăng nhập nào. `redirect_uri` riêng của ứng dụng (mặc định `sangddcantho://dang-nhap/xu-ly`, `[CẦN CHỐT]` `CC-228`) là một phần tử của danh sách `CitizenLogin:AllowedRedirectUris`, so khớp tuyệt đối. `code_verifier` của PKCE giữ ở `identity-service`, nên ứng dụng khác chiếm lược đồ riêng cũng không tự đổi `code` lấy token được. Ứng dụng không lưu dữ liệu nghiệp vụ trên thiết bị ngoài token phiên trong kho khoá an toàn của hệ điều hành.

Người đại diện tổ chức cũng đăng nhập bằng VNeID; phần thông tin pháp nhân lấy từ `business_registry` khi đầu nối này hoạt động, hiện kiểm tra thủ công.

### Cán bộ: Keycloak tự host, hai yếu tố, và ký số khi quyết định

**Theo bản chốt** (D-08, chủ đầu tư chốt ngày 10/12/2026, [kế hoạch thực thi](13-ke-hoach-thuc-thi.md) mục 13.2 và 13.3): cán bộ **không** đăng nhập bằng VNeID; cán bộ đăng nhập cổng quản trị qua **Keycloak tự host**, realm riêng cho cán bộ, xác thực hai yếu tố bắt buộc, giới hạn dải IP. Quyết định này thay phần "mật khẩu lưu trong cơ sở dữ liệu của chính sàn" của quyết định ngày 09/12/2026. Thiết kế đầy đủ, ánh xạ vai trò sang Keycloak và chính sách tài khoản nằm ở [phân quyền](06-phan-quyen.md) mục 5. Chương này chỉ nêu phần bảo mật: biện pháp bắt buộc, và rủi ro còn lại.

Phía công dân, Keycloak chỉ là IdP môi giới sang VNeID ở realm công dân; mục "Công dân" ở trên giữ nguyên.

Biện pháp bắt buộc, không biện pháp nào được bỏ:

| Biện pháp | Nội dung |
|---|---|
| Xác thực hai yếu tố | Bắt buộc với **mọi** tài khoản cán bộ, không trừ tài khoản nào, trong luồng xác thực của realm cán bộ. **Mật khẩu không bao giờ là yếu tố duy nhất.** Keycloak không cấp token trước khi qua yếu tố thứ hai. `[CẦN CHỐT]` yếu tố thứ hai dùng gì, xem [phân quyền](06-phan-quyen.md) mục 5.9 |
| Nơi giữ thông tin đăng nhập | Mật khẩu đã băm, khoá yếu tố thứ hai, mã dự phòng nằm trong cơ sở dữ liệu riêng của Keycloak. **Cơ sở dữ liệu nghiệp vụ của sàn không giữ thông tin đăng nhập của cán bộ.** Không service nghiệp vụ nào đọc được cơ sở dữ liệu của Keycloak; chỉ `identity-service` gọi được API quản trị của Keycloak (`KC-04` ở [phân quyền](06-phan-quyen.md)) |
| Băm mật khẩu | Thuật toán băm chậm có tham số chi phí, đặt trong chính sách mật khẩu của realm cán bộ. Thuật toán cụ thể là đề xuất ở [phân quyền](06-phan-quyen.md) mục 5.4. Cấm hàm băm thông thường (SHA-256, SHA-512, MD5) kể cả khi băm nhiều lần |
| Không ai xem được mật khẩu | Không có đường nào trả về mật khẩu hay giá trị băm của nó, kể cả cho quản trị hệ thống, kể cả trong tệp kết xuất. Quản trị hệ thống chỉ yêu cầu đặt lại qua `identity-service`, không xem; mỗi lần đặt lại ghi nhật ký và thông báo cho chủ tài khoản |
| Tách người quản trị Keycloak khỏi vai trò của sàn | Người quản trị hạ tầng Keycloak đặt lại được mật khẩu và yếu tố thứ hai của mọi cán bộ, nên không được giữ `system_admin` hay vai trò nghiệp vụ nào, và mọi sự kiện quản trị của Keycloak phải chuyển vào nhật ký kiểm toán của sàn (`KC-05` ở [phân quyền](06-phan-quyen.md)) |
| Giới hạn dải IP nội bộ | Chỉ đăng nhập cổng quản trị được từ dải IP mạng cơ quan, kể cả các đường dẫn của realm cán bộ trên Keycloak; chặn ở cả lớp gateway và lớp ứng dụng, kiểm ở mọi yêu cầu chứ không chỉ lúc đăng nhập. Không dựa vào Keycloak để chặn IP. Xem mục 9.8 |
| Chống thử mật khẩu | Khoá tài khoản sau 5 lần sai liên tiếp (tính cả lần sai yếu tố thứ hai) bằng cấu hình chống dò của realm cán bộ, có kiểm thử chứng minh; giới hạn tần suất theo địa chỉ IP ở gateway trước Keycloak; thông điệp lỗi giống nhau cho sai tên đăng nhập và sai mật khẩu |
| Chính sách mật khẩu | Độ mạnh tối thiểu, chặn mật khẩu phổ biến, chặn mật khẩu chứa tên đăng nhập hoặc họ tên, buộc đổi lần đầu, đổi định kỳ, không dùng lại mật khẩu cũ. Kiểm ở phía máy chủ Keycloak. `[CẦN CHỐT]` giá trị cụ thể, xem [phân quyền](06-phan-quyen.md) mục 5.9 |
| Không có tài khoản mặc định | Không cài sẵn tài khoản nào có mật khẩu đã biết, kể cả tài khoản quản trị khởi tạo của Keycloak và tài khoản quản trị đầu tiên của sàn (`AC-069`) |
| Ký số khi duyệt hồ sơ | Dùng **chữ ký số cá nhân** của cán bộ, không dùng mật khẩu để xác nhận hành vi duyệt. Việc cán bộ đăng nhập qua Keycloak **không** làm giảm yêu cầu ký số: đăng nhập là để vào hệ thống, ký số là để chịu trách nhiệm về một quyết định hành chính |
| Duyệt trước khi kết xuất hàng loạt | Trên 500 bản ghi cần lãnh đạo đơn vị phê duyệt |
| Rà soát quyền định kỳ | Chu kỳ 6 tháng. Kỳ gần nhất 15/09/2026, kỳ tiếp theo 15/03/2027. Đợt rà soát phải đối chiếu danh sách tài khoản đang hoạt động với danh sách nhân sự thực tế, không chỉ rà soát vai trò, và đối chiếu vai trò trong Keycloak với bản gán vai trò trong sàn |
| Tài khoản có thời hạn | Tài khoản cán bộ có ngày hết hiệu lực và tự tạm ngưng nếu lãnh đạo đơn vị không gia hạn, xem `AC-070` ở [phân quyền](06-phan-quyen.md) |
| Giám sát đăng nhập | Các chỉ số đăng nhập cán bộ phải theo dõi liên tục, lấy từ sự kiện đăng nhập của Keycloak, xem [phi chức năng](10-phi-chuc-nang.md) mục 10.6 |

### Rủi ro còn lại của phương án Keycloak tự host cho cán bộ

Phần này viết thẳng, để hồ sơ của dự án có ghi nhận rằng rủi ro đã được nêu.

**Rủi ro 1 — rò rỉ cơ sở dữ liệu của Keycloak.** Cơ sở dữ liệu của Keycloak chứa mật khẩu đã băm của cán bộ có quyền duyệt hồ sơ đất đai. Một bản sao bị lấy đi cho phép thử mật khẩu ngoại tuyến không giới hạn. Chi tiết và biện pháp giảm thiểu ở đường tấn công số 9 mục 9.1. So với phương án lưu mật khẩu trong cơ sở dữ liệu nghiệp vụ: bản sao cơ sở dữ liệu nghiệp vụ không còn chứa thông tin đăng nhập, nhưng **mất biện pháp khoá phụ lưu ngoài cơ sở dữ liệu**, vì Keycloak không có cơ chế này sẵn và tài liệu không đề xuất tự viết phần mở rộng băm (xem [phân quyền](06-phan-quyen.md) mục 5.4). Rủi ro này **giảm được nhiều nhưng không hết**: xác thực hai yếu tố và giới hạn dải IP làm một mật khẩu bị lộ gần như vô dụng với người ngoài, nhưng không vô dụng với người đã ở trong mạng cơ quan.

**Rủi ro 2 — người quản trị Keycloak là một điểm đặc quyền mới.** Ai giữ quyền quản trị realm cán bộ thì đặt lại được mật khẩu, xoá được yếu tố thứ hai và gán được vai trò cho bất kỳ cán bộ nào. Biện pháp: `KC-02`, `KC-05` ở [phân quyền](06-phan-quyen.md) — gán vai trò và đặt lại yếu tố thứ hai chỉ đi qua `identity-service`, đối soát định kỳ, sự kiện quản trị của Keycloak vào nhật ký kiểm toán. Đây là biện pháp phát hiện, không phải chặn trước: người có quyền quản trị Keycloak vẫn làm được việc đó trước khi bị phát hiện.

**Rủi ro 3 — thu hồi quyền phụ thuộc quy trình hành chính, không tự động theo nhân sự.** Keycloak không thay đổi điều này, vì tài khoản trong realm cán bộ vẫn do sàn tạo. Hệ thống không tự biết một cán bộ đã chuyển công tác hay nghỉ việc. Tài khoản chỉ mất quyền khi có người được thông báo và thực hiện việc khoá. Trong khoảng thời gian từ lúc một cán bộ thực tế không còn thẩm quyền đến lúc tài khoản bị khoá, tài khoản đó vẫn duyệt được hồ sơ nếu truy cập từ mạng cơ quan, và mọi quyết định ký trong khoảng đó là quyết định hành chính có hiệu lực về mặt hệ thống.

Đề xuất của tài liệu: nếu cơ quan có thư mục người dùng, liên kết realm cán bộ của Keycloak với thư mục đó thì khoảng trống này gần như biến mất — bộ phận tổ chức nhân sự vô hiệu tài khoản ở thư mục là cán bộ mất quyền đăng nhập ngay. Việc này là cấu hình Keycloak, không sửa service nào ([phân quyền](06-phan-quyen.md) mục 5.3).

Biện pháp bù đã đưa vào thiết kế (`AC-070`, `AC-071`, `AC-068` ở [phân quyền](06-phan-quyen.md)) làm giảm khoảng trống nhưng không xoá được, vì tất cả đều là phát hiện sau chứ không phải chặn trước.

**Rủi ro 4 — Keycloak là điểm phụ thuộc chung của việc đăng nhập.** Keycloak ngừng thì cán bộ không đăng nhập được, và công dân cũng không đăng nhập được vì realm công dân môi giới sang VNeID qua cùng Keycloak. Tài liệu không đề xuất đường đăng nhập dự phòng bằng mật khẩu trong cơ sở dữ liệu nghiệp vụ. `[CẦN CHỐT]` mức sẵn sàng của Keycloak và quy trình khi Keycloak ngừng, xem [phân quyền](06-phan-quyen.md) mục 5.9.

**Rủi ro 5 — Keycloak là phần mềm phải vận hành và vá.** Giữ thông tin đăng nhập nghĩa là phải vận hành đủ: cập nhật bản vá bảo mật của Keycloak, quay vòng khoá ký token của từng realm, nâng tham số băm khi khuyến nghị thay đổi, xử lý yêu cầu đặt lại mật khẩu, xử lý trường hợp mất thiết bị chứa yếu tố thứ hai. Đây là chi phí vận hành thường xuyên, không phải chi phí một lần, và phải tính vào kế hoạch vận hành.

**Rủi ro 6 — nhân thân VNeID nằm trong cơ sở dữ liệu của Keycloak.** Realm công dân môi giới sang VNeID nên Keycloak tạo bản ghi người dùng môi giới và lưu các thuộc tính ánh xạ từ VNeID (họ tên, `vneid_subject_id`, và số định danh nếu cấu hình ánh xạ) **dạng rõ** trong cơ sở dữ liệu của Keycloak, ngoài lớp mã hoá cột của `identity.citizen` (mục 9.4 "Trường cần mã hoá khi lưu"). Một bản sao cơ sở dữ liệu Keycloak bị lấy đi làm lộ danh tính công dân dù cơ sở dữ liệu nghiệp vụ không lộ. Đề xuất của tài liệu (task T2.C2, từ báo cáo T2.1): chỉ ánh xạ `vneid_subject_id` và mức định danh vào Keycloak, không ánh xạ số định danh và ngày sinh (identity-service lấy từ token VNeID trong luồng callback rồi mã hoá vào `citizen`); mã hoá ổ lưu trữ của cơ sở dữ liệu Keycloak; quyền đọc cơ sở dữ liệu Keycloak tách như cơ sở dữ liệu nghiệp vụ. Phương án chọn: `[CẦN CHỐT]` `CC-156`, bộ phận an toàn thông tin của Sở Nông nghiệp và Môi trường trả lời.

### Thời hạn phiên

Giá trị đề xuất theo thông lệ hệ thống dịch vụ công, cần xác nhận:

| Đối tượng | Hết hạn do không hoạt động | Hết hạn tuyệt đối | Ghi chú |
|---|---|---|---|
| Công dân, cổng công dân | 30 phút | 12 giờ | Cảnh báo trước 2 phút, cho gia hạn mà không mất dữ liệu đang nhập |
| Cán bộ, cổng quản trị | 15 phút | 8 giờ (một ngày làm việc) | Dữ liệu biểu mẫu đang nhập được lưu nháp trước khi khoá màn hình |
| Phiên cho thao tác ký số | Không áp dụng | Mỗi lần ký là một lần xác nhận riêng | Không "ký một lần cho nhiều hồ sơ" trừ khi có quyết định riêng |

`[CẦN CHỐT]` Thời hạn phiên cụ thể và chính sách "ký một lần cho nhiều hồ sơ" (ký lô). Ai trả lời: Sở Nông nghiệp và Môi trường cùng Văn phòng Đăng ký đất đai. Nếu cho phép ký lô, phải định rõ số hồ sơ tối đa mỗi lần ký và cách thể hiện trong nhật ký để không mất khả năng truy trách nhiệm từng hồ sơ.

Quy tắc kỹ thuật với phiên: token phiên lưu trong cookie `HttpOnly`, `Secure`, `SameSite=Lax`; không lưu token trong `localStorage`. Đề xuất của tài liệu: token do Keycloak cấp được giữ ở phía máy chủ của ứng dụng web, trình duyệt chỉ cầm cookie phiên. Thời hạn phiên ở bảng trên đặt đồng thời ở cấu hình phiên của realm tương ứng trên Keycloak và ở `officer_session`, hai nơi phải bằng nhau. Mọi thay đổi quyền của một tài khoản làm vô hiệu phiên đang mở của tài khoản đó, ở cả sàn và Keycloak (`KC-03` ở [phân quyền](06-phan-quyen.md)). Đăng xuất thu hồi token ở phía máy chủ và kết thúc phiên Keycloak, không chỉ xoá cookie.

### Quản lý thiết bị

Với tài khoản cán bộ: ghi nhận thiết bị và địa chỉ IP của mỗi phiên; cán bộ xem được danh sách phiên đang mở của mình và đăng xuất từ xa; quản trị hệ thống xem được và đóng được phiên của tài khoản khác (hành vi này ghi nhật ký kiểm toán).

Phát hiện bất thường, dựa trên đúng ba mẫu đã có trong thiết kế nhật ký:
- 5 lần đăng nhập sai liên tiếp: **tự động khoá tài khoản** bằng cấu hình chống dò của realm cán bộ, cảnh báo quản trị hệ thống. Mở khoá là thao tác của quản trị hệ thống qua `identity-service` và ghi nhật ký.
- Đăng nhập ngoài giờ hành chính từ địa chỉ IP chưa từng ghi nhận: không khoá, nhưng gắn trạng thái "cần xem xét" trên bản ghi nhật ký và gửi cảnh báo.
- Kết xuất hàng loạt bất thường: cảnh báo, và áp quy tắc duyệt trên 500 bản ghi.

`[CẦN CHỐT]` Giờ hành chính dùng để nhận diện "đăng nhập ngoài giờ" là khoảng nào, và có tính ngày nghỉ, ngày lễ không? Ai trả lời: Sở Nông nghiệp và Môi trường. Cần giá trị cụ thể vì đây là tham số của quy tắc cảnh báo.

## 9.3. Ký số

### Những bước bắt buộc ký số

| Hành vi | Người ký | Loại chứng thư |
|---|---|---|
| Tiếp nhận hồ sơ (bước 2) | Cán bộ tiếp nhận cấp xã | Chứng thư số cá nhân của cán bộ |
| Kết luận xác thực pháp lý: duyệt, từ chối, yêu cầu bổ sung (bước 3) | Cán bộ xác thực chi nhánh Văn phòng Đăng ký đất đai | Chứng thư số cá nhân |
| Duyệt cấp hai với giao dịch trên 10 tỷ đồng | Lãnh đạo đơn vị | Chứng thư số cá nhân |
| Phê duyệt kết xuất trên 500 bản ghi | Lãnh đạo đơn vị | Chứng thư số cá nhân |
| Quyết định xử lý bản ghi trong hàng đợi lỗi đồng bộ | Cán bộ xác thực, hoặc lãnh đạo nếu được chuyển lên | Chứng thư số cá nhân |
| Xác nhận gỡ ngăn chặn khi văn bản hết hiệu lực | Cán bộ xác thực | Chứng thư số cá nhân |
| Xác nhận văn bản ngăn chặn nhập tay (người thứ hai) | Cán bộ xác thực khác người nhập | Chứng thư số cá nhân |
| Đề nghị giải ngân hoặc hoàn trả tiền cọc gửi Kho bạc | Lãnh đạo đơn vị | `[CẦN CHỐT]` chứng thư cá nhân hay chứng thư của tổ chức (Văn phòng Đăng ký đất đai)? Ai trả lời: Kho bạc Nhà nước TP Cần Thơ |
| Văn bản điện tử gửi ra ngoài: thông báo từ chối hồ sơ, Giấy chứng nhận mới | `[CẦN CHỐT]` người ký và loại chứng thư theo quy định về văn bản điện tử | Ai trả lời: Văn phòng Đăng ký đất đai |

Công dân không bị buộc ký số trong luồng thường. Hồ sơ đã nộp được xác thực bằng phiên VNeID mức 2. Tổ chức có thể cần chứng thư số của tổ chức ở một số hồ sơ — màn hình Hoàn thiện hồ sơ đã có trạng thái "cần chữ ký số cá nhân — chưa có", nên phải chốt trường hợp nào bắt buộc.

`[CẦN CHỐT]` Trường hợp nào công dân hoặc tổ chức bắt buộc ký số (so với xác thực bằng VNeID)? Ai trả lời: Sở Nông nghiệp và Môi trường cùng Sở Tư pháp. Việc bắt buộc ký số với công dân sẽ loại một phần người dân khỏi dịch vụ trực tuyến vì không có chứng thư, nên phải cân nhắc.

### Chứng thư dùng của ai

Chứng thư số công vụ hoặc chứng thư số công cộng do tổ chức cung cấp dịch vụ chứng thực chữ ký số được cấp phép phát hành. Hệ thống không tự sinh khoá cho cán bộ và không giữ khoá riêng của cán bộ. Ký thực hiện ở phía người ký (USB token, SIM ký số, hoặc ký số từ xa), hệ thống chỉ nhận lại giá trị chữ ký.

**Đề xuất mặc định đang áp** (task T2.C11, `CC-169`, `CC-176`, `CC-189` còn mở): ký số từ xa qua nhà cung cấp, mỗi lần ký người ký xác nhận trên ứng dụng ký số của mình; sàn tạo yêu cầu ký với mã băm của đối tượng được ký (mục 9.4a) và nhận lại `signature_id` ([API](04-api.md) mục 3.6a). Chứng thư của cán bộ do quản trị hệ thống khai cho từng tài khoản, có nhật ký kiểm toán ([mô hình dữ liệu](03-mo-hinh-du-lieu.md) mục 6.4b); chứng thư của công dân đối chiếu bằng số định danh ([API](04-api.md) `QT-SIG6`). Từ task T2.C12 (đề xuất của tài liệu, từ báo cáo V2 lần 3 ghi nhận G-SEC1, `CC-189` vẫn mở): chữ ký của công dân **bị từ chối** khi chứng thư đang gắn cho một cán bộ (`signer_mismatch`), hoặc khi chứng thư không mang số định danh nhận ra được (`signer_identity_unverifiable`); trước đó nhánh không mang số định danh không kiểm gắn, nên công dân nộp được hồ sơ bằng chữ ký của cán bộ. Tham số `Signatures:CitizenCertificateIdentity` (mặc định `required`, chỉ đổi sang `when_present` khi chủ đầu tư chốt `CC-189` theo hướng đó) chỉ quyết định nhánh chứng thư không mang số định danh; nó không tắt được kiểm chữ ký, kiểm chuỗi, thu hồi, mã băm hay bước loại chứng thư của cán bộ. USB token và SIM ký số là hướng sau, chưa làm, không bỏ.

`[CẦN CHỐT]` Cán bộ dùng chứng thư số công vụ (Ban Cơ yếu Chính phủ) hay chứng thư công cộng, và hiện bao nhiêu trong 47 cán bộ nội bộ đã có chứng thư? Ai trả lời: Sở Nông nghiệp và Môi trường. Nếu chưa phủ hết, kế hoạch triển khai phải có hạng mục cấp chứng thư trước khi bật yêu cầu ký số, xem [kế hoạch](11-ke-hoach.md).

### Lưu chữ ký để sau này kiểm tra được

Vấn đề thực tế: chứng thư số có thời hạn. Một hồ sơ ký năm 2027 vẫn phải kiểm tra được chữ ký năm 2040, khi chứng thư đã hết hạn từ lâu. Thiết kế đã gặp đúng tình huống này ở phía công dân: một giấy tờ bị yêu cầu nộp lại vì chữ ký số trên đó đã hết hiệu lực.

Nguyên tắc lưu trữ, bắt buộc:

1. Lưu chữ ký ở **định dạng có giá trị lâu dài**: đóng gói kèm chuỗi chứng thư đầy đủ, dấu thời gian (timestamp) từ tổ chức cấp dấu thời gian được tin cậy, và bằng chứng về tình trạng thu hồi tại thời điểm ký (OCSP response hoặc CRL đã lấy lúc ký). Không chỉ lưu giá trị chữ ký.
2. Lưu kèm **dữ liệu đã ký nguyên bản** (bản được băm), không chỉ lưu bản hiển thị. Nếu dữ liệu đã ký là bản ghi quyết định, lưu bản tuần tự hoá chuẩn (canonical form) của bản ghi đó cùng mô tả cách tuần tự hoá, để sau này băm lại ra đúng giá trị cũ.
3. Ghi kết quả kiểm tra tại thời điểm ký thành bản ghi bất biến. Lược đồ chuẩn không có bảng riêng cho việc này: với giấy tờ kèm theo, kết quả kiểm tra lưu ở `case_document.signature_status` cùng các khoá trong `case_document.signature_info` (thời điểm kiểm, kết luận hợp lệ, số hiệu chứng thư, ngày hết hạn chứng thư, thời điểm dấu thời gian); với quyết định của cán bộ, lưu ở `case_state_history.signature_id` và `case_state_history.signed_document_key`. Kiểm tra lại về sau dựa vào dấu thời gian: **chữ ký hợp lệ tại thời điểm ký thì vẫn hợp lệ về sau**, dù chứng thư đã hết hạn.
4. Khi chứng thư của một cán bộ hết hạn hoặc bị thu hồi: các chữ ký đã tạo trước đó **giữ nguyên hiệu lực**; không ký mới được cho đến khi có chứng thư mới. Hệ thống theo dõi ngày hết hạn chứng thư của từng cán bộ và cảnh báo trước `[CẦN CHỐT: bao nhiêu ngày?]`, để tránh tình trạng một chi nhánh mất khả năng duyệt hồ sơ vì chứng thư hết hạn trong khi thời hạn 3 ngày làm việc vẫn đang đếm.
5. Khi chứng thư bị **thu hồi vì lý do khoá bị tiết lộ**: các chữ ký tạo sau thời điểm thu hồi mất giá trị. Hệ thống phải truy được danh sách hồ sơ đã ký bằng chứng thư đó trong khoảng thời gian liên quan, để cơ quan rà soát lại. Đây là lý do phải lưu số hiệu chứng thư (`officer.signing_certificate_serial`) trên từng bản ghi chữ ký.
6. Với giấy tờ công dân tải lên có chữ ký số: kiểm tra chữ ký ngay khi nhận, lưu kết quả kiểm tra, và nêu rõ lý do khi từ chối (như thiết kế đang làm: "chữ ký số đã hết hiệu lực nên cơ quan không thể dùng để đối chiếu", kèm hướng dẫn xin bản mới và thời hạn phản hồi).

## 9.4. Bảo vệ dữ liệu cá nhân theo Nghị định 13/2023/NĐ-CP

### Cơ sở pháp lý của việc xử lý

Hệ thống xử lý dữ liệu cá nhân trên hai cơ sở khác nhau, phải phân biệt rõ trong code vì quyền của chủ thể dữ liệu khác nhau theo cơ sở:

| Nhóm mục đích | Cơ sở xử lý | Rút đồng ý được không |
|---|---|---|
| Thực hiện thủ tục hành chính về đất đai: tiếp nhận hồ sơ, xác thực pháp lý, công bố tin theo quy định, thu nghĩa vụ tài chính, đăng bộ, lưu trữ hồ sơ | Thực hiện nhiệm vụ của cơ quan nhà nước theo quy định pháp luật về đất đai | Không. Việc xử lý không dựa trên sự đồng ý |
| Nhận thông báo về hồ sơ của chính mình qua kênh tự chọn (SMS, Zalo, email) | Sự đồng ý của chủ thể dữ liệu | Có, nhưng khi rút thì công dân chỉ nhận thông báo trên hệ thống |
| Nhận tin về chính sách, quy hoạch, biến động giá đất; theo dõi tin rao bán | Sự đồng ý của chủ thể dữ liệu | Có |
| Thống kê, báo cáo tổng hợp | Nhiệm vụ của cơ quan nhà nước, và chỉ trên dữ liệu đã tổng hợp hoặc khử nhận dạng | Không áp dụng |

### Ghi nhận đồng ý theo mục đích

Đồng ý ghi nhận **theo từng mục đích**, không phải một ô "tôi đồng ý tất cả". Mỗi bản ghi đồng ý lưu: chủ thể dữ liệu, mục đích (enum `consent_purpose`), trạng thái (`granted` / `withdrawn`), thời điểm, phiên bản văn bản thông báo xử lý dữ liệu mà người đó đã đọc, và kênh thực hiện. Bản ghi đồng ý **chỉ thêm, không sửa**: rút đồng ý tạo bản ghi mới, không cập nhật bản ghi cũ, để sau này còn chứng minh được tình trạng đồng ý ở một thời điểm bất kỳ.

Văn bản thông báo xử lý dữ liệu cá nhân lưu theo phiên bản (hiện là v1.0, áp dụng từ 01/01/2026). Khi sửa đổi, thông báo trước ít nhất 15 ngày qua kênh người dùng đã đăng ký, và không áp dụng hồi tố với hồ sơ đã nộp.

### Bốn quyền của chủ thể dữ liệu

Màn hình Tài khoản, mục "Dữ liệu của tôi" hiện thực hoá bốn quyền:

| Quyền | Chức năng trên giao diện | Yêu cầu kỹ thuật |
|---|---|---|
| Xem dữ liệu đang lưu | "Xem dữ liệu đang lưu" — danh sách đầy đủ thông tin sàn đang giữ và mục đích sử dụng từng nhóm | Danh sách sinh từ danh mục trường có gắn mục đích, không viết cứng trong giao diện. Mọi trường dữ liệu cá nhân trong hệ thống phải khai báo mục đích; trường không có mục đích thì không được thu thập |
| Kết xuất dữ liệu | "Tải bản sao dữ liệu" — kết xuất toàn bộ dữ liệu dưới dạng tệp đọc được | Tệp định dạng mở (JSON kèm bản PDF dễ đọc). Yêu cầu kết xuất tạo một tác vụ, không xử lý ngay trong yêu cầu HTTP. Tệp có thời hạn tải, mã hoá khi lưu tạm, và tự xoá sau `[CẦN CHỐT: bao nhiêu ngày?]` |
| Rút lại sự đồng ý | "Quản lý đồng ý" — dừng xử lý dữ liệu cho mục đích không bắt buộc | Rút đồng ý chỉ áp dụng cho mục đích dựa trên sự đồng ý. Sau khi rút, hệ thống dừng đúng mục đích đó, không dừng việc xử lý hồ sơ |
| Yêu cầu xoá | "Gửi yêu cầu" — xoá thông tin không thuộc diện phải lưu trữ theo luật | Tạo yêu cầu có quy trình xử lý và thời hạn trả lời, không xoá ngay. Kết quả trả lời bằng văn bản nêu phần nào xoá được, phần nào không và căn cứ |

### Thời hạn trả lời là thời hạn luật định, không phải tham số cấu hình

**Khoản 5 Điều 16 Nghị định 13/2023/NĐ-CP đặt thời hạn 72 giờ** kể từ khi nhận yêu cầu của chủ thể dữ liệu cho việc xoá dữ liệu cá nhân. **Khoản 6 Điều 9** đặt cùng mốc 72 giờ cho việc hạn chế xử lý dữ liệu.

Hệ quả khi lập trình, và đây là điểm dễ làm sai:

- 72 giờ là **giờ liên tục, không phải ngày làm việc**. Yêu cầu nhận chiều thứ Sáu hết hạn trong cuối tuần. Đồng hồ đếm thời hạn của loại yêu cầu này **không dùng chung** với đồng hồ đếm SLA hồ sơ giao dịch, vì đồng hồ kia tính theo ngày làm việc và có tạm dừng — xem [nghiệp vụ](01-nghiep-vu.md).
- Mốc này **không được đưa vào bảng tham số nghiệp vụ cho người dùng sửa**. Chỉ mốc nhắc trước hạn là tham số. Một cấu hình cho phép cán bộ nới thời hạn luật định là một lỗi tuân thủ, không phải một tính năng linh hoạt.
- Hệ thống phải cảnh báo và leo thang **trước** mốc 72 giờ, vì quá hạn là vi phạm chứ không phải chậm trễ hành chính.

### Ngoại lệ lưu trữ nhà nước

**Khoản 2 Điều 16 Nghị định 13/2023/NĐ-CP nêu các trường hợp yêu cầu xoá không được thực hiện, trong đó có việc xử lý dữ liệu theo quy định của pháp luật.** Hồ sơ giao dịch đã nộp thuộc diện cơ quan có nghĩa vụ lưu trữ theo quy định lưu trữ nhà nước, nên không xoá được kể cả khi công dân rút lại sự đồng ý. Việc rút lại chỉ áp dụng cho các mục đích không bắt buộc như nhận tin về chính sách, quy hoạch.

Giao diện phải nêu rõ điều này **trước khi** công dân gửi yêu cầu xoá, không nêu sau khi từ chối. Thiết kế hiện tại đã làm đúng: ghi chú giải thích đặt ngay dưới bốn quyền.

Hệ quả kỹ thuật: xoá dữ liệu cá nhân phải xoá **chọn lọc theo trường và theo mục đích**, không xoá theo người. Những trường thuộc hồ sơ đã nộp giữ nguyên; những trường chỉ phục vụ mục đích đã rút (số điện thoại dùng cho tin chính sách, danh sách tin đã lưu) thì xoá được. Thiết kế dữ liệu phải tách hai nhóm này từ đầu — xem [mô hình dữ liệu](03-mo-hinh-du-lieu.md).

### Trường cần mã hoá khi lưu

Mã hoá ở tầng lưu trữ (mã hoá toàn bộ ổ đĩa và toàn bộ cơ sở dữ liệu) là mức nền, áp dụng cho tất cả. Ngoài mức nền, những trường sau mã hoá ở tầng ứng dụng, khoá quản lý trong hệ thống quản lý khoá, tách khỏi cơ sở dữ liệu:

| Trường | Lý do | Ghi chú |
|---|---|---|
| `citizen.national_id_enc` (số định danh cá nhân) | Dữ liệu định danh nhạy cảm nhất, là chìa khoá liên kết mọi hệ thống khác | Lưu thêm `citizen.national_id_hash` (băm có muối cố định theo hệ thống) để tra cứu và kiểm trùng mà không giải mã, và `citizen.national_id_masked` để hiển thị |
| `citizen.date_of_birth_enc` | Kết hợp với họ tên đủ để nhận dạng | |
| `citizen.phone_enc`, `citizen.email_enc` | Dùng cho tấn công lừa đảo nhắm mục tiêu | Số điện thoại người gửi tố cáo lưu riêng ở `complaint.reporter_phone_enc` |
| Nơi thường trú | Nơi thường trú | Lược đồ chuẩn chỉ lưu `citizen.residence_admin_unit_code` ở mức phường, xã; không lưu địa chỉ chi tiết của công dân. Địa chỉ chi tiết của thửa đất ở `land_parcel.address_text` không phải dữ liệu cá nhân của công dân |
| Nội dung tệp giấy tờ công dân tải lên | Chứa ảnh giấy tờ, thông tin hộ tịch | Lưu ở hệ thống lưu trữ đối tượng, mã hoá từng đối tượng, truy cập qua liên kết có thời hạn ngắn và kiểm quyền từng lần |
| Dữ liệu uỷ quyền (quan hệ, nội dung uỷ quyền) | Suy ra quan hệ gia đình | |

Không mã hoá ở tầng ứng dụng: số thửa, số tờ bản đồ, diện tích, loại đất, giá công bố — đây là dữ liệu được phép công khai một phần và cần truy vấn, lọc, tính toán.

`[CẦN CHỐT]` Dùng hệ thống quản lý khoá nào (HSM phần cứng, dịch vụ quản lý khoá của hạ tầng thành phố, hay giải pháp mềm), và chu kỳ xoay khoá là bao lâu? Ai trả lời: đơn vị quản lý hạ tầng của Sở Nông nghiệp và Môi trường. Quyết định này ảnh hưởng thiết kế tầng truy cập dữ liệu nên phải chốt sớm.

**Muối bí mật của băm số định danh là bí mật dùng chung giữa ba service** (task T1.C5, từ báo cáo T1.7). Cột `*_hash` theo `ADR-011` băm số định danh kèm một muối bí mật (`pepper`), nạp vào service qua biến môi trường `GDDD_NATIONAL_ID_PEPPER`. `identity-service` (công dân VNeID), `land-parcel-service` (chủ sử dụng trên bản sao) và `integration-gateway` (chủ sử dụng đọc từ iLIS, sự kiện ilis.parcel_snapshot_synced) phải dùng **cùng một giá trị**, nếu không thì không so khớp được chủ sử dụng với công dân. Hệ quả: lộ muối ở một service là lộ cả ba; giá trị không nằm trong mã nguồn, ảnh container hay tệp cấu hình trong kho (mục 9.12); mỗi bản triển khai tỉnh một giá trị. `[CẦN CHỐT]` nguồn bí mật (hệ quản lý khoá nào, cấp cho ba service bằng cách nào) và có xoay vòng không, nạp lại cột `*_hash` thế nào khi đổi. Đề xuất của tài liệu cho tới khi có trả lời: nạp từ Secret của Kubernetes do đơn vị vận hành giữ, không xoay vòng định kỳ, chỉ đổi khi lộ kèm kế hoạch nạp lại. Ai trả lời: đơn vị quản trị hạ tầng của Sở Nông nghiệp và Môi trường cùng người phụ trách bảo vệ dữ liệu cá nhân ([việc cần chốt](12-viec-can-chot.md) `CC-123`).

### Quy tắc che dữ liệu khi hiển thị

Nguyên tắc: hiển thị đủ để người có thẩm quyền xác nhận đúng người, không đủ để ghi lại toàn bộ.

| Trường | Cách che | Ví dụ |
|---|---|---|
| Số định danh cá nhân | Hiện 4 chữ số đầu và 3 chữ số cuối, phần giữa thay bằng dấu | `0920•••••417` |
| Ngày sinh | Chỉ hiện năm | `••/••/1985` |
| Số điện thoại | Hiện 4 số cuối | `•••• 123 321` |
| Email | Hiện 2 ký tự đầu phần tên và toàn bộ miền | `ng••••••a@email.com` |
| Số tài khoản | Hiện 4 ký tự đầu và 4 ký tự cuối | `7111.0000.xxxx` |
| Địa chỉ thường trú | Hiện đến mức phường, xã | `Phường Tân An, TP. Cần Thơ` |

Quy tắc áp dụng:
- Công dân xem dữ liệu của **chính mình** cũng thấy bản đã che, trừ khi chủ động bấm hiện (hành vi này ghi nhật ký). Lý do: màn hình công dân có thể bị chụp hoặc xem qua vai.
- Cán bộ thấy bản đã che theo mặc định; hiện đầy đủ là thao tác riêng, ghi nhật ký kèm mã hồ sơ liên quan, và chỉ được phép trong phạm vi địa bàn của mình.
- Vai trò cán bộ thống kê **không xem được thông tin cá nhân chủ sử dụng** trong bất kỳ trường hợp nào, kể cả bản đã che.
- Che dữ liệu thực hiện ở **tầng máy chủ**, không ở tầng giao diện. API không trả về giá trị đầy đủ rồi để giao diện che: ai gọi API trực tiếp cũng chỉ nhận bản đã che, trừ khi có quyền và gọi đúng endpoint hiện đầy đủ.
- Kết xuất báo cáo áp dụng cùng quy tắc che. Báo cáo tổng hợp không chứa dữ liệu cá nhân.

**Một mẫu che số định danh cho mọi nơi** (đề xuất của tài liệu, task T4.C0, từ báo cáo V3 lần 2 ghi nhận G-14). Mẫu che số định danh là **một** mẫu duy nhất: giữ 4 chữ số đầu và 3 chữ số cuối, mỗi chữ số ở giữa thay bằng đúng một ký tự `•` (U+2022), không chèn khoảng trắng hay dấu chấm, độ dài bằng độ dài số gốc (số 12 chữ số cho `0920•••••417`); số không quá 7 chữ số thì che toàn bộ. Mã số thuế tổ chức che cùng cách (4 đầu, 3 cuối). Mẫu áp cho:

- mọi cột `*_masked` của số định danh trong mọi service (`citizen.national_id_masked`, `parcel_owner.national_id_masked`, `case_party.national_id_masked`, và các cột cùng loại);
- `owner_ref_masked` trong sự kiện `ilis.parcel_snapshot_synced` do `integration-gateway` dựng;
- nội dung chuyển khoản `transfer_memo` của **mọi** đơn nộp tiền, cả `online_gateway`, `bank_transfer` và `counter` ([API](04-api.md) `QT-F3`): phần số định danh trong nội dung chuyển khoản là đúng chuỗi `national_id_masked` của bên nộp, không che lại theo cách khác;
- tệp kết xuất và nội dung thông báo.

**Hàm che dùng chung** (task T4.C2 phần E, từ báo cáo T4.11; đề xuất của tài liệu): mẫu trên hiện thực **một lần cho mỗi ngôn ngữ** trong thư viện dùng chung, không chép ở từng service: `libs/go` xuất `MaskNationalID` (dùng cho `integration-gateway`, `notification-service`), `libs/dotnet` xuất lớp `Masking` (thay hai bản riêng hiện có ở `services/identity/src/Identity.Domain/Rules.cs` và `services/transaction/src/Transaction.Domain/Masking.cs`). Hai thư viện đọc số chữ số đầu, cuối từ cùng một tham số cấu hình và có kiểm thử cùng một bộ ví dụ. Dựng hai hàm là việc của `platform-infra` (`libs/`); các service chuyển sang dùng thư viện ở task của từng service.

Không service nào tự đặt mẫu riêng (dấu `*`, `x`, số ký tự che khác số chữ số bị che). Số chữ số đầu, cuối là **một** tham số cấu hình dùng chung (chờ câu hỏi dưới đây), không viết cứng ở từng service. Ký tự `•` trong nội dung chuyển khoản qua ngân hàng, Kho bạc: `[CẦN CHỐT]` `CC-222`; chưa có trả lời thì giữ `•`.

`[CẦN CHỐT]` Mẫu che số định danh cá nhân: thiết kế hiện dùng `0920•••••417` (4 đầu, 3 cuối). Mẫu này có phù hợp quy định về che dữ liệu của cơ quan quản lý không, hay phải giảm số chữ số hiển thị? Ai trả lời: Sở Nông nghiệp và Môi trường, tham vấn cơ quan quản lý dữ liệu dân cư. Giá trị này là tham số cấu hình, không viết cứng.

### Quy tắc ghi log

**Log không được chứa dữ liệu cá nhân nguyên bản.** Đây là điều cấm cứng, áp dụng cho mọi loại log: log ứng dụng, log truy cập, log gọi API đối tác, log lỗi, dấu vết theo dõi (trace), chỉ số (metric).

| Được ghi | Không được ghi |
|---|---|
| Mã người dùng nội bộ (`officer.id` hoặc `citizen.id` dạng UUID) | Họ tên, số định danh cá nhân, ngày sinh, địa chỉ |
| Mã hồ sơ, mã thửa đất | Nội dung giấy tờ, nội dung tệp tải lên |
| Mã lỗi, loại lỗi | Thân thông điệp (request/response body) gọi sang `vneid` hoặc `ilis` |
| Địa chỉ IP, mã phiên | Token, mật khẩu, OTP, khoá API, chuỗi uỷ quyền |
| Số bản ghi xử lý, thời gian xử lý | Số tiền gắn với người cụ thể, trong log kỹ thuật |

Yêu cầu kỹ thuật:
- Bộ lọc tự động loại trường nhạy cảm trước khi ghi (allowlist theo tên trường, không blocklist — trường mới xuất hiện bị loại theo mặc định).
- `integration_call_log` ghi siêu dữ liệu lời gọi (đầu nối, endpoint, mã trạng thái, độ trễ, mã tương quan) và **không** ghi thân thông điệp. Khi cần gỡ lỗi nội dung, bật ghi tạm có thời hạn, có người phê duyệt, dữ liệu ghi riêng với thời hạn lưu ngắn, và việc bật này ghi nhật ký kiểm toán.
- Thông báo lỗi trả về cho người dùng không chứa chi tiết kỹ thuật, tên bảng, câu truy vấn hay đường dẫn tệp.
- Nhật ký kiểm toán là ngoại lệ có kiểm soát: nó được ghi mã đối tượng nghiệp vụ nhưng vẫn không ghi dữ liệu cá nhân nguyên bản, chỉ ghi tham chiếu. Xem mục 9.5.

## 9.4a. Dạng chuẩn của dữ liệu ký số khi thao tác qua API

**Đề xuất của tài liệu** (task T2.C3, từ báo cáo T2.7b mã `T2.7b-SIGNED-DIGEST`), chưa phải bản chốt; áp chung cho mọi thao tác có khối `signature` trong thân yêu cầu (duyệt, từ chối, sửa dữ liệu pháp lý, gỡ và xác nhận văn bản ngăn chặn, quyết định hàng đợi lỗi đồng bộ, phê duyệt kết xuất). Hình thức ký còn `[CẦN CHỐT]` `CC-169`; quy tắc dưới đây đúng cho cả ký bằng USB token và ký từ xa vì chỉ quy định **cái gì được băm**.

| Phần | Quy tắc |
|---|---|
| Đối tượng được ký | Một đối tượng JSON gồm đúng các khoá `action_code` (mã thao tác, ví dụ `case.reject`), `target_type`, `target_id`, `target_version` (giá trị `If-Match` dạng **chuỗi** số thập phân: bỏ tiền tố `W/` nếu có và bỏ cặp nháy kép, ví dụ header `If-Match: "3"` cho `"target_version": "3"`; `null` khi thao tác không dùng khoá lạc quan. Kiểu chuỗi chốt ở task T2.C5, đề xuất của tài liệu, để client và service không lệch giữa số và chuỗi trong JCS) và `body` (thân yêu cầu **bỏ khối `signature`**). Không có thời điểm: thời điểm ký do TSA chứng nhận (mục 9.3, [tích hợp](05-tich-hop.md) mục 5.17). |
| `target_type` theo thao tác (đề xuất của tài liệu, task T3.C2) | Đối tượng được ký là thực thể mà thao tác đổi trạng thái: `transaction_case` (`id` hồ sơ) cho thao tác trên hồ sơ (`case.submit`, `case.approve`, `case.reject`, `case.complete_registration`...); `escrow_deposit` (`id` khoản cọc của đường dẫn) cho `escrow.dispute_close` (`target_version` là `If-Match`) và `escrow.movement_record` (`target_version = null`). Trước T3.C2 hiện thực T3.2b ký hai thao tác cọc với `transaction_case`; `transaction-service` và giao diện phải đổi cùng lúc ([API](04-api.md) `QT-F17`, `QT-F18`). |
| Tuần tự hoá | **RFC 8785 (JSON Canonicalization Scheme, JCS)**: khoá sắp theo đơn vị mã UTF-16, không khoảng trắng, số theo cách viết của ECMAScript, chuỗi UTF-8. Chọn JCS vì có thư viện ở cả .NET, Go và trình duyệt, nên client tính được cùng một mã băm. |
| Băm | SHA-256 của chuỗi byte JCS. Giá trị này là thứ gửi cho đầu nối CA (từ task T2.C11 là lời mời ký `POST /ca/v1/sign-requests` do `document-service` tạo khi client gọi `POST /signing-requests`, [API](04-api.md) mục 3.6a) và là thứ service kiểm lại; không khớp thì `403 AUTH_SIGNATURE_INVALID` ([API](04-api.md) mục 1.5). |
| Lưu | Lưu chuỗi JCS đã băm cùng chữ ký (mục 9.3, nguyên tắc 2), kèm ghi chú phiên bản cách tuần tự hoá `jcs-v1`. Chỗ lưu (task T2.C8, đề xuất, từ báo cáo T2.5d): bảng `document.officer_signature_verification` ([mô hình dữ liệu](03-mo-hinh-du-lieu.md) mục 6.4a), một dòng mỗi lần kiểm có đối tượng được ký và có kết luận, cả hợp lệ lẫn không hợp lệ; không ghi vào `audit_log.details`. Thời hạn lưu `[CẦN CHỐT]` `CC-188`. |
| Ai băm (task T2.C5, đề xuất, từ báo cáo T2.5c) | Service nhận thao tác gửi đối tượng được ký cho `document-service` trong trường đối tượng được ký (thông điệp `SignedObject`) của `DocumentService.VerifySignature`; `document-service` tự tuần tự hoá JCS, băm, so với mã băm bên gọi gửi kèm và lưu chuỗi JCS. `valid = false` thì service nhận thao tác trả `403 AUTH_SIGNATURE_INVALID`. Mã JCS dùng chung một bản trong thư viện (`libs/dotnet`, `libs/go`), không mỗi service một bản. Từ task T2.C10 (đề xuất): `transaction-service` gửi đối tượng được ký ở mọi thao tác có chữ ký ([API](04-api.md) `QT-SIG1`–`QT-SIG5`), kể cả công dân ký khi nộp hồ sơ (người ký là `citizen_id`, dòng lưu có `citizen_id`; gắn chứng thư với công dân: `CC-189`). |
| Dạng `If-Match` được nhận (task T2.C8, đề xuất, từ báo cáo T2.13b) | Sau khi bỏ khoảng trắng hai đầu, tiền tố `W/` và cặp nháy kép, phần còn lại phải là số thập phân **dạng ngắn nhất**: `0` hoặc chữ số đầu khác `0`. (a) **Không có nháy** (`If-Match: 3`): **chuẩn hoá**, nhận như `"3"`, `target_version = "3"`. Hai cách viết chỉ cho một chuỗi nên mã băm không lệch; RFC 9110 đòi nháy nhưng từ chối chỉ làm khó client mà không thêm an toàn. (b) **Có số 0 đứng đầu** (`If-Match: "007"`): **từ chối** `400 VALIDATION_FAILED`, `details` trỏ header `If-Match`, trước bước kiểm chữ ký và trước khi so phiên bản. Không chuẩn hoá thành `"7"`: client đã ký `"007"` mà service băm `"7"` thì nhận `403 AUTH_SIGNATURE_INVALID` khó hiểu; giữ nguyên `"007"` thì một phiên bản có nhiều chuỗi được ký, đối tượng được ký hết là dạng chuẩn duy nhất. Rỗng hoặc chỉ có khoảng trắng: coi như không có header (`target_version = null`); thao tác bắt buộc `If-Match` thì vẫn trả `VALIDATION_FAILED` theo [API](04-api.md) mục 1.8. `*`, danh sách nhiều giá trị, chuỗi không phải số: `400 VALIDATION_FAILED`. Hiện thực trước T2.C8 của `libs/dotnet/Gddd.Signing` (`SignedAction.NormalizeTargetVersion`) và `libs/go/jcs` (`NormalizeTargetVersion`) đã làm đúng (a) nhưng **nhận và giữ nguyên** `"007"`: phải sửa theo (b). |

Cách tuần tự hoá này **khác** cách tuần tự hoá `audit_log` để tính `record_hash` ở mục 9.6 (cách đó có trước, theo hiện thực của `blockchain-service`, và không được đổi). Hai mã băm phục vụ hai việc: một chứng minh người ký đồng ý với đúng nội dung thao tác, một chứng minh bản ghi nhật ký không bị sửa.

## 9.5. Nhật ký kiểm toán

### Danh mục mã cảnh báo và mã thao tác

**Đề xuất của tài liệu** (task T2.C3, gom từ hiện thực của T2.2c, T2.3b và báo cáo T2.9). Lược đồ không có bảng danh mục cho hai loại mã này; danh sách dưới là nguồn đối chiếu. Thêm mã mới thì thêm vào đây trước.

Cảnh báo bảo mật đi qua sự kiện `security.alert_raised` (v2, không mang IP dạng rõ, `client_ip_hash` là HMAC với muối của bên phát, muối còn `[CẦN CHỐT]` `CC-123`). `blockchain-service` ghi mỗi cảnh báo thành một dòng `audit_log` có `action_code = security.alert.<alert_code>`; `GET /api/v1/admin/audit-logs/security-alerts` đọc các dòng đó (quyền `security.alert.read`) và `security_alert_review` ghi nhận đã xem.

| `alert_code` | Bên phát | Khi nào | Mức (`severity`, đề xuất) | Nhãn (`title`, `audit_log.action_label`) | `category` | `result` |
|---|---|---|---|---|---|---|
| `verification_code_scanning` | `blockchain-service` | Dò quét trang tra mã xác minh (`QT-VC5`) | `warning` | Dò quét mã xác minh | `data_access` | `needs_review` |
| `ip_out_of_range` | `identity-service` | Token cán bộ dùng từ địa chỉ ngoài dải mạng cơ quan | `warning` | Dùng token từ địa chỉ ngoài dải mạng cơ quan | `auth` | `needs_review` |
| `second_factor_reset` | `identity-service` | Quản trị hệ thống đặt lại yếu tố thứ hai của một cán bộ | `info` | Đặt lại yếu tố xác thực thứ hai | `auth` | `needs_review` |
| `integration_verbose_logging_enabled` | `integration-gateway` | Bật cửa sổ ghi nội dung thông điệp của một đầu nối ([API](04-api.md) `QT-IL3`, `QT-IL9`; thêm ở task T3.C2, đề xuất) | `warning` | Bật ghi nội dung thông điệp đầu nối | `config_change` | `needs_review` |
| `integration_verbose_logging_disabled` | `integration-gateway` | Tắt cửa sổ ghi nội dung thông điệp, bằng tay hoặc hết hạn (cùng căn cứ) | `info` | Tắt ghi nội dung thông điệp đầu nối | `config_change` | `needs_review` |
| `webhook_signature_invalid` | `integration-gateway` | Webhook nhận vào có chữ ký sai (`QT-F6`, `QT-IL9`; thêm ở task T3.C2, đề xuất) | `warning` | Webhook có chữ ký không hợp lệ | `integration` | `needs_review` |
| `ledger_unknown_anchor` | `blockchain-service` | Đối chiếu ngược hợp đồng ghi mốc thấy một lô có trên hợp đồng (`anchorCount`, `anchorGroupIdAt`) mà không có dòng `blockchain_anchor` cùng `network`, `anchor_group_id`: có tài khoản khác ghi lên hợp đồng, xử lý như sự cố an toàn thông tin theo mục 9.10 ([khoá ghi mốc](runbooks/khoa-ghi-moc.md) mục 2; thêm ở task T5.C1, đề xuất) | `critical` | Lô trên hợp đồng ghi mốc không có bản ghi tại sàn | `integration` | `needs_review` |

Ba cột cuối thêm ở task T2.C5 (đề xuất của tài liệu, từ báo cáo T2.3c, thay `CẦN CHỐT: T2.3c-ALERT-CATEGORY`). Mọi dòng cảnh báo có `result = needs_review` (chờ người xem, không đếm vào số đăng nhập thất bại của `GET /api/v1/admin/audit-logs/summary`). `verification_code_scanning` thuộc `data_access` vì là đọc trang công khai, không phải đăng nhập; hiện thực T2.3c đang ghi `auth` cho cả ba mã, phải sửa theo bảng.

**`ledger_unknown_anchor`** (đề xuất của tài liệu, task T5.C1, thay nhật ký kỹ thuật mức lỗi của hiện thực task T5.5). Mức `critical` vì lô lạ trên hợp đồng nghĩa là khoá ký ghi mốc có thể đã lộ hoặc có người ghi được cấp sai; `category = integration` vì phát hiện qua đầu nối lớp chuỗi khối, không qua đăng nhập. `blockchain-service` phát qua hộp thư ra của mình (như `verification_code_scanning`), rồi chính nó tiêu thụ và ghi dòng `security.alert.ledger_unknown_anchor`:

| Trường | Giá trị |
|---|---|
| `event_id` | UUID phiên bản 5, namespace `NameSpaceURL` như `ledger.contract.*` ở dưới, tên `ledger_unknown_anchor:<chain_id>:<địa chỉ hợp đồng>:<anchor_group_id>` (`anchor_group_id` dạng uuid chữ thường có gạch). Cùng một lô lạ luôn ra cùng `event_id`, kể cả sau khi khởi động lại (con trỏ đối chiếu ngược nằm trong bộ nhớ, bắt đầu lại từ lô 0) |
| `occurred_at` | `anchoredAt` của lô trên hợp đồng (thời điểm khối), không phải lúc phát hiện, để `(source_event_id, occurred_at)` của `audit_log` khử trùng khi phát lại |
| `aggregate_type`, `aggregate_id` | `audit_log`, bằng `event_id` (không có bản ghi kiểm toán đi kèm) |
| `actor` | `system` |
| `payload.actor_label` | Nhãn tác nhân hệ thống của service |
| `payload.client_ip_hash` | `null` (không có IP) |
| `payload.admin_unit_code` | Vắng (chỉ người xem toàn thành phố thấy) |
| `payload.details` | `network` (`besu`), `chain_id` (chuỗi số thập phân), `contract_address`, `seq` (số thứ tự lô trên hợp đồng), `anchor_group_id`, và nếu đọc được bằng `getAnchor`: `merkle_root`, `event_count`, `block_number`, `submitter_address` (hex chữ thường có `0x`) |

Phát một lần cho mỗi lô lạ: lô vẫn thiếu ở lượt sau không phát lại (nếu có phát lại thì khử trùng theo `event_id` lo). Lô do chính sàn gửi không gây cảnh báo nhầm vì dòng `blockchain_anchor` có trước khi giao dịch được gửi. Cảnh báo đã phát không thu lại; người xem ghi nhận đã xem kèm kết luận theo mục 9.10. Nhật ký kỹ thuật mức lỗi giữ nguyên bên cạnh cảnh báo.

**Mã ngoài danh mục** (thay `CẦN CHỐT: T2.3c-ALERT-UNKNOWN-CODE`, đề xuất): `blockchain-service` **vẫn ghi** (không bỏ một cảnh báo bảo mật) với nhãn `Cảnh báo bảo mật chưa có trong danh mục: <alert_code>`, mức `warning`, `category = auth`, `result = needs_review`, ghi nhật ký kỹ thuật mức cảnh báo để bổ sung danh mục. `alert_code` sai dạng `[a-z][a-z0-9_]*` thì vào dead letter như lỗi hợp đồng.

**Địa bàn của cảnh báo** (thay `CẦN CHỐT: T2.3c-ALERT-SCOPE`, đề xuất): `security.alert_raised` v2 có thêm `admin_unit_code` tuỳ chọn (task T2.C5, tương thích ngược). Bên phát điền khi cảnh báo gắn với một phường, xã (`ip_out_of_range`, `second_factor_reset`: phường, xã trong phạm vi của cán bộ bị ảnh hưởng nếu chỉ có một; nhiều hoặc không có thì để trống). `blockchain-service` ghi vào `audit_log.admin_unit_code`. Trống thì chỉ người xem toàn thành phố thấy; có mã thì `unit_leader` có phạm vi chứa mã đó cũng thấy (`security.alert.read` là "Phạm vi" ở [phân quyền](06-phan-quyen.md) mục 2.4).

Nhắc hạn và quá hạn của yêu cầu chủ thể dữ liệu **không** là mã cảnh báo bảo mật: chúng là hai sự kiện riêng `privacy_request.due_soon`, `privacy_request.overdue` cho `notification-service` ([API](04-api.md) mục 4.2, task T4.C0, đề xuất), vì đây là thời hạn nghiệp vụ, không phải dấu hiệu tấn công.

Ba trường hợp ở danh mục sự kiện ([API](04-api.md) mục 4.2: đăng nhập sai liên tiếp, đăng nhập ngoài giờ, kết xuất hàng loạt bất thường) **chưa có mã**: đăng nhập sai do Keycloak đếm và khoá (D-08), ngưỡng "ngoài giờ" và "bất thường" chưa có số. Không tự đặt mã tới khi có ngưỡng.

Mã thao tác (`audit_log.action_code`) đang được hiện thực dùng, ngoài các mã trùng mã quyền (`case.approve`, `user.lock`...):

| Nhóm | Mã |
|---|---|
| Phiên cán bộ | `login.succeeded`, `session.logout`, `session.ip_out_of_range` (phiên bị cắt vì IP ngoài dải), `session.read_own`, `session.read_any`, `session.revoke_own`, `session.revoke_any`, `session.revoke_all` |
| Tài khoản | `user.create`, `user.update`, `user.lock`, `user.unlock`, `user.password_reset`, `user.second_factor_reset`, `user.scope.assign`, `user.case_type.assign`, `user.list`, `user.read` (đọc một tài khoản, `GET /admin/users/{id}`; thêm ở task T4.C0 theo hiện thực T4.2, đề xuất) |
| Yêu cầu của chủ thể dữ liệu (thêm ở task T4.C0 theo hiện thực T4.2, đề xuất; `target_type = data_subject_request`; xem, giao, trả lời đọc dữ liệu cá nhân của người khác nên ghi mức bản ghi, `AC-009`, `QT-PR8`) | `privacy.request.submit` (công dân gửi), `privacy.request.list` (đọc danh sách), `privacy.request.view` (đọc một yêu cầu), `privacy.request.assign`, `privacy.request.answer` (trả lời, đi kèm ghi mốc `privacy_request_decision`), `privacy.request.refuse` (từ chối, đi kèm ghi mốc `privacy_request_decision`), `privacy.request.reminder` và `privacy.request.overdue` (`actor_kind = system`, khi phát `privacy_request.due_soon`, `privacy_request.overdue`) |
| Thời hạn lưu trữ (thêm ở task T4.C1 theo hiện thực T4.3, đề xuất; `is_sensitive = true`, `category = 'data_edit'`) | `retention_policy.create`, `retention_policy.update` (kèm giá trị trước và sau), `retention.destroy.confirm` (`target_type = retention_due_item`, kèm số văn bản quyết định), `retention.legal_hold.set`, `retention.legal_hold.release` (`target_type = retention_legal_hold`, kèm lý do); biểu mẫu hành chính `template.create`, `template.draft_create`, `template.draft_update`, `template.publish`, `template.withdraw` (kèm người soạn và người phát hành, `QT-TP5`) |
| Công dân | `citizen.onboarding`, `account.contact.update`, `privacy.consent.grant`, `privacy.consent.withdraw` |
| Cảnh báo | `security.alert.<alert_code>` theo bảng trên |
| Kiểm chữ ký webhook | `webhook.signature_invalid` (`QT-F6`) |
| Đọc nhật ký (thêm ở task T2.C5, đề xuất, thay `CẦN CHỐT: T2.3c-READ-ACTION-CODES`; `category = data_access`, `target_type = audit_log`) | `audit.read` (đọc danh sách nhật ký), `audit.read_own` (đọc nhật ký của chính mình), `audit.proof.read` (đọc bằng chứng ghi mốc), `audit.security_alert.read` (đọc danh sách cảnh báo), `audit.security_alert.acknowledge` (ghi nhận đã xem một cảnh báo). Ba mã sau không dùng tiền tố `security.alert.` để không lẫn với dòng cảnh báo |
| Rà soát quyền (thêm ở task T2.C5, đề xuất; `category = permission_change`) | `user.review.open`, `user.review.mark`, `user.review.close` |
| Gắn chứng thư cá nhân (thêm ở task T2.C11, đề xuất; `category = permission_change`, `target_type = signer_certificate_binding`; không thuộc `ledger_record_type` nên không ghi mốc) | `signer_binding.declare`, `signer_binding.revoke` ([API](04-api.md) `QT-SB4`, `QT-SB5`) |
| Hợp đồng ghi mốc trên lớp chuỗi khối (thêm ở task T5.4, đề xuất; `category = config_change`, `actor_kind = system`, `target_type = anchor_contract`, `target_id` để trống (cột `uuid`, không chứa được địa chỉ hợp đồng; sửa ở task T5.C1), địa chỉ hợp đồng ở `target_label` và `details.contract_address`; trường của `details` ở đoạn dưới; chỉ có địa chỉ tài khoản chuỗi khối, không có dữ liệu cá nhân) | `ledger.contract.deploy` (sự kiện `AdminTransferred` của hàm tạo), `ledger.contract.writer_add` (`WriterAdded`), `ledger.contract.writer_remove` (`WriterRemoved`), `ledger.contract.admin_transfer_start` (`AdminTransferStarted`), `ledger.contract.admin_transfer_accept` (`AdminTransferred` ngoài hàm tạo) |

Cách ghi nhóm `ledger.contract.*` (đề xuất của tài liệu, task T5.4): khoá quản trị nằm ngoại tuyến nên thao tác không đi qua API của sàn; `blockchain-service` theo dõi sự kiện quản trị của hợp đồng đang cấu hình trên chuỗi và ghi mỗi sự kiện **một** dòng `audit_log` thẳng vào bảng của mình (như dòng đọc nhật ký), `source_event_id` là UUID phiên bản 5 tính từ `<chain_id>:<địa chỉ hợp đồng>:<tx_hash>:<log_index>` nên đọc lại sự kiện không sinh dòng thứ hai. Không thêm sự kiện Kafka: sự kiện trên chuỗi đã là bản ghi không sửa được, và người tiêu thụ duy nhất là nhật ký. Người thực hiện ngoài đời (người giữ khoá quản trị) ghi ở biên bản theo [khoá ghi mốc](runbooks/khoa-ghi-moc.md). Các dòng này **không ghi mốc** riêng (không có giá trị `ledger_record_type` tương ứng); có cần ghi mốc hay không: `[CẦN CHỐT]` `CC-218`.

Dạng dòng `ledger.contract.*` (đề xuất của tài liệu, task T5.C1, ghi lại hiện thực task T5.5):

| Cột hoặc trường | Giá trị |
|---|---|
| `target_id` | Trống. `audit_log.target_id` là `uuid`; địa chỉ hợp đồng không phải uuid nên không đặt vào cột này |
| `target_label` | Địa chỉ hợp đồng, hex chữ thường có `0x` (ví dụ `0x5fbdb2315678afecb367f032d93f642f64180aa3`) |
| `action_label` | Nhãn tiếng Việt ở cột `audit_log.action_label` (ví dụ "Cấp quyền ghi cho tài khoản ký ghi mốc"), **không** lặp trong `details`: cột đã có, lặp thì hai chỗ có thể lệch nhau |
| `occurred_at` | Thời điểm của khối chứa sự kiện (không phải lúc service đọc), nên đọc lại sự kiện cho cùng `occurred_at` và khử trùng được theo `(source_event_id, occurred_at)` |
| `details.network` | `besu` |
| `details.chain_id` | Chain ID dạng chuỗi số thập phân (ví dụ `"92612"`) |
| `details.contract_address` | Như `target_label` |
| `details.tx_hash` | Hex chữ thường có `0x` |
| `details.block_number`, `details.log_index` | Số nguyên |
| `details.event_name` | Tên sự kiện trong ABI: `WriterAdded`, `WriterRemoved`, `AdminTransferStarted`, `AdminTransferred` |
| `details.caller_address` | Tài khoản gửi giao dịch (người gọi), hex chữ thường có `0x`; `null` khi không đọc được giao dịch |
| `details.subject_address` | Địa chỉ bị tác động: `writer` với `writer_add`, `writer_remove`; `pending_admin` với `admin_transfer_start`; `new_admin` với `deploy`, `admin_transfer_accept`; `null` khi sự kiện không có tham số đó |
| `details.event_args` | Mọi tham số địa chỉ của sự kiện, khoá snake_case theo tên tham số trong ABI (`writer`, `by`, `current_admin`, `pending_admin`, `previous_admin`, `new_admin`), giá trị hex chữ thường có `0x` |

`source_event_id` (đề xuất của tài liệu, task T5.C1, ghi lại hiện thực task T5.5): UUID phiên bản 5 (RFC 4122 mục 4.3, SHA-1) với namespace `NameSpaceURL` của RFC 4122 phụ lục C (`6ba7b811-9dad-11d1-80b4-00c04fd430c8`), tên là chuỗi UTF-8 `<chain_id>:<địa chỉ hợp đồng>:<tx_hash>:<log_index>`: `chain_id` và `log_index` số thập phân không có số 0 đứng đầu, địa chỉ hợp đồng và `tx_hash` hex chữ thường có tiền tố `0x` (địa chỉ 40 chữ số hex, `tx_hash` 64). Ví dụ tên `92612:0x5fbdb2315678afecb367f032d93f642f64180aa3:0x<64 chữ số hex>:0`. Không dùng dạng địa chỉ có chữ hoa kiểu EIP-55: hai bên tính khác dạng thì ra hai UUID cho cùng một sự kiện.

### Hành vi bắt buộc ghi

| Nhóm | Hành vi |
|---|---|
| Xác thực | Đăng nhập thành công, đăng nhập thất bại, đăng xuất, tự động khoá tài khoản, mở khoá, đóng phiên từ xa |
| Hồ sơ | Tạo hồ sơ, gửi hồ sơ, tiếp nhận, duyệt, từ chối (kèm lý do theo mẫu và căn cứ pháp lý), yêu cầu bổ sung, chuyển cán bộ, ghi chú nghiệp vụ, rút hồ sơ |
| Dữ liệu pháp lý | Mọi thay đổi trên dữ liệu pháp lý của thửa đất; thêm, sửa, gỡ văn bản ngăn chặn; xác nhận văn bản nhập tay (ghi cả hai người) |
| Hàng đợi lỗi | Nhận xử lý, mỗi lần chuyển trạng thái, hành động đã chọn và căn cứ |
| Tài chính | Tạo khoản phải thu, ghi nhận thanh toán, gán thủ công dòng sao kê, đề nghị giải ngân, đề nghị hoàn trả, mọi lần đối soát |
| Kết xuất | Mọi lần kết xuất dữ liệu, kèm số bản ghi, điều kiện lọc, và quyết định phê duyệt nếu trên 500 bản ghi |
| Hiện dữ liệu đầy đủ | Mỗi lần bấm hiện số định danh, ngày sinh, hoặc dữ liệu cá nhân đã che |
| Phân quyền | Tạo, sửa, khoá tài khoản; cấp và thu hồi vai trò; sửa phạm vi dữ liệu theo đơn vị hành chính; mở và kết thúc đợt rà soát quyền |
| Cấu hình | Mọi thay đổi cấu hình: thời hạn từng bước, ngưỡng kiểm soát, quy tắc tự động, danh mục hành chính, bảng giá đất, biểu mẫu, mẫu thông báo |
| Tích hợp | Chạy đồng bộ thủ công; bật hoặc tắt một đầu nối; thay đổi khoá kết nối; bật ghi thân thông điệp tạm thời |
| Dữ liệu cá nhân | Mọi yêu cầu của chủ thể dữ liệu và kết quả xử lý; mọi lần cấp và rút đồng ý |

### Đường ghi duy nhất

Quyết định ở task T0.7 (người giữ hợp đồng, theo hướng dẫn của điều phối viên dự án): nhật ký kiểm toán nghiệp vụ có **một** đường ghi.

1. Service thực hiện hành động ghi sự kiện kiểm toán audit.entry_recorded vào bảng `outbox_event` của chính nó, **trong cùng giao dịch cơ sở dữ liệu** với thay đổi nghiệp vụ. Hành động rollback thì bản ghi kiểm toán cũng rollback; hành động commit thì bản ghi kiểm toán chắc chắn đã nằm trong outbox.
2. Publisher của service đẩy sự kiện lên Kafka, topic `gddd.domain.audit`.
3. `blockchain-service` tiêu thụ, ghi `audit_log` (kèm service nguồn và mã sự kiện nguồn, chỉ mục duy nhất chặn ghi trùng khi sự kiện đến lại), nối `transaction_hash_chain`, và xếp ghi mốc theo `anchor_mode`.

Không service nào khác có quyền trên schema `blockchain`, nên không có đường ghi thẳng vào `audit_log` từ service nghiệp vụ. Không có cờ cấu hình, biến môi trường hay tham số nào bỏ qua bước 1 với thao tác duyệt, từ chối, sửa dữ liệu pháp lý; sự kiện kiểm toán của các thao tác này mang bản ghi cần ghi mốc; với nhóm quyết định hồ sơ (`category = 'case_decision'`) lược đồ sự kiện ở `contracts/events/` từ chối sự kiện thiếu phần này. Kafka hoặc `blockchain-service` không khả dụng thì sự kiện nằm chờ trong outbox, nghiệp vụ vẫn chạy, giao diện hiển thị "đang chờ ghi mốc" (mục 9.6). Hệ quả phải chấp nhận: bản ghi `audit_log` xuất hiện **sau** hành động một khoảng trễ ngắn, không đồng thời như khi ghi cùng giao dịch; màn hình nhật ký phải chịu được độ trễ đó.

### Ghi những gì

Mỗi bản ghi nhật ký gồm: thời điểm (có múi giờ), mã người thực hiện và tên tại thời điểm đó, vai trò và đơn vị tại thời điểm đó, hành động (enum), loại đối tượng và mã đối tượng, mã phiên, địa chỉ IP, thiết bị, kết quả (`success` / `failure` / `needs_review`), lý do nếu thất bại, và giá trị trước / sau với thao tác sửa dữ liệu.

Nguyên tắc với giá trị trước / sau: ghi **tham chiếu và tên trường đã đổi**, không ghi nội dung dữ liệu cá nhân nguyên bản. Với trường đã mã hoá, ghi dấu hiệu "đã đổi" chứ không ghi giá trị cũ và mới.

Màn hình nhật ký hiển thị: thời gian, người dùng, hành động, đối tượng, địa chỉ IP, kết quả — kèm bộ lọc theo nhóm hành động (đăng nhập, duyệt hồ sơ, chỉnh sửa dữ liệu, xuất báo cáo) và tổng số sự kiện.

### Lưu bao lâu, ai được xem

`[CẦN CHỐT]` Thời hạn lưu nhật ký kiểm toán. Đề xuất của tài liệu: nhật ký liên quan đến quyết định hành chính và dòng tiền lưu cùng thời hạn với hồ sơ (theo quy định lưu trữ nhà nước); nhật ký đăng nhập và truy cập lưu tối thiểu 12 tháng trực tuyến và lưu trữ nguội sau đó. Ai trả lời: Sở Nông nghiệp và Môi trường, theo danh mục thời hạn lưu trữ của Sở. Xem thêm [phi chức năng](10-phi-chuc-nang.md) mục lưu trữ và huỷ dữ liệu.

Ai được xem: quản trị hệ thống xem toàn bộ nhật ký kỹ thuật và nhật ký bảo mật. Lãnh đạo đơn vị xem nhật ký nghiệp vụ trong phạm vi đơn vị mình. Cán bộ xác thực xem nhật ký của hồ sơ mình xử lý. Công dân xem nhật ký xử lý hồ sơ của chính mình (bản dành cho công dân, không có địa chỉ IP và chi tiết kỹ thuật). Cán bộ thống kê không xem nhật ký.

Lưu ý nguyên tắc phân quyền đã tuyên bố: quản trị hệ thống **không được xem nội dung hồ sơ nghiệp vụ**. Vậy nhật ký kỹ thuật mà quản trị hệ thống xem được chỉ chứa mã hồ sơ, không chứa nội dung hồ sơ. Việc xem nhật ký là hành vi được ghi nhật ký.

Hệ quả cho hiện thực (task T2.C3, trả lời ba mã `CẦN CHỐT` của T2.3b bằng chính đoạn trên và ma trận quyền, không phải quyết định mới): `T2.3b-AUDIT-SCOPE` — `audit.read` của `system_admin` là "Có" ở [phân quyền](06-phan-quyen.md) mục 2.4, tức toàn thành phố, không lọc địa bàn; `unit_leader` là "Phạm vi". `T2.3b-AUDIT-ADMIN-MASK` — với người gọi không có `can_view_case_content`, `target_label` (mã hồ sơ) vẫn trả, `details` bỏ các khoá chứa nội dung hồ sơ (danh sách theo nhóm, task T2.C5, đề xuất, thay `CẦN CHỐT: T2.3c-DETAILS-CONTENT-KEYS`: `details` trả nguyên với `category` `auth`, `permission_change`, `config_change`, `integration` và dòng `data_access` có `target_type = audit_log`; mọi dòng khác — `case_decision`, `data_edit`, `export`, `data_access` còn lại — trả `{}`. Lọc theo nhóm chứ không theo tên khoá, vì tên khoá do từng service phát tự đặt và danh sách tên khoá sẽ lọt khoá mới; trả `{}` cho mọi dòng như hiện thực T2.3c vẫn đúng ràng buộc 9, chỉ chặt hơn); và mỗi lần đọc `GET /api/v1/admin/audit-logs`, `/security-alerts`, `/{id}/proof` ghi một dòng `audit_log` nhóm `data_access` (`AC-056` áp cho đọc dữ liệu cá nhân; việc ghi lần đọc nhật ký là theo câu cuối đoạn trên). Dòng ghi lần đọc không tự sinh dòng ghi lần đọc khác.

### Chống sửa

Bốn lớp, dùng đồng thời:

1. **Chỉ thêm ở tầng ứng dụng.** Không có đường dẫn nào trong code cho phép `UPDATE` hay `DELETE` trên bảng nhật ký. Chỉ tài khoản cơ sở dữ liệu của `blockchain-service` có quyền trên bảng này, và chỉ `INSERT`, `SELECT`; tài khoản của tám service còn lại không có quyền nào trên schema `blockchain` (mục "Đường ghi duy nhất" ở trên).
2. **Chuỗi băm.** Mỗi bản ghi `audit_log` lưu băm của chính nó (`record_hash`). Chuỗi nối liên tục thì nằm ở bảng `transaction_hash_chain` — mỗi bản ghi ở đó lưu băm của bản ghi trước, nên sửa một bản ghi giữa chuỗi làm vỡ toàn bộ phần chuỗi sau nó và phát hiện được bằng tác vụ kiểm tra định kỳ. Đây là lớp 1 của sổ cái, xem mục 9.6 và [mô hình dữ liệu](03-mo-hinh-du-lieu.md) mục 10.1a.
3. **Ghi mốc lên sổ cái.** Xem mục 9.6.
4. **Tách quyền hạ tầng.** Người có quyền quản trị cơ sở dữ liệu không đồng thời là người có quyền quản trị ứng dụng. Mọi truy cập trực tiếp vào cơ sở dữ liệu thực hiện qua máy chủ trung gian có ghi phiên.

## 9.6. Sổ cái ghi mốc: ba lớp theo một lộ trình

### Kiến trúc ba lớp, không phải hai lớp

Mục này **thay thế hoàn toàn** kết luận "không dùng Hyperledger Besu" ghi trong đợt 09/12. Kết luận đó là kết luận do tài liệu tự đưa ra, ghi đè tài liệu kiến trúc đã chốt của chủ đầu tư, và những lý lẽ nêu ra thì bản chốt đã trả lời trước rồi. Chủ đầu tư xác nhận lại ngày 10/12: **dùng mạng Hyperledger Besu riêng cấp thành phố**, theo lộ trình hybrid 2 pha.

Sổ cái không phải một thứ cố định mà là **ba lớp đi theo một lộ trình**. Lớp nào là sổ cái đối chiếu (primary) thì phụ thuộc vào pha đang chạy.

| Pha | Nội dung | Lớp primary |
|---|---|---|
| Pha 1 (tháng 1–6) | Chuỗi băm nội bộ làm sổ cái. Song song dựng **Besu testnet 4 node** để các cơ quan làm quen và đào tạo vận hành | Lớp 1 |
| Pha 2a (tháng 7–9) | Besu lên môi trường thật. **Ghi kép (dual-write)**: chuỗi băm nội bộ là primary, Besu là secondary. Kiểm chứng tính đúng đắn | Lớp 1 |
| Pha 2b (tháng 10–12) | **Cutover**: Besu thành primary, chuỗi băm nội bộ thành backup. Từ đây mới có decentralized trust thật giữa các cơ quan | Lớp 2 |
| Pha 3 trở đi | Migrate Besu sang NDAChain. Besu giữ làm **archive node** lưu lịch sử | Lớp 3 |

Thời lượng từng pha trong bảng là thời lượng của bản chốt; tiến độ thực tế phụ thuộc `CC-102` và các mốc ở [kế hoạch](11-ke-hoach.md).

**Lớp 1 — chuỗi băm nội bộ.** Bảng `transaction_hash_chain` trong PostgreSQL, mỗi bản ghi chứa băm của bản ghi trước, cộng WAL và tác vụ cron kiểm toàn vẹn chạy lại toàn chuỗi. Đây là sổ cái của Pha 1, sau đó thành backup. Kèm theo: **ký số PKI qua CA được công nhận** (VNPT-CA, Viettel-CA, BKAV-CA) theo Nghị định 130/2018/NĐ-CP, và **dấu thời gian TSA theo RFC 3161**. TSA ngừng thì mắt chuỗi vẫn ghi ngay, không kèm dấu riêng; thời điểm được chứng nhận bằng dấu mức lô trên `merkle_root` chứa mắt đó, đóng khi TSA trở lại, và lô chỉ `confirmed` khi đã có dấu (đề xuất của tài liệu, task T2.C11, [tích hợp](05-tich-hop.md) mục 5.17, giá trị pháp lý `CC-193`). Lớp này **không phải một mạng blockchain**: không có node, không có validator, không có đồng thuận. Cấu trúc bảng ở [mô hình dữ liệu](03-mo-hinh-du-lieu.md) mục 10.1a.

**Lớp 2 — mạng Hyperledger Besu riêng cấp thành phố.** 4 validator cộng 1 boot node, đồng thuận **IBFT 2.0**, là lớp primary từ Pha 2b.

| Node | Cơ quan vận hành | Vai trò |
|---|---|---|
| Validator 1 | Sở Nông nghiệp và Môi trường | Validator, đồng thời là RPC endpoint cho sàn |
| Validator 2 | Văn phòng Đăng ký đất đai | Validator, đồng bộ sổ địa chính |
| Validator 3 | UBND thành phố Cần Thơ (Văn phòng Điện tử) | Validator, kiểm soát chính sách |
| Validator 4 | Chi cục Thuế | Validator, xác thực nghĩa vụ tài chính |
| Boot node | Đơn vị vận hành sàn | Discovery, giám sát, **không tham gia consensus** |

Cấu hình tối thiểu mỗi validator theo bản chốt: **4 vCPU, 16 GB RAM, 500 GB SSD, Ubuntu 22.04, Besu v24.x**. Với 4 validator, IBFT 2.0 cần ít nhất **3 node trực tuyến** để đạt đồng thuận, tức chịu lỗi 1 node.

Bốn rủi ro của lớp 2, theo bản chốt, phải giữ trong tài liệu và không được giảm nhẹ:

| Rủi ro | Nội dung |
|---|---|
| Vận hành | Mỗi cơ quan cần đội kỹ thuật riêng hoặc hợp đồng thuê ngoài; mỗi validator cần quản lý khoá, nâng cấp phiên bản và giám sát |
| Chi phí | 4–5 máy ảo, mỗi node khoảng 100–200 USD/tháng nếu dùng cloud, tổng hạ tầng khoảng 500–1.000 USD/tháng, **chưa tính nhân sự** |
| Hành chính | Cần văn bản chỉ đạo của UBND thành phố để các cơ quan tham gia vận hành node, và cần ban hành quy chế vận hành chung (`CC-102`) |
| Hội tụ với quốc gia | Khi NDAChain sẵn sàng, Bộ Công an có thể yêu cầu dùng NDAChain theo Chỉ thị 05/CT-TTg. Mạng riêng lúc đó phải **hội tụ**, không tồn tại song song |

**Lớp 3 — NDAChain.** Đích đến từ Pha 3 trở đi. NDAChain là nền tảng blockchain quốc gia do Hiệp hội Dữ liệu Quốc gia phát triển cùng Trung tâm Dữ liệu Quốc gia (Bộ Công an), vận hành theo mô hình permissioned. Besu và NDAChain **đều EVM-compatible**, nên việc migrate gồm ba việc, không phải viết lại:

1. **Smart contract**: hợp đồng thông minh viết bằng Solidity deploy lại được lên NDAChain, chỉ đổi address và cấu hình gas.
2. **State migration**: export cây Merkle từ Besu, rồi **verify và replay** lên NDAChain.
3. **Tầng ứng dụng**: chỉ đổi **RPC endpoint** và **chain ID**. Không đổi nghiệp vụ, không đổi lược đồ cơ sở dữ liệu.

### Vì sao Besu, không phải ba nền tảng kia

Căn cứ là mục 4.6 bản chốt. NDAChain dùng kiến trúc **EVM-compatible**, smart contract Solidity, JSON-RPC chuẩn Ethereum. Trong 4 nền tảng được đánh giá, **chỉ Besu chia sẻ cùng ngăn xếp công nghệ với NDAChain**, nên smart contract viết cho Besu deploy lại lên NDAChain với thay đổi tối thiểu. Bản chốt gọi đây là **"điều kiện tiên quyết chiến lược để tỉnh không phải đầu tư lại toàn bộ khi NDAChain mở rộng đến cấp tỉnh"**.

Ba nền tảng bị loại, theo bản chốt:

| Nền tảng | Lý do loại |
|---|---|
| Hyperledger Fabric | Chaincode viết bằng Go, không tương thích EVM, nên khi hội tụ về NDAChain phải viết lại từ đầu. IBM Blockchain Platform ngừng hỗ trợ từ 4/2023 |
| R3 Corda | Mô hình UTXO, viết bằng Kotlin, không tái sử dụng được khi chuyển sang EVM. Phí giấy phép cao nhất trong 4 nền tảng. Không có tiền lệ áp dụng cho đất đai ở châu Á |
| ConsenSys Quorum | ConsenSys đã chuyển trọng tâm sang Linea. Azure Blockchain Service ngừng từ 9/2021 |

Nói cách khác, tiêu chí quyết định không phải "nền tảng nào tốt hơn về kỹ thuật" mà **"nền tảng nào không phải làm lại khi hội tụ về NDAChain"**.

### Blockchain Service đặt sau pattern Adapter/Strategy

Đây là yêu cầu bắt buộc khi lập trình, không phải khuyến nghị. `blockchain-service` định nghĩa **một interface** cho việc ghi mốc và xác thực; ba implementation tương ứng ba lớp (chuỗi băm nội bộ, Besu, NDAChain) **swap được cho nhau mà không ảnh hưởng service khác**.

Hệ quả: chuyển pha là việc cấu hình, không phải việc sửa mã nghiệp vụ. Khoá cấu hình `ledger_primary_network` và `ledger_secondary_network` chọn lớp primary và lớp ghi kép ([mô hình dữ liệu](03-mo-hinh-du-lieu.md) mục 10.6). Hai khoá này **chọn lớp**, không bật tắt việc ghi mốc. Không có khoá cấu hình nào bật tắt việc ghi mốc: ghi mốc thao tác duyệt, từ chối và sửa dữ liệu pháp lý là hành vi cố định của mã, không phải cấu hình.

### Hệ quả cho lập trình: mã xác minh không cố định một mạng

**Mã hiển thị cho công dân là mã giao dịch trên sổ cái đang là primary ở pha hiện tại, không phải cố định một mạng.** Trang tra cứu mã xác minh phải đối chiếu được với **sổ cái primary**, và nguồn đối chiếu đó **đổi khi đổi pha**: Pha 1 và 2a là chuỗi băm nội bộ, Pha 2b là Besu, Pha 3 trở đi là NDAChain.

Đây là điểm quan trọng nhất của mục này và là chỗ dễ làm sai nhất. Ba quy tắc cứng:

1. **Không viết cứng tên mạng nào ở bất kỳ đâu** trong mã nguồn, giao diện, chuỗi hiển thị hay dữ liệu mẫu. Lớp primary đọc từ cấu hình, không phải từ hằng số.
2. **Giải mã xác minh qua `anchor_role`**, không qua `network`. Truy vấn mẫu và tên ràng buộc ở [mô hình dữ liệu](03-mo-hinh-du-lieu.md) mục 10.2a. Cơ sở dữ liệu có một chỉ mục duy nhất một phần bảo đảm **mỗi lô ghi mốc có đúng một lớp primary**, nên truy vấn đó luôn trả về một kết quả, kể cả sau cutover.
3. **Giai đoạn 2a ghi kép thì phải đối chiếu được.** Cùng một sự kiện ghi lên hai lớp, hai bản ghi dùng chung `anchor_group_id` và phải có `merkle_root` bằng nhau. Kết quả đối chiếu nằm ở `cross_check_status`; giá trị `mismatched` là **sự cố toàn vẹn**, phải điều tra theo mục 9.10, không tự hoà giải và không tự ghi lại.

### Mã xác minh và mã giao dịch: hai thứ khác nhau

**Đề xuất mặc định của tài liệu** (task T2.C10, từ báo cáo V2 lỗi L1), không phải bản chốt. `CC-103` (nguồn của mã xác minh) **vẫn mở**; mục này cho phép lập trình trong khi chờ trả lời và bị thay nếu câu trả lời của `CC-103` khác.

Câu đầu của mục trên ("mã hiển thị cho công dân là mã giao dịch trên sổ cái đang là primary") mâu thuẫn với [API](04-api.md) `QT-VC3`: mã giao dịch của lớp 1 không có nghĩa rõ (chuỗi băm nội bộ không có giao dịch), của lớp Besu là `tx_hash` 32 byte công khai trên mạng, đổi khi đổi pha và không có 128 bit ngẫu nhiên bí mật mà `QT-VC3` đòi để chống dò. Cách hiểu đang áp:

| | Mã xác minh | Mã giao dịch, mắt chuỗi băm |
|---|---|---|
| Là gì | **Khoá tra cứu** cho công dân: 16 byte ngẫu nhiên, base64url 22 ký tự (`QT-VC3`) | **Bằng chứng kỹ thuật**: `blockchain_anchor.tx_hash`, `merkle_root`, `transaction_hash_chain.chain_hash` |
| Ai thấy | Công dân: mã xác minh in trên biên nhận, nhập ở trang tra cứu công khai. Công dân cũng xem được bằng chứng công khai của lô Besu đã xác nhận (mã giao dịch, số khối, gốc Merkle, số bản ghi, chain ID, thời điểm xác nhận) qua màn C-23 `/so-cai` và API `/api/v1/ledger/anchors` (mục "Dữ liệu sổ cái được công khai" dưới đây); vẫn cấm nội dung hồ sơ/PII/người thực hiện | Cán bộ, ở màn hình hồ sơ và nhật ký (mục "Kiểm tra lại tính toàn vẹn về sau") cho bản ghi đầy đủ |
| Lưu ở | `blockchain.verification_code` ([mô hình dữ liệu](03-mo-hinh-du-lieu.md) mục 10.2c) | `blockchain_anchor`, `anchor_record_link`, `transaction_hash_chain` |
| Có khi nào | Chỉ sau khi bản ghi đã thuộc lô primary `confirmed`; gán một lần (`QT-VC9`) | Khi lớp đó ghi xong |
| Khi đổi pha | **Không đổi** | Lớp mới có mã giao dịch mới |

Yêu cầu cốt lõi của mục trên giữ nguyên: **trang tra cứu đối chiếu với sổ cái đang là primary ở pha hiện tại**. Tra một mã là đi từ mã tới bản ghi, rồi tới lô primary hiện tại của bản ghi qua `anchor_role` (truy vấn ở [mô hình dữ liệu](03-mo-hinh-du-lieu.md) mục 10.2a), rồi tính trạng thái toàn vẹn trên lớp đó qua Adapter ([API](04-api.md) `QT-VC10`). Không viết cứng tên mạng nào. Nếu câu đầu của mục trên là quyết định của chủ đầu tư (bản Technical Design) chứ không phải cách nói của tài liệu, thì `CC-103` là chỗ chủ đầu tư quyết lại; tới khi đó bảng `verification_code` vẫn đúng ràng buộc 6 vì không bao giờ có mã khi chưa ghi mốc.

`[CẦN CHỐT]` (`CC-10`) Thủ tục và điều kiện để một hệ thống cấp thành phố được cấp quyền ghi mốc lên NDAChain: đầu mối đăng ký, hạn mức giao dịch, chi phí, môi trường thử nghiệm, chain ID được cấp. Ai trả lời: Hiệp hội Dữ liệu Quốc gia hoặc Trung tâm Dữ liệu Quốc gia, qua Sở Nông nghiệp và Môi trường. Sổ cái của Pha 1 **không phụ thuộc** câu trả lời này, nhưng thủ tục liên ngành mất thời gian dài nên phải khởi động từ đầu Pha 1; nếu không được cấp quyền thì lộ trình hội tụ ở Pha 3 phải tìm đường khác, còn lớp ghi mốc trong mã nguồn vẫn đứng sau pattern Adapter/Strategy nên đổi được sang nhà cung cấp dịch vụ chứng thực khác mà không sửa nghiệp vụ.

`[CẦN CHỐT]` (`CC-101`) Xác nhận bốn cơ quan vận hành validator theo bộ máy sau sắp xếp. Bảng topology ở trên đã đổi tên theo bộ máy hiện tại (Sở Nông nghiệp và Môi trường, UBND thành phố Cần Thơ, Chi cục Thuế), vì bản chốt viết tên theo bộ máy trước sắp xếp; cần chủ đầu tư xác nhận đúng bốn cơ quan này hay thay cơ quan khác, và chốt luôn mỗi cơ quan tự vận hành node hay thuê ngoài, ai giữ khoá validator. Ai trả lời: Sở Nông nghiệp và Môi trường, trình UBND thành phố Cần Thơ. Chưa có câu trả lời thì không chốt được cấu hình genesis và danh sách validator.

`[CẦN CHỐT]` (`CC-102`) Văn bản chỉ đạo của UBND thành phố Cần Thơ để các cơ quan tham gia vận hành node, cùng quy chế vận hành chung của mạng Besu cấp thành phố: ai trình, trình khi nào, nội dung gồm những gì. Bản chốt nêu đây là **điều kiện hành chính bắt buộc**, không phải việc kỹ thuật: không có văn bản chỉ đạo thì không có cơ sở để một cơ quan khác bỏ người và hạ tầng ra vận hành một node; không có quy chế vận hành chung thì không có quy tắc cho nâng cấp phiên bản, xử lý sự cố, thay khoá validator, thêm hoặc bớt node, và không phân định được trách nhiệm khi một node ngừng hoạt động làm mạng mất đồng thuận. Ai trả lời: UBND thành phố Cần Thơ, theo đề nghị của Sở Nông nghiệp và Môi trường.

### Dữ liệu sổ cái được công khai

**Đề xuất của tài liệu** (thiết kế Sổ cái minh bạch, 2026-12-18; chủ dự án đã đồng ý mở lại giới hạn cấm công khai `tx_hash` và số khối). Màn C-23 Sổ cái minh bạch (`/so-cai`) đọc API công khai `GET /api/v1/ledger/anchors` và `GET /api/v1/ledger/anchors/{tx_hash}`. Chỉ công bố lô đã xác nhận trên mạng Besu (`network = 'besu'` và `status = 'confirmed'`), đọc từ bảng `blockchain_anchor`, không gọi Besu đồng bộ trên mỗi yêu cầu.

Bộ trường công khai là danh sách đóng đúng bảy trường (khớp lược đồ `PublicLedgerAnchor`):

| Trường | Nội dung công khai |
|---|---|
| `network` | Luôn là `besu`. |
| `block_number` | Số khối Besu chứa giao dịch ghi mốc. |
| `tx_hash` | Mã giao dịch trên mạng Besu, hex có tiền tố `0x`. |
| `merkle_root` | Gốc Merkle của lô, hex chữ thường `0x` và 64 chữ số hex. |
| `event_count` | Số bản ghi trong lô. |
| `chain_id` | Chain ID của mạng Besu, dạng chuỗi. |
| `confirmed_at` | Thời điểm lô được xác nhận, ISO 8601 kèm múi giờ. |

**Vẫn cấm tuyệt đối** trên API và giao diện công khai, dưới mọi tên và mọi mức lồng: `id`, `anchor_group_id`, `anchor_mode`, `anchor_role`, `record_hash`, người thực hiện, target/mã hồ sơ, nội dung hồ sơ, PII; không trả lô `pending`, `submitted` hay `failed`. Không có liên kết nội bộ tới hồ sơ từ màn C-23. Giới hạn tần suất 60 yêu cầu mỗi phút cho mỗi IP theo nhóm `public-ledger` (`GATEWAY_RL_PUBLIC_LEDGER_PER_MIN`, docs/04 mục 1.7); chỉ GET và chỉ trên cụm gateway công khai.

### Ghi mốc cái gì

**Chỉ ghi mốc giá trị băm của bản ghi quyết định, không ghi nội dung.** Không có dữ liệu cá nhân, không có nội dung hồ sơ, không có số tiền trên sổ cái. Lý do: sổ cái không xoá được, nên bất cứ dữ liệu cá nhân nào đưa lên đó sẽ vi phạm quyền yêu cầu xoá và không khắc phục được.

Nội dung một lần ghi mốc:

Tên trường dưới đây lấy đúng từ `transaction_hash_chain` ở [mô hình dữ liệu](03-mo-hinh-du-lieu.md) mục 10.1a — hai tệp đó là nguồn chuẩn, chương này không đặt tên khác.

| Trường | Nội dung |
|---|---|
| `record_type` | Loại bản ghi được ghi mốc, thuộc enum `ledger_record_type` (`case_approval`, `case_rejection`, `case_step_change`, `legal_data_change`, `restriction_add`, `restriction_remove`, `sync_error_resolution`, `retention_destruction`, `periodic_report_finalize`, `privacy_request_decision`, `retention_legal_hold`, `setting_change`, `complaint_response`; bốn giá trị cuối thêm ở task T4.C0, T4.C1 và T4.C2, đề xuất) |
| `record_id` | Mã bản ghi trong cơ sở dữ liệu của sàn |
| `record_hash` | Băm (SHA-256) của bản tuần tự hoá chuẩn của bản ghi quyết định |
| `decided_by_ref` | Mã người quyết định dạng không nhận dạng được từ bên ngoài (băm của `officer.id` kèm muối hệ thống) |
| `occurred_at` | Thời điểm quyết định |
| `prev_chain_hash` | Băm của bản ghi trước, nối chuỗi |
| `chain_hash` | Băm của bản ghi này ở mức chuỗi, do cơ sở dữ liệu tính, ứng dụng không đặt được |

**Khoá ghi mốc: mỗi quyết định một `record_id`** — đề xuất của tài liệu (task T2.C6, từ báo cáo T2.10c), chưa phải bản chốt. `blockchain-service` coi `(record_type, record_id)` là khoá của **một** bản ghi quyết định: gửi lại cùng khoá cùng `record_hash` là gửi trùng, bỏ qua; cùng khoá mà khác `record_hash` thì không nối chuỗi lần hai (`AnchorService` trả `ALREADY_EXISTS`, đường sự kiện vẫn ghi `audit_log` nhưng không ghi mốc và ghi lỗi sự cố toàn vẹn theo mục 9.10). Vì vậy `record_id` phải là id của **chính bản ghi quyết định**, không phải id của đối tượng bị quyết định: một đối tượng có thể nhận nhiều quyết định, và quyết định thứ hai dùng lại khoá của quyết định đầu sẽ không bao giờ được ghi mốc — trái ràng buộc không tắt được ghi mốc.

| `record_type` | `record_id` | `source_table` |
|---|---|---|
| `case_approval` | `case_state_history.id` của dòng quyết định duyệt (gồm cả hoàn tất đăng ký). | `case_state_history` |
| `case_rejection` | `case_state_history.id` của dòng quyết định từ chối. | `case_state_history` |
| `case_step_change` | `case_state_history.id` của dòng chuyển bước; với kết luận một điều kiện xác thực là `verification_check.id` (mỗi lần kết luận thêm một dòng, `BR-015`). | `case_state_history`, `verification_check` |
| `legal_data_change` | Id của **bản ghi quyết định**, không phải id của đối tượng bị sửa: `blockchain.audit_log.id` của dòng nhật ký quyết định (cùng `aggregate_id` của sự kiện `audit.entry_recorded` trong cùng giao dịch — tiền lệ `sync_error_resolution`, `land_parcel` V010, `sync_error_queue.resolution_audit_log_id`), hoặc UUID mới cấp riêng cho mỗi quyết định khi chưa có dòng nhật ký (như `AdminUnitCommands`). **Không dùng** `land_parcel.id`, `parcel_restriction.id`, `admin_unit.id`, `escrow_deposit.id`…: một đối tượng nhận nhiều quyết định sửa dữ liệu pháp lý (ví dụ mở rồi đóng tranh chấp cọc trên cùng `escrow_deposit`), quyết định sau dùng lại `(record_type, record_id)` với `record_hash` khác sẽ bị `AnchorService` trả `ALREADY_EXISTS` và không được ghi mốc — trái ràng buộc 6. Gửi lại cùng một quyết định thì dùng lại đúng `record_id` và cùng `record_hash` (bỏ qua vì trùng). | `land_parcel`, `parcel_restriction`, `admin_unit`, `escrow_deposit` |
| `restriction_add` | Với lần thêm một văn bản ngăn chặn mới, `parcel_restriction.id` (mỗi văn bản một dòng mới); quyết định cùng loại khác trên dòng đã có (ví dụ xác nhận vẫn còn hiệu lực) phải dùng `record_id` riêng (`audit_log.id` hoặc UUID mới mỗi quyết định), không dùng lại `parcel_restriction.id`. | `parcel_restriction` |
| `restriction_remove` | `parcel_restriction.id` của lần gỡ chặn trên dòng đó (khác `record_type` với lần thêm); nếu một dòng có thể gỡ rồi chặn lại nhiều lần thì mỗi quyết định dùng id riêng (`audit_log.id` hoặc UUID mới). | `parcel_restriction` |
| `sync_error_resolution` | Id dòng nhật ký kiểm toán của quyết định: `aggregate_id` của sự kiện `audit.entry_recorded` ghi cùng giao dịch với phán quyết, cũng là `blockchain.audit_log.id`. `integration-gateway` lưu giá trị này ở `sync_error_queue.resolution_audit_log_id` ([mô hình dữ liệu](03-mo-hinh-du-lieu.md) mục 10.5) để tra trạng thái ghi mốc. Áp cho mọi dòng của `sync_error_queue`, kể cả dòng có `reconcile_request_id` (yêu cầu đối chiếu của công dân). Trước task T2.C6 là `sync_error_queue.id`. | `sync_error_queue` |
| `retention_destruction` | `retention_due_item.id` của mục được xác nhận tiêu huỷ (mỗi mục một quyết định, xác nhận một lần). | `retention_due_item` |
| `periodic_report_finalize` | `periodic_report.id` của kỳ báo cáo được chốt (mỗi kỳ một dòng, chốt một lần; bản điều chỉnh là dòng kỳ mới). | `periodic_report` |
| `privacy_request_decision` | `data_subject_request_action.id` của dòng hành động quyết định trả lời hoặc từ chối (bảng chỉ-INSERT). | `data_subject_request_action` |
| `retention_legal_hold` | Id của **bản ghi quyết định** đặt hoặc gỡ: `blockchain.audit_log.id` của dòng nhật ký quyết định, hoặc UUID mới cấp riêng cho mỗi quyết định. **Không dùng `retention_legal_hold.id`** cho cả đặt và gỡ: cùng một dòng nhận hai quyết định khác nội dung (đặt rồi gỡ), quyết định gỡ dùng lại `(retention_legal_hold, hold.id)` với `record_hash` khác sẽ bị `ALREADY_EXISTS` và không được ghi mốc. | `retention_legal_hold` |
| `setting_change` | `system_setting_history.id` của dòng quyết định `applied`, `approved` hoặc `rejected` (dòng `proposed` không ghi mốc, `QT-S9`). | `system_setting_history` |
| `complaint_response` | `complaint_response.id` của văn bản trả lời cuối cùng (`QT-K8`). | `complaint_response` |

Cách tuần tự hoá bản ghi `sync_error_resolution` giữ phiên bản 1 của task T2.10 (`services-go/integration-gateway/internal/resolution`): đổi khoá không đổi nội dung được băm, nên không tăng `canonicalization_version`. Hiện một dòng `sync_error_queue` chỉ nhận một quyết định (dòng đã đóng không mở lại, lỗi lặp lại sau khi đóng không ghi đè phán quyết), nên băm lại được từ chính dòng đó; khoá theo dòng nhật ký giữ đúng kể cả khi sau này cho mở lại. Loại bản ghi khác đã dùng id của bản ghi quyết định riêng (ví dụ `case_state_history.id` cho quyết định trên hồ sơ), không đổi. Bảng trên là hợp đồng `record_id` cho cả mười ba loại; dòng `legal_data_change` và `retention_legal_hold` được làm rõ ở task T4.C6 (G-05 của V4 lần 2): bản ghi quyết định phải riêng cho từng quyết định, không dùng id đối tượng. Hiện thực nào còn dùng id đối tượng phải sửa theo bảng này; không có ngoại lệ cho ràng buộc 6.

### Vào thời điểm nào

Những hành vi bắt buộc ghi mốc, không thể tắt: **mọi thao tác duyệt, từ chối, và sửa dữ liệu pháp lý.** Thêm vào đó: thêm và gỡ văn bản ngăn chặn, quyết định xử lý bản ghi trong hàng đợi lỗi đồng bộ, các mốc chuyển bước của hồ sơ, xác nhận tiêu huỷ tài liệu đã đến hạn, chốt kỳ báo cáo định kỳ, và quyết định trả lời hoặc từ chối yêu cầu của chủ thể dữ liệu (`privacy_request_decision`, thêm ở task T4.C0, đề xuất của tài liệu; `identity-service` ghi qua `Gddd.Outbox`; có trong giá trị mặc định của `anchor_immediate` từ `transaction` V010 và thuộc tập bắt buộc ghi tức thời dưới đây từ task T4.C1, `transaction` V011), và đặt hoặc gỡ cờ giữ lại vì lý do pháp lý của một hồ sơ (`retention_legal_hold`, thêm ở task T4.C1, đề xuất của tài liệu; `document-service` ghi theo lô qua `Gddd.Outbox`, [API](04-api.md) `QT-RT9`), thay đổi cấu hình có hiệu lực và quyết định phê duyệt, từ chối đề nghị thay đổi cấu hình (`setting_change`, thêm ở task T4.C2, đề xuất của tài liệu; `transaction-service` ghi theo lô qua `Gddd.Outbox`, [API](04-api.md) `QT-S9`), và văn bản trả lời cuối cùng của phản ánh, khiếu nại, tố cáo (`complaint_response`, thêm ở task T4.C2, đề xuất của tài liệu, [API](04-api.md) `QT-K8`). Hai loại cuối thêm theo ràng buộc 6 "mọi quyết định hành chính phải ghi mốc": trước T4.C2 hai quyết định này chỉ vào nhật ký kiểm toán (báo cáo T4.5, `CẦN CHỐT: T4.5-CONFIG-LEDGER-RECORD`); chủ đầu tư xác nhận phạm vi qua `CC-233`. Danh sách này là danh sách đóng và là nguồn của enum `ledger_record_type` ở [mô hình dữ liệu](03-mo-hinh-du-lieu.md) mục 11; không có hành vi nào ghi mốc mà không có giá trị enum tương ứng, và ngược lại.

**Tập bắt buộc ghi mốc tức thời** — đề xuất của tài liệu (task T2.C10, từ báo cáo V2 ghi nhận G1), không phải bản chốt; ràng buộc 6 chốt việc *ghi mốc* ba loại quyết định, còn việc ghi *tức thời* (`anchor_mode = immediate`) thay vì theo lô là đề xuất. Mọi loại khác vẫn ghi mốc, chỉ đi theo lô. Tập này là **nguồn duy nhất** cho mọi nơi phải biết nó:

| `ledger_record_type` | Vì sao ghi ngay |
|---|---|
| `case_approval` | Quyết định hành chính (ràng buộc 6) |
| `case_rejection` | Quyết định hành chính (ràng buộc 6) |
| `legal_data_change` | Sửa dữ liệu pháp lý (ràng buộc 6) |
| `restriction_add` | Ghi nhận văn bản ngăn chặn chặn giao dịch thửa ngay ([API](04-api.md) `QT-R5`); áp cho **mọi nguồn**, kể cả văn bản nhận qua đồng bộ VNPT iLIS |
| `privacy_request_decision` | Trả lời hoặc từ chối yêu cầu của chủ thể dữ liệu: thời hạn 72 giờ là luật định và công dân cần mã xác minh của chính quyết định ([API](04-api.md) `QT-PR12`). Thêm ở task T4.C1 (từ báo cáo T4.9), đề xuất của tài liệu, `transaction` V011 |

<!-- kiem-tra:ghi-moc-tuc-thoi=case_approval,case_rejection,legal_data_change,restriction_add,privacy_request_decision -->

Nơi phải khớp tập này, và cách kiểm: tập tối thiểu của khoá `anchor_immediate` mà trigger của bảng cấu hình giữ (`db/transaction/migrations/V004__anchor_immediate_restriction.sql`; migration mới nhất định nghĩa lại hàm trigger đó là nguồn chuẩn), dấu máy đọc ở chương này và ở [mô hình dữ liệu](03-mo-hinh-du-lieu.md) mục 10.6, hằng `MandatoryImmediate` của `blockchain-service` (`services-go/blockchain/internal/ledger/types.go`) cùng giá trị mặc định `GDDD_ANCHOR_IMMEDIATE_TYPES` (phải chứa đủ tập), hằng `MandatoryImmediateTypes` của `libs/dotnet/Gddd.Outbox/AuditRecorder.cs`. Script `kiem-tra-ghi-moc-tuc-thoi.py` ở gốc kho đọc cả năm nơi và thoát khác 0 khi lệch. `restriction_remove` có trong giá trị mặc định của `anchor_immediate` nhưng không thuộc tập bắt buộc (`CC-160`). Từ task T4.C1, `privacy_request_decision` thuộc tập ở cơ sở dữ liệu và tài liệu trước khi hai nơi mã nguồn (`MandatoryImmediate`, `GDDD_ANCHOR_IMMEDIATE_TYPES` của `services-go/blockchain`; `MandatoryImmediateTypes` của `libs/dotnet/Gddd.Outbox`) cập nhật: tới khi đó script ghi `[CHO]` cho đúng loại này và vẫn thoát 0 (danh sách chờ có tên trong script, phải xoá khi mã đã cập nhật). Trong thời gian đó loại này vẫn **được ghi mốc** (ràng buộc 6 không bị chạm); chỉ việc ghi *tức thời* phụ thuộc giá trị cấu hình mà service truyền vào thay vì hằng trong mã. Từ task T4.C2, hai nơi mã nguồn đã có loại này (task T4.11 cho `services-go/blockchain`, task T4.12 cho `libs/dotnet/Gddd.Outbox`), danh sách chờ trong script rỗng và script không còn dòng `[CHO]`. Khoá `anchor_immediate` chỉ thêm được loại, không bớt được tập này.

Thời điểm ghi: **sau khi** giao dịch cơ sở dữ liệu đã cam kết (commit) thành công, bằng tác vụ bất đồng bộ qua hàng đợi. Không ghi mốc trong cùng giao dịch cơ sở dữ liệu, vì sổ cái chậm hơn và không hỗ trợ quay lui cùng giao dịch.

### Kiểm tra lại tính toàn vẹn về sau

Công dân: màn hình chi tiết hồ sơ hiển thị **mã xác minh** (khoá tra cứu đối chiếu với sổ cái **đang là primary ở pha hiện tại**; từ task T2.C10 là mã ngẫu nhiên trong `blockchain.verification_code`, không phải mã giao dịch, xem mục "Mã xác minh và mã giao dịch" ở trên, `CC-103` còn mở) và liên kết tra cứu mã xác minh. Thông điệp trên giao diện giữ đúng cách nói hiện tại: mọi mốc xử lý hồ sơ được ghi lên sổ cái điện tử, cơ quan không sửa hay xoá được về sau, và công dân có thể tự kiểm tra. Thông điệp này **không nêu tên mạng**, vì tên mạng đổi theo pha còn lời hứa với công dân thì không đổi.

Quy trình kiểm tra lại:
1. Lấy bản ghi quyết định từ cơ sở dữ liệu của sàn.
2. Tuần tự hoá theo đúng cách đã dùng khi ghi mốc (cách tuần tự hoá phải được tài liệu hoá và **không được đổi**; nếu phải đổi, lưu `canonicalization_version` trên từng bản ghi ghi mốc).
3. Băm lại và so với `record_hash` đọc từ sổ cái.
4. Khớp: bản ghi chưa bị sửa kể từ lúc ghi mốc. Không khớp: có sửa đổi, phải điều tra.

**Cách tuần tự hoá `audit_log` để tính `record_hash`** — đề xuất của task T2.3 (phiên bản 1) và T2.3b (phiên bản 2), ghi lại hiện thực `services-go/blockchain/internal/canon` ở task T2.C3; chưa phải bản chốt nhưng đã thuộc nhóm "không được đổi" vì đã có dòng băm theo nó.

| Phiên bản | Quy tắc |
|---|---|
| 1 | Đối tượng JSON gồm mọi cột của `audit_log` trừ `record_hash`, `anchor_id`, `merkle_proof` (ba cột kết quả), cộng khoá `canonicalization_version = 1`. Khoá sắp theo thứ tự byte, không khoảng trắng, chuỗi UTF-8 không thoát HTML, thời điểm RFC 3339 giờ UTC tới nano giây, giá trị rỗng là `null`, `details` chuẩn hoá lại theo cùng quy tắc (số giữ dạng văn bản). Băm SHA-256 của chuỗi byte. |
| 2 | Như phiên bản 1, thêm hai khoá `ledger_record_type`, `ledger_record_id` (cột thêm ở `blockchain` V003) và `canonicalization_version = 2`. Áp khi hai cột có giá trị. |

`audit_log` không có cột `canonicalization_version`: phiên bản suy ra từ chính dòng (hai cột ledger có giá trị thì 2, rỗng thì 1). Dòng ghi trước T2.3b (bản ghi ghi mốc nằm trong `details`) giữ phiên bản 1 và băm lại được. Cách này khác dạng chuẩn RFC 8785 của dữ liệu ký số ở mục 9.4a.

Bản ghi đã nối chuỗi mà chưa vào lô ghi mốc có `record_hash` và `hash_chain_seq` nhưng chưa có `anchors`: API trả `anchor_status = pending` và giao diện hiển thị "đang chờ ghi mốc", không bao giờ hiển thị mã giả. Lô một bản ghi có `leaf_index = 0`.

Cán bộ: màn hình chi tiết hồ sơ hiển thị mã ghi mốc, lô ghi mốc, số sự kiện trong lô, lớp ghi mốc (`network`) và vai trò của lớp đó (`anchor_role`), kèm chức năng kiểm tra lại ngay trên giao diện. Từ Pha 2a, khi đang ghi kép, màn hình hiển thị **cả hai lớp** cùng kết quả đối chiếu (`cross_check_status`) — ẩn lớp secondary thì cán bộ không thấy được lúc hai lớp lệch nhau.

Cơ chế đồng thuận chỉ hiển thị khi lớp đang xem là một mạng blockchain: với `besu` thì hiển thị IBFT 2.0 và số validator đang trực tuyến (ít nhất 3 trên 4 thì mạng còn đồng thuận), với `ndachain` thì theo thông tin do mạng quốc gia cung cấp. Với `local_hash_chain` thì **không hiển thị cơ chế đồng thuận và không hiển thị số validator**, vì lớp 1 không phải một mạng blockchain — hiển thị số validator cho lớp 1 là sai sự thật. Đây đúng là lỗi mà bản thiết kế đầu tiên đã mắc: sáu màn hình hiển thị mã giao dịch, số khối và số validator cho một thứ chưa tồn tại.

**Định dạng cây Merkle và bằng chứng** — đề xuất của tài liệu (task T2.C2, ghi lại hiện thực `services-go/blockchain/internal/merkle` của task T2.3), chưa phải bản chốt. Định dạng này thuộc nhóm "không được đổi" như cách tuần tự hoá ở bước 2; đổi thì phải mang phiên bản trên từng lô.

| Phần | Quy tắc |
|---|---|
| Lá | `record_hash` của bản ghi (32 byte, SHA-256 của bản tuần tự hoá chuẩn), dùng nguyên, không băm lại. Lô một bản ghi (lớp tức thời) có `merkle_root` bằng đúng `record_hash`. |
| Nút trong | SHA-256(`0x01` ‖ trái ‖ phải). |
| Chia cây | Theo RFC 9162 mục 2.1.1: với n > 1 lá, k là luỹ thừa của 2 lớn nhất nhỏ hơn n; cây trái là k lá đầu, cây phải là phần còn lại. Không nhân đôi lá cuối. |
| Thứ tự lá | Thứ tự `seq` của `transaction_hash_chain`. |
| Bằng chứng | `anchor_record_link.leaf_index` cùng `merkle_proof`: danh sách mã băm anh em từ lá lên gốc (RFC 9162 mục 2.1.3.1). Kiểm theo RFC 9162 mục 2.1.3.2 khi biết `leaf_index`, kích thước lô (`blockchain_anchor.event_count`) và `merkle_root`. |
| Dấu thời gian | Mức lô: `blockchain_anchor.tsa_token`, `tsa_authority`, `tsa_timestamp` (thêm ở task T2.C2) đóng dấu `merkle_root` theo RFC 3161. |

Khác RFC 9162 ở một điểm có chủ ý: lá không mang tiền tố `0x00` vì lá đã là mã băm của bản ghi chuẩn hoá, không phải dữ liệu thô; tách miền giữa lá và nút trong vẫn giữ nhờ nút trong luôn có tiền tố `0x01` và mọi lá có độ dài cố định 32 byte.

### Hợp đồng ghi mốc trên lớp chuỗi khối

Việc dùng smart contract Solidity trên Besu và NDAChain là **theo bản chốt** (mục "Kiến trúc ba lớp" ở trên, `ADR-005`). Thiết kế cụ thể của hợp đồng dưới đây là **đề xuất của tài liệu** (task T5.1), chưa phải bản chốt. Mã nguồn, kiểm thử và ABI ở `contracts/solidity/` (hợp đồng `AnchorRegistry`, cách build và kiểm ở `contracts/solidity/README.md`).

| Phần | Đề xuất |
|---|---|
| Dữ liệu lên chuỗi | Mỗi lô một lần gọi `anchor(anchorGroupId, merkleRoot, eventCount)`: `blockchain_anchor.anchor_group_id` (uuid, 16 byte), `merkle_root` (32 byte, định dạng cây phiên bản 1 ở mục trên), `event_count`. Hợp đồng tự ghi số thứ tự lô, mốc thời gian khối, số khối và địa chỉ người gửi. Không có `record_id`, `record_type`, dữ liệu cá nhân, nội dung hồ sơ hay số tiền (quy tắc `besu_hash_only` ở [tích hợp](05-tich-hop.md) mục 5.19) |
| Khoá của lô | `anchor_group_id`, không phải `blockchain_anchor.id`: hai lớp của cùng một lô dùng chung giá trị này nên đối chiếu được `cross_check_status`, và giữ nguyên khi di trú sang NDAChain |
| Chống ghi trùng, ghi đè | Mỗi `anchor_group_id` và mỗi `merkle_root` ghi đúng một lần. Gửi lại cùng lô cùng gốc (mất biên nhận rồi gửi lại) bị từ chối với lỗi `AnchorAlreadyRecorded`: đầu nối đọc lại lô và coi là đã ghi. Cùng lô khác gốc (`AnchorConflict`) hoặc cùng gốc khác lô (`MerkleRootAlreadyAnchored`) là sự cố toàn vẹn theo mục 9.10, không tự ghi lại |
| Không sửa, không xoá, không tắt | Hợp đồng không có hàm sửa hay xoá mốc, không có cờ tạm dừng, không có proxy nâng cấp. Đổi hợp đồng là deploy hợp đồng mới và đổi địa chỉ trong cấu hình của `blockchain-service` ([kiến trúc](02-kien-truc.md) mục 6.3) |
| Người ghi | Chỉ địa chỉ được cấp (tài khoản ký giao dịch của `blockchain-service`, khoá trong hệ quản lý khoá theo [tích hợp](05-tich-hop.md) mục 5.19). Quản trị thêm, bớt người ghi; **không bớt được người ghi cuối cùng**, nên quyền quản trị không thành công tắc tắt ghi mốc. Thay khoá ký là thêm khoá mới rồi thu khoá cũ |
| Quản trị | Một địa chỉ quản trị, chuyển giao hai bước (đề cử rồi nhận), không từ bỏ được. Ai giữ, có dùng ví đa chữ ký giữa các cơ quan vận hành validator hay không: `[CẦN CHỐT]` `CC-213` |
| Tra cứu | `getAnchor`, `isAnchored`, `anchorGroupIdOf(merkleRoot)`, `anchorGroupIdAt(seq)`, `anchorCount` (liệt kê toàn bộ lô khi di trú), và `verifyInclusion`, `verifyProof` kiểm đường dẫn Merkle ngay trên chuỗi bằng cùng thuật toán với lớp 1 (kiểm thử dùng véc-tơ sinh từ chính mã `services-go/blockchain/internal/merkle`) |
| Sự kiện | `AnchorRecorded(anchorGroupId, merkleRoot, seq, eventCount, anchoredAt, submitter)` để đối chiếu với `blockchain_anchor`; `WriterAdded`, `WriterRemoved`, `AdminTransferStarted`, `AdminTransferred` cho thao tác quản trị |
| Trình biên dịch | Solidity 0.8.28, `evmVersion` London: không sinh `PUSH0` (Shanghai) hay mã lệnh Cancun, nên chạy trên genesis Besu chỉ bật tới London và trên mạng EVM chưa rõ mốc nâng cấp (NDAChain, `CC-10`). Genesis của mạng thử (task T5.2) phải bật ít nhất London |
| Chain ID và mốc EVM của mạng thành phố | Đề xuất của tài liệu (task T5.4), `[CẦN CHỐT]` `CC-215`. Genesis của mạng Besu thành phố bật ít nhất London (`berlinBlock`, `londonBlock` bằng 0) để chạy bytecode `evmVersion` London; giữ `evmVersion` London cho tới khi biết mốc EVM của NDAChain (`CC-10`). Chain ID là một số chưa có trong danh sách chain ID công khai của các mạng EVM, khác chain ID của mọi mạng thử (`92612` là chain ID của mạng thử task T5.2, chỉ dùng cho mạng thử), ghi vào quy chế vận hành chung (`CC-102`) và **không đổi trong suốt đời mạng**: đổi chain ID là dựng mạng mới, lô cũ chỉ kiểm lại được qua đầu nối lưu trữ ([quy trình di trú NDAChain](runbooks/di-tru-ndachain.md) mục 6). Chain ID và địa chỉ hợp đồng là cấu hình của `blockchain-service` (`GDDD_BESU_CHAIN_ID`, `GDDD_BESU_CONTRACT_ADDRESS`), không viết cứng |
| Thao tác quản trị hợp đồng | Deploy, thêm và bớt người ghi, chuyển quyền quản trị đều có dòng `audit_log` (mã thao tác `ledger.contract.*` ở mục 9.5) và có quy trình ở [khoá ghi mốc](runbooks/khoa-ghi-moc.md). Thay khoá ký là thêm khoá mới, đổi cấu hình, rồi thu khoá cũ; không chạy hai tiến trình gửi cùng một khoá ký |

Hợp đồng ghi mốc ở thời điểm khối của Besu. Khi di trú sang NDAChain ở Pha 3, hợp đồng deploy lại sẽ ghi thời điểm khối của NDAChain, không phải thời điểm gốc. Cách giữ thời điểm gốc khi ghi lại lịch sử là đề xuất của tài liệu (task T5.4) ở [quy trình di trú NDAChain](runbooks/di-tru-ndachain.md) mục 4: không đổi hợp đồng; thời điểm gốc chứng minh bằng dấu thời gian mức lô `blockchain_anchor.tsa_token`, `tsa_authority`, `tsa_timestamp`, bằng `anchoredAt` và số khối trên mạng Besu giữ làm node lưu trữ, và bằng chuỗi băm lớp 1. Dòng ghi lại trên NDAChain mang vai `secondary` của lô cũ, không đổi vai của các dòng đã có.

### Xử lý khi sổ cái không khả dụng

**Sổ cái không khả dụng không được chặn nghiệp vụ.** Đây là nguyên tắc bắt buộc. Lý do: thời hạn xử lý hồ sơ là thời hạn hành chính với công dân; không thể để một hồ sơ quá hạn vì hạ tầng blockchain đang lỗi.

Cơ chế:
1. Ghi mốc là tác vụ bất đồng bộ: sự kiện kiểm toán đi từ outbox của service nguồn qua Kafka tới `blockchain-service` (mục 9.5 "Đường ghi duy nhất"); bản ghi chờ ghi mốc nằm trong hàng đợi của `blockchain-service`. Bản trước ghi hàng đợi là RabbitMQ; đã sửa ở task T0.7 theo `ADR-006`. Hành vi nghiệp vụ hoàn tất ngay khi giao dịch cơ sở dữ liệu cam kết.
2. Sổ cái không khả dụng: thông điệp **xếp hàng chờ**, thử lại theo chính sách ở [tích hợp](05-tich-hop.md) mục 5.9 (nhóm `transport`), nhưng **không giới hạn số lần thử** — tác vụ ghi mốc không bao giờ bị bỏ, chỉ hoãn.
3. Bản ghi quyết định có trạng thái ghi mốc riêng **theo từng lớp**: `blockchain_anchor.status` thuộc enum `anchor_status`, nhận `pending`, `submitted`, `confirmed`, `failed`. Trạng thái này **không** ảnh hưởng trạng thái nghiệp vụ của hồ sơ.
3a. Giai đoạn 2a có hai lớp, nên **một lớp gián đoạn không làm lớp kia dừng**. Besu gián đoạn: bản ghi secondary ở `pending`, lớp 1 vẫn là primary nên mã xác minh vẫn có và nghiệp vụ không bị ảnh hưởng. Lớp 1 không ghi được là sự cố nặng hơn, vì lớp 1 nằm trong cùng cơ sở dữ liệu với nghiệp vụ. Sau cutover ở Pha 2b thì quan hệ này đảo lại, và đó là một lý do nữa để cutover chỉ thực hiện sau khi `cross_check_status` đã `matched` liên tục qua hết Pha 2a.
4. Giao diện cán bộ và giao diện công dân hiển thị "đang chờ ghi mốc" chứ không hiển thị mã xác minh chưa có. Không hiển thị mã giả.
5. Hàng đợi ghi mốc tồn đọng vượt `[CẦN CHỐT: ngưỡng bao nhiêu bản ghi hoặc bao lâu?]` thì cảnh báo quản trị hệ thống ở mức cao, vì tồn đọng lâu làm giảm giá trị chứng cứ (bản ghi chưa ghi mốc thì chưa có bảo đảm chống sửa từ sổ cái; lúc này chỉ còn ba lớp còn lại ở mục 9.5).
5a. **Hợp đồng ghi mốc từ chối (revert) không phải sổ cái không khả dụng, và không phải lúc nào cũng là sự cố toàn vẹn.** Đề xuất của tài liệu (task T5.4, ghi lại hiện thực task T5.3, quy tắc `besu_revert` ở [tích hợp](05-tich-hop.md) mục 5.19): `AnchorConflict`, `MerkleRootAlreadyAnchored` là sự cố toàn vẹn, điều tra theo mục 9.10; revert khác (ví dụ khoá ký chưa có quyền ghi) là hợp đồng từ chối. Cả hai chuyển lô của lớp đó sang `failed` và phát `audit.anchor_failed` một lần; lô vẫn được kiểm lại theo giãn cách bằng thao tác chỉ đọc và tự gửi lại khi nguyên nhân hết. `failed` **không** nghĩa là bỏ ghi mốc: không có lô nào bị loại khỏi hàng đợi.
6. Khi sổ cái trở lại, ghi mốc theo thứ tự thời gian quyết định, giữ đúng chuỗi `prev_chain_hash`. Thứ tự này là bắt buộc, không phải tối ưu: ghi sai thứ tự làm vỡ chuỗi băm, và `UNIQUE (prev_chain_hash)` ở cơ sở dữ liệu sẽ từ chối bản ghi sai thứ tự chứ không âm thầm nhận.

## 9.7. Tuân thủ TCVN 11930:2017 và ISO/IEC 27001

Hai tiêu chuẩn này khác nhau về bản chất: TCVN 11930:2017 là yêu cầu kỹ thuật cơ bản về an toàn hệ thống thông tin theo cấp độ; ISO/IEC 27001 là yêu cầu về hệ thống quản lý an toàn thông tin của tổ chức. Hệ thống đáp ứng phần kỹ thuật; phần quản lý thuộc trách nhiệm đơn vị vận hành.

### Đối chiếu nhóm yêu cầu

| Nhóm yêu cầu | Hệ thống đáp ứng bằng | Cần kiểm định bên ngoài |
|---|---|---|
| Xác định cấp độ an toàn hệ thống thông tin | `[CẦN CHỐT]` Hệ thống thuộc cấp độ nào? Hệ thống xử lý dữ liệu cá nhân của công dân và dữ liệu địa chính toàn thành phố, có dòng tiền, nên dự kiến cấp độ 3 trở lên. Ai trả lời: Sở Nông nghiệp và Môi trường, qua hồ sơ đề xuất cấp độ trình cơ quan có thẩm quyền phê duyệt | **Có** — hồ sơ đề xuất cấp độ phải được phê duyệt trước khi đưa hệ thống vào vận hành. Cấp độ quyết định toàn bộ phần còn lại của bảng này |
| An toàn mạng | Phân vùng mạng (mục 9.8), IP allowlist cho cổng quản trị, tường lửa ứng dụng web trước cổng công dân, chống tấn công từ chối dịch vụ, không cho dịch vụ nội bộ ra Internet trực tiếp | Có, trong kiểm định cấp độ |
| An toàn máy chủ | Cụm Kubernetes có chính sách bảo mật container, ảnh container quét lỗ hổng trong quy trình tích hợp liên tục, không chạy container với quyền root, cập nhật bản vá theo chu kỳ | Có |
| An toàn ứng dụng | Xác thực và phân quyền ở backend (mục 9.2), kiểm tra dữ liệu đầu vào, chống chèn mã SQL qua truy vấn tham số hoá, chống XSS, chống CSRF, kiểm tra tệp tải lên, quản lý phiên an toàn | Có — cần kiểm thử xâm nhập |
| An toàn dữ liệu | Mã hoá khi lưu và khi truyền, che dữ liệu khi hiển thị, quản lý khoá, sao lưu có mã hoá (mục 9.4 và [phi chức năng](10-phi-chuc-nang.md)) | Có |
| Quản lý truy cập và đặc quyền | 4 vai trò cán bộ theo bản chốt D-01, phạm vi dữ liệu theo đơn vị hành chính, xác thực hai yếu tố bắt buộc cho mọi tài khoản cán bộ, giới hạn dải IP mạng cơ quan, rà soát quyền 6 tháng, tài khoản có thời hạn hiệu lực, nguyên tắc đặc quyền tối thiểu, tách biệt quyền quản trị hệ thống khỏi dữ liệu nghiệp vụ. Xem [phân quyền](06-phan-quyen.md) | Có |
| Quản lý thông tin đăng nhập của cán bộ | Keycloak tự host, realm riêng cho cán bộ (bản chốt D-08): băm mật khẩu bằng thuật toán chậm có tham số chi phí; chính sách độ mạnh mật khẩu kiểm ở phía máy chủ Keycloak; khoá tài khoản sau số lần sai liên tiếp; buộc đổi lần đầu và đổi định kỳ; không ai xem được mật khẩu kể cả quản trị hệ thống; không có tài khoản mặc định; cơ sở dữ liệu của Keycloak tách khỏi cơ sở dữ liệu nghiệp vụ; người quản trị Keycloak tách khỏi vai trò của sàn và sự kiện quản trị của Keycloak vào nhật ký kiểm toán (mục 9.2 và [phân quyền](06-phan-quyen.md) mục 5) | Có — Keycloak và cơ sở dữ liệu của nó thuộc phạm vi hệ thống thông tin, phải nêu riêng trong hồ sơ đề xuất cấp độ, kể cả phiên bản Keycloak và chu kỳ vá |
| Ghi nhật ký và theo dõi | Nhật ký kiểm toán chống sửa (mục 9.5), ghi mốc sổ cái (mục 9.6), cảnh báo bất thường, theo dõi hệ thống (xem [phi chức năng](10-phi-chuc-nang.md)) | Có |
| Quản lý sự cố | Quy trình ở mục 9.10 | Có — cần diễn tập |
| Sao lưu và khôi phục | Xem [phi chức năng](10-phi-chuc-nang.md) mục sao lưu và phục hồi, kèm kiểm thử phục hồi định kỳ | Có |
| Bảo vệ dữ liệu cá nhân | Mục 9.4, theo Nghị định 13/2023/NĐ-CP | Hồ sơ đánh giá tác động xử lý dữ liệu cá nhân phải lập và lưu theo quy định; **cần đơn vị có thẩm quyền xem xét** |
| Quản lý rủi ro an toàn thông tin (ISO/IEC 27001) | Tài liệu dự án nêu rủi ro kỹ thuật; rủi ro tổ chức thuộc đơn vị vận hành | **Thuộc trách nhiệm đơn vị vận hành**, không phải của hệ thống |
| Chính sách, quy trình, đào tạo, trách nhiệm (ISO/IEC 27001) | Hệ thống cung cấp công cụ (rà soát quyền, nhật ký, cảnh báo); chính sách và đào tạo do đơn vị vận hành ban hành | **Thuộc trách nhiệm đơn vị vận hành** |
| Đánh giá và chứng nhận ISO/IEC 27001 | Không phải việc của hệ thống | **Có** — tổ chức chứng nhận độc lập, nếu thành phố yêu cầu chứng nhận |

### Những chỗ bắt buộc có kiểm định của đơn vị có thẩm quyền

1. **Phê duyệt cấp độ an toàn hệ thống thông tin** — trước khi vận hành chính thức.
2. **Kiểm tra, đánh giá an toàn thông tin theo cấp độ đã phê duyệt** — do đơn vị được phép thực hiện; kết quả là điều kiện nghiệm thu.
3. **Kiểm thử xâm nhập (penetration test)** — tối thiểu một lần trước khi đưa vào vận hành, và sau mỗi thay đổi lớn về kiến trúc.
4. **Kiểm tra tuân thủ bảo vệ dữ liệu cá nhân** — hồ sơ đánh giá tác động xử lý dữ liệu cá nhân, theo Nghị định 13/2023/NĐ-CP.
5. **Chứng nhận ISO/IEC 27001** nếu thành phố yêu cầu — phạm vi chứng nhận là tổ chức vận hành, không phải phần mềm.

`[CẦN CHỐT]` Thành phố yêu cầu chứng nhận ISO/IEC 27001 cho đơn vị vận hành, hay chỉ yêu cầu hệ thống đáp ứng các biện pháp tương ứng? Ai trả lời: Sở Nông nghiệp và Môi trường. Hai yêu cầu này khác nhau rất xa về chi phí và thời gian.

## 9.8. Phân vùng mạng

Ba vùng, nguyên tắc luồng dữ liệu chỉ đi vào trong, không đi ra ngoài trực tiếp.

| Vùng | Nội dung | Ai truy cập được |
|---|---|---|
| Vùng công khai | Cổng công dân (web và bản điện thoại), máy chủ phục vụ ảnh bản đồ, tệp tĩnh. Đặt sau tường lửa ứng dụng web và dịch vụ chống tấn công từ chối dịch vụ | Internet |
| Vùng nội bộ | Cổng quản trị, các dịch vụ nghiệp vụ, hàng đợi, bộ nhớ đệm, dịch vụ tích hợp 8 đầu nối | Chỉ từ mạng cơ quan, có IP allowlist. Không mở ra Internet |
| Vùng dữ liệu | PostgreSQL với PostGIS, ClickHouse, hệ thống lưu trữ đối tượng, hệ thống quản lý khoá | Chỉ từ vùng nội bộ, theo danh sách dịch vụ cụ thể. Không có đường nào từ vùng công khai |

```mermaid
flowchart LR
    I[Internet] --> WAF[Tường lửa ứng dụng web]
    WAF --> PUB[Vùng công khai: cổng công dân]
    OFF[Mạng cơ quan] --> ALLOW[IP allowlist]
    ALLOW --> ADM[Vùng nội bộ: cổng quản trị]
    PUB --> API[Vùng nội bộ: dịch vụ nghiệp vụ]
    ADM --> API
    API --> DATA[Vùng dữ liệu]
    API --> EGW[Cổng đi ra có kiểm soát]
    EGW --> PART[8 hệ thống đối tác]
```

Quy tắc bắt buộc:
- **Dịch vụ nội bộ không ra Internet trực tiếp.** Mọi lời gọi ra ngoài (8 đầu nối, sổ cái, dịch vụ gửi SMS, Zalo, email) đi qua một cổng đi ra có kiểm soát, với danh sách đích được phép (egress allowlist) theo tên miền và địa chỉ IP. Dịch vụ không có nhu cầu gọi ra ngoài thì chặn hoàn toàn.
- Cổng quản trị **không** truy cập được từ Internet. Cán bộ làm việc tại cơ quan hoặc qua kênh riêng của mạng cơ quan. Hệ quả cần nói rõ với chủ đầu tư: cán bộ không xử lý hồ sơ từ nhà hoặc từ điện thoại cá nhân được. Liên quan đến việc bản điện thoại cho cán bộ chưa có trong thiết kế, xem [kế hoạch](11-ke-hoach.md).
- Webhook nhận từ Cổng thanh toán Dịch vụ công quốc gia là luồng vào từ Internet tới một endpoint riêng, có IP allowlist của bên gửi và xác thực chữ ký. Endpoint này không nằm cùng dịch vụ xử lý nghiệp vụ.
- Mã hoá khi truyền: TLS 1.2 trở lên ở mọi kết nối, kể cả giữa các dịch vụ trong cụm. Không có kết nối không mã hoá, kể cả trong vùng dữ liệu.
- Không có tài khoản truy cập dùng chung giữa các dịch vụ. Mỗi dịch vụ có danh tính riêng với quyền tối thiểu trên cơ sở dữ liệu.

`[CẦN CHỐT]` Dải IP của mạng cơ quan cho 28 chi nhánh Văn phòng Đăng ký đất đai và các điểm tiếp nhận tại 103 phường, xã. Ai trả lời: đơn vị quản lý hạ tầng mạng của thành phố. Đây là đầu vào bắt buộc để cấu hình IP allowlist; nếu một số điểm tiếp nhận cấp xã dùng đường Internet thường thì phải có giải pháp khác (kênh riêng, hoặc xác thực thiết bị bằng chứng thư), và phải quyết định trước khi triển khai.

## 9.9. Kiểm soát kết xuất dữ liệu

| Quy tắc | Nội dung |
|---|---|
| Ngưỡng duyệt | Kết xuất **trên 500 bản ghi** cần lãnh đạo đơn vị phê duyệt. Yêu cầu kết xuất ở trạng thái chờ duyệt, không sinh tệp trước khi được duyệt |
| Phạm vi | Kết xuất chỉ lấy dữ liệu trong phạm vi địa bàn của người kết xuất. Phạm vi áp ở tầng truy vấn, không ở tầng giao diện |
| Che dữ liệu | Tệp kết xuất áp dụng đúng quy tắc che ở mục 9.4. Cán bộ thống kê kết xuất được số liệu tổng hợp, không kết xuất được dữ liệu cá nhân |
| Đóng dấu người kết xuất | Mỗi tệp kết xuất mang **dấu nhận dạng người kết xuất**: hiển thị rõ trong tệp (họ tên, đơn vị, thời điểm, mã yêu cầu kết xuất, điều kiện lọc) ở đầu trang với PDF và ở hàng tiêu đề với Excel; đồng thời ghi mã yêu cầu kết xuất vào siêu dữ liệu tệp. Mục đích: tệp lọt ra ngoài thì truy được nguồn |
| Ghi nhật ký | Mỗi lần kết xuất ghi nhật ký kiểm toán: người kết xuất, thời điểm, số bản ghi, điều kiện lọc, định dạng, người phê duyệt nếu có. Mỗi lần **tải lại** tệp đã sinh cũng ghi nhật ký |
| Thời hạn tệp | Tệp kết xuất lưu tạm có thời hạn `[CẦN CHỐT: bao nhiêu ngày?]` rồi tự xoá. Liên kết tải có thời hạn ngắn và gắn với người yêu cầu |
| Cảnh báo | Một tài khoản kết xuất vượt `[CẦN CHỐT: bao nhiêu bản ghi trong bao lâu?]` thì cảnh báo bảo mật, theo mẫu đã có trong thiết kế nhật ký ("2.400 bản ghi trong 1 phiên làm việc") |

`[CẦN CHỐT]` Dấu nhận dạng người kết xuất có cần đến mức dấu chìm riêng cho từng bản (fingerprint từng bản sao, để truy được bản nào lọt ra khi nhiều người kết xuất cùng dữ liệu) hay chỉ cần ghi tên người kết xuất? Ai trả lời: Sở Nông nghiệp và Môi trường. Dấu chìm từng bản tốn công hơn nhiều, chỉ nên làm nếu có yêu cầu rõ.

## 9.10. Quy trình xử lý sự cố an toàn thông tin

### Phát hiện

Nguồn phát hiện: cảnh báo tự động của hệ thống (các mẫu ở mục 9.2), theo dõi hạ tầng, báo cáo của cán bộ, phản ánh của công dân, thông báo từ đơn vị đối tác hoặc cơ quan chức năng.

### Phân loại

| Mức | Tiêu chí | Ví dụ |
|---|---|---|
| `critical` | Dữ liệu cá nhân bị truy cập trái phép ở quy mô lớn; dòng tiền bị tác động; dữ liệu pháp lý bị sửa trái phép; hệ thống bị kiểm soát | Khoá kết nối bị chiếm; dữ liệu bị kết xuất ra ngoài; nhật ký bị can thiệp |
| `high` | Một tài khoản cán bộ bị chiếm; dữ liệu cá nhân của một số công dân bị tiết lộ; lỗ hổng cho phép vượt quyền | Đăng nhập thành công từ IP lạ sau chuỗi thử mật khẩu |
| `medium` | Hành vi vượt quyền không thành công; cấu hình sai bị phát hiện; đầu nối bị lợi dụng nhưng chưa gây hậu quả | Kết xuất bất thường bị chặn bởi quy tắc duyệt |
| `low` | Dấu hiệu bất thường cần xem xét, chưa xác định có sự cố | Đăng nhập ngoài giờ hành chính |

### Báo cáo cho ai, trong bao lâu

| Đối tượng | Khi nào | Nội dung |
|---|---|---|
| Quản trị hệ thống và đầu mối an toàn thông tin của đơn vị | Ngay khi phát hiện, mọi mức | Cảnh báo tự động |
| Lãnh đạo Sở Nông nghiệp và Môi trường | Mức `critical` và `high`: `[CẦN CHỐT: trong bao nhiêu giờ?]` | Báo cáo ban đầu: phạm vi, tác động, biện pháp đã thực hiện |
| **Cơ quan chuyên trách bảo vệ dữ liệu cá nhân** | Khi có **vi phạm quy định bảo vệ dữ liệu cá nhân**. Nghị định 13/2023/NĐ-CP đặt nghĩa vụ thông báo khi phát hiện vi phạm; **thời hạn cụ thể và biểu mẫu phải tra đúng điều khoản và không được đoán** | Theo mẫu quy định |
| **Chủ thể dữ liệu bị ảnh hưởng** | Khi dữ liệu cá nhân của họ bị tiết lộ | Thông báo nêu dữ liệu nào, hậu quả có thể, việc cơ quan đã làm, việc công dân nên làm |
| Đơn vị đối tác liên quan | Khi sự cố liên quan đầu nối của đối tác | Thông báo kỹ thuật, đề nghị thu hồi và cấp lại khoá nếu cần |
| Cơ quan chức năng về an toàn thông tin | Theo quy định với hệ thống thông tin ở cấp độ đã phê duyệt | Theo mẫu quy định |

`[CẦN CHỐT]` Thời hạn thông báo vi phạm dữ liệu cá nhân cho cơ quan chuyên trách, và thời hạn báo cáo nội bộ cho lãnh đạo Sở. Ai trả lời: bộ phận pháp chế của Sở Nông nghiệp và Môi trường, căn cứ đúng điều khoản của Nghị định 13/2023/NĐ-CP và văn bản hướng dẫn hiện hành. Tài liệu này không ghi một con số đoán, vì sai thời hạn thông báo là vi phạm.

### Xử lý

1. **Chặn thiệt hại**: khoá tài khoản liên quan, thu hồi phiên, thu hồi khoá kết nối, chặn địa chỉ IP, tắt chức năng bị khai thác nếu cần. Không tắt ghi nhật ký.
2. **Giữ chứng cứ**: sao lưu nhật ký liên quan sang nơi lưu riêng trước khi thao tác thêm; không xoá, không sửa. Chuỗi băm nhật ký và mốc trên sổ cái là chứng cứ về tính toàn vẹn.
3. **Đánh giá phạm vi**: xác định dữ liệu nào, bao nhiêu chủ thể dữ liệu, hồ sơ nào bị ảnh hưởng. Dùng nhật ký kiểm toán, `integration_call_log` và nhật ký kết xuất.
4. **Thông báo** theo bảng trên.
5. **Khắc phục và khôi phục**: vá lỗ hổng, cấp lại khoá, khôi phục dữ liệu từ sao lưu nếu dữ liệu bị sửa (xem [phi chức năng](10-phi-chuc-nang.md)). Nếu dữ liệu pháp lý bị sửa trái phép, đối chiếu lại với iLIS vì iLIS là nguồn gốc.
6. **Hồ sơ sự cố**: ghi lại diễn biến, nguyên nhân gốc, biện pháp khắc phục, biện pháp phòng ngừa. Lưu cùng thời hạn với nhật ký kiểm toán.
7. **Xem lại sau sự cố**: rà soát quyền của tài khoản liên quan, cập nhật quy tắc cảnh báo để lần sau phát hiện sớm hơn.

Diễn tập: tối thiểu một lần mỗi năm, diễn tập tình huống `critical` gồm cả việc khôi phục từ sao lưu và cả việc lập thông báo cho chủ thể dữ liệu. `[CẦN CHỐT]` Ai chủ trì diễn tập và tần suất cụ thể? Ai trả lời: Sở Nông nghiệp và Môi trường.

## 9.11. Yêu cầu bảo mật cho chín nhóm chức năng bổ sung

Chín nhóm chức năng ở [phân quyền](06-phan-quyen.md) mục 2.7 thuộc phạm vi giai đoạn 1. Mỗi nhóm có một yêu cầu bảo mật riêng không suy ra được từ các mục trên, nêu dưới đây.

### Nhật ký gọi kết nối

- **Không chứa dữ liệu cá nhân nguyên bản.** Màn hình này hiển thị `integration_call_log`, và bảng đó chỉ ghi siêu dữ liệu lời gọi: đầu nối, endpoint, mã trạng thái, độ trễ, mã tương quan, số bản ghi. **Không ghi thân thông điệp**, không ghi tham số truy vấn có chứa số định danh cá nhân, số điện thoại, họ tên hay số Giấy chứng nhận. Quy tắc này đã nêu ở mục 9.4 và ở đây là chỗ dễ vi phạm nhất, vì khi gỡ lỗi đầu nối thì ai cũng muốn thấy thân thông điệp.
- Mã tương quan dùng để lần ra hồ sơ liên quan trong hệ thống nghiệp vụ. Đó là cách đúng để gỡ lỗi mà không đưa dữ liệu cá nhân vào nhật ký kỹ thuật.
- Nếu đường dẫn gọi ra ngoài có chứa giá trị nhận dạng (ví dụ số thửa, số định danh trong đường dẫn), phải **che trước khi ghi**, không ghi rồi che khi hiển thị.
- Bật ghi tạm nội dung thông điệp để gỡ lỗi (`integration.log.verbose_enable`) là ngoại lệ có kiểm soát: phải có phê duyệt, có thời hạn tự hết, ghi vào vùng lưu riêng với thời hạn lưu ngắn, và việc bật ghi nhật ký kiểm toán. Hết thời hạn hệ thống tự tắt, không chờ ai tắt.
- Màn hình này hiển thị thông tin về hạ tầng và đối tác, nên không mở cho vai trò nghiệp vụ nào ngoài lãnh đạo đơn vị và quản trị hệ thống.

### Quản lý phiên và thiết bị của cán bộ

- **Buộc đăng xuất phiên của người khác ghi nhật ký kiểm toán**, nêu rõ: ai thực hiện, tài khoản nào bị đóng phiên, mã phiên, thời điểm, lý do. Đây là hành vi tác động tới công việc đang làm của người khác, có thể làm mất dữ liệu đang nhập, nên phải có dấu vết và phải bắt buộc nhập lý do.
- Phân biệt hai quyền khác nhau: đóng phiên của chính mình (không cần ghi nhật ký ở mức cảnh báo) và đóng phiên của người khác (ghi nhật ký, và gửi thông báo cho chủ tài khoản bị đóng phiên).
- Màn hình chỉ hiển thị siêu dữ liệu phiên: thời điểm đăng nhập, địa chỉ IP, loại thiết bị và trình duyệt, lần hoạt động cuối. Không hiển thị và không lưu dấu vết thiết bị ở mức nhận dạng được cá nhân ngoài phạm vi đó.
- Quản trị hệ thống xem được phiên của tài khoản cán bộ khác nhưng **không** xem được nội dung nghiệp vụ mà người đó đang làm. Đây vẫn là ranh giới ở [phân quyền](06-phan-quyen.md) mục 4.
- Danh sách phiên là một nguồn phát hiện sự cố: hai phiên đang mở cùng lúc từ hai địa chỉ IP khác vùng của cùng một tài khoản là dấu hiệu tài khoản bị chiếm, phải phát sinh cảnh báo.

### Xử lý yêu cầu của chủ thể dữ liệu

- **Phải ghi nhật ký ai xem dữ liệu của ai.** Màn hình này tất yếu cho cán bộ xem dữ liệu cá nhân của một công dân cụ thể để trả lời yêu cầu. Mỗi lượt mở một yêu cầu, mỗi lượt xem danh sách dữ liệu đang lưu về một chủ thể, mỗi lượt sinh bản sao dữ liệu đều ghi nhật ký kiểm toán ở mức bản ghi, nêu cán bộ nào xem chủ thể dữ liệu nào, không chỉ ghi "đã mở màn hình".
- Bản sao dữ liệu cá nhân sinh ra để trả cho chủ thể dữ liệu là một tệp chứa dữ liệu cá nhân đầy đủ của một người: áp dụng đúng kiểm soát kết xuất ở mục 9.9 (liên kết tải có thời hạn, gắn với người yêu cầu, tự xoá sau thời hạn, ghi nhật ký cả lần tải lại).
- Bản sao chỉ gửi cho **chính chủ thể dữ liệu**, qua kênh đã xác thực bằng VNeID trên cổng công dân. Không gửi qua thư điện tử dưới dạng tệp đính kèm, vì không xác minh được người nhận.
- Yêu cầu xoá dữ liệu bị từ chối vì thuộc diện lưu trữ nhà nước phải trả lời bằng văn bản nêu căn cứ, và việc từ chối ghi nhật ký kèm người quyết định. Không được im lặng không trả lời.
- Thời hạn trả lời yêu cầu của chủ thể dữ liệu là nghĩa vụ pháp lý, nên quá hạn là một chỉ số giám sát, xem [phi chức năng](10-phi-chuc-nang.md) mục 10.6.

### Trang tra cứu mã xác minh cho công dân

Trang này là **trang công khai, không cần đăng nhập**, cho phép nhập một mã ghi mốc và biết mốc đó có thật trên **sổ cái đang là primary ở pha hiện tại** hay không — chuỗi băm nội bộ ở Pha 1 và 2a, Besu ở Pha 2b, NDAChain ở Pha 3 trở đi (mục 9.6). Nguồn đối chiếu lấy từ cấu hình `ledger_primary_network`, không viết cứng tên mạng trong mã nguồn của trang này. Vì công khai nên có hai yêu cầu cứng:

- **Chống dò quét.** Giới hạn tần suất theo địa chỉ IP và theo toàn trang, có chống tự động hoá khi vượt ngưỡng, và đưa số lần tra cứu thất bại liên tiếp vào cảnh báo. Không có giới hạn tần suất thì trang này thành công cụ thử mã hàng loạt để suy ra có bao nhiêu quyết định đã ban hành và theo nhịp nào.
- **Tuyệt đối không trả nội dung hồ sơ.** Kết quả chỉ gồm: mã ghi mốc có hợp lệ hay không, thời điểm ghi mốc, loại sự kiện ở mức danh mục chung, và trạng thái toàn vẹn. **Không** trả mã hồ sơ, không trả số thửa, không trả tên người, không trả số định danh, không trả kết quả duyệt hay từ chối, không trả số tiền. Nếu kết quả tra cứu cho biết được điều gì về một hồ sơ cụ thể thì thiết kế sai.
- Mã ghi mốc phải đủ dài và không đoán được theo quy luật (không phải số tăng dần), nếu không thì giới hạn tần suất cũng không đủ.
- Không phân biệt "mã không tồn tại" với "mã tồn tại nhưng không được tra cứu": cùng một câu trả lời, cùng một thời gian phản hồi.

**Màn C-23 Sổ cái minh bạch (`/so-cai`)** là trang công khai riêng, chỉ đọc các lô Besu đã xác nhận và chỉ trả bảy trường công khai ở mục 9.6 (bộ trường đã lọc); vẫn cấm nội dung hồ sơ, PII và người thực hiện. Trang không liệt kê liên kết tới hồ sơ nào.

### Quản lý bản đồ chuyển đổi địa chỉ

- Sửa một dòng ánh xạ địa chỉ cũ sang đơn vị hành chính mới làm thay đổi **phạm vi dữ liệu** của hồ sơ và thửa đất liên quan: đổi ánh xạ là đổi việc cán bộ nào thấy được bản ghi nào. Vì vậy mọi thay đổi ghi nhật ký kiểm toán kèm giá trị trước và sau, và nhập theo lô phải có bước xem trước số bản ghi bị ảnh hưởng trước khi áp dụng.
- Nhập phiên bản bản đồ chuyển đổi mới theo lô là quyền của quản trị hệ thống, nhưng việc áp dụng cho các bản ghi đang chờ ánh xạ phải có xác nhận của lãnh đạo đơn vị, vì đó là quyết định về thẩm quyền xử lý.

### Quản lý biểu mẫu và quản lý tin tức

- Người soạn không tự phát hành (`AC-006`). Về bảo mật, lý do là: biểu mẫu và thông báo chính thức là văn bản của cơ quan gửi cho công dân, nên một người sửa được nội dung và tự phát hành được là một người tự ban hành văn bản của cơ quan.
- Nội dung biểu mẫu và tin tức là dữ liệu do người nhập, hiển thị lại cho công dân: phải làm sạch để không chèn được mã kịch bản, và nếu cho phép định dạng thì chỉ theo danh sách thẻ được phép, không theo danh sách thẻ bị cấm.
- Biểu mẫu có biến thay thế: danh sách biến được phép là cố định trong mã nguồn. Không cho biểu mẫu truy cập tuỳ ý vào dữ liệu hồ sơ qua cú pháp biến, vì như vậy người soạn biểu mẫu đọc được dữ liệu ngoài quyền của mình.
- Tệp kèm theo tin tức và biểu mẫu đi qua đúng đường kiểm tra tệp tải lên như giấy tờ hồ sơ.

### Quản lý thời hạn lưu trữ

- Chức năng này dẫn tới việc **tiêu huỷ dữ liệu**, là hành vi không thể hoàn lại. Hết hạn không tự huỷ: hệ thống chỉ đưa vào danh sách chờ xét, người xác nhận là người có quyền `retention.destroy.confirm`, và việc tiêu huỷ ghi nhật ký kiểm toán kèm biên bản và ghi mốc lên sổ cái primary của pha hiện tại (`ledger_record_type = 'retention_destruction'`).
- Sửa danh mục thời hạn lưu trữ phải ghi nhật ký với giá trị trước và sau, vì rút ngắn một thời hạn là cách gián tiếp để xoá sớm tài liệu lưu trữ nhà nước.
- Cờ giữ lại vì lý do pháp lý (`legal_hold`) có mức ưu tiên cao hơn mọi chính sách thời hạn, và chỉ gỡ được bởi lãnh đạo đơn vị với lý do ghi lại. Cách làm (đề xuất của tài liệu, task T4.C1): cờ đặt ở mức hồ sơ (`retention_legal_hold`), đặt và gỡ đều bắt buộc lý do, ghi nhật ký kiểm toán nhạy cảm và ghi mốc `retention_legal_hold`; cơ sở dữ liệu chặn xác nhận tiêu huỷ giấy tờ của hồ sơ đang có cờ ([API](04-api.md) `QT-RT9`).
- Danh sách tài liệu đến hạn và danh sách cờ giữ lại theo phạm vi địa bàn ở tầng cơ sở dữ liệu; quản trị hệ thống không đọc được (`QT-RT12`, `CC-227`).

### Chất lượng dữ liệu

- Màn hình này liệt kê bản ghi lệch giữa sàn và iLIS, nên tự nó là một danh sách thửa đất kèm thông tin chủ sử dụng: áp đủ phạm vi dữ liệu theo địa bàn và đủ quy tắc che dữ liệu ở mục 9.4. Không có ngoại lệ "vì đây là màn hình kỹ thuật".
- Cán bộ thống kê chỉ thấy số liệu tổng hợp về chất lượng dữ liệu, không thấy danh sách bản ghi.
- Kết xuất từ màn hình này tính vào ngưỡng kết xuất ở mục 9.9 như mọi kết xuất khác.

### Báo cáo định kỳ

- Báo cáo định kỳ gửi ra ngoài cơ quan, nên bản chốt kỳ phải ký số và phải bất biến sau khi chốt. Sửa sau khi chốt nghĩa là lập bản điều chỉnh mới, không ghi đè bản cũ.
- Số liệu trong báo cáo công khai áp ngưỡng tối thiểu của ô số liệu, xem [phi chức năng](10-phi-chuc-nang.md) mục 10.5.

## 9.12. Khoá và bí mật tách riêng theo từng bản triển khai tỉnh

Nhân bản sang tỉnh khác là yêu cầu của hợp đồng, và mỗi tỉnh là **một bản triển khai riêng** (xem `ADR-013` ở [kiến trúc](02-kien-truc.md)). Yêu cầu bảo mật kèm theo:

**Mọi khoá và mọi bí mật phải tách riêng theo từng bản triển khai tỉnh. Không dùng chung giữa các tỉnh.** Danh sách phải tách, không được thiếu khoản nào:

| Loại | Yêu cầu |
|---|---|
| Khoá mã hoá dữ liệu cá nhân ở mức cột | Mỗi bản triển khai một khoá riêng, trong hệ quản lý khoá của bản triển khai đó |
| Muối bí mật của băm số định danh (`GDDD_NATIONAL_ID_PEPPER`, mục 9.4) | Mỗi bản triển khai một giá trị; trong một bản triển khai là bí mật dùng chung của `identity-service`, `land-parcel-service`, `integration-gateway` (`CC-123`) |
| Keycloak: khoá ký token của realm cán bộ và realm công dân, thông tin đăng nhập cơ sở dữ liệu của Keycloak, thông tin client đăng ký với VNeID; và muối dùng cho mã giả danh trong kho phân tích | Riêng theo bản triển khai. Mỗi bản triển khai một Keycloak riêng, không dùng chung realm giữa các tỉnh. Dùng chung nghĩa là một tỉnh bị rò rỉ thì dữ liệu của tỉnh khác cũng bị đe doạ, và token của tỉnh này dùng được ở tỉnh kia |
| Khoá và thông tin đăng nhập của các đầu nối | Riêng theo bản triển khai, kể cả với các hệ thống quốc gia dùng chung như VNeID và cổng thanh toán: mỗi tỉnh đăng ký và được cấp khoá riêng |
| Khoá ký và thông tin ghi mốc của cả ba lớp sổ cái: khoá ký bản ghi trên chuỗi băm nội bộ, **khoá validator của node Besu** của bản triển khai, khoá và thông tin kết nối NDAChain | Riêng theo bản triển khai. Mạng Besu của thành phố này và mạng Besu của thành phố khác là **hai mạng riêng biệt**, không dùng chung genesis, không dùng chung danh sách validator, không dùng chung khoá |
| Chứng thư TLS, chứng thư nội bộ giữa các dịch vụ | Riêng theo bản triển khai |
| Khoá truy cập hệ thống lưu trữ đối tượng, thông tin đăng nhập cơ sở dữ liệu, khoá ký token phiên | Riêng theo bản triển khai |

Quy tắc kèm theo:

- **Không có khoá nào nằm trong mã nguồn hay trong ảnh container**, vì mã nguồn và ảnh container là thứ dùng chung giữa các tỉnh. Khoá chỉ nạp từ hệ quản lý khoá của bản triển khai lúc chạy.
- Chu kỳ quay vòng khoá là cấu hình của từng bản triển khai, không phải giá trị chung.
- Tài khoản quản trị hạ tầng của bản triển khai tỉnh A không được có quyền trên bản triển khai tỉnh B. Không có tài khoản quản trị dùng chung nhiều tỉnh.
- Môi trường kiểm thử dùng bộ dữ liệu địa phương thứ hai (xem [phi chức năng](10-phi-chuc-nang.md) mục 10.8) phải dùng khoá riêng của môi trường kiểm thử, không dùng khoá của bất kỳ bản vận hành nào.
- Sự cố an toàn thông tin ở một bản triển khai được xử lý trong phạm vi bản triển khai đó; nhưng nếu nguyên nhân là lỗi trong mã nguồn dùng chung thì phải thông báo cho mọi bản triển khai khác, vì mã nguồn là điểm chung duy nhất còn lại.

`[CẦN CHỐT]` Hệ quản lý khoá của mỗi bản triển khai do đơn vị nào vận hành, và khi nhân bản sang tỉnh khác thì tỉnh đó tự vận hành hệ quản lý khoá hay dùng dịch vụ của đơn vị triển khai? Ai trả lời: chủ đầu tư cùng đơn vị quản lý hạ tầng của tỉnh tiếp nhận. Đây là điều kiện để nói được rằng khoá của hai tỉnh thực sự tách nhau.
