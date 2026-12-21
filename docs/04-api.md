# Chương 04 — Đặc tả API

Chương này trả lời câu hỏi: hệ thống phơi ra những đường dẫn nào, ai được gọi, gửi gì, nhận gì, lỗi nào có thể xảy ra, và quy tắc nghiệp vụ nào gắn với từng thao tác. Người đọc cần: kỹ sư viết backend, kỹ sư viết frontend hai cổng, và kỹ sư làm tích hợp.

Bản OpenAPI 3.1 tương ứng: nguồn chuẩn là `../contracts/openapi/` (từ task T0.7), một tệp cho mỗi service cùng `common.yaml`, chia theo bảng định tuyến mục 1.9; `../specs/openapi.yaml` là bản gộp sinh bằng `contracts/openapi/gop-openapi.py`, không sửa tay. Tên bảng và trường nhắc trong chương này được định nghĩa ở [mô hình dữ liệu](03-mo-hinh-du-lieu.md). Phân rã service và ranh giới nằm ở [kiến trúc hệ thống](02-kien-truc.md).

Enum trong OpenAPI (đề xuất của tài liệu, task T3.C3): lược đồ có `enum` mang cùng tập giá trị với một enum Postgres trong `db/<schema>/migrations/` phải có khoá mở rộng `x-pg-enum: <tên enum Postgres>` và liệt kê đúng giá trị, đúng thứ tự của enum đó (lược đồ cho phép `null` thì thêm `null` cuối danh sách). `contracts/openapi/kiem-tra-openapi.py` mục 7 kiểm điều này, như `contracts/proto/kiem-tra-enum.py` làm với `.proto`. Lược đồ chỉ lấy tập con có chủ ý (tham số lọc, trạng thái tính) thì không gắn khoá này.

---

## 1. Quy ước chung

### 1.1 Tiền tố và phiên bản

| Nội dung | Quy tắc |
|---|---|
| Tiền tố | `/api/v1` cho mọi đường dẫn. |
| Điểm vào | **Mọi API công khai đi qua API Gateway (Kong hoặc Apache APISIX)** đặt trước chín service. Không service nào phơi trực tiếp ra ngoài. Phân chia việc của gateway và việc của service: mục 1.9. |
| Cổng công dân | Cụm gateway công khai phục vụ `/api/v1/**` không có tiền tố `admin`. |
| Cổng quản trị | Cụm gateway quản trị phục vụ `/api/v1/admin/**`, chỉ nhận lưu lượng từ dải IP mạng cơ quan. Đường dẫn `admin` không bao giờ được khai báo trên cụm công khai. |
| Phiên bản | Chỉ tăng số phiên bản khi có thay đổi phá vỡ tương thích. Thêm trường vào phản hồi, thêm giá trị enum mới ở cuối, thêm tham số lọc không bắt buộc đều **không** phá vỡ tương thích và không tăng phiên bản. |
| Vòng đời phiên bản cũ | Khi `/api/v2` ra, `/api/v1` còn được phục vụ tối thiểu 12 tháng và trả header `Deprecation` kèm ngày ngừng. |
| Định dạng | `application/json; charset=utf-8`. Tải tệp dùng `multipart/form-data`. Tệp kết xuất trả qua presigned URL, không trả nhị phân trực tiếp. |
| Mã hoá ký tự | UTF-8. Không chuyển dấu tiếng Việt sang dạng không dấu ở bất kỳ đâu. |

### 1.2 Phân trang

Dùng phân trang theo con trỏ (cursor) cho danh sách có thể rất dài và phân trang theo trang (offset) cho danh sách có hiển thị số trang trên giao diện.

**Theo trang** (mặc định, dùng cho danh sách hồ sơ, tin rao bán, thửa đất, nhật ký):

```
GET /api/v1/listings?page=1&page_size=20&sort=-published_at
```

| Tham số | Kiểu | Mặc định | Giới hạn |
|---|---|---|---|
| `page` | integer | `1` | từ 1 |
| `page_size` | integer | `20` | tối đa 100 |
| `sort` | string | theo từng endpoint | Tên trường, tiền tố `-` là giảm dần. Nhiều trường ngăn bằng dấu phẩy: `sort=-price_vnd,area_m2`. Chỉ cho sắp xếp theo trường có chỉ mục; trường khác trả lỗi `VALIDATION_SORT_NOT_ALLOWED`. |

Phản hồi:

```json
{
  "data": [],
  "meta": {
    "page": 1,
    "page_size": 20,
    "total_items": 247,
    "total_pages": 13,
    "sort": "-published_at"
  }
}
```

**Theo con trỏ** (dùng cho `audit_log`, `listing_view` và mọi bảng phân vùng theo tháng):

```
GET /api/v1/admin/audit-logs?cursor=eyJvIjoiMjAyNi0xMi0wOFQxNDozMjowOFoiLCJpIjoiMDE5..."&limit=50
```

```json
{
  "data": [],
  "meta": {
    "limit": 50,
    "next_cursor": "eyJvIjoiMjAyNi0xMi0wOFQxMjowNTozM1oiLCJpIjoiMDE5..."
  }
}
```

`next_cursor` là base64url của `{"o": occurred_at, "i": id}`. Rỗng nghĩa là hết dữ liệu. Không cho client tự dựng con trỏ; con trỏ không hợp lệ trả `VALIDATION_INVALID_CURSOR`.

### 1.3 Lọc

| Dạng | Cú pháp | Ví dụ |
|---|---|---|
| Bằng | `field=value` | `state=verifying` |
| Trong tập | `field=v1,v2` | `state=verifying,published` |
| Khoảng số | `field_min`, `field_max` | `price_min=1000000000&price_max=3000000000` |
| Khoảng ngày | `field_from`, `field_to` | `submitted_from=2026-11-01&submitted_to=2026-12-08` |
| Tìm chuỗi | `q` | `q=Trần Hưng Đạo` |
| Khung nhìn bản đồ | `bbox=minLon,minLat,maxLon,maxLat` | `bbox=105.74,10.02,105.79,10.06` |
| Cờ boolean | `field=true` hoặc `false` | `sla_breached=true` |

Tham số lọc không được hỗ trợ bị **bỏ qua im lặng** là sai; API trả `VALIDATION_UNKNOWN_FILTER` kèm tên tham số, để không có trường hợp cán bộ tin rằng mình đã lọc mà thực ra chưa.

### 1.4 Định dạng lỗi

Mọi lỗi trả cùng một cấu trúc:

```json
{
  "error": {
    "code": "CASE_INVALID_TRANSITION",
    "message": "Hồ sơ đang ở trạng thái 'suspended' nên không thể duyệt.",
    "details": [
      { "field": "state", "issue": "current_state_not_allowed", "value": "suspended" }
    ],
    "request_id": "01JF8K2M4QX7V9ZB3N6T5R8W1A",
    "occurred_at": "2026-12-08T14:32:08+07:00",
    "doc_url": "/api/v1/errors/CASE_INVALID_TRANSITION"
  }
}
```

| Trường | Bắt buộc | Nghĩa |
|---|---|---|
| `code` | có | Mã lỗi theo bảng dưới. Client phân nhánh theo mã này, không theo `message`. |
| `message` | có | Câu tiếng Việt hiển thị được cho người dùng. Không chứa tên bảng, tên cột, dấu vết kỹ thuật. |
| `details` | không | Mảng lỗi chi tiết theo trường, dùng cho lỗi xác thực dữ liệu đầu vào. |
| `request_id` | có | Mã truy vết, khớp `audit_log.request_id` và nhật ký kỹ thuật. Nêu mã này khi báo lỗi cho đơn vị vận hành. |
| `occurred_at` | có | Thời điểm, có múi giờ. |
| `doc_url` | không | Đường dẫn tới mô tả mã lỗi. |
| `reason` | không | **Nguyên văn lý do do cơ sở dữ liệu trả về** khi một trigger hoặc ràng buộc ở cơ sở dữ liệu chặn thao tác. Bắt buộc có với mọi mã lỗi trong nhóm "ràng buộc cơ sở dữ liệu" ở mục 1.5. Chuỗi này là chuỗi kỹ thuật, không dấu, dùng để cán bộ vận hành đối chiếu với thông điệp trigger; giao diện hiện trong khối "chi tiết kỹ thuật" thu gọn, không dùng thay `message`. |

### 1.5 Bảng mã lỗi

Cột **"Câu hiển thị"** là giá trị `message` mặc định của mỗi mã, ánh xạ một-một theo QT-ER2.
Đây là **đề xuất của tài liệu** (task T1.C4), không phải bản chốt: chọn từ câu đã có trong
`libs/go/apperr` và `libs/dotnet/Gddd.Errors` để hai thư viện nói cùng một câu; nội dung câu
chờ Văn phòng Đăng ký đất đai rà khi nghiệm thu giao diện. Quy tắc viết câu: tiếng Việt có dấu,
không lộ tên bảng, tên cột hay chi tiết kỹ thuật, dùng thuật ngữ thống nhất (thửa đất, hồ sơ,
cán bộ, công dân, phường xã), không ghi con số còn là tham số cấu hình. Bảng máy đọc được: mỗi
dòng mã có dạng ``| `MÃ` | HTTP | Nghĩa | Việc client | Câu hiển thị |``, câu không chứa ký tự `|`;
thư viện kiểm thử đọc thẳng cột cuối, như cách đọc [`contracts/proto/LOI.md`](../contracts/proto/LOI.md).

| Mã lỗi | HTTP | Nghĩa | Việc client phải làm | Câu hiển thị |
|---|---|---|---|---|
| `VALIDATION_FAILED` | 400 | Dữ liệu đầu vào không hợp lệ. | Hiện lỗi theo từng trường trong `details`. | Dữ liệu đầu vào không hợp lệ. |
| `VALIDATION_UNKNOWN_FILTER` | 400 | Tham số lọc không được hỗ trợ. | Sửa truy vấn. | Tham số lọc không được hỗ trợ. |
| `VALIDATION_SORT_NOT_ALLOWED` | 400 | Không cho sắp xếp theo trường này. | Sửa truy vấn. | Không cho phép sắp xếp theo trường này. |
| `VALIDATION_INVALID_CURSOR` | 400 | Con trỏ phân trang không hợp lệ. | Tải lại từ trang đầu. | Con trỏ phân trang không hợp lệ. Vui lòng tải lại từ trang đầu. |
| `AUTH_REQUIRED` | 401 | Chưa đăng nhập hoặc token hết hạn. | Làm mới token, nếu không được thì đưa về trang đăng nhập VNeID. | Chưa đăng nhập hoặc phiên đăng nhập đã hết hạn. |
| `AUTH_TOKEN_INVALID` | 401 | Token sai chữ ký hoặc đã bị thu hồi. | Đăng nhập lại. | Phiên đăng nhập không hợp lệ. Vui lòng đăng nhập lại. |
| — | — | Bảy mã lỗi của luồng đăng nhập cán bộ bằng mật khẩu lưu trong sàn (`AUTH_MFA_REQUIRED`, `AUTH_INVALID_CREDENTIALS`, `AUTH_SECOND_FACTOR_REQUIRED`, `AUTH_SECOND_FACTOR_INVALID`, `AUTH_SECOND_FACTOR_ENROLLMENT_REQUIRED`, `AUTH_PASSWORD_CHANGE_REQUIRED`, `AUTH_PENDING_TOKEN_EXPIRED`) **đã bỏ theo D-08**: sai mật khẩu, sai yếu tố thứ hai, đổi mật khẩu bắt buộc diễn ra trên trang của Keycloak, không qua API của sàn (mục 2.2). | — | — |
| `AUTH_PASSWORD_POLICY_VIOLATION` | 422 | Mật khẩu mới không đạt chính sách độ mạnh (`AC-064`) hoặc trùng mật khẩu cũ trong lịch sử (`AC-067`). | Hiện từng điều kiện chưa đạt trong `details`. Không bao giờ hiện lại mật khẩu đã nhập. | Mật khẩu mới chưa đạt chính sách độ mạnh hoặc trùng mật khẩu đã dùng. |
| `AUTH_IDENTITY_LEVEL_INSUFFICIENT` | 403 | Cần VNeID mức 2 cho thao tác này. | Hướng dẫn công dân nâng mức định danh. | Thao tác này cần tài khoản định danh điện tử VNeID mức 2. |
| `AUTH_SIGNATURE_REQUIRED` | 403 | Thao tác cần chữ ký số cá nhân. | Gọi luồng ký số. | Thao tác này cần chữ ký số cá nhân. |
| `AUTH_SIGNATURE_INVALID` | 403 | Có chữ ký số nhưng không hợp lệ: sai chữ ký, chứng thư hết hạn hoặc bị thu hồi, chứng thư không thuộc người gọi, hoặc chữ ký không khớp bản băm dạng chuẩn của thao tác ([bảo mật](09-bao-mat.md) mục 9.4a). Thêm ở task T2.C3 (báo cáo T2.7b), đề xuất của tài liệu. | Không thử lại với cùng chữ ký; ký lại hoặc kiểm chứng thư. | Chữ ký số không hợp lệ. Vui lòng kiểm tra chứng thư số và ký lại. |
| `SIGNER_CERTIFICATE_NOT_REGISTERED` | 422 | Chưa có chứng thư cá nhân dùng được để ký từ xa: cán bộ chưa được quản trị hệ thống khai chứng thư đang hiệu lực, hoặc nhà cung cấp ký số không có tài khoản ký cho người gọi, hoặc chứng thư được khai không hợp lệ (mục 3.6a `QT-SR2`, `QT-SR3`, `QT-SB3`). Thêm ở task T2.C11, đề xuất của tài liệu. | Cán bộ: đề nghị quản trị hệ thống khai chứng thư. Công dân: hướng dẫn đăng ký dịch vụ ký số với nhà cung cấp. Không thử lại ngay. | Chưa có chứng thư số cá nhân dùng được để ký. Vui lòng đăng ký chứng thư số rồi thử lại. |
| `PERMISSION_DENIED` | 403 | Thiếu quyền theo hành động. | Hiện thông báo, không thử lại. | Tài khoản không có quyền thực hiện thao tác này. |
| `DATA_SCOPE_DENIED` | 403 | Đối tượng nằm ngoài địa bàn cán bộ phụ trách. | Hiện thông báo kèm đề nghị chuyển cán bộ phụ trách đúng địa bàn. | Đối tượng nằm ngoài địa bàn cán bộ phụ trách. |
| `IP_NOT_ALLOWED` | 403 | Địa chỉ IP không thuộc dải mạng cơ quan. | Hiện thông báo, không thử lại. | Địa chỉ mạng không thuộc dải mạng cơ quan được phép. |
| `CASE_TYPE_NOT_ASSIGNED` | 403 | Hình thức giao dịch của hồ sơ nằm ngoài danh sách hình thức được giao cho tài khoản này (chiều giới hạn thứ ba ở [phân quyền](06-phan-quyen.md) mục 1.4). Chỉ áp cho hành động quyết định, không áp cho hành động đọc. | Hiện thông báo kèm đề nghị chuyển cán bộ được giao hình thức đó. Không thử lại. | Hình thức giao dịch của hồ sơ không thuộc danh sách được giao cho tài khoản này. |
| `PUBLISH_SELF_APPROVAL_FORBIDDEN` | 403 | Người phát hành là chính người soạn bản nháp (`AC-006`). Từ task T4.C2 (đề xuất): cũng trả khi lãnh đạo phê duyệt hoặc từ chối đề nghị thay đổi cấu hình của chính mình (`QT-S8`). Từ task T4.C3 (đề xuất, từ báo cáo T4.7): với luật hai người soạn và phát hành (tin tức `QT-NW2`, biểu mẫu và mẫu thông báo `QT-TP2`), `details` là `[{"field": "drafted_by", "issue": "same_as_drafter"}]` ở mọi service. | Chuyển cho người khác phát hành. Không thử lại. | Người soạn bản nháp không được tự phát hành. |
| `SESSION_REVOKE_REASON_REQUIRED` | 422 | Buộc đăng xuất phiên của tài khoản khác mà thiếu trường lý do. | Bắt nhập lý do. | Cần nhập lý do buộc đăng xuất. |
| `CONSENT_REQUIRED` | 403 | Chưa đồng ý xử lý dữ liệu cá nhân cho mục đích bắt buộc. | Đưa về bước hoàn thiện hồ sơ. | Cần đồng ý xử lý dữ liệu cá nhân trước khi tiếp tục. |
| `PRIVACY_REQUEST_INVALID_TRANSITION` | 422 | Yêu cầu của chủ thể dữ liệu không thực hiện được ở trạng thái hiện tại hoặc với dữ liệu đã gửi: yêu cầu đã đóng, từ chối loại không phải yêu cầu xoá, hồ sơ liên quan không thuộc công dân. Lý do cụ thể ở `details[].issue` (`QT-PR12`, `QT-PR14`). Qua gRPC là `FAILED_PRECONDITION`. Đề xuất của tài liệu (task T4.C1, từ báo cáo T4.9). | Tải lại yêu cầu; hiện lý do theo `issue`. | Yêu cầu về dữ liệu cá nhân không thực hiện được ở trạng thái hiện tại. |
| `DOCUMENT_DESTROYED` | 410 | Giấy tờ đã bị tiêu huỷ theo quyết định thời hạn lưu trữ; dòng còn giữ làm dấu vết, tệp không còn. Đề xuất của tài liệu (task T4.C1, `QT-RT11`). | Hiện thông báo, không thử lại; không hiện nút tải. | Giấy tờ này đã được tiêu huỷ theo quyết định của cơ quan, không còn tải được. |
| `NOT_FOUND` | 404 | Không tìm thấy đối tượng, hoặc nằm ngoài phạm vi dữ liệu nên không được biết là có tồn tại. | Hiện thông báo. | Không tìm thấy đối tượng. |
| `CONFLICT_STALE_VERSION` | 409 | `version` gửi lên đã cũ, có người khác vừa sửa. | Tải lại dữ liệu, hiện thay đổi, yêu cầu người dùng xác nhận lại. | Dữ liệu vừa được người khác cập nhật. Vui lòng tải lại và xác nhận lại. |
| `CONFLICT_DUPLICATE` | 409 | Vi phạm ràng buộc duy nhất. | Hiện lỗi, không thử lại. | Dữ liệu bị trùng. |
| `IDEMPOTENCY_KEY_REQUIRED` | 400 | Thiếu header `Idempotency-Key`. | Sinh khoá rồi gọi lại. | Thiếu khoá chống gửi trùng của yêu cầu. |
| `IDEMPOTENCY_KEY_REUSED` | 409 | Cùng khoá nhưng thân yêu cầu khác lần trước. | Sinh khoá mới. | Khoá chống gửi trùng đã dùng cho một yêu cầu khác. |
| `CASE_INVALID_TRANSITION` | 422 | Chuyển trạng thái không có trong máy trạng thái. | Tải lại hồ sơ. | Hồ sơ đang ở trạng thái không cho phép thao tác này. |
| `CASE_ARTICLE55_FAILED` | 422 | Còn điều kiện Điều 55 chưa đạt. | Hiện bảng 4 điều kiện kèm lý do. | Hồ sơ còn điều kiện theo Điều 55 Luật Kinh doanh bất động sản 2023 chưa đạt. |
| `CASE_REJECT_REASON_REQUIRED` | 422 | Từ chối hồ sơ mà thiếu mã lý do theo mẫu. | Bắt chọn lý do. | Cần chọn lý do từ chối theo mẫu. |
| `CASE_SUPPLEMENT_EXPIRED` | 422 | Quá hạn 15 ngày bổ sung hồ sơ. | Hiện thông báo hồ sơ đã bị trả lại. | Đã quá hạn bổ sung hồ sơ; hồ sơ đã bị trả lại. |
| `CASE_TWO_LEVEL_APPROVAL_REQUIRED` | 422 | Giá trị vượt ngưỡng, cần lãnh đạo đơn vị duyệt thêm. | Hiện trạng thái chờ lãnh đạo. | Giá trị giao dịch vượt ngưỡng, cần lãnh đạo đơn vị duyệt thêm. |
| `CASE_TYPE_INCOMPATIBLE` | 422 | Thửa đất đang có hồ sơ mở của một hình thức không tương thích với hình thức đang mở thêm, theo `transaction_type_compatibility`. | Hiện mã hồ sơ đang mở, hình thức của nó và `reason`. Gọi `GET /api/v1/me/parcels/{parcel_code}/allowed-case-types` để biết còn mở được hình thức nào. | Thửa đất đang có hồ sơ mở với hình thức giao dịch không tương thích. |
| `CASE_PARTIAL_SCOPE_REQUIRED` | 422 | Cặp hình thức tương thích nhưng `requires_disjoint_area = true`: cả hai hồ sơ phải là hồ sơ một phần. Một trong hai đang là hồ sơ toàn bộ thửa. | Bắt đặt `is_partial = true` và khai phần diện tích cho hồ sơ đang tạo. | Cả hai hồ sơ trên thửa đất phải là hồ sơ một phần thửa đất. |
| `CASE_PARTIAL_SCOPE_UNDEFINED` | 422 | `is_partial = true` mà không xác định được phần nào: thiếu `partial_area_m2` hoặc thiếu `partial_description`. | Bắt nhập đủ hai trường. | Cần nhập đủ diện tích và mô tả phần thửa đất. |
| `CASE_PARTIAL_AREA_EXCEEDED` | 422 | Tổng diện tích các phần đang bị ràng buộc trên thửa vượt diện tích thửa; hai phần chồng lấn. | Hiện tổng đã bị ràng buộc, diện tích thửa và `reason`. | Tổng diện tích các phần đang giao dịch vượt diện tích thửa đất. |
| `CASE_LEASE_TERM_EXCEEDS_LAND_TERM` | 422 | `lease_to` vượt `land_parcel.term_end_date` của thửa có thời hạn. | Hiện thời hạn sử dụng đất còn lại, bắt sửa `lease_to`. | Thời hạn cho thuê vượt thời hạn sử dụng đất còn lại. |
| `CASE_INHERITANCE_SHARE_INVALID` | 422 | Tổng phần nhận của các bên vai `heir` không đủ: không bằng 100 khi `share_mode = 'percentage'`, hoặc không bằng diện tích thửa khi `share_mode = 'area'`. | Hiện tổng hiện tại và phần còn thiếu; bắt sửa trước khi gửi. | Tổng phần nhận thừa kế của các bên chưa đúng. |
| `CASE_PARTY_ROLE_MISSING` | 422 | Thiếu cặp vai bắt buộc theo hình thức giao dịch tại thời điểm gửi hồ sơ. | Hiện danh sách vai còn thiếu trong `details`. | Hồ sơ còn thiếu bên tham gia bắt buộc theo hình thức giao dịch. |
| `CASE_TYPE_DETAIL_MISSING` | 422 | Thiếu bảng chi tiết bắt buộc theo hình thức: `case_mortgage_detail`, `case_lease_detail` hoặc `case_inheritance_detail`. | Đưa về bước khai điều khoản tương ứng. | Hồ sơ còn thiếu điều khoản bắt buộc theo hình thức giao dịch. |
| `COMPATIBILITY_MATRIX_NOT_LOADED` | 500 | Chưa nạp dòng ma trận tương thích cho cặp hình thức đang xét. Đây là lỗi cấu hình của bản triển khai, không phải lỗi của người nộp. | Hiện `request_id` và đề nghị báo đơn vị vận hành. Không thử lại. | Hệ thống chưa sẵn sàng xử lý hình thức giao dịch này. Vui lòng báo đơn vị vận hành kèm mã truy vết. |
| `PARCEL_NOT_TRADABLE` | 422 | Thửa đất đang bị hạn chế, đang có hồ sơ, hoặc tạm khoá do lệch dữ liệu. Từ task T2.C10 (đề xuất của tài liệu): cũng dùng khi không sinh được mã hồ sơ từ dữ liệu của thửa (`QT-C4a`), kèm `details` `[{"field": "parcel_code", "issue": "case_code_map_sheet_unsupported"}]` hoặc `"issue": "case_code_unit_short_code_missing"`. | Hiện `trade_status_reason`; với hai `issue` của `QT-C4a` thì hiện hướng dẫn liên hệ cơ quan đăng ký đất đai, không cho thử lại. | Thửa đất hiện không đủ điều kiện giao dịch. |
| `PARCEL_DATA_LOCKED` | 422 | Thửa đất tạm khoá vì lệch dữ liệu với VNPT iLIS. | Hiện hướng dẫn gửi yêu cầu đối chiếu. | Thửa đất tạm khoá vì dữ liệu chưa khớp với cơ sở dữ liệu địa chính. |
| `RESTRICTION_ACTIVE` | 422 | Có văn bản ngăn chặn đang hiệu lực. | Hiện danh sách văn bản. | Thửa đất có văn bản ngăn chặn đang hiệu lực. |
| `RESTRICTION_INVALID_TRANSITION` | 422 | Văn bản ngăn chặn đang ở trạng thái không cho thao tác này: gỡ văn bản đã gỡ, xác nhận còn hiệu lực một văn bản không ở `pending_review`. Đề xuất của tài liệu (task T2.C2, theo báo cáo T2.7); qua gRPC nội bộ là `FAILED_PRECONDITION`. | Tải lại văn bản. | Văn bản ngăn chặn đang ở trạng thái không cho phép thao tác này. |
| `PRICE_REFERENCE_UNAVAILABLE` | 422 | Chưa xác định được giá tham chiếu nhà nước của thửa đất: thiếu vùng giá hoặc vị trí của thửa (`CC-104`), hoặc chưa có bảng giá, hệ số K hiệu lực tại ngày tra. Đề xuất của tài liệu (task T1.C6, theo báo cáo T1.8); qua gRPC nội bộ là `FAILED_PRECONDITION`. | Hiện thông báo, không hiển thị con số thay thế; công dân vẫn khai giá được, cán bộ đối chiếu thủ công. | Chưa xác định được giá tham chiếu theo bảng giá đất cho thửa đất này. |
| `PAYMENT_AMOUNT_MISMATCH` | 422 | Số tiền không khớp khoản phải nộp. | Tải lại khoản phải nộp. | Số tiền không khớp khoản phải nộp. |
| `PAYMENT_ALREADY_SETTLED` | 409 | Khoản này đã nộp và đã đối soát. | Tải lại trạng thái. | Khoản này đã nộp và đã đối soát. |
| `ESCROW_DISPUTED` | 422 | Tiền cọc đang tranh chấp, giữ nguyên tại Kho bạc. | Hiện thông báo; sàn không phán quyết tranh chấp. | Tiền đặt cọc đang có tranh chấp và được giữ nguyên tại Kho bạc. |
| `EXPORT_APPROVAL_REQUIRED` | 422 | Kết xuất vượt 500 bản ghi, cần lãnh đạo phê duyệt. | Chuyển sang luồng xin phê duyệt. | Kết xuất vượt số bản ghi cho phép, cần lãnh đạo phê duyệt. |
| `LEDGER_RECORD_NOT_APPLICABLE` | 404 | Bản ghi nhật ký không thuộc diện ghi mốc (không có `ledger_record_type`), nên không có bằng chứng ghi mốc. Bản ghi thuộc diện mà chưa vào lô thì **không** dùng mã này: `GET /admin/audit-logs/{id}/proof` trả 200 với `anchor_status = pending`. Thêm ở task T2.C3 (báo cáo T2.3b), đề xuất của tài liệu. | Hiện "bản ghi này không ghi mốc lên sổ cái". | Bản ghi này không thuộc diện ghi mốc lên sổ cái. |
| `LEDGER_CUTOVER_NOT_READY` | 409 | Yêu cầu đổi lớp sổ cái primary (`ledger_primary_network`) không đạt điều kiện cutover: lớp đích chưa `healthy`, còn bản ghi chờ ghi mốc, hoặc lớp đích chưa kết nối. | Hiện trạng thái từng lớp từ `GET /api/v1/admin/ledger/status`; không thử lại tự động. | Lớp sổ cái đích chưa đủ điều kiện chuyển đổi. |
| `COMPLAINT_APPEAL_WINDOW_CLOSED` | 422 | Quá 30 ngày kể từ ngày nhận quyết định. Từ task T4.C2 (đề xuất, theo `BR-074`): **không endpoint nào trả mã này**, khiếu nại quá thời hiệu vẫn được nhận và gắn `filed_after_deadline` (`QT-K2`); giữ mã trong bảng để danh mục của hai thư viện lỗi không đổi, dùng lại nếu `CC-232` chốt khác. | Hiện thông báo; hướng dẫn khởi kiện hành chính. | Đã quá thời hạn khiếu nại 30 ngày kể từ ngày nhận quyết định. |
| `RATE_LIMITED` | 429 | Vượt giới hạn tần suất. | Chờ theo header `Retry-After`. | Yêu cầu quá nhiều trong thời gian ngắn. Vui lòng thử lại sau. |
| `INTEGRATION_UNAVAILABLE` | 502 | Hệ thống ngoài không phản hồi. Từ task T2.C10 (đề xuất của tài liệu, ghi lại cách làm của `document-service` ở task T2.5e): cũng dùng khi một bước kiểm do service khác của sàn thực hiện không đi tới kết luận được ghi lại, gồm `DocumentService.VerifySignature` trả `UNAVAILABLE` vì OCSP, CRL không phản hồi **hoặc vì không ghi được bản ghi lần kiểm** (`document.officer_signature_verification`). Lý do: lần kiểm chưa lưu thì không được coi là đã kiểm ([bảo mật](09-bao-mat.md) mục 9.4a), thao tác không được thực hiện, và người dùng thử lại được; `500 INTERNAL_ERROR` không cho biết điều đó. Lỗi ghi CSDL của chính service nhận thao tác vẫn là `500 INTERNAL_ERROR` hoặc mã theo bảng ánh xạ `SQLSTATE` dưới đây. | Hiện thông báo tạm thời, cho thử lại. | Hệ thống liên thông tạm thời không phản hồi. Vui lòng thử lại sau. |
| `INTEGRATION_NOT_CONNECTED` | 503 | Đầu nối chưa kết nối (Toà án nhân dân, Cơ sở dữ liệu quốc gia về doanh nghiệp). | Hiện hướng dẫn xử lý thủ công. | Hệ thống liên thông chưa kết nối. Vui lòng xử lý thủ công theo hướng dẫn. |
| `INTERNAL_ERROR` | 500 | Lỗi không lường trước. | Hiện `request_id` và đề nghị báo lại. | Đã có lỗi không lường trước. Vui lòng báo đơn vị vận hành kèm mã truy vết. |

**Nhóm ràng buộc cơ sở dữ liệu.** Chín mã sau được sinh từ trigger và ràng buộc ở cơ sở dữ liệu, không từ kiểm tra ở tầng ứng dụng: `CASE_TYPE_INCOMPATIBLE`, `CASE_PARTIAL_SCOPE_REQUIRED`, `CASE_PARTIAL_SCOPE_UNDEFINED`, `CASE_PARTIAL_AREA_EXCEEDED`, `CASE_LEASE_TERM_EXCEEDS_LAND_TERM`, `CASE_INHERITANCE_SHARE_INVALID`, `CASE_PARTY_ROLE_MISSING`, `CASE_TYPE_DETAIL_MISSING`, `COMPATIBILITY_MATRIX_NOT_LOADED`.

Tầng ứng dụng **vẫn kiểm trước** để giao diện báo lỗi sớm, nhưng phán quyết cuối là ở cơ sở dữ liệu: hai hồ sơ nộp đồng thời ở hai phiên khác nhau là trường hợp có thật và kiểm ở tầng ứng dụng theo kiểu đọc rồi ghi sẽ để lọt (xem [nghiệp vụ](01-nghiep-vu.md) mục 3.4).

Quy tắc bắt buộc cho chín mã này:

| Mã | Quy tắc |
|---|---|
| QT-ER1 | Phản hồi **bắt buộc** có trường `reason` chứa **nguyên văn** chuỗi lý do do cơ sở dữ liệu trả về. Không được tóm lược, không được dịch lại, không được bỏ. Nguồn: thông điệp của `RAISE EXCEPTION` trong trigger, hoặc cột `transaction_type_compatibility.reason` khi cặp hình thức bị chặn. |
| QT-ER2 | `message` là câu tiếng Việt có dấu do tầng API viết cho người dùng, ánh xạ một-một từ `code`. Không ghép chuỗi cơ sở dữ liệu vào `message`, vì chuỗi đó không dấu và chứa tên bảng, tên cột. |
| QT-ER3 | Tầng API ánh xạ `SQLSTATE` và chuỗi lý do sang `code`. Không nhận ra được thì trả `INTERNAL_ERROR` kèm `reason` nguyên văn, **không** trả một mã trong chín mã trên cho chắc. |
| QT-ER4 | Mỗi lần trả một trong chín mã này ghi nhật ký kỹ thuật kèm `request_id` và `reason`. Không ghi vào `audit_log`: đây là thao tác bị chặn, không phải quyết định hành chính. |

**Ánh xạ lỗi cơ sở dữ liệu dùng chung** (đề xuất của tài liệu, task T2.C3 theo báo cáo T2.6; thư viện dùng chung `libs/` hiện thực một lần cho mọi service). Ngoài chín mã trên, lỗi ràng buộc thường gặp ánh xạ theo `SQLSTATE` như sau, áp sau khi đã thử khớp chín mã:

| `SQLSTATE` | Tên | Mã trả | Ghi chú |
|---|---|---|---|
| `23505` | `unique_violation` | `409 CONFLICT_DUPLICATE` | Trùng khoá duy nhất. Không đưa tên ràng buộc vào `message`. |
| `23503` | `foreign_key_violation` | `400 VALIDATION_FAILED` | Tham chiếu tới đối tượng không tồn tại. |
| `23514` | `check_violation` | `400 VALIDATION_FAILED` | Vi phạm `CHECK` không thuộc chín mã; `reason` nguyên văn tên ràng buộc. |
| `23502` | `not_null_violation` | `400 VALIDATION_FAILED` | Thiếu trường bắt buộc mà tầng ứng dụng chưa chặn. |
| `23000`, `P0001` | `integrity_constraint_violation`, `raise_exception` | theo chuỗi lý do, không nhận ra thì `500 INTERNAL_ERROR` | Trigger chặn (bảng bất biến, chỉ thêm). Theo `QT-ER3`. |
| `40001`, `40P01` | `serialization_failure`, `deadlock_detected` | thử lại trong service, hết lượt thì `409 CONFLICT_STALE_VERSION` | |
| `42501` | `insufficient_privilege` | thông điệp chính sách hàng ("row-level security") thì `403 DATA_SCOPE_DENIED`; `42501` khác (thiếu `GRANT`, không được `SET ROLE`) thì `403 PERMISSION_DENIED` | Đề xuất của tài liệu, thống nhất ở task T2.C4 theo [phân quyền](06-phan-quyen.md) mục 3.3 (thư viện đặt biến phiên) và [phi chức năng](10-phi-chuc-nang.md) mục cấu hình cụm PostgreSQL; bản trước của dòng này (T2.C3) ghi `500 INTERNAL_ERROR`, mâu thuẫn hai chương đó và hành vi hiện có của `libs/`. Chính sách hàng `RLS-04` chặn ghi của công dân là trường hợp có thật của người gọi (ghi ngoài phạm vi chủ thể), không phải lỗi cấu hình. PostgreSQL không có `SQLSTATE` riêng cho chính sách hàng, nên phân biệt bằng thông điệp tiếng Anh của máy chủ; cụm phải giữ tham số lc_messages mặc định, đổi đi thì lỗi chính sách hàng rơi về `PERMISSION_DENIED` (vẫn 403, vẫn chặn). |

**Ràng buộc của `transaction` V007** (đề xuất của tài liệu, task T2.C13; luật phân biệt `rejected`/`returned` là ràng buộc đã chốt, cách ánh xạ là đề xuất). Áp trước dòng `23514` chung ở bảng trên, khớp theo tên ràng buộc (`ConstraintName`) hoặc, với trigger không mang tên ràng buộc, theo đoạn đầu cố định của thông điệp:

| Đối tượng CSDL | `SQLSTATE` | Khi nào gặp | Mã trả |
|---|---|---|---|
| `chk_reject_not_return_group` (`reject_reason`) | `23514` | `PUT /admin/reject-reasons/{code}` bật lại mẫu `supplement_expired` | `400 VALIDATION_FAILED`, `details` `[{"field": "is_active", "issue": "return_group"}]`, `reason` nguyên văn tên ràng buộc. Hiện `libs/` trả `400 VALIDATION_FAILED` với `field` là tên ràng buộc, `issue` `check_violation` (đúng mã, khác `details`) |
| `trg_csh_reject_reason_active` (hàm `guard_reject_reason_active`, thông điệp bắt đầu bằng `case_state_history: ly do tu choi`) | `23514` | Mẫu lý do bị ngừng dùng giữa lúc service kiểm (`QT-AC10a`) và lúc ghi | `422 CASE_REJECT_REASON_REQUIRED`, `details` `[{"field": "reject_reason_code", "issue": "inactive"}]`, cùng dạng với kiểm ở tầng ứng dụng của `QT-AC10a`. Hiện `libs/` trả `400 VALIDATION_FAILED` `field` `constraint` vì trigger không mang tên ràng buộc |
| `chk_csh_reject_to_rejected`, `chk_csh_return_to_returned`, `chk_csh_returned_not_reject` (`case_state_history`) | `23514` | Chỉ khi service tự ghi sai hình dạng dòng lịch sử (lỗi lập trình, người gọi không gây ra được) | `500 INTERNAL_ERROR`, `reason` nguyên văn tên ràng buộc (theo tinh thần `QT-ER3`), ghi nhật ký kỹ thuật. Hiện `libs/` trả `400 VALIDATION_FAILED` |

Việc còn lại: `libs/dotnet/Gddd.Errors/DatabaseConstraintErrors.cs` (và `libs/go/apperr/pgerr` nếu service Go ghi các bảng này; hiện không có) thêm ba nhánh trên kèm kiểm thử trên PostgreSQL thật.

**Lỗi qua gRPC nội bộ.** Khi một service trả lỗi cho service khác qua gRPC, mã ở bảng trên đi trong `google.rpc.ErrorInfo.reason` (domain `gddd-cantho`), `reason` của nhóm ràng buộc cơ sở dữ liệu đi trong `ErrorInfo.metadata["db_reason"]`, lỗi theo trường đi trong `google.rpc.BadRequest`; mã gRPC chọn theo ngữ nghĩa chuẩn của gRPC. Quy ước và bảng ánh xạ đầy đủ ở [`contracts/proto/LOI.md`](../contracts/proto/LOI.md). Đây là **đề xuất của tài liệu** (task T1.C3), bản Technical Design không quy định; `CẦN CHỐT: T0.5-GO-MODULE` cho tên domain.

### 1.6 Idempotency

Bắt buộc header `Idempotency-Key` (chuỗi UUID v4 hoặc ULID, tối đa 64 ký tự) cho:

| Đường dẫn | Lý do |
|---|---|
| `POST /api/v1/cases` | Tránh tạo hai hồ sơ nháp khi mạng chậm, người dùng bấm hai lần. |
| `POST /api/v1/cases/{id}/submit` | Gửi hồ sơ là mốc bắt đầu đếm thời hạn, không được lặp. |
| `POST /api/v1/payment-orders` | Tránh hai đơn nộp cho cùng khoản. |
| `POST /api/v1/payment-orders/{id}/transactions` | Tránh nộp tiền hai lần. |
| `POST /api/v1/admin/cases/{id}/approve` và `/reject` | Quyết định pháp lý, không được lặp. |
| `POST /api/v1/admin/restrictions` | Tránh ghi trùng văn bản ngăn chặn. |
| `POST /api/v1/admin/escrow/{id}/movements` | Biến động tiền, không được lặp. |
| `POST /api/v1/admin/cases/{id}/start-registration`, `/complete-registration`, `POST /api/v1/admin/escrow/{id}/dispute/close` | Chuyển bước đăng ký và ghi nhận căn cứ đóng tranh chấp, không được lặp. Thêm ở task T3.C1 (đề xuất). |
| `POST /api/v1/complaints` | Tránh gửi trùng văn bản. |
| `POST /api/v1/admin/users` | Tránh tạo hai tài khoản cán bộ. Thêm ở task T2.C3 (báo cáo T2.2c). |
| `POST /api/v1/me/privacy-requests`, `POST /api/v1/me/deletion-request` | Thời hạn 72 giờ tính từ lần nhận đầu; không sinh hai yêu cầu. |
| `POST /api/v1/me/parcels/reconcile-request` | Không xếp hai yêu cầu đối chiếu cho cùng lần bấm. Thêm ở task T2.C3. |
| `POST /api/v1/signing-requests`, `POST /api/v1/admin/signing-requests` | Không gửi hai lời mời ký xuống thiết bị người ký cho cùng lần bấm. Thêm ở task T2.C11 (đề xuất); ngoài khoá này còn quy tắc một yêu cầu `pending` cho cùng người ký và mã băm (`QT-SR4`). |
| `POST /api/v1/admin/signer-bindings` | Không khai hai lần cùng một chứng thư. Thêm ở task T2.C11 (đề xuất). |

**Nhận tuỳ chọn** (đề xuất của tài liệu, task T2.C13, từ báo cáo V2 lần 4): `POST /api/v1/admin/cases/{id}/receive` nhận `Idempotency-Key` nhưng không bắt buộc (`QT-RC1` ở mục 3.6). Có khoá thì áp đúng hành vi dưới đây; không có khoá thì `If-Match` cùng cạnh trạng thái một chiều `submitted → received` đã chặn xử lý trùng.

Hành vi: lưu khoá cùng băm của thân yêu cầu trong 24 giờ.

| Tình huống | Kết quả |
|---|---|
| Khoá mới | Xử lý bình thường, trả 201. |
| Cùng khoá, cùng thân yêu cầu, lần trước đã thành công | Trả 200 kèm đúng thân phản hồi lần đầu, header `Idempotent-Replay: true`. Không tạo bản ghi mới. |
| Cùng khoá, cùng thân yêu cầu, lần trước đang xử lý | Trả 409 `CONFLICT_DUPLICATE` kèm `Retry-After: 2`. |
| Cùng khoá, thân yêu cầu khác | Trả 409 `IDEMPOTENCY_KEY_REUSED`. |
| Thiếu khoá | Trả 400 `IDEMPOTENCY_KEY_REQUIRED`. |

Ngoại lệ về thân phản hồi phát lại (đề xuất của tài liệu, task T2.C2 theo báo cáo T2.2): phản hồi có
bí mật dùng một lần — `one_time_password` của `POST /api/v1/admin/users` và
`POST /api/v1/admin/users/{id}/reset-password` — **không** lưu cùng khoá chống lặp và **không** có trong
bản phát lại; bản phát lại giữ mọi trường khác, thêm `one_time_password_redelivered: false`. Lần xử lý đầu trả `one_time_password_redelivered: true` (task T2.C3: trường có mặt ở cả hai, lược đồ `OfficerAccountCreateResult` và `PasswordResetResult`). Muốn mật
khẩu tạm mới thì gọi lại `reset-password` với khoá mới. Lý do: lưu mật khẩu tạm 24 giờ trong kho khoá
chống lặp là lưu bí mật dạng rõ ngoài Keycloak.

### 1.7 Giới hạn tần suất

Giới hạn tần suất **do API Gateway thực thi**, không do service; xem mục 1.9 quy tắc `QT-GW2`. Bộ đếm đặt trong Redis. Khoá đếm: với người đã đăng nhập là `citizen_id` hoặc `officer_id`; với khách là băm của địa chỉ IP.

**Giới hạn của gateway đang dựng (task T1.9, đề xuất Apache APISIX bản mã nguồn mở, `infra/gateway/README.md`).** Bản trước của mục này ghi "đếm theo cửa sổ trượt" và đặt hai mức đồng thời cho mã xác minh. Plugin `limit-count` của APISIX bản mã nguồn mở đếm theo **cửa sổ cố định**, và mỗi tuyến chỉ gắn **một** `limit-count`, nên: (1) đầu và cuối hai cửa sổ liền nhau có thể lọt tới gần gấp đôi ngưỡng trong một khoảng ngắn; (2) mức 200 yêu cầu mỗi giờ của `GET /verification-codes/{verification_code}` chưa thực thi, chỉ mức 20 mỗi phút (`CẦN CHỐT: T1.9-VERIFY-HOURLY`); (3) người đã đăng nhập vẫn đếm theo băm IP (`CẦN CHỐT: T2.1-RL-KEY`). Chấp nhận cửa sổ cố định và một mức mỗi tuyến, hay viết plugin riêng cho cửa sổ trượt và hai mức: `CC-130` ở [việc cần chốt](12-viec-can-chot.md). Tới khi chốt, bảng dưới là ngưỡng mục tiêu; ngưỡng 20 mỗi phút vẫn thực thi.

| Nhóm đường dẫn | Giới hạn | Lý do |
|---|---|---|
| Tra cứu công khai (`GET /listings`, `/parcels/{parcel_code}`, `/land-prices`) | 120 yêu cầu mỗi phút cho mỗi IP | Chịu được người dùng thật, chặn thu thập dữ liệu hàng loạt. |
| Tile bản đồ (`GET /tiles/**`) | 600 yêu cầu mỗi phút cho mỗi IP | Một lần kéo bản đồ sinh nhiều tile. |
| Đăng nhập VNeID (`POST /auth/vneid/**`) | 10 yêu cầu mỗi phút cho mỗi IP | Chống thử lại hàng loạt. |
| Đăng nhập cán bộ (trang của realm cán bộ trên Keycloak) | Cấu hình chống dò của Keycloak, không phải giới hạn của API sàn | Theo D-08 sàn không nhận mật khẩu cán bộ. Ngưỡng 5 lần sai liên tiếp (`AC-035`, tính cả yếu tố thứ hai) đặt ở realm cán bộ; gateway cụm quản trị giới hạn thêm theo IP (đề xuất, đoạn "Đếm lượt đăng nhập cán bộ" dưới bảng). |
| Yêu cầu ký từ xa (`POST /signing-requests`, `POST /admin/signing-requests`) | 10 yêu cầu mỗi phút cho mỗi người ký (đề xuất, task T2.C11; khoá đếm theo `T2.1-RL-KEY`) | Mỗi lần tạo là một lời mời ký đẩy xuống thiết bị người ký và một lượt gọi nhà cung cấp. |
| Thăm dò yêu cầu ký (`GET /signing-requests/{id}`, `GET /admin/signing-requests/{id}`) | 60 yêu cầu mỗi phút cho mỗi người ký (đề xuất, task T2.C11) | Client thăm dò theo `poll_after_seconds` (đề xuất 2 giây) tới khi có trạng thái cuối. |
| Tra cứu mã xác minh công khai (`GET /verification-codes/{code}`) | 20 yêu cầu mỗi phút và 200 yêu cầu mỗi giờ cho mỗi IP | Endpoint công khai duy nhất đọc dữ liệu nhật ký; API sổ cái công khai chỉ đọc `blockchain_anchor` đã lọc (mục 3.13b). Chống dò quét: xem mục 3.16. |
| Sổ cái công khai (`GET /ledger/anchors`, `GET /ledger/anchors/{tx_hash}`) | 60 yêu cầu mỗi phút cho mỗi IP (nhóm `public-ledger`, biến `GATEWAY_RL_PUBLIC_LEDGER_PER_MIN`, đặt 60) | Tra cứu công khai của màn C-23; chỉ đọc lô Besu đã xác nhận với bộ trường công khai đã lọc (mục 3.13b). |
| Tải tệp (`POST /cases/{id}/documents`) | 30 yêu cầu mỗi giờ cho mỗi công dân | |
| Kết xuất (`POST /admin/exports`) | 10 yêu cầu mỗi giờ cho mỗi cán bộ | |
| Mặc định cho mọi đường dẫn đã đăng nhập | 300 yêu cầu mỗi phút | |

Khi vượt: HTTP 429, `RATE_LIMITED`, header `Retry-After` (giây) và `X-RateLimit-Remaining`.

**Khoá đếm theo chủ thể cho tuyến đã đăng nhập** — đề xuất của tài liệu (task T3.C4, từ báo cáo V3 ghi nhận G-04; mã `T2.1-RL-KEY`, chờ `CC-220`). Gateway hiện đếm mọi tuyến theo băm IP (`gddd_ip_hash`), kể cả tải tệp `POST /cases/{id}/documents` vốn ghi "cho mỗi công dân": mọi công dân sau cùng một IP (bộ phận một cửa cấp xã, mạng di động qua NAT) dùng chung 30 lượt mỗi giờ, và lượt nghiệm thu V3 bị `429` ở hồ sơ thứ chín. Đề xuất:

| Điểm | Nội dung |
|---|---|
| Tuyến áp dụng | Mọi tuyến bắt buộc đăng nhập có ngưỡng "cho mỗi công dân" hoặc "cho mỗi người ký" ở bảng trên: tải tệp, yêu cầu ký từ xa, thăm dò yêu cầu ký, mặc định 300 mỗi phút. Tuyến khách (tra cứu công khai, tile, đăng nhập VNeID, mã xác minh) giữ băm IP |
| Khoá | Định danh chủ thể nội bộ lấy từ token **đã kiểm chữ ký ở gateway** (`openid-connect` chạy trước `limit-count`): `citizen_id` với công dân, `officer_id` với cán bộ, đều là UUID của sàn, không phải số định danh cá nhân. Không đọc khoá từ header do client gửi. Token không hợp lệ thì `401` trước khi đếm, không rơi về đếm theo IP |
| Trần theo IP | Mỗi tuyến APISIX chỉ gắn một `limit-count` (`CC-130`), nên đổi khoá sang chủ thể thì mất trần theo IP trên tuyến đó. Một người có nhiều phiên vẫn dùng chung một hạn mức vì khoá là chủ thể, không phải phiên |
| Hiện thực | `infra/gateway` (task hạ tầng): `limit-count` với `key_type: var` trên biến chứa chủ thể do gateway đặt sau khi kiểm token. Không sửa service |

**Đếm lượt đăng nhập cán bộ** — đề xuất của tài liệu (task T2.C11, từ báo cáo V2 lần 2 ghi nhận G7), chờ `CC-130` và `T2.1-RL-KEY`. "Trang đăng nhập" ở bảng trên là hai nhóm đường dẫn của realm cán bộ: `/realms/officers/protocol/openid-connect/auth` và `/realms/officers/login-actions/*`. Bản đầu (T2.18) đếm mọi yêu cầu `GET`, `POST` tới hai nhóm này, 20 mỗi 15 phút mỗi IP; một lượt đăng nhập đủ hai yếu tố tốn 4 yêu cầu (`GET` trang, `POST` mật khẩu, `GET` và `POST` bước yêu cầu thêm), nên một IP chỉ đăng nhập được 5 lượt mỗi 15 phút, và ở cơ quan dùng chung IP qua NAT đó là trần của cả cơ quan. Từ T2.C11:

| Nhóm | Đếm vào giới hạn đăng nhập | Giới hạn |
|---|---|---|
| `POST /realms/officers/login-actions/authenticate`, `POST /realms/officers/login-actions/reset-credentials` | Có: đây là nơi gửi mật khẩu, mã TOTP và yêu cầu đặt lại mật khẩu, tức nơi dò được | **60 yêu cầu mỗi 15 phút cho mỗi IP** (đề xuất; một lượt đăng nhập đủ hai yếu tố tốn 2 yêu cầu, nên khoảng 30 lượt mỗi IP mỗi 15 phút) |
| `GET` mọi đường dẫn `/protocol/openid-connect/auth` và `/login-actions/*`; `POST /login-actions/required-action` (đăng ký TOTP sau khi đã qua mật khẩu) | Không | Nhóm `anonymous-other` theo IP (mặc định của cụm quản trị) |
| Endpoint token `/realms/officers/protocol/openid-connect/token` (đổi mã, làm mới token, `client_credentials`), discovery, JWKS, logout, tài nguyên tĩnh | Không | Nhóm `anonymous-other` theo IP. Realm cán bộ tắt cấp token bằng mật khẩu (`directAccessGrantsEnabled: false`) nên endpoint token không dùng để dò mật khẩu |

Chống dò theo từng tài khoản vẫn do Keycloak (5 lần sai, `AC-035`); giới hạn theo IP chỉ chặn dò trải trên nhiều tài khoản. Số 60 là đề xuất, chưa có số liệu số cán bộ sau một IP; ngưỡng thật thuộc `CC-130`.

### 1.8 Header chung

| Header | Hướng | Nghĩa |
|---|---|---|
| `Authorization: Bearer <token>` | gửi | Token truy cập. |
| `Idempotency-Key` | gửi | Theo mục 1.6. |
| `If-Match: "<version>"` | gửi | Khoá lạc quan cho `PATCH` và `PUT`. Thiếu thì trả `VALIDATION_FAILED`. Ngoại lệ (đề xuất của tài liệu, task T1.C6): `PUT /api/v1/me/saved-listings/{listing_id}` không nhận `If-Match`, vì bảng `saved_listing` không có cột `version`, bản ghi chỉ do chính công dân đó sửa, và PUT ở đây là thao tác tạo hoặc cập nhật idempotent. |
| `X-Request-Id` | gửi, nhận | Mã truy vết. Client tự sinh thì server dùng lại; không có thì server sinh. |
| `ETag: "<version>"` | nhận | Giá trị `version` của bản ghi. |
| `X-RateLimit-Limit`, `X-RateLimit-Remaining`, `Retry-After` | nhận | Giới hạn tần suất. |
| `Idempotent-Replay: true` | nhận | Phản hồi là bản phát lại của lần gọi trước. |
| `Deprecation`, `Sunset` | nhận | Phiên bản API sắp ngừng. |

### 1.9 API Gateway: việc của gateway và việc của service

Kiến trúc hệ thống là **microservices** gồm chín service (xem [kiến trúc](02-kien-truc.md)): `identity-service`, `land-parcel-service`, `transaction-service`, `pricing-service`, `blockchain-service`, `notification-service`, `reporting-service`, `document-service`, `integration-gateway`. **Mọi API công khai của sàn đều đi qua một API Gateway đặt trước chín service đó**; không có service nào được phơi trực tiếp ra ngoài, kể cả trong mạng cơ quan.

Nền tảng gateway: **Kong hoặc Apache APISIX**. `[CẦN CHỐT]` Chọn Kong hay Apache APISIX. Hai nền tảng tương đương về bốn chức năng mà đặc tả này cần (xác thực, giới hạn tần suất, định tuyến, ghi nhật ký), nên quyết định phụ thuộc năng lực vận hành của đơn vị quản trị hạ tầng và điều kiện giấy phép, không phụ thuộc đặc tả API. Ai trả lời: đơn vị vận hành hạ tầng cùng Sở Nông nghiệp và Môi trường, trước khi khởi công hạ tầng. Đặc tả API không phụ thuộc lựa chọn này: mọi quy tắc dưới đây viết theo chức năng, không theo tên sản phẩm.

Hai cụm gateway tách nhau, không dùng chung một cụm: cụm **công khai** phục vụ `/api/v1/**` không có tiền tố `admin`, cụm **quản trị** phục vụ `/api/v1/admin/**` và chỉ nhận lưu lượng từ dải IP mạng cơ quan (mục 2.2). Đường dẫn `admin` không bao giờ được khai báo trên cụm công khai; đây là cấu hình định tuyến, không phải một điều kiện kiểm trong mã nghiệp vụ.

**Phân chia trách nhiệm.** Mỗi dòng dưới đây chỉ được cài ở đúng một phía. Cài cả hai phía là đặc tả trùng, và là nguyên nhân của lỗi khó truy: hai lớp đếm hai bộ đếm khác nhau, hai lớp từ chối với hai dạng lỗi khác nhau.

| Việc | Do gateway lo | Do service lo |
|---|---|---|
| Kết thúc TLS, chứng thư máy chủ, HSTS | Có | Không |
| Định tuyến đường dẫn tới service (bảng ở dưới) | Có | Không |
| Kiểm chữ ký và thời hạn của token truy cập, từ chối theo mã ở mục 1.5: thiếu token hoặc token hết hạn trả `401 AUTH_REQUIRED`, token sai chữ ký, sai realm hoặc đã thu hồi trả `401 AUTH_TOKEN_INVALID`. Nền tảng gateway không tách được hai nhánh thì trả `AUTH_REQUIRED` cho cả hai (đề xuất, task T1.C6; gateway của task T1.9 đang làm vậy); client xử lý hai mã như nhau ở bước đầu: làm mới token, không được thì đăng nhập lại | Có | Không |
| Phát hành, làm mới, thu hồi token; luồng VNeID; luồng đăng nhập cán bộ và yếu tố thứ hai | Không | `identity-service` (mục 2.1, 2.2) |
| Kiểm **mã quyền** và **phạm vi dữ liệu** của người gọi trên từng bản ghi | Không | Service sở hữu dữ liệu, theo [phân quyền](06-phan-quyen.md) mục 7.1 |
| Giới hạn tần suất theo bảng ở mục 1.7, sinh `429 RATE_LIMITED` kèm `Retry-After`, `X-RateLimit-Limit`, `X-RateLimit-Remaining` | Có | Không |
| Giới hạn dải IP cho cụm quản trị | Có | Không |
| Ngoại lệ định tuyến của cụm quản trị: hai danh mục công khai `/admin-units`, `/land-types` cũng khai trên cụm quản trị (tuyến `admin-public-catalogs`, không đòi token, vẫn sau giới hạn dải IP của cụm) để cổng quản trị đọc cùng nguồn. Đề xuất của tài liệu, task T3.C2, theo hiện thực T3.6. Hướng ngược lại (`/admin/**` trên cụm công khai) vẫn cấm | Có | Không |
| Danh sách IP nguồn được phép của webhook (`/webhooks/payment-gateway`; mục 4.1 "chữ ký trên thân yêu cầu, danh sách IP nguồn"): gateway thực thi bằng danh sách cho phép, cấu hình theo biến môi trường của cụm công khai; kiểm chữ ký vẫn là việc của `integration-gateway`. Dải thật do bên gửi cung cấp: `CC-16` (mã `T3.6-WEBHOOK-PAYMENT-CIDR` trong cấu hình gateway). Đề xuất của tài liệu, task T3.C2 | Có | Kiểm chữ ký (`integration-gateway`) |
| Chặn theo IP sau khi dò quét mã xác minh (`QT-VC5`) | Có, thực thi chặn | `blockchain-service` phát tín hiệu và sinh cảnh báo bảo mật |
| Sinh và truyền `X-Request-Id` khi client không gửi | Có | Dùng lại, không sinh mới |
| Ghi nhật ký truy cập ở mức yêu cầu: thời điểm, đường dẫn, mã trạng thái, thời gian xử lý, băm của IP, `X-Request-Id` | Có | Không |
| Ghi bản ghi kiểm toán nghiệp vụ (sự kiện `audit.entry_recorded` vào `outbox_event` của chính service, cùng giao dịch với thay đổi nghiệp vụ), ghi `integration_call_log` | Không | Service thực hiện hành động |
| Ghi `audit_log`, chuỗi băm và mốc lên sổ cái từ sự kiện `audit.entry_recorded` | Không | `blockchain-service` (mục 4.2 QT-E5) |
| Khoá lạc quan `If-Match` và `ETag`, idempotency theo mục 1.6 | Không | Service sở hữu dữ liệu |
| Kiểm hợp lệ thân yêu cầu, quy tắc nghiệp vụ, mã lỗi nghiệp vụ ở mục 1.5 | Không | Service sở hữu dữ liệu |
| Ngắt mạch (circuit breaker) khi gọi hệ thống ngoài | Không | `integration-gateway`, xem [tích hợp](05-tich-hop.md) mục 5.9 |

Hai quy tắc đi kèm bảng trên:

| Quy tắc | Nội dung |
|---|---|
| QT-GW1 | Gateway **không** đọc mã quyền và **không** đọc phạm vi dữ liệu. Gateway chỉ trả lời câu hỏi "token này có thật và còn hạn không"; câu hỏi "người này được làm việc này trên bản ghi này không" do service trả lời. Hệ quả: một đường dẫn đã qua gateway vẫn có thể trả `403 PERMISSION_DENIED`, và điều đó là đúng thiết kế. |
| QT-GW2 | Service **không** tự cài giới hạn tần suất cho lưu lượng đến từ gateway. Bộ đếm Redis ở mục 1.7 là bộ đếm của gateway, một bộ duy nhất cho toàn hệ thống. Ngưỡng riêng trong một service chỉ áp cho lời gọi nội bộ giữa các service, và không trả `429` ra ngoài. |

**Bảng định tuyến.** Nhóm đường dẫn ứng với service xử lý. Đây là bảng cấu hình gateway, không phải một API. Chín service là **theo bản chốt**; việc gán từng nhóm đường dẫn cho service là **đề xuất của tài liệu**, theo nguyên tắc ở [kiến trúc](02-kien-truc.md) mục 3.2: service nào sở hữu bảng dữ liệu thì service đó phục vụ đường dẫn của nhóm dữ liệu ấy. Cột "Nguồn" cho biết dòng nào có từ trước, dòng nào thêm hay sửa ở task T0.7. Bảng này là nguồn mà `contracts/openapi/kiem-tra-openapi.py` đọc để kiểm mỗi đường dẫn nằm đúng tệp service.

| Nhóm đường dẫn | Service | Nguồn |
|---|---|---|
| `/auth/**`, `/me/**`, `/admin/users/**`, `/admin/roles`, `/admin/access-reviews`, `/admin/access-reviews/**` (thêm ở task T2.C5) | `identity-service` | Bảng trước T0.7. Bỏ ba mẫu không khớp đường dẫn nào: nhóm xác thực cán bộ dưới `admin/auth` (bỏ theo D-08, cán bộ đăng nhập trên trang của Keycloak, mục 2.2), `authorizations` (uỷ quyền nằm ở `/me/delegations`), `admin/sessions` (phiên nằm ở `/admin/me/sessions` và `/admin/users/{id}/sessions`) |
| `/.well-known/jwks.json`, `/admin/me/**`, `/admin/registry-branches`, `/admin/privacy-requests/**`, `/admin/auth/logout` (thêm ở task T3.C0, `QT-SS10`), `/admin/delegations/{id}/verify` (đề xuất của tài liệu, luồng uỷ quyền công dân `QT-ID7`, `QT-ID8`) | `identity-service` | Đề xuất, thêm ở T0.7 (trước ở tệp định tuyến bổ sung của T0.6). `identity-service` sở hữu `registry_branch`, `data_subject_request`, `delegation`, phiên cán bộ. `/admin/auth/logout` chỉ thu hồi phiên, không phải nhóm đăng nhập `admin/auth` đã bỏ theo D-08; `/admin/delegations/{id}/verify` xác nhận văn bản công chứng của uỷ quyền do `identity-service` sở hữu |
| `/parcels/**`, `/admin/parcels/**`, `/admin/restrictions/**`, `/tiles/admin-units/**`, `/tiles/planning/**`, `/admin/admin-units/**` | `land-parcel-service` | Bảng trước T0.7. Bỏ mẫu `restrictions` phía công dân (không có đường dẫn). `/tiles/**` tách theo lớp, xem ba dòng đề xuất dưới và đoạn "Tile bản đồ" sau bảng. `/admin/admin-units` (mẫu `/admin/admin-units/**` gồm cả đường gốc) là danh mục phường, xã của cụm quản trị, cùng nguồn `admin_unit` với `/admin-units` công khai (task T3.C0, mục 3.15) |
| `/tiles/parcels/**`, `/admin-units`, `/land-types` | `land-parcel-service` | Đề xuất của tài liệu, thêm ở T1.C6: lớp hình học thửa (`land_parcel`, `parcel_geometry`), danh mục phường xã (`admin_unit`) và loại đất (`land_type`) công khai. `/admin-units` là đường dẫn công khai, không thuộc nhóm `/admin/**` của cụm quản trị |
| `/me/parcels/**`, `/map/**` | `land-parcel-service` | Đề xuất, sửa ở T0.7. Thửa của công dân đọc từ `land_parcel`, `parcel_owner` do `land-parcel-service` sở hữu; trước đây nằm trong `/me/**` của `identity-service`, lệch với bảng sở hữu dữ liệu |
| `/cases/**`, `/admin/cases/**`, `/listings/**`, `/admin/listings/**`, `/admin/verifications/**`, `/complaints/**`, `/admin/complaints/**` | `transaction-service` | Bảng trước T0.7 |
| `/payment-orders/**`, `/admin/escrow/**`, `/admin/reconciliations/**`, `/admin/workload/**`, `/transaction-type-compatibility` | `transaction-service` | Đề xuất, thêm ở T0.7 (trước ở tệp định tuyến bổ sung). `transaction-service` sở hữu `payment_order`, `escrow_deposit`, `treasury_reconciliation`, `case_assignment`, `transaction_type_compatibility` |
| `/me/receipts/**`, `/me/saved-listings/**`, `/me/parcels/{parcel_code}/allowed-case-types`, `/admin/parcels/{id}/allowed-case-types`, `/tiles/listings/**` | `transaction-service` | Đề xuất, sửa ở T0.7 cho khớp bảng sở hữu dữ liệu: biên lai từ `payment_transaction`, tin đã lưu `saved_listing`, lớp tin rao bán từ `listing`, hình thức được phép tính từ `transaction_type_compatibility` và hồ sơ đang mở; cả năm thuộc `transaction-service`. Trước đây ba nhóm đầu nằm ở `identity-service`, hai nhóm sau ở `land-parcel-service` |
| `/land-prices/**`, `/admin/land-prices/**`, `/admin/k-coefficients/**` | `pricing-service` | Bảng trước T0.7 |
| `/tiles/price-zones/**` | `pricing-service` | Đề xuất, sửa ở T0.7: lớp vùng giá đọc `land_price_zone` của `pricing-service`; trước đây gộp trong `/tiles/**` của `land-parcel-service` |
| `/verification-codes/{code}`, `/admin/anchors` | `blockchain-service` | Bảng trước T0.7 |
| `/admin/ledger/**` | `blockchain-service` | Đề xuất, thêm ở T0.7 (trước ở tệp định tuyến bổ sung) |
| `/ledger/**` | `blockchain-service` | Đề xuất của tài liệu (thiết kế Sổ cái minh bạch, 2026-12-18, sau khi chủ dự án đồng ý mở lại giới hạn công khai `tx_hash`/số khối): API công khai sổ cái đã lọc cho màn `C-23` (mục 3.13b); chỉ GET, đọc `blockchain_anchor` với `network = 'besu'` và `status = 'confirmed'`, chỉ trả bộ trường công khai |
| `/admin/audit-logs/**` | `blockchain-service` | Đề xuất của tài liệu, `[CẦN CHỐT]` (câu hỏi dưới bảng) |
| `/admin/templates/**`, `/admin/news/**`, `/news/**` | `notification-service` | Bảng trước T0.7. Bỏ mẫu `notifications` (không có đường dẫn). Từ task T4.C1 (đề xuất của tài liệu, `CC-152` còn mở) `/admin/templates/**` chỉ phục vụ **mẫu thông báo**; biểu mẫu hành chính ở `/admin/document-templates/**` (dòng `document-service`) |
| `/notifications/**`, `/admin/notifications/**` | `notification-service` | Đề xuất của tài liệu, thêm ở task T2.C2 (từ báo cáo T2.4): thông báo trong ứng dụng của chính người đăng nhập (mục 3.19a); `notification-service` sở hữu bảng `notification` |
| `/admin/reports/**`, `/admin/exports/**`, `/admin/periodic-reports/**` | `reporting-service` | Bảng trước T0.7. Bỏ mẫu `admin/statistics` (không có đường dẫn) |
| `/admin/dashboard`, `/admin/periodic-report-schedules/**` | `reporting-service` | Đề xuất, thêm ở T0.7 (trước ở tệp định tuyến bổ sung). `reporting-service` sở hữu `periodic_report_schedule` |
| `/market-prices/**` | `reporting-service` | Đề xuất của tài liệu, `[CẦN CHỐT]`: nguồn là ClickHouse do `reporting-service` truy vấn, nhưng theo nghiệp vụ giá có thể thuộc `pricing-service`. Ai trả lời: kiến trúc trưởng dự án |
| `/digitization-coverage` | `reporting-service` | Đề xuất của tài liệu, thêm ở task T1.C2 cho khối "Phạm vi triển khai" của trang chủ: số liệu tổng hợp theo địa bàn là việc của `reporting-service` (`QT-RP1`), cùng nguồn với khối số hoá của `/admin/dashboard`. Tử số đếm `land_parcel.is_digitized` qua dữ liệu đồng bộ sang kho báo cáo; mẫu số chờ D-07 và `CC-39` (câu hỏi về số liệu, không phải về định tuyến) |
| `/cases/{id}/documents/**`, `/admin/document-types/**` | `document-service` | Bảng trước T0.7. Bỏ mẫu `admin/documents` (không có đường dẫn). `/admin/document-types/**` gồm đường gắn/gỡ thời hạn lưu trữ cho loại giấy tờ thêm ở task T4.C6 (`QT-RT6b`) |
| `/case-procedures` | `transaction-service` | Đề xuất của tài liệu, thêm ở task T2.C3 (docs/07 mục 2, bảng endpoint còn thiếu mục 4): bước và thời hạn dự kiến theo hình thức, đọc `system_setting` do `transaction-service` sở hữu. Đường dẫn công khai |
| `/document-types` | `document-service` | Đề xuất của tài liệu, thêm ở task T2.C3 (cùng mục 4): thành phần hồ sơ theo hình thức, bảng `document_type` do `document-service` sở hữu. Đường dẫn công khai, khác `/admin/document-types` |
| `/signing-requests/**`, `/admin/signing-requests/**`, `/admin/signer-bindings/**` | `document-service` | Đề xuất của tài liệu, thêm ở task T2.C11 (báo cáo V2 lần 2, L4, L5; `CC-169`, `CC-176` còn mở): yêu cầu ký từ xa và gắn chứng thư (mục 3.6a). `document-service` sở hữu `signing_request`, `signer_certificate_binding` và đầu nối nhà cung cấp ký số. `/signing-requests` là đường dẫn của cụm công khai (công dân), hai nhóm sau của cụm quản trị |
| `/admin/integrations/**`, `/admin/sync-jobs/**`, `/admin/sync-errors/**`, `/webhooks/**` | `integration-gateway` | Bảng trước T0.7 |
| `/admin/settings/**`, `/admin/reject-reasons/**`, `/admin/transaction-type-compatibility/**` | `transaction-service` | Đề xuất của tài liệu, `[CẦN CHỐT]` (câu hỏi cấu hình dưới bảng). `transaction-service` sở hữu `system_setting`, `system_setting_history`, `reject_reason`, `transaction_type_compatibility` |
| `/admin/data-quality/**` | `reporting-service` | Đề xuất của tài liệu, `[CẦN CHỐT]` (cùng câu hỏi cấu hình). `reporting-service` sở hữu `data_quality_threshold` |
| `/admin/retention-policies/**`, `/admin/retention-due-items/**`, `/admin/retention-legal-holds/**` | `document-service` | Đề xuất của tài liệu, `[CẦN CHỐT]` (cùng câu hỏi cấu hình). Thay mẫu `admin/retention` của bản trước, mẫu đó không khớp đường dẫn nào. `document-service` sở hữu `retention_policy`, `retention_policy_history`, `retention_due_item`, `retention_legal_hold` (cờ giữ lại thêm ở task T4.C1) |
| `/admin/document-templates/**` | `document-service` | Đề xuất của tài liệu, thêm ở task T4.C1 (từ báo cáo T4.3; `CC-152` còn mở): biểu mẫu hành chính (`document_template`, `document_template_version`) do `document-service` sở hữu và đã có lệnh soạn, phát hành tách người; tách khỏi `/admin/templates/**` (mẫu thông báo, `notification-service`) để gateway không phải chuyển tiếp chéo service. Màn `A-15` gọi cả hai nhóm |

Đường dẫn của realm cán bộ và realm công dân trên Keycloak (trang đăng nhập, điểm cấp và làm mới token) không phải API của sàn và không có trong bảng: gateway chuyển thẳng tới Keycloak, cụm quản trị áp giới hạn dải IP cho realm cán bộ ([phân quyền](06-phan-quyen.md) mục 5.6).

**Trang của cổng web** (đề xuất của tài liệu, task T2.C13, hiện trạng từ task T2.23) cũng không phải API và không có trong bảng: mỗi cụm gateway là ingress cùng nguồn của một đơn vị web (cụm công khai cho `citizen-web`, cụm quản trị cho `admin-web`); tiền tố `/api`, `/realms`, `/resources` thuộc gateway, đường dẫn còn lại tới web; cụm công khai trả 404 cho `/admin/**`; gateway ghi đè `X-Forwarded-Host`, `X-Forwarded-Proto` và web dựng origin công khai từ đó. CORS không bật credentials vì web gọi API cùng nguồn. Quy tắc đầy đủ ở [kiến trúc](02-kien-truc.md) mục 2.1.

**Tile bản đồ.** Theo `ADR-010` ([kiến trúc](02-kien-truc.md)), ba lớp `/tiles/listings/**`, `/tiles/admin-units/**`, `/tiles/parcels/**` do **pg_tileserv** sinh trực tiếp từ hàm `geo_tile.*` trong `infra/geo-tile` (task T1.9); gateway đổi đường dẫn sang pg_tileserv, không đi qua service. Bảng trên vẫn ghi service sở hữu dữ liệu của từng lớp, vì service đó giữ hợp đồng (đường dẫn nằm trong tệp OpenAPI của nó), quyết định cột nào được công khai và chịu trách nhiệm khi dữ liệu sai. Hai lớp `/tiles/planning/**` và `/tiles/price-zones/**` chưa có hàm MVT: lớp quy hoạch chưa có bảng nguồn trong `db/` (`CẦN CHỐT: T1.9-PLANNING-LAYER`, `CC-139`), lớp vùng giá chưa có dữ liệu hình học và chưa chốt do pg_tileserv hay `pricing-service` sinh (`CẦN CHỐT: T1.9-PRICE-ZONE-LAYER`, `CC-140`); tới khi chốt, gateway chuyển hai lớp này tới service sở hữu theo bảng. Phản hồi của mọi lớp: `200` với `Content-Type: application/vnd.mapbox-vector-tile`, `z`, `x`, `y` là số nguyên.

`[CẦN CHỐT]` Cấu hình tập trung vào một `settings` service riêng hay mỗi service giữ nhóm khoá của mình. Ba dòng cấu hình trong bảng theo đề xuất "mỗi service giữ nhóm của mình" ở [kiến trúc](02-kien-truc.md) mục 3.3; `identity-service` giữ bảng `permission`. Ai trả lời: kiến trúc trưởng dự án.

`[CẦN CHỐT]` `/admin/audit-logs/**` do `blockchain-service` phục vụ hay do một `audit` service riêng. Bảng trên gộp nhật ký kiểm toán vào `blockchain-service` vì hai thứ dùng chung bảng `audit_log` và `blockchain_anchor`, nhưng bản chốt kiến trúc chỉ nêu chín service và không nêu service nhật ký riêng. Ai trả lời: kiến trúc trưởng dự án.

---

## 2. Xác thực và phân quyền

### 2.1 Luồng VNeID cho công dân

Không có đăng ký tài khoản bằng thư điện tử và mật khẩu. Không có luồng KYC riêng. Danh tính lấy từ VNeID mức 2.

**Theo bản chốt D-08** ([kế hoạch thực thi](13-ke-hoach-thuc-thi.md) mục 13.2): Keycloak tự host đứng giữa làm IdP môi giới, VNeID là nhà cung cấp danh tính duy nhất của realm công dân; realm công dân không có form mật khẩu, không tự đăng ký. Đề xuất của tài liệu: giữ nguyên hai đường dẫn `/api/v1/auth/vneid/authorize-url` và `/api/v1/auth/vneid/callback` làm lớp mỏng của `identity-service` trước Keycloak, để client không đổi khi đổi cấu hình IdP; `code` ở bước callback là mã của realm công dân, không phải mã của VNeID, và sàn không gọi thẳng VNeID.

```mermaid
sequenceDiagram
  autonumber
  actor CD as Công dân
  participant WEB as citizen-web
  participant API as identity-service
  participant KC as Keycloak (realm công dân)
  participant VNEID as VNeID (OIDC)
  CD->>WEB: Bấm "Đăng nhập bằng VNeID"
  WEB->>API: GET /api/v1/auth/vneid/authorize-url?redirect_uri=...
  API-->>WEB: authorize_url của realm công dân + state + code_challenge (PKCE S256) + kc_idp_hint=vneid
  WEB->>KC: Chuyển hướng tới authorize_url
  KC->>VNEID: Môi giới sang VNeID (IdP duy nhất của realm)
  CD->>VNEID: Xác thực trên ứng dụng VNeID
  VNEID-->>KC: Mã uỷ quyền VNeID, Keycloak đổi lấy định danh mức 2
  KC-->>WEB: Chuyển hướng về redirect_uri kèm code của realm, state
  WEB->>API: POST /api/v1/auth/vneid/callback {code, state, code_verifier}
  API->>KC: Đổi code lấy token ở điểm token của realm công dân
  KC-->>API: access_token, refresh_token, id_token (mang định danh VNeID)
  API->>API: Tạo hoặc cập nhật citizen; không lưu ảnh giấy tờ, không lưu sinh trắc
  API-->>WEB: access_token, refresh_token, trạng thái onboarding
```

Nếu `citizen.onboarding_completed_at` rỗng thì phản hồi có `requires_onboarding: true` và client đưa người dùng sang bước hoàn thiện hồ sơ (liên hệ và đồng ý xử lý dữ liệu). Trước khi hoàn thiện, công dân vẫn tra cứu được nhưng mọi `POST` nghiệp vụ trả `CONSENT_REQUIRED`.

**`redirect_uri` và đích quay lại** (đề xuất của tài liệu, task T2.C12, từ báo cáo V2 lần 3 lỗi L6: web gửi `/dang-nhap/xu-ly?quay_lai=...`, cấu hình Compose cho phép `/auth/callback`, `identity-service` so khớp tuyệt đối nên công dân không đăng nhập được).

| Quy tắc | Nội dung |
|---|---|
| QT-VR1 | Mỗi cổng công dân có **đúng một** `redirect_uri` đăng nhập: cổng web là `<origin của cổng công dân>/dang-nhap/xu-ly` (route xử lý quay về đã có ở [màn hình](07-man-hinh.md) `C-05`), **không có chuỗi truy vấn, không có phân đoạn `#`**. Compose (task T2.C13, theo topology ingress cùng nguồn của task T2.23, [kiến trúc](02-kien-truc.md) mục 2.1): `http://localhost:15485/dang-nhap/xu-ly`, tức origin của gateway công khai (`KC_WEB_ORIGIN` trong `.env.example`, đổi `GATEWAY_PUBLIC_HOST_PORT` thì đổi theo). `next dev` chạy độc lập ở cổng 3000 là một origin khác: gateway không bật CORS kèm credentials (`allow_credential: false`), nên trang ở cổng 3000 không gọi được API với `credentials: "include"` và **không đăng nhập được qua gateway**; muốn thử luồng đăng nhập thì dùng web dựng trong Compose (`make up-v2`). Bản trước của câu này (T2.C12) ghi `http://localhost:3000/dang-nhap/xu-ly` cho cả máy phát triển và Compose; giá trị đó không còn dùng. Ứng dụng điện thoại (Mốc 4) khai một giá trị riêng khi dựng; không dùng chung giá trị của web. Cùng một giá trị được khai ở ba nơi: cấu hình `identity-service` (`CitizenLogin:AllowedRedirectUris`), client của realm công dân trên Keycloak (Valid Redirect URIs, khớp tuyệt đối, không ký tự đại diện), và client web. |
| QT-VR2 | `GET /auth/vneid/authorize-url` so `redirect_uri` **khớp tuyệt đối** (từng ký tự, sau khi bỏ mã hoá phần trăm của tham số truy vấn) với một giá trị đã cấu hình; không so tiền tố, không bỏ qua chuỗi truy vấn. Không khớp: `400 VALIDATION_FAILED`, `details` `[{"field": "redirect_uri", "issue": "not_allowed"}]`. `identity-service` giữ `redirect_uri` cùng `code_verifier` theo `state` và dùng đúng giá trị đó khi đổi mã ở `POST /auth/vneid/callback` (OAuth 2.0 yêu cầu hai lần trùng nhau). |
| QT-VR3 | **Đích quay lại** (trang công dân đang mở trước khi bị chuyển sang `/dang-nhap`) **không** đi trong `redirect_uri`. Client lưu nó ở phía trình duyệt (`sessionStorage`) gắn với `state` vừa nhận, dùng một lần: khi `/dang-nhap/xu-ly` nhận `code`, `state`, client so `state` với giá trị đã lưu (chống giả mạo yêu cầu), gọi `callback`, rồi đọc và xoá đích quay lại. Chọn lưu phía client thay cho mang qua `state` phía máy chủ vì không đổi API, và đích quay lại không phải dữ liệu cần bảo vệ (là một đường dẫn của chính cổng). Tham số `quay_lai` chỉ còn dùng trên URL của trang `/dang-nhap` (chuyển hướng từ route cần đăng nhập, [màn hình](07-man-hinh.md) mục quy tắc chặn), không truyền sang Keycloak. |
| QT-VR4 | **Kiểm đích quay lại (chống chuyển hướng mở).** Chỉ nhận đường dẫn nội bộ của cổng công dân: bắt đầu bằng đúng một `/`, không bắt đầu bằng `//` hay `/\`, không chứa `\`, không chứa ký tự điều khiển, không có lược đồ (`http:`, `javascript:`...) hay máy chủ; sau khi phân tích bằng `new URL(path, origin)` thì `origin` phải trùng origin của cổng; dài tối đa 512 ký tự; không trỏ tới `/dang-nhap` và các route con của nó (tránh vòng lặp). Không đạt thì dùng `/tong-quan`. Kiểm hai lần: khi lưu (trang `/dang-nhap`) và khi dùng (`/dang-nhap/xu-ly`), vì `sessionStorage` sửa được từ trình duyệt. |
| QT-VR5 | Đề xuất của tài liệu (task T2.C13, từ báo cáo V2 lần 4 mục "đã biết": Valid Redirect URIs của cổng quản trị còn ký tự đại diện `/*`). **Cổng cán bộ** có đúng một `redirect_uri` đăng nhập và đúng một địa chỉ quay về sau đăng xuất, **cùng một giá trị**: `<origin cổng quản trị>/admin`, khớp tuyệt đối, không chuỗi truy vấn, không `#`, không ký tự đại diện. Web dùng đúng giá trị này cho cả hai (`GeoAIOT.LandExchange.Frontend/src/features/admin/auth/oidc.ts`: `redirectUri = ${origin}/admin`, `buildLogoutUrl` gửi `post_logout_redirect_uri` bằng chính `redirectUri`); trang `/admin` nhận `code`, `state` rồi đổi mã cùng nguồn qua gateway quản trị. Compose: `http://localhost:15486/admin` (`KC_ADMIN_WEB_ORIGIN`). Khai ở client `officer-portal` của realm cán bộ (Valid Redirect URIs và Valid Post Logout Redirect URIs). Đường quay về trong cổng quản trị sau đăng nhập giữ phía trình duyệt như `QT-VR3`, chỉ nhận đường dẫn bắt đầu bằng `/admin`. Hiện trạng: task T2.24 đã siết `infra/keycloak/realms/officers-realm.json` theo đúng giá trị này. |
| QT-VR6 | Đề xuất của tài liệu (task T2.C13). **Cổng công dân sau đăng xuất**: web không chuyển trình duyệt qua trang đăng xuất của Keycloak; nó gọi `POST /api/v1/auth/logout` (thu hồi phiên ở sàn và ở Keycloak bằng kênh máy chủ, `identity-service` gửi `refresh_token` tới endpoint logout của realm công dân), xoá cookie, rồi tự chuyển về trang chủ `/` (`GeoAIOT.LandExchange.Frontend/src/features/citizen/session/useCitizenSession.ts`). Vì vậy địa chỉ quay về sau đăng xuất không được dùng trong luồng hiện tại, nhưng client của realm công dân vẫn khai **đúng một** giá trị tuyệt đối: `<origin cổng công dân>/` (Compose: `http://localhost:15485/`), khớp tuyệt đối, không ký tự đại diện, để nếu sau này dùng đăng xuất qua trình duyệt thì không mở đường chuyển hướng tới đường dẫn tuỳ ý. Hiện trạng: task T2.24 đã siết `infra/keycloak/realms/citizens-realm.json` theo đúng giá trị này. |
| QT-VR7 | Đề xuất của tài liệu (task T4.C2, từ báo cáo T4.6, mã `MOB-01`). **Ứng dụng điện thoại** là một cổng công dân riêng theo `QT-VR1`, có đúng một `redirect_uri`: mặc định `sangddcantho://dang-nhap/xu-ly` (lược đồ riêng của ứng dụng, không chuỗi truy vấn, không `#`), `[CẦN CHỐT]` `CC-228`. Giá trị này thêm vào **danh sách** `CitizenLogin:AllowedRedirectUris` của `identity-service` (danh sách nhiều phần tử: cổng web và ứng dụng, so khớp tuyệt đối từng phần tử, `QT-VR2`) và vào Valid Redirect URIs của client realm công dân trên Keycloak; không ký tự đại diện. Ứng dụng giữ đích quay lại và `state` trong bộ nhớ của chính ứng dụng (tương đương `sessionStorage` ở `QT-VR3`), kiểm đích quay lại là route nội bộ của ứng dụng (`QT-VR4`). Đổi mã vẫn do `identity-service` làm với `code_verifier` giữ phía máy chủ, nên lược đồ riêng bị ứng dụng khác chiếm cũng không đổi được mã lấy token; rủi ro còn lại (lộ `code` cho ứng dụng giả mạo) và lựa chọn thay thế (App Link/Universal Link `https://` trên tên miền của sàn, hoặc lược đồ tên miền đảo theo RFC 8252 mục 7.1) nêu ở `CC-228`. |

`[CẦN CHỐT]` VNeID cung cấp giao thức nào cho hệ thống của tỉnh: OpenID Connect chuẩn, hay giao diện riêng của Bộ Công an? Có hỗ trợ PKCE không? Có trả `acr` hoặc trường tương đương để biết mức định danh không? Ai trả lời: đơn vị quản trị kết nối VNeID của thành phố, qua Sở Nông nghiệp và Môi trường.

### 2.2 Luồng đăng nhập cán bộ

**Theo bản chốt D-08** (chủ đầu tư chốt 10/12/2026, [kế hoạch thực thi](13-ke-hoach-thuc-thi.md) mục 13.2): cán bộ đăng nhập cổng quản trị qua **Keycloak tự host**, realm cán bộ, xác thực hai yếu tố bắt buộc, chỉ từ dải IP mạng cơ quan. Thiết kế đầy đủ ở [phân quyền](06-phan-quyen.md) mục 5. Bản trước của mục này mô tả phương án tài khoản nội bộ lưu mật khẩu trong cơ sở dữ liệu của sàn (QĐ-4) với bảy đường dẫn dưới `/api/v1/admin/auth/`; D-08 thay phương án đó và bảy đường dẫn đã bỏ khỏi đặc tả ở task T0.7.

```mermaid
sequenceDiagram
  autonumber
  actor CB as Cán bộ
  participant WEB as admin-web
  participant GW as Gateway cụm quản trị
  participant KC as Keycloak (realm cán bộ)
  participant ID as identity-service
  CB->>WEB: Mở cổng quản trị
  WEB->>GW: Chuyển hướng tới trang đăng nhập của realm cán bộ (Authorization Code + PKCE)
  GW->>KC: Chỉ cho qua khi IP thuộc dải mạng cơ quan
  CB->>KC: Yếu tố thứ nhất, yếu tố thứ hai; đổi mật khẩu tạm hoặc đăng ký yếu tố thứ hai nếu Keycloak buộc
  KC-->>WEB: code
  WEB->>KC: Đổi code lấy token
  KC-->>WEB: access_token, refresh_token (sub, sid, realm role)
  WEB->>GW: GET /api/v1/admin/me (Bearer)
  GW->>ID: Đã kiểm chữ ký, iss của realm cán bộ, dải IP
  ID->>ID: Tìm officer theo external_id = sub; kiểm account_status; mở officer_session theo sid
  ID-->>WEB: Vai trò, quyền, phạm vi dữ liệu, hình thức được giao
```

Hệ quả cho đặc tả API này:

| Mã | Quy tắc |
|---|---|
| QT-A0 | Cổng quản trị **không có** đăng nhập VNeID và **không có** đăng nhập qua Cổng Dịch vụ công quốc gia. `officer.vneid_subject_id` giữ trong lược đồ nhưng không đường API nào dùng cột này để đăng nhập. |
| QT-A1 | **Cổng công dân giữ nguyên VNeID là cách đăng nhập duy nhất**, qua Keycloak làm IdP môi giới (mục 2.1). Cổng công dân không có đăng nhập bằng mật khẩu, không có đăng ký tài khoản, không có chức năng quên mật khẩu. |
| QT-A2 | Sàn **không có** đường dẫn nào nhận mật khẩu hay mã yếu tố thứ hai của cán bộ. Mọi bước chưa hoàn tất (chưa qua yếu tố thứ hai, chưa đăng ký yếu tố thứ hai, phải đổi mật khẩu) diễn ra trên trang của Keycloak trước khi có token, nên API của sàn không có khái niệm phiên chưa hoàn tất và không có vé tạm. |
| QT-A3 | Trang đăng nhập và điểm cấp token của realm cán bộ chỉ nhận kết nối từ dải IP mạng cơ quan, chặn ở gateway cụm quản trị đặt trước Keycloak ([phân quyền](06-phan-quyen.md) mục 5.6). Ngoài dải thì gateway trả `IP_NOT_ALLOWED` và ghi nhật ký riêng, phân biệt với đăng nhập sai (`AC-033`). |
| QT-A8 | Thông điệp lỗi của trang đăng nhập realm cán bộ giống nhau cho sai tên đăng nhập và sai mật khẩu, không tiết lộ tài khoản có tồn tại hay bị khoá ([phân quyền](06-phan-quyen.md) mục 5.4). Đây là cấu hình và giao diện của realm, không phải mã lỗi của API sàn. |
| QT-A12 | Trạng thái thật của tài khoản (`locked`, `suspended`, hết hiệu lực, `revoked`) nằm ở `officer.account_status`, hiện trên màn hình quản trị người dùng và ghi nhật ký kiểm toán. `identity-service` đồng bộ trạng thái này sang Keycloak (vô hiệu người dùng), và nhận sự kiện khoá do thử sai từ Keycloak. |
| QT-A14 | Ngưỡng 5 lần sai liên tiếp (`AC-035`) là cấu hình chống dò của realm cán bộ, tính cả lần sai yếu tố thứ hai; khi Keycloak khoá, `identity-service` đặt `officer.account_status = 'locked'`, ghi nhật ký kiểm toán mã `login.failed` và sinh cảnh báo bảo mật. Mở khoá qua `POST /api/v1/admin/users/{id}/unlock`. |
| QT-A15 | Đăng nhập ngoài giờ hành chính hoặc từ địa chỉ IP chưa từng ghi nhận vẫn cho vào nhưng `officer_session.needs_review = true` và ghi nhật ký với `result = 'needs_review'` (`AC-036`), từ sự kiện đăng nhập của Keycloak. |
| QT-A16 | Không hoạt động quá `officer_session_idle_minutes` (mặc định 30 phút) thì hết phiên, ở cả sàn và Keycloak. |
| QT-A17 | Không có đường dẫn nào cho phép tắt yếu tố thứ hai, ở mức tài khoản hay mức hệ thống (`AC-030`). |
| QT-A18 | Kiểm dải IP ở **mọi** yêu cầu, không chỉ lúc đăng nhập. Phiên đang mở mà IP ra ngoài dải thì khoá phiên ngay ở cả sàn và Keycloak, trả `IP_NOT_ALLOWED` và sinh cảnh báo. |
| QT-A19 | Token cán bộ chỉ được chấp nhận khi `sid` của nó chưa bị thu hồi ở `officer_session` (`KC-03`). Thay đổi vai trò, phạm vi, trạng thái tài khoản thu hồi phiên ở cả hai nơi ngay lúc đổi. |
| QT-A20 | Đề xuất của tài liệu (task T2.C12, từ báo cáo V2 lần 3 ghi nhận G-ME và báo cáo T2.21), ghi lại hành vi hiện có. **Phiên của sàn chỉ mở ở `GET /api/v1/admin/me`** (sơ đồ trên): `identity-service` tạo dòng `officer_session` theo `sid` của token ở lời gọi đó, sau khi kiểm `account_status`, dải IP và ghi nhật ký đăng nhập (`QT-A15`). Mọi endpoint quản trị khác gọi bằng token có `sid` chưa có dòng `officer_session` trả `401 AUTH_REQUIRED` (`KC-03`, cùng mã với phiên đã thu hồi hay hết hạn); không mở phiên ngầm. Client (cổng quản trị, script kiểm thử, công cụ vận hành) gọi `GET /admin/me` ngay sau khi có token từ Keycloak, và gọi lại khi nhận `401 AUTH_REQUIRED` mà token còn hạn, trước khi buộc đăng nhập lại. Làm mới token giữ nguyên `sid` nên không cần gọi lại. Chọn một điểm mở phiên thay cho mở ở bất kỳ endpoint nào vì mở phiên ghi nhật ký đăng nhập và đánh dấu cần rà soát: mở ngầm ở tám service là tám nơi ghi cùng một sự kiện, và mỗi service phải có quyền ghi `officer_session` của `identity-service`. |

### 2.3 Cấu trúc token

**Theo bản chốt D-08:** token do Keycloak cấp, mỗi realm một khoá ký riêng, thuật toán `RS256`, khoá quay vòng. Khoá công khai của hai realm công bố lại tại `/api/v1/.well-known/jwks.json` (đề xuất của tài liệu, để client nội bộ không phải gọi thẳng Keycloak). Gateway và service kiểm `iss` theo cụm định tuyến: token realm công dân không dùng được ở `/api/v1/admin/**` và ngược lại ([phân quyền](06-phan-quyen.md) mục 5.2).

Claim cho công dân (ví dụ; tên realm và `aud` là đề xuất):

```json
{
  "iss": "https://sangiaodichdatdai.cantho.gov.vn/auth/realms/citizens",
  "aud": "gddd-public-api",
  "sub": "f3b1c2d4-0000-4000-8000-000000000001",
  "sid": "8b0c3f8e-0000-4000-8000-000000000002",
  "identity_provider": "vneid",
  "vneid_level": "level_2",
  "iat": 1765180328,
  "exp": 1765181228
}
```

`sub` là định danh người dùng trong realm công dân; `identity-service` ánh xạ sang `citizen.id` qua `citizen.vneid_subject_id` lấy từ VNeID. Đề xuất của tài liệu (task T2.C2, theo báo cáo T2.1 và T2.2): token công dân mang thêm claim `vneid_subject_id` (ánh xạ thuộc tính người dùng của realm công dân từ IdP VNeID), để service khác gọi `AccessService.ResolveCitizenBySubject` mà không phải tra `sub` của Keycloak. Mọi service nhận token **phải kiểm `aud`** đúng giá trị của realm (`gddd-public-api`, `gddd-admin-api`), không chỉ `iss` và chữ ký: hai realm cùng một máy chủ Keycloak, client khác trong cùng realm cũng xin được token có `iss` đúng. Trạng thái hoàn thiện hồ sơ, chữ ký số, uỷ quyền **không** nằm trong token: service đọc từ cơ sở dữ liệu ở mỗi yêu cầu.

Claim cho cán bộ (ví dụ):

```json
{
  "iss": "https://quantri.sangiaodichdatdai.cantho.gov.vn/auth/realms/officers",
  "aud": "gddd-admin-api",
  "sub": "5d2e7a10-0000-4000-8000-000000000003",
  "sid": "c41a9e77-0000-4000-8000-000000000004",
  "realm_access": { "roles": ["verification_officer"] },
  "acr": "2fa",
  "auth_time": 1765180300,
  "iat": 1765180328,
  "exp": 1765182128
}
```

`sub` bằng `officer.external_id`; service tra cán bộ bằng `AccessService.GetOfficerAccessContextByExternalId` (thêm ở task T2.C2, `CC-106`), gửi kèm `sid` để kiểm phiên trong cùng lời gọi. Token **không** mang mã quyền, phạm vi dữ liệu hay hình thức giao dịch được giao: service đọc `role_permission`, `officer_data_scope`, `officer_assigned_case_type` ở mỗi yêu cầu ([phân quyền](06-phan-quyen.md) mục 5.3). Vai trò trong token chỉ được chấp nhận khi khớp `officer_role` và `sid` chưa bị thu hồi (`KC-02`, `KC-03`). Giao diện lấy danh sách quyền để hiển thị từ `GET /api/v1/admin/me`.

| Thời hạn | Công dân | Cán bộ |
|---|---|---|
| `access_token` | 15 phút | 30 phút |
| `refresh_token` | 30 ngày, quay vòng mỗi lần dùng | 8 giờ, quay vòng mỗi lần dùng |

Đây là cấu hình của từng realm trên Keycloak. Làm mới: `POST /api/v1/auth/refresh` với `{ "refresh_token": "..." }`, `identity-service` chuyển tiếp tới điểm token của realm. Token làm mới dùng một lần; dùng lại token đã dùng thì thu hồi toàn bộ phiên của người đó và trả `AUTH_TOKEN_INVALID` (phát hiện đánh cắp token).

Thu hồi: `POST /api/v1/auth/logout` thu hồi phiên hiện tại ở cả sàn và Keycloak; danh sách phiên đã thu hồi lưu trong Redis theo `sid` tới khi `exp` trôi qua. Đề xuất của tài liệu (task T2.C2): `identity-service` phát `security.session_revoked` (mục 4.2) mỗi khi một phiên cán bộ bị thu hồi; service kiểm token tiêu thụ sự kiện để giữ danh sách thu hồi của mình, hoặc hỏi `GetOfficerAccessContextByExternalId` kèm `sid`. Thân yêu cầu có thể rỗng hoặc `{ "refresh_token": "..." }`.

### 2.4 Ma trận vai trò và quyền

Lấy từ `role_permission` (dữ liệu nạp ở `../db/identity/migrations/V001__init.sql`, bản gộp `../specs/schema.sql` mục 12; xem [mô hình dữ liệu](03-mo-hinh-du-lieu.md)). Tóm tắt:

| Hành động | Cán bộ tiếp nhận | Cán bộ xác thực | Lãnh đạo đơn vị | Quản trị hệ thống | Công dân |
|---|---|---|---|---|---|
| Xem hồ sơ giao dịch | Có | Có | Có | Không | Chỉ hồ sơ của mình |
| Tiếp nhận hồ sơ | Có | Không | Không | Không | Không |
| Duyệt, từ chối hồ sơ | Không | Có | Không | Không | Không |
| Duyệt cấp hai vượt ngưỡng | Không | Không | Có | Không | Không |
| Sửa dữ liệu thửa đất | Không | Có | Không | Không | Không |
| Ghi nhận văn bản ngăn chặn | Không | Có | Không | Không | Không |
| Xác nhận gỡ chặn | Không | Không | Có | Không | Không |
| Xử lý lệch đối soát Kho bạc | Không | Không | Có | Không | Không |
| Kết xuất báo cáo | Không | Không | Có | Không | Không |
| Phê duyệt kết xuất vượt ngưỡng | Không | Không | Có | Không | Không |
| Xem nhật ký kiểm toán | Không | Không | Có | Có | Không |
| Quản lý người dùng và phân quyền | Không | Không | Không | Có | Không |
| Thay đổi cấu hình hệ thống | Không | Không | Không | Có | Không |

Quản trị hệ thống cấu hình được nhưng **không được xem nội dung hồ sơ nghiệp vụ** (`role.can_view_case_content = false`). Mọi endpoint trả dữ liệu hồ sơ đều kiểm cờ này, không chỉ kiểm quyền theo hành động.

---

## 3. Đặc tả endpoint

Ký hiệu vai trò trong cột "Vai trò": `guest` không cần đăng nhập, `guest/IP` chưa đăng nhập nhưng phải trong dải IP mạng cơ quan, `citizen` công dân đã đăng nhập VNeID mức 2, `recv` cán bộ tiếp nhận, `verif` cán bộ xác thực, `leader` lãnh đạo đơn vị, `admin` quản trị hệ thống, `stat` cán bộ thống kê (`role_statistics_officer`), `cán bộ` mọi vai trò cán bộ đã đăng nhập đủ hai yếu tố.

Quy ước cho cả mục 3: câu "ghi `audit_log`" trong các bảng quy tắc nghĩa là service xử lý đường dẫn ghi sự kiện `audit.entry_recorded` vào `outbox_event` của chính nó **trong cùng giao dịch** với thay đổi nghiệp vụ, kèm đúng các trường nêu trong quy tắc; `blockchain-service` tiêu thụ và ghi `blockchain.audit_log` cùng chuỗi băm (mục 4.2 QT-E5, [mô hình dữ liệu](03-mo-hinh-du-lieu.md) mục 10.1). Không service nào ghi thẳng sang schema `blockchain`.

### 3.1 Định danh và phiên

| Phương thức | Đường dẫn | Vai trò | Mô tả |
|---|---|---|---|
| GET | `/api/v1/auth/vneid/authorize-url` | guest | Lấy địa chỉ chuyển hướng tới VNeID kèm `state` và `code_challenge`. |
| POST | `/api/v1/auth/vneid/callback` | guest | Đổi mã uỷ quyền lấy token. |
| POST | `/api/v1/auth/refresh` | citizen, cán bộ | Làm mới token. |
| POST | `/api/v1/auth/logout` | citizen, cán bộ | Thu hồi phiên hiện tại. |
| GET | `/api/v1/me` | citizen | Thông tin tài khoản của chính mình. |
| POST | `/api/v1/me/onboarding` | citizen | Hoàn thiện hồ sơ: liên hệ, kênh thông báo, đồng ý xử lý dữ liệu. |
| PATCH | `/api/v1/me/contact` | citizen | Cập nhật số điện thoại, thư điện tử, kênh nhận thông báo. |
| GET | `/api/v1/me/consents` | citizen | Danh sách đồng ý đang có và lịch sử rút lại. |
| POST | `/api/v1/me/consents` | citizen | Cấp đồng ý cho một mục đích. |
| DELETE | `/api/v1/me/consents/{purpose}` | citizen | Rút lại đồng ý cho mục đích không bắt buộc. |
| GET | `/api/v1/me/data-export` | citizen | Yêu cầu kết xuất bản sao dữ liệu cá nhân. |
| POST | `/api/v1/me/deletion-request` | citizen | Gửi yêu cầu xoá dữ liệu không thuộc diện lưu trữ bắt buộc. |
| GET | `/api/v1/me/delegations` | citizen | Uỷ quyền do mình cấp và uỷ quyền mình được nhận. |
| POST | `/api/v1/me/delegations` | citizen | Tạo uỷ quyền, kèm văn bản công chứng. |
| DELETE | `/api/v1/me/delegations/{id}` | citizen | Thu hồi uỷ quyền. |
| GET | `/api/v1/me/privacy-requests` | citizen | Yêu cầu của chính mình với tư cách chủ thể dữ liệu, kèm hạn trả lời 72 giờ. Xem mục 3.21. |
| POST | `/api/v1/me/privacy-requests` | citizen | Gửi yêu cầu với tư cách chủ thể dữ liệu. Xem mục 3.21. |
| GET | `/api/v1/me/sessions` | citizen | Phiên đăng nhập đang mở của chính công dân, đọc từ realm công dân của Keycloak; quyền `session.read_own`. Thêm ở task T2.C3 ([màn hình](07-man-hinh.md) mục 2, endpoint còn thiếu mục 7), đề xuất của tài liệu. Đăng xuất từ xa phiên công dân: chưa có, `CC-155`. |
| GET | `/api/v1/.well-known/jwks.json` | guest | Khoá công khai xác minh token. |

Nhóm tài khoản cán bộ. Theo D-08 đăng nhập, yếu tố thứ hai, đổi mật khẩu của cán bộ diễn ra trên trang của Keycloak (mục 2.2), nên nhóm này không còn đường dẫn đăng nhập. Bảy đường dẫn của bản trước (đăng nhập, xác minh yếu tố thứ hai, mã dự phòng, đổi mật khẩu, ba đường đăng ký yếu tố thứ hai) đã bỏ ở task T0.7. Toàn bộ nhóm chỉ nhận kết nối từ dải IP mạng cơ quan.

| Phương thức | Đường dẫn | Vai trò | Mô tả |
|---|---|---|---|
| POST | `/api/v1/admin/users/{id}/reset-password` | admin | Quản trị **yêu cầu đặt lại** mật khẩu: `identity-service` gọi API quản trị của Keycloak đặt mật khẩu tạm và buộc đổi ở lần đăng nhập đầu. Không ai xem được mật khẩu cũ. |
| POST | `/api/v1/admin/users/{id}/second-factor/reset` | admin | Đặt lại yếu tố thứ hai khi cán bộ mất thiết bị. Bắt buộc có xác nhận của lãnh đạo đơn vị của người đó; ghi xác nhận ở sàn trước, rồi mới gọi Keycloak xoá yếu tố cũ. |
| PUT | `/api/v1/admin/users/{id}/assigned-case-types` | leader | Đặt danh sách hình thức giao dịch được giao cho một tài khoản. |
| GET | `/api/v1/admin/me` | cán bộ | Thông tin cán bộ, vai trò, quyền, phạm vi dữ liệu, hình thức giao dịch được giao. |
| POST | `/api/v1/admin/delegations/{id}/verify` | verif, leader | Cán bộ xác nhận văn bản công chứng của uỷ quyền công dân, chuyển `pending_verification` → `active`; mã quyền `delegation.verify`. Đề xuất của tài liệu (`QT-ID7`, `QT-ID8`). |

#### `POST /api/v1/me/onboarding`

Vai trò: `citizen`. Idempotency: không bắt buộc (thao tác đặt giá trị, gọi lại cho kết quả như nhau).

Thân yêu cầu:

```json
{
  "phone": "0939123321",
  "email": "nguyenvana@email.com",
  "notification_channels": ["zalo", "sms"],
  "notification_topics": ["case_state", "supplement", "financial"],
  "acting_as": "individual",
  "organization_id": null,
  "consents": [
    { "purpose": "case_processing", "granted": true, "policy_version": "2026.1" },
    { "purpose": "case_notification", "granted": true, "policy_version": "2026.1" },
    { "purpose": "policy_newsletter", "granted": false, "policy_version": "2026.1" }
  ],
  "accepted_terms_version": "2026.1"
}
```

Thân phản hồi (200):

```json
{
  "data": {
    "citizen_id": "01932b4e-7c10-7a3e-9f21-6c3a8b5d2e40",
    "full_name": "Nguyễn Văn A",
    "national_id_masked": "0920•••••417",
    "residence_admin_unit": { "code": "92TA", "name": "Phường Tân An" },
    "identity_level": "level_2",
    "has_personal_signature": false,
    "onboarding_completed_at": "2026-12-08T09:14:02+07:00",
    "version": 2
  }
}
```

| Quy tắc | Nội dung |
|---|---|
| QT-ID1 | Trường `full_name`, `national_id_*`, `date_of_birth`, `residence_admin_unit`, `identity_level` là chỉ đọc, lấy từ VNeID. Gửi lên bị bỏ qua và trả `details` ghi rõ. Sai sót thì công dân sửa trên ứng dụng VNeID. |
| QT-ID2 | `case_processing` là mục đích bắt buộc: `granted: false` thì trả `VALIDATION_FAILED`. |
| QT-ID3 | `notification_topics` luôn chứa `supplement`; gửi thiếu thì hệ thống tự thêm. |
| QT-ID4 | `acting_as` nhận `individual`, `organization_representative`, `delegate`. Với `organization_representative` thì `organization_id` phải là tổ chức lấy từ tài khoản định danh tổ chức trên VNeID của chính người này. |
| QT-ID5 | Ký hợp đồng chuyển nhượng cần chữ ký số cá nhân; `has_personal_signature = false` thì vẫn nộp hồ sơ được nhưng không ký hợp đồng được. |

Mã lỗi có thể trả: `AUTH_REQUIRED`, `AUTH_IDENTITY_LEVEL_INSUFFICIENT`, `VALIDATION_FAILED`.

#### `GET /api/v1/me/delegations`

Vai trò: `citizen`. Trả danh sách uỷ quyền của chính công dân theo cả hai chiều: `direction = granted` (uỷ quyền mình cấp) và `direction = received` (uỷ quyền mình được nhận), phân trang bằng `page`, `page_size`; mỗi phần tử theo lược đồ `Delegation`. Không trả số định danh dạng rõ, chỉ họ tên và số định danh đã che của bên kia. `verified_at` vắng/null khi cán bộ chưa xác nhận; `status` là `pending_verification`, `active`, `expired` (đã quá `valid_to`, `AC-042`) hoặc `revoked`.

#### `POST /api/v1/me/delegations`

Vai trò: `citizen`. `multipart/form-data` vì kèm văn bản công chứng.

| Phần | Kiểu | Bắt buộc | Mô tả |
|---|---|---|---|
| `agent_national_id` | string | có | Số định danh người được uỷ quyền, đúng 12 chữ số. Hệ thống đối chiếu Cơ sở dữ liệu quốc gia về dân cư. |
| `relationship` | string | không | Quan hệ tự khai. |
| `scope_parcel_code` | string | không | Giới hạn theo một thửa đất; mã thửa không tra được trả 400 `VALIDATION_FAILED` (`details`: `field = scope_parcel_code`, `issue = not_found`); người uỷ quyền không đứng tên trên thửa trả 403 `PERMISSION_DENIED`. |
| `scope_actions` | string[] | có | Tập con không rỗng, không trùng của `submit_case`, `upload_document`, `pay_fee`; `sign_contract` trả 400 `VALIDATION_FAILED` (`QT-ID6`). |
| `valid_from`, `valid_to` | date | có | Uỷ quyền phải có thời hạn; `valid_to > valid_from`, sai trả 400 `VALIDATION_FAILED`. |
| `deed_file` | file | có | Văn bản uỷ quyền đã công chứng, PDF có chữ ký số của tổ chức công chứng; tối đa 4 MiB theo mặc định của `document-service` (`Documents:DelegationDeedMaxBytes`). |

Thân phản hồi (201): bản ghi `delegation` với `status: "pending_verification"` và `deed_signature_status` (`valid`, `invalid`, `expired` hoặc `not_applicable`).

Hệ thống gửi tệp tới `document-service` qua gRPC `StoreDelegationDeed` (kèm `idempotency_key`) để lưu vào kho đối tượng và kiểm chữ ký PAdES nhúng; `document-service` trả `deed_document_key` và `deed_signature_status`, chỉ khoá lưu vào `delegation.deed_document_key` (khoá không rời `document-service`, `QT-C11`). Mọi trạng thái chữ ký vẫn tạo bản ghi ở `pending_verification` để cán bộ xác nhận thủ công. `document-service` không phản hồi hoặc không lưu được tệp trả 502 `INTEGRATION_UNAVAILABLE`, không tạo bản ghi uỷ quyền.

| Quy tắc | Nội dung |
|---|---|
| QT-ID6 | `sign_contract` không bao giờ được uỷ quyền; gửi lên trả `VALIDATION_FAILED`. |
| QT-ID7 | Hệ thống kiểm chữ ký số trên `deed_file`; `signature_status` khác `valid` thì vẫn nhận nhưng `status` giữ `pending_verification` và cán bộ phải xác nhận thủ công. |
| QT-ID8 | Uỷ quyền chỉ có hiệu lực khi cán bộ xác nhận (`verified_by` không rỗng). Trước đó người được uỷ quyền không thao tác được. |

#### `DELETE /api/v1/me/delegations/{id}`

Vai trò: `citizen`. Chỉ người uỷ quyền (`principal_citizen_id` trùng người gọi) thu hồi được; người khác hoặc `id` không tồn tại đều nhận 404 `NOT_FOUND` để không lộ sự tồn tại của bản ghi. Đặt `status = revoked`, `revoked_at` = thời điểm gọi, có hiệu lực ngay với hành động chưa thực hiện (`AC-043`); hành động đã thực hiện hợp pháp trước đó giữ nguyên hiệu lực. Trả 200 bản ghi `Delegation` sau khi thu hồi; gọi lại trên uỷ quyền đã `revoked` trả 200 với bản ghi hiện có, không đổi `revoked_at` (idempotent).

#### `POST /api/v1/admin/delegations/{id}/verify`

Vai trò: `verif`, `leader`; mã quyền `delegation.verify` ([phân quyền](06-phan-quyen.md) mục 2.6). Đề xuất của tài liệu (theo `QT-ID7`, `QT-ID8`): cán bộ xác nhận văn bản công chứng của uỷ quyền công dân, chuyển `delegation.status` từ `pending_verification` sang `active`, ghi `verified_by` = `identity.officer.id` của người gọi và `verified_at` = thời điểm xác nhận. Không có thân yêu cầu hoặc thân rỗng `{}`; trường khác trả 400 `VALIDATION_FAILED`. Trả 200 `{ "data": Delegation }` (có `verified_at`).

| Mã lỗi | Khi nào |
|---|---|
| 401 `AUTH_REQUIRED` / `AUTH_TOKEN_INVALID` | Chưa đăng nhập hoặc token/phiên không hợp lệ. |
| 403 `PERMISSION_DENIED` | Thiếu mã quyền `delegation.verify` hoặc tài khoản không `ACTIVE`. |
| 404 `NOT_FOUND` | Không có uỷ quyền với `id`. |
| 409 `CONFLICT_STALE_VERSION` | Xung đột ghi đồng thời trên bản ghi uỷ quyền. |
| 422 `CASE_INVALID_TRANSITION` | Uỷ quyền đã `revoked` hoặc đã `expired` (quá `valid_to`), không còn ở `pending_verification`. |

Uỷ quyền đã `active`: trả 200 với bản ghi hiện có, không đổi `verified_by`/`verified_at` (idempotent).

Đây là quyết định hành chính: ghi nhật ký kiểm toán kèm người quyết định và ghi mốc lên lớp sổ cái đang là primary (`CLAUDE.md` ràng buộc 6).

#### `POST /api/v1/admin/users/{id}/reset-password`

Vai trò: `admin`. Header `Idempotency-Key` bắt buộc.

```json
{ "reason": "Cán bộ báo mất mật khẩu, đã xác minh qua lãnh đạo chi nhánh khu vực I." }
```

Thân phản hồi (200):

```json
{
  "data": {
    "officer_id": "01932b4f-2d88-7c04-b1a7-5e9d0c7f6a12",
    "one_time_password": "...",
    "one_time_password_expires_at": "2026-12-09T17:00:00+07:00",
    "must_change_on_first_login": true,
    "sessions_revoked": 2
  }
}
```

| Quy tắc | Nội dung |
|---|---|
| QT-AU20 | Quản trị hệ thống **đặt lại**, không **xem**. `identity-service` gọi API quản trị của Keycloak (realm cán bộ) đặt mật khẩu tạm kèm hành động bắt buộc đổi mật khẩu (`AC-065`). Phản hồi chỉ chứa mật khẩu tạm vừa sinh; sàn không giữ mật khẩu cũ hay giá trị băm nào (D-08). |
| QT-AU21 | `reason` bắt buộc, không rỗng. Ghi `audit_log` kèm người thực hiện, tài khoản bị tác động và `reason`; thông báo cho chủ tài khoản qua kênh đã khai. |
| QT-AU22 | Đặt lại mật khẩu thu hồi toàn bộ phiên đang mở của tài khoản đó ở cả sàn và Keycloak; lần đăng nhập sau Keycloak buộc đổi mật khẩu trước khi cấp token. |
| QT-AU23 | `one_time_password` chỉ trả về **một lần** trong phản hồi này, không lưu dạng rõ ở đâu, không xuất hiện trong nhật ký. |
| QT-AU24 | Đặt lại mật khẩu **không** đặt lại yếu tố thứ hai. Mất thiết bị yếu tố thứ hai dùng `POST /api/v1/admin/users/{id}/second-factor/reset`, và endpoint đó bắt buộc có xác nhận của lãnh đạo đơn vị (`approved_by_officer_id` khác người thực hiện, ràng buộc `chk_osf_reset_confirmed`), vì đó là đường đi vòng quanh biện pháp bảo vệ mạnh nhất của hệ thống. `identity-service` chỉ gọi Keycloak xoá yếu tố cũ sau khi đã ghi được xác nhận. |

### 3.2 Thửa đất

| Phương thức | Đường dẫn | Vai trò | Mô tả |
|---|---|---|---|
| GET | `/api/v1/parcels/{parcel_code}` | guest | Thông tin công khai của thửa đất đang có tin rao bán. Không trả thông tin cá nhân chủ sử dụng. |
| GET | `/api/v1/me/parcels` | citizen | Thửa đất công dân đang đứng tên, lấy từ VNPT iLIS. |
| GET | `/api/v1/me/parcels/{parcel_code}` | citizen | Chi tiết một thửa của mình, kèm điều kiện giao dịch và văn bản ngăn chặn. |
| POST | `/api/v1/me/parcels/reconcile-request` | citizen | Gửi yêu cầu đối chiếu Giấy chứng nhận khi không thấy thửa đất của mình. |
| GET | `/api/v1/admin/parcels` | recv, verif, leader | Danh sách thửa đất trong phạm vi phụ trách. Lọc không gian `bbox`, `lon` + `lat` (thửa chứa điểm), `radius_m` (bán kính quanh điểm, cận trên là cấu hình), `within_admin_unit` (giao ranh giới phường, xã): đề xuất theo hiện thực task T1.6, ghi vào hợp đồng ở task T1.C6. Lọc không gian không nới phạm vi dữ liệu: kết quả luôn giao với phạm vi phụ trách. |
| GET | `/api/v1/admin/parcels/{id}` | recv, verif, leader | Chi tiết thửa đất kèm Giấy chứng nhận, chủ sử dụng, ngăn chặn, lịch sử giao dịch. |
| PATCH | `/api/v1/admin/parcels/{id}` | verif | Sửa dữ liệu thửa đất. Bắt buộc ký số và nêu lý do. |
| POST | `/api/v1/admin/parcels/{id}/confirm-admin-unit` | verif | Xác nhận đơn vị hành chính đúng cho thửa có địa chỉ cũ tách vào nhiều đơn vị mới. |
| POST | `/api/v1/admin/parcels/{id}/resync` | verif, leader | Đồng bộ lại một thửa từ VNPT iLIS. |
| GET | `/api/v1/admin/parcels/address-resolution` | verif, leader | Hàng chờ đối chiếu địa chỉ sau sắp xếp đơn vị hành chính. |
| GET | `/api/v1/me/parcels/{parcel_code}/allowed-case-types` | citizen | Hình thức giao dịch nào còn mở được trên thửa này, theo ma trận tương thích và các hồ sơ đang mở. Xem mục 3.5. |
| GET | `/api/v1/admin/parcels/{id}/allowed-case-types` | recv, verif, leader | Như trên, phía cán bộ, kèm mã hồ sơ đang mở và phần diện tích đã bị ràng buộc. |
| GET | `/api/v1/admin-units` | guest | Danh mục phường, xã công khai (chỉ cấp `ward`, `commune`), lọc theo `level`, `legacy_province_code`, `valid_on`; không phân trang. Đề xuất của tài liệu, task T1.C6. Đường dẫn công khai, không thuộc nhóm `/admin/**`. |
| GET | `/api/v1/land-types` | guest | Danh mục loại đất công khai (`code`, `name`, `group_code`, `is_tradable`), chỉ dòng `is_active`. Đề xuất của tài liệu, task T1.C6. Cổng quản trị dùng chính đường công khai này, không có đường `/admin/land-types` riêng (đề xuất của tài liệu, task T3.C1, gom từ T3.3): danh mục không có dữ liệu nghiệp vụ hay dữ liệu cá nhân; gateway của cổng quản trị phải định tuyến `/api/v1/land-types` và `/api/v1/admin-units` tới `land-parcel-service` như gateway công khai. |
| GET | `/api/v1/transaction-type-compatibility` | guest | Ma trận tương thích 5x5 dạng dữ liệu tra cứu, để giao diện hiện trước khi công dân chọn hình thức. Xem mục 3.5. |
| GET | `/api/v1/admin/transaction-type-compatibility` | admin, leader, verif | Ma trận kèm căn cứ pháp lý, người duyệt và thời điểm duyệt. |
| PUT | `/api/v1/admin/transaction-type-compatibility/{type_a}/{type_b}` | admin | Cập nhật một ô ma trận sau khi Văn phòng Đăng ký đất đai duyệt. Ghi cả hai ô đối xứng trong một giao dịch. |

#### `GET /api/v1/me/parcels`

Vai trò: `citizen`.

Tham số: `trade_status` (lọc), `page`, `page_size`.

Thân phản hồi (200):

```json
{
  "data": [
    {
      "id": "01932b60-4411-7a0c-9d22-3e5f7a9b1c44",
      "parcel_code": "032-TA-2025",
      "map_sheet_no": "12",
      "parcel_no": "032",
      "address_text": "Số 88 Nguyễn Văn Cừ, Phường Tân An",
      "admin_unit": { "code": "92TA", "name": "Phường Tân An" },
      "land_type": { "code": "ODT", "name": "Đất ở tại đô thị" },
      "area_m2": 420.00,
      "term_type": "indefinite",
      "term_end_date": null,
      "certificate": { "certificate_no": "CT 031204", "issued_date": "2025-04-18", "status": "issued" },
      "trade_status": "tradable",
      "trade_status_reason": null,
      "restrictions": [],
      "reference_price": {
        "price_per_m2": 8400000,
        "k_coefficient": 1.1500,
        "total_vnd": 4057200000,
        "price_period_name": "Bảng giá đất TP Cần Thơ áp dụng từ 01/01/2026"
      },
      "open_case": null,
      "sync_status": "matched",
      "synced_at": "2026-12-08T14:00:00+07:00",
      "version": 7
    },
    {
      "id": "01932b60-55a2-7bd4-8e11-0f2a3b4c5d66",
      "parcel_code": "205-PD-2019",
      "address_text": "Ấp Nhơn Lộc, Xã Phong Điền",
      "admin_unit": { "code": "92PD", "name": "Xã Phong Điền" },
      "land_type": { "code": "CLN", "name": "Đất trồng cây lâu năm" },
      "area_m2": 5200.00,
      "term_type": "fixed_term",
      "term_end_date": "2043-10-31",
      "certificate": { "certificate_no": "CT 018455", "issued_date": "2019-06-02", "status": "issued" },
      "trade_status": "restricted",
      "trade_status_reason": "Đang thế chấp tại ngân hàng. Cần giải chấp trước khi chuyển nhượng.",
      "restrictions": [
        {
          "id": "01932b61-1122-7c33-a044-5b6c7d8e9f00",
          "document_no": "HĐ 2024/TC-AGR",
          "restriction_type": "mortgage",
          "issuing_authority": "Agribank chi nhánh Cần Thơ",
          "effective_from": "2024-05-14",
          "effective_to": "2029-05-14",
          "status": "active",
          "impact": "block_all"
        }
      ],
      "sync_status": "matched",
      "synced_at": "2026-12-08T14:00:00+07:00",
      "version": 3
    }
  ],
  "meta": { "page": 1, "page_size": 20, "total_items": 4, "total_pages": 1,
            "summary": { "tradable": 2, "restricted": 1, "in_case": 1, "locked": 0 },
            "ilis_synced_at": "2026-12-08T14:00:00+07:00" }
}
```

| Quy tắc | Nội dung |
|---|---|
| QT-P1 | Tìm thửa theo `parcel_owner.national_id_hash` của công dân, chỉ bản ghi `valid_to IS NULL`. Danh sách chỉ hiện thửa đã số hoá và khớp số định danh. |
| QT-P1a | Đề xuất của tài liệu (task T2.C11, từ báo cáo T2.6f). **Gắn `parcel_owner.citizen_id`**: `land-parcel-service` là bên duy nhất ghi cột này, không có sự kiện riêng, hai thời điểm: (a) mỗi yêu cầu của công dân tới `land-parcel-service`, băm số định danh lấy từ `AccessService.ResolveCitizenBySubject` (trường `national_id_hash`, thêm ở T2.C11); trước khi chạy `QT-P1`, ghi `citizen_id` cho các dòng `valid_to IS NULL`, `owner_kind = citizen`, `citizen_id IS NULL` có cùng `national_id_hash` (lệnh cập nhật lặp lại không đổi gì); (b) khi đồng bộ iLIS tạo dòng chủ sử dụng mới có `national_id_hash`, gọi `AccessService.ResolveCitizenByNationalId` với `national_id_hash`; có công dân thì ghi `citizen_id`, `NOT_FOUND` thì để rỗng và chờ (a). `identity-service` không gọi được (`UNAVAILABLE`, `DEADLINE_EXCEEDED`, lỗi mạng) lúc đồng bộ (bổ sung ở task T2.C12, đề xuất): cũng để rỗng, **không** chặn hay thử lại phiên đồng bộ iLIS và không đưa vào hàng đợi lỗi đồng bộ (đây không phải lệch dữ liệu với iLIS); dòng đó được gắn ở bước (a) lần sau công dân gọi `land-parcel-service`, ghi nhật ký kỹ thuật mức cảnh báo, không ghi số định danh hay băm. Dòng đã có `citizen_id` khác với công dân khớp băm là dữ liệu lệch: không ghi đè, ghi nhật ký kỹ thuật. Mọi phép kiểm "công dân này là chủ sử dụng" ở `land-parcel-service` vẫn so theo `national_id_hash` (`QT-P1`); `citizen_id` là liên kết để service khác (`transaction-service` qua `ParcelOwner.citizen_id` của gRPC) không phải giữ băm. |
| QT-P2 | Mọi trường có nguồn `iLIS` là chỉ đọc. Không có endpoint nào cho công dân hay cán bộ sửa trực tiếp dữ liệu gốc. |
| QT-P3 | `reference_price` tính từ bảng giá đang hiệu lực nhân hệ số K, là **giá tham chiếu nhà nước**, không phải giá thị trường. |
| QT-P4 | `sync_status` khác `matched` thì `trade_status` là `locked` và thửa không nộp được hồ sơ. |
| QT-P5 | Đề xuất của tài liệu (task T2.C5, báo cáo T2.7c). `POST /me/parcels/reconcile-request`: `land-parcel-service` cấp `request_id` theo `Idempotency-Key`, băm thân yêu cầu dạng chuẩn (RFC 8785, SHA-256) và gọi gRPC `IlisService.QueueReconcileRequest` của `integration-gateway`, bên duy nhất ghi `sync_error_queue`. Mỗi yêu cầu một mục `e_cert_not_found` có `reconcile_request_id` (`land_parcel` V009), không gộp với yêu cầu khác. Cùng `request_id` khác băm, **hoặc cùng `request_id` khác `citizen_id`** (task T2.C7, theo hiện thực T2.10d): RPC trả `ALREADY_EXISTS` kèm `ErrorInfo.reason = IDEMPOTENCY_KEY_REUSED`, không ghi gì, và mục đã có của công dân kia **không** được trả về (không lộ `sync_error_id`, trạng thái); endpoint trả `409 IDEMPOTENCY_KEY_REUSED`. Nội dung công dân khai (`certificate_no`, `map_sheet_no`, `parcel_no`, `admin_unit_code`, `note`) ghi vào `sync_error_queue.platform_value` với khoá `source = citizen_reconcile_request`, `external_value` rỗng (task T2.C7, [mô hình dữ liệu](03-mo-hinh-du-lieu.md) mục 10.5, `chk_seq_reconcile_value`); trường tuỳ chọn công dân không khai thì vắng mặt. Câu ghi dùng đích xung đột `uq_sync_error_reconcile_request` (một `request_id` một dòng kể cả khi dòng đã đóng); gọi lại sau khi mục đã đóng vẫn trả mục đó (`created = false`, trạng thái hiện tại). `integration-gateway` không phản hồi: `502 INTEGRATION_UNAVAILABLE`, chưa ghi gì. Chọn RPC thay vì sự kiện vì phản hồi phải có `request_id` và trạng thái ngay, và chỉ trả 200 khi mục đã vào hàng đợi. **Dạng chuẩn để băm** (task T2.C9, báo cáo T2.7d, đề xuất của tài liệu, theo hiện thực): sau khi kiểm thân (khoá lạ, `certificate_no` bắt buộc, `note` tối đa 1000 ký tự), dựng đối tượng gồm `certificate_no` và các trường tuỳ chọn `map_sheet_no`, `parcel_no`, `admin_unit_code`, `note`; mọi giá trị bỏ khoảng trắng hai đầu; trường tuỳ chọn là `null`, chuỗi rỗng hoặc chỉ có khoảng trắng thì **vắng mặt**; tuần tự hoá JCS (RFC 8785, `Gddd.Signing`), rồi SHA-256. Vì vậy hai thân chỉ khác khoảng trắng hai đầu, hoặc khác ở chỗ trường rỗng gửi `null` hay không gửi, cho cùng một băm và là cùng một yêu cầu. |
| QT-P6 | Đề xuất của tài liệu (task T2.C5). `meta.ilis_available` là trạng thái đầu nối iLIS theo `integration-gateway` (gRPC `IlisService.GetIlisAvailability`: `available = true` khi `integration_endpoint` `ilis` có `status` thuộc `healthy`, `degraded` **và** bộ ngắt mạch không mở, tức `circuit_state` khác `open` và bộ ngắt mạch trong bộ nhớ của `integration-gateway` không mở; `down`, `not_connected` hoặc bộ ngắt mạch mở thì `false`. Enum `integration_status` đúng bốn giá trị, không có `connected`; `degraded` vẫn gọi được, chỉ chậm hoặc lỗi rải rác theo [tích hợp](05-tich-hop.md) mục 5.1. Sửa ở task T2.C7 theo hiện thực T2.10d; trước đó văn bản ghi `status = connected`, giá trị không có trong enum; `half_open` coi là không mở), không phải kết quả đọc iLIS của chính yêu cầu: danh sách luôn lấy từ bản sao của sàn. `meta.ilis_synced_at` là `last_success_at` của đầu nối. Không gọi được `integration-gateway` thì `ilis_available = false`, `ilis_synced_at = null`. `meta.ilis_synced_at` khi chưa có lần đồng bộ thành công hoặc không gọi được `integration-gateway`: trường **vắng mặt hoặc `null`**, hai cách đều hợp lệ và cùng nghĩa; client xử lý cả hai, không coi vắng mặt là lỗi (task T2.C9, báo cáo T2.7d, đề xuất; khớp hiện thực bỏ trường `null` khi tuần tự hoá). |
| QT-P7 | Đề xuất của tài liệu (task T4.C0, từ báo cáo V3 lần 2, mục "biết trước" `MyParcel.open_case`). **Nguồn của `open_case`** ở `GET /me/parcels` và `GET /me/parcels/{parcel_code}`: bản chiếu `land_parcel.parcel_open_case` ([mô hình dữ liệu](03-mo-hinh-du-lieu.md) mục 4.6, `land_parcel` V014) do `land-parcel-service` ghi khi nhận gRPC `LandParcelService.SetParcelCaseHold` có `case_id`, `case_code`, `case_ended` (thêm ở cùng task): `case_ended = false` thêm dòng (trùng thì bỏ qua), `case_ended = true` xoá dòng, `has_open_case = false` xoá mọi dòng của thửa, `case_ended` vắng thì không đổi. `transaction-service` gửi đủ ba trường ở mọi lần gọi `SetParcelCaseHold` hiện có khi mở hồ sơ và khi hồ sơ vào trạng thái kết thúc (`completed`, `rejected`, `returned`, `cancelled`), và một lần sau khi triển khai bản có V014, gửi lại cho mọi hồ sơ đang mở (lệnh lặp lại không đổi gì). Thửa có nhiều hồ sơ mở (ma trận tương thích cho phép) thì `open_case` là hồ sơ có `held_at` mới nhất. `land-parcel-service` không trả `state`, `step_no`, `citizen_action_required` (không giữ trạng thái hồ sơ). **Lý do chọn** bản chiếu thay vì gọi `transaction-service`: `transaction-service` đã gọi đồng bộ `land-parcel-service` (`GetParcel`, `SetParcelCaseHold`), gọi ngược tạo vòng phụ thuộc đồng bộ giữa hai service và làm danh sách thửa của công dân hỏng theo `transaction-service`; mã hồ sơ đã hiện trong `trade_status_reason`, nên bản chiếu không mở thêm thông tin nào. Đánh đổi: không có trạng thái, bước của hồ sơ trên thẻ thửa; công dân bấm mã hồ sơ để xem. Đồng sử dụng: công dân đứng tên thửa thấy mã hồ sơ do người đồng sử dụng khác lập (như `trade_status_reason`); mở hồ sơ thì `transaction-service` kiểm quyền như mọi hồ sơ. |

#### `PATCH /api/v1/admin/parcels/{id}`

Vai trò: `verif`. Header: `If-Match: "<version>"`. Bắt buộc chữ ký số.

```json
{
  "area_m2": 312.40,
  "reason_text": "Hiệu chỉnh diện tích theo trích lục bản đồ địa chính",
  "signature": { "signature_id": "sig-01JF8K...", "certificate_serial": "54:A1:...:9F" }
}
```

Phản hồi 200 trả bản ghi mới kèm `version` tăng. Hệ thống ghi `case_state_history` (nếu thửa đang có hồ sơ mở, `action_code = 'data_edit'`, `changed_fields` chứa giá trị cũ và mới) và ghi `audit_log` với `category = 'data_edit'`, `anchor_mode = 'immediate'`.

Chỉ cho sửa các trường: `area_m2`, `area_m2_cadastral`, `address_text`, `land_type_code`, `term_end_date`, `planning_status`, `planning_affected_area_m2`. Gửi trường khác trả `VALIDATION_FAILED`.

Mã lỗi: `PERMISSION_DENIED`, `DATA_SCOPE_DENIED`, `AUTH_SIGNATURE_REQUIRED`, `CONFLICT_STALE_VERSION`, `PARCEL_DATA_LOCKED`, `VALIDATION_FAILED`.

### 3.3 Tin rao bán và tra cứu

| Phương thức | Đường dẫn | Vai trò | Mô tả |
|---|---|---|---|
| GET | `/api/v1/listings` | guest | Tra cứu tin rao bán. |
| GET | `/api/v1/listings/{id}` | guest | Chi tiết tin, kèm trạng thái 4 điều kiện Điều 55, kiểm bổ sung thứ năm trong mảng riêng `supplementary_checks` và mốc ghi trên sổ cái đang là primary ở dạng công khai (`PublicAnchorRef`). |
| GET | `/api/v1/listings/{id}/similar` | guest | Tin tương đồng cùng phường, xã và loại đất. Lọc theo điều kiện cố định (cùng `admin_unit_code`, cùng `land_type_code`, diện tích lệch không quá 30%), xếp theo `published_at` giảm dần. **Không** phải gợi ý tìm kiếm bằng mô hình: khối gợi ý tìm kiếm đã ngoài phạm vi giai đoạn 1. |
| POST | `/api/v1/listings/{id}/views` | guest | Ghi lượt xem. Không lưu địa chỉ IP của khách. Thân yêu cầu không bắt buộc, chỉ nhận `source` (`search`, `map`, `direct`, `saved`); trả `204`. |
| GET | `/api/v1/me/saved-listings` | citizen | Tin đã lưu. |
| PUT | `/api/v1/me/saved-listings/{listing_id}` | citizen | Lưu tin, đặt tuỳ chọn thông báo (`notify_price_change`, `notify_delisted`, `note`). Tạo hoặc cập nhật idempotent, trả `201` lần đầu và `200` các lần sau; không nhận `If-Match` (mục 1.8). |
| DELETE | `/api/v1/me/saved-listings/{listing_id}` | citizen | Bỏ lưu. |
| GET | `/api/v1/admin/listings` | verif, leader | Danh sách tin trong phạm vi phụ trách. |
| PATCH | `/api/v1/admin/listings/{id}` | verif | Sửa tiêu đề, mô tả, ảnh. |
| POST | `/api/v1/admin/listings/{id}/delist` | verif | Gỡ tin, bắt buộc nêu lý do. |

#### `GET /api/v1/listings`

Vai trò: `guest`.

| Tham số | Kiểu | Mô tả |
|---|---|---|
| `q` | string | Tìm theo địa chỉ, tên đường, mã thửa. |
| `admin_unit_code` | string[] | Mã phường, xã. Nhiều giá trị ngăn bằng dấu phẩy. |
| `legacy_province_code` | string | Lọc theo địa bàn trước sắp xếp đơn vị hành chính. |
| `land_type_code` | string[] | Loại đất. |
| `price_min`, `price_max` | integer | Khoảng giá, đồng. |
| `area_min`, `area_max` | number | Khoảng diện tích, mét vuông. |
| `status` | string[] | Mặc định `published`. |
| `article55_passed_only` | boolean | Chỉ tin đã đạt đủ 4 điều kiện. |
| `bbox` | string | Khung nhìn bản đồ. |
| `sort` | string | `-published_at` (mặc định), `price_vnd`, `-price_vnd`, `-area_m2`. |

Thân phản hồi (200):

```json
{
  "data": [
    {
      "id": "01932b70-1001-7a2b-8c3d-4e5f60718293",
      "case_code": "CT-NK-025-148",
      "title": "Đất ở đô thị mặt tiền Trần Hưng Đạo",
      "address_display": "Số 15 Trần Hưng Đạo, Phường Tân An",
      "admin_unit": { "code": "92TA", "name": "Phường Tân An" },
      "land_type": { "code": "ODT", "name": "Đất ở tại đô thị" },
      "area_m2": 312.40,
      "price_vnd": 2850000000,
      "price_per_m2": 9123559,
      "status": "published",
      "article55_passed_count": 4,
      "verified_by_agency": "Sở Nông nghiệp và Môi trường",
      "verified_at": "2026-12-06T00:00:00+07:00",
      "map_sheet_no": "42",
      "parcel_no": "148",
      "certificate_no": "CT 024781",
      "term_type": "indefinite",
      "cover_image_url": "https://.../thumb/01932b70.jpg",
      "published_at": "2026-12-06T08:30:00+07:00",
      "centroid": { "lon": 105.7654, "lat": 10.0318 }
    }
  ],
  "meta": { "page": 1, "page_size": 20, "total_items": 247, "total_pages": 13,
            "sort": "-published_at" }
}
```

| Quy tắc | Nội dung |
|---|---|
| QT-L1 | Không cần đăng nhập. Phản hồi không chứa thông tin cá nhân chủ sử dụng. |
| QT-L2 | Số điện thoại liên hệ chỉ trả khi `listing.show_contact_phone = true`, và luôn ở dạng che một phần. |
| QT-L3 | Phản hồi được cache ở CDN 60 giây theo khoá gồm toàn bộ tham số truy vấn. |
| QT-L4 | `price_per_m2` do server tính, không nhận từ client. |
| QT-L5 | Đề xuất của tài liệu (task T1.C6). `GET /api/v1/listings/{id}` trả `blockchain_anchor` theo lược đồ công khai `PublicAnchorRef` gồm đúng ba trường `status`, `verification_code`, `anchored_at`; không có mã băm, `tx_hash`, số khối hay tên lớp sổ cái ([bảo mật](09-bao-mat.md)). Lô chưa được lớp primary xác nhận thì `verification_code` và `anchored_at` là `null`, giao diện hiện "đang chờ ghi mốc". **Không bao giờ trả hay hiển thị mã giả**. Nguồn của mã xác minh còn `CC-103`; từ task T2.C10 áp **đề xuất mặc định** `QT-VC9`, `QT-VC10` (mục 3.16): `verification_code` là mã trong `blockchain.verification_code`, đọc qua `AnchorService` (`RecordAnchorStatus.verification_code`). Quy tắc hiển thị (task T2.C1, từ báo cáo T1.10b): giao diện chỉ hiện mã khi `status = confirmed` **và** `verification_code` khác `null`; `status = confirmed` mà `verification_code` là `null` (khoảng giữa lúc lô được xác nhận và lúc gán mã) vẫn hiện "đang chờ ghi mốc", không hiện "đã ghi mốc" trơn và không sinh mã. |
| QT-L6 | Đề xuất của tài liệu (task T1.C6). `GET /api/v1/listings/{id}` trả `supplementary_checks` (mã kiểm, căn cứ, kết quả, nguồn, thời điểm), tách khỏi `article55` và không cộng vào `article55_passed_count`. Mảng rỗng là chưa kiểm, không phải đạt. |
| QT-L7 | Route giao diện của chi tiết tin là `/tin/:id` theo `listing.id` (uuid): bảng `listing` không có mã tin đọc được ([màn hình](07-man-hinh.md) `C-04`). |

### 3.4 Bản đồ

| Phương thức | Đường dẫn | Vai trò | Mô tả |
|---|---|---|---|
| GET | `/api/v1/tiles/listings/{z}/{x}/{y}.mvt` | guest | Lớp thửa đất đang rao bán. Nhận tham số lọc giống `/listings`. |
| GET | `/api/v1/tiles/admin-units/{z}/{x}/{y}.mvt` | guest | Lớp ranh giới phường, xã. |
| GET | `/api/v1/tiles/planning/{z}/{x}/{y}.mvt` | guest | Lớp quy hoạch sử dụng đất. |
| GET | `/api/v1/tiles/price-zones/{z}/{x}/{y}.mvt` | guest | Lớp bản đồ giá đất theo vùng. |
| GET | `/api/v1/tiles/parcels/{z}/{x}/{y}.mvt` | guest | Lớp hình học thửa đất, thuộc tính chỉ từ view công khai `shared.public_land_parcel`. Dưới mức thu phóng nhỏ nhất trả tile rỗng (`CẦN CHỐT: T1.9-PARCEL-MIN-ZOOM`, mặc định 15). Đề xuất của tài liệu, task T1.C6. |
| GET | `/api/v1/map/clusters` | guest | Cụm gom thửa ở mức thu nhỏ. Trả tâm cụm, số thửa, khoảng giá. |
| GET | `/api/v1/map/geocode` | guest | Tìm theo địa chỉ hoặc mã thửa, trả toạ độ và mức thu phóng đề nghị. Tham số `q` (bắt buộc), `admin_unit_code`, `limit` (1–10, mặc định 5); trả mảng ứng viên `GeocodeResult` (`kind`, `label`, `admin_unit`, `parcel_code`, `point`, `zoom`, `bbox`), mảng rỗng khi không thấy. |
| GET | `/api/v1/map/parcels/{parcel_code}/planning` | guest | Tra cứu thửa đất có thuộc quy hoạch thu hồi hay giao thông không. Trả `ParcelPlanning`: `planning_status` nguyên văn từ VNPT iLIS, `planning_affected_area_m2`, `is_affected` (null khi chưa có dữ liệu, không được hiển thị thành "không vướng"). Chưa có bảng quy hoạch nên chưa trả loại quy hoạch hay tên dự án (`CẦN CHỐT: T1.9-PLANNING-LAYER`, `CC-139`). `planning_affected_area_m2` đọc từ view công khai `shared.public_land_parcel` (cột thêm ở task T2.C1). |

`GET /api/v1/map/clusters` phản hồi:

```json
{
  "data": [
    { "lon": 105.7721, "lat": 10.0344, "parcel_count": 12,
      "price_min_vnd": 950000000, "price_max_vnd": 4200000000, "radius_m": 480,
      "status": null,
      "status_counts": { "published": 10, "pending_verification": 1, "restricted": 1 } }
  ],
  "meta": { "zoom": 13, "bbox": "105.74,10.02,105.79,10.06", "total_in_viewport": 34 }
}
```

| Quy tắc | Nội dung |
|---|---|
| QT-M1 | Tile trả `Content-Type: application/vnd.mapbox-vector-tile`, `Cache-Control: public, max-age=300` cho lớp tin rao bán và `max-age=86400` cho lớp ranh giới. |
| QT-M2 | Khoá cache tile gồm cả tham số lọc; không trộn tile của hai bộ lọc khác nhau. |
| QT-M3 | Mức thu phóng nhỏ hơn 12 không trả hình học từng thửa, chỉ trả cụm, để không đẩy hàng nghìn hình học về trình duyệt. |
| QT-M4 | `geo-tile` đọc trên read replica, không đọc trên primary. |
| QT-M5 | Đề xuất của tài liệu (task T1.C6, sửa ở T2.C1). Lược đồ `MapCluster` của `/map/clusters` còn hai trường `status`, `status_counts` (giá trị `listing_status`) nhưng **`land-parcel-service` không trả** và hai trường đánh dấu bỏ (`deprecated`): `listing_status` là dữ liệu của `transaction-service`, `land-parcel-service` không đọc chéo schema `transaction` (`ADR-001` hệ quả 1; báo cáo T1.6b). Trạng thái tin trên bản đồ lấy từ lớp `/tiles/listings` (chỉ tin đã công bố, view `transaction.public_listing`). Chú giải các trạng thái khác trên `MapSearch.dc.html`: `CC-147`. |
| QT-M6 | Ba lớp `listings`, `admin-units`, `parcels` do pg_tileserv phục vụ qua gateway (mục 1.9, đoạn "Tile bản đồ"); `z`, `x`, `y` là số nguyên, phản hồi `200 application/vnd.mapbox-vector-tile`. |

### 3.5 Hồ sơ giao dịch — phía công dân

| Phương thức | Đường dẫn | Vai trò | Mô tả |
|---|---|---|---|
| GET | `/api/v1/cases` | citizen | Hồ sơ của mình, kèm việc cần làm và hạn. |
| POST | `/api/v1/cases` | citizen | Tạo hồ sơ nháp cho một thửa đất. Idempotency bắt buộc. |
| GET | `/api/v1/cases/{id}` | citizen | Chi tiết hồ sơ: 7 bước, việc cần làm, giấy tờ, nhật ký. |
| PATCH | `/api/v1/cases/{id}` | citizen | Cập nhật hồ sơ nháp: hình thức giao dịch, phạm vi một phần, giá, các bên, tuỳ chọn công bố. |
| PUT | `/api/v1/cases/{id}/mortgage-detail` | citizen | Khai điều khoản thế chấp. Chỉ với `case_type = 'mortgage'`. |
| PUT | `/api/v1/cases/{id}/lease-detail` | citizen | Khai điều khoản cho thuê. Chỉ với `case_type = 'lease'`. |
| PUT | `/api/v1/cases/{id}/inheritance-detail` | citizen | Khai căn cứ thừa kế. Chỉ với `case_type = 'inheritance'`. |
| POST | `/api/v1/cases/{id}/precheck` | citizen | Tiền kiểm 4 điều kiện Điều 55 và đối chiếu giá khai. Chỉ ở `draft`, `awaiting_supplement` (`QT-PC1`, đề xuất). |
| POST | `/api/v1/cases/{id}/documents` | citizen | Tải giấy tờ kèm theo. |
| DELETE | `/api/v1/cases/{id}/documents/{doc_id}` | citizen | Xoá tệp đã tải khi hồ sơ còn ở trạng thái nháp. |
| GET | `/api/v1/cases/{id}/fee-estimate` | citizen | Phí và thuế tạm tính theo giá vừa khai. |
| POST | `/api/v1/cases/{id}/submit` | citizen | Ký số và gửi hồ sơ. Idempotency bắt buộc. |
| POST | `/api/v1/cases/{id}/cancel` | citizen | Thu hồi hồ sơ. Trạng thái được thu hồi: `[CẦN CHỐT]` `CC-119` (mục 3.2 chương 01 và mục 6.1 chương 03 nói khác nhau); tới khi chốt theo cạnh của chương 01 mục 3.3. Thân chỉ có `reason_text` tuỳ chọn (lời của công dân, không phải quyết định hành chính). |
| GET | `/api/v1/cases/{id}/supplements` | citizen | Yêu cầu bổ sung đang mở, kèm hạn 15 ngày. |
| POST | `/api/v1/cases/{id}/supplements/{sup_id}/fulfil` | citizen | Nộp hồ sơ bổ sung. |
| GET | `/api/v1/cases/{id}/timeline` | citizen | Nhật ký xử lý, chỉ mục hiển thị cho công dân. |
| GET | `/api/v1/cases/{id}/intake-receipt` | citizen | Giấy tiếp nhận hồ sơ điện tử (chương 01 bước 2), tải qua presigned URL. Mẫu giấy: `[CẦN CHỐT]` `CC-170`. Thêm ở task T2.C3, đề xuất. Task T2.C5 (đề xuất): presigned URL lấy bằng gRPC `DocumentService.GetDownloadUrl`; đã tiếp nhận mà chưa có tệp trả `404 NOT_FOUND` với `details` trường `intake_receipt`, vấn đề `not_generated` (chưa tiếp nhận: trường `case`, `not_received`); task T2.C6 (đề xuất): có `signed_document_key` mà `DocumentService.GetDownloadUrl` trả `NOT_FOUND` cũng là `404` `intake_receipt`/`not_generated`, không phải `502`; `document-service` không phản hồi trả `502 INTEGRATION_UNAVAILABLE`. |
| GET | `/api/v1/case-procedures?case_type=` | guest | Các bước và thời hạn dự kiến theo hình thức giao dịch, thời hạn đọc từ `system_setting`. Thêm ở task T2.C3 ([màn hình](07-man-hinh.md) mục 2, endpoint còn thiếu mục 4), đề xuất. |
| GET | `/api/v1/document-types?case_type=` | guest | Thành phần hồ sơ theo hình thức (`document_type`, `document-service`). Không có giấy tờ nhân thân. Thêm ở task T2.C3 (cùng mục 4), đề xuất. |

#### `POST /api/v1/cases`

Vai trò: `citizen`. Header: `Idempotency-Key` bắt buộc.

```json
{
  "parcel_code": "032-TA-2025",
  "case_type": "transfer",
  "is_partial": false,
  "partial_area_m2": null,
  "partial_description": null,
  "acting_via_delegation_id": null,
  "decedent_national_id": null
}
```

`decedent_national_id` chỉ dùng với `case_type = inheritance` (`QT-C2a`).

`case_type` nhận đủ **năm** giá trị của enum `case_type`, cả năm đều thuộc giai đoạn 1:

| Giá trị | Nghĩa | Có bước đặt cọc | Có tin rao bán | Bảng chi tiết bắt buộc |
|---|---|---|---|---|
| `transfer` | Chuyển nhượng | Có | Có, khi `publish_listing = true` | Không |
| `gift` | Tặng cho | Không | Không | Không |
| `inheritance` | Thừa kế | Không | Không | `case_inheritance_detail` |
| `mortgage` | Thế chấp | Không | Không | `case_mortgage_detail` |
| `lease` | Cho thuê | Không | Không | `case_lease_detail` |

Đường đi qua các trạng thái khác nhau theo `case_type`: xem [nghiệp vụ](01-nghiep-vu.md) mục 3.5. Client **không** được giả định mọi hồ sơ đều đi qua `deposit_held`.

Phản hồi (201):

```json
{
  "data": {
    "id": "01932b80-2002-7b3c-9d4e-5f60718293a4",
    "case_code": "CT-TA-012-033",
    "case_type": "transfer",
    "state": "draft",
    "step_no": 1,
    "parcel": {
      "parcel_code": "032-TA-2025",
      "address_text": "Số 88 Nguyễn Văn Cừ, Phường Tân An",
      "area_m2": 420.00,
      "land_type": { "code": "ODT", "name": "Đất ở tại đô thị" },
      "certificate_no": "CT 031204"
    },
    "is_partial": false,
    "partial_area_m2": null,
    "partial_description": null,
    "created_at": "2026-12-08T09:12:00+07:00",
    "version": 1
  }
}
```

| Quy tắc | Nội dung |
|---|---|
| QT-C1 | Thửa đất phải có `trade_status` khác `locked`, `restricted` và `not_digitized`; nếu không trả `PARCEL_NOT_TRADABLE` kèm `trade_status_reason`. `trade_status = 'in_case'` **không** còn tự động chặn: chỉ nói thửa đang có hồ sơ mở, còn mở được hình thức nào thì do ma trận tương thích quyết định. |
| QT-C2 | Công dân phải là chủ sử dụng đang đứng tên (`parcel_owner.national_id_hash` khớp), hoặc là người được uỷ quyền đang hiệu lực có `submit_case` trong `scope_actions`. **Ngoại lệ thừa kế:** `case_type = inheritance` theo `QT-C2a`. |
| QT-C2a | Đề xuất của tài liệu (task T3.C2, từ báo cáo T3.4), chờ `CC-207`; [nghiệp vụ](01-nghiep-vu.md) mục 1 "Người lập hồ sơ theo hình thức", `BR-091`. Với `case_type = inheritance` người lập hồ sơ là **người thừa kế**, không phải chủ sử dụng. Thân phải có `decedent_national_id` (12 chữ số; thiếu hoặc gửi kèm hình thức khác: `400 VALIDATION_FAILED`). Service băm số này bằng cùng muối với `parcel_owner.national_id_hash` (`CC-123`) và đối chiếu với các chủ sử dụng đang đứng tên của thửa: phải khớp đúng một dòng. Không khớp trả `403 PERMISSION_DENIED` không kèm `details` (như người không có quyền, để không dò được ai đứng tên thửa nào). Khớp: tạo dòng `case_party` vai `decedent` từ dữ liệu `parcel_owner` (họ tên, băm, số che; `citizen_id` rỗng) và dòng vai `heir` của người lập hồ sơ (`citizen_link_method = creator`). Số định danh rõ không lưu, không trả lại. Người lập hồ sơ không xoá được hai dòng này qua `PATCH /cases/{id}`. **Trường sửa được trên hai dòng này** (thống nhất với `QT-C9f` ở task T3.C3, đề xuất của tài liệu): dòng `heir` của người lập hồ sơ sửa được `share_pct`, `share_area_m2` (phần nhận), `relation_to_subject` (quan hệ với người để lại di sản, chờ đối chiếu dân cư ở bước 3) và `resides_abroad` (công dân tự khai, transaction V009); không sửa được `full_name`, số định danh, `is_minor` (suy từ ngày sinh trong dữ liệu dân cư), `role`, `party_kind`, và các trường của tổ chức (`tax_code`, `representative_name`, `head_office_address`; gửi kèm thì `400 VALIDATION_FAILED`, `details[].issue = immutable`). Dòng `decedent` không sửa được trường nào: gửi kèm `id` của nó với bất kỳ trường nào ngoài `id`, `role`, `party_kind` thì `400`, `details[].issue = decedent_managed_by_system`. **Họ tên và số định danh của dòng `heir` người lập hồ sơ** (task T3.C3, đề xuất): lấy từ `identity-service` qua gRPC `AccessService.ResolveCitizenBySubject` (`full_name`, `national_id_hash`, `national_id_masked`, trường 5, 4, 6), tức dữ liệu VNeID mà identity đã lưu khi đăng nhập (ràng buộc 8), không do công dân nhập, không ghi nhãn chờ xác minh. **Kiểm tương thích hình thức** (task T3.C3, đề xuất): người thừa kế không đứng tên thửa nên `GET /me/parcels/{parcel_code}/allowed-case-types` trả `403` với họ (endpoint chỉ cho chủ sử dụng đang đứng tên, không đổi); màn `C-19` bước 1 **không gọi** endpoint này. Ma trận tương thích kiểm khi `POST /cases` theo thứ tự: (1) kiểm thân (`400`), (2) đối chiếu `decedent_national_id` (`403` không `details`), (3) chỉ sau khi khớp mới kiểm `QT-C1` và ma trận tương thích (`422 PARCEL_NOT_TRADABLE`, `422 CASE_TYPE_INCOMPATIBLE`; mã hồ sơ đang mở chỉ trả khi người gọi là một bên của hồ sơ đó, như `QT-ATC3`). Thứ tự này để người không khớp không đọc được tình trạng hồ sơ của thửa. Trigger CSDL vẫn là phán quyết cuối như mọi hình thức. Người được những người thừa kế uỷ quyền: theo nhánh uỷ quyền của `QT-C2` (`acting_via_delegation_id`). Giấy chứng tử và căn cứ thừa kế kiểm ở bước 3, không kiểm khi tạo nháp. Thửa không nằm trong `/me/parcels` của người thừa kế: giao diện cho nhập mã thửa trên Giấy chứng nhận của người để lại di sản. |
| QT-C3 | **Một thửa đất được có nhiều hồ sơ mở đồng thời, theo ma trận tương thích** (`transaction_type_compatibility`, xem [nghiệp vụ](01-nghiep-vu.md) mục 3.4). Cặp không tương thích trả `422 CASE_TYPE_INCOMPATIBLE` kèm `reason` nguyên văn từ cơ sở dữ liệu và `case_code` của hồ sơ đang mở. Quy tắc cũ "một thửa một hồ sơ mở" đã bỏ; không trả `CONFLICT_DUPLICATE` cho trường hợp này nữa. |
| QT-C3a | Cặp tương thích có `requires_disjoint_area = true` thì cả hai hồ sơ phải là hồ sơ một phần: thiếu thì trả `422 CASE_PARTIAL_SCOPE_REQUIRED`. |
| QT-C3b | `is_partial = true` bắt buộc kèm `partial_area_m2` lớn hơn 0 và `partial_description` không rỗng; thiếu thì trả `422 CASE_PARTIAL_SCOPE_UNDEFINED`. Giai đoạn 1 chỉ `mortgage` và `lease` cho phép `is_partial = true`; hình thức khác trả `VALIDATION_FAILED`. |
| QT-C3c | Tổng `partial_area_m2` của các hồ sơ một phần đang mở trên thửa không được vượt `land_parcel.area_m2`; vượt thì trả `422 CASE_PARTIAL_AREA_EXCEEDED`. |
| QT-C4 | `case_code` sinh ngay khi tạo nháp, không chờ tới lúc gửi, để công dân có mã tra cứu. |
| QT-C4a | Đề xuất của tài liệu (task T2.C10, từ báo cáo V2 ghi nhận G3, thay `CẦN CHỐT: T2.6-MAP-SHEET-FORMAT`), không phải bản chốt. Không sinh được mã hồ sơ thì trả `422 PARCEL_NOT_TRADABLE`, **không** trả `500`, không tạo nháp, không cấp số thứ tự: (a) `land_parcel.map_sheet_no` không đúng quy tắc nhóm thứ 3 ở [mô hình dữ liệu](03-mo-hinh-du-lieu.md) mục 2.2 (chỉ chữ số, giá trị 1–999), `details` `issue = case_code_map_sheet_unsupported`; (b) phường, xã của thửa không có `admin_unit.short_code` (dữ liệu nạp trước ràng buộc `chk_admin_unit_active_short_code`), `details` `issue = case_code_unit_short_code_missing`. Hai trường hợp là lỗi dữ liệu nguồn (iLIS hoặc danh mục), công dân không tự sửa được: ghi nhật ký kỹ thuật kèm `admin_unit_code` và `map_sheet_no`, không ghi `audit_log`. Cách đánh mã cho số tờ có chữ hoặc hậu tố: `CC-190`. |
| QT-C5 | Hồ sơ nháp tự lưu; không có trạng thái trung gian nào khác giữa `draft` và `submitted`. |

Mã lỗi: `AUTH_REQUIRED`, `AUTH_IDENTITY_LEVEL_INSUFFICIENT`, `CONSENT_REQUIRED`, `PARCEL_NOT_TRADABLE` (kể cả `QT-C4a`), `PARCEL_DATA_LOCKED`, `PERMISSION_DENIED`, `CONFLICT_DUPLICATE`, `IDEMPOTENCY_KEY_REQUIRED`.

#### `PATCH /api/v1/cases/{id}`

Vai trò: `citizen`. Chỉ khi `state = 'draft'`. Header `If-Match` bắt buộc.

```json
{
  "case_type": "transfer",
  "is_partial": false,
  "partial_area_m2": null,
  "partial_description": null,
  "declared_price_vnd": 4620000000,
  "payment_mode": "through_platform",
  "publish_listing": true,
  "allow_price_publication": true,
  "show_phone_on_listing": false,
  "parties": [
    { "role": "transferee", "party_kind": "citizen", "national_id": "0920xxxxx882",
      "share_pct": null, "share_area_m2": null, "relation_to_subject": null }
  ]
}
```

Ví dụ hồ sơ thừa kế chia cho ba người nhận theo tỷ lệ:

```json
{
  "case_type": "inheritance",
  "parties": [
    { "role": "decedent", "party_kind": "citizen", "national_id": "0920xxxxx100" },
    { "role": "heir", "party_kind": "citizen", "national_id": "0920xxxxx201",
      "share_pct": 50.0000, "relation_to_subject": "con" },
    { "role": "heir", "party_kind": "citizen", "national_id": "0920xxxxx202",
      "share_pct": 25.0000, "relation_to_subject": "con" },
    { "role": "heir", "party_kind": "citizen", "national_id": "0920xxxxx203",
      "share_pct": 25.0000, "relation_to_subject": "con" }
  ]
}
```

Ba trường mới trên hồ sơ và ba trường mới trên bên tham gia:

| Trường | Nơi | Kiểu | Quy tắc |
|---|---|---|---|
| `is_partial` | hồ sơ | boolean | Thế chấp hoặc cho thuê **một phần** thửa đất. Mặc định `false`. Giai đoạn 1 chỉ `mortgage` và `lease` được đặt `true`. |
| `partial_area_m2` | hồ sơ | number, 2 chữ số thập phân | Diện tích phần bị ràng buộc, mét vuông. Bắt buộc và lớn hơn 0 khi `is_partial = true`. |
| `partial_description` | hồ sơ | string | Mô tả vị trí phần đó bằng lời. Bắt buộc và không rỗng khi `is_partial = true`. |
| `share_pct` | bên tham gia | number, 4 chữ số thập phân | Tỷ lệ phần nhận, lớn hơn 0 và không quá 100. Dùng cho thừa kế nhiều người nhận và tặng cho một phần. Tổng các dòng vai `heir` phải bằng đúng 100 khi `share_mode = 'percentage'`. |
| `share_area_m2` | bên tham gia | number, 2 chữ số thập phân | Phần nhận tính bằng diện tích, khi các bên chia theo diện tích thay vì theo tỷ lệ. Tổng các dòng vai `heir` phải bằng `land_parcel.area_m2` khi `share_mode = 'area'`. |
| `relation_to_subject` | bên tham gia | string | Quan hệ với người để lại di sản hoặc với bên tặng cho, phục vụ xét miễn thuế. `[CẦN CHỐT]` Danh mục giá trị của trường này chờ cơ quan thuế chốt; giai đoạn này nhận chuỗi tự do và không dùng để tính thuế tự động. Ai trả lời: Chi cục Thuế khu vực. |

Vai của bên tham gia theo hình thức giao dịch, lấy từ enum `case_party_role`:

| `case_type` | Cặp vai bắt buộc | Vai dùng thêm được |
|---|---|---|
| `transfer` | `transferor`, `transferee` | `co_owner`, `delegate`, `notary_office` |
| `gift` | `donor`, `donee` | `co_owner`, `delegate`, `notary_office` |
| `inheritance` | `decedent`, `heir` (nhiều dòng) | `co_owner`, `delegate`, `notary_office` |
| `mortgage` | `mortgagor`, `mortgagee` | `co_owner`, `delegate`, `notary_office` |
| `lease` | `lessor`, `lessee` | `co_owner`, `delegate`, `notary_office` |

Phản hồi 200 kèm kết quả đối chiếu giá:

```json
{
  "data": {
    "id": "01932b80-2002-7b3c-9d4e-5f60718293a4",
    "state": "draft",
    "declared_price_vnd": 4620000000,
    "declared_price_per_m2": 11000000,
    "reference_price_vnd": 4057200000,
    "price_deviation_pct": 13.87,
    "price_assessment": "above_table",
    "price_message": "Giá khai cao hơn giá tham chiếu nhà nước 13,87%. Giá khai thấp hơn bảng giá có thể bị cơ quan thuế ấn định lại.",
    "risk_flags": [],
    "version": 4
  }
}
```

| Quy tắc | Nội dung |
|---|---|
| QT-C6 | `price_assessment` nhận `above_table`, `near_table`, `below_table`. `below_table` khi `price_deviation_pct < -price_underreport_pct` (mặc định âm 10%), và sinh `case_risk_flag` mã `low_price`. |
| QT-C7 | `reference_price_vnd` chốt theo bảng giá và hệ số K đang hiệu lực tại thời điểm cập nhật; lưu kèm `reference_price_period_id`. Công thức theo [mô hình dữ liệu](03-mo-hinh-du-lieu.md) mục 3.6: giá bảng × hệ số K × diện tích. Ví dụ trên là thửa 420,00 m² đất ở tại đô thị vị trí 1, giá bảng 8.400.000 đồng/m², K = 1,15: 8.400.000 × 1,15 × 420 = 4.057.200.000 đồng (khớp `reference_price.total_vnd` ở mục 3.2); làm tròn còn `CC-105`. Không xác định được giá tham chiếu (thiếu vùng giá, vị trí hoặc hệ số K hiệu lực) thì `reference_price_vnd` là null và thao tác cần giá tham chiếu trả `422 PRICE_REFERENCE_UNAVAILABLE` (mục 1.5), không dùng giá bảng chưa nhân K thay thế. |
| QT-C8 | Bên nhận chuyển nhượng xác định bằng số định danh; hệ thống đối chiếu Cơ sở dữ liệu quốc gia về dân cư qua `vneid-connector`. Công dân **không** phải tải ảnh Căn cước của bên nhận. |
| QT-C9a | Đề xuất của tài liệu (task T2.C12, từ báo cáo T2.21). Phản hồi 200 của `PATCH` **không** có `parties` hay bên tham gia nào: chỉ gồm các trường của `CasePriceAssessment` ở trên (`id`, `state`, giá khai, giá tham chiếu, chênh lệch, đánh giá, cờ rủi ro, `version`). Khi thân có `parties`, mọi bên tham gia **trừ dòng của chính công dân tạo hồ sơ** được thay bằng danh sách gửi lên trong cùng giao dịch; client muốn hiển thị lại các bên (đã che số định danh) thì gọi `GET /api/v1/cases/{id}`. Lý do: phản hồi này phục vụ khối đối chiếu giá (`UI-14`) sau mỗi lần lưu nháp; trả kèm các bên thì phải che số định danh thêm một chỗ nữa mà không có màn hình nào cần. Kiểm đủ cặp vai bắt buộc (bảng trên) không làm ở `PATCH` mà ở bước gửi (`CASE_PARTY_ROLE_MISSING`, `QT-C15a`), để công dân lưu nháp dở được. |
| QT-C9 | `allow_price_publication = true` thì hệ thống tạo bản ghi `consent` mục đích `price_publication`. |
| QT-C9a | Đổi `case_type` trên hồ sơ nháp chạy lại toàn bộ phép kiểm tương thích với các hồ sơ đang mở trên thửa. Đổi sang một hình thức không tương thích trả `422 CASE_TYPE_INCOMPATIBLE`. |
| QT-C9b | Gửi vai không thuộc cặp hợp lệ của `case_type` hiện tại trả `VALIDATION_FAILED` kèm `details` ghi vai không hợp lệ. Ví dụ gửi vai `heir` cho `case_type = 'mortgage'`. |
| QT-C9c | `share_pct` và `share_area_m2` loại trừ nhau trên cùng một hồ sơ: dùng cái nào do `case_inheritance_detail.share_mode` quyết định. Gửi cả hai trả `VALIDATION_FAILED`. |
| QT-C9d | Kiểm tổng phần nhận chạy ở cơ sở dữ liệu ở mức câu lệnh, nên `PATCH` thêm từng người nhận một không bị chặn giữa đường; phép kiểm đủ 100% chốt ở bước gửi hồ sơ (`CASE_INHERITANCE_SHARE_INVALID`). |
| QT-C9f | Đề xuất của tài liệu (task T3.C2, từ báo cáo T3.5), sửa cách thay toàn bộ của `QT-C9a`. Mỗi phần tử `parties` có thể mang `id` của dòng đã lưu: có `id` thì giữ dòng đó và chỉ sửa các trường gửi kèm (phần nhận `share_pct`, `share_area_m2`; quan hệ `relation_to_subject`; `resides_abroad`; trường của tổ chức `tax_code`, `representative_name`, `head_office_address` với dòng `party_kind = organization`), không phải gửi lại số định danh; `role`, `party_kind` và số định danh không đổi qua `id` (`details[].issue = immutable`). Ngoại lệ ở `QT-C2a`: dòng `heir` của người lập hồ sơ thừa kế không sửa trường tổ chức; dòng `decedent` không sửa trường nào. Không có `id` thì thêm dòng mới, `national_id` bắt buộc với cá nhân. **Dòng vắng trong mảng** (làm rõ ở task T3.C3, đề xuất của tài liệu, khớp hiện thực T3.7): chia ba loại. (a) Dòng thường: vắng thì bị xoá. (b) Dòng của người lập hồ sơ (`citizen_link_method = creator`) và dòng `decedent` của hồ sơ thừa kế: **không bắt buộc gửi lại**; vắng thì giữ nguyên, không xoá, không sửa, không lỗi; muốn sửa (ví dụ khai phần nhận của chính mình trên dòng `heir`) thì gửi kèm `id`. (c) Dòng mà `*-detail` đang trỏ tới (`mortgagee_party_id`, `lessee_party_id`, `decedent_party_id`) và không thuộc loại (b): **bắt buộc gửi lại** bằng `id`; vắng trả `400 VALIDATION_FAILED`, `details[].issue = party_referenced`, `details[].value` là `id` dòng đó. Vì `decedent_party_id` luôn trỏ dòng `decedent` thuộc loại (b), hồ sơ thừa kế không trả `party_referenced` cho dòng đó. Giao diện gửi lại mọi dòng muốn giữ bằng `id` vẫn đúng với cả ba loại. `id` không thuộc hồ sơ: `400`, `details[].issue = not_found`. |
| QT-C9e | `publish_listing = true` chỉ hợp lệ với `case_type = 'transfer'`; hình thức khác trả `VALIDATION_FAILED`. Thế chấp và cho thuê không có bước công bố tin rao bán và không có bước đặt cọc. |

#### `POST /api/v1/cases/{id}/precheck`

Vai trò: `citizen`. Tiền kiểm sơ bộ, ghi `verification_check` với `is_preliminary = true`.

Phản hồi (200):

```json
{
  "data": {
    "passed_count": 4,
    "total_count": 4,
    "is_preliminary": true,
    "checked_at": "2026-12-08T09:20:11+07:00",
    "conditions": [
      { "condition_code": "has_certificate", "legal_clause": "Khoản 1 Điều 55 Luật Kinh doanh bất động sản 2023",
        "result": "pass", "data_source": "ilis",
        "source_reference": "GCN CT 031204 đứng tên bạn — đối chiếu khớp hệ thống đăng ký đất đai" },
      { "condition_code": "no_dispute", "legal_clause": "Khoản 2 Điều 55 Luật Kinh doanh bất động sản 2023",
        "result": "pass", "data_source": "ward_committee",
        "source_reference": "Không có đơn tranh chấp, khiếu nại nào đối với thửa đất này" },
      { "condition_code": "no_seizure", "legal_clause": "Khoản 3 Điều 55 Luật Kinh doanh bất động sản 2023",
        "result": "pass", "data_source": "enforcement_agency",
        "source_reference": "Không có văn bản ngăn chặn từ toà án hoặc cơ quan thi hành án" },
      { "condition_code": "within_term", "legal_clause": "Khoản 4 Điều 55 Luật Kinh doanh bất động sản 2023",
        "result": "pass", "data_source": "ilis",
        "source_reference": "Thời hạn sử dụng đất: lâu dài — đối chiếu Giấy chứng nhận và hệ thống đăng ký đất đai" }
    ],
    "supplementary_checks": [
      { "check_code": "no_right_restriction", "legal_clause": "Luật Đất đai 2024; không thuộc Điều 55 Luật Kinh doanh bất động sản 2023",
        "result": "pass", "data_source": "planning_db",
        "source_reference": "Không thuộc quy hoạch thu hồi đất, không thuộc hành lang bảo vệ công trình" }
    ],
    "notice": "Kết quả kiểm tra này là sơ bộ theo dữ liệu hiện có. Cán bộ sẽ xác thực lại chính thức ở bước 3 của quy trình, và kiểm tra thêm giấy tờ nhân thân, tình trạng hôn nhân."
  }
}
```

Điều kiện 3 và 4 lấy từ `parcel_restriction` đang hiệu lực. Nguồn Toà án nhân dân chưa liên thông, nên khi không tìm được dữ liệu điều kiện 3 trả `result: "manual_check"` kèm `evidence_note` nói rõ phải cán bộ tra cứu thủ công, **không** trả `pass`.

| Mã | Quy tắc |
|---|---|
| QT-PC1 | Đề xuất của tài liệu (task T4.C4, từ báo cáo V4 lần 1 lỗi L5). **Trạng thái được tiền kiểm**: chỉ `draft` và `awaiting_supplement`, là hai trạng thái công dân còn chỉnh hồ sơ ([nghiệp vụ](01-nghiep-vu.md) bước 1 và bổ sung hồ sơ). Trạng thái khác (đã gửi, đang xác thực, đã có kết luận chính thức, đã công bố…) trả `422 CASE_INVALID_TRANSITION`, không ghi dòng `verification_check` hay `supplementary_check` nào. Hiện thực T4.26 đang áp đúng tập này. `[CẦN CHỐT]` `CC-237`: `awaiting_supplement` có thuộc tập hay chỉ `draft` (mã trong mã nguồn `T4.26-PRECHECK-STATES`). |
| QT-PC2 | Đề xuất của tài liệu (task T4.C4, L5), khớp [nghiệp vụ](01-nghiep-vu.md) bước 3 ("chạy lại kiểm 4 điều kiện Điều 55 chính thức"). **Kết quả có giá trị là kết luận chính thức**: với mỗi điều kiện (và mỗi kiểm bổ sung), dòng hiện hành (`superseded_at IS NULL`) có `is_preliminary = false` thắng dòng `is_preliminary = true`, **không xét thời điểm** `checked_at`; chỉ khi chưa có kết luận chính thức mới dùng bản tự kiểm. Quy tắc này áp cho mọi chỗ hiển thị (chi tiết hồ sơ của công dân và cán bộ, tóm tắt, trang công khai) **và** cho dữ liệu gửi tổ chức công chứng ([tích hợp](05-tich-hop.md), dòng "sàn → công chứng": kết quả kiểm 4 điều kiện Điều 55). Hiện thực: một hàm chọn duy nhất (`Article55Service.Effective`, `EffectiveSupplementary` ở `transaction-service`) cho mọi nơi; không nơi nào tự chọn theo `checked_at` mới nhất. |

#### `PUT /api/v1/cases/{id}/mortgage-detail`

Vai trò: `citizen`. Chỉ khi `state = 'draft'` và `case_type = 'mortgage'`. Header `If-Match` bắt buộc. Ghi `case_mortgage_detail`, một dòng cho một hồ sơ.

```json
{
  "mortgagee_party_id": "01932b85-...",
  "credit_institution_name": "Ngân hàng thương mại cổ phần ...",
  "credit_institution_code": "...",
  "secured_amount_vnd": 2000000000,
  "term_from": "2027-01-15",
  "term_to": "2032-01-15",
  "term_note": null
}
```

| Quy tắc | Nội dung |
|---|---|
| QT-MD1 | `mortgagee_party_id` phải trỏ tới một dòng bên tham gia của chính hồ sơ này, vai `mortgagee`. Bên nhận thế chấp **không** lưu trùng trong bảng chi tiết. |
| QT-MD2 | `secured_amount_vnd` lớn hơn 0, số nguyên đơn vị đồng. |
| QT-MD3 | `term_to` rỗng khi hợp đồng ghi thời hạn theo nghĩa vụ được bảo đảm; khi đó `term_note` bắt buộc không rỗng. `term_to` khác rỗng thì phải lớn hơn `term_from`. |
| QT-MD4 | `credit_institution_name` chốt tại thời điểm nộp hồ sơ, không đổi khi tổ chức đổi tên về sau. |
| QT-MD5 | `registration_no`, `registered_at`, `release_document_no`, `released_at` là **chỉ đọc** với công dân: `registration_no` do cán bộ ghi khi hoàn tất đăng ký (`QT-F15`), `registered_at` do hệ thống ghi cùng lúc. Gửi lên bị bỏ qua, không lỗi. Sửa ở task T3.C2 (đề xuất của tài liệu; bản trước ghi "trả `details`" nhưng phản hồi `200` không có chỗ cho `details`): phản hồi `200` có `meta.ignored_fields` (`IgnoredFieldsMeta`) liệt kê tên trường chỉ đọc đã bị bỏ qua, mảng rỗng khi không có. Cùng quy tắc cho `PUT /cases/{id}/lease-detail` và `/inheritance-detail` (trường chỉ đọc `id`, `case_id`, `version`, `land_term_end_date`, `heir_share_total`). |
| QT-MD6 | Thiếu bảng chi tiết này tại thời điểm gửi hồ sơ thì trả `422 CASE_TYPE_DETAIL_MISSING`. |
| QT-MD7 | Đề xuất của tài liệu (task T3.C2, từ báo cáo T3.5 theo artboard `SubmitMortgage`). Thêm `credit_institution_branch` (chi nhánh, phòng giao dịch nơi ký) và `loan_purpose` (`business`, `housing`, `consumption`, `other`; thông tin thống kê, không ảnh hưởng điều kiện). Danh mục tổ chức tín dụng chưa có endpoint (`CC-85`): giai đoạn này giao diện cho nhập `credit_institution_name` tự do, `credit_institution_code` để trống; danh sách gợi ý trên artboard không phải dữ liệu đã duyệt. |
| QT-MD8 | Đề xuất của tài liệu (task T3.C2, theo hiện thực T3.4). `If-Match` của ba `PUT /cases/{id}/mortgage-detail`, `/lease-detail`, `/inheritance-detail` là `version` của **hồ sơ** (`transaction_case.version`), không phải `version` của dòng chi tiết. Ghi thành công tăng `version` hồ sơ, `ETag` phản hồi là giá trị mới; `version` trong thân phản hồi là của dòng chi tiết, chỉ để hiển thị. |

#### `PUT /api/v1/cases/{id}/lease-detail`

Vai trò: `citizen`. Chỉ khi `state = 'draft'` và `case_type = 'lease'`. Ghi `case_lease_detail`.

```json
{
  "lessee_party_id": "01932b86-...",
  "lease_from": "2027-02-01",
  "lease_to": "2032-01-31",
  "rent_amount_vnd": 15000000,
  "rent_cycle": "monthly",
  "rent_note": null,
  "sublease_allowed": false
}
```

| Quy tắc | Nội dung |
|---|---|
| QT-LD1 | `rent_cycle` lấy từ enum `lease_rent_cycle`: `monthly`, `quarterly`, `semiannual` (thêm ở task T3.C2, `transaction` V009, đề xuất, theo artboard "Sáu tháng một lần"), `yearly`, `lump_sum`. |
| QT-LD2 | `lease_to` phải lớn hơn `lease_from`, và **không được vượt `land_parcel.term_end_date`** khi thửa có `term_type = 'fixed_term'`. Vượt thì trả `422 CASE_LEASE_TERM_EXCEEDS_LAND_TERM` kèm `reason` nguyên văn từ cơ sở dữ liệu; phản hồi kèm `land_term_end_date` để giao diện chỉ đúng mốc. |
| QT-LD3 | `rent_amount_vnd` lớn hơn 0, số nguyên đơn vị đồng. Với `rent_cycle = 'lump_sum'` là tổng tiền thuê cả kỳ. |
| QT-LD4 | Thiếu bảng chi tiết này tại thời điểm gửi hồ sơ thì trả `422 CASE_TYPE_DETAIL_MISSING`. |
| QT-LD5 | Đề xuất của tài liệu (task T3.C2, từ báo cáo T3.5 theo artboard `SubmitLease`). Thêm `land_use_purpose` (mục đích sử dụng đất trong thời gian thuê, chữ tự do). Bên thuê là tổ chức: dòng `case_party` vai `lessee`, `party_kind = organization`, `full_name` là tên tổ chức, cùng `tax_code`, `representative_name`, `head_office_address` (gửi trong `parties` của `PATCH /cases/{id}`); đối chiếu Cơ sở dữ liệu quốc gia về đăng ký doanh nghiệp khi có đầu nối (`CC-20`), tới đó cán bộ kiểm ở bước 3. Phản hồi `200` có `meta.ignored_fields` như `QT-MD5`. `GET /me/parcels/{parcel_code}/allowed-case-types` trả `open_cases[].lease_to` để giao diện hiện "Hợp đồng đến ...". |

#### `PUT /api/v1/cases/{id}/inheritance-detail`

Vai trò: `citizen`. Chỉ khi `state = 'draft'` và `case_type = 'inheritance'`. Ghi `case_inheritance_detail`.

```json
{
  "decedent_party_id": "01932b87-...",
  "basis": "will",
  "will_document_no": "...",
  "will_notary_organization": "...",
  "declaration_document_no": "...",
  "declaration_notarized_at": "2026-11-20T10:00:00+07:00",
  "share_mode": "percentage"
}
```

| Quy tắc | Nội dung |
|---|---|
| QT-ID1b | `basis` lấy từ enum `inheritance_basis`: `will` theo di chúc, `law` theo pháp luật. `basis = 'will'` thì `will_document_no` bắt buộc không rỗng. |
| QT-ID2b | `share_mode` nhận `percentage` hoặc `area`. `percentage` thì các dòng vai `heir` dùng `share_pct`; `area` thì dùng `share_area_m2`. |
| QT-ID3b | Người nhận và tỷ lệ phần nhận **không** nằm trong bảng chi tiết này mà ở các dòng bên tham gia vai `heir` (`PATCH /api/v1/cases/{id}`). |
| QT-ID4b | Đổi `share_mode` khi đã có người nhận thì trả `VALIDATION_FAILED` nếu các dòng hiện có không khai trường tương ứng. |
| QT-ID5b | Thiếu bảng chi tiết này tại thời điểm gửi hồ sơ thì trả `422 CASE_TYPE_DETAIL_MISSING`. |
| QT-ID6b | Đề xuất của tài liệu (task T3.C2, từ báo cáo T3.5 theo artboard `SubmitInheritance`). Thêm `decedent_died_on`, `decedent_last_residence_text` (công dân khai theo giấy chứng tử, cán bộ đối chiếu ở bước 3, `CC-207`). Mỗi dòng bên tham gia có `is_me` (dòng của công dân đang đăng nhập, để giao diện nhận dòng `heir` của người khai và cho khai phần nhận của chính mình), `is_minor` (chỉ đọc, hệ thống suy từ ngày sinh trong dữ liệu dân cư, null khi chưa biết) và `resides_abroad` (công dân khai). Hai cờ chỉ để cán bộ xét riêng, không chặn gửi. Phản hồi `200` có `meta.ignored_fields` như `QT-MD5`. |

#### `GET /api/v1/transaction-type-compatibility`

Vai trò: `guest`. Dữ liệu tra cứu, cache CDN 1 giờ. Nguồn: bảng `transaction_type_compatibility`, đủ 25 cặp có thứ tự.

```json
{
  "data": [
    { "type_a": "mortgage", "type_b": "lease", "is_compatible": true,
      "requires_disjoint_area": true,
      "reason": "The chap mot phan va cho thue mot phan tren hai phan dien tich khong chong lan",
      "legal_basis": null,
      "approved_by_label": null, "approved_at": null },
    { "type_a": "transfer", "type_b": "mortgage", "is_compatible": false,
      "requires_disjoint_area": false,
      "reason": "Phai giai chap truoc khi chuyen nhuong",
      "legal_basis": null,
      "approved_by_label": null, "approved_at": null }
  ],
  "meta": { "total_items": 25, "matrix_is_symmetric": true, "loaded_pairs": 25 }
}
```

| Quy tắc | Nội dung |
|---|---|
| QT-TC1 | Ma trận **đối xứng**: ô (A, B) luôn bằng ô (B, A). `PUT` ghi cả hai ô trong một giao dịch; ghi lệch hai ô là lỗi dữ liệu và `meta.matrix_is_symmetric` trả `false` để giám sát phát hiện. |
| QT-TC2 | `meta.loaded_pairs` nhỏ hơn 25 nghĩa là ma trận chưa nạp đủ. Khi đó mọi thao tác tạo hồ sơ chạm vào cặp còn thiếu trả `500 COMPATIBILITY_MATRIX_NOT_LOADED`, **không** mặc định cho qua và cũng không mặc định chặn hết. |
| QT-TC3 | `reason` là chuỗi do cơ quan nhập, lưu không dấu để trùng khớp với thông điệp trigger. Giao diện hiện kèm câu tiếng Việt có dấu do tầng API ánh xạ theo cặp hình thức, không hiện thẳng chuỗi này làm thông điệp chính. |
| QT-TC4 | `[CẦN CHỐT]` Toàn bộ ma trận cần Văn phòng Đăng ký đất đai thành phố duyệt trước khi nạp. Bốn ô do tài liệu suy ra chưa được xác nhận: `transfer` với `lease`, `mortgage` với `mortgage`, `lease` với `lease` khi cho thuê toàn bộ thửa, và cách xác định hai phần diện tích có chồng lấn hay không khi phần cho thuê chỉ mô tả bằng lời. Xem [nghiệp vụ](01-nghiep-vu.md) mục 3.4. Ai trả lời: Văn phòng Đăng ký đất đai thành phố. |
| QT-TC5 | `PUT /api/v1/admin/transaction-type-compatibility/{type_a}/{type_b}` bắt buộc có `approved_by_label` và `approved_at`: không cho sửa ma trận mà không ghi ai duyệt. Mỗi lần sửa ghi `audit_log` với `category = 'config_change'`. |

#### `GET /api/v1/me/parcels/{parcel_code}/allowed-case-types`

Vai trò: `citizen`. Giao diện gọi endpoint này **trước** khi hiện danh sách hình thức giao dịch, để không cho công dân đi hết một luồng khai rồi mới bị chặn ở bước gửi.

```json
{
  "data": {
    "parcel_code": "032-TA-2025",
    "area_m2": 420.00,
    "trade_status": "in_case",
    "committed_partial_area_m2": 120.00,
    "remaining_partial_area_m2": 300.00,
    "open_cases": [
      { "case_code": "TC-TA-012-040", "case_type": "mortgage", "state": "verifying",
        "is_partial": true, "partial_area_m2": 120.00,
        "partial_description": "Phan giap duong Nguyen Van Cu, chieu ngang 6 m" }
    ],
    "allowed": [
      { "case_type": "lease", "allowed": true, "requires_partial": true,
        "max_partial_area_m2": 300.00, "reason": null },
      { "case_type": "transfer", "allowed": false, "requires_partial": false,
        "max_partial_area_m2": null,
        "reason": "Phai giai chap truoc khi chuyen nhuong",
        "blocking_case_code": "TC-TA-012-040" },
      { "case_type": "gift", "allowed": false, "requires_partial": false,
        "max_partial_area_m2": null,
        "reason": "Tang cho loai tru moi hinh thuc khac",
        "blocking_case_code": "TC-TA-012-040" },
      { "case_type": "inheritance", "allowed": false, "requires_partial": false,
        "max_partial_area_m2": null,
        "reason": "Thua ke loai tru moi hinh thuc khac",
        "blocking_case_code": "TC-TA-012-040" },
      { "case_type": "mortgage", "allowed": false, "requires_partial": false,
        "max_partial_area_m2": null,
        "reason": "Giai doan 1 chua mo hinh hoa thu tu uu tien giua nhieu ben nhan the chap",
        "blocking_case_code": "TC-TA-012-040" }
    ]
  }
}
```

| Quy tắc | Nội dung |
|---|---|
| QT-ATC1 | Phản hồi luôn có đủ **năm** dòng trong `allowed`, một dòng cho mỗi giá trị `case_type`, kể cả dòng không mở được. Giao diện hiện cả năm kèm lý do, không ẩn đi, để công dân biết vì sao. |
| QT-ATC2 | `reason` lấy nguyên văn từ `transaction_type_compatibility.reason` của cặp bị chặn, không tự diễn giải lại. |
| QT-ATC3 | `blocking_case_code` chỉ hiện với hồ sơ của **chính công dân này** hoặc hồ sơ mà công dân là một bên tham gia. Với hồ sơ của người khác trên cùng thửa (trường hợp đồng sở hữu), trả `blocking_case_code: null` và `reason` vẫn hiện, không tiết lộ mã hồ sơ của người khác. |
| QT-ATC4 | `remaining_partial_area_m2` bằng `area_m2` trừ tổng `partial_area_m2` của các hồ sơ một phần đang mở. Giao diện dùng làm giới hạn trên cho ô nhập diện tích. |
| QT-ATC5 | Kết quả của endpoint này là **gợi ý hiển thị**, không phải phán quyết. Phán quyết cuối là trigger ở cơ sở dữ liệu tại thời điểm tạo hoặc gửi hồ sơ, vì giữa hai lần gọi có thể có người khác vừa mở hồ sơ. |
| QT-ATC6 | Đề xuất của tài liệu (task T3.C3, từ báo cáo T3.7, T3.10). Chỉ người tạo được hồ sơ thường trên thửa theo `QT-C2` gọi được endpoint công dân: chủ sử dụng đang đứng tên (`parcel_owner.citizen_id` của dòng hiện hành) hoặc người được uỷ quyền đang hiệu lực có `submit_case` (hiện thực T3.7 mới nhận chủ sử dụng; nhánh uỷ quyền làm cùng `/me/delegations`, `CẦN CHỐT: T3.C0-DELEGATIONS`); người khác trả `403 PERMISSION_DENIED`. Người thừa kế lập hồ sơ thừa kế không đứng tên thửa nên nhận `403`: màn `C-19` bước 1 không gọi endpoint này, ma trận tương thích kiểm ở `POST /cases` sau bước đối chiếu người để lại di sản (`QT-C2a`). Không mở endpoint này cho người thừa kế, vì nó trả diện tích còn lại và hồ sơ đang mở trên thửa mà người gọi chưa được chứng minh có quyền xem. |

#### `POST /api/v1/cases/{id}/documents`

Vai trò: `citizen`. `multipart/form-data`.

| Phần | Kiểu | Bắt buộc | Mô tả |
|---|---|---|---|
| `document_type_code` | string | có | Mã trong `document_type`. |
| `file` | file | có | Tối đa theo `document_type.max_file_size_mb`, kiểu theo `allowed_mime_types`. |
| `supplement_request_id` | uuid | không | Nếu nộp theo một yêu cầu bổ sung. |

Phản hồi (201):

```json
{
  "data": {
    "id": "01932b81-3003-7c4d-ae5f-60718293a4b5",
    "document_type": { "code": "certificate_scan", "name": "Giấy chứng nhận quyền sử dụng đất (bản scan)" },
    "file_name": "GCN_CT031204.pdf",
    "version_no": 1,
    "size_bytes": 1258291,
    "signature_status": "not_applicable",
    "ocr_confidence": null,
    "review_status": "pending",
    "download_url": "https://.../presigned?...",
    "download_url_expires_at": "2026-12-08T09:30:00+07:00",
    "uploaded_at": "2026-12-08T09:25:00+07:00",
    "version": 1
  }
}
```

| Quy tắc | Nội dung |
|---|---|
| QT-C10 | Tải lại cùng `document_type_code` tạo bản ghi `version_no` tiếp theo, không ghi đè; bản cũ giữ nguyên để truy vết. |
| QT-C11 | `storage_key` không bao giờ trả về client. Tải tệp luôn qua presigned URL thời hạn 5 phút. |
| QT-C12 | Với loại giấy tờ `requires_digital_signature = true`, hệ thống kiểm chữ ký số và kiểm CRL hoặc OCSP; `signature_status = 'expired'` thì `review_status = 'resubmit_required'`. |
| QT-C13 | Giấy tờ nhân thân không nằm trong danh mục bắt buộc: hệ thống lấy từ VNeID. |
| QT-C13a | `ocr_confidence` thuộc **giai đoạn sau**. Trường giữ trong lược đồ API để không phải đổi hợp đồng về sau, nhưng **giai đoạn 1 luôn trả `null`**. Khối xác thực hồ sơ tự động đã tách khỏi phạm vi giai đoạn 1; client không được hiện trường này, không được lọc theo nó và không được dùng nó để quyết định điều gì. Khớp với [mô hình dữ liệu](03-mo-hinh-du-lieu.md), nơi cột được giữ lại kèm cùng ghi chú. |
| QT-C13b | Danh mục giấy tờ bắt buộc khác nhau theo `case_type`, đọc từ `document_type.applies_to_case_types`. Đủ năm hình thức đều có danh mục riêng. |

#### `POST /api/v1/cases/{id}/submit`

Vai trò: `citizen`. Header: `Idempotency-Key` bắt buộc.

```json
{
  "signature": { "signature_id": "sig-01JF8K2M...", "certificate_serial": "54:A1:..:9F" },
  "confirm_declaration": true
}
```

Phản hồi (200):

```json
{
  "data": {
    "id": "01932b80-2002-7b3c-9d4e-5f60718293a4",
    "case_code": "CT-TA-012-033",
    "state": "submitted",
    "step_no": 2,
    "submitted_at": "2026-12-08T09:40:00+07:00",
    "current_step_due_at": "2026-12-09T17:00:00+07:00",
    "assigned_branch": { "branch_code": "KV-I", "name": "Chi nhánh Văn phòng Đăng ký đất đai khu vực I" },
    "expected_timeline": [
      { "step_no": 2, "name": "Cơ quan tiếp nhận", "working_days": 1 },
      { "step_no": 3, "name": "Xác thực pháp lý", "working_days": 3 },
      { "step_no": 6, "name": "Công chứng hợp đồng", "working_days": 7 },
      { "step_no": 7, "name": "Nộp thuế và đăng bộ", "working_days": 10 }
    ],
    "version": 5
  }
}
```

| Quy tắc | Nội dung |
|---|---|
| QT-C14 | Chạy lại tiền kiểm Điều 55 và đọc lại trực tiếp VNPT iLIS tại thời điểm gửi. Nếu `block_submit_when_article55_failed = true` và còn điều kiện `fail` thì trả `CASE_ARTICLE55_FAILED`. |
| QT-C15 | Thiếu giấy tờ bắt buộc theo `document_type.applies_to_case_types` thì trả `VALIDATION_FAILED` kèm danh sách mã còn thiếu. |
| QT-C15a | Bước gửi hồ sơ chạy phép kiểm tính đủ ở cơ sở dữ liệu. Năm mã lỗi có thể trả: `CASE_PARTY_ROLE_MISSING` khi thiếu cặp vai bắt buộc theo `case_type`; `CASE_TYPE_DETAIL_MISSING` khi thiếu bảng chi tiết tương ứng; `CASE_INHERITANCE_SHARE_INVALID` khi tổng phần nhận của các bên vai `heir` chưa đủ; `CASE_TYPE_INCOMPATIBLE` khi trong lúc khai có người khác mở hồ sơ không tương thích trên cùng thửa; `CASE_PARTIAL_AREA_EXCEEDED` khi tổng diện tích các phần đã vượt diện tích thửa. Cả năm đều kèm `reason` nguyên văn từ cơ sở dữ liệu theo QT-ER1. |
| QT-C15b | Hồ sơ `mortgage` và `lease` không đi qua `deposit_held` và không sinh tin rao bán, nên `expected_timeline` của hai hình thức này không có bước 4 và bước 5. Client đọc `expected_timeline` từ phản hồi, không tự dựng danh sách bước theo giả định 7 bước giống nhau. |
| QT-C16 | Phân công tự động theo `registry_branch_coverage` của phường, xã nơi có đất, rồi chọn cán bộ `verification_officer` ít việc nhất trong chi nhánh. |
| QT-C17 | `current_step_due_at` tính theo lịch ngày làm việc trong `system_setting.working_calendar`, không cộng ngày thường. |
| QT-C18 | Phát sự kiện `case.state_changed` và `case.assigned`; ghi `audit_log`. |
| QT-C18a | Đề xuất của tài liệu (task T2.C10). Khối `signature` được kiểm theo `QT-SIG1`–`QT-SIG5` (mục 3.6) với người ký là công dân (`citizen_id`), `action_code = case.submit`, `target_type = transaction_case`, `target_id` là `id` hồ sơ, `target_version = null` (bước gửi không dùng `If-Match`). Chữ ký không hợp lệ trả `403 AUTH_SIGNATURE_INVALID`; không kiểm được trả `502 INTEGRATION_UNAVAILABLE`; hồ sơ giữ `draft`. Gắn chứng thư với công dân: `CC-189`. |
| QT-C19 | Đề xuất của tài liệu (task T3.C1), chờ `CC-204`. **Gắn bên giao dịch với tài khoản công dân.** Bên nhận chuyển nhượng, bên nhận tặng cho, người thừa kế... do người lập hồ sơ khai có `case_party.citizen_id` rỗng nếu chưa đăng nhập sàn. `transaction-service` gắn theo cùng cách `QT-P1a` (a): ở mỗi yêu cầu của phiên công dân, lấy `national_id_hash` từ `AccessService.ResolveCitizenBySubject` (băm có muối bí mật dùng chung, `CC-123`; không nhận số định danh từ client), rồi trong ngữ cảnh hệ thống (`app.actor_kind = system`, vì chính sách hàng chưa cho công dân thấy hồ sơ mình chưa được gắn) ghi `citizen_id`, `citizen_linked_at`, `citizen_link_method = national_id_hash_match` cho mọi dòng `case_party` có cùng `national_id_hash`, `citizen_id IS NULL`, `party_kind = citizen`, thuộc hồ sơ chưa ở trạng thái kết thúc (`completed`, `rejected`, `returned`, `cancelled`). Dòng đã có `citizen_id` khác: không ghi đè, ghi nhật ký kỹ thuật. Mỗi lần gắn ghi `audit_log` (`category = data_edit`, `action_code = case.party_link`; sửa ở task T3.C2: bản trước ghi `data_change`, không có trong enum `audit_action_category`) và phát sự kiện `case.party_linked` (mục 4.2, thêm ở task T3.C2, đề xuất) cùng giao dịch; `notification-service` tạo thông báo trong ứng dụng cho `citizen_id` từ sự kiện đó. Không có endpoint riêng; công dân không tự khai số định danh để nhận hồ sơ. Người lập hồ sơ tự là một bên: `citizen_link_method = creator`. |

### 3.6 Hồ sơ giao dịch — phía cán bộ

| Phương thức | Đường dẫn | Vai trò | Mô tả |
|---|---|---|---|
| GET | `/api/v1/admin/cases` | recv, verif, leader | Danh sách hồ sơ, lọc nhiều chiều, trong phạm vi phụ trách. Tham số `case_code` tra đúng một hồ sơ theo mã (task T2.C3; `GET /api/v1/cases` của công dân cũng có). |
| GET | `/api/v1/admin/cases/summary` | recv, verif, leader | Phân bố hồ sơ theo bước, số quá hạn, số chờ bổ sung, số chưa phân công. |
| GET | `/api/v1/admin/cases/{id}` | recv, verif, leader | Toàn bộ dữ liệu hồ sơ: thửa đất, các bên, giá và thuế, 4 điều kiện, giấy tờ, nhật ký, cờ rủi ro, bản ghi ghi mốc trên sổ cái đang là primary. |
| POST | `/api/v1/admin/cases/{id}/receive` | recv | Tiếp nhận hồ sơ, bước 2. Áp giới hạn hình thức giao dịch được giao. Header `If-Match` bắt buộc, `Idempotency-Key` tuỳ chọn (`QT-RC1`, task T2.C13). |
| POST | `/api/v1/admin/cases/{id}/assign` | leader, verif | Phân công hoặc chuyển cán bộ khác. |
| GET | `/api/v1/admin/cases/{id}/assignable-officers` | leader, verif | Cán bộ nhận được phân công cho hồ sơ (địa bàn, hình thức được giao, vai trò), kèm số hồ sơ đang phụ trách; nguồn `AccessService.ListOfficersForAssignment`. Thêm ở task T2.C3 (báo cáo T2.9), đề xuất. |
| POST | `/api/v1/admin/cases/bulk-assign` | leader | Phân công hàng loạt. |
| POST | `/api/v1/admin/cases/{id}/approve` | verif | Duyệt, chuyển bước. Idempotency và ký số bắt buộc. Áp giới hạn hình thức giao dịch được giao. |
| POST | `/api/v1/admin/cases/{id}/reject` | verif | Từ chối. Bắt buộc mã lý do theo mẫu, ký số, Idempotency. Áp giới hạn hình thức giao dịch được giao. |
| POST | `/api/v1/admin/cases/{id}/request-supplement` | recv, verif | Yêu cầu bổ sung, đặt hạn 15 ngày, dừng đếm thời hạn. |
| POST | `/api/v1/admin/cases/{id}/suspend` | verif | Tạm dừng do tranh chấp hoặc ngăn chặn. |
| POST | `/api/v1/admin/cases/{id}/resume` | verif | Tiếp tục xử lý sau khi đã gỡ ngăn chặn. |
| POST | `/api/v1/admin/cases/{id}/leader-approve` | leader | Duyệt cấp hai cho hồ sơ vượt ngưỡng giá trị. |
| POST | `/api/v1/admin/cases/{id}/start-registration` | verif, leader | Bắt đầu đăng ký biến động, bước 7 (`contract_signing` → `registering`), quyền `case.register`. Đề xuất của tài liệu, task T3.C1, xem `QT-F14`. |
| POST | `/api/v1/admin/cases/{id}/complete-registration` | verif, leader | Hoàn tất đăng ký biến động (`registering` → `completed`), quyền `case.register`, ký số và Idempotency bắt buộc. Đề xuất của tài liệu, task T3.C1, xem `QT-F15`. |
| POST | `/api/v1/admin/cases/{id}/notes` | recv, verif, leader | Ghi chú nội bộ (`visibility = internal`) hoặc trao đổi với công dân (`citizen`). Ghi một dòng `case_state_history` `action_code = note`, không đổi trạng thái (task T2.C3). Không thay được lý do từ chối. Quyền (task T2.C5, đề xuất, `CC-181`): cả hai `visibility` dùng `case.internal_note`; `citizen` thêm điều kiện người gọi là cán bộ đang được phân công hồ sơ hoặc `unit_leader` trong phạm vi, không đạt trả `403 PERMISSION_DENIED`. |
| GET | `/api/v1/admin/cases/{id}/history` | recv, verif, leader | Lịch sử trạng thái và quyết định đầy đủ. `actor_role_code` của mỗi dòng là vai trò thẩm quyền của thao tác, chọn theo [phân quyền](06-phan-quyen.md) `AC-060` (task T2.C10), không phải vai trò đầu tiên của tài khoản. |
| GET | `/api/v1/admin/workload` | leader | Khối lượng công việc theo cán bộ và thời gian xử lý trung bình theo bước. |
| POST | `/api/v1/admin/workload/rebalance` | leader | Cân đối lại tải giữa cán bộ cùng khu vực. |

| Quy tắc | Nội dung |
|---|---|
| QT-RC1 | Đề xuất của tài liệu (task T2.C13, từ báo cáo V2 lần 4 mục "đã biết": `/receive` không có `Idempotency-Key`). `POST /admin/cases/{id}/receive` giữ `If-Match` bắt buộc (mục 1.8; sai thì `409 CONFLICT_STALE_VERSION`) và **nhận thêm** `Idempotency-Key` **tuỳ chọn**. Có khoá: hành vi như mục 1.6 (cùng khoá, cùng thân trả lại kết quả lần đầu kèm `Idempotent-Replay: true`; cùng khoá khác thân `409 IDEMPOTENCY_KEY_REUSED`), để client gửi lại sau khi mất kết nối nhận được `200` thay vì `409`. Không có khoá: không lỗi; gửi trùng thì lần sau gặp `409 CONFLICT_STALE_VERSION` (version đã tăng) hoặc `422 CASE_INVALID_TRANSITION` (hồ sơ không còn `submitted`), không có thao tác nào bị ghi hai lần. Chọn tuỳ chọn thay vì bắt buộc vì tiếp nhận không phải quyết định pháp lý có ký số như `/approve`, `/reject`, cạnh trạng thái một chiều đã chặn ghi trùng, và để không phá client đang gọi không kèm khoá. Khi `/receive` thêm khối `signature` ([màn hình](07-man-hinh.md) `A-03`, `CC-195`) thì chuyển thành bắt buộc như `/approve`. Việc còn lại: `transaction-service` nhận và lưu khoá khi có (hiện chưa đọc); web nên gửi khoá. |

#### `GET /api/v1/admin/cases`

Vai trò: `recv`, `verif`, `leader`.

| Tham số | Kiểu | Mô tả |
|---|---|---|
| `state` | string[] | Trạng thái. |
| `step_no` | integer[] | Bước 1 đến 8. |
| `case_type` | string[] | Hình thức giao dịch, đủ năm giá trị: `transfer`, `gift`, `inheritance`, `mortgage`, `lease`. |
| `is_partial` | boolean | Chỉ hồ sơ một phần (thế chấp hoặc cho thuê một phần thửa). |
| `admin_unit_code` | string[] | Địa bàn. Luôn bị giao với phạm vi dữ liệu của cán bộ. |
| `registry_branch_id` | uuid | Chi nhánh. |
| `officer_id` | uuid | Cán bộ phụ trách. Giá trị đặc biệt `unassigned` lọc hồ sơ chưa phân công. |
| `sla_breached` | boolean | Quá hạn thời hạn xử lý. |
| `has_risk_flag` | string[] | Mã cờ rủi ro, ví dụ `low_price`. |
| `submitted_from`, `submitted_to` | date | Khoảng ngày nộp. |
| `value_min`, `value_max` | integer | Khoảng giá trị. |
| `q` | string | Tìm theo mã hồ sơ, mã thửa, địa chỉ. |
| `sort` | string | `-submitted_at` (mặc định), `current_step_due_at`, `-declared_price_vnd`. |

Thân phản hồi (200):

```json
{
  "data": [
    {
      "id": "01932b90-4004-7d5e-bf60-718293a4b5c6",
      "case_code": "CT-NK-025-148",
      "case_type": "transfer",
      "state": "verifying",
      "step_no": 3,
      "parcel": { "parcel_code": "148-TA-2026", "area_m2": 312.40,
                  "admin_unit": { "code": "92TA", "name": "Phường Tân An" } },
      "declared_price_vnd": 2850000000,
      "price_deviation_pct": 8.80,
      "risk_flags": [],
      "assigned_officer": { "id": "01932b4f-2d88-7c04-b1a7-5e9d0c7f6a12", "full_name": "Trần Hải" },
      "submitted_at": "2026-11-18T14:40:00+07:00",
      "current_step_due_at": "2026-11-21T17:00:00+07:00",
      "sla_breached": true,
      "sla_breach_days": 6,
      "version": 18
    }
  ],
  "meta": {
    "page": 1, "page_size": 20, "total_items": 1842, "total_pages": 93,
    "facets": {
      "by_state": { "draft": 214, "submitted": 186, "verifying": 412, "published": 368,
                    "deposit_held": 241, "contract_signing": 178, "registering": 157,
                    "completed": 86 },
      "by_case_type": { "transfer": 1204, "gift": 152, "inheritance": 198,
                        "mortgage": 241, "lease": 47 },
      "sla_breached": 14, "awaiting_supplement": 63, "suspended": 7,
      "has_risk_flag": 21, "unassigned": 38, "is_partial": 54
    }
  }
}
```

| Quy tắc | Nội dung |
|---|---|
| QT-AC1 | Mọi truy vấn áp bộ lọc phạm vi dữ liệu ở tầng truy cập dữ liệu. Cán bộ gửi `admin_unit_code` ngoài phạm vi thì giá trị đó bị loại khỏi điều kiện, và `meta` ghi `scope_filtered: true`. |
| QT-AC2 | `facets` tính trong cùng truy vấn (dùng `GROUPING SETS`), không gọi thêm endpoint. |
| QT-AC3 | Vai trò `admin` (quản trị hệ thống) gọi endpoint này trả `PERMISSION_DENIED` vì `role.can_view_case_content = false`. |
| QT-AC4 | Endpoint này là hành động **đọc**, nên **không** áp giới hạn hình thức giao dịch được giao: cán bộ vẫn phải tra cứu được hồ sơ của hình thức khác trên cùng thửa đất, vì một thửa được có nhiều hồ sơ mở. Giới hạn chỉ áp cho hành động quyết định. |

#### `GET /api/v1/admin/cases/{id}`

Vai trò: `recv`, `verif`, `leader`. Thân phản hồi: `OfficerCaseDetail` (`contracts/openapi/transaction-service.openapi.yaml`). Các quy tắc dưới đây là **đề xuất của tài liệu** (task T4.C0, từ báo cáo V3 lần 2 ghi nhận G-17, G-20), không phải bản chốt.

| Quy tắc | Nội dung |
|---|---|
| QT-CD1 | `current_certificate_id` luôn có mặt trong phản hồi, giá trị là `transaction_case.current_certificate_id` (null theo `QT-F15a`). |
| QT-CD2 | `parcel_detail` là `OfficerCaseParcelDetail`: `transaction-service` dựng từ gRPC `LandParcelService.GetParcel` của thửa. `certificates` **bắt buộc** (mọi giấy của thửa, gồm giấy đã thay thế hoặc thu hồi, mỗi giấy có `id`, `certificate_no`, `issued_date`, `status`; mảng rỗng khi thửa chưa có giấy) và `address_resolution_status` **bắt buộc** (lấy từ `Parcel.address_resolution_status`). `owners`, `case_history`, `admin_unit_candidates` không bắt buộc; cán bộ xem ở `GET /api/v1/admin/parcels/{id}`. Giao diện `A-03` hiện cảnh báo "Thửa có nhiều Giấy chứng nhận đang hiệu lực, kiểm lại giấy mới trước khi hoàn tất" khi `current_certificate_id` null **và** `certificates` có từ hai giấy `status = issued` (`QT-F15a`). Không gọi được `land-parcel-service` thì trả `502 INTEGRATION_UNAVAILABLE`, không trả `parcel_detail` thiếu trường. Từ task T4.C3 (từ báo cáo T4.7): phần tử `certificates` khai lại kiểu bốn trường bắt buộc trong lược đồ để client sinh được kiểu đối tượng; nội dung không đổi. |
| QT-CD5 | Đề xuất của tài liệu (task T4.C3, từ báo cáo T4.7). `OfficerCaseDetail` có `reference_price_vnd` (`transaction_case.reference_price_vnd`, null khi chưa tính), cùng giá trị với `GET /api/v1/admin/cases/{id}/price-assessment`, để `A-03` đối chiếu giá khai mà không gọi thêm. |
| QT-CD3 | `sla.step_limit_working_days` là `null` khi bước hiện tại không có hạn (hồ sơ đã kết thúc hoặc trạng thái không tính hạn); giao diện hiện "Không áp dụng", không hiện số 0. |
| QT-CD4 | `fees.items[].waive_reason` là `fee_item.waive_reason`: có giá trị khi `status = waived`, null với trạng thái khác (`QT-F27`). Áp cho cả `GET /api/v1/cases/{id}/fees` phía công dân vì cùng lược đồ `FeeItem`; giao diện hiển thị nguyên văn, không tự dựng câu. |

#### Kiểm chữ ký số của thao tác (`QT-SIG`)

Đề xuất của tài liệu (task T2.C10, từ báo cáo V2 ghi nhận G2, thay `CẦN CHỐT: T2.6-SIGNATURE-VERIFY`), không phải bản chốt. Áp cho mọi thao tác của `transaction-service` có khối `signature` trong thân: `/approve`, `/reject`, `/leader-approve` và `POST /api/v1/cases/{id}/submit` (`QT-C18a`). `/receive` hiện chưa có khối `signature` trong đặc tả dù [bảo mật](09-bao-mat.md) mục 9.3 ghi tiếp nhận phải ký số; khi thêm khối đó thì áp cùng quy tắc với `action_code = case.receive`. Cùng quy tắc đã áp cho gỡ ngăn chặn ở `QT-R7`.

| Quy tắc | Nội dung |
|---|---|
| QT-SIG1 | **Trước khi ghi quyết định** (trước khi mở giao dịch ghi `transaction_case`, `case_state_history`, `outbox_event`), service gọi `DocumentService.VerifySignature` (gRPC) với `signature_id`, `certificate_serial`, người ký (`officer_id` của token cán bộ, hoặc `citizen_id` khi công dân nộp), `signed_digest` và **bắt buộc** `signed_object` theo [bảo mật](09-bao-mat.md) mục 9.4a: `action_code` là mã thao tác ghi `audit_log` của chính thao tác (`case.approve`, `case.reject`, `case.leader_approve`, `case.leader_reject` khi `/leader-approve` có `decision = reject`, `case.submit`), `target_type = transaction_case`, `target_id` là `id` hồ sơ, `target_version` là giá trị `If-Match` đã chuẩn hoá (chuỗi, `null` khi thao tác không dùng `If-Match`), `body` là thân yêu cầu bỏ khối `signature`. Không gọi kiểm thì không được ghi: không có cờ, cấu hình hay nhánh nào nhận `signature_id` mà không kiểm. |
| QT-SIG2 | `valid = false` (mọi `failure_reason`, kể cả `digest_mismatch`, `signer_mismatch`, `certificate_revoked`) trả `403 AUTH_SIGNATURE_INVALID`, không ghi thay đổi, không ghi `audit_log` quyết định (lần kiểm đã được `document-service` lưu). Không đưa `failure_reason` vào `message`; được đưa vào `details` `[{"field": "signature", "issue": "<failure_reason>"}]`. |
| QT-SIG3 | `VerifySignature` trả `UNAVAILABLE`, `DEADLINE_EXCEEDED` hoặc không gọi được: trả `502 INTEGRATION_UNAVAILABLE` (mục 1.5), không ghi thay đổi; client thử lại được với cùng `Idempotency-Key`. `INVALID_ARGUMENT` từ `VerifySignature` (ví dụ `target_version` có số 0 đứng đầu) trả `400 VALIDATION_FAILED`. `details` của lỗi 400 này (task T2.C11, đề xuất, từ báo cáo T2.6f): `[{"field": "signature", "issue": "invalid_argument"}]`; khi `If-Match` sai dạng thì như mục 9.4a ở [bảo mật](09-bao-mat.md), `details` trỏ header `If-Match`. Riêng trường hợp `document-service` từ chối vì có cả `citizen_id` và `officer_id` (gRPC `INVALID_ARGUMENT` kèm `google.rpc.BadRequest` có vi phạm trường `citizen_id`, mô tả `conflicts_with_officer_id`): `issue` là `conflicts_with_officer_id`. Đây là lỗi lập trình của bên gọi (token công dân không mang `officer_id` và ngược lại), service nên chặn trước khi gọi. |
| QT-SIG4 | Thiếu khối `signature` ở thao tác bắt buộc ký số trả `403 AUTH_SIGNATURE_REQUIRED` như trước (`QT-AC7`). Thứ tự kiểm: bốn chặng của [phân quyền](06-phan-quyen.md) mục 7.1 trước, chữ ký sau (`AC-051`), rồi mới ghi. |
| QT-SIG5 | Ghi `case_state_history.signature_id` bằng `signature_id` đã kiểm hợp lệ. `signed_at` của phản hồi `VerifySignature` không thay thời điểm quyết định. |
| QT-SIG6 | Đề xuất của tài liệu (task T2.C11, thay `CẦN CHỐT: T2.5b-SIGNER-BINDING`; nhánh công dân sửa ở task T2.C12 từ báo cáo V2 lần 3 ghi nhận G-SEC1; `CC-176`, `CC-189` còn mở). **Chứng thư phải thuộc đúng người gọi.** Cán bộ: chứng thư trong bản ghi chữ ký ở nhà cung cấp phải trùng (`certificate_issuer` so theo tên phân biệt đã chuẩn hoá, `certificate_serial`) của một dòng `signer_certificate_binding` `active` của chính `officer_id` ([mô hình dữ liệu](03-mo-hinh-du-lieu.md) mục 6.4b, "Dạng lưu và cách so tên phân biệt"); không có thì `signer_mismatch`. Không còn hai cách gắn của T2.5b (UID trong chứng thư bằng `officer.id`, cấu hình `Signatures:SignerBindings`). **Công dân**, theo thứ tự: (a) chứng thư trùng (tổ chức cấp, số sê-ri) của một dòng `signer_certificate_binding` `active` của **bất kỳ** cán bộ nào thì `signer_mismatch`: đó là chứng thư cán bộ dùng cho thao tác công vụ, không dùng làm chữ ký của công dân; không có tham số nào bỏ bước này. (b) `document-service` lấy số định danh qua `AccessService.GetCitizenSignerIdentity` và đọc số định danh trong chủ thể chứng thư (thuộc tính UID dạng `CCCD:<12 chữ số>` hoặc `CMND:<số>`, hoặc `serialNumber` cùng dạng; dạng chính xác theo từng tổ chức cấp: `[CẦN CHỐT]` `CC-192`); khớp thì `evidence.signer_binding = national_id`; lệch thì `signer_mismatch`. (c) Chứng thư **không mang số định danh nhận ra được**: mặc định đề xuất là **từ chối**, `valid = false`, `failure_reason = signer_identity_unverifiable`, vì không có cách nào khác chứng minh chứng thư là của công dân đang đăng nhập (báo cáo V2 lần 3: công dân nộp được hồ sơ bằng chữ ký của cán bộ GL01). Tham số cấu hình `Signatures:CitizenCertificateIdentity` nhận `required` (mặc định, áp cho mọi môi trường) hoặc `when_present` (cách của T2.C10, T2.C11: không kiểm gắn, ghi `evidence.signer_binding = not_checked_cc189`); chỉ đặt `when_present` khi chủ đầu tư chốt `CC-189` theo hướng đó. Tham số này chỉ đổi nhánh (c): nó **không** phải cờ tắt kiểm chữ ký, không bỏ được kiểm chuỗi chứng thư, hiệu lực, thu hồi, mã băm, bước (a) và bước (b) khi chứng thư có số định danh (`QT-SIG1` vẫn áp nguyên). Giá trị khác hai giá trị trên: service không khởi động. `GetCitizenSignerIdentity` trả không có số định danh (tài khoản chưa định danh mức 2) thì `signer_identity_unverifiable`; không gọi được thì `UNAVAILABLE` (bên gọi trả `502 INTEGRATION_UNAVAILABLE`, `QT-SIG3`). Hệ quả cần biết: cán bộ nộp hồ sơ cá nhân của mình với tư cách công dân phải ký bằng chứng thư khác chứng thư đã khai cho tài khoản cán bộ (ghi ở `CC-189`). Chữ ký không bắt buộc đi qua `signing_request` (mục 3.6a): quy tắc gắn áp cho mọi chữ ký, kể cả chữ ký có được bằng đường khác sau này (USB token). |


**Danh mục `failure_reason` của `DocumentService.VerifySignature`** (đề xuất của tài liệu, task T2.C12, ghi lại các mã `document-service` đang trả và thêm `signer_identity_unverifiable`). Bên gọi đưa nguyên mã vào `details[].issue` của `403 AUTH_SIGNATURE_INVALID` (`QT-SIG2`); `QT-SB3` dùng cùng mã trong `details[].issue` của `422 SIGNER_CERTIFICATE_NOT_REGISTERED` cho các mã về chứng thư. Mã mới chỉ thêm vào bảng này trước rồi mới dùng; client gặp mã lạ thì hiện câu chung của `AUTH_SIGNATURE_INVALID`.

| `failure_reason` | Nghĩa |
|---|---|
| `signature_not_found` | Nhà cung cấp không có bản ghi chữ ký cho `signature_id`. |
| `certificate_serial_mismatch` | `certificate_serial` gửi kèm khác số sê-ri của chứng thư trong bản ghi chữ ký. |
| `digest_mismatch` | Mã băm đã ký khác `signed_digest`, hoặc chuỗi JCS của `signed_object` không băm ra `signed_digest`. |
| `signature_mismatch` | Giá trị chữ ký không kiểm được bằng khoá công khai của chứng thư. |
| `signer_mismatch` | Chứng thư không thuộc người gọi (`QT-SIG6`): cán bộ không có dòng gắn `active` khớp; công dân dùng chứng thư đang gắn cho cán bộ, hoặc số định danh trong chứng thư khác số định danh từ VNeID; dòng gắn đã thu hồi (`QT-SB5`). |
| `signer_identity_unverifiable` | Thêm ở T2.C12. Công dân ký bằng chứng thư không mang số định danh nhận ra được (`QT-SIG6` bước c, `Signatures:CitizenCertificateIdentity = required`), hoặc tài khoản công dân không có số định danh. |
| `certificate_expired` | Chứng thư hết hạn tại thời điểm kiểm (chữ ký cá nhân không có dấu thời gian tin cậy riêng). |
| `untrusted_chain` | Chuỗi không tới được gốc tin cậy đã cấu hình. |
| `chain_invalid` | Chuỗi chứng thư sai vì lý do khác (chữ ký trong chuỗi, ràng buộc cơ bản). |
| `key_usage_not_signing` | Chứng thư không có mục đích `digitalSignature` hoặc `nonRepudiation`. |
| `certificate_revoked` | OCSP hoặc CRL báo đã thu hồi. |
| `certificate_invalid` | Chứng thư không đạt vì lý do khác không có mã riêng ở trên. |
| `no_revocation_info` | Chứng thư không có điểm OCSP hay CRL nào để kiểm. OCSP và CRL có nhưng không phản hồi thì không phải `failure_reason`: gRPC `UNAVAILABLE`, bên gọi `502`. |

Ba mã `malformed_signature`, `not_signed`, `modified_after_signing` chỉ dùng cho chữ ký trên tệp PDF của giấy tờ (`case_document.signature_info.reason`), không do `VerifySignature` trả.
#### `POST /api/v1/admin/cases/{id}/approve`

Vai trò: `verif`. Header: `Idempotency-Key`, `If-Match`. Quyền: `case.approve`.

```json
{
  "verification_results": [
    { "condition_code": "has_certificate", "result": "pass", "data_source": "ilis",
      "source_reference": "GCN CT 024781 đối chiếu khớp VNPT iLIS lúc 18/11 14:42" },
    { "condition_code": "no_dispute", "result": "pass", "data_source": "ward_committee",
      "source_reference": "Không có đơn khiếu nại; Ủy ban nhân dân Phường Tân An xác nhận 19/11" },
    { "condition_code": "no_seizure", "result": "pass", "data_source": "enforcement_agency",
      "source_reference": "Không có văn bản ngăn chặn từ Cơ quan Thi hành án dân sự" },
    { "condition_code": "within_term", "result": "pass", "data_source": "ilis",
      "source_reference": "Thời hạn sử dụng đất lâu dài theo Giấy chứng nhận CT 024781" }
  ],
  "supplementary_check_results": [
    { "check_code": "no_right_restriction", "result": "pass", "data_source": "planning_db",
      "source_reference": "Tra cứu lớp quy hoạch: không thuộc diện thu hồi, không thuộc hành lang bảo vệ công trình",
      "evidence_note": "Đã nhận văn bản trả lời của Phòng Quy hoạch ngày 05/12" }
  ],
  "note": "Đủ điều kiện theo Điều 55, chuyển bước công bố trên sàn.",
  "signature": { "signature_id": "sig-01JF8K2M...", "certificate_serial": "54:A1:..:9F" }
}
```

Phản hồi (200) khi không vượt ngưỡng:

```json
{
  "data": {
    "id": "01932b90-4004-7d5e-bf60-718293a4b5c6",
    "case_code": "CT-NK-025-148",
    "state": "published",
    "step_no": 4,
    "verified_at": "2026-12-08T14:32:08+07:00",
    "published_at": "2026-12-08T14:32:08+07:00",
    "listing_id": "01932b70-1001-7a2b-8c3d-4e5f60718293",
    "current_step_due_at": "2026-12-09T17:00:00+07:00",
    "audit_log_id": "01932b99-7007-7a0b-8c1d-2e3f40516273",
    "version": 19
  }
}
```

Phản hồi (200) khi vượt ngưỡng duyệt hai cấp:

```json
{
  "data": {
    "state": "pending_leader_approval",
    "step_no": 3,
    "requires_two_level_approval": true,
    "threshold_vnd": 10000000000,
    "declared_price_vnd": 12400000000,
    "message": "Giá trị giao dịch vượt ngưỡng 10 tỷ đồng, cần lãnh đạo đơn vị duyệt thêm.",
    "version": 19
  }
}
```

| Quy tắc | Nội dung |
|---|---|
| QT-AC4 | Phải gửi kết quả cho **đủ** các điều kiện đang bật trong `system_setting.article55_enabled_conditions`; thiếu thì trả `VALIDATION_FAILED`. |
| QT-AC5 | Còn điều kiện khác `pass` thì trả `CASE_ARTICLE55_FAILED`; muốn kết thúc hồ sơ thì phải dùng `/reject` với mã lý do tương ứng. |
| QT-AC6 | Trước khi ghi, hệ thống đọc lại trực tiếp VNPT iLIS và `parcel_restriction`; phát sinh ngăn chặn mới thì trả `RESTRICTION_ACTIVE` và tự chuyển hồ sơ sang `suspended`. |
| QT-AC7 | Bắt buộc chữ ký số cá nhân. Thiếu thì trả `AUTH_SIGNATURE_REQUIRED`. Không chấp nhận xác nhận bằng mật khẩu. |
| QT-AC8 | Ghi trong một giao dịch cơ sở dữ liệu: `transaction_case`, `verification_check` (`is_preliminary = false`), `case_state_history`, `outbox_event` (sự kiện `case.state_changed` và sự kiện `audit.entry_recorded` với `anchor_mode = 'immediate'` cùng `ledger_record`). `blockchain-service` ghi `audit_log` và mốc từ sự kiện kiểm toán; giao dịch nghiệp vụ không ghi chéo schema. |
| QT-AC9 | Chỉ tạo `listing` khi `transaction_case.publish_listing = true`, nghĩa là chỉ với `case_type = 'transfer'`. Bốn hình thức còn lại duyệt xong sang `published` mà không sinh tin rao bán. |
| QT-AC10 | Áp giới hạn **hình thức giao dịch được giao** ở chặng 2 của luồng kiểm quyền, ngay sau khi kiểm mã quyền và trước khi kiểm phạm vi dữ liệu. `case_type` của hồ sơ ngoài danh sách được giao cho tài khoản thì trả `403 CASE_TYPE_NOT_ASSIGNED`, kèm `details` ghi `case_type` của hồ sơ. Không ghi danh sách hình thức được giao của tài khoản khác vào phản hồi. Áp cho: `/receive`, `/approve`, `/reject`, `/leader-approve`, và endpoint kết luận từng điều kiện Điều 55. |

Mã lỗi: `PERMISSION_DENIED`, `CASE_TYPE_NOT_ASSIGNED`, `DATA_SCOPE_DENIED`, `AUTH_SIGNATURE_REQUIRED`, `AUTH_SIGNATURE_INVALID` (`QT-SIG2`), `CASE_INVALID_TRANSITION`, `CASE_ARTICLE55_FAILED`, `CASE_TWO_LEVEL_APPROVAL_REQUIRED`, `CASE_TYPE_INCOMPATIBLE`, `RESTRICTION_ACTIVE`, `CONFLICT_STALE_VERSION`, `IDEMPOTENCY_KEY_REQUIRED`, `INTEGRATION_UNAVAILABLE`.

#### `POST /api/v1/admin/cases/{id}/reject`

Vai trò: `verif`. Header: `Idempotency-Key`, `If-Match`.

```json
{
  "reject_reason_code": "under_dispute",
  "signature": { "signature_id": "sig-01JF8K2M...", "certificate_serial": "54:A1:..:9F" }
}
```

Phản hồi (200):

```json
{
  "data": {
    "state": "rejected",
    "rejected_at": "2026-12-08T15:10:00+07:00",
    "reject_reason": {
      "code": "under_dispute",
      "name": "Đất đang có tranh chấp",
      "legal_basis": "Khoản 2 Điều 55 Luật Kinh doanh bất động sản 2023"
    },
    "appeal": { "is_appealable": true, "appeal_days": 30, "appeal_deadline_at": "2027-01-07T23:59:59+07:00" },
    "decision_document_url": "https://.../presigned?...",
    "version": 20
  }
}
```

| Quy tắc | Nội dung |
|---|---|
| QT-AC10 | `reject_reason_code` bắt buộc; thiếu trả `CASE_REJECT_REASON_REQUIRED`. Không có đường dẫn nào cho phép từ chối bằng lý do tự do: thân không có trường lý do tự do (task T2.C3 bỏ `reason_text`, gửi kèm trả `400 VALIDATION_FAILED`), và cơ sở dữ liệu chặn `reason_text` trên dòng `reject` (`chk_csh_reject_no_free_text`). Áp cả cho `decision = reject` của `/leader-approve`: không nhận `note` khi từ chối. Diễn giải cụ thể cho công dân nằm ở `reject_reason.remediation_hint` của mẫu. |
| QT-AC10a | Đề xuất của tài liệu (task T2.C12, từ báo cáo V2 lần 3 lỗi L10), thực thi luật đã chốt phân biệt `rejected` (từ chối về nội dung, có quyền khiếu nại 30 ngày) với `returned` (trả lại vì quá hạn bổ sung, công dân nộp hồ sơ mới). `reject_reason_code` phải là một mẫu **đang hiệu lực** (`reject_reason.is_active`). Mã không có trong danh mục: `422 CASE_REJECT_REASON_REQUIRED`, `details` `[{"field": "reject_reason_code", "issue": "unknown"}]`; mã có nhưng đã ngừng dùng, gồm `supplement_expired` (quá hạn bổ sung là trả lại, không phải lý do từ chối; ngừng dùng ở `transaction` V007): `422 CASE_REJECT_REASON_REQUIRED`, `details` `[{"field": "reject_reason_code", "issue": "inactive"}]`. Kiểm trước khi gọi `VerifySignature` và trước khi ghi; không ghi gì, không ghi `audit_log`. Áp cả cho `decision = reject` của `/leader-approve`. CSDL chặn lần cuối bằng `trg_csh_reject_reason_active`, `chk_csh_reject_to_rejected`, `chk_csh_returned_not_reject` ([mô hình dữ liệu](03-mo-hinh-du-lieu.md) mục 3.10, 6.5). Quá hạn bổ sung **chỉ** đi đường hệ thống `awaiting_supplement` → `returned` (`action_code = return`, sự kiện `case.supplement_expired`, [nghiệp vụ](01-nghiep-vu.md) mục 3.2); không có endpoint nào của cán bộ chuyển hồ sơ sang `returned`. `GET /admin/reject-reasons` chỉ trả mẫu đang hiệu lực; `PUT /admin/reject-reasons/{code}` bật lại `supplement_expired` bị CSDL chặn (`chk_reject_not_return_group`, `400 VALIDATION_FAILED` theo bảng ánh xạ mục 1.5). |
| QT-AC11 | `legal_basis_snapshot` sao từ `reject_reason.legal_basis` tại thời điểm quyết định, để sau này danh mục đổi không làm sai lịch sử. |
| QT-AC12 | Sinh phiếu quyết định PDF đã ký số, lưu `case_state_history.signed_document_key`, và gửi thông báo cho công dân kèm quyền khiếu nại trong 30 ngày. |
| QT-AC13 | Đề xuất của tài liệu (task T2.C10). Chữ ký kiểm theo `QT-SIG1`–`QT-SIG5`, `action_code = case.reject`: không hợp lệ `403 AUTH_SIGNATURE_INVALID`, không kiểm được `502 INTEGRATION_UNAVAILABLE`. `actor_role_code` của dòng `reject` chọn theo [phân quyền](06-phan-quyen.md) `AC-060` với mã quyền `case.reject`. |
| QT-AC14 | Đề xuất của tài liệu (task T3.C2, từ báo cáo T3.4), chờ `CC-208`; [nghiệp vụ](01-nghiep-vu.md) `BR-060`. Giá trị so với ngưỡng `two_level_approval_vnd` theo hình thức: `transfer` giá khai; `gift`, `inheritance` giá khai, không có thì giá tham chiếu; `mortgage` `secured_amount_vnd`; `lease` tổng tiền thuê cả hợp đồng (`lump_sum` là `rent_amount_vnd`, chu kỳ khác là `rent_amount_vnd` nhân số kỳ, kỳ lẻ tính tròn một kỳ). Không xác định được thì không coi là vượt ngưỡng. Phản hồi duyệt (`CaseApproveResult`) có `transaction_value_vnd` và `transaction_value_basis` (`declared_price`, `reference_price`, `secured_amount`, `total_rent`, `none`) để giao diện hiện căn cứ. **Cờ rủi ro `high_value`** (task T3.C3, đề xuất của tài liệu, cùng `CC-208`, không mở mục mới): dùng **đúng giá trị và căn cứ này**, không dùng riêng giá khai, vì định nghĩa của cờ là "giá trị vượt ngưỡng duyệt hai cấp" ([mô hình dữ liệu](03-mo-hinh-du-lieu.md) mục 11): cờ bật khi và chỉ khi giá trị theo hình thức vượt `two_level_approval_vnd`, nên cờ và việc đòi duyệt hai cấp không lệch nhau. `detected_value` của cờ (và của sự kiện `case.risk_flagged`) mang `transaction_value_vnd`, `transaction_value_basis`; `threshold_value` mang `two_level_approval_vnd`. Basis `none` thì không bật cờ. Hiện thực T3.7 bật cờ theo giá khai: thế chấp, cho thuê không bao giờ có cờ dù vượt ngưỡng, phải đổi. |

#### `POST /api/v1/admin/cases/{id}/request-supplement`

Vai trò: `recv`, `verif`.

```json
{
  "requested_document_types": ["marital_status_cert"],
  "reason_text": "Giấy xác nhận tình trạng hôn nhân có chữ ký số đã hết hạn chứng thư. Đề nghị nộp lại bản mới."
}
```

Phản hồi (201):

```json
{
  "data": {
    "supplement_request_id": "01932b91-5005-7e6f-a071-8293a4b5c6d7",
    "case_state": "awaiting_supplement",
    "requested_at": "2026-12-08T15:20:00+07:00",
    "due_at": "2026-12-23T23:59:59+07:00",
    "sla_paused": true,
    "version": 19
  }
}
```

Quy tắc: hạn phản hồi 15 ngày; thời gian chờ không tính vào thời hạn xử lý (`sla_pause_started_at`); quá hạn không phản hồi thì job tự chuyển hồ sơ sang `returned`.

#### `POST /api/v1/admin/cases/{id}/suspend`

Vai trò: `verif`.

```json
{
  "reason_code": "dispute",
  "reason_text": "Có đơn tranh chấp ranh giới do Ủy ban nhân dân xã chuyển đến ngày 12/11.",
  "related_restriction_id": null
}
```

`reason_code` nhận `dispute`, `restriction`, `data_mismatch`, `court_order`, `other`. Phản hồi đặt `state = 'suspended'`, dừng đếm thời hạn, và phát `case.suspended`. Hồ sơ bị dừng vì bất kỳ lý do nào thì tiền cọc (nếu đã có) giữ nguyên tại Kho bạc: hệ thống không tự hoàn trả và không tự sinh `escrow_movement` loại `refund_out` (quyết định của người điều hành dự án ngày 10/12/2026, [kế hoạch thực thi](13-ke-hoach-thuc-thi.md) mục 13.2 mã `QD-COC-01`). Hai bên tranh chấp về chính tiền cọc thì `escrow_deposit.status = 'disputed'`. Xử lý tiền cọc sau tạm dừng theo `CC-121`, `CC-30` `[CẦN CHỐT]`, Văn phòng Đăng ký đất đai thành phố trả lời.

### 3.6a Ký số cá nhân: yêu cầu ký từ xa và gắn chứng thư

**Đề xuất của tài liệu** (task T2.C11, từ báo cáo V2 lần 2 lỗi L4, L5), không phải bản chốt. `[CẦN CHỐT]` `CC-169` (hình thức ký: USB token, ký từ xa, hay cả hai; đường lấy `signature_id`), `CC-176` (gắn chứng thư với cán bộ) và `CC-189` (chữ ký của công dân khi nộp) **vẫn mở**; mục này là **đề xuất mặc định đang áp** để giao diện nộp và duyệt chạy được trên môi trường thật, như đã làm với `CC-103`. Chủ đầu tư chốt khác thì sửa mục này, không sửa `QT-SIG1`–`QT-SIG5`: các thao tác nghiệp vụ chỉ nhận khối `Signature` đã có.

**Hình thức đề xuất: ký từ xa (remote signing) qua nhà cung cấp dịch vụ chứng thực.** Khoá bí mật nằm ở nhà cung cấp; người ký xác nhận từng lần ký trên ứng dụng ký số của mình (giả lập `infra/mocks/ca` tự xác nhận). Sàn chỉ gửi mã băm, không gửi thân yêu cầu ([bảo mật](09-bao-mat.md) mục 9.3 "Chứng thư dùng của ai": sàn không giữ khoá của cán bộ). Ký bằng USB token tại máy cán bộ (nêu ở [kiến trúc](02-kien-truc.md) `ADR-007` và [tích hợp](05-tich-hop.md) mục 5.16) là **hướng thứ hai, chưa làm, không bỏ**: khi làm, client ký mã băm tại máy rồi gửi chữ ký cho `document-service` qua một loại yêu cầu ký khác; `QT-SIG6` áp nguyên.

**Service sở hữu: `document-service`**, gọi thẳng đầu nối nhà cung cấp ký số của chính nó, không đi qua `integration-gateway`. Lý do: (1) `document-service` đã giữ đầu nối CA (bộ chuyển đổi ở [tích hợp](05-tich-hop.md) mục 5.16, kiểm chữ ký `VerifySignature`, bảng `officer_signature_verification`) và đầu nối TSA; tách phần tạo chữ ký sang `integration-gateway` thì hai service cùng gọi một nhà cung cấp với hai bộ chuyển đổi, cấu hình và chứng thư tin cậy; (2) CA và TSA là tích hợp kỹ thuật ở phần hai chương 05, không thuộc 8 đầu nối của `integration-gateway` ([kiến trúc](02-kien-truc.md) mục 3.2), và `blockchain-service` cũng gọi thẳng TSA; (3) không thêm lời gọi gRPC nào vào đường ký, nên không thêm điểm hỏng. Đổi nhà cung cấp là đổi bộ chuyển đổi của `document-service`. Ghi lời gọi ra ngoài vào `integration_call_log` hay không theo câu hỏi chung ở đầu chương 05.

```mermaid
sequenceDiagram
  participant C as Client (web)
  participant D as document-service
  participant P as Nhà cung cấp ký từ xa
  participant S as Ứng dụng ký số của người ký
  participant T as transaction-service
  C->>D: POST /signing-requests {signed_object}
  D->>D: JCS, SHA-256, chọn chứng thư (QT-SR2, QT-SR3)
  D->>P: POST /ca/v1/sign-requests {signer_ref, hash}
  P-->>S: Lời mời ký
  D-->>C: 201 {id, status: pending, expires_at}
  S->>P: Xác nhận
  loop mỗi poll_after_seconds
    C->>D: GET /signing-requests/{id}
    D->>P: GET /ca/v1/sign-requests/{ref}
  end
  D->>P: GET /ca/v1/signatures/{signature_id}
  D-->>C: 200 {status: signed, signature_id, certificate_serial}
  C->>T: POST /cases/{id}/submit {signature, ...}
  T->>D: VerifySignature (QT-SIG1, QT-SIG6)
```

| Phương thức | Đường dẫn | Ai gọi | Mã quyền |
|---|---|---|---|
| POST | `/api/v1/signing-requests` | `citizen` | Không có mã riêng; người ký là chính công dân theo token |
| GET | `/api/v1/signing-requests/{id}` | `citizen` | Chỉ yêu cầu của chính mình; khác người trả 404 |
| POST | `/api/v1/admin/signing-requests` | Mọi cán bộ `ACTIVE` | Không có mã riêng; quyền của thao tác được kiểm ở bước thao tác (`QT-SIG4`) |
| GET | `/api/v1/admin/signing-requests/{id}` | Cán bộ | Chỉ yêu cầu của chính mình |
| GET | `/api/v1/admin/signer-bindings` | Cán bộ | `user.manage`: mọi dòng; không có: chỉ dòng của chính mình |
| POST | `/api/v1/admin/signer-bindings` | `system_admin` | `user.manage` |
| POST | `/api/v1/admin/signer-bindings/{id}/revoke` | `system_admin` | `user.manage` |

| Quy tắc | Nội dung |
|---|---|
| QT-SR1 | **Đối tượng được ký do client gửi** (`signed_object`: `action_code`, `target_type`, `target_id`, `target_version`, `body`), đúng đối tượng mà service nhận thao tác sẽ dựng lại theo `QT-SIG1` và [bảo mật](09-bao-mat.md) mục 9.4a. `document-service` kiểm dạng (`target_version` dạng số thập phân ngắn nhất hoặc `null`, `body` là đối tượng JSON không có khoá `signature`), tuần tự hoá JCS bằng thư viện dùng chung, băm SHA-256, lưu chuỗi JCS ở `signing_request.canonical_json`. Sai dạng: `400 VALIDATION_FAILED`. `document-service` **không** kiểm người gọi có quyền làm thao tác đó: ký một nội dung không cho quyền làm gì, quyền được kiểm khi gửi thao tác. |
| QT-SR2 | **Cán bộ**: chọn dòng `signer_certificate_binding` `active` của chính cán bộ có `certificate_valid_to` sau thời điểm hiện tại; nhiều dòng thì lấy dòng có `certificate_valid_to` muộn nhất, trừ khi client gửi `binding_id`. Không có dòng nào, hoặc `binding_id` không phải của cán bộ, đã thu hồi hay đã hết hạn: `422 SIGNER_CERTIFICATE_NOT_REGISTERED`. Gửi nhà cung cấp `provider_signer_ref` của dòng đó. |
| QT-SR3 | **Công dân**: lấy số định danh qua `AccessService.GetCitizenSignerIdentity`; tài khoản không `ACTIVE`: `403 PERMISSION_DENIED`. Định danh người ký gửi nhà cung cấp là số định danh cá nhân (đề xuất; nhà cung cấp thật định danh tài khoản ký bằng gì: `CC-192`). Số định danh không lưu ở `document-service`, không ghi nhật ký. Nhà cung cấp trả không có tài khoản ký cho người này: `422 SIGNER_CERTIFICATE_NOT_REGISTERED`. Ký số khi nộp vẫn là đề xuất `CC-189`; công dân không có chứng thư thì chưa nộp trực tuyến được, hướng dẫn nộp tại quầy. Bổ sung ở task T2.C12 (đề xuất): tài khoản `ACTIVE` nhưng `GetCitizenSignerIdentity` không trả số định danh (không có danh tính ký): `403 PERMISSION_DENIED`, `details` `[{"field": "signer", "issue": "no_signer_identity"}]`, không gửi gì cho nhà cung cấp. |
| QT-SR4 | Header `Idempotency-Key` bắt buộc (mục 1.6). Ngoài ra, cùng người ký và cùng `signed_digest` mà đã có yêu cầu `pending` chưa quá hạn thì trả `200` với yêu cầu đó, không gửi lời mời mới (`uq_sr_pending_digest`). |
| QT-SR5 | **Thời hạn**: `expires_at` = thời điểm tạo cộng cấu hình `Signatures:SigningRequestTtl`, mặc định **5 phút** (đề xuất, `CC-194`), không dài hơn hạn nhà cung cấp trả về. Hết hạn mà nhà cung cấp chưa xác nhận: `expired`, `status_reason = expired_unconfirmed`, và `document-service` báo huỷ cho nhà cung cấp nếu nhà cung cấp hỗ trợ. Một tiến trình nền đánh dấu `expired` các yêu cầu `pending` quá hạn mà client không hỏi lại. |
| QT-SR6 | **Thăm dò**: `GET` một yêu cầu `pending` thì `document-service` hỏi nhà cung cấp rồi cập nhật trước khi trả. Nhà cung cấp báo đã ký: lấy bản ghi chữ ký (`GET /ca/v1/signatures/{signature_id}`), kiểm mã băm bằng `signed_digest` và chứng thư thuộc đúng người ký theo `QT-SIG6`; khớp thì `signed` kèm `signature_id`, `certificate_serial` (dạng chuẩn như [mô hình dữ liệu](03-mo-hinh-du-lieu.md) mục 6.4b), `signed_at`; lệch thì `rejected`, `status_reason = provider_mismatch`, trừ trường hợp chứng thư không chứng minh được danh tính công dân (`QT-SIG6` bước c, `failure_reason = signer_identity_unverifiable`) thì `status_reason = signer_identity_unverifiable` (task T2.C13, `QT-SR10`) — không bao giờ đưa cho client một `signature_id` mà bước kiểm sẽ từ chối. Người ký từ chối: `rejected`, `declined_by_signer`; nhà cung cấp từ chối: `rejected`, `provider_rejected`. Nhà cung cấp không phản hồi: `502 INTEGRATION_UNAVAILABLE`, yêu cầu giữ `pending`. Phản hồi có `poll_after_seconds` (đề xuất 2) khi còn `pending`. Trạng thái cuối không đổi nữa. |
| QT-SR7 | Một yêu cầu `signed` **không** thay bước kiểm: thao tác nghiệp vụ vẫn gọi `DocumentService.VerifySignature` (`QT-SIG1`), lần kiểm đó được lưu ở `officer_signature_verification`. Yêu cầu ký không phải quyết định hành chính nên không ghi `audit_log`; nhật ký kỹ thuật không chứa `canonical_json` và số định danh. |
| QT-SR8 | **Không có chữ ký giả.** Mã sản phẩm không có cờ, cấu hình hay nhánh nào tự đặt `signed` hoặc tự sinh `signature_id`; mọi `signature_id` do nhà cung cấp cấp. Máy phát triển và Compose trỏ `Signatures:RemoteSigningUrl` tới `infra/mocks/ca`, là bên duy nhất tự xác nhận. |
| QT-SR9 | Giao diện: bước ký của hộp thoại `UI-11` (cổng quản trị) và bước 5 "Ký số và gửi" (cổng công dân, [màn hình](07-man-hinh.md) `C-09`, `C-18`–`C-20`) gọi `POST`, hiện "Đang chờ xác nhận trên ứng dụng ký số" kèm thời gian còn lại, thăm dò, rồi gửi thao tác với `signature_id`, `certificate_serial` vừa nhận. `rejected`, `expired` hoặc thao tác trả `403 AUTH_SIGNATURE_INVALID`: giữ nguyên dữ liệu đã nhập, cho ký lại bằng yêu cầu mới. Thân thao tác gửi đi phải đúng `body` đã ký, nếu không thì `digest_mismatch`. |
| QT-SR10 | Đề xuất của tài liệu (task T2.C12). **Mã `status_reason`** của yêu cầu ký: `declined_by_signer` (người ký từ chối trên thiết bị), `provider_rejected` (nhà cung cấp từ chối, gồm mọi `reason` khác của nhà cung cấp không ánh xạ được), `provider_mismatch` (bản ghi chữ ký không khớp mã băm, hoặc chứng thư thuộc người khác: `failure_reason` của bước kiểm khác `signer_identity_unverifiable`, `QT-SR6`), `signer_identity_unverifiable` (thêm ở task T2.C13, đề xuất của tài liệu, từ báo cáo V2 lần 4 ghi nhận G-SR-UNVERIFIABLE: người ký là công dân, bản ghi chữ ký khớp mã băm nhưng chứng thư không mang số định danh nhận ra được hoặc tài khoản công dân không có số định danh, tức `QT-SIG6` bước c với `Signatures:CitizenCertificateIdentity = required`; tách khỏi `provider_mismatch` để client hướng dẫn công dân dùng chứng thư có số định danh hoặc nộp tại quầy, thay vì báo chứng thư không thuộc mình; chỉ cán bộ thì không bao giờ có mã này), `expired_unconfirmed` (quá hạn mà người ký chưa xác nhận, `QT-SR5`), `cancelled_by_relying_party` (sàn đã báo huỷ lời mời quá hạn cho nhà cung cấp). Ánh xạ từ `reason` của nhà cung cấp theo bảng ở [tích hợp](05-tich-hop.md) mục 5.16. Client hiện câu theo nhóm (người ký từ chối, nhà cung cấp từ chối, chứng thư không thuộc người ký, chứng thư không chứng minh được danh tính, hết hạn), không hiện mã. `status_reason` là cột `text` kiểm bằng biểu thức `^[a-z][a-z0-9_]*$` (`document` V006, `chk_sr_status_reason`), không phải enum Postgres: thêm mã không cần migration. Việc còn lại sau T2.C13: `document-service` ghi `signer_identity_unverifiable` thay cho `provider_mismatch` ở nhánh này; web (`remoteSigning.ts`) hiện câu riêng cho mã này. **`SignedObjectInput.body`** là đối tượng JSON bất kỳ (`additionalProperties: true`): đó là thân của thao tác nghiệp vụ, khoá do đặc tả của thao tác đó quy định, `document-service` không kiểm khoá ngoài việc cấm khoá `signature` ở mức trên cùng (`QT-SR1`). |
| QT-SB1 | `GET /admin/signer-bindings`: có `user.manage` thì đọc mọi dòng, lọc theo `officer_id`, `status`; không có thì chỉ dòng của chính mình (để màn hình ký báo trước "chưa có chứng thư"). Không có nội dung hồ sơ nên không vướng ràng buộc 9. |
| QT-SB2 | `POST /admin/signer-bindings`: mã quyền `user.manage`; không khai cho chính mình (`403 PERMISSION_DENIED`, CSDL chặn bằng `chk_scb_not_self_declared`); cán bộ được khai phải tồn tại và `ACTIVE` (không: `404 NOT_FOUND`). `provider_code` không phải mã nhà cung cấp đã cấu hình ở `document-service` (`Signatures:RemoteSigningProviderCode`): `400 VALIDATION_FAILED`, `details` `[{"field": "provider_code", "issue": "unknown_provider"}]` (task T2.C12, ghi lại cách làm của T2.5g). Không có endpoint liệt kê mã nhà cung cấp: mỗi bản triển khai cấu hình đúng một nhà cung cấp ký từ xa (`CC-169`), mã đó là hằng của môi trường, nên màn `A-08` điền sẵn và không cho chọn; khi một bản triển khai có nhiều nhà cung cấp thì thêm endpoint đọc danh sách cấu hình, không đổi thân yêu cầu này. |
| QT-SB3 | `document-service` lấy chứng thư từ nhà cung cấp theo `provider_signer_ref`, kiểm chuỗi tới gốc tin cậy, hiệu lực, mục đích dùng khoá (`digitalSignature` hoặc `nonRepudiation`), thu hồi (OCSP rồi CRL), rồi ghi số sê-ri, tổ chức cấp, chủ thể, hiệu lực **lấy từ chứng thư**. Không lấy được hoặc chứng thư không đạt: `422 SIGNER_CERTIFICATE_NOT_REGISTERED`, `details` `[{"field": "provider_signer_ref", "issue": "<lý do>"}]` cùng mã lý do như `failure_reason` của `VerifySignature`. OCSP và CRL đều không phản hồi: `502 INTEGRATION_UNAVAILABLE`. |
| QT-SB4 | Chứng thư hoặc tài khoản ký đã gắn với một cán bộ đang `active`: `409 CONFLICT_DUPLICATE` (`uq_scb_active_certificate`, `uq_scb_active_provider_ref`). Mỗi lần khai ghi `audit_log` `signer_binding.declare` (người khai, cán bộ, số sê-ri; không ghi khoá, không ghi số định danh). Không ghi mốc lên sổ cái (không thuộc `ledger_record_type`). |
| QT-SB5 | `POST /admin/signer-bindings/{id}/revoke`: `user.manage`, `If-Match`, lý do bắt buộc; chỉ `active` → `revoked`, không mở lại (khai dòng mới). Chữ ký tạo trước thời điểm thu hồi giữ giá trị ([bảo mật](09-bao-mat.md) mục 9.3 nguyên tắc 4); từ thời điểm thu hồi, `VerifySignature` trả `signer_mismatch` với chứng thư đó. Ghi `audit_log` `signer_binding.revoke`. Thu hồi một dòng đã `revoked` (task T2.C12, ghi lại cách làm của T2.5g): `409 CONFLICT_DUPLICATE`, `details` `[{"field": "status", "issue": "already_revoked"}]`, không ghi `audit_log`; chọn mã này thay cho `CONFLICT_STALE_VERSION` vì `If-Match` có thể đúng mà dòng vẫn đã thu hồi (thao tác lặp), và thay cho `422` vì không có gì người gọi sửa được trong thân yêu cầu. |

### 3.7 Xác thực pháp lý

| Phương thức | Đường dẫn | Vai trò | Mô tả |
|---|---|---|---|
| GET | `/api/v1/admin/verifications` | verif | Hàng chờ xác thực của cán bộ đăng nhập. |
| GET | `/api/v1/admin/cases/{id}/verification` | verif, leader | Bảng 4 điều kiện Điều 55 kèm nguồn dữ liệu và thời điểm đối chiếu, và riêng khối kiểm bổ sung thứ năm. |
| POST | `/api/v1/admin/cases/{id}/verification/claim` | verif | Nhận việc xác thực: cạnh `received → verifying` của chương 01 mục 3.3, quyền `case.verify.claim`; tự phân công người gọi nếu chưa có cán bộ xác thực. Thêm ở task T2.C3 (báo cáo T2.6), đề xuất của tài liệu. Kết quả máy kiểm lúc nhận việc là **sơ bộ** (`is_preliminary = true`, task T2.C5, đề xuất); kết quả chính thức chỉ do cán bộ ghi qua `PATCH /verification/{condition_code}` (`case.eligibility.decide`), theo `QT-01` ở [kiến trúc](02-kien-truc.md). |
| POST | `/api/v1/admin/cases/{id}/verification/refresh` | verif | Đọc lại trực tiếp VNPT iLIS và các nguồn, ghi kết quả tự kiểm mới (bản ghi mới, `BR-015`; bản cũ giữ lại với `superseded_at`). Chỉ khi `verifying`, trạng thái khác trả `422 CASE_INVALID_TRANSITION` (task T2.C6, đề xuất); **không** đổi trạng thái (task T2.C3). Quyền (task T2.C5, đề xuất): `case.verify.claim` và người gọi là cán bộ xác thực đang được phân công hồ sơ; kết quả ghi `is_preliminary = true`. |
| PATCH | `/api/v1/admin/cases/{id}/verification/{condition_code}` | verif | Ghi kết quả chính thức cho một điều kiện. Header `If-Match` bắt buộc là `version` của **hồ sơ** (`QT-VD1`, task T2.C13). Không ghi kiểm bổ sung thứ năm (`QT-V55-6`). |
| GET | `/api/v1/admin/cases/{id}/risk-flags` | verif, leader | Cờ rủi ro của hồ sơ. |
| POST | `/api/v1/admin/cases/{id}/risk-flags/{flag_id}/review` | verif, leader | Ghi kết luận rà soát cờ rủi ro. |

#### `GET /api/v1/admin/cases/{id}/verification`

Phản hồi (200):

```json
{
  "data": {
    "case_code": "CT-NK-025-148",
    "passed_count": 3,
    "total_count": 4,
    "is_preliminary": false,
    "conditions": [
      { "condition_code": "has_certificate", "legal_clause": "Khoản 1 Điều 55 Luật Kinh doanh bất động sản 2023",
        "result": "pass", "data_source": "ilis",
        "source_reference": "GCN CT 024781",
        "checked_by": { "id": "01932b4f-2d88-7c04-b1a7-5e9d0c7f6a12", "full_name": "Trần Hải" },
        "checked_at": "2026-11-20T09:05:00+07:00" },
      { "condition_code": "within_term", "legal_clause": "Khoản 4 Điều 55 Luật Kinh doanh bất động sản 2023",
        "result": "pass", "data_source": "ilis",
        "source_reference": "Thời hạn sử dụng đất: lâu dài",
        "checked_by": { "id": "01932b4f-2d88-7c04-b1a7-5e9d0c7f6a12", "full_name": "Trần Hải" },
        "checked_at": "2026-11-20T09:07:00+07:00" }
    ],
    "supplementary_checks": [
      { "check_code": "no_right_restriction",
        "legal_clause": "Luật Đất đai 2024; không thuộc Điều 55 Luật Kinh doanh bất động sản 2023",
        "result": "manual_check", "data_source": "planning_db",
        "evidence_note": "Chờ kết quả tra cứu quy hoạch — thửa nằm giáp ranh khu vực quy hoạch mở rộng đường Trần Hưng Đạo",
        "checked_by": null, "checked_at": null }
    ],
    "active_restrictions": [],
    "restrictions_last_checked_at": "2026-12-08T06:00:00+07:00",
    "ilis_read_at": "2026-12-08T14:30:12+07:00"
  }
}
```

#### `PATCH /api/v1/admin/cases/{id}/verification/{condition_code}`

Vai trò: `verif`. Quyền: `case.eligibility.decide`. Header: `If-Match`.

| Quy tắc | Nội dung |
|---|---|
| QT-VD1 | Đề xuất của tài liệu (task T2.C13, từ báo cáo V2 lần 4 mục "đã biết": `PATCH verification` không có `If-Match`). Theo quy tắc chung ở mục 1.8 (`If-Match` bắt buộc cho mọi `PATCH`), endpoint này **bắt buộc** `If-Match`. Giá trị là `version` của **hồ sơ** (`transaction_case.version`, cùng giá trị `ETag` của `GET /admin/cases/{id}` và cùng giá trị `/approve` dùng), **không** phải `VerificationCheck.version`: mỗi lần kết luận thêm một dòng `verification_check` mới và đặt `superseded_*` cho dòng cũ (`BR-015`, [mô hình dữ liệu](03-mo-hinh-du-lieu.md) mục 6.7), lần kết luận đầu chưa có dòng chính thức nào để lấy version, và dòng đã ghi không bao giờ sửa nên version của nó không đổi. Thiếu `If-Match`: `400 VALIDATION_FAILED` với `details` `[{"field": "If-Match", "issue": "required"}]` (mục 1.8; đặc tả này không dùng `428`). Sai dạng: `400 VALIDATION_FAILED`, `issue` `invalid_format`. Lệch `version` hiện tại của hồ sơ: `409 CONFLICT_STALE_VERSION`, không ghi gì. Thành công thì tăng `transaction_case.version` trong cùng giao dịch ghi kết luận, và phản hồi mang header `ETag` là `version` mới của hồ sơ; nhờ vậy hai cán bộ kết luận cùng lúc trên một hồ sơ, hoặc một lần duyệt dựng trên màn hình đã cũ sau khi có kết luận mới, đều nhận `409` thay vì ghi đè lặng lẽ. Đây là **thay đổi phá tương thích** với client đang gọi không kèm `If-Match`. Hiện trạng: `transaction-service` kiểm `If-Match`, tăng version, trả `ETag` (task T2.6h); web gửi `If-Match` là version hồ sơ vừa đọc, gặp `409` thì tải lại khối kiểm (task T2.13h). Header `ETag` mang `version` hiện tại của hồ sơ, dạng `"<version>"`, khai trong phản hồi `200` của `GET /admin/cases/{id}`, `GET /admin/cases/{id}/verification`, `POST /admin/cases/{id}/verification/claim`, `POST /admin/cases/{id}/verification/refresh` và `PATCH /admin/cases/{id}/verification/{condition_code}` ở `contracts/openapi/transaction-service.openapi.yaml` (bốn đường đầu khai ở task T3.C0, từ báo cáo V2 lần 5 mục "đã biết"; service đã trả từ task T2.6h). Thêm header phản hồi, không phá tương thích. |

#### Bốn điều kiện Điều 55 và kiểm bổ sung thứ năm — không gộp

Điều 55 Luật Kinh doanh bất động sản 2023 có **đúng bốn khoản**. Enum `verification_condition_code` có đúng bốn giá trị, ứng một đối một với bốn khoản:

| `condition_code` | Khoản | Nội dung điều kiện | Nguồn dữ liệu chính |
|---|---|---|---|
| `has_certificate` | Khoản 1 | Có Giấy chứng nhận | `ilis` |
| `no_dispute` | Khoản 2 | Đất không có tranh chấp **đang được cơ quan có thẩm quyền thụ lý** | `ward_committee`, `court` |
| `no_seizure` | Khoản 3 | Quyền sử dụng đất không bị kê biên, không bị áp dụng biện pháp khác để bảo đảm thi hành án | `enforcement_agency`, `court` |
| `within_term` | Khoản 4 | **Trong thời hạn sử dụng đất** | `ilis` |

**"Không bị hạn chế quyền" là kiểm bổ sung thứ năm và không thuộc Điều 55.** Căn cứ của nó là Luật Đất đai 2024 cùng dữ liệu quy hoạch, không phải một khoản nào của Điều 55. Vì vậy:

| Quy tắc | Nội dung |
|---|---|
| QT-V55-1 | `total_count` của khối Điều 55 luôn bằng **4**, không bao giờ bằng 5. `passed_count` chạy từ 0 đến 4. `listing.article55_passed_count` cũng vậy. |
| QT-V55-2 | Kiểm bổ sung thứ năm trả trong **mảng riêng** `supplementary_checks` (đọc) và nhận trong `supplementary_check_results` (ghi), với `check_code = 'no_right_restriction'`. Mảng này **không** nằm trong `conditions` và **không** cộng vào `passed_count`. |
| QT-V55-3 | `legal_clause` của kiểm bổ sung không được viện dẫn khoản nào của Điều 55. Giá trị đúng: `Luật Đất đai 2024; không thuộc Điều 55 Luật Kinh doanh bất động sản 2023`. Gán nó vào "Khoản 4 Điều 55" là lỗi đã mắc trong bộ tài liệu, không được lặp. |
| QT-V55-4 | `condition_code = 'within_term'` chỉ kiểm **thời hạn sử dụng đất**, nguồn `ilis`. Không đưa quy hoạch thu hồi đất, hành lang bảo vệ công trình hay bất kỳ hạn chế quyền nào vào điều kiện này. |
| QT-V55-5 | `active_restrictions` và `restrictions_last_checked_at` là dữ liệu đầu vào của kiểm bổ sung thứ năm, không phải của khoản 2 hay khoản 3. Văn bản ngăn chặn do Toà án hoặc cơ quan thi hành án ban hành thì mới thuộc khoản 2 hoặc khoản 3, phân biệt bằng `restriction.affects_condition`. |
| QT-V55-6 | Đề xuất của tài liệu (task T2.C13, ghi lại hiện trạng hợp đồng sau báo cáo V2 lần 4). Kiểm bổ sung thứ năm **không có endpoint ghi riêng**: `PATCH /admin/cases/{id}/verification/{condition_code}` chỉ nhận bốn giá trị `condition_code` của Điều 55 (`no_right_restriction` không phải giá trị hợp lệ của tham số đường dẫn, gửi thì `400 VALIDATION_FAILED`). Kết luận của cán bộ cho kiểm bổ sung đi trong mảng `supplementary_check_results` của `POST /admin/cases/{id}/approve` (`CaseApproveRequest`; `/leader-approve` không có mảng này, lãnh đạo duyệt trên kết luận cán bộ xác thực đã gửi), ghi cùng giao dịch với quyết định duyệt (`QT-AC8`) và cùng chữ ký số của thao tác duyệt (`body` được ký gồm cả mảng này). Trước khi duyệt, màn hình chỉ **đọc** kết quả kiểm bổ sung (`supplementary_checks` của `GET /admin/cases/{id}/verification`) và giữ lựa chọn của cán bộ phía trình duyệt cho tới khi gửi `/approve`. Kiểm bổ sung không đạt thì chặn duyệt hay chỉ cảnh báo: `[CẦN CHỐT]` `CC-167`. Chưa có nơi lưu riêng ở cơ sở dữ liệu: `[CẦN CHỐT]` dưới bảng này. |

`[CẦN CHỐT]` Kiểm bổ sung thứ năm **chưa có nơi lưu**. Lược đồ trong `../db/` (nguồn chuẩn cho enum) và [mô hình dữ liệu](03-mo-hinh-du-lieu.md) **không có** enum nào chứa `no_right_restriction`: `verification_condition_code` chỉ có bốn giá trị của Điều 55, đúng như phải vậy. Vì vậy `check_code = 'no_right_restriction'` hiện là **mã ở tầng API**, chưa phải giá trị enum của cơ sở dữ liệu. Muốn lưu kết quả kiểm bổ sung thì phải thêm vào `db/` và chương 03 trước — một enum riêng và một bảng riêng, **không** thêm giá trị thứ năm vào `verification_condition_code`, vì làm vậy là gộp lại đúng cái lỗi mục này sửa. Ai trả lời: kiến trúc trưởng dự án.

`[CẦN CHỐT]` Kiểm bổ sung thứ năm có phải điều kiện **chặn** (hồ sơ không đi tiếp được) hay chỉ là cảnh báo cho cán bộ kết luận. Hiện `block_submit_when_article55_failed` chỉ áp cho bốn điều kiện Điều 55; chưa có khoá cấu hình tương ứng cho kiểm bổ sung. Ai trả lời: Sở Nông nghiệp và Môi trường cùng Văn phòng Đăng ký đất đai.

### 3.8 Ngăn chặn và hạn chế quyền

| Phương thức | Đường dẫn | Vai trò | Mô tả |
|---|---|---|---|
| GET | `/api/v1/admin/restrictions` | recv, verif, leader | Danh sách văn bản ngăn chặn, lọc theo loại, cơ quan ban hành, hiệu lực. |
| GET | `/api/v1/admin/restrictions/summary` | recv, verif, leader | Số văn bản đang hiệu lực, số thửa bị ảnh hưởng, số mới nhận 7 ngày, số sắp hết hiệu lực 30 ngày. |
| GET | `/api/v1/admin/restrictions/{id}` | recv, verif, leader | Chi tiết văn bản. |
| POST | `/api/v1/admin/restrictions` | verif | Ghi nhận văn bản ngăn chặn. Nguồn nhập tay bắt buộc kèm bản scan. Idempotency bắt buộc. |
| PATCH | `/api/v1/admin/restrictions/{id}` | verif | Sửa thông tin văn bản, hoặc xác nhận mục `pending_review` còn hiệu lực bằng `status: "active"`. Thân `RestrictionUpdateRequest`; mã quyền `restriction.create` (đề xuất, `CC-161`). |
| POST | `/api/v1/admin/restrictions/{id}/release` | verif, leader | Xác nhận gỡ chặn. Hết hiệu lực không tự gỡ. Vai trò sửa ở task T2.C5 cho khớp mục con bên dưới (sửa ở T2.C3). |
| GET | `/api/v1/admin/restrictions/sources` | recv, verif, leader | Trạng thái 4 nguồn tiếp nhận và số văn bản theo từng nguồn. Trạng thái kết nối của nguồn liên thông lấy từ `integration_endpoint.status` mà `land-parcel-service` đọc được trong cùng schema (`CC-162`). |

#### `POST /api/v1/admin/restrictions`

Vai trò: `verif`. `multipart/form-data` khi nguồn là nhập tay. Header: `Idempotency-Key`.

| Phần | Kiểu | Bắt buộc | Mô tả |
|---|---|---|---|
| `parcel_code` | string | có | Thửa đất bị ảnh hưởng. |
| `document_no` | string | có | Số văn bản. |
| `restriction_type` | enum | có | `seizure`, `mortgage`, `planning_recovery`, `court_order`, `other`. |
| `issuing_authority` | string | có | Cơ quan ban hành. |
| `issued_date` | date | không | |
| `effective_from` | date | có | |
| `effective_to` | date | không | Rỗng khi chưa xác định hoặc đến khi có bản án. |
| `effective_to_note` | string | không | Diễn giải khi `effective_to` rỗng. |
| `impact` | enum | có | `block_all`, `partial_limit`, `informational`. |
| `affected_area_m2` | number | khi `partial_limit` | |
| `affects_condition` | enum[] | có | Thường `["no_seizure"]` hoặc `["within_term"]`. |
| `source` | enum | có | `court_manual` với văn bản Toà án nhân dân chưa liên thông. |
| `scanned_file` | file | khi nguồn nhập tay | Bản scan văn bản giấy. |

Phản hồi (201):

```json
{
  "data": {
    "id": "01932ba0-6006-7f70-b182-93a4b5c6d7e8",
    "document_no": "VB 078/TA-DS",
    "restriction_type": "court_order",
    "issuing_authority": "Toà án nhân dân TP Cần Thơ",
    "parcel": { "parcel_code": "312-NK-2022", "admin_unit": { "code": "92NK", "name": "Phường Ninh Kiều" } },
    "effective_from": "2026-11-28",
    "effective_to": null,
    "effective_to_note": "Đến khi có bản án",
    "status": "active",
    "impact": "block_all",
    "source": "court_manual",
    "side_effects": {
      "parcel_trade_status_set_to": "restricted",
      "suspended_cases": ["CT-NK-019-312"],
      "notified_officers": ["01932b4f-2d88-7c04-b1a7-5e9d0c7f6a12"]
    },
    "version": 1
  }
}
```

| Quy tắc | Nội dung |
|---|---|
| QT-R1 | Khi `status = 'active'` và `impact = 'block_all'`, hệ thống tự đặt `land_parcel.trade_status = 'restricted'` và chuyển mọi hồ sơ đang mở của thửa sang `suspended`, không chờ cán bộ phát hiện. Danh sách hồ sơ bị dừng trả trong `side_effects`. |
| QT-R2 | Nguồn `court_manual`, `bank_manual`, `officer_manual` bắt buộc có `entered_by` và `scanned_document_key`. |
| QT-R3 | Hết hiệu lực chuyển `status = 'expired'` nhưng **không** tự mở lại giao dịch; cần `POST /release` của cán bộ có quyền `restriction.release`. |
| QT-R4 | Trùng `document_no` trên cùng thửa trả `CONFLICT_DUPLICATE`. |
| QT-R5 | Phát sự kiện `restriction.created`; ghi `audit_log` với `anchor_mode = 'immediate'`. Áp cho **mọi nguồn** ghi nhận văn bản ngăn chặn, kể cả văn bản nhận qua đồng bộ VNPT iLIS (task T2.C10, từ báo cáo V2 ghi nhận G1): `restriction_add` thuộc tập bắt buộc ghi mốc tức thời (`case_approval`, `case_rejection`, `legal_data_change`, `restriction_add`); nguồn duy nhất của tập này là [bảo mật](09-bao-mat.md) mục 9.6 "Tập bắt buộc ghi mốc tức thời", kiểm bằng `kiem-tra-ghi-moc-tuc-thoi.py`. |

#### `POST /api/v1/admin/restrictions/{id}/release`

Vai trò: `verif`, `leader`. Quyền: `restriction.release`. Sửa ở task T2.C3 theo ma trận quyền ([phân quyền](06-phan-quyen.md) mục 2.2 và dữ liệu nạp `role_permission`, nguồn chuẩn của quyền): bản trước ghi chỉ `leader`.

```json
{
  "release_note": "Văn bản đã hết hiệu lực từ 19/06/2026; ngân hàng xác nhận đã giải chấp.",
  "signature": { "signature_id": "sig-01JF8K2M...", "certificate_serial": "54:A1:..:9F" }
}
```

Phản hồi 200 đặt `status = 'released'`, ghi `released_by`, `released_at`, và nếu thửa không còn văn bản `active` nào thì đặt lại `land_parcel.trade_status = 'tradable'`.

| Quy tắc | Nội dung |
|---|---|
| QT-R6 | Đề xuất của tài liệu (task T2.C2, theo báo cáo T2.7). Văn bản đã `released` trả `422 RESTRICTION_INVALID_TRANSITION`; `version` cũ trả `409 CONFLICT_STALE_VERSION`. Gỡ chặn ghi `audit_log` với `ledger_record_type = restriction_remove`, ghi mốc ngay (`anchor_immediate` có `restriction_remove` từ `transaction` V004; giữ hay bớt: `CC-160`). |
| QT-R7 | Đề xuất của tài liệu. Chữ ký số trong thân được `land-parcel-service` kiểm qua `DocumentService.VerifySignature` (gRPC) trước khi ghi; không kiểm được thì trả `502 INTEGRATION_UNAVAILABLE`, không gỡ. Chữ ký kiểm được mà không hợp lệ trả `403 AUTH_SIGNATURE_INVALID`. Gỡ chặn **không** đọc iLIS: `502` chỉ vì không kiểm được chữ ký (thống nhất với đặc tả OpenAPI ở task T2.C5, bản T2.C3 của đặc tả ghi thêm "không đọc được iLIS"). |
| QT-R8 | Đề xuất của tài liệu. `land-parcel-service` không đọc hồ sơ mở nên không tự đặt lại `land_parcel.trade_status = 'in_case'`: nó đặt `tradable` và phát `restriction.released`; `transaction-service` tiêu thụ sự kiện, nếu thửa còn hồ sơ mở thì gọi `LandParcelService` đặt lại `in_case` (cùng đường đặt `in_case` khi mở hồ sơ). Mỗi lần đổi `trade_status` `land-parcel-service` phát `parcel.trade_status_changed` cho chỉ mục công khai. `trade_status_reason` khi đặt `in_case` ghi mã hồ sơ (`SetParcelCaseHoldRequest.case_code`, task T4.C0, đề xuất): "Thửa đang có hồ sơ <case_code> chưa kết thúc."; không có mã thì "Thửa đang có hồ sơ chưa kết thúc."; không ghi `case_id` (chuỗi này hiển thị cho công dân). Sửa ở task T4.C2 cho khớp hiện thực T4.5 (đề xuất của tài liệu): lời gọi sau `restriction.released` gửi `case_id`, `case_code` của hồ sơ mở **cũ nhất** của thửa với `case_ended = false`; khi một hồ sơ kết thúc mà thửa còn hồ sơ mở, `transaction-service` gọi hai lần: lần một `case_ended = true` cho hồ sơ vừa kết thúc, lần hai `case_ended = false` cho hồ sơ mở cũ nhất, để `trade_status_reason` mang mã của một hồ sơ còn mở. Thêm dòng đã có trong `parcel_open_case` là không đổi gì (`QT-P7`), nên hai lời gọi này không làm sai bản chiếu mà còn bổ sung dòng bị thiếu (ví dụ thửa có hồ sơ mở từ trước V014). Hệ quả: `trade_status_reason` mang mã hồ sơ mở cũ nhất, còn `open_case` (`QT-P7`) là hồ sơ có `held_at` mới nhất; hai chỗ có thể nêu hai mã khác nhau khi thửa có nhiều hồ sơ mở, cả hai đều đúng là hồ sơ chưa kết thúc. |

### 3.9 Tài chính và đặt cọc

| Phương thức | Đường dẫn | Vai trò | Mô tả |
|---|---|---|---|
| GET | `/api/v1/cases/{id}/fees` | citizen | Các khoản phải nộp của hồ sơ, tách theo người nộp. |
| POST | `/api/v1/payment-orders` | citizen | Tạo đơn nộp tiền gom các khoản đã chọn. Idempotency bắt buộc. |
| GET | `/api/v1/payment-orders/{id}` | citizen | Chi tiết đơn nộp, kèm nội dung chuyển khoản. |
| POST | `/api/v1/payment-orders/{id}/transactions` | citizen | Khởi tạo lần nộp. Idempotency bắt buộc. |
| GET | `/api/v1/me/receipts` | citizen | Biên lai điện tử, lưu vĩnh viễn. |
| GET | `/api/v1/me/receipts/{id}/download` | citizen | Tải biên lai PDF qua presigned URL. |
| POST | `/api/v1/cases/{id}/escrow` | citizen | Nộp tiền đặt cọc, bước 5. |
| GET | `/api/v1/cases/{id}/escrow` | citizen | Trạng thái tiền cọc của hồ sơ. |
| POST | `/api/v1/webhooks/payment-gateway` | hệ thống ngoài | Webhook kết quả thanh toán. Xác minh chữ ký. |
| GET | `/api/v1/admin/escrow` | leader | Tiền đang giữ, đã giải ngân, đã hoàn trả, quá hạn giữ. |
| GET | `/api/v1/admin/escrow/summary` | leader | Số dư đang giữ, thu ngân sách theo kỳ, số chờ đối soát, số lệch. |
| POST | `/api/v1/admin/escrow/{id}/movements` | leader | Ghi nhận biến động tiền cọc đã xảy ra ở Kho bạc. Idempotency và ký số bắt buộc (ký số thêm ở task T3.C1, đề xuất). |
| POST | `/api/v1/admin/escrow/{id}/dispute` | verif, leader | Ghi nhận mở tranh chấp tiền cọc, quyền `escrow.dispute.record`. Đề xuất của tài liệu, task T3.C1, xem `QT-F16`. |
| POST | `/api/v1/admin/escrow/{id}/dispute/close` | verif, leader | Ghi nhận căn cứ đóng tranh chấp (thoả thuận có công chứng hoặc bản án, quyết định của toà), ký số, quyền `escrow.dispute.record`. Đề xuất của tài liệu, task T3.C1, xem `QT-F17`. |
| GET | `/api/v1/admin/reconciliations` | leader | Kết quả đối soát Kho bạc, lọc theo trạng thái lệch. |
| POST | `/api/v1/admin/reconciliations/{id}/resolve` | leader | Gán thủ công giao dịch lệch. |
| POST | `/api/v1/admin/reconciliations/run` | leader | Chạy đối soát Kho bạc ngay. |

#### `GET /api/v1/cases/{id}/fees`

Phản hồi (200):

```json
{
  "data": {
    "case_code": "CT-NK-025-148",
    "tax_notice": { "tax_notice_no": "TB-2026-118742", "determined_at": "2026-12-06T00:00:00+07:00",
                    "determined_by": "tax_office" },
    "due_at": "2026-12-18T23:59:59+07:00",
    "items": [
      { "id": "01932bb0-7007-7a81-9293-a4b5c6d7e8f9", "fee_type": "personal_income_tax",
        "name": "Thuế thu nhập cá nhân", "rate_desc": "2% trên giá chuyển nhượng",
        "budget_sub_item": "1012", "amount_vnd": 57000000,
        "payer_role": "transferor", "payer_name": "Nguyễn Văn A", "status": "unpaid" },
      { "id": "01932bb0-7008-7b92-a3a4-b5c6d7e8f901", "fee_type": "change_registration_fee",
        "name": "Phí đăng ký biến động đất đai",
        "rate_desc": "Theo mức phí của Hội đồng nhân dân thành phố",
        "amount_vnd": 350000, "payer_role": "transferor", "payer_name": "Nguyễn Văn A",
        "status": "unpaid" },
      { "id": "01932bb0-7009-7ca3-b4b5-c6d7e8f90112", "fee_type": "appraisal_fee",
        "name": "Phí thẩm định hồ sơ", "amount_vnd": 500000,
        "payer_role": "transferor", "payer_name": "Nguyễn Văn A",
        "status": "paid", "paid_at": "2026-11-18T10:02:00+07:00", "receipt_no": "BL-2026-04871" },
      { "id": "01932bb0-700a-7db4-c5c6-d7e8f9011223", "fee_type": "registration_fee",
        "name": "Lệ phí trước bạ", "rate_desc": "0,5%", "amount_vnd": 14250000,
        "payer_role": "transferee", "payer_name": "Trần Thị Mai", "status": "unpaid" }
    ],
    "totals": {
      "my_payable_vnd": 57350000,
      "my_paid_vnd": 500000,
      "other_party_payable_vnd": 14250000,
      "all_parties_total_vnd": 72100000
    },
    "notice": "Hồ sơ chỉ chuyển bước khi cả hai bên hoàn thành nghĩa vụ tài chính. Số tiền do Chi cục Thuế xác định; sàn không tự tính lại."
  }
}
```

#### `POST /api/v1/payment-orders`

Vai trò: `citizen`. Header: `Idempotency-Key`.

```json
{
  "case_id": "01932b90-4004-7d5e-bf60-718293a4b5c6",
  "fee_item_ids": [
    "01932bb0-7007-7a81-9293-a4b5c6d7e8f9",
    "01932bb0-7008-7b92-a3a4-b5c6d7e8f901"
  ],
  "method": "online_gateway"
}
```

Phản hồi (201):

```json
{
  "data": {
    "id": "01932bc0-8008-7e85-d6d7-e8f901122334",
    "order_code": "DN-2026-004871",
    "total_amount_vnd": 57350000,
    "method": "online_gateway",
    "status": "created",
    "beneficiary_name": "Kho bạc Nhà nước TP Cần Thơ",
    "beneficiary_account": "7111.0000.xxxx",
    "transfer_memo": "CT-NK-025-148 0920•••••417",
    "gateway_redirect_url": "https://thanhtoan.dichvucong.gov.vn/...",
    "expires_at": "2026-12-08T16:00:00+07:00",
    "version": 1
  }
}
```

| Quy tắc | Nội dung |
|---|---|
| QT-F1 | Chỉ gom được các `fee_item` cùng một `payer_party_id` và cùng một hồ sơ. Gửi khoản của bên khác trả `PERMISSION_DENIED`. |
| QT-F2 | Khoản đã `paid` hoặc `pending_settlement` thì trả `PAYMENT_ALREADY_SETTLED`. |
| QT-F3 | `transfer_memo` do server sinh, dạng `<case_code> <số định danh che một phần>`. Ghi sai nội dung chuyển khoản là nguyên nhân chính của lệch đối soát, nên giao diện phải cho sao chép nguyên văn. Phần số định danh là `national_id_masked` của bên nộp theo **mẫu che duy nhất** ở [bảo mật](09-bao-mat.md) mục 9.4 "Quy tắc che dữ liệu khi hiển thị" (ví dụ `0920•••••417`), giống nhau cho `online_gateway`, `bank_transfer`, `counter`; bên nộp là tổ chức hoặc chưa có số che thì chỉ `<case_code>` (bổ sung ở task T4.C0, đề xuất, báo cáo V3 lần 2 G-14). Ngân hàng, Kho bạc có nhận ký tự `•` trong nội dung chuyển khoản không: `CC-222`. |
| QT-F4 | Với `method = 'bank_transfer'` và `counter` thì không có `gateway_redirect_url`; đơn ở `status = 'pending'` tới khi đối soát Kho bạc khớp. |
| QT-F5 | Sàn không giữ tiền: mọi hình thức đều nộp vào tài khoản Kho bạc Nhà nước. |

#### `POST /api/v1/webhooks/payment-gateway`

Người gọi: Cổng thanh toán Dịch vụ công quốc gia. Xác thực bằng chữ ký trên thân yêu cầu (header `X-Signature`) và danh sách IP nguồn.

```json
{
  "provider_txn_ref": "DVCQG-2026120814321501",
  "order_code": "DN-2026-004871",
  "amount_vnd": 57350000,
  "status": "succeeded",
  "paid_at": "2026-12-08T14:35:02+07:00",
  "channel": "internet_banking",
  "receipt_no": "BL-2026-04902"
}
```

Phản hồi luôn 200 với `{ "received": true }` khi chữ ký hợp lệ, kể cả khi bỏ qua về mặt nghiệp vụ, để cổng thanh toán không thử lại vô ích.

| Quy tắc | Nội dung |
|---|---|
| QT-F6 | Chữ ký không hợp lệ trả 401 `AUTH_TOKEN_INVALID` và ghi `audit_log` mã `webhook.signature_invalid`. |
| QT-F7 | `provider_txn_ref` đã tồn tại thì lưu vào `raw_callback` và bỏ qua về nghiệp vụ. Trạng thái `succeeded` là trạng thái cuối. |
| QT-F8 | Webhook **không** là căn cứ cuối cùng. `fee_item` chuyển sang `pending_settlement`, chỉ sang `paid` sau khi đối soát Kho bạc khớp. |

#### `POST /api/v1/admin/escrow/{id}/movements`

Vai trò: `leader`. Header: `Idempotency-Key`.

```json
{
  "movement_type": "release_out",
  "amount_vnd": 190000000,
  "treasury_ref": "KB-2026-12-08-004417",
  "occurred_at": "2026-12-08T09:00:00+07:00",
  "legal_basis": "Hợp đồng công chứng số 2026/HĐ-CCNK ngày 06/12/2026",
  "note": "Giải ngân cho bên chuyển nhượng trong 2 ngày làm việc."
}
```

| Quy tắc | Nội dung |
|---|---|
| QT-F9 | `treasury_ref` bắt buộc và duy nhất: không có mã giao dịch Kho bạc thì không được ghi biến động. Bảng chỉ `INSERT`. |
| QT-F10 | Sàn không ra lệnh chuyển tiền; endpoint này **ghi nhận** biến động đã xảy ra ở Kho bạc. |
| QT-F11 | `escrow_deposit.status = 'disputed'` thì trả `ESCROW_DISPUTED`: tiền giữ nguyên tại Kho bạc đến khi hai bên thoả thuận hoặc có phán quyết của toà. Sàn không phán quyết tranh chấp. |
| QT-F12 | `release_out` chỉ cho phép khi hồ sơ đã có `notarized_at`. `refund_out` chỉ cho phép khi hồ sơ ở `suspended`, `rejected`, `returned` hoặc `cancelled`, và chỉ theo lệnh của cán bộ có thẩm quyền; hồ sơ chuyển `suspended` không tự sinh `refund_out` (`QD-COC-01`), tiền cọc của hồ sơ tạm dừng xử lý theo `CC-121`, `CC-30` `[CẦN CHỐT]`. |

#### `POST /api/v1/admin/reconciliations/{id}/resolve`

Vai trò: `leader`.

```json
{
  "resolution_action": "manual_assign",
  "payment_transaction_id": "01932bd0-9009-7fa6-e7e8-f90112233445",
  "resolution_note": "Người nộp ghi sai nội dung chuyển khoản; đã đối chiếu sao kê và số định danh, khớp hồ sơ CT-VT-008-215."
}
```

Quy tắc: không tự sửa số tiền. Với `amount_mismatch`, cán bộ chỉ được ghi nhận và chuyển cơ quan thuế xử lý; sàn không có thẩm quyền điều chỉnh số thu ngân sách.

#### Bổ sung ở task T3.C1: bước 5 đến bước 7, tranh chấp tiền cọc, đối soát

Toàn bộ bảng dưới là **đề xuất của tài liệu** (task T3.C1, gom "Cần sửa hợp đồng" của T3.1, T3.2, T3.3), không phải bản chốt; chỗ cần chủ đầu tư quyết ghi mã `CC` ở [việc cần chốt](12-viec-can-chot.md).

| Quy tắc | Nội dung |
|---|---|
| QT-F13 | Kết xuất bảng đối soát Kho bạc đi `POST /api/v1/admin/exports` với `report_code = treasury_reconciliation`, `filters` là tham số của `GET /admin/reconciliations` (lược đồ `TreasuryReconciliationExportFilters` của `reporting-service`: `status`, `reconciled_from`, `reconciled_to`, khoá lạ `400`; đặt tên ở task T3.C2, đề xuất); quyền `treasury.reconcile.read` cộng `export.small` hoặc `export.large`; có nội dung chuyển khoản (số định danh đã che) nên `includes_personal_data = true`, quản trị hệ thống không tạo được (ràng buộc 9). |
| QT-F14 | `POST /admin/cases/{id}/start-registration`: `contract_signing` → `registering`. Điều kiện: có kết quả công chứng; với `transfer`, `gift`, `inheritance` có thông báo nghĩa vụ tài chính. Kết quả công chứng và thông báo thuế **chỉ vào qua sự kiện** `notary.result_received`, `tax.notice_received` của `integration-gateway` (mục 4.2), không có endpoint nhập tay; cán bộ nhập tay khi đầu nối chưa kết nối là việc của `CC-199`. Ghi `audit_log`, ghi mốc `case_step_change`. Body `{ "note"? }`, header `If-Match`, `Idempotency-Key`. Cùng giao dịch, sinh các khoản phí theo mức của Hội đồng nhân dân thành phố theo `BR-090` (task T3.C2, đề xuất, `CC-209`): `change_registration_fee` (hoặc `mortgage_registration_fee` với `mortgage`) và `appraisal_fee`, `determined_by = platform_schedule`, bên nộp theo mặc định của [nghiệp vụ](01-nghiep-vu.md) mục 10.4 (`CC-210`); khoản cùng `fee_type` đã có thì không sinh lại; mức null thì không sinh, ghi lịch sử nội bộ, không chặn (`QT-F25`). Thế chấp và cho thuê chỉ có nguồn khoản thu này (không có thông báo thuế). |
| QT-F15 | `POST /admin/cases/{id}/complete-registration`: `registering` → `completed`. `new_certificate_id` bắt buộc với `transfer`, `gift`, `inheritance`; vắng hoặc null với `mortgage`, `lease` (không cấp Giấy chứng nhận mới). Không còn `fee_item` nào ở `unpaid` hoặc `pending_settlement` có `amount_vnd > 0` (sửa ở task T3.C4, đề xuất, `QT-F27`; bản trước đòi mọi khoản `paid`, `waived` hoặc `cancelled`, nên khoản 0 đồng làm hồ sơ kẹt); còn thì `422`. Với `mortgage`, `registration_no` (số đăng ký thế chấp) bắt buộc, ghi vào `case_mortgage_detail.registration_no` cùng `registered_at`; hình thức khác gửi `registration_no` thì `400 VALIDATION_FAILED` (task T3.C2, đề xuất; CSDL chặn `registered_at` không kèm số, `chk_mortgage_registration_no`). `new_certificate_id` theo `QT-F15a`. Khối `signature` kiểm theo `QT-SIG1`–`QT-SIG5`, `action_code = case.complete_registration`. Đây là quyết định hành chính: ghi `audit_log` và ghi mốc **tức thời** loại `case_approval` (ràng buộc 6). Phát `case.completed` cho cả năm hình thức. |
| QT-F15a | Đề xuất của tài liệu (task T3.C2, từ báo cáo T3.2b), không thêm endpoint. `new_certificate_id` là `certificate.id` (`land_parcel`) của **chính thửa** của hồ sơ, `status = issued`, khác Giấy chứng nhận hiện có lúc lập hồ sơ. Cán bộ chọn trong `certificates` của `GET /api/v1/admin/parcels/{id}` (Giấy chứng nhận mới do iLIS cấp, vào sàn qua đồng bộ; chưa thấy thì `POST /api/v1/admin/parcels/{id}/resync`). `transaction-service` kiểm bằng gRPC `LandParcelService.GetParcel` (danh sách `certificates`); không thoả trả `422 CASE_INVALID_TRANSITION`, `details` trường `new_certificate_id` (`not_found`, `not_issued`, `same_as_current`). "Giấy chứng nhận hiện có lúc lập hồ sơ" là `transaction_case.current_certificate_id` (task T3.C3, `shared` V005, đề xuất): `POST /cases` ghi cột này từ `LandParcelService.GetParcel` của thửa, đúng một giấy `status = issued` thì lấy giấy đó, không có hoặc có từ hai giấy `issued` thì để null; ghi một lần, không đổi (CSDL chặn sửa, `trg_case_current_certificate_immutable_upd`). `same_as_current` khi `new_certificate_id` bằng cột này; cột null (hồ sơ lập trước V005, hoặc thửa không có đúng một giấy) thì bỏ kiểm `same_as_current`, các kiểm khác giữ. CSDL chặn thêm bằng `chk_case_new_certificate_differs`; service vẫn kiểm trước để trả `422` có `details` thay vì lỗi ràng buộc. Sàn không tự tạo bản ghi Giấy chứng nhận (ràng buộc 3: iLIS là nguồn gốc). Thứ tự cấp Giấy chứng nhận trên iLIS và hoàn tất trên sàn: `CC-212`. **Thửa có từ hai Giấy chứng nhận `issued`** (bổ sung ở task T3.C4, đề xuất, từ báo cáo V3 ghi nhận G-17; ví dụ giấy cũ chưa được iLIS chuyển trạng thái khi đã cấp giấy mới, hoặc dữ liệu đồng bộ lệch): `current_certificate_id` **giữ null**, không chọn theo ngày cấp hay theo thứ tự nào, vì sàn không tự quyết giấy nào là hiện hành. Hệ quả: (1) kiểm `same_as_current` không có tác dụng với hồ sơ đó, `new_certificate_id` trùng giấy cũ chỉ bị chặn nếu giấy đó không còn `issued`; (2) vì vậy khi hoàn tất, cán bộ **phải tự đối chiếu** số phát hành, ngày cấp của giấy chọn làm `new_certificate_id` với kết quả cấp giấy trên iLIS và không chọn giấy đã có trước khi lập hồ sơ; giao diện `A-03` nên hiện cảnh báo "Thửa có nhiều Giấy chứng nhận đang hiệu lực, kiểm lại giấy mới trước khi hoàn tất" khi `current_certificate_id` null mà thửa có từ hai giấy `issued`; (3) hai giấy `issued` trên một thửa là dấu hiệu lệch với iLIS: cán bộ đồng bộ lại thửa (`POST /api/v1/admin/parcels/{id}/resync`) và, nếu còn lệch, xử lý theo hàng đợi lỗi đồng bộ (ràng buộc 3, không tự hoà giải). `transaction-service` không ghi bù cột này sau `POST /cases` (CSDL cho ghi lần đầu từ null, xem `specs/kiem-thu-rang-buoc.md` T68, nhưng quy tắc là chỉ ghi lúc lập hồ sơ, vì giấy hiện có phải là giấy tại thời điểm lập); hồ sơ lập trong lúc thửa có hai giấy giữ null tới khi kết thúc. |
| QT-F16 | `POST /admin/escrow/{id}/dispute`: `holding` hoặc `overdue` → `disputed`, ghi `dispute_opened_at`, `dispute_note`, phát `escrow.disputed`. Body `{ "dispute_note" }`, header `If-Match`. Đây là ghi nhận việc hai bên không thống nhất, không phải nhận định của sàn (ràng buộc 5). |
| QT-F17 | `POST /admin/escrow/{id}/dispute/close`: `disputed` → `holding`. Body `resolution_kind` (`parties_agreement_notarized` hoặc `court_judgment`), `resolution_basis`, `document_no`, `document_date`, `document_sha256`, `signature` (`action_code = escrow.dispute_close`). Ghi các cột `dispute_resolution_*`, `dispute_closed_at` (`transaction` V008, `chk_escrow_dispute_closed`). Đối tượng được ký (task T3.C2, đề xuất, [bảo mật](09-bao-mat.md) mục 9.4a): `target_type = escrow_deposit`, `target_id` là `{id}` của đường dẫn, `target_version` là giá trị `If-Match`; trước T3.C2 hiện thực T3.2b ký với `target_type = transaction_case` và `id` hồ sơ, phải đổi. Giải ngân hay hoàn trả theo căn cứ đó là bước riêng, ghi bằng `POST /admin/escrow/{id}/movements`. Cách đưa tệp văn bản lên: `CC-202`. Ghi `audit_log`, ghi mốc `legal_data_change` (tức thời). |
| QT-F18 | `POST /admin/escrow/{id}/movements` bắt buộc khối `signature` (`action_code = escrow.movement_record`), kiểm theo `QT-SIG1`–`QT-SIG5`; không hợp lệ 403 `AUTH_SIGNATURE_INVALID`. Đối tượng được ký (task T3.C2, đề xuất): `target_type = escrow_deposit`, `target_id` là `{id}` của đường dẫn, `target_version = null` (thao tác không dùng `If-Match`). Biến động ghi mốc loại `case_step_change` theo lô; tách loại riêng `escrow_movement` hay không: `CC-201`. |
| QT-F19 | `POST /cases/{id}/escrow` trả `201` dạng chờ `EscrowDepositPending`: chưa có bản ghi `escrow_deposit` (chỉ sinh khi đối soát Kho bạc khớp), `deposited_at`, `hold_until` null, `movements` rỗng, kèm `payment_order`. `GET /cases/{id}/escrow` trả `EscrowDeposit` khi đã có. |
| QT-F20 | `POST /admin/reconciliations/run`: thân là đối tượng rỗng (lược đồ `ReconciliationRunRequest`, đặt tên ở task T3.C2); cửa sổ sao kê do hệ thống tính theo cấu hình (số ngày nhìn lại), không cho chọn khoảng. Phản hồi `statement_from`, `statement_to`, `line_count`, `already_reconciled_count`, `matched_count`, `mismatch_count`, `missing_in_treasury_count`. Đầu nối Kho bạc chưa kết nối: 502 `INTEGRATION_UNAVAILABLE`. |
| QT-F21 | Dòng đối soát không khớp mã hồ sơ được `transaction-service` xếp vào hàng đợi `e_treasury_ref` qua gRPC `TreasuryService.QueueTreasuryRefMismatch` (`integration-gateway` là bên duy nhất ghi `sync_error_queue`; khoá `sync_error_queue.treasury_reconciliation_id`, `land_parcel` V013), và đóng qua `CloseTreasuryRefMismatch` sau khi cán bộ xử lý ở `/admin/reconciliations/{id}/resolve` (`BR-046`). |
| QT-F22 | `order_code` dạng `DN-<năm>-<6 chữ số>`, số thứ tự toàn thành phố theo năm từ bảng `business_code_sequence` (`transaction` V008), lấy trong cùng giao dịch tạo đơn. Hiện thực T3.2 đang sinh `DN-<mã hồ sơ>-<số>` và `DC-...` cho đơn nộp tiền cọc; dạng nào là chuẩn và tiền cọc có tiền tố riêng không: `CC-200`. |
| QT-F23 | `FeeItem` có `payer_party_id` (`case_party.id` của bên nộp) và `is_mine` (phiên công dân: bên nộp gắn với chính công dân đang đăng nhập). Giao diện dùng `is_mine` để biết khoản nào của mình, **không** so `national_id_masked`. |
| QT-F24 | `GET /admin/escrow` lọc thêm `case_code`, `deposited_from`, `deposited_to` (artboard A-07). `GET /admin/escrow/summary` nhận `from`, `to` (kỳ thu ngân sách), trả `escrow_by_status`, `holding_total_vnd`, `revenue_period`, `pending_reconciliation_count`, `mismatch_count`, `last_reconciled_at` (theo hiện thực T3.2) và `treasury_account_masked` (tài khoản tạm giữ đã che, null khi chưa cấu hình `CC-15`; thêm ở task T3.C2, đề xuất). |
| QT-F26 | Đề xuất của tài liệu (task T3.C2, `transaction` V009). `PaymentOrder.order_kind`: `fee` (đơn nộp nghĩa vụ tài chính, gom `fee_item`) hoặc `escrow_deposit` (đơn nộp tiền cọc, chỉ chuyển nhượng). Service ghi khi tạo đơn và lọc theo cột này, không suy từ tài khoản thụ hưởng. `FeeItem.payer_role` trùng vai bên nộp (`donor`, `donee`, `heir`, `mortgagor`, `mortgagee`, `lessor`, `lessee` với bốn hình thức ngoài chuyển nhượng; CSDL chặn lệch, `trg_fee_item_payer_role_ins`). |
| QT-F25 | Hạn đề nghị Kho bạc giải ngân sau khi công chứng xong là `system_setting.escrow_release_due_working_days` (mặc định 2 ngày làm việc theo `BR-041`). Mức phí của Hội đồng nhân dân thành phố đọc từ `system_setting.fee_schedule_hdnd`; mọi mức đang null (chờ `CC-51`): gặp null thì không sinh khoản đó và báo thiếu cấu hình, không tự đặt số. |
| QT-F27 | Đề xuất của tài liệu (task T3.C4, từ báo cáo V3 lỗi L3, `BR-092`, chờ `CC-219`). Khi ghi `tax.notice_received` (`outcome = determined`) thành `fee_item`: dòng có `waive_reason` → `status = waived`, `waive_reason` nguyên văn; dòng `amount_vnd = 0` không có `waive_reason` → `status = waived`, `waive_reason` = "Số phải nộp 0 đồng theo thông báo của cơ quan thuế số <`tax_notice_no`>"; dòng còn lại → `unpaid`. Đơn nộp tiền vẫn từ chối khoản `amount_vnd <= 0` (`400`, `not_payable`). `complete-registration` chỉ chặn khoản `unpaid`, `pending_settlement` lớn hơn 0 đồng (`QT-F15`), nên khoản `unpaid` 0 đồng ghi trước khi sửa không chặn. **Không có** endpoint cho cán bộ miễn, huỷ hay sửa số tiền của khoản: sàn không có thẩm quyền điều chỉnh số thu ngân sách (như quy tắc của `POST /admin/reconciliations/{id}/resolve`); có cần thao tác đó không là `CC-219`. Giả lập thuế (`infra/mocks/tax`) nên trả `waive_reason` cho khoản miễn thay vì 0 đồng trơn, để thử cả hai nhánh. |
| QT-F28 | Đề xuất của tài liệu (task T4.C2, từ báo cáo T4.6, mã `MOB-05`). `return_url` của `POST /api/v1/payment-orders/{id}/transactions` chỉ nhận địa chỉ bắt đầu bằng một tiền tố trong danh sách cấu hình `Payment:AllowedReturnUrlPrefixes` của `transaction-service` (chống chuyển hướng mở qua Cổng thanh toán): cổng web `<origin cổng công dân>/ho-so/`, ứng dụng điện thoại `sangddcantho://ho-so/` (`[CẦN CHỐT]` `CC-229`: Cổng thanh toán có nhận lược đồ riêng không). Không khớp: `400 VALIDATION_FAILED`, `details` `[{"field": "return_url", "issue": "not_allowed"}]`. Dài tối đa 512 ký tự, không ký tự điều khiển. Vắng thì `transaction-service` dùng địa chỉ mặc định của cổng web, đọc từ khoá cấu hình `Payment:DefaultReturnUrl` (task T4.C3, đề xuất của tài liệu; đặt theo bản triển khai, ví dụ `<origin cổng công dân>/ho-so/`); địa chỉ mặc định cũng phải khớp một tiền tố trong `Payment:AllowedReturnUrlPrefixes`, khoá vắng hoặc không khớp thì không gửi địa chỉ quay về cho Cổng thanh toán (không lỗi). Như mục 5.4 [tích hợp](05-tich-hop.md): tham số trên địa chỉ quay về không bao giờ là căn cứ đã thu tiền; ứng dụng mở lại màn hình thanh toán và đọc trạng thái qua `GET /api/v1/payment-orders/{id}`. |

### 3.10 Tra giá đất

| Phương thức | Đường dẫn | Vai trò | Mô tả |
|---|---|---|---|
| GET | `/api/v1/land-prices` | guest | Bảng giá theo phường xã, đường, loại đất, kèm giá sau hệ số K. |
| GET | `/api/v1/land-prices/zones` | guest | Vùng giá trị trong một phường, xã. |
| GET | `/api/v1/land-prices/compare` | guest | So sánh giá bảng giữa các đường trong cùng khu vực. |
| GET | `/api/v1/land-prices/parcel/{parcel_code}` | guest | Giá tham chiếu nhà nước của một thửa đất. |
| GET | `/api/v1/market-prices` | guest | Giá giao dịch thực tế đã công bố: thấp nhất, trung vị, cao nhất, trung vị theo tháng. |
| GET | `/api/v1/market-prices/export` | guest | Tải dữ liệu mở dạng CSV. |
| GET | `/api/v1/land-prices/export` | guest | Tải bảng giá đất toàn thành phố dạng tệp Excel `.xlsx` (`bang-gia-dat.xlsx`), gồm toàn bộ dòng giá của kỳ bảng giá có hiệu lực tại ngày hiện tại theo giờ `Asia/Ho_Chi_Minh`; không có kỳ hiệu lực trả `404`. |
| GET | `/api/v1/admin/land-prices/periods` | admin | Danh sách kỳ bảng giá. Phần tử `AdminLandPricePeriod` (`period_id`, `period_name`, `valid_from`, `valid_to`, `legal_basis`, `price_row_count`; task T4.C3, đề xuất, theo hiện thực `pricing-service`). |
| POST | `/api/v1/admin/land-prices/periods` | admin | Nhập bảng giá kỳ mới. Idempotency bắt buộc. |
| GET | `/api/v1/admin/k-coefficients` | admin | Hệ số K theo loại đất và địa bàn. Phần tử `AdminKCoefficient` (`id`, `land_type_code`, `admin_unit_code` null là toàn thành phố, `coefficient`, `valid_from`, `valid_to`, `legal_basis`, `version`; task T4.C3, đề xuất, theo hiện thực `pricing-service`). |
| PUT | `/api/v1/admin/k-coefficients/{id}` | admin | Cập nhật trực tiếp hệ số K (đề xuất của tài liệu; `[CẦN CHỐT]` quy trình hai bước). Header `If-Match`, mã quyền `config.land_price`, ghi `audit_log`. |

`GET /api/v1/land-prices` phản hồi:

```json
{
  "data": {
    "zone": { "zone_code": "TA-NVC-01", "name": "Đường Nguyễn Văn Cừ",
              "admin_unit": { "code": "92TA", "name": "Phường Tân An" } },
    "land_type": { "code": "ODT", "name": "Đất ở tại đô thị" },
    "period": { "period_name": "Bảng giá đất TP Cần Thơ áp dụng từ 01/01/2026",
                "valid_from": "2026-01-01", "valid_to": null },
    "k_coefficient": 1.1500,
    "positions": [
      { "position_code": "position_1", "position_desc": "Mặt tiền đường",
        "price_per_m2": 8400000, "price_after_k_per_m2": 9660000 },
      { "position_code": "position_2", "position_desc": "Hẻm rộng từ 5 m",
        "price_per_m2": 5040000, "price_after_k_per_m2": 5796000 },
      { "position_code": "position_3", "position_desc": "Hẻm rộng 3 m đến dưới 5 m",
        "price_per_m2": 3360000, "price_after_k_per_m2": 3864000 },
      { "position_code": "position_4", "position_desc": "Hẻm rộng dưới 3 m",
        "price_per_m2": 2520000, "price_after_k_per_m2": 2898000 }
    ],
    "notice": "Giá bảng là căn cứ tính thuế, lệ phí và tiền sử dụng đất, không phải giá thị trường."
  },
  "meta": { "period": { "period_name": "Bảng giá đất TP Cần Thơ áp dụng từ 01/01/2026",
                        "valid_from": "2026-01-01", "valid_to": null },
            "effective_on": "2026-12-10" }
}
```

Tham số và lược đồ của bốn endpoint tra giá bảng (đề xuất của tài liệu, task T1.C6, lược đồ ở `contracts/openapi/pricing-service.openapi.yaml`). `effective_on` (ngày, mặc định hôm nay theo giờ `Asia/Ho_Chi_Minh`; tên tham số theo hiện thực của `pricing-service`, task T1.8) chọn kỳ bảng giá và hệ số K ở cả bốn endpoint. Không xác định được kỳ thì trả `404`; có kỳ nhưng thiếu hệ số K hiệu lực, vùng giá hoặc vị trí thì trả `422 PRICE_REFERENCE_UNAVAILABLE` kèm `details` nêu phần thiếu. Không trả một con số không rõ kỳ hay chưa nhân K (màn hình `C-12`).

| Endpoint | Tham số | Phản hồi |
|---|---|---|
| `GET /api/v1/land-prices` | `zone_code`, `land_type_code` (bắt buộc; `zone_code` duy nhất trong một kỳ), `effective_on` | `data` như mẫu trên: `zone` (`LandPriceZone`: `zone_code`, `name`, `admin_unit`, `street_name`, `segment_desc`), `land_type`, `period` (`LandPricePeriod`: `period_id`, `period_name`, `valid_from`, `valid_to`, `legal_basis`), `k_coefficient`, `positions[]`, `notice`; `meta` (`LandPriceMeta`: `period`, `effective_on`) |
| `GET /api/v1/land-prices/zones` | `admin_unit_code` (bắt buộc), `land_type_code`, `effective_on`, `page`, `page_size` | `data[]` là `LandPriceZone`, dựng ô chọn "Đường / Khu vực"; `meta` gồm phân trang và kỳ |
| `GET /api/v1/land-prices/compare` | `admin_unit_code`, `land_type_code` (bắt buộc), `position_code` (mặc định `position_1`), `effective_on` | `data[]` gồm `zone`, `price_per_m2`, `price_after_k_per_m2`, xếp theo giá giảm dần; `meta` gồm kỳ, `land_type`, `position_code`, `k_coefficient` |
| `GET /api/v1/land-prices/parcel/{parcel_code}` | `effective_on` | `ParcelLandPrice`: `parcel_code`, `admin_unit`, `land_type`, `area_m2`, `zone`, `position_code`, `price_per_m2`, `k_coefficient`, `price_after_k_per_m2`, `total_vnd` (giá bảng × K × diện tích, [mô hình dữ liệu](03-mo-hinh-du-lieu.md) mục 3.6), `period`. Quy tắc xác định vùng giá và vị trí của một thửa còn `CC-104`, làm tròn còn `CC-105`; không xác định được thì trả `422 PRICE_REFERENCE_UNAVAILABLE`, không đoán vị trí 1 |
| `POST /api/v1/admin/land-prices/periods` | Header `Idempotency-Key`; thân `IssuePricePeriodRequest`: `period_name`, `valid_from` (bắt buộc), `legal_basis`, `zones[]` (`zone_code`, `name`, `admin_unit_code`, `street_name`, `segment_desc`), `prices[]` (`zone_code`, `land_type_code`, `position_code`, `position_desc`, `price_per_m2` nguyên đồng), `k_coefficients[]` (`land_type_code`, `admin_unit_code` null là toàn thành phố, `coefficient`, `legal_basis`) | `201`, `data` gồm `period` (kèm `price_row_count`), `zone_count`, `k_coefficient_count`. Lược đồ theo hiện thực của task T1.8, tên trường lấy từ cột `db/pricing` |

Chọn "tất cả các đường" trên `LandPriceLookup.dc.html` gọi `compare`, không gọi `GET /api/v1/land-prices` thiếu `zone_code`.

Bổ sung ở task T2.C1 (đề xuất của tài liệu, theo hiện thực `pricing-service` task T1.8b):

- `compare` theo đúng quy tắc chung trên: thiếu hệ số K hiệu lực thì `422 PRICE_REFERENCE_UNAVAILABLE`, không trả `price_after_k_per_m2` hay `k_coefficient` bằng `null`.
- `zones`: không có kỳ bảng giá hiệu lực tại `effective_on` thì `404` (`details` issue `no_effective_period`); có kỳ mà phường, xã không có vùng thì `200` với `data` rỗng.
- `parcel/{parcel_code}`: tra thửa qua gRPC `LandParcelService.GetParcelByCode` (thêm ở T2.C1); không có thửa `404`, tham số sai định dạng `400`.
- `POST /admin/land-prices/periods`: gọi lại cùng `Idempotency-Key`, cùng thân trả `200` với header `Idempotent-Replay: true` và kết quả lần đầu; cùng khoá khác thân trả `409 IDEMPOTENCY_KEY_REUSED` (mục 1.6).
- `positions[].position_desc` có thể `null` hoặc vắng (cột `land_price_table.position_desc` không bắt buộc).
- `AdminUnitRef.name` có thể `null` khi service chưa tra được tên đơn vị; client hiển thị mã. `AdminUnitRef.legacy_province_name` (mới) là tên địa bàn trước 01/7/2025, lấy từ cấu hình của bản triển khai tới khi chốt `CC-99`.
- Tra giá theo số tờ, số thửa và phường, xã như ô nhập trên `LandPriceLookup.dc.html`: chưa có tham số; xem `CC-146`. Tới khi chốt, ô tra giá theo thửa nhận mã thửa (`parcel_code`).

Xuất bảng giá và cập nhật hệ số K (đề xuất của tài liệu):

- `GET /api/v1/land-prices/export`: trả `200` với kiểu nội dung `application/vnd.openxmlformats-officedocument.spreadsheetml.sheet` (tệp `bang-gia-dat.xlsx`) gồm toàn bộ dòng giá của kỳ bảng giá có hiệu lực tại ngày hiện tại theo giờ `Asia/Ho_Chi_Minh`; không có kỳ bảng giá hiệu lực thì trả `404 NOT_FOUND` kèm `details` issue `no_effective_period`, giới hạn tần suất `429`, lỗi không lường trước `500`. Cột theo thứ tự: Tên kỳ, Hiệu lực từ, Căn cứ pháp lý, Mã vùng, Tên vùng, Mã phường/xã, Tên đường, Đoạn đường, Mã loại đất, Vị trí (`position_code` dạng text), Mô tả vị trí, Giá bảng (đồng/m²), Hệ số K, Giá sau K (đồng/m²). Hệ số K là hệ số có hiệu lực tại ngày xuất cho `land_type_code` của dòng và `admin_unit_code` của vùng; không có hệ số K hiệu lực thì hai ô Hệ số K và Giá sau K để trống. Endpoint công khai (`security: []`).
- `PUT /api/v1/admin/k-coefficients/{id}`: cập nhật trực tiếp hệ số K bằng mã quyền `config.land_price`, không qua quy trình hai bước trình lãnh đạo phê duyệt. Header `If-Match` bắt buộc là `version` của dòng (khoá lạc quan): thiếu hoặc sai dạng `400 VALIDATION_FAILED`, lệch `409 CONFLICT_STALE_VERSION`. Thân `KCoefficientUpdateRequest` (`additionalProperties: false`): `coefficient` bắt buộc; `valid_from`, `valid_to`, `legal_basis` tuỳ chọn, vắng thì giữ giá trị hiện tại của dòng (`valid_to`, `legal_basis` nhận `null` để xoá). Không sửa được `land_type_code`, `admin_unit_code`. Trùng bộ ba `(land_type_code, admin_unit_code, valid_from)` trả `409 CONFLICT_DUPLICATE`. Thành công `200` trả `{data: AdminKCoefficient}` với `version` tăng, header `ETag` là `version` mới, và ghi `audit_log` (`category = config_change`, người thực hiện, giá trị trước/sau) trong cùng giao dịch. Lỗi khác theo mục 1.5 (`400`, `401`, `403`, `404`, `409`, `422`).

`[CẦN CHỐT]` Việc sửa hệ số K có phải qua hai bước trình lãnh đạo phê duyệt hay không (câu trước đây của mục này ghi "Cần lãnh đạo phê duyệt"). Hiện áp đề xuất cập nhật trực tiếp bằng mã quyền `config.land_price`. Ai trả lời: Sở Nông nghiệp và Môi trường.

Vùng giá theo thửa và quy tắc xác định vùng giá, vị trí của một thửa (`CC-104`) vẫn giữ nguyên, chưa chốt; quy tắc làm tròn (`CC-105`) cũng chưa chốt. Hai endpoint trên không mở thêm đường thay thế cho `GET /api/v1/land-prices/parcel/{parcel_code}`.

`GET /api/v1/market-prices` chỉ trả số liệu tổng hợp từ các giao dịch đã hoàn tất mà công dân đồng ý công bố giá, **không kèm thông tin cá nhân**. Nguồn là bảng `fact_published_price` trong ClickHouse.

Tham số và phản hồi của `GET /api/v1/market-prices` (lược đồ `MarketPriceSummary` ở `contracts/openapi/reporting-service.openapi.yaml`, thêm ở task T1.C2 theo khối "Giá giao dịch thực tế đã công bố" của `LandPriceLookup.dc.html`; đây là đề xuất của tài liệu, không phải bản chốt):

| Trường | Kiểu | Ý nghĩa |
|---|---|---|
| `admin_unit_code`, `land_type_code` (tham số) | string | Lọc theo phường, xã hiện hành và loại đất; không truyền thì tính toàn thành phố |
| `period_from`, `period_to` (tham số) | date | Kỳ tính, theo quy ước mục 1.3. `[CẦN CHỐT]` kỳ mặc định khi không truyền; tới khi chốt, client truyền tường minh |
| `recent_limit` (tham số) | integer 0–50 | Số giao dịch đã công bố gần nhất trả kèm; mặc định 0 là không trả |
| `transaction_count` | integer | Số giao dịch đã công bố trong phạm vi lọc |
| `min_price_per_m2_vnd`, `median_price_per_m2_vnd`, `max_price_per_m2_vnd` | integer \| null | Đơn giá thấp nhất, trung vị, cao nhất, đồng trên mét vuông; null khi không có giao dịch |
| `monthly_medians[]` | `month` (`YYYY-MM`), `median_price_per_m2_vnd` | Trung vị theo tháng |
| `recent_transactions[]` | `completed_month`, `land_type`, `area_m2`, `price_per_m2_vnd` | Thời điểm chỉ ở mức tháng |
| `meta.aggregated_at` | date-time | Mốc tổng hợp (`QT-RP2`) |

Mức chênh giữa giá giao dịch và giá bảng (dòng "cao hơn giá bảng khoảng 9%" trên artboard) do giao diện tính từ phản hồi này và `GET /api/v1/land-prices`, không có trường riêng. `[CẦN CHỐT]` Số giao dịch tối thiểu trong một phạm vi lọc để được công bố mức giá, để không suy ra được giá của một giao dịch cụ thể khi phạm vi chỉ có một hai giao dịch. Ai trả lời: bộ phận an toàn thông tin cùng phòng giá đất của Sở Nông nghiệp và Môi trường.

### 3.11 Phản ánh, kiến nghị, khiếu nại

| Phương thức | Đường dẫn | Vai trò | Mô tả |
|---|---|---|---|
| GET | `/api/v1/complaints` | citizen | Văn bản công dân đã gửi, kèm hạn trả lời. |
| POST | `/api/v1/complaints` | citizen | Gửi phản ánh, kiến nghị, khiếu nại hoặc tố cáo. Idempotency bắt buộc. |
| GET | `/api/v1/complaints/{id}` | citizen | Chi tiết, kèm văn bản trả lời. |
| POST | `/api/v1/complaints/{id}/appeal` | citizen | Khiếu nại lần hai khi không đồng ý kết quả. |
| GET | `/api/v1/admin/complaints` | recv, verif, leader | Danh sách theo đơn vị, lọc theo loại và hạn. |
| POST | `/api/v1/admin/complaints/{id}/assign` | leader | Chuyển đơn vị giải trình. |
| POST | `/api/v1/admin/complaints/{id}/responses` | verif, leader | Trả lời bằng văn bản, bắt buộc nêu căn cứ pháp lý. |

#### `POST /api/v1/complaints`

Vai trò: `citizen`. Header: `Idempotency-Key`. Bản trước ghi `multipart/form-data` khi có tệp kèm; hợp đồng chưa có phần tệp kèm, tới khi `CC-230` chốt chỉ nhận `application/json` (`QT-K10`, task T4.C2).

```json
{
  "complaint_type": "appeal",
  "case_id": "01932b90-4004-7d5e-bf60-718293a4b5c6",
  "title": "Không đồng ý quyết định từ chối hồ sơ CT-NK-025-148",
  "content": "...",
  "declaration_confirmed": true
}
```

Phản hồi (201):

```json
{
  "data": {
    "id": "01932be0-a00a-7ab7-f8f9-011223344556",
    "complaint_code": "KN-2026-00113",
    "complaint_type": "appeal",
    "status": "submitted",
    "receipt_no": "BN-2026-00113",
    "submitted_at": "2026-12-08T16:10:00+07:00",
    "due_at": "2027-01-07T23:59:59+07:00",
    "assigned_unit": "Chi nhánh Văn phòng Đăng ký đất đai khu vực I",
    "version": 1
  }
}
```

| Quy tắc | Nội dung |
|---|---|
| QT-K1 | Thời hạn trả lời theo loại: `feedback` 15 ngày, `appeal` 30 ngày, `denunciation` 30 ngày. Server tính `due_at`, không nhận từ client. |
| QT-K2 | `appeal` gửi trong 30 ngày kể từ ngày nhận quyết định hành chính (thời hiệu `[CẦN CHỐT]` `CC-232`). **Sửa ở task T4.C2** (đề xuất của tài liệu, giải mâu thuẫn với [nghiệp vụ](01-nghiep-vu.md) `BR-074`): quá hạn **vẫn nhận** (`201`), `appeal_deadline_at` ghi hạn, `filed_after_deadline = true`, văn bản chuyển bộ phận xem xét như mọi văn bản; bộ phận đó trả lời bằng văn bản, kể cả kết luận `not_eligible` khi không thụ lý. Không trả `COMPLAINT_APPEAL_WINDOW_CLOSED`. Lý do chọn `BR-074`: chương 01 là nguồn chuẩn nghiệp vụ (bảng 13.1 [kế hoạch thực thi](13-ke-hoach-thuc-thi.md)); thời hiệu khiếu nại được trừ thời gian có trở ngại khách quan (ốm đau, thiên tai...) mà hệ thống không xét được, nên chặn ở API là từ chối một quyền thay cho cơ quan giải quyết. Giao diện vẫn hiển thị hướng dẫn khởi kiện hành chính kèm cảnh báo quá thời hiệu. Áp như nhau cho khiếu nại lần hai (`/complaints/{id}/appeal`, hạn tính từ `answered_at`). |
| QT-K3 | `denunciation` luôn đặt `is_identity_protected = true`; chỉ cán bộ có quyền `complaint.view_protected` xem được danh tính. |
| QT-K4 | `declaration_confirmed` phải là `true` khi gửi. |
| QT-K5 | Cấp giấy biên nhận ngay khi gửi, có mã tra cứu (`receipt_no`). |
| QT-K6 | Yêu cầu xoá dữ liệu cá nhân theo Nghị định 13/2023/NĐ-CP đi qua `POST /api/v1/me/deletion-request`, tạo `complaint` loại `feedback` có nhãn riêng. Hồ sơ đã nộp không xoá được vì là tài liệu lưu trữ nhà nước; văn bản trả lời phải nêu rõ điều này. |
| QT-K7 | Đề xuất của tài liệu (task T4.C2, ghi lại hiện thực T4.5). Phản hồi phía cán bộ (`/admin/complaints/**`) có thêm `is_identity_protected`, `identity_hidden`, `reporter_citizen_id` (`null` khi `identity_hidden`), `assigned_officer_id`, `overdue`; mọi phản hồi có `content`, `case_id`, `appeal_deadline_at`, `filed_after_deadline`, `closed_at`. `GET /admin/complaints` lọc `complaint_type`, `status` (lặp tham số để chọn nhiều), `overdue`. Thân `assign`: `{assigned_unit, assigned_officer_id?, note?}`; `responses`: `{content, legal_basis, conclusion, response_no?, document_key?, responded_by_unit?, is_final?}` (`is_final` mặc định `true`); `appeal`: `{title?, content, declaration_confirmed}`. Lược đồ ở `../contracts/openapi/transaction-service.openapi.yaml`. |
| QT-K8 | Đề xuất của tài liệu (task T4.C2, `CC-233`). Văn bản trả lời cuối cùng (`complaint_response.is_final = true`) là quyết định của cơ quan có thẩm quyền, nên ngoài nhật ký kiểm toán còn **ghi mốc** loại `complaint_response` theo lô (CLAUDE.md ràng buộc 6; [bảo mật](09-bao-mat.md) mục 9.6), `record_id` là `complaint_response.id`. Văn bản chưa cuối cùng và việc chuyển đơn vị không ghi mốc. Bản ghi đưa lên sổ cái chỉ là mã băm, không có danh tính người tố cáo. |
| QT-K9 | Đề xuất của tài liệu (task T4.C2). `complaint_code` và `receipt_no` cùng số thứ tự trong năm, lấy từ `business_code_sequence` với `code_kind = 'complaint'` (câu `INSERT ... ON CONFLICT ... DO UPDATE ... RETURNING`, như `QT-F22`), thay cho đọc số lớn nhất dưới khoá tư vấn. Tiền tố và quy tắc mã còn `[CẦN CHỐT]` ở `BR-070`. |
| QT-K9a | Đề xuất của tài liệu (task T4.C3, từ báo cáo T4.16). Văn bản gửi trước khi chuyển sang bộ đếm (`QT-K9`) có số cấp theo cách cũ; migration `transaction` V013 đặt `business_code_sequence.last_value` của `complaint` từng năm bằng số thứ tự lớn nhất đã có trong `complaint_code` và `receipt_no`, nên lần cấp đầu sau khi chuyển không trùng mã. Chạy lại không lùi bộ đếm. |
| QT-K10 | Tệp kèm và bản nháp (artboard `M-Complaints`, `C-14`: "Tài liệu kèm theo", "Lưu nháp"; báo cáo T4.6 mã `MOB-06`): `[CẦN CHỐT]` `CC-230`. Lược đồ đã có `complaint.attachment_keys` và trạng thái `draft`, nhưng `complaint_code` bắt buộc ngay khi tạo dòng và chưa chốt nơi lưu tệp. Tới khi chốt, `POST /complaints` chỉ nhận JSON, không có bản nháp; giao diện ẩn hai nút. |

### 3.12 Báo cáo và thống kê

| Phương thức | Đường dẫn | Vai trò | Mô tả |
|---|---|---|---|
| GET | `/api/v1/admin/dashboard` | recv, verif, leader | Tổng quan: khối lượng, thời hạn, cảnh báo, theo đơn vị. |
| GET | `/api/v1/digitization-coverage` | guest | Phạm vi triển khai và tỷ lệ số hoá thửa đất theo địa bàn: toàn thành phố, theo địa bàn trước sắp xếp, theo phường và xã. Đề xuất của tài liệu (T1.C2). |
| GET | `/api/v1/admin/reports/case-volume` | leader | Tổng giao dịch và tổng giá trị theo kỳ, xu hướng 12 tháng. |
| GET | `/api/v1/admin/reports/by-admin-unit` | leader | Thống kê theo 103 phường, xã; theo 28 khu vực đăng ký; theo địa bàn trước sắp xếp. |
| GET | `/api/v1/admin/reports/by-case-type` | leader | Theo loại giao dịch. |
| GET | `/api/v1/admin/reports/article55-pass-rate` | leader | Tỷ lệ hồ sơ đạt điều kiện Điều 55 và số hồ sơ bị từ chối theo điều kiện. |
| GET | `/api/v1/admin/reports/processing-time` | leader | Thời gian xử lý trung bình theo bước, so với định mức. |
| GET | `/api/v1/admin/reports/revenue` | leader | Thu ngân sách theo khoản và theo tháng. |
| POST | `/api/v1/admin/exports` | leader | Tạo yêu cầu kết xuất. `report_code` là giá trị của `chk_export_report_code` (`reporting` V001, V003, V004), không phải đoạn đường dẫn báo cáo; `integration_call_log` và `treasury_reconciliation` thêm ở task T3.C1 (đề xuất; QT-IL7, QT-F13); `case_list` (danh sách hồ sơ, nút "Xuất danh sách" của A-02) thêm ở task T2.C5, đề xuất: quyền `case.list` trong phạm vi cộng `export.small` hoặc `export.large`, có dữ liệu cá nhân, quản trị hệ thống không tạo được (ràng buộc 9). `reporting-service` thuộc Mốc 4. `case_list` dựng tệp qua RPC nội bộ `CaseExportService.ExportCaseList` của `transaction-service` (QT-RP7, QT-RP9). |
| GET | `/api/v1/admin/exports/{id}` | leader | Trạng thái yêu cầu kết xuất. |
| POST | `/api/v1/admin/exports/{id}/approve` | leader | Phê duyệt kết xuất vượt 500 bản ghi. |
| GET | `/api/v1/admin/exports/{id}/download` | leader | Tải tệp kết quả qua presigned URL. |

| Quy tắc | Nội dung |
|---|---|
| QT-RP1 | Báo cáo tổng hợp đọc từ ClickHouse; báo cáo chi tiết theo từng hồ sơ đọc từ read replica PostgreSQL. |
| QT-RP2 | Mọi phản hồi báo cáo có `meta.aggregated_at` để giao diện ghi rõ mốc tổng hợp. |
| QT-RP3 | `estimated_record_count` vượt `system_setting.export_approval_records` (mặc định 500) thì `report_export_request.status = 'pending_approval'`, và `POST /api/v1/admin/exports` trả `201` (yêu cầu đã được tạo) kèm `meta.code = EXPORT_APPROVAL_REQUIRED`, không trả tệp. Sửa ở task T4.C2 phần D (đề xuất, theo hiện thực T4.1): bản trước ghi `202`, OpenAPI ghi `201`; chọn `201` vì bản ghi `report_export_request` được tạo ngay ở cả hai nhánh. Với `case_list`, `estimated_record_count` lấy từ `row_count` của `CaseExportService.ExportCaseList` gọi với `count_only = true` (không sinh tệp); luồng phê duyệt này không đổi. |
| QT-RP4 | Mỗi lần tải tệp kết xuất ghi `audit_log` mã `report.download` với `is_sensitive = true` khi `includes_personal_data = true`. |
| QT-RP5 | Cán bộ có `officer_data_scope.allow_personal_data = false` chỉ nhận số liệu tổng hợp; endpoint lọc bỏ mọi trường nhận dạng, không chỉ ẩn trên giao diện. |
| QT-RP6 | Đề xuất của tài liệu (task T4.C2 phần D, ghi lại hiện thực T4.1). Mọi endpoint của `reporting-service` khai `502 INTEGRATION_UNAVAILABLE`: kho ClickHouse không phản hồi, kho chưa có lần tổng hợp ETL nào (bảng `etl_run` rỗng; không trả số 0 thay cho "chưa có số liệu"), hoặc lời gọi nội bộ (quyền, phạm vi, cấu hình, kiểm chữ ký số, kho đối tượng) lỗi. `503 INTEGRATION_NOT_CONNECTED` khi kênh dữ liệu từ service nguồn chưa có (`QT-RP7`) hoặc đường xử lý bản ghi lệch còn chờ chốt (`CC-234`, `QT-DQ7`). |
| QT-RP7 | Đề xuất của tài liệu (theo hướng hiện thực ưu tiên 3; không phải bản chốt của chủ đầu tư). Kết xuất chi tiết `audit_trail`, `case_list`, `integration_call_log`, `treasury_reconciliation` cần dữ liệu từng bản ghi của service nguồn, không có trong kho báo cáo; không sao chép dữ liệu chi tiết sang kho báo cáo. `case_list` đã có kênh: `transaction-service` dựng tệp XLSX qua RPC nội bộ `CaseExportService.ExportCaseList` (`contracts/proto/gddd/transaction/v1/case_export_service.proto`); `reporting-service` gọi `count_only = true` trước khi quyết định phê duyệt (chỉ kiểm quyền, bộ lọc, phạm vi và trả `row_count`, không sinh tệp), rồi gọi `count_only = false` khi không cần phê duyệt hoặc sau khi lãnh đạo phê duyệt để lấy tệp XLSX do nguồn sinh và lưu vào kho kết xuất của mình (`file_key`). Quyền `case.list` trong phạm vi cộng `export.small` hoặc `export.large`; tệp có dữ liệu cá nhân (tên các bên, `includes_personal_data = true`), quản trị hệ thống không tạo được (ràng buộc 9). Tối đa 5000 bản ghi một yêu cầu; vượt trả `400 VALIDATION_FAILED` issue `too_many_rows`. `audit_trail`, `integration_call_log`, `treasury_reconciliation` vẫn trả `503 INTEGRATION_NOT_CONNECTED` sau khi kiểm quyền tới khi `CC-180` chốt kênh dữ liệu; giao diện ẩn nút kết xuất tương ứng. `/market-prices/export` trả `text/csv` (sửa đặc tả ở cùng task). Từ task T4.C3: kết xuất danh sách bản ghi lệch (`A-19`) và bảng ánh xạ địa chỉ (`A-13`) **chưa có** `report_code`; `[CẦN CHỐT]` `CC-235`. Tới khi chốt, giao diện ẩn nút kết xuất của hai màn này. |
| QT-RP8 | Đề xuất của tài liệu (task T4.C3, từ báo cáo T4.7, theo hiện thực T4.1). `GET /admin/reports/case-volume`, `by-case-type`, `article55-pass-rate`, `revenue` nhận `period_from`, `period_to` (bắt buộc theo hiện thực; thiếu thì `400 VALIDATION_FAILED` issue `required`, kỳ mặc định còn `CẦN CHỐT`) và `case_type` (nhiều giá trị cách dấu phẩy; trừ `revenue`, vì khoản thu nhóm theo `fee_type`). `data` lần lượt là `CaseVolumeReport` (`case_count`, `total_value_vnd`, `monthly[]`), `CaseTypeReport` (`items[]`, đếm `rejected` và `returned` riêng), `Article55PassRateReport` (`conditions[]`, đúng bốn điều kiện Điều 55, kiểm bổ sung thứ năm không thuộc báo cáo này), `RevenueReport` (`total_amount_vnd`, `items[]` theo `fee_type` và tháng); `meta` là `ReportMeta`. `GET /admin/data-quality/summary` có `data` là `DataQualitySummary` (số bản ghi lệch còn mở theo `issue_code`, số đang khoá giao dịch, xu hướng theo tháng); ba đường đọc chất lượng dữ liệu đọc từ CDC → dbt → ClickHouse (`fact_sync_error`, `QT-DQ7`) kèm `meta.aggregated_at`; `POST /admin/data-quality/issues/{id}/resolve` vẫn `503` tới khi `CC-234` chốt. |
| QT-RP9 | Đề xuất của tài liệu (theo hướng hiện thực ưu tiên 3; không phải bản chốt của chủ đầu tư). Chi tiết kết xuất `case_list` (nút "Xuất danh sách" của A-02). `filters` là đối tượng JSON cùng khoá lọc của `GET /admin/cases`: `case_code`, `state`, `step_no`, `case_type`, `admin_unit_code`, `officer_id` (UUID hoặc `unassigned`), `sla_breached`, `has_risk_flag`, `submitted_from`, `submitted_to`, `value_min`, `value_max`, `q`, `sort`; mảng truyền dạng mảng JSON hoặc chuỗi cách nhau bằng dấu phẩy như tham số truy vấn. Khoá lạ trả `400 VALIDATION_UNKNOWN_FILTER`; giá trị sai trả `400 VALIDATION_FAILED`; vượt 5000 bản ghi trả `400 VALIDATION_FAILED` issue `too_many_rows`. Tệp XLSX do `transaction-service` sinh qua `CaseExportService.ExportCaseList` (một tệp), `reporting-service` lưu vào kho kết xuất của mình; các cột của tệp: Mã hồ sơ, Hình thức, Trạng thái, Bước, Mã thửa, Phường/xã, Giá khai (đồng), Lệch giá (%), Cờ rủi ro, Cán bộ xử lý, Các bên, Gửi lúc, Hạn bước hiện tại, Quá hạn, Số ngày quá hạn, Phiên bản. `count_only = true` trước khi quyết định phê duyệt không sinh tệp; luồng phê duyệt theo `QT-RP3` không đổi. |

Phản hồi của `GET /api/v1/admin/dashboard` (lược đồ `AdminDashboard`) và `GET /api/v1/admin/reports/by-admin-unit` (lược đồ `AdminUnitReportRow`). Trường lấy theo `AdminDashboard.dc.html`, `Reports.dc.html` và [màn hình](07-man-hinh.md) `A-01`, `A-09`; thêm ở task T1.C2, là đề xuất của tài liệu. Giá trị `null` nghĩa là chưa tính được hoặc chưa chốt định nghĩa: giao diện hiển thị dấu gạch, không hiển thị số 0. Mức thay đổi so với kỳ trước do giao diện tính từ cặp giá trị kỳ này và kỳ trước; API không trả phần trăm thay đổi.

| Trường của `AdminDashboard` | Kiểu | Ý nghĩa |
|---|---|---|
| `case_count`, `previous_case_count` | integer \| null | Số hồ sơ trong kỳ và kỳ liền trước cùng độ dài, đếm theo `submitted_at`. `[CẦN CHỐT]` có tính hồ sơ đã thu hồi, bị từ chối, bị trả lại hay không — Văn phòng Đăng ký đất đai thành phố |
| `awaiting_verification_count` | integer \| null | Nhãn "Chờ xác thực". `[CẦN CHỐT]` tập `case_state` được tính — Văn phòng Đăng ký đất đai thành phố |
| `avg_processing_days` | number \| null, một chữ số thập phân | Nhãn "TB: … ngày". `[CẦN CHỐT]` đo ở bước nào, ngày làm việc hay ngày lịch — Văn phòng Đăng ký đất đai thành phố |
| `user_count`, `new_user_count` | integer \| null | Nhãn "Người dùng" và số mới trong kỳ. `[CẦN CHỐT]` có gồm cán bộ hay không — Sở Nông nghiệp và Môi trường |
| `total_value_vnd`, `previous_total_value_vnd` | integer \| null | Tổng giá trị, số nguyên đồng; giao diện quy đổi sang tỷ đồng. `[CẦN CHỐT]` giá khai hay giá trên hợp đồng đã công chứng |
| `overdue_case_count` | integer \| null | Hồ sơ đang mở vượt thời hạn bước hiện tại |
| `digitization` | `DigitizationTotals` \| null | Dòng "Số hoá đất đai" ở chân màn. Mẫu số `[CẦN CHỐT]` theo D-07 và `CC-39`; tới khi chốt, `total_parcel_count` và `digitized_rate_pct` trả `null` |
| `meta.aggregated_at` | date-time | Mốc tổng hợp (`QT-RP2`), nhãn "Cập nhật: …" |

`GET /api/v1/digitization-coverage` (vùng công khai, lược đồ `DigitizationCoverage`) trả `totals` (số thửa đã số hoá, tổng số thửa, tỷ lệ phần trăm hai chữ số thập phân, số phường và xã triển khai), `by_legacy_province[]` (cùng các chỉ số theo ba địa bàn trước sắp xếp, kèm số phường và số xã) và `by_admin_unit[]` (cùng các chỉ số theo từng phường, xã, kèm chi nhánh Văn phòng Đăng ký đất đai phụ trách, sắp xếp giảm dần theo tỷ lệ). Đây là nguồn của khối "Phạm vi triển khai" và ba chỉ số của khối số liệu trang chủ trên `Main.dc.html`. Số liệu trên artboard (3.218.470 thửa, 55,09%, 64%, 51%, 47%…) là số minh hoạ, không phải dữ liệu nạp sẵn (`P5-17`). `[CẦN CHỐT]` mẫu số của tỷ lệ số hoá theo D-07 và `CC-39`; tới khi chốt, tổng số thửa và tỷ lệ trả `null` ở mọi mức và giao diện hiển thị dấu gạch.

`GET /api/v1/admin/reports/by-admin-unit` nhận `group_by` (`admin_unit` mặc định, `registry_branch`, `legacy_province`), `legacy_province_code`, `registry_branch_id`, `case_type`, `period_from`, `period_to`, phân trang theo trang và `sort` (cho phép `case_count`, `total_value_vnd`; mặc định `-case_count`, dùng cho khối "Top phường/xã"). Mỗi dòng có `admin_unit`, `registry_branch`, `legacy_province_code`, `legacy_province_name`, `ward_count`, `commune_count` (hai trường cuối chỉ khi nhóm theo khu vực đăng ký hoặc địa bàn trước sắp xếp), `case_count`, `total_value_vnd`, `previous_case_count`, `previous_total_value_vnd`. `meta` gồm `PageMeta` cộng `aggregated_at`, `group_by`, `scope_filtered`. `[CẦN CHỐT]` cột "Tăng trưởng" của `Reports.dc.html` tính trên số giao dịch hay trên giá trị — Sở Nông nghiệp và Môi trường.

### 3.13 Nhật ký kiểm toán

| Phương thức | Đường dẫn | Vai trò | Mô tả |
|---|---|---|---|
| GET | `/api/v1/admin/audit-logs` | leader, admin | Nhật ký, phân trang theo con trỏ, lọc theo hành động, người dùng, đối tượng, thời gian. Task T2.C5 (đề xuất, báo cáo T2.13): người dùng lọc bằng `actor_officer_id` và `actor_kind`; đối tượng bằng `target_type`, `target_id` hoặc `target_label` (mã hiển thị, khớp đúng); IP bằng `client_ip` (địa chỉ hoặc dải CIDR, so với IP dạng rõ đã lưu, không qua băm; dòng cảnh báo bảo mật chỉ có băm nên không lọc được). Không tìm theo họ tên người dùng. Người gọi không có `can_view_case_content` nhận `details` đã che theo nhóm ở [bảo mật](09-bao-mat.md) mục 9.5: nguyên với `auth`, `permission_change`, `config_change`, `integration` và dòng `data_access` có `target_type = audit_log`; `{}` với mọi dòng khác (xác nhận ở task T2.C6). |
| GET | `/api/v1/admin/audit-logs/summary` | leader, admin | Số sự kiện hôm nay, đăng nhập thất bại, cảnh báo bất thường, thao tác nhạy cảm. |
| GET | `/api/v1/admin/audit-logs/security-alerts` | leader, admin | Cảnh báo bảo mật: đăng nhập sai liên tiếp, đăng nhập ngoài giờ, kết xuất hàng loạt bất thường. Quyền `security.alert.read`. Danh mục mã ở [bảo mật](09-bao-mat.md) mục 9.5 (danh mục mã cảnh báo). |
| POST | `/api/v1/admin/audit-logs/security-alerts/{id}/acknowledge` | leader, admin | Ghi nhận đã xem, đã xử lý một cảnh báo (`security_alert_review`, bất biến). Không xoá, không ẩn cảnh báo. Thêm ở task T2.C3 ([màn hình](07-man-hinh.md) mục 3, endpoint còn thiếu mục 4), đề xuất. |
| GET | `/api/v1/admin/audit-logs/{id}/proof` | leader, admin; mọi cán bộ với dòng của chính mình | Đường dẫn Merkle và thông tin các lô ghi mốc trên từng lớp sổ cái, để kiểm chứng độc lập. Bản ghi đã nối chuỗi mà chưa vào lô: 200, `anchor_status = pending`, `anchors` rỗng; không thuộc diện ghi mốc: `404 LEDGER_RECORD_NOT_APPLICABLE`. Lô một bản ghi: `leaf_index = 0`, `merkle_proof` rỗng (task T2.C3). Mã quyền (task T2.C8, báo cáo T2.13b, đề xuất; không thêm mã mới): `audit.read` theo phạm vi dữ liệu như `GET /admin/audit-logs`, **hoặc** `audit.read_own` với dòng có `actor_officer_id` là người gọi ([phân quyền](06-phan-quyen.md) mục 2.4). Nhờ vậy cán bộ xác thực đã quyết định một lỗi đồng bộ mở được bằng chứng ghi mốc của quyết định đó (`SyncError.resolution_audit_log_id`, QT-I9). Không có mã nào trong hai mã: `403 PERMISSION_DENIED`. Có mã mà dòng nằm ngoài phạm vi đọc (dòng của người khác ngoài phạm vi, hoặc người chỉ có `audit.read_own` mở dòng của cán bộ khác): `404 NOT_FOUND`, không lộ dòng có tồn tại hay không. Cán bộ xác thực xem bằng chứng quyết định của người khác: `[CẦN CHỐT]` `CC-187`, mặc định không. |
| GET | `/api/v1/admin/anchors` | leader, admin | Các lô ghi mốc và trạng thái xác nhận, lọc được theo lớp sổ cái. |
| GET | `/api/v1/admin/ledger/status` | leader, admin | Lớp sổ cái nào đang là primary và lớp nào đang ghi kép, trạng thái từng lớp, số bản ghi còn chờ ghi mốc. Quyền đọc: `audit.read`. |
| POST | `/api/v1/admin/audit-logs/export` | leader | Kết xuất nhật ký, đi qua luồng phê duyệt kết xuất (`report_code = audit_trail`). Kênh tới `reporting-service` (Mốc 4) chưa có: `[CẦN CHỐT]` `CC-180`; tới khi đó tuyến này chưa mở. |

| Quy tắc | Nội dung |
|---|---|
| QT-AA1 | Đề xuất của tài liệu (task T3.C1, gom "Cần sửa hợp đồng" của T3.3). `actor_label` của `audit_log` và của vỏ sự kiện (`actor.label`) là **nhãn hiển thị**, chụp lúc ghi: cán bộ là `<họ tên> (<tên vai trò thẩm quyền>)` lấy từ `identity-service` (phiên cán bộ đã có họ tên và vai trò); hệ thống là `Hệ thống` hoặc tên tác vụ nền; công dân theo `EV-03` (chưa chốt che hay không). Không ghi dạng kỹ thuật `officer:<uuid>`: định danh đã nằm ở `actor_officer_id`, `actor_citizen_id`. Bên ghi sửa ở `AuditRecorder` của từng service phát `audit.entry_recorded`; dòng đã ghi giữ nguyên (bảng bất biến). Quản trị hệ thống thấy họ tên cán bộ là dữ liệu tài khoản, không phải nội dung hồ sơ (ràng buộc 9 không bị chạm). Tên vai trò lấy qua gRPC `AccessService` (`OfficerRole.role_name`, thêm ở task T3.C2, đề xuất, mã `T3.1b-ROLE-NAME`), không ghép từ mã vai trò. |

`GET /api/v1/admin/audit-logs/summary` nhận tham số `day` (ngày theo giờ `Asia/Ho_Chi_Minh`, mặc định ngày hiện tại) và trả lược đồ `AuditLogSummary`, thêm ở task T1.C2 theo bốn thẻ của `AuditLog.dc.html` (đề xuất của tài liệu): `day`, `event_count` (số bản ghi `audit_log` trong ngày), `failed_login_count` (`category = auth`, `result = failure`), `anomaly_alert_count` (cảnh báo bảo mật phát sinh trong ngày), `sensitive_action_count` (`is_sensitive = true`), `computed_at`. Số liệu tính trong phạm vi dữ liệu của người gọi. Hai điểm `[CẦN CHỐT]`: sau D-08 lần đăng nhập sai của cán bộ xảy ra trên Keycloak, nên chỉ vào `audit_log` nếu sự kiện đăng nhập của Keycloak được chuyển về sàn — cách chuyển chưa chốt (kiến trúc trưởng cùng bộ phận an toàn thông tin); và `anomaly_alert_count` đếm cảnh báo phát sinh trong ngày hay cảnh báo chưa xử lý (cùng người trả lời, `CC-182`). Tới khi chốt, đề xuất của task T2.C5: đếm dòng `security.alert.*` phát sinh trong ngày trong phạm vi cảnh báo người gọi xem được, kể cả đã ghi nhận đã xem. Danh sách hoạt động gần đây của `A-01` lấy từ `GET /api/v1/admin/audit-logs`, không nằm trong phản hồi này.

`GET /api/v1/admin/audit-logs/{id}/proof` phản hồi. Một bản ghi có thể đã được ghi mốc trên **nhiều lớp sổ cái** cùng lúc, nên `anchors` là một mảng, mỗi phần tử một lớp; các phần tử của cùng một lô logic dùng chung `anchor_group_id` và phải có **cùng `merkle_root`**. Nguồn dữ liệu: bảng `anchor_record_link` cùng `blockchain_anchor`:

```json
{
  "data": {
    "audit_log_id": "01932b99-7007-7a0b-8c1d-2e3f40516273",
    "record_type": "case_approval",
    "record_hash": "a3f9c2...8b41",
    "primary_network": "besu",
    "anchor_group_id": "01932b9a-9009-7c2d-8e3f-405162738495",
    "anchors": [
      {
        "id": "01932b9a-8008-7b1c-9d2e-3f4051627384",
        "anchor_group_id": "01932b9a-9009-7c2d-8e3f-405162738495",
        "anchor_mode": "immediate",
        "network": "besu",
        "anchor_role": "primary",
        "merkle_root": "7f3a9c2e...8b41d05f",
        "chain_id": "[CẦN CHỐT: chain ID của mạng Besu cấp thành phố]",
        "tx_hash": "0x7f3a9c2e...8b41d05f",
        "block_number": 1234812,
        "event_count": 1,
        "status": "confirmed",
        "cross_check_status": "not_applicable",
        "confirmed_at": "2026-12-08T14:33:02+07:00",
        "leaf_index": 0,
        "merkle_proof": [],
        "hash_chain_seq": 884213
      },
      {
        "id": "01932b9a-8008-7b1c-9d2e-3f4051627385",
        "anchor_group_id": "01932b9a-9009-7c2d-8e3f-405162738495",
        "anchor_mode": "immediate",
        "network": "local_hash_chain",
        "anchor_role": "archive",
        "merkle_root": "7f3a9c2e...8b41d05f",
        "chain_id": null,
        "tx_hash": null,
        "block_number": null,
        "event_count": 1,
        "status": "confirmed",
        "cross_check_status": "not_applicable",
        "confirmed_at": "2026-12-08T14:33:00+07:00",
        "leaf_index": 0,
        "merkle_proof": [],
        "hash_chain_seq": 884213
      }
    ],
    "verification_hint": "So khớp record_hash với merkle_root qua merkle_proof, rồi đối chiếu merkle_root trên lớp sổ cái tương ứng: với besu và ndachain đối chiếu tx_hash qua JSON-RPC của mạng có chain_id tương ứng; với local_hash_chain đối chiếu mắt chuỗi tại hash_chain_seq trong transaction_hash_chain."
  }
}
```

| Quy tắc | Nội dung |
|---|---|
| QT-AP1 | `chain_id`, `tx_hash` và `block_number` là `null` với `network = 'local_hash_chain'`: chuỗi băm nội bộ không có chain ID và không có khối. Ràng buộc `chk_anchor_local_no_block` ở cơ sở dữ liệu thực thi điều này, nên đây không phải một quy ước của tầng API mà là một bất biến của dữ liệu. |
| QT-AP2 | `cross_check_status` chỉ khác `not_applicable` với bản ghi `anchor_role = 'secondary'`: chỉ lớp ghi kép mới có gì để đối chiếu với lớp primary. Ràng buộc `chk_anchor_cross_check` thực thi điều này. |
| QT-AP3 | `merkle_proof` là mảng rỗng với `anchor_mode = 'immediate'` (lô một bản ghi, `merkle_root` chính là mã băm của bản ghi). Mảng rỗng **không** có nghĩa là thiếu bằng chứng; giao diện không được hiển thị như lỗi. |
| QT-AP4 | `tx_hash` chỉ duy nhất **trong phạm vi một lớp**, nên mọi tra cứu theo `tx_hash` phải kèm `network`. Khoá duy nhất ở cơ sở dữ liệu gồm cả hai cột. |
| QT-AP5 | **Cơ chế đồng thuận và số validator không trả ở đây.** Chúng là thuộc tính của một **lớp**, không của một lô, nên đọc ở `GET /api/v1/admin/ledger/status`. Không đặc tả trùng. |
| QT-AP6 | Đề xuất của tài liệu (task T2.C6, báo cáo T2.10c). **Dạng chờ, chưa vào lô** của `AnchorRef`: bản ghi đã gửi ghi mốc mà chưa thuộc lô nào trên lớp primary. `status = pending` (bắt buộc có); `id`, `anchor_group_id`, `merkle_root`, `chain_id`, `tx_hash`, `block_number`, `event_count`, `cross_checked_at`, `cross_check_note`, `submitted_at`, `confirmed_at`, `retry_count`, `last_error` là `null` hoặc vắng mặt; `network`, `anchor_role`, `cross_check_status` **vắng mặt** (ba trường không nhận `null`, và chưa có lô thì chưa có lớp nào để nêu); `anchor_mode` chỉ có khi bên trả biết chắc chế độ đã gửi (ví dụ `immediate` của quyết định trên hồ sơ), không đoán. Lược đồ chặn mã giả: `id` là `null` hoặc vắng mặt thì `merkle_root`, `chain_id`, `tx_hash`, `block_number` phải `null` hoặc vắng mặt. Có `id` thì đủ `anchor_group_id`, `anchor_mode`, `network`, `anchor_role`, `status`, `cross_check_status`. Nơi nhúng `AnchorRef` có trường trạng thái riêng (`AuditLogEntry.anchor` cùng `anchor_status` của `blockchain-service`, mục 3.13) thì trả `anchor = null` cộng `anchor_status = pending` thay cho dạng chờ; nơi không có trường trạng thái riêng (`SyncError.anchor`, `OfficerCaseDetail.blockchain_anchor` của `transaction-service`, `PeriodicReport.anchor`) trả dạng chờ. Cả hai cách đều hiển thị "đang chờ ghi mốc", **không bao giờ** mã giả. |
| QT-AP7 | Đề xuất của tài liệu (task T3.C4, từ báo cáo V3 ghi nhận G-09). `AnchorRef` chỉ có **hai dạng**. Dạng lô: có `id`, đủ `anchor_group_id`, `anchor_mode`, `network`, `anchor_role`, `status`, `cross_check_status`; `status = confirmed` thì có thêm `merkle_root` (với `besu`, `ndachain` thêm `chain_id`, `tx_hash`, `block_number` của lô). Dạng chờ (`QT-AP6`): không có `id`, `status` **chỉ** nhận `pending` (lược đồ chặn `status` khác khi vắng `id`). **Không có dạng "biết trạng thái, không biết lô"**: bên nhúng chỉ giữ trạng thái (ví dụ `transaction-service` ghi nhận `confirmed` từ sự kiện mà không giữ chi tiết lô) phải đọc lô của lớp primary qua gRPC `AnchorService.GetRecordAnchorStatus` hoặc `BatchGetRecordAnchorStatus` (trường `anchors`, `anchor_role = primary`) rồi trả dạng lô; đọc lỗi hoặc quá hạn thì trả dạng chờ. Hiện thực T2.6 của `GET /admin/cases/{id}` trả `{"status":"confirmed","anchor_mode":"immediate","confirmed_at":…}` không có `id`: sai hợp đồng, phải đổi theo quy tắc này để artboard `A-03` hiện được mốc đã xác nhận. Giao diện giữ cách đang làm: chỉ hiện mã khi `status = confirmed` và có `merkle_root` hoặc `tx_hash`. |

`GET /api/v1/admin/anchors` nhận thêm tham số lọc `network` nhận một trong ba giá trị `local_hash_chain`, `besu`, `ndachain`; không truyền thì trả mọi lớp. `meta` của phản hồi chứa `primary_network` và số bản ghi chờ của từng lớp.

`GET /api/v1/admin/ledger/status` phản hồi:

```json
{
  "data": {
    "primary_network": "besu",
    "secondary_network": null,
    "phase_label": "Phase 2b",
    "layers": [
      { "network": "local_hash_chain", "role": "archive", "status": "healthy",
        "consensus": null, "validator_count": null, "chain_id": null,
        "last_anchored_at": "2026-12-08T14:33:00+07:00", "pending_count": 0, "oldest_pending_at": null },
      { "network": "besu", "role": "primary", "status": "healthy",
        "consensus": "IBFT 2.0", "validator_count": 4,
        "chain_id": "[CẦN CHỐT: chain ID của mạng Besu cấp thành phố]",
        "last_anchored_at": "2026-12-08T14:33:02+07:00", "pending_count": 3,
        "oldest_pending_at": "2026-12-08T14:28:40+07:00" },
      { "network": "ndachain", "role": null, "status": "not_connected",
        "consensus": null, "validator_count": null, "chain_id": null,
        "last_anchored_at": null, "pending_count": 0, "oldest_pending_at": null }
    ]
  }
}
```

| Quy tắc | Nội dung |
|---|---|
| QT-AL1 | `role` lấy đúng enum `anchor_role` của `../db/blockchain/migrations/`, **ba giá trị**: `primary`, `secondary`, `archive`. Đúng **một** lớp có `role = 'primary'` ở mọi thời điểm. Phản hồi có hai lớp `primary` là lỗi dữ liệu, không phải một trạng thái hợp lệ. Không có giá trị nào nghĩa là "đã tắt": `archive` vẫn ghi, chỉ thôi làm căn cứ đối chiếu. |
| QT-AL2 | Lớp chưa có vai trò nào trong pha hiện tại trả `role = null` kèm `status = 'not_connected'` — hiện là `ndachain` cho tới Phase 3+. Không bao giờ trả `pending_count` khác 0 cho một lớp như vậy. `null` ở đây **không** là một giá trị enum mới; nó nghĩa là lớp chưa tham gia lô nào. |
| QT-AL3 | `status` lấy đúng enum `integration_status`, **bốn giá trị**: `healthy`, `degraded`, `down`, `not_connected`. Không có giá trị `failing`. |
| QT-AL4 | `secondary_network` là `null` khi khoá cấu hình `ledger_secondary_network` bằng `none`, tức pha hiện tại không ghi kép. Ở Phase 2a khoá này đặt `besu`. |
| QT-AL5 | `consensus` và `validator_count` là thuộc tính của **lớp**: `IBFT 2.0` và `4` với `besu`; `null` với `local_hash_chain` và với lớp chưa kết nối. Suy ra từ cấu hình mạng, **không** lưu thành cột trên `blockchain_anchor`, và **không** trả trong `AnchorRef` (mục trên, `QT-AP5`). |
| QT-AL6 | Không có endpoint nào tắt việc ghi mốc. Xem mục 3.15 quy tắc `QT-S2`. |
| QT-AL7 | Đề xuất của tài liệu (task T5.4). `validators_online` là số validator đang ký khối, đọc qua hiện thực của lớp (Adapter), `null` với `local_hash_chain`, với lớp chưa kết nối và khi không đọc được; **không** suy từ `validator_count`. Với `besu`: nguồn và cách đếm theo quy tắc `besu_validators_online` ở [tích hợp](05-tich-hop.md) mục 5.19 (`[CẦN CHỐT]` `CC-216`); mạng đứng thì `null` kèm `status = down`. Hiện thực task T5.5 (ghi lại ở task T5.C1): đọc `ibft_getValidatorsByBlockNumber`, `ibft_getSignerMetrics` qua RPC vận hành của boot node `GDDD_BESU_OPS_RPC_URL` (namespace IBFT, chỉ mạng riêng, chỉ đọc); một validator tính là trực tuyến khi đã đề xuất ít nhất một khối trong `2 × số validator` khối gần nhất; khối mới nhất cũ hơn `3 × GDDD_BESU_BLOCK_PERIOD` thì `null` và `status = down`. `GDDD_BESU_OPS_RPC_URL` rỗng hoặc gọi lỗi thì `null` (không suy từ `validator_count`). `GDDD_BESU_BLOCK_PERIOD` phải bằng chu kỳ khối của genesis (`blockperiodseconds`), `[CẦN CHỐT]` `CC-216`. |
| QT-AL8 | Đề xuất của tài liệu (task T4.C2, từ báo cáo T4.5). gRPC `AnchorService.GetLedgerStatus` của `blockchain-service` trả đúng các trường của `LedgerStatus` (cùng nguồn, cùng quy tắc `QT-AL1`–`QT-AL7`), cho `transaction-service` kiểm điều kiện cutover `QT-S2a`, `QT-S2c`. Trường vắng ở proto ứng với `null` ở REST. Lời gọi nội bộ, không kiểm mã quyền cán bộ. |

Không có endpoint nào sửa hoặc xoá `audit_log`. Trigger cơ sở dữ liệu chặn `UPDATE` và `DELETE`; tài khoản ứng dụng chỉ có quyền `INSERT` và `SELECT`.

### 3.13a Sổ cái ba lớp: cái gì API phải biểu diễn được

Mục này giải thích enum `network` xuất hiện ở mục 3.13, mục 3.15 và mục 3.16, để người viết client không hiểu sai. Kiến trúc sổ cái đầy đủ nằm ở [kiến trúc](02-kien-truc.md) và [bảo mật](09-bao-mat.md); lộ trình triển khai ở [kế hoạch](11-ke-hoach.md).

Hệ thống có **ba lớp sổ cái theo một lộ trình**, không phải ba phương án thay thế nhau:

| Giá trị `network` | Lớp | Vai trò theo lộ trình |
|---|---|---|
| `local_hash_chain` | Chuỗi băm nội bộ trong PostgreSQL: bảng `transaction_hash_chain`, mỗi bản ghi chứa mã băm của bản ghi trước, kèm WAL và tác vụ định kỳ kiểm toàn vẹn. Mỗi mắt chuỗi có chữ ký PKI và dấu thời gian TSA; khi TSA không phản hồi, mắt chuỗi được ghi **không** kèm dấu riêng và thời điểm của nó được chứng nhận bằng dấu TSA mức lô trên `merkle_root` chứa nó, đóng khi TSA trở lại (đề xuất, task T2.C11, [tích hợp](05-tich-hop.md) mục 5.17, `CC-193`) | `primary` ở Phase 1 và Phase 2a; `archive` từ Phase 2b, **vẫn ghi**, không bỏ |
| `besu` | Mạng **Hyperledger Besu riêng cấp thành phố**: 4 validator cộng 1 boot node, đồng thuận **IBFT 2.0**, smart contract Solidity, JSON-RPC chuẩn Ethereum | Testnet ở Phase 1; `secondary` ở Phase 2a (dual-write); `primary` từ Phase 2b; `archive` từ Phase 3+ |
| `ndachain` | NDAChain, sổ cái quốc gia | **Đích đến ở Phase 3+**: `primary` từ Phase 3+. Chưa có đầu nối, chưa có vai trò nào |

Hệ quả bắt buộc với đặc tả API:

| Quy tắc | Nội dung |
|---|---|
| QT-LG1 | Mọi chỗ nói "ghi mốc" trong chương này nghĩa là **ghi lên lớp sổ cái đang là primary của pha hiện tại**, không mặc định là NDAChain và không mặc định là Besu. Client không được viết cứng một giá trị `network`. |
| QT-LG2 | `blockchain-service` nằm sau pattern **Adapter/Strategy**: một interface ghi mốc và xác minh, ba implementation ứng với ba giá trị `network`. Đổi lớp primary là đổi cấu hình, không đổi hợp đồng API. Vì vậy không có endpoint nào mang tên lớp sổ cái trong đường dẫn: không có `/admin/besu/**`, không có `/admin/ndachain/**`. |
| QT-LG3 | Enum là `anchor_network` với đúng ba giá trị `local_hash_chain`, `besu`, `ndachain`, lấy từ `../db/blockchain/migrations/` và [mô hình dữ liệu](03-mo-hinh-du-lieu.md) mục 10.2. Giá trị mặc định của cột `blockchain_anchor.network` là `local_hash_chain` vì đó là lớp primary của pha hiện tại. Thêm giá trị thứ tư phải sửa hai tệp đó trước. |
| QT-LG4 | Ở Phase 2a hệ thống **dual-write**: một hành động nghiệp vụ sinh **hai** bản ghi `blockchain_anchor` cùng `anchor_group_id` và cùng `merkle_root`, khác `network` và khác `anchor_role` — `local_hash_chain` là `primary`, `besu` là `secondary`. Đối chiếu hai lớp bằng `cross_check_status`; `mismatched` là **lỗi phải dừng cutover**, không phải sai số chấp nhận được. Client phải xử lý được mảng `anchors` nhiều phần tử, kể cả ở Phase 1 khi mảng chỉ có một phần tử. |
| QT-LG4a | **Cutover ở Phase 2b không sửa lược đồ.** Nó chỉ đổi `anchor_role` của các bản ghi mới và đổi hai khoá cấu hình `ledger_primary_network`, `ledger_secondary_network`. Bản ghi cũ giữ nguyên `anchor_role` của thời điểm ghi: đó là dữ liệu lịch sử, không được cập nhật lại. |
| QT-LG4b | Loại bản ghi bắt buộc ghi mốc là enum `ledger_record_type`, **danh sách đóng mười ba giá trị**: `case_approval`, `case_rejection`, `case_step_change`, `legal_data_change`, `restriction_add`, `restriction_remove`, `sync_error_resolution`, `retention_destruction`, `periodic_report_finalize`, `privacy_request_decision` (thêm ở task T4.C0, đề xuất của tài liệu: quyết định trả lời hoặc từ chối yêu cầu của chủ thể dữ liệu, `QT-PR12`), `retention_legal_hold` (thêm ở task T4.C1, đề xuất của tài liệu: đặt hoặc gỡ cờ giữ lại vì lý do pháp lý, `QT-RT9`), `setting_change`, `complaint_response` (thêm ở task T4.C2, đề xuất của tài liệu, `CC-233`: quyết định về cấu hình, `QT-S9`; văn bản trả lời cuối cùng của khiếu nại, `QT-K8`). Tập bắt buộc ghi mốc **tức thời** (năm loại `case_approval`, `case_rejection`, `legal_data_change`, `restriction_add`, `privacy_request_decision`; loại cuối thêm ở task T4.C1, đề xuất) ở [bảo mật](09-bao-mat.md) mục 9.6. Không có cấu hình nào tắt được việc ghi mốc mười ba loại này, trên bất kỳ lớp nào. |
| QT-LG5 | Hành động nghiệp vụ **không chờ** ghi mốc thành công. Lớp primary gián đoạn thì bản ghi ở `status = 'pending'` và vào hàng đợi bền có thử lại; không chặn duyệt, từ chối hay sửa dữ liệu pháp lý. Đổi lại, giao diện không bao giờ được hiển thị "đã ghi mốc" khi hàng đợi còn bản ghi chờ (`AC-054`). |
| QT-LG6 | Mã băm ghi lên sổ cái là mã băm của bản ghi, **không bao giờ là nội dung hồ sơ**. Không có dữ liệu cá nhân, không có giá, không có giấy tờ nào đi lên chuỗi khối. Quy tắc này không đổi theo lớp. |

`[CẦN CHỐT]` Giao diện kỹ thuật phía NDAChain (cách xác thực, cách lấy `tx_hash` và `block_number`, hạn mức giao dịch mỗi ngày) vẫn chưa có; vì vậy lớp `ndachain` chỉ có mặt trong enum `anchor_network` và trong phản hồi `GET /admin/ledger/status` ở `role = null`, `status = 'not_connected'`, chưa có luồng ghi. Ai trả lời: đơn vị quản lý NDAChain, qua Sở Nông nghiệp và Môi trường.

`[CẦN CHỐT]` Bốn cơ quan vận hành validator theo bộ máy hành chính hiện tại (sau sắp xếp từ 01/7/2025). Số validator là 4 và đồng thuận là IBFT 2.0 đã chốt, nhưng danh sách cơ quan trong tài liệu kiến trúc gốc viết theo tên trước sắp xếp. Ai trả lời: UBND thành phố Cần Thơ, trên cơ sở đề nghị của Sở Nông nghiệp và Môi trường. Trường `validator_count` trả 4 theo cấu hình đã chốt; danh sách cơ quan **không** nằm trong phản hồi API nào.

### 3.13b Sổ cái minh bạch — vùng công khai

**Đề xuất của tài liệu** (thiết kế Sổ cái minh bạch, 2026-12-18; chủ dự án đã đồng ý mở lại giới hạn cấm công khai `tx_hash` và số khối ở cổng công dân). Hai đường dẫn công khai dưới đây phục vụ màn [C-23](07-man-hinh.md) và chỉ trả bằng chứng kỹ thuật đã lọc của các lô **đã xác nhận trên mạng Besu**; không cần đăng nhập, không có mã quyền, chỉ GET.

| Phương thức | Đường dẫn | Vai trò | Mô tả |
|---|---|---|---|
| GET | `/api/v1/ledger/anchors` | guest | Danh sách lô đã xác nhận trên sổ cái Besu, mới nhất trước theo `block_number` giảm dần rồi `confirmed_at` giảm dần. Tham số: `page` (mặc định 1), `page_size` (1 đến 50, mặc định 20), `block_number` (số nguyên ≥ 0, lọc chính xác, tuỳ chọn), `tx_hash` (`^0x[0-9a-fA-F]{64}$`, lọc chính xác, tuỳ chọn). Trả `data` là mảng `PublicLedgerAnchor` và `meta` là `PublicLedgerPageMeta`. Tham số lạ hay không hợp lệ trả `400 VALIDATION_FAILED`. |
| GET | `/api/v1/ledger/anchors/{tx_hash}` | guest | Một lô đã xác nhận trên Besu theo `tx_hash`; trả `{"data": PublicLedgerAnchor}`. `tx_hash` sai định dạng trả `400 VALIDATION_FAILED`; đúng định dạng mà không có lô Besu đã xác nhận tương ứng trả `404 NOT_FOUND`. |

Nguồn dữ liệu là bảng `blockchain_anchor`, chỉ đọc và chỉ lấy dòng `network = 'besu' AND status = 'confirmed'`; không gọi Besu đồng bộ trên mỗi yêu cầu công khai. Không bao giờ trả lô `pending`, `submitted` hay `failed`.

Lược đồ đóng `PublicLedgerAnchor` gồm đúng bảy trường, tất cả bắt buộc (`additionalProperties: false`):

| Trường | Kiểu | Nội dung công khai |
|---|---|---|
| `network` | string, hằng `besu` | Luôn là `besu`: API chỉ công bố lớp sổ cái Besu. |
| `block_number` | integer | Số khối Besu chứa giao dịch ghi mốc. |
| `tx_hash` | string | Mã giao dịch trên mạng Besu, hex có tiền tố `0x`. |
| `merkle_root` | string | Gốc Merkle của lô, `^0x[0-9a-f]{64}$` (chữ thường, 64 chữ số hex). |
| `event_count` | integer | Số bản ghi trong lô. |
| `chain_id` | string | Chain ID của mạng Besu, dạng chuỗi. |
| `confirmed_at` | string, date-time | Thời điểm lô được xác nhận, ISO 8601 kèm múi giờ. |

**Cấm tuyệt đối** trong phản hồi của cả hai đường dẫn, dưới mọi tên và mọi mức lồng: `id`, `anchor_group_id`, `anchor_mode`, `anchor_role`, `record_hash`, người thực hiện, target hay mã hồ sơ, nội dung hồ sơ, PII. Cổng công dân được xem sổ cái công khai đã lọc (C-23) với bộ trường ở trên; vẫn cấm nội dung hồ sơ/PII/người thực hiện. Không có trường `merkle_proof`, `cross_check_*`, `last_error` hay thông tin nội bộ nào khác.

Quy tắc lỗi: `400 VALIDATION_FAILED` cho tham số lạ, `page` hay `page_size` ngoài giới hạn, `block_number` âm, `tx_hash` sai định dạng; `404 NOT_FOUND` cho `tx_hash` đúng định dạng nhưng không có lô Besu đã xác nhận; `429 RATE_LIMITED` theo nhóm `public-ledger` (60 yêu cầu mỗi phút cho mỗi IP, mục 1.7). Hai đường dẫn nằm trên cụm gateway công khai, điều tuyến `/api/v1/ledger/*` tới `blockchain-service`, chỉ cho GET (mục 1.9).

### 3.14 Tích hợp

| Phương thức | Đường dẫn | Vai trò | Mô tả |
|---|---|---|---|
| GET | `/api/v1/admin/integrations` | admin, leader | Trạng thái 8 đầu nối: độ trễ, đồng bộ cuối, số lỗi chờ. |
| GET | `/api/v1/admin/integrations/{code}` | admin, leader | Chi tiết một đầu nối, lịch đồng bộ, ghi chú rủi ro. |
| PATCH | `/api/v1/admin/integrations/{code}` | admin | Sửa lịch đồng bộ, ngưỡng cảnh báo độ trễ. |
| POST | `/api/v1/admin/sync-jobs` | admin, leader | Chạy đồng bộ thủ công. Idempotency bắt buộc. |
| GET | `/api/v1/admin/sync-jobs` | admin, leader | Lịch sử phiên đồng bộ, toàn thành phố. Quyền `integration.log.read` (đề xuất của tài liệu, task T2.C3; khớp hai vai trò của cột này). Không lọc theo phường, xã (task T2.C6, `CC-184`): `sync_job` là phiên kỹ thuật, không chứa hồ sơ nghiệp vụ hay dữ liệu cá nhân ([mô hình dữ liệu](03-mo-hinh-du-lieu.md) mục 10.4). |
| GET | `/api/v1/admin/sync-errors` | verif, leader | Hàng đợi lỗi đồng bộ, gom theo mã lỗi. Mã quyền `parcel.sync.resolve`, lọc theo phạm vi phường xã (`RLS-07`). |
| GET | `/api/v1/admin/sync-errors/{id}` | verif, leader | Chi tiết một bản ghi lỗi: giá trị theo sàn và theo hệ thống ngoài. Mã quyền `parcel.sync.resolve`. |
| POST | `/api/v1/admin/sync-errors/{id}/resolve` | verif, leader | Quyết định cách xử lý lệch dữ liệu. |

Từ task T2.C2 (đề xuất của tài liệu, thống nhất với [phân quyền](06-phan-quyen.md) mục 2.2): `admin` (`system_admin`) không đọc hàng đợi lỗi đồng bộ vì bản ghi chứa tên chủ sử dụng theo sàn và theo iLIS (ràng buộc 9); trước đây bảng ghi vai trò `admin` cho hai đường `GET`. Đọc và xử lý dùng chung mã quyền `parcel.sync.resolve`; chưa tách mã đọc riêng vì mục 2.2 không có vai trò nào chỉ đọc mà không xử lý.

`POST /api/v1/admin/sync-jobs` nhận `{ "endpoint_code": "ilis", "job_type": "ilis_delta" }` (đề xuất theo hiện thực T2.10, `CẦN CHỐT: T2.10-SYNC-JOB-BODY`), header `Idempotency-Key` bắt buộc, trả phiên đồng bộ (`SyncJob`, các cột của `sync_job`).

Nhật ký từng lần gọi kết nối và việc bật ghi tạm nội dung thông điệp nằm ở mục 3.18. Góc nhìn theo thửa đất và mức ảnh hưởng nghiệp vụ của cùng dữ liệu lệch nằm ở mục 3.23.

`GET /api/v1/admin/integrations` phản hồi:

```json
{
  "data": [
    { "code": "ilis", "name": "VNPT iLIS", "owner_agency": "Văn phòng Đăng ký đất đai TP Cần Thơ",
      "purpose": "Hệ thống đăng ký đất đai", "status": "healthy",
      "avg_latency_ms": 280, "latency_warning_ms": 1000,
      "last_sync_at": "2026-12-08T14:00:00+07:00", "pending_error_count": 23,
      "sync_mode": "scheduled", "sync_schedule_cron": "0 2 * * *", "circuit_state": "closed" },
    { "code": "court", "name": "Toà án nhân dân", "owner_agency": "Toà án nhân dân TP Cần Thơ",
      "purpose": "Văn bản ngăn chặn, bản án", "status": "not_connected",
      "avg_latency_ms": null, "last_sync_at": null, "pending_error_count": 0,
      "sync_mode": "manual_entry",
      "risk_note": "Chưa liên thông, đang nhập tay. Rủi ro lớn nhất: quyết định có thể đến sau khi hồ sơ đã sang bước công chứng." }
  ],
  "meta": { "active_connectors": 6, "total_connectors": 8,
            "pending_errors": 23, "calls_24h": 184206, "success_rate_24h": 99.82,
            "avg_latency_ms": 340 }
}
```

#### `POST /api/v1/admin/sync-errors/{id}/resolve`

Vai trò: `verif`, `leader`.

```json
{
  "resolution_action": "confirm_external",
  "resolution_note": "Đã đối chiếu hồ sơ gốc: tên chủ sử dụng đổi do thừa kế, hồ sơ địa chính trên iLIS đúng. Cập nhật bản sao theo iLIS và mở lại giao dịch thửa đất.",
  "unlock_parcel": true
}
```

| Quy tắc | Nội dung |
|---|---|
| QT-I1 | Hệ thống **không tự ghi đè dữ liệu gốc**; cán bộ địa chính quyết định cách xử lý. |
| QT-I2 | `confirm_external` cập nhật bản sao của sàn theo hệ thống ngoài. `confirm_platform` giữ dữ liệu sàn và sinh văn bản đề nghị sửa ở nguồn; **không** ghi về iLIS. |
| QT-I3 | Với `e_addr_unresolved`, `resolution_action = 'select_admin_unit'` và phải kèm `admin_unit_code` chọn trong danh sách ứng viên từ `admin_unit_mapping`. |
| QT-I4 | `unlock_parcel = true` đặt lại `land_parcel.trade_status` về `tradable` khi không còn lỗi mở và không còn văn bản ngăn chặn đang hiệu lực. |
| QT-I5 | Mọi quyết định xử lý lỗi ghi `audit_log` kèm người quyết định. |
| QT-I6 | Đề xuất của tài liệu (task T2.C2): `integration-gateway` không sửa bảng của `land-parcel-service`; sau khi ghi quyết định nó phát `sync.error_resolved` (mục 4.2) trong cùng giao dịch, `land-parcel-service` thực hiện QT-I2, QT-I3, QT-I4 trên bản sao thửa đất. |
| QT-I7 | Đề xuất của tài liệu (task T2.C3, báo cáo T2.11), dựng từ "Hành động cán bộ được phép" của [tích hợp](05-tich-hop.md) mục 5.9 từng mã lỗi. `resolution_action` hợp lệ theo `error_code`, sai tổ hợp trả `400 VALIDATION_FAILED`: `e_mismatch_owner` nhận `confirm_external` (cùng một người, bản sao theo iLIS) và `confirm_platform` (người khác, giữ khoá, đề nghị làm thủ tục ở nguồn); `e_area_diff` nhận `confirm_external` (chấp nhận giá trị trên Giấy chứng nhận) và `confirm_platform` (cần đo đạc, chỉnh lý ở nguồn); `e_addr_unresolved` chỉ nhận `select_admin_unit` (QT-I3); `e_treasury_ref` chưa nhận hành động nào ở đường dẫn này, gán thủ công đi qua `POST /api/v1/admin/reconciliations/{id}/resolve` (trường đích khoản thu và hồ sơ: `[CẦN CHỐT]` `CC-175`); `e_cert_not_found` và `e_other` nhận `confirm_external`, `confirm_platform`, `no_action` (tạm theo đề xuất, `CC-175`). Yêu cầu công dân bổ sung và chuyển cán bộ khác không phải `resolution_action`: lỗi giữ `open` hoặc `investigating`. |
| QT-I8 | `no_action` nghĩa là lỗi không cần sửa ở đâu (đợt đồng bộ sau đã khớp, hoặc lệch nằm trong sai số cán bộ ghi nhận); bản ghi chuyển `ignored`, vẫn bắt buộc `resolution_note` (`chk_seq_resolution`), vẫn ghi `audit_log` (QT-I5). Mọi hành động khác chuyển `resolved`. Không có `no_action` cho `e_addr_unresolved`: thửa chưa có phường, xã hiện hành thì không đóng được lỗi. Đề xuất của tài liệu, task T2.C3. |
| QT-I9 | Đề xuất của tài liệu (task T2.C6, báo cáo T2.10c). Khoá ghi mốc của quyết định là **id dòng nhật ký quyết định**, không phải id bản ghi lỗi: `ledger_record.record_id` của `audit.entry_recorded` (loại `sync_error_resolution`, `source_table = sync_error_queue`) bằng chính `aggregate_id` của sự kiện đó, và `integration-gateway` ghi cùng giá trị vào `sync_error_queue.resolution_audit_log_id` trong cùng câu lệnh ghi phán quyết ([bảo mật](09-bao-mat.md) mục 9.6 "Khoá ghi mốc"). Áp cho mọi bản ghi lỗi, kể cả bản ghi có `reconcile_request_id`. `SyncError.resolution_audit_log_id` trả giá trị này (null khi chưa có quyết định); giao diện dùng nó mở `GET /api/v1/admin/audit-logs/{id}/proof`. `SyncError.anchor` tra `AnchorService.BatchGetRecordAnchorStatus` theo khoá này: `null` khi chưa có quyết định hoặc không đọc được trạng thái (hạn đọc `CC-185`), dạng chờ của `AnchorRef` (QT-AP6) khi đã có quyết định mà chưa vào lô. Có quyết định mà `anchor` là `null` thì giao diện hiện "chưa đọc được trạng thái ghi mốc", không hiện "đã ghi mốc" và không sinh mã. |
| QT-I10 | Đề xuất của tài liệu (task T2.C7, báo cáo T2.10d), `[CẦN CHỐT]` `CC-186`. Lệch tái phát sau khi bản ghi lỗi đã `resolved` hoặc `ignored`: mỗi đối tượng có nhiều nhất một bản ghi mở (`uq_sync_error_target` là chỉ mục duy nhất một phần trên `open`, `investigating`, `land_parcel` V011). Lệch tái phát mở bản ghi mới `open`, phát sync.error_queued và thửa bị khoá lại, **trừ khi** quyết định đóng gần nhất của cùng đối tượng là `confirm_platform` hoặc trạng thái `ignored` và `platform_value`, `external_value` không đổi: khi đó chỉ tăng `occurrence_count`, cập nhật `last_seen_at` và tăng `version` của bản ghi đã đóng (task T2.C8), không sửa phán quyết, không phát sự kiện. Phép tra quyết định đóng gần nhất bỏ qua bản ghi có `reconcile_request_id` (task T2.C8). Quy tắc đầy đủ ở [mô hình dữ liệu](03-mo-hinh-du-lieu.md) mục 10.5 "Lệch tái phát". Không tự hoà giải trong mọi nhánh (QT-I1). `GET /admin/sync-errors` trả mọi bản ghi, cả bản ghi đã đóng của cùng đối tượng; giao diện nhóm theo đối tượng nếu cần. |
| QT-I11 | Đề xuất của tài liệu (task T2.C8, báo cáo T2.15). `SyncError.reconcile_request_id` trả `sync_error_queue.reconcile_request_id` (`land_parcel` V009): khác `null` thì bản ghi là yêu cầu đối chiếu của công dân (QT-P5), `platform_value` là nội dung công dân khai và giao diện A-11 ghi nhãn "Công dân khai"; `null` với bản ghi do đồng bộ phát hiện. Không thêm `requested_by_citizen_id`, `request_payload_sha256` vào `SyncError`: danh tính công dân là dữ liệu cá nhân, chỉ thêm khi có nhu cầu nghiệp vụ nêu rõ. Thêm trường là thay đổi tương thích ngược (trường tuỳ chọn mới). |

### 3.15 Cấu hình

| Phương thức | Đường dẫn | Vai trò | Mô tả |
|---|---|---|---|
| GET | `/api/v1/admin/settings` | admin | Toàn bộ cấu hình, nhóm theo `group_code`. |
| GET | `/api/v1/admin/settings/{key}` | admin | Một khoá cấu hình kèm giới hạn giá trị. |
| PUT | `/api/v1/admin/settings/{key}` | admin | Cập nhật. Khoá có `requires_leader_approval` cần phê duyệt. |
| GET | `/api/v1/admin/settings/history` | admin, leader | Lịch sử thay đổi cấu hình. Lọc `setting_key` (task T4.C2). |
| POST | `/api/v1/admin/settings/{key}/approve` | leader | Phê duyệt đề nghị thay đổi đang chờ (`QT-S6`–`QT-S9`). Thêm ở task T4.C2, đề xuất. |
| POST | `/api/v1/admin/settings/{key}/reject` | leader | Từ chối đề nghị thay đổi đang chờ, bắt buộc lý do. Thêm ở task T4.C2, đề xuất. |
| GET | `/api/v1/admin/admin-units` | admin, recv, verif, leader | Danh mục 103 phường, xã đang hiệu lực (chỉ `ward`, `commune`). Đây là đường cổng quản trị dùng để hiện tên phường, xã: cụm gateway quản trị không chuyển `/api/v1/admin-units` công khai (trả `404`, ghi nhận G-ADMIN-UNITS của báo cáo V2 lần 5). Phân trang theo quy ước chung, `page_size` tối đa 100 nên đủ 103 đơn vị cần hai trang. Phần tử `AdminUnitAdmin` có các trường chung với `AdminUnitRef` công khai (`code`, `name`, `level`, `legacy_province_code`) cộng trường phiên bản; lược đồ khai ở task T3.C0, đề xuất của tài liệu, khớp dữ liệu service đang trả. |
| GET | `/api/v1/admin/admin-units/versions` | admin | Danh mục theo phiên bản, kể cả đơn vị đã hết hiệu lực. Chưa có endpoint tạo phiên bản mới của danh mục: bản triển khai đang nạp bằng lệnh nhập của `land-parcel-service` (task T1.6), xem `CC-133`. |
| GET | `/api/v1/admin/registry-branches` | admin, leader | 28 chi nhánh và địa bàn phụ trách. |
| GET | `/api/v1/admin/reject-reasons` | admin, verif | Mẫu lý do từ chối kèm căn cứ pháp lý. |
| PUT | `/api/v1/admin/reject-reasons/{code}` | admin | Cập nhật mẫu lý do. Căn cứ pháp lý không được để rỗng. |
| GET | `/api/v1/admin/document-types` | admin, verif | Danh mục loại giấy tờ. |
| GET | `/api/v1/admin/users` | admin | Danh sách tài khoản cán bộ. Không trả công dân (sửa ở task T2.C2: quản trị hệ thống không xem dữ liệu nhân thân công dân, ràng buộc 9). Mỗi phần tử có `last_access_review_at` (`officer.last_access_review_at`, ngày, `null` khi chưa rà soát lần nào; task T2.C8, báo cáo T2.13b, đề xuất). Tài khoản đã rà soát trong một đợt đang mở khi `last_access_review_at` không trước ngày của `AccessReview.opened_at` theo `Asia/Ho_Chi_Minh`, cùng quy tắc đếm `reviewed_count`. Chọn trả ngày thay cho cờ "đã rà soát trong đợt đang mở" vì một tài khoản có thể nằm trong hai đợt đang mở cùng lúc (đợt toàn thành phố và đợt của chi nhánh), cờ một giá trị không nói được thuộc đợt nào, còn ngày thì so được với từng đợt; ngày cũng là cột sẵn có, không phải tính theo đợt cho từng dòng. |
| POST | `/api/v1/admin/users` | admin | Thêm cán bộ. `Idempotency-Key` bắt buộc; `email`, `unit_name` bắt buộc (task T2.C3). |
| GET | `/api/v1/admin/users/{id}` | admin | Một tài khoản cán bộ, mã quyền `user.list`, cùng phạm vi với danh sách (ngoài phạm vi trả `404`). Trả `OfficerSelf` kèm `version`, header `ETag` là giá trị `If-Match` của `PATCH`, `lock`, `unlock`. Đề xuất của tài liệu, task T3.C4 (báo cáo V3 ghi nhận G-05); cùng task thêm `version` vào `OfficerSelf` (danh sách cũng trả). |
| PATCH | `/api/v1/admin/users/{id}` | admin | Sửa thông tin, vai trò, phạm vi dữ liệu. |
| POST | `/api/v1/admin/users/{id}/lock` | admin | Khoá tài khoản. |
| POST | `/api/v1/admin/users/{id}/unlock` | admin | Mở khoá. |
| GET | `/api/v1/admin/roles` | admin | Vai trò và ma trận quyền. |
| GET | `/api/v1/admin/access-reviews` | admin | Danh sách đợt rà soát quyền, số tài khoản đã và chưa rà soát. Thêm ở task T2.C3 ([màn hình](07-man-hinh.md) mục 3, endpoint còn thiếu mục 3), đề xuất. |
| POST | `/api/v1/admin/access-reviews` | admin | Mở đợt rà soát quyền định kỳ (bảng `access_review`, task T2.C3). Mỗi phạm vi một đợt đang mở. |
| POST | `/api/v1/admin/access-reviews/{id}/close` | admin | Đóng đợt rà soát: ghi `closed_by`, `closed_at`; còn tài khoản chưa rà soát thì bắt buộc ghi chú. Quyền `user.review.open`. Thêm ở task T2.C5 (báo cáo T2.2d), đề xuất. |
| POST | `/api/v1/admin/users/{id}/access-review` | admin | Đánh dấu một tài khoản cán bộ đã rà soát trong một đợt đang mở: ghi `officer.last_access_review_at` (ngày theo `Asia/Ho_Chi_Minh`), `outcome` là `confirmed` hoặc `adjusted`; không tự đánh dấu chính mình: `403 PERMISSION_DENIED` (mục 1.5; không dùng mã `FORBIDDEN`, mã này không có trong bảng mã lỗi; task T2.C8, báo cáo T2.13b). Quyền `user.review.open`. Thêm ở task T2.C5 (báo cáo T2.2d), đề xuất. Gọi lại cho tài khoản **đã rà soát trong cùng đợt** (task T2.C10, đề xuất của tài liệu): **cho phép**, trả `200`, ghi lại `last_access_review_at` = ngày hiện tại và một dòng `audit_log` `user.review.mark` mới mang `outcome` mới (ví dụ `confirmed` rồi `adjusted` khi phát hiện phải điều chỉnh); `outcome` hiệu lực của đợt là dòng mới nhất. Số tài khoản đã rà soát của đợt (`GET /admin/access-reviews`) **không tăng** vì đếm tài khoản có `last_access_review_at` từ ngày mở đợt, không đếm lần đánh dấu. Không trả `409`: lược đồ không có dòng con theo đợt để xung đột, và chặn thì không ghi được kết quả điều chỉnh. |

Bản đồ chuyển đổi địa chỉ (`/api/v1/admin/admin-units/mappings**`) nằm ở mục 3.17. Đặt lại mật khẩu, đặt lại yếu tố thứ hai, phiên và thiết bị của tài khoản cán bộ nằm ở mục 3.1 và mục 3.20.

`PUT /api/v1/admin/settings/{key}`:

```json
{
  "value": 10000000000,
  "change_note": "Nâng ngưỡng duyệt hai cấp từ 8 lên 10 tỷ đồng theo kết luận họp ngày 05/12/2026."
}
```

| Quy tắc | Nội dung |
|---|---|
| QT-S1 | Kiểm `min_value`, `max_value` và `value_type` trước khi ghi. |
| QT-S2 | Khoá có `is_editable = false` (ví dụ `case_code_province_prefix`) trả `PERMISSION_DENIED`. **Không có khoá cấu hình nào bật tắt việc ghi mốc**: ghi mốc thao tác duyệt, từ chối và sửa dữ liệu pháp lý là hành vi cố định của mã trên cả ba lớp sổ cái, không phải cấu hình (CLAUDE.md ràng buộc 6). Đổi lớp primary được, tắt ghi mốc thì không. `anchor_immediate` chỉ được thêm loại, không bớt `case_approval`, `case_rejection`, `legal_data_change`: bớt thì trả `VALIDATION_FAILED`, và tầng cơ sở dữ liệu cũng chặn ([mô hình dữ liệu](03-mo-hinh-du-lieu.md) mục 10.6). |
| QT-S2a | Khoá `ledger_primary_network` chọn lớp sổ cái đang là primary. `value_type = 'enum'`, `group_code = 'automation'`, miền giá trị đúng ba giá trị `local_hash_chain`, `besu`, `ndachain` (ràng buộc `chk_setting_ledger_primary` ở cơ sở dữ liệu); `is_editable = true`, `requires_leader_approval = true`. Giá trị nạp sẵn: `local_hash_chain`. Đổi khoá này là một lần cutover theo lộ trình ở mục 3.13a, nên ngoài `QT-S3` và `QT-S4` còn ba điều kiện: lớp đích phải đang ở `status = 'healthy'` theo `GET /admin/ledger/status` (`transaction-service` đọc cùng nguồn qua gRPC `AnchorService.GetLedgerStatus`, thêm ở task T4.C2, `QT-AL8`; không đọc được thì coi như không đạt), lớp đích phải có `pending_count = 0`, và lớp đang là primary **không** được chuyển sang ngừng ghi mà chuyển sang `anchor_role = 'archive'`. Không đạt một trong ba thì trả `LEDGER_CUTOVER_NOT_READY`. Mỗi lần đổi phát sự kiện `audit.ledger_primary_changed`. |
| QT-S2b | Khoá `ledger_secondary_network` chọn lớp ghi kép. Miền giá trị là ba giá trị trên **cộng `none`** (ràng buộc `chk_setting_ledger_secondary`); `none` nghĩa là không ghi kép. Giá trị nạp sẵn: `none`. Phase 2a đặt khoá này bằng `besu` để ghi kép với `local_hash_chain` làm primary. Không nhận giá trị trùng với `ledger_primary_network`: một lớp không thể vừa là primary vừa là secondary, trả `LEDGER_CUTOVER_NOT_READY`. |
| QT-S2c | Không nhận `ledger_primary_network = 'ndachain'` khi lớp đó còn `status = 'not_connected'`: trả `LEDGER_CUTOVER_NOT_READY`. Phase 3+ mới mở nhánh này. |
| QT-S2d | Hai khoá trên nằm trong `group_code = 'automation'` nên mã quyền là **`config.automation`**, không có mã quyền riêng cho lớp sổ cái. Xem [phân quyền](06-phan-quyen.md) mục 2.5. |
| QT-S3 | `requires_leader_approval = true` thì ghi `system_setting_history` ở trạng thái chờ (`change_kind = 'proposed'`, từ task T4.C2) và chỉ áp dụng khi lãnh đạo phê duyệt (`QT-S6`). |
| QT-S4 | Mọi thay đổi ghi `system_setting_history` (giá trị cũ, giá trị mới, người thực hiện) và `audit_log` với `category = 'config_change'`. |
| QT-S5 | Đổi SLA chỉ áp dụng cho hồ sơ phát sinh sau thời điểm `effective_from`; hồ sơ đang xử lý giữ thời hạn đã tính. |
| QT-S6 | Đề xuất của tài liệu (task T4.C2, từ báo cáo T4.5; `transaction` V012). `PUT` khai `If-Match` (version của khoá, `ETag` của `GET /admin/settings/{key}`); lệch trả `409 CONFLICT_STALE_VERSION`. Khoá cần lãnh đạo duyệt: `PUT` ghi dòng `proposed`, giá trị và `version` không đổi, phản hồi mang `pending_change` (`proposal_id`, `new_value`, `change_note`, `proposed_by_officer_id`, `proposed_by_label`, `proposed_at`). Lãnh đạo đơn vị gọi `POST /admin/settings/{key}/approve` hoặc `.../reject` với `{proposal_id, decision_note?}` (`decision_note` bắt buộc, tối thiểu 10 ký tự khi từ chối). Phê duyệt: kiểm lại `QT-S1`, `QT-S2a`–`QT-S2c` tại thời điểm phê duyệt, ghi dòng `approved`, áp dụng, tăng `version`, phát `setting.changed` (và `audit.ledger_primary_changed` khi đổi lớp primary). Từ chối: ghi dòng `rejected`, giá trị không đổi. `GET /admin/settings` trả `data` là đối tượng nhóm theo `group_code`, mỗi nhóm một mảng `SystemSetting`; `value_type` có thêm `enum` (đã có ở cơ sở dữ liệu). |
| QT-S7 | Mỗi khoá nhiều nhất một đề nghị đang chờ: `PUT` mới khi đang có đề nghị chờ thay đề nghị cũ (dòng cũ không còn chờ, vẫn nằm trong lịch sử). `proposal_id` gửi lên không còn là đề nghị đang chờ: `409 CONFLICT_STALE_VERSION`, `details` `[{"field": "proposal_id", "issue": "not_pending"}]`. |
| QT-S8 | Người đề nghị không tự phê duyệt, tự từ chối đề nghị của mình: `403 PUBLISH_SELF_APPROVAL_FORBIDDEN`; cơ sở dữ liệu chặn thêm bằng `trg_ssh_decision_ins`. Vai trò phê duyệt là `unit_leader` ([phân quyền](06-phan-quyen.md) mục 2.5: cơ chế phê duyệt cấu hình chung, không có mã quyền riêng). |
| QT-S9 | Ghi mốc (CLAUDE.md ràng buộc 6; `CC-233`): mỗi dòng `applied`, `approved`, `rejected` do cán bộ ghi là một quyết định về cấu hình, ghi mốc loại `setting_change` theo lô, `record_id` là `system_setting_history.id`, cùng giao dịch với dòng `audit_log` `config_change`. Dòng `proposed` chỉ vào nhật ký kiểm toán. Dòng do migration hay hệ thống ghi không có người quyết định nên không ghi mốc. |
| QT-S10 | Đề xuất của tài liệu (task T4.C6, G-03/NB-04). Khoá `two_level_approval_vnd` khởi tạo với giá trị JSON `null` (chưa đặt; không còn số mặc định trong lược đồ, `transaction` V015). `GET /admin/settings/{key}` trả `value: null`, `version` dừng ở 1; `PUT /admin/settings/two_level_approval_vnd` với `If-Match` version hiện tại đặt số nguyên dương (như mọi khoá nhóm `control_threshold`, cần lãnh đạo đơn vị duyệt). Khi còn `null`, duyệt hồ sơ vượt ngưỡng trả `503 INTEGRATION_NOT_CONNECTED` (`two_level_approval_vnd, not_configured`), cờ rủi ro `high_value` không đánh giá và service cảnh báo lúc khởi động. Không có giá trị mặc định trong mã hay lược đồ; giá trị là cấu hình của bản triển khai. |

### 3.16 Tra cứu mã xác minh — vùng công khai

Trang tra cứu mã xác minh cho công dân là **endpoint công khai duy nhất đọc dữ liệu nhật ký** (API sổ cái công khai ở mục 3.13b chỉ đọc `blockchain_anchor` đã lọc, không đọc `audit_log`), nên là endpoint chặt nhất ở vùng công khai. Không có mã quyền vì không cần đăng nhập; yêu cầu bảo mật riêng xem [bảo mật](09-bao-mat.md).

| Phương thức | Đường dẫn | Vai trò | Mô tả |
|---|---|---|---|
| GET | `/api/v1/verification-codes/{verification_code}` | guest | Kiểm một mã xác minh có hợp lệ hay không và trạng thái toàn vẹn của mốc đã ghi. |

#### `GET /api/v1/verification-codes/{verification_code}`

Vai trò: `guest`. Không có endpoint liệt kê, không có tìm theo tiền tố, không có tham số truy vấn nào.

Thân phản hồi (200) — **đây là toàn bộ lược đồ, không có trường nào khác**:

```json
{
  "data": {
    "is_valid": true,
    "anchored_at": "2026-12-08T14:33:02+07:00",
    "event_category": "case_decision",
    "integrity_status": "confirmed"
  }
}
```

Bốn trường, và chỉ bốn trường:

| Trường | Kiểu | Nghĩa |
|---|---|---|
| `is_valid` | boolean | Mã có tra cứu được và mốc tương ứng có tồn tại hay không. |
| `anchored_at` | date-time hoặc null | Thời điểm ghi mốc. `null` khi `is_valid = false`. |
| `event_category` | string hoặc null | Loại sự kiện **ở mức danh mục**, lấy từ enum `audit_action_category`. `null` khi `is_valid = false`. |
| `integrity_status` | string hoặc null | Trạng thái toàn vẹn: `confirmed`, `pending`, `failed`. `null` khi `is_valid = false`. |

**Lược đồ bốn trường này hoạt động với cả ba lớp sổ cái mà không cần đổi.** `integrity_status` là kết luận **hợp nhất** của lớp đang là primary ở thời điểm tra cứu, do `blockchain-service` tính qua interface Adapter ở mục 3.13a:

| Lớp primary | Cách tính `integrity_status` |
|---|---|
| `local_hash_chain` | Tính lại mã băm của bản ghi và so với mắt chuỗi trong `transaction_hash_chain`; khớp thì `confirmed`. |
| `besu` | So `merkle_root` lưu tại chỗ với `merkle_root` đọc từ smart contract qua JSON-RPC, và kiểm giao dịch đã vào khối đã hoàn tất; khớp thì `confirmed`. |
| `ndachain` | Như trên, qua đầu nối NDAChain ở Phase 3+. |

Ở Phase 2a (dual-write), `integrity_status` trả `confirmed` chỉ khi lớp primary xác nhận; lớp secondary chưa xác nhận **không** làm kết quả thành `pending`, vì người tra cứu không được biết hệ thống đang ở pha nào của lộ trình.

`[CẦN CHỐT]` Có bổ sung trường `network` vào phản hồi công khai này hay không. Lập luận hai chiều: thêm thì người giữ mã tự đối chiếu được trên đúng lớp sổ cái, nhưng trường này tiết lộ hệ thống đang ở pha nào của lộ trình và `QT-VC8` coi lược đồ là danh sách đóng. Tài liệu **giữ đúng bốn trường** cho tới khi có kết luận. Ai trả lời: bộ phận an toàn thông tin của dự án, cùng Sở Nông nghiệp và Môi trường.

**Danh sách trường bị cấm tuyệt đối trong phản hồi này.** Không có, dưới bất kỳ tên nào, ở bất kỳ mức lồng nào:

| Nhóm | Ví dụ trường bị cấm |
|---|---|
| Mã hồ sơ và khoá đối tượng | `case_code`, `case_id`, `audit_log_id`, `anchor_id`, `listing_id`, `complaint_code`, `request_id` |
| Tên người | `full_name`, `actor_label`, `officer_name`, `citizen_name`, `issuing_authority` |
| Số định danh | `national_id`, `national_id_masked`, `national_id_hash`, `tax_code`, `phone`, `email` |
| Thửa đất và giấy chứng nhận | `parcel_code`, `parcel_no`, `map_sheet_no`, `certificate_no`, `address_text`, `admin_unit_code`, toạ độ |
| Kết quả duyệt | `case_state`, `verification_result`, `reject_reason_code`, `audit_result`, `action_code`, `decision` |
| Số tiền và diện tích | `declared_price_vnd`, `amount_vnd`, `fee_*`, `area_m2` |
| Dấu vết kỹ thuật | `record_hash`, `merkle_root`, `merkle_proof`, `tx_hash`, `block_number`, `client_ip`, `session_id`, `anchors`, `validator_count`, `consensus` |

Cấm này áp cho phản hồi bốn trường của `GET /verification-codes/{verification_code}`. Cổng công dân được xem sổ cái công khai đã lọc (C-23, mục 3.13b) với bộ bảy trường `network`, `block_number`, `tx_hash`, `merkle_root`, `event_count`, `chain_id`, `confirmed_at`; vẫn cấm nội dung hồ sơ/PII/người thực hiện.

`event_category` dừng ở mức danh mục chính vì lý do này: giá trị `case_decision` cho biết **có một quyết định về hồ sơ đã được ghi mốc**, nhưng không cho biết hồ sơ nào, của ai, và quyết định là duyệt hay từ chối. Nếu trả thêm một mức chi tiết (ví dụ `case.approve` so với `case.reject`) thì người giữ mã xác minh trên một văn bản sẽ đọc được kết quả duyệt của hồ sơ đó, và mã xác minh biến thành một đường tra cứu kết quả hồ sơ không cần đăng nhập.

| Quy tắc | Nội dung |
|---|---|
| QT-VC1 | **Không phân biệt** "mã không tồn tại" với "mã không được tra cứu". Cả hai trả HTTP **200** với `{"is_valid": false, "anchored_at": null, "event_category": null, "integrity_status": null}`. Không trả `404`, không trả `403`, không có mã lỗi riêng, không có `message` khác nhau, và thời gian phản hồi của hai nhánh phải như nhau. Mã thuộc một mốc đã bị thu hồi cũng đi nhánh này. |
| QT-VC2 | Chỉ nhận **mã đầy đủ**, khớp đúng toàn bộ. Không có tìm theo tiền tố, không có ký tự thay thế, không có so sánh gần đúng. Mã sai định dạng trả `400 VALIDATION_FAILED` — định dạng mã là thông tin công khai nên việc này không tiết lộ gì; mã đúng định dạng mà không tra được thì đi nhánh QT-VC1. |
| QT-VC3 | Mã xác minh dài tối thiểu 128 bit entropy, sinh bằng bộ sinh số giả ngẫu nhiên an toàn, **không** suy ra được từ mã hồ sơ, số hồ sơ hay thời điểm. Mã tuần tự hoặc mã dẫn xuất từ `case_code` làm toàn bộ biện pháp ở đây thành vô nghĩa. Định dạng sinh (đề xuất mặc định, task T2.C10, `CC-103` còn mở): đúng 16 byte từ bộ sinh số ngẫu nhiên an toàn của hệ điều hành (Go `crypto/rand`), mã hoá base64url không đệm (RFC 4648 mục 5), **đúng 22 ký tự** `[A-Za-z0-9_-]`, ký tự cuối thuộc `A`, `Q`, `g`, `w` (CSDL kiểm `chk_vc_code_format`). Mã có phân biệt hoa thường. Hiển thị và in **nguyên văn**, không chèn dấu cách hay gạch nối, để sao chép rồi dán vào trang tra cứu là khớp đúng (`QT-VC2`). Định dạng nhận ở đường dẫn giữ `^[A-Za-z0-9_-]{22,64}$` (đặc tả OpenAPI) để còn chỗ cho mã dài hơn về sau; mã đúng định dạng nhận mà không có trong bảng đi nhánh `QT-VC1`. |
| QT-VC4 | Giới hạn tần suất 20 yêu cầu mỗi phút và 200 yêu cầu mỗi giờ cho mỗi địa chỉ IP (mục 1.7). Vượt thì `429` kèm `Retry-After`. Giới hạn áp cho **cả** nhánh `is_valid = true` và nhánh `is_valid = false`, nếu không thì đếm số lần bị chặn đã là một đường dò. |
| QT-VC5 | Chống dò quét: sau 10 lần tra không thành công liên tiếp từ cùng một IP, cộng thêm độ trễ tăng dần; sau 50 lần trong một giờ, chặn IP đó trong 1 giờ và sinh cảnh báo bảo mật `security.alert_raised` với `alert_code = 'verification_code_scanning'`. Chặn vẫn trả `429`, không trả một mã riêng. |
| QT-VC6 | Mỗi lần tra ghi một bản ghi nhật ký kỹ thuật (thời điểm, băm của địa chỉ IP, kết quả hợp lệ hay không). **Không** ghi địa chỉ IP dạng rõ và **không** ghi vào `audit_log`: tra cứu không phải quyết định hành chính, và `audit_log` là bảng chứa dữ liệu nghiệp vụ. |
| QT-VC7 | Endpoint phục vụ từ `public-api`, chỉ đọc, đọc trên read replica. Không bao giờ được route từ `admin-api`. Cache CDN **tắt** cho endpoint này, vì bật cache là cách để đếm được mã nào có thật qua thời gian phản hồi. |
| QT-VC9 | **Khi nào có mã** (đề xuất mặc định, task T2.C10, `CC-103` còn mở). Mỗi bản ghi được ghi mốc (`record_type`, `record_id`) có **nhiều nhất một** mã, lưu ở `blockchain.verification_code` ([mô hình dữ liệu](03-mo-hinh-du-lieu.md) mục 10.2c). `blockchain-service` sinh và gán mã **sau khi** lô chứa bản ghi được lớp primary xác nhận (`blockchain_anchor.status = confirmed`, `anchor_role = primary`), trong cùng giao dịch cập nhật trạng thái lô hoặc bằng tác vụ bù chạy lại được. Chưa xác nhận thì **không có mã nào**, kể cả mã tạm (CLAUDE.md ràng buộc 6); trigger `trg_vc_guard` chặn ở CSDL. Mã đã gán **không đổi** và không xoá (bảng bất biến), kể cả khi đổi pha sổ cái. Trùng mã (`uq_vc_code`) thì sinh lại, không dùng mã khác dạng. |
| QT-VC10 | **Mã xác minh khác mã giao dịch** (đề xuất mặc định, task T2.C10). Mã xác minh là **khoá tra cứu cho công dân**; `tx_hash`, `merkle_root`, mắt chuỗi băm là **bằng chứng kỹ thuật**; API công khai chỉ trả lô `besu` đã `confirmed` theo bộ trường đã lọc ở mục 3.13b (C-23), còn bản ghi đầy đủ vẫn chỉ cán bộ xem (mục 3.13); vẫn cấm công khai nội dung hồ sơ/PII/người thực hiện. Tra cứu: tìm mã trong `verification_code` (khớp đúng toàn bộ) → bản ghi (`record_type`, `record_id`) → lô primary hiện tại của bản ghi theo truy vấn mục 10.2a của [mô hình dữ liệu](03-mo-hinh-du-lieu.md) → tính `integrity_status` trên lớp đó qua Adapter. Vì vậy mã giữ nguyên qua các pha còn nguồn đối chiếu đổi theo `ledger_primary_network`, đúng yêu cầu của [bảo mật](09-bao-mat.md) mục 9.6. `anchored_at` là `confirmed_at` của lô primary hiện tại. |
| QT-VC8 | Lược đồ phản hồi là **danh sách đóng**: thêm trường vào đây phải qua rà soát của bộ phận an toàn thông tin, không coi là "thêm trường không phá vỡ tương thích" theo mục 1.1. Có một bài kiểm thử cố định so khớp tập khoá của phản hồi với đúng bốn tên trường trên và thất bại khi có khoá thứ năm. |

---

### 3.17 Bản đồ chuyển đổi địa chỉ

Nhóm chức năng 1 trong chín nhóm ở [phân quyền](06-phan-quyen.md) mục 2.7. Nguồn dữ liệu: bảng `admin_unit_mapping`. Giấy chứng nhận cấp trước 01/7/2025 ghi địa chỉ theo đơn vị hành chính cũ, hệ thống phải tra ra được đơn vị hiện hành.

| Phương thức | Đường dẫn | Vai trò | Mã quyền | Mô tả |
|---|---|---|---|---|
| GET | `/api/v1/admin/admin-units/mappings` | recv, verif, leader, admin | `admin_unit_mapping.read` | Danh sách ánh xạ, lọc theo đơn vị cũ, đơn vị mới, phiên bản, trạng thái đối chiếu. |
| GET | `/api/v1/admin/admin-units/mappings/{id}` | recv, verif, leader, admin | `admin_unit_mapping.read` | Chi tiết một dòng ánh xạ kèm căn cứ và lịch sử sửa. |
| POST | `/api/v1/admin/admin-units/mappings` | admin | `admin_unit_mapping.update` | Thêm một dòng ánh xạ. |
| PATCH | `/api/v1/admin/admin-units/mappings/{id}` | verif, leader | `admin_unit_mapping.update` | Sửa một dòng ánh xạ. Header `If-Match` bắt buộc. |
| POST | `/api/v1/admin/admin-units/mappings/import` | admin | `admin_unit_mapping.import` | Nhập một **phiên bản** bản đồ chuyển đổi mới theo lô, dạng tệp. Idempotency bắt buộc. |
| GET | `/api/v1/admin/admin-units/mappings/resolve` | recv, verif, leader, admin | `admin_unit_mapping.read` | Tra một chuỗi địa chỉ cũ ra danh sách đơn vị hiện hành ứng viên, kèm độ chắc chắn của từng ứng viên. Tham số `q` (bắt buộc), `as_of` (ngày tra danh mục), `document_date` (ngày cấp giấy tờ ghi địa chỉ cũ), theo hiện thực task T1.6. |

| Quy tắc | Nội dung |
|---|---|
| QT-AM1 | `admin_unit_mapping.read` là quyền **theo phạm vi** với ba vai trò cán bộ: chỉ thấy dòng ánh xạ có đơn vị mới thuộc địa bàn phụ trách. Quản trị hệ thống thấy toàn bộ. |
| QT-AM2 | Một đơn vị cũ tách vào **nhiều** đơn vị mới là trường hợp thường, không phải ngoại lệ. `resolve` trả **mảng** ứng viên, không trả một giá trị. Mảng nhiều hơn một phần tử thì giao diện bắt cán bộ chọn, không tự chọn phần tử đầu. |
| QT-AM3 | `POST .../mappings/import` **không** sửa bản ghi đơn vị hành chính và **không** sửa dòng ánh xạ cũ: tạo một phiên bản mới. Bản ghi đơn vị hành chính không bao giờ được sửa trực tiếp. |
| QT-AM4 | Sửa ở task T4.C3 (đề xuất của tài liệu, theo hiện thực `land-parcel-service` T1.6, từ báo cáo T4.7). `import` chạy đồng bộ trong một giao dịch, thân là tệp danh mục `AdminUnitCatalogImport` (`units`, `mappings`), trả `200` với `units_inserted`, `units_unchanged`, `mappings_inserted`, `mappings_unchanged`. Dòng ánh xạ cùng (`old_unit_code`, `new_unit_code`) đã có thì đếm là không đổi; đơn vị đã có với nội dung khác trả `409 CONFLICT_DUPLICATE` và không ghi dòng nào của lô. Bản trước ghi `202` kèm `import_job_id` và báo lỗi từng dòng; chưa service nào hiện thực, `GET .../mappings` không có tham số `import_job_id`. Nhập không đồng bộ cho tệp lớn để sau, khi có số liệu về cỡ tệp. |
| QT-AM5 | Mọi thao tác ghi trong nhóm này ghi `audit_log` với `category = 'data_edit'`. `import` ghi một bản ghi cho cả lô kèm số dòng, không ghi một bản ghi cho mỗi dòng. |
| QT-AM6 | Nhóm này **không** phơi ra cổng công dân. Công dân không tra bản đồ chuyển đổi; thửa đất của họ đã hiện địa chỉ hiện hành trong `GET /api/v1/me/parcels`. |
| QT-AM7 | Không bao giờ sinh giá trị cấp huyện trong nhóm này. Đơn vị **cũ** trên giấy chứng nhận có thể ghi tên cấp huyện cũ; dữ liệu đó lưu nguyên văn trong trường chuỗi địa chỉ cũ để tra cứu, và không trở thành một cấp trong `admin_unit_level`, vì cấp huyện đã bỏ từ 01/7/2025. |

---

### 3.18 Nhật ký gọi kết nối

Nhóm chức năng 2. Nhật ký các lần sàn gọi ra tám hệ thống ngoài. Nguồn: bảng `integration_endpoint`, `sync_job`, `sync_error_queue`.

| Phương thức | Đường dẫn | Vai trò | Mã quyền | Mô tả |
|---|---|---|---|---|
| GET | `/api/v1/admin/integrations/api-calls` | leader, admin | `integration.log.read` | Nhật ký gọi kết nối, phân trang theo con trỏ. Lọc theo đầu nối, mã kết quả, khoảng thời gian, độ trễ. |
| GET | `/api/v1/admin/integrations/api-calls/{id}` | leader, admin | `integration.log.read` | Chi tiết một lần gọi: đầu nối, thao tác, mã kết quả, độ trễ, số lần thử lại. |
| POST | `/api/v1/admin/integrations/{code}/verbose-logging` | leader, admin | `integration.log.verbose_enable` | Bật ghi tạm **nội dung thông điệp** để gỡ lỗi. Cần phê duyệt. |
| DELETE | `/api/v1/admin/integrations/{code}/verbose-logging` | leader, admin | `integration.log.verbose_enable` | Tắt trước thời hạn. |
| POST | `/api/v1/admin/integrations/api-calls/export` | leader, admin | `integration.log.export` | Kết xuất nhật ký, đi qua luồng phê duyệt kết xuất ở mục 3.12. |

`POST /api/v1/admin/integrations/{code}/verbose-logging`:

```json
{
  "duration_minutes": 30,
  "reason": "Đối chiếu nguyên nhân iLIS trả lệch diện tích trên 14 thửa thuộc Phường Tân An.",
  "approved_by_officer_id": "01932b4c-..."
}
```

| Quy tắc | Nội dung |
|---|---|
| QT-IL1 | Mặc định nhật ký gọi kết nối **không** lưu nội dung thông điệp, chỉ lưu đầu nối, thao tác, mã kết quả, độ trễ, số lần thử lại và mã truy vết. Nội dung thông điệp với iLIS và Cơ sở dữ liệu quốc gia về dân cư chứa dữ liệu cá nhân. |
| QT-IL2 | Bật ghi nội dung là thao tác **có thời hạn**, tối đa 60 phút, có `expires_at`, tự tắt khi hết hạn. Không có cách bật vô thời hạn. |
| QT-IL3 | Bật ghi nội dung cần `reason` không rỗng và `approved_by_officer_id` khác người thực hiện. Mỗi lần bật và mỗi lần tắt ghi `audit_log` với `category = 'config_change'` và `is_sensitive = true`, kèm cảnh báo bảo mật. |
| QT-IL4 | Nội dung thông điệp đã ghi trong cửa sổ gỡ lỗi lưu tối đa 7 ngày rồi tự xoá, không đi vào luồng lưu trữ dài hạn, và **không** kết xuất được qua `/api-calls/export`. |
| QT-IL5 | Dù đang bật ghi nội dung, các giá trị sau luôn bị che trước khi ghi: số định danh cá nhân, số thẻ, mã xác thực một lần, token, mật khẩu, khoá ký. Danh sách trường bị che là cấu hình, và che ở tầng ghi log chứ không ở tầng đọc. |
| QT-IL6 | `GET /api-calls` chỉ trả bản ghi của đầu nối thuộc phạm vi của cán bộ; lãnh đạo đơn vị là quyền **theo phạm vi**, quản trị hệ thống thấy toàn bộ. Đề xuất của tài liệu (task T3.C1), chờ `CC-205`: nhật ký gọi kết nối không gắn phường, xã (một lần gọi iLIS hay Kho bạc không thuộc địa bàn nào) và chỉ chứa siêu dữ liệu, nên tạm trả **toàn thành phố** cho mọi người có `integration.log.read`, như lịch sử phiên đồng bộ (`CC-184`); hiện thực T3.1 đang làm vậy (`CẦN CHỐT: T3.1-CALL-LOG-SCOPE`). `case_code` của dòng (thêm ở `land_parcel` V013) không làm lộ nội dung hồ sơ. |
| QT-IL7 | Kết xuất nhật ký đi đúng luồng `POST /api/v1/admin/exports`: vượt 500 bản ghi thì cần phê duyệt của lãnh đạo (`AC-032`). Đề xuất của tài liệu (task T3.C1, theo hiện thực T3.1): dưới ngưỡng `export_approval_records`, `POST /admin/integrations/api-calls/export` trả thẳng; vượt ngưỡng trả 422 `EXPORT_APPROVAL_REQUIRED` và giao diện tạo yêu cầu `POST /api/v1/admin/exports` với `report_code = integration_call_log`, `filters` là thân yêu cầu kết xuất (`reporting` V004). |
| QT-IL8 | Đề xuất của tài liệu (task T3.C1). `GET /admin/integrations/api-calls` nhận `endpoint_code`, `result_code`, `occurred_from`, `occurred_to`, `min_latency_ms`, `case_code`; tham số lạ trả 400. Mỗi dòng có `direction` (`outbound`, `inbound`) và `case_code`. `GET /admin/integrations` mỗi đầu nối có thêm `is_active`, `version` (ETag của `PATCH`), `calls_24h`, `p95_latency_ms_24h`, `rejected_24h` (lần gọi bị đối tác từ chối: `error_class` là `auth` hoặc `rate_limit`). Đọc `/admin/integrations` và `/admin/integrations/{code}` dùng quyền `integration.read` (thêm ở task T3.C1). |
| QT-IL9 | Đề xuất của tài liệu (task T3.C1). `integration-gateway` phát `security.alert_raised` khi bật hoặc tắt cửa sổ ghi nội dung thông điệp (`QT-IL3`) và khi webhook có chữ ký sai (`QT-F6`). Mã cảnh báo ở [bảo mật](09-bao-mat.md) mục 9.5 (bổ sung ở task T3.C2). |
| QT-IL10 | Đề xuất của tài liệu (task T3.C2, theo hiện thực Go của `integration-gateway`). Danh mục `integration_call_log.result_code` (lược đồ `IntegrationResultCode`): lần gọi ra `ok`, `http_<mã HTTP>`, `not_found`, `schema_error`, `timeout`, `network_error`, `circuit_open`; lần nhận webhook `ok`, `duplicate`, `signature_invalid`, `schema_error`. Tham số `result_code` khớp chính xác; lọc theo mã HTTP dùng `http_<mã>`, không thêm tham số `http_status`. Mã ngoài danh mục: `400 VALIDATION_FAILED`. `GET /admin/integrations` mỗi đầu nối có thêm `success_rate_24h` (phần trăm, hai chữ số thập phân, số lần gọi có `error_class` rỗng chia `calls_24h`; null khi không có lần gọi), cùng cách tính với `meta.success_rate_24h`. |

---

### 3.19 Biểu mẫu và mẫu thông báo

Nhóm chức năng 3. Soạn và phát hành là **hai quyền và hai endpoint khác nhau**: người soạn không tự phát hành được (`AC-006`, `AC-008`).

Từ task T4.C1 (**đề xuất của tài liệu**, từ báo cáo T4.3; `CC-152` còn mở): hai nhóm mẫu có hai nhóm đường dẫn. Bảng thứ nhất là **mẫu thông báo** (`notification-service`, `notification_template`); bảng thứ hai là **biểu mẫu hành chính** (`document-service`, `document_template` với `kind = administrative_form`). Hai bảng cùng mã quyền và cùng quy tắc `QT-TP1`–`QT-TP7`; màn `A-15` gọi cả hai. Lý do tách: biểu mẫu hành chính nằm ở schema `document`, `notification-service` không đọc được (`ADR-001` hệ quả 1), và `document-service` đã có lệnh soạn, phát hành tách người (T4.3); gateway chuyển tiếp chéo service hay gRPC trung gian đều thêm một chặng không có giá trị nghiệp vụ.

| Phương thức | Đường dẫn | Vai trò | Mã quyền | Mô tả |
|---|---|---|---|---|
| GET | `/api/v1/admin/templates` | recv, verif, leader, admin | `template.read` | Danh sách biểu mẫu và mẫu thông báo, kèm phiên bản đang phát hành. |
| GET | `/api/v1/admin/templates/{code}` | recv, verif, leader, admin | `template.read` | Chi tiết một biểu mẫu: phiên bản đang phát hành, bản nháp đang mở, lịch sử phiên bản. |
| POST | `/api/v1/admin/templates/{code}/drafts` | admin | `template.draft` | Tạo bản nháp phiên bản mới. |
| PATCH | `/api/v1/admin/templates/{code}/drafts/{draft_id}` | admin | `template.draft` | Sửa bản nháp. Header `If-Match` bắt buộc. |
| POST | `/api/v1/admin/templates/{code}/drafts/{draft_id}/preview` | admin | `template.draft` | Kết xuất thử bản nháp với dữ liệu mẫu, không phát hành. Thiếu giá trị cho placeholder trả `400 VALIDATION_FAILED`, mỗi placeholder thiếu một phần tử `details` (`sample_data.<placeholder>`); task T2.C5, đề xuất, không thêm mã lỗi mới. Vì vậy `missing_placeholders` của phản hồi thành công luôn là mảng rỗng, giữ để không phá tương thích, đánh dấu bỏ dần (task T2.C6, đề xuất). |
| POST | `/api/v1/admin/templates/{code}/drafts/{draft_id}/publish` | leader | `template.publish` | **Phát hành** bản nháp thành phiên bản mới. Endpoint riêng, quyền riêng. |
| POST | `/api/v1/admin/templates/{code}/versions/{version_no}/withdraw` | leader | `template.publish` | Thu hồi một phiên bản đã phát hành. Bắt buộc nêu lý do. |

Biểu mẫu hành chính (`document-service`, thêm ở task T4.C1, đề xuất):

| Phương thức | Đường dẫn | Vai trò | Mã quyền | Mô tả |
|---|---|---|---|---|
| GET | `/api/v1/admin/document-templates` | recv, verif, leader, admin | `template.read` | Danh sách biểu mẫu hành chính, kèm phiên bản đang phát hành. |
| POST | `/api/v1/admin/document-templates` | admin | `template.draft` | Tạo phần đầu một biểu mẫu hành chính (`QT-TP9`). |
| GET | `/api/v1/admin/document-templates/{code}` | recv, verif, leader, admin | `template.read` | Chi tiết: phiên bản đang phát hành, bản nháp đang mở, lịch sử phiên bản. |
| POST | `/api/v1/admin/document-templates/{code}/drafts` | admin | `template.draft` | Tạo bản nháp phiên bản mới. |
| PATCH | `/api/v1/admin/document-templates/{code}/drafts/{draft_id}` | admin | `template.draft` | Sửa bản nháp. Header `If-Match` bắt buộc. |
| POST | `/api/v1/admin/document-templates/{code}/drafts/{draft_id}/preview` | admin | `template.draft` | Kết xuất thử với dữ liệu mẫu, không phát hành; thiếu biến trả `400 VALIDATION_FAILED` như mẫu thông báo. |
| POST | `/api/v1/admin/document-templates/{code}/drafts/{draft_id}/publish` | leader | `template.publish` | **Phát hành** bản nháp. Endpoint riêng, quyền riêng. |
| POST | `/api/v1/admin/document-templates/{code}/versions/{version_no}/withdraw` | leader | `template.publish` | Thu hồi một phiên bản đã phát hành. Bắt buộc nêu lý do. |

| Quy tắc | Nội dung |
|---|---|
| QT-TP1 | `draft` và `publish` là hai endpoint khác nhau, hai mã quyền khác nhau. Không có tham số `publish: true` trên endpoint soạn, vì một cờ như vậy sẽ gộp lại hai quyền mà thiết kế vừa tách ra. |
| QT-TP2 | Hệ thống chặn trường hợp người phát hành **là chính người soạn bản nháp đó**, kể cả khi tài khoản có cả hai quyền: trả `403 PUBLISH_SELF_APPROVAL_FORBIDDEN`. So khớp theo `created_by` của bản nháp, không theo vai trò. Từ task T4.C3 (đề xuất của tài liệu, thống nhất với `QT-NW2`): `details` `[{"field": "drafted_by", "issue": "same_as_drafter"}]`, giống nhau ở `document-service` (`/admin/document-templates/**`) và `notification-service` (mẫu thông báo). |
| QT-TP3 | Quản trị hệ thống soạn được bản nháp nhưng **không** phát hành được. Phát hành là quyền của lãnh đạo đơn vị. Đây là áp dụng nguyên tắc tách biệt quyền, không phải ngoại lệ. |
| QT-TP4 | Phiên bản đã phát hành **không sửa trực tiếp**. Sửa nghĩa là tạo bản nháp phiên bản mới rồi phát hành lại; phiên bản cũ giữ trong lịch sử. `PATCH` vào một phiên bản đã phát hành trả `422 CASE_INVALID_TRANSITION`. |
| QT-TP5 | Mỗi lần phát hành hoặc thu hồi ghi `audit_log` kèm **cả hai người**: `drafted_by` và `published_by` (`AC-007`). |
| QT-TP6 | Mỗi biểu mẫu có tối đa **một** bản nháp đang mở. Tạo bản nháp thứ hai trả `409 CONFLICT_DUPLICATE` kèm `draft_id` của bản đang mở. |
| QT-TP7 | Văn bản hành chính sinh từ biểu mẫu ghi lại `template_code` và `version_no` đã dùng, không chỉ ghi `template_code`. Nếu không thì không tái lập được văn bản đã phát ra khi biểu mẫu đã đổi. |
| QT-TP8 | Mẫu thông báo tham chiếu `notification.template_code`; thu hồi một phiên bản đang được tham chiếu thì trả `422` kèm số thông báo đang chờ gửi dùng phiên bản đó. |
| QT-TP9 | Đề xuất của tài liệu (task T4.C1). `/admin/document-templates/**` chỉ phục vụ `document_template` có `kind = administrative_form`; `/admin/templates/**` chỉ phục vụ mẫu thông báo. Dòng `document_template` có `kind = notification_template` (giá trị giữ trong enum tới khi `CC-152` có câu trả lời) không trả ở đâu và không tạo mới được. Tạo phần đầu (`POST /admin/document-templates`) chỉ ghi đầu mục ở `draft`; trùng `code` trả `409 CONFLICT_DUPLICATE`. Mỗi lệnh soạn, sửa, phát hành, thu hồi ghi `audit_log` kèm người soạn và người phát hành (`QT-TP5`). Biến thay thế và thẻ định dạng được phép là danh sách cố định trong mã ([bảo mật](09-bao-mat.md) mục 9.11); danh sách cụ thể chờ Sở (`CẦN CHỐT: T4.3-FORM-PLACEHOLDERS`, `T4.3-FORM-MARKUP`; tới khi chốt mọi biến bị từ chối). |

---

### 3.19a Thông báo trong ứng dụng

Đề xuất của tài liệu (task T2.C2, từ báo cáo T2.4). Kênh `in_app` của bảng `notification`; mỗi người chỉ thấy thông báo của chính mình (`recipient_citizen_id` hoặc `recipient_officer_id` bằng người đăng nhập), nên không cần mã quyền riêng.

| Phương thức | Đường dẫn | Vai trò | Mô tả |
|---|---|---|---|
| GET | `/api/v1/notifications` | citizen | Thông báo trong ứng dụng của công dân, mới nhất trước; lọc `unread_only`. |
| POST | `/api/v1/notifications/{id}/read` | citizen | Đánh dấu đã đọc. Idempotent. |
| GET | `/api/v1/admin/notifications` | recv, verif, leader, admin | Thông báo trong ứng dụng của cán bộ. |
| POST | `/api/v1/admin/notifications/{id}/read` | recv, verif, leader, admin | Đánh dấu đã đọc. Idempotent. |

| Quy tắc | Nội dung |
|---|---|
| QT-NT1 | Thông báo của người khác trả `404 NOT_FOUND`, không `403`. Thông báo đã xoá (`deleted_at`) không trả. |
| QT-NT2 | Đánh dấu đã đọc đặt `read_at` và `status = read` một lần; gọi lại không đổi `read_at`. |

---

### 3.20 Phiên và thiết bị cán bộ

Nhóm chức năng 4. Hai bộ quyền tách rời: xem và thu hồi phiên của **chính mình**, và xem và thu hồi phiên của **tài khoản khác**.

| Phương thức | Đường dẫn | Vai trò | Mã quyền | Mô tả |
|---|---|---|---|---|
| GET | `/api/v1/admin/me/sessions` | cán bộ | `session.read_own` | Phiên và thiết bị của chính mình. |
| POST | `/api/v1/admin/me/sessions/{sid}/revoke` | cán bộ | `session.revoke_own` | Đăng xuất từ xa một phiên của chính mình. Không bắt buộc lý do. |
| POST | `/api/v1/admin/auth/logout` | cán bộ | không có, chỉ cần phiên hợp lệ | Đăng xuất phiên hiện tại của chính mình. Trả `204`. Đề xuất của tài liệu, thêm ở task T3.C0 (`QT-SS10`). |
| GET | `/api/v1/admin/users/{id}/sessions` | leader, admin | `session.read_any` | Phiên và thiết bị của một tài khoản cán bộ khác. |
| POST | `/api/v1/admin/users/{id}/sessions/{sid}/revoke` | leader, admin | `session.revoke_any` | Buộc đăng xuất một phiên của tài khoản khác. **Bắt buộc có trường lý do.** |
| POST | `/api/v1/admin/users/{id}/sessions/revoke-all` | leader, admin | `session.revoke_any` | Buộc đăng xuất toàn bộ phiên của tài khoản khác. **Bắt buộc có trường lý do.** |

`GET /api/v1/admin/me/sessions`:

```json
{
  "data": [
    {
      "sid": "01JF8K2M4QX7V9ZB3N6T5R8W1B",
      "is_current": true,
      "device_label": "Windows 11 — Chrome 142",
      "client_ip_masked": "10.80.12.•••",
      "second_factor_method": "totp",
      "started_at": "2026-12-09T08:02:11+07:00",
      "last_seen_at": "2026-12-09T09:41:50+07:00",
      "expires_at": "2026-12-09T16:02:11+07:00",
      "needs_review": false
    }
  ],
  "meta": { "total_items": 2 }
}
```

`POST /api/v1/admin/users/{id}/sessions/{sid}/revoke`:

```json
{
  "reason": "Cán bộ báo mất máy tính làm việc lúc 14:10 ngày 09/12/2026, đã lập biên bản số 48/BB."
}
```

| Quy tắc | Nội dung |
|---|---|
| QT-SS1 | Hai bộ quyền **không** suy ra lẫn nhau. `session.read_own` không cho xem phiên người khác; `session.read_any` không ngầm bao gồm `session.read_own`. Tài khoản có `session.read_any` gọi `/admin/users/{id}/sessions` với `id` của chính mình vẫn được, nhưng đường dẫn `/admin/me/sessions` luôn kiểm `session.read_own`. |
| QT-SS2 | `POST /admin/users/{id}/sessions/{sid}/revoke` và `/revoke-all` **bắt buộc** trường `reason`, chuỗi không rỗng sau khi loại dấu trắng. Thiếu hoặc rỗng trả `422 SESSION_REVOKE_REASON_REQUIRED`. Không có giá trị mặc định, không có lý do chọn từ danh mục rút gọn: buộc đăng xuất phiên của người khác là can thiệp vào dấu vết làm việc của họ nên phải có người chịu trách nhiệm bằng câu viết. |
| QT-SS3 | Thu hồi phiên của chính mình (`/admin/me/sessions/{sid}/revoke`) **không** bắt buộc lý do: không có ai khác bị tác động. |
| QT-SS4 | `session.read_any` và `session.revoke_any` đọc được dấu vết làm việc của người khác (`AC-009`). Mỗi lần dùng ghi `audit_log` ở **mức bản ghi**, với `category = 'data_access'` cho hành động đọc và `permission_change` cho hành động thu hồi, nêu rõ tài khoản bị tác động, `sid` và `reason`. |
| QT-SS5 | `session.read_any` của lãnh đạo đơn vị là quyền **theo phạm vi**: chỉ xem được tài khoản thuộc đơn vị mình. Ngoài phạm vi trả `DATA_SCOPE_DENIED`. Quản trị hệ thống xem được toàn bộ. |
| QT-SS6 | Phản hồi **không bao giờ** chứa giá trị token, `refresh_token`, hay địa chỉ IP dạng rõ. `client_ip_masked` che tám bit cuối. Phản hồi cũng không chứa nội dung công việc người đó đang làm. |
| QT-SS7 | Thu hồi phiên có hiệu lực **ngay**: `sid` vào danh sách thu hồi trong Redis tới khi `exp` trôi qua, và token truy cập còn hiệu lực thời gian vẫn bị từ chối ở chặng kiểm phiên. Không đợi token hết hạn tự nhiên. |
| QT-SS8 | Thông báo cho chủ tài khoản mỗi khi phiên của họ bị người khác buộc đăng xuất, kèm `reason` và người thực hiện. Thu hồi âm thầm là thu hồi không ai chịu trách nhiệm. |
| QT-SS9 | Danh sách phiên và thiết bị cũng phục vụ bước 4 của quy trình thu hồi quyền khi cán bộ chuyển công tác (mục 5.8 chương 06): `/revoke-all` là thao tác thu hồi mọi phiên đang mở trong bước đó. |
| QT-SS10 | Đề xuất của tài liệu, không phải bản chốt (task T3.C0, từ báo cáo V2 lần 5 mục "đã biết": chưa có endpoint đăng xuất cán bộ riêng). `POST /api/v1/admin/auth/logout` thu hồi **phiên cán bộ của chính token gọi** (theo `sid`): kết thúc `officer_session` với lý do `logout`, đưa `sid` vào danh sách thu hồi (`QT-SS7`), phát `security.session_revoked`, ghi nhật ký đăng nhập, rồi kết thúc phiên ở realm cán bộ của Keycloak (bằng `refresh_token` trong thân nếu có, thân cùng dạng `LogoutRequest` của `POST /auth/logout`; không có thì theo `sid` qua API quản trị). Không cần mã quyền riêng ngoài phiên hợp lệ: đăng xuất chính mình không tác động ai khác (cùng lý do `QT-SS3`). Thành công trả `204` không thân; thiếu token, token sai hay phiên đã thu hồi trả `401` dạng `OfficerUnauthorized`. Đường dẫn nằm trong cụm quản trị `/api/v1/admin/**`, vì cụm quản trị không chuyển `/api/v1/auth/**` (`POST /auth/logout` chỉ có ở cụm công khai, dành cho công dân). Nhóm `admin/auth` bỏ theo D-08 là bảy đường dẫn đăng nhập bằng mật khẩu (mục 2.2); đường dẫn này chỉ thu hồi phiên, đăng nhập vẫn trên trang của Keycloak. Hiện trạng: `identity-service` đã có logic đăng xuất cán bộ (`SessionManagement.LogoutAsync`, gọi qua `POST /auth/logout` với token realm cán bộ) nhưng chưa phơi ở `/admin/auth/logout`; web cổng quản trị (task T2.13i) tạm gọi `GET /api/v1/admin/me/sessions` lấy phiên `is_current`, rồi `POST /api/v1/admin/me/sessions/{sid}/revoke`, rồi chuyển tới end-session của Keycloak (`QT-VR5`). Khi `identity-service` và tuyến gateway có endpoint này, web chuyển sang gọi nó rồi end-session như cũ. |

---

### 3.21 Yêu cầu của chủ thể dữ liệu

Nhóm chức năng 5. Thời hạn trả lời là **72 giờ**, là thời hạn luật định, không phải tham số của hệ thống.

| Phương thức | Đường dẫn | Vai trò | Mã quyền | Mô tả |
|---|---|---|---|---|
| GET | `/api/v1/me/privacy-requests` | citizen | `privacy.request.list` (của mình) | Yêu cầu của chính mình, kèm hạn trả lời. |
| POST | `/api/v1/me/privacy-requests` | citizen | — | Gửi yêu cầu với tư cách chủ thể dữ liệu. Idempotency bắt buộc. |
| GET | `/api/v1/me/privacy-requests/{id}` | citizen | `privacy.request.list` (của mình) | Chi tiết và văn bản trả lời. |
| GET | `/api/v1/admin/privacy-requests` | leader, verif | `privacy.request.list` hoặc `privacy.request.handle` | Danh sách yêu cầu, lọc theo `request_type`, `status`, `is_overdue`. Người chỉ có `privacy.request.handle` thấy đúng yêu cầu giao cho mình (`QT-PR11`). Quản trị hệ thống **không** có quyền này (`AC-008a`, ràng buộc 9; sửa ở task T4.C0, bản trước ghi `admin`). |
| GET | `/api/v1/admin/privacy-requests/{id}` | leader, verif | `privacy.request.handle` | Chi tiết một yêu cầu kèm dữ liệu liên quan tới chủ thể. |
| POST | `/api/v1/admin/privacy-requests/{id}/assign` | leader | `privacy.request.list` | Phân công cán bộ xử lý. |
| POST | `/api/v1/admin/privacy-requests/{id}/respond` | verif, leader | `privacy.request.handle` | Xử lý và trả lời một yêu cầu. |
| POST | `/api/v1/admin/privacy-requests/{id}/refuse` | leader | `privacy.request.refuse` | Từ chối yêu cầu xoá vì thuộc diện lưu trữ nhà nước. Bắt buộc căn cứ pháp lý. |

`POST /api/v1/me/privacy-requests`:

```json
{
  "request_type": "deletion",
  "subject_scope": "citizen_phone",
  "request_text": "Đề nghị xoá số điện thoại và thư điện tử dùng để nhận thông báo.",
  "related_case_id": null
}
```

Thân phản hồi (201):

```json
{
  "data": {
    "id": "01932c40-...",
    "request_code": "YC-CTDL-2026-00418",
    "request_type": "deletion",
    "status": "submitted",
    "received_at": "2026-12-09T09:10:00+07:00",
    "due_at": "2026-12-12T09:10:00+07:00",
    "due_basis": "khoan_5_dieu_16_nd_13_2023",
    "deadline_hours": 72,
    "deadline_counts_calendar_hours": true,
    "reminder_before_hours": 12
  }
}
```

**Thời hạn 72 giờ.** Ghi rõ ở đây để không ai hiểu sai và không ai đưa vào cấu hình:

| Quy tắc | Nội dung |
|---|---|
| QT-PR1 | Thời hạn trả lời là **72 giờ**, theo **khoản 5 Điều 16 Nghị định 13/2023/NĐ-CP** với yêu cầu xoá dữ liệu, và **khoản 6 Điều 9 Nghị định 13/2023/NĐ-CP** với yêu cầu hạn chế xử lý dữ liệu. Trường `due_basis` ghi căn cứ của từng bản ghi. |
| QT-PR2 | 72 giờ là **giờ liên tục**, **không phải ngày làm việc**. Tính liên tục từ `received_at`, **không** trừ ngày nghỉ, **không** trừ ngày lễ, **không** trừ ngoài giờ hành chính, **không** dừng khi chờ phối hợp nội bộ. Trường `deadline_counts_calendar_hours` luôn là `true` và chỉ có mặt để client không tự quy đổi sang ngày làm việc. |
| QT-PR3 | Hệ quả vận hành phải nói rõ: một yêu cầu nhận lúc 16 giờ thứ Sáu có hạn trả lời lúc 16 giờ thứ Hai. Đơn vị phải có cách tiếp nhận và xử lý ngoài giờ hành chính cho nhóm yêu cầu này, không thể xếp sang ngày làm việc tiếp theo. |
| QT-PR4 | 72 giờ **không phải tham số cấu hình**. Không có khoá nào trong `system_setting` đặt được giá trị này. Tầng ứng dụng viết cứng 72 giờ, kèm chú thích dẫn điều khoản. Đổi được bằng cấu hình là biến một thời hạn luật định thành một con số ai cũng sửa được. |
| QT-PR5 | **Chỉ mốc nhắc trước hạn là tham số**: `reminder_before_hours`, mặc định 12, đặt trong `system_setting`. Mốc nhắc không làm thay đổi `due_at`. |
| QT-PR6 | Quá hạn thì bản ghi vào báo cáo vi phạm thời hạn và sinh cảnh báo cho lãnh đạo đơn vị. Hệ thống **không** tự gia hạn, **không** tự đóng, và không có endpoint nào gia hạn `due_at`. |
| QT-PR7 | Rút lại đồng ý **không** làm xoá hồ sơ đã nộp: hồ sơ giao dịch là tài liệu lưu trữ nhà nước. Yêu cầu xoá chạm vào nhóm dữ liệu đó thì trả lời bằng `/refuse` kèm căn cứ pháp lý, trong đúng 72 giờ. Trả lời từ chối cũng là trả lời; không trả lời mới là vi phạm. |
| QT-PR8 | `privacy.request.handle` đọc được dữ liệu cá nhân của người khác (`AC-009`). Mỗi lần dùng ghi `audit_log` ở mức bản ghi, nêu rõ chủ thể dữ liệu được xem. |
| QT-PR9 | `/me/data-export` và `/me/deletion-request` ở mục 3.1 là hai đường rút gọn, tạo đúng một bản ghi yêu cầu của nhóm này với `request_type` tương ứng và cùng thời hạn 72 giờ. Không có hai hàng đợi song song. |
| QT-PR10 | `request_type` nhận: `access` (yêu cầu xem), `export` (yêu cầu cung cấp bản sao), `correction` (yêu cầu sửa), `deletion` (yêu cầu xoá), `restriction` (yêu cầu hạn chế xử lý), `objection` (phản đối việc xử lý), `consent_withdrawal` (rút lại đồng ý). |
| QT-PR11 | Đề xuất của tài liệu (task T4.C0, từ báo cáo T4.2). Phạm vi đọc: `privacy.request.list` (lãnh đạo đơn vị) thấy mọi yêu cầu trong phạm vi địa bàn; người **chỉ** có `privacy.request.handle` (cán bộ xác thực) thấy đúng các yêu cầu có `assigned_officer_id` là mình, ở cả danh sách và chi tiết; yêu cầu khác trả `404`. Quản trị hệ thống không có quyền nào của nhóm này (`AC-008a`). |
| QT-PR12 | Đề xuất của tài liệu (task T4.C0). `respond` và `refuse` là quyết định hành chính: ghi `audit_log` (`privacy.request.answer`, `privacy.request.refuse`, người quyết định) và **ghi mốc** loại `privacy_request_decision` (`ledger_record_type`, `blockchain` V006), ghi ngay: thuộc **tập bắt buộc ghi mốc tức thời** từ task T4.C1 (`transaction` V011, [bảo mật](09-bao-mat.md) mục 9.6; trước đó chỉ có trong giá trị mặc định `anchor_immediate`, `transaction` V010). Không có cờ nào bỏ qua (ràng buộc 6). `refuse` chỉ nhận `request_type = deletion`; loại khác trả `422 PRIVACY_REQUEST_INVALID_TRANSITION`, `details[0]` `{field: request_type, issue: refuse_only_deletion}`. Yêu cầu đã `answered` hoặc `refused` gọi lại `assign`, `respond`, `refuse` trả `422 PRIVACY_REQUEST_INVALID_TRANSITION`, `details[0]` `{field: status, issue: already_closed}`. Mã lỗi và khoá `issue` (thay `details.reason`, khoá không có trong `ErrorEnvelope`) sửa ở task T4.C1, đề xuất. Căn cứ từ chối nhập nguyên văn ở `refusal_legal_basis` tới khi có danh mục căn cứ theo mẫu: `CC-223`. |
| QT-PR13 | Đề xuất của tài liệu (task T4.C0). `If-Match` ở `assign`, `respond`, `refuse` là **tuỳ chọn** (khác quy tắc chung mục 1.8 vì ba thao tác là `POST`): có thì phải bằng `version`, lệch trả `409 CONFLICT_STALE_VERSION`; không có thì service vẫn khoá hàng khi ghi. Phản hồi `200` là `PrivacyRequest` sau thao tác. |
| QT-PR14 | Đề xuất của tài liệu (task T4.C0, từ báo cáo T4.2). Thân tạo yêu cầu nhận `related_case_id` (uuid), **thay** `related_case_code` vì cơ sở dữ liệu chỉ có `data_subject_request.related_case_id` (phá tương thích với thân cũ). `identity-service` kiểm bằng gRPC `CaseAccessService.GetCaseAccessContext`: hồ sơ phải tồn tại và công dân là người lập hoặc một bên, không thì `422 PRIVACY_REQUEST_INVALID_TRANSITION`, `details[0]` `{field: related_case_id, issue: related_case_not_accessible}` (mã lỗi thêm ở task T4.C1, đề xuất). Phản hồi có `related_case_id` và `related_case_code` (lấy bằng cùng RPC lúc đọc; không gọi được thì `related_case_code = null`). Phản hồi phía cán bộ có `subject_full_name`, `subject_national_id_masked` (mẫu che duy nhất ở [bảo mật](09-bao-mat.md) mục 9.4) cho `A-17`. |

---

### 3.22 Thời hạn lưu trữ

Nhóm chức năng 6.

| Phương thức | Đường dẫn | Vai trò | Mã quyền | Mô tả |
|---|---|---|---|---|
| GET | `/api/v1/admin/retention-policies` | verif, leader, admin | `retention.read` | Danh mục thời hạn lưu trữ theo nhóm tài liệu. |
| GET | `/api/v1/admin/retention-policies/{code}` | verif, leader, admin | `retention.read` | Chi tiết một dòng danh mục kèm căn cứ pháp lý. |
| PUT | `/api/v1/admin/retention-policies/{code}` | admin | `retention.policy.update` | Sửa danh mục. Căn cứ pháp lý không được để rỗng. |
| GET | `/api/v1/admin/retention-due-items` | verif, leader, admin | `retention.read` | Danh sách tài liệu đã đến hạn, nhóm theo loại và theo đơn vị. |
| POST | `/api/v1/admin/retention-due-items/{id}/confirm-destruction` | leader | `retention.destroy.confirm` | Xác nhận tiêu huỷ một mục đã đến hạn. Idempotency bắt buộc. |
| POST | `/api/v1/admin/retention-policies` | admin | `retention.policy.update` | Thêm một dòng danh mục (task T4.C1, đề xuất, `QT-RT6a`). |
| GET | `/api/v1/admin/retention-policies/{code}/history` | verif, leader, admin | `retention.read` | Lịch sử phiên bản của một dòng danh mục (task T4.C1, đề xuất, `QT-RT5`). |
| PUT | `/api/v1/admin/document-types/{code}/retention-policy` | admin | `retention.policy.update` | Gắn hoặc gỡ dòng danh mục thời hạn lưu trữ cho một loại giấy tờ (task T4.C6, đề xuất của tài liệu, `QT-RT6b`). |
| GET | `/api/v1/admin/retention-legal-holds` | verif, leader | `retention.read` | Cờ giữ lại vì lý do pháp lý trong phạm vi (task T4.C1, đề xuất, `QT-RT9`). |
| POST | `/api/v1/admin/retention-legal-holds` | leader | `retention.destroy.confirm` | Đặt cờ giữ lại cho một hồ sơ, bắt buộc lý do. Idempotency bắt buộc. |
| POST | `/api/v1/admin/retention-legal-holds/{id}/release` | leader | `retention.destroy.confirm` | Gỡ cờ giữ lại, bắt buộc lý do. Idempotency bắt buộc. |

| Quy tắc | Nội dung |
|---|---|
| QT-RT1 | Hệ thống **không bao giờ tự tiêu huỷ**. Đến hạn thì đưa vào danh sách chờ và chờ xác nhận của lãnh đạo đơn vị. Không có tác vụ định kỳ nào xoá dữ liệu nghiệp vụ. |
| QT-RT2 | `confirm-destruction` bắt buộc `reason` và `decision_document_no` (số văn bản quyết định tiêu huỷ). Thiếu thì trả `VALIDATION_FAILED`. |
| QT-RT3 | Tiêu huỷ **không** xoá `audit_log` và **không** xoá `case_state_history`: nhật ký kiểm toán là chứng cứ cho quyết định hành chính và là bảng bất biến (`AC-072`). Tiêu huỷ chỉ áp cho tệp đính kèm và dữ liệu đã hết thời hạn lưu, không áp cho dấu vết quyết định. |
| QT-RT4 | Mỗi lần tiêu huỷ ghi `audit_log` với `category = 'data_edit'`, `is_sensitive = true`, kèm số văn bản quyết định, và ghi mốc lên sổ cái đang là primary của pha hiện tại (mục 3.13a). |
| QT-RT5 | Sửa danh mục thời hạn lưu trữ chỉ áp cho mục phát sinh **sau** `effective_from`; mục đang trong thời hạn giữ nguyên thời hạn đã tính. |
| QT-RT6 | `[CẦN CHỐT]` Thời hạn lưu trữ cụ thể cho từng nhóm tài liệu của sàn, theo quy định lưu trữ của ngành tài nguyên và môi trường. Tài liệu này không đặt số thay. Ai trả lời: Sở Nông nghiệp và Môi trường, bộ phận hành chính và lưu trữ. |
| QT-RT5a | Đề xuất của tài liệu (task T4.C1, `document` V007; từ báo cáo T4.3). Cách giữ `QT-RT5`: (a) mỗi lần thêm hoặc sửa một dòng danh mục, cơ sở dữ liệu ghi bản chụp vào `retention_policy_history`; dòng không xoá được, không đổi `code`, mỗi lần sửa tăng `version` (`PUT` nhận `If-Match`, lệch trả `409 CONFLICT_STALE_VERSION`); (b) mục đến hạn ghi `policy_version` đã dùng và giữ nguyên `retention_started_at`, `retention_expired_at` khi danh mục đổi; (c) `effective_from` của lần sửa không lùi về trước hôm nay (giờ Việt Nam), lùi trả `400` `details.issue = retroactive`; (d) loại giấy tờ áp dòng nào là `document_type.retention_policy_code`, gắn hoặc gỡ qua `PUT /admin/document-types/{code}/retention-policy` (`QT-RT6b`, task T4.C6, đề xuất); rỗng thì không lập mục. |
| QT-RT6a | Đề xuất của tài liệu (task T4.C1). Danh mục **nhập qua `POST /admin/retention-policies`** khi Sở trả lời `QT-RT6`, không nạp bằng migration: thời hạn là dữ liệu của bản triển khai, mỗi tỉnh một danh mục (`ADR-013`), và nhập qua API để lại `audit_log` với người nhập. Thân như `PUT` (`RetentionPolicyWrite`) kèm `code`; trùng `code` trả `409 CONFLICT_DUPLICATE`. Thân của `PUT` thay toàn bộ dòng: `name`, `document_group`, `retention_months`, `is_permanent`, `start_event`, `action_on_expiry`, `legal_basis`, `effective_from`, `effective_to` đều bắt buộc; phản hồi `RetentionPolicy` trả đủ các trường đó. |
| QT-RT6b | Đề xuất của tài liệu (task T4.C6, xử lý G-04 của V4 lần 2). `PUT /api/v1/admin/document-types/{code}/retention-policy` gắn hoặc gỡ `document_type.retention_policy_code`: thân `DocumentTypeRetentionPolicyWrite` `{ "retention_policy_code": <mã danh mục> }` hoặc `null` để gỡ (`additionalProperties: false`; trường bắt buộc có mặt); mã quyền `retention.policy.update` (vai trò `system_admin`); `code` không có trong `document_type` trả `404 NOT_FOUND`; mã danh mục không có trong `retention_policy` trả `400 VALIDATION_FAILED`, `details` `[{"field":"retention_policy_code","issue":"unknown_policy"}]`. Header `If-Match` bắt buộc là `version` của `document_type` (`ETag` và trường `version` ở `GET /admin/document-types`), lệch trả `409 CONFLICT_STALE_VERSION`; thành công tăng `version`, ghi `audit_log` `category = 'config_change'`, `action_code = 'document_type.retention_policy'`, `is_sensitive = true`, người thực hiện và giá trị trước/sau, trả `200` `{ "data": DocumentType }` kèm `ETag` mới. Gắn, đổi hay gỡ không đổi hạn của mục đã lập (`QT-RT5`). `DocumentType` trả thêm `retention_policy_code` (chuỗi hoặc `null`). Phía service phải làm theo: `document-service` (chưa có đường này trong mã ở task T4.C6). |
| QT-RT7 | Đề xuất của tài liệu (task T4.C1, xác nhận mô hình của `A-18` và hiện thực T4.3). **Đề nghị tiêu huỷ là việc của tiến trình nền, duyệt là việc của lãnh đạo đơn vị.** Tiến trình nền của `document-service` lập mục `due` khi một đối tượng hết hạn theo dòng danh mục (không xoá gì, `QT-RT1`); không có cán bộ đề nghị và không có cột `proposed_by_officer_id`. Nhật ký của quyết định ghi `proposed_by = system:<tên tiến trình>` trong `details`. Không có endpoint cán bộ đề nghị tiêu huỷ một đối tượng chưa đến hạn: tiêu huỷ sớm là rút ngắn thời hạn, chỉ làm được bằng sửa danh mục có căn cứ (`QT-RT5a`). |
| QT-RT8 | Đề xuất của tài liệu (task T4.C1). Mốc bắt đầu tính hạn lấy từ dữ liệu thật của hồ sơ, không từ ngày service quan sát: `case_completed` là `GetCaseAccessContextResponse.completed_at`, `decision_issued` là `decision_issued_at` (gRPC `CaseAccessService`, thêm ở cùng task; dòng `case_state_history` gần nhất có `action_code` `approve`, `leader_approve` hoặc `reject`, `leader_approve` ghi rõ ở task T4.C2 vì với hồ sơ duyệt hai cấp quyết định cuối cùng là của lãnh đạo); `record_created` là `uploaded_at` của giấy tờ; `fiscal_year_end` là ngày 31 tháng 12 của năm `uploaded_at` theo giờ Việt Nam. Trường vắng (hồ sơ chưa hoàn tất, chưa có quyết định) thì chưa lập mục. Thay cách tạm `CẦN CHỐT: T4.3-RETENTION-START-DATE`. |
| QT-RT9 | Đề xuất của tài liệu (task T4.C1, [bảo mật](09-bao-mat.md) mục 9.11, `A-18`). **Cờ giữ lại vì lý do pháp lý đặt ở mức hồ sơ** (`retention_legal_hold`) và lan sang mọi giấy tờ của hồ sơ. Đặt (`POST /admin/retention-legal-holds`, thân `case_id`, `reason`, tuỳ chọn `basis_document_no`) và gỡ (`POST .../{id}/release`, thân `reason`) chỉ lãnh đạo đơn vị, mã quyền `retention.destroy.confirm` (cùng thẩm quyền với xác nhận tiêu huỷ; mã riêng: `CC-226`), trong phạm vi địa bàn của hồ sơ (`CaseAccessService`, ngoài phạm vi trả `404`). Mỗi lần đặt, gỡ ghi `audit_log` (`retention.legal_hold.set`, `retention.legal_hold.release`, `category = 'data_edit'`, `is_sensitive = true`, người quyết định, lý do) và **ghi mốc** loại `retention_legal_hold` trong cùng giao dịch qua outbox; không có cờ nào bỏ qua (ràng buộc 6). Đặt cờ: mọi mục `due` của giấy tờ thuộc hồ sơ chuyển `on_hold` (`legal_hold = true`, `legal_hold_id`, lý do, người đặt), mục lập sau khi đặt cờ vào thẳng `on_hold`. Gỡ cờ: các mục đó trở lại `due` (ghi `legal_hold_released_by`, `_at`, `legal_hold_release_reason`), không tự tiêu huỷ. Hồ sơ đã có cờ đang hiệu lực: `409 CONFLICT_DUPLICATE` `details` `hold_id`; gỡ cờ đã gỡ: `422 CASE_INVALID_TRANSITION` `details.issue = already_released`. Cơ sở dữ liệu chặn xác nhận tiêu huỷ giấy tờ của hồ sơ đang có cờ (`trg_rdi_hold_blocks_destroy`). |
| QT-RT10 | Đề xuất của tài liệu (task T4.C1). Mã lỗi của `confirm-destruction`: thiếu `Idempotency-Key` `400 IDEMPOTENCY_KEY_REQUIRED`; cùng khoá khác thân `409 IDEMPOTENCY_KEY_REUSED`; mục vừa bị đổi đồng thời `409 CONFLICT_STALE_VERSION`; không xác nhận được `422 CASE_INVALID_TRANSITION` với `details[0].field = target` và `issue` là `legal_hold`, `not_due`, `destruction_not_allowed` (dòng danh mục lưu vĩnh viễn hoặc `archive`), `retention_obligation_active` (hồ sơ chưa kết thúc), `already_decided`, `target_type_not_supported`, `target_not_found`, `case_not_found`. Phản hồi `200` là `RetentionDueItem` sau thao tác. |
| QT-RT11 | Đề xuất của tài liệu (task T4.C1, `document` V007). Sau khi xoá tệp, `document-service` ghi `case_document.destroyed_at`, `destroyed_by_due_item_id` trong cùng giao dịch chuyển mục sang `destroyed`. Giấy tờ đã tiêu huỷ vẫn có trong danh sách giấy tờ của hồ sơ (`CaseDocument.destroyed_at` khác null, `download_url` null; gRPC `CaseDocument.destroyed_at`) để giữ dấu vết; mọi đường tải hoặc thao tác trên tệp của nó trả `410 DOCUMENT_DESTROYED` (`DELETE /cases/{id}/documents/{doc_id}` và đường tải giấy tờ thêm sau này). Bên gọi gRPC không xin đường tải cho giấy tờ có `destroyed_at`. |
| QT-RT12 | Đề xuất của tài liệu (task T4.C1, ràng buộc 9 và 10). `retention_due_item` và `retention_legal_hold` có chính sách hàng theo `admin_unit_code`: cán bộ thấy mục trong phạm vi; mục không gắn phường, xã chỉ cán bộ toàn thành phố thấy; tiến trình nền chạy dưới phiên `system`. Quản trị hệ thống có `retention.read` để xem và sửa danh mục, nhưng **không thấy** danh sách mục đến hạn và cờ giữ lại (danh sách rỗng), vì nhãn mục và mã hồ sơ là thông tin hồ sơ nghiệp vụ. Có gỡ `retention.read` khỏi `system_admin` cho phần danh sách hay tách mã quyền: `CC-227`. |

---

### 3.23 Chất lượng dữ liệu

Nhóm chức năng 7. Dữ liệu lệch giữa bản sao của sàn và VNPT iLIS.

| Phương thức | Đường dẫn | Vai trò | Mã quyền | Mô tả |
|---|---|---|---|---|
| GET | `/api/v1/admin/data-quality/summary` | recv, verif, leader, admin, stat | `data_quality.read` | Tổng quan chất lượng dữ liệu: số bản ghi lệch theo loại, xu hướng. Chỉ số liệu tổng hợp, kể cả `statistics_officer` (`QT-DQ3`); đọc qua CDC → dbt → ClickHouse (`fact_sync_error`, `QT-DQ7`), `meta.aggregated_at`. |
| GET | `/api/v1/admin/data-quality/issues` | recv, verif, leader, admin | `data_quality.read` | Danh sách bản ghi lệch, lọc theo `issue_code`, `admin_unit_code`, `severity`, `status` trong phạm vi dữ liệu của cán bộ; `meta` là `DataQualityPageMeta`. `statistics_officer` nhận `403 PERMISSION_DENIED` (`QT-DQ3`). |
| GET | `/api/v1/admin/data-quality/issues/{id}` | recv, verif, leader, admin | `data_quality.read` | Chi tiết một bản ghi lệch; `platform_value`, `external_value` trả `null` (không qua CDC), màn hình đọc giá trị hai bên từ `GET /admin/sync-errors/{id}` của `integration-gateway`; `meta.aggregated_at`; ngoài phạm vi hoặc không có trả `404`; `statistics_officer` nhận `403 PERMISSION_DENIED` (`QT-DQ3`). |
| POST | `/api/v1/admin/data-quality/issues/{id}/resolve` | verif, leader | `data_quality.resolve` | Xử lý một bản ghi lệch. Vẫn trả `503 INTEGRATION_NOT_CONNECTED` (`CC-234` còn mở). |
| GET | `/api/v1/admin/data-quality/thresholds` | admin | `data_quality.read` | Ngưỡng gắn cờ lệch dữ liệu. |
| PUT | `/api/v1/admin/data-quality/thresholds/{code}` | admin | `data_quality.threshold.update` | Cấu hình một ngưỡng. |

| Quy tắc | Nội dung |
|---|---|
| QT-DQ1 | **VNPT iLIS là nguồn dữ liệu gốc. Sàn không ghi về iLIS.** `resolve` với `resolution_action = 'confirm_platform'` sinh văn bản đề nghị sửa ở nguồn, không gọi ghi sang iLIS. |
| QT-DQ2 | Nhóm này và hàng đợi lỗi đồng bộ ở mục 3.14 là **hai góc nhìn của cùng một dữ liệu**: mục 3.14 nhìn theo phiên đồng bộ và mã lỗi kỹ thuật, mục này nhìn theo thửa đất và mức độ ảnh hưởng tới nghiệp vụ. Không có hai hàng đợi riêng và không có hai đường xử lý riêng; `resolve` ở hai mục ghi cùng một bản ghi. |
| QT-DQ3 | `data_quality.read` của `role_statistics_officer` chỉ trả **số liệu tổng hợp**: endpoint lọc bỏ mọi trường nhận dạng thửa đất và chủ sử dụng, không chỉ ẩn trên giao diện. Vai trò này gọi `/issues` hoặc `/issues/{id}` trả `PERMISSION_DENIED`; `/summary` trả số liệu tổng hợp. |
| QT-DQ4 | Thửa đất đang lệch giữ `trade_status = 'locked'` và `PARCEL_DATA_LOCKED` cho mọi thao tác tạo hồ sơ, tới khi cán bộ xử lý xong. Hệ thống không tự hoà giải. |
| QT-DQ5 | Đổi ngưỡng gắn cờ **không** đánh giá lại các bản ghi lệch đã mở: ngưỡng áp cho lần đối chiếu sau. Đánh giá lại hàng loạt là một tác vụ riêng, phải do quản trị hệ thống chạy có chủ ý và ghi nhật ký. |
| QT-DQ6 | Mọi quyết định xử lý lệch ghi `audit_log` kèm người quyết định (`QT-I5` ở mục 3.14). |
| QT-DQ7 | Đề xuất của tài liệu (task T4.C2 phần D, từ báo cáo T4.1). **Kênh đọc** (hiện thực bổ sung): `land_parcel.sync_error_queue` vào publication CDC (`common` V007) với danh sách cột không có dữ liệu cá nhân (bỏ `error_message`, `platform_value`, `external_value`, `resolution_note` và các cột định danh yêu cầu), qua dbt sang ClickHouse (`fact_sync_error`); `GET /admin/data-quality/issues`, `/issues/{id}`, `/summary` đọc từ đó và không còn trả `503`. `/issues` lọc theo `issue_code`, `admin_unit_code`, `severity`, `status`; phạm vi dữ liệu của cán bộ thực thi ở tầng truy vấn; mọi phản hồi có `meta.aggregated_at` (`QT-RP2`). `statistics_officer` chỉ đọc `/summary` tổng hợp, gọi `/issues` hoặc `/issues/{id}` trả `403 PERMISSION_DENIED` (`QT-DQ3`). Trường dẫn xuất: `detected_at` từ `first_seen_at`, `blocks_transaction` từ `locked_parcel`, `severity` từ `data_quality_threshold` đang hiệu lực khớp `flag_error_code` (không có thì `medium`), `id` và `sync_error_id` đều là `sync_error_queue.id`. Giá trị hai bên (`platform_value`, `external_value`) trả `null` vì không qua CDC: màn hình mở chi tiết từ `GET /admin/sync-errors/{id}` của `integration-gateway`. **Ghi**: `reporting-service` không ghi bảng của service khác; `POST /admin/data-quality/issues/{id}/resolve` là cùng quyết định với `POST /admin/sync-errors/{id}/resolve` (`QT-DQ2`), đề xuất giao diện gọi thẳng đường đó và đường của `reporting-service` giữ `503 INTEGRATION_NOT_CONNECTED` (`[CẦN CHỐT]` `CC-234`: bỏ đường dẫn này khỏi hợp đồng hay để `reporting-service` chuyển tiếp qua một RPC của `integration-gateway`). |

---

### 3.24 Tin tức và thông báo chính thức

Nhóm chức năng 8. Như nhóm biểu mẫu: **soạn và phát hành là hai endpoint khác nhau**.

| Phương thức | Đường dẫn | Vai trò | Mã quyền | Mô tả |
|---|---|---|---|---|
| GET | `/api/v1/news` | guest | `news.read_public` | Tin đã phát hành. Phân trang theo trang. Lọc loại tin bằng tham số `category`, nhận một hoặc nhiều giá trị của enum `news_category` (`policy`, `guide`, `announcement`, `price_notice`). Đề xuất của tài liệu (task T1.C6): tìm theo `q` (tiêu đề, tóm tắt), sắp xếp `sort` (`-published_at` mặc định, `published_at`), `meta.category_counts` là số tin theo từng loại để dựng số trên chip. |
| GET | `/api/v1/news/{slug}` | guest | `news.read_public` | Chi tiết một tin đã phát hành, kèm `version_history` (các phiên bản đã phát hành). Tham số `version_no` mở một phiên bản cũ đã phát hành (đề xuất, task T1.C6). Tin đã thu hồi vẫn mở được, kèm `withdrawn_at`, `withdraw_reason`, `withdrawn_by` (`AC-007`). |
| GET | `/api/v1/admin/news` | leader, admin | `news.draft` | Danh sách tin kể cả bản nháp và tin đã thu hồi. |
| POST | `/api/v1/admin/news/drafts` | leader, admin | `news.draft` | Tạo bản nháp tin. |
| PATCH | `/api/v1/admin/news/drafts/{id}` | leader, admin | `news.draft` | Sửa bản nháp. Header `If-Match` bắt buộc. |
| POST | `/api/v1/admin/news/drafts/{id}/publish` | leader | `news.publish` | **Phát hành** bản nháp. Endpoint riêng, quyền riêng. |
| POST | `/api/v1/admin/news/{id}/withdraw` | leader | `news.publish` | Thu hồi hoặc gỡ tin đã phát hành. Bắt buộc nêu lý do. |

| Quy tắc | Nội dung |
|---|---|
| QT-NW1 | `draft` và `publish` tách endpoint và tách quyền. Không có tham số `publish: true` trên endpoint soạn. |
| QT-NW2 | Người phát hành không được là người soạn bản nháp đó, kể cả khi có cả hai quyền: trả `403 PUBLISH_SELF_APPROVAL_FORBIDDEN` (`AC-006`). Từ task T4.C3 (đề xuất của tài liệu, thống nhất với `QT-TP2`): `details` `[{"field": "drafted_by", "issue": "same_as_drafter"}]`; người phát hành từng sửa bản nháp (người soạn cùng tham gia) cũng trả đúng dạng này. |
| QT-NW3 | Quản trị hệ thống soạn được nhưng **không** phát hành được (`AC-008`). |
| QT-NW4 | Tin đã phát hành không sửa trực tiếp: tạo bản nháp phiên bản mới rồi phát hành lại, bản cũ giữ trong lịch sử (`AC-007`). |
| QT-NW5 | Mỗi lần phát hành, thu hồi, gỡ tin ghi `audit_log` kèm cả người soạn và người phát hành. |
| QT-NW6 | `GET /api/v1/news` không cần đăng nhập, cache CDN 300 giây. Phản hồi **không** chứa mã hồ sơ, tên công dân hay số định danh: tin tức là nội dung chính sách và hướng dẫn, không phải thông báo về một hồ sơ cụ thể. Thông báo về một hồ sơ đi qua `notification`, không đi qua nhóm này. |
| QT-NW7 | Thu hồi tin **không** xoá bản ghi: tin chuyển sang trạng thái đã thu hồi, giữ nguyên nội dung và lịch sử, vì tin đã phát hành trên cổng của cơ quan nhà nước là một văn bản đã công bố. |
| QT-NW8 | Đề xuất của tài liệu (task T1.C6). Bốn trường của `NewsItem` chưa có cột nguồn trong `db/notification`: `effective_from` (ngày hiệu lực của văn bản, khác ngày phát hành, dùng ở `C-16`), `issuing_unit_name` (đơn vị phát hành, dùng ở `C-22` và cách sắp xếp "theo đơn vị phát hành"), `pdf_url` (bản PDF của `C-16`), và định dạng của `body`. Bốn trường trả `null` tới khi `CC-134` được chốt; giao diện không lấy ngày phát hành thay ngày hiệu lực. |
| QT-NW9 | Đề xuất của tài liệu (task T4.C0, từ báo cáo T4.4). `{id}` ở `/admin/news/drafts/{id}`, `/admin/news/drafts/{id}/publish` và `/admin/news/{id}/withdraw` đều là `news_article.id` (tin), không phải `news_article_version.id`: sửa và phát hành tác động lên phiên bản nháp hiện tại của tin, thu hồi tác động lên phiên bản đang phát hành. Thân tạo và sửa nháp là `NewsDraftWrite` (`article_id` chỉ ở `POST`, có thì tạo phiên bản nháp mới của tin đã có theo `QT-NW4`; `slug`, `category`, `title`, `summary`, `body`, `is_pinned`, `attachment_keys`); trường lạ trả `400`. Phản hồi của tạo, sửa, phát hành, thu hồi đều là `NewsItem`; ở `/admin/news**` `NewsItem` có thêm `article_status` (`news_article.status`), `published_version_no`, `is_pinned`, `attachment_keys`, và từ task T4.C3 `version_is_pinned` (`QT-NW13`). |
| QT-NW10 | Đề xuất của tài liệu (task T4.C0, theo hiện thực T4.4), chờ `CC-225`. **Bước duyệt là bước phát hành bởi người khác người soạn**: không có trạng thái `pending_review` trong `publishable_content_status` và không có endpoint gửi duyệt hay từ chối. `PUBLISH_SELF_APPROVAL_FORBIDDEN` (`QT-NW2`) áp cho người soạn bản nháp **và** mọi người đã sửa bản nháp đó, để người sửa cuối không tự phát hành được. Artboard `A-21` có trạng thái "Chờ duyệt": giao diện chưa dựng trạng thái này tới khi `CC-225` được trả lời. |
| QT-NW11 | Đề xuất của tài liệu (task T4.C0). Lý do thu hồi: `NewsWithdrawRequest.reason` chữ bắt buộc, ghi `news_article_version.withdraw_reason`. Artboard `A-21` đòi chọn lý do từ danh mục; danh mục chưa có: `CC-224`. Tới khi chốt, `reason_code` luôn vắng (có giá trị thì `400`). |
| QT-NW12 | Đề xuất của tài liệu (task T4.C0, thay `CẦN CHỐT: T4.4-NEWS-AUDIT-CATEGORY`). Dòng `audit_log` của phát hành, thu hồi tin (và mẫu thông báo, biểu mẫu cùng mẫu soạn và phát hành tách người) dùng `category = config_change`; không thêm giá trị vào `audit_action_category`. Mã thao tác `news.draft`, `news.publish`, `news.withdraw` (trùng mã quyền). |
| QT-NW13 | Đề xuất của tài liệu (task T4.C2 phần E, từ báo cáo T4.11, `CẦN CHỐT: T4.11-NEWS-PIN`). **Ghim là thuộc tính của phiên bản**: `is_pinned` trong thân bản nháp ghi vào `news_article_version.is_pinned` (`notification` V006), không đổi trang công khai. Khi phát hành (`news.publish`, người phát hành khác người soạn, `AC-006`), service chép giá trị của phiên bản vào `news_article.is_pinned` trong cùng giao dịch; thu hồi đặt `false`. Ghim hoặc bỏ ghim một tin đang phát hành là một phiên bản mới qua đủ hai bước. Từ task T4.C3 (đề xuất của tài liệu): CSDL buộc quy tắc này (`notification` V007) — tin `published` có `news_article.is_pinned` bằng `news_article_version.is_pinned` của phiên bản đang phát hành, tin `draft`, `withdrawn` có `is_pinned = false`, phiên bản đã rời nháp không đổi ghim. `NewsItem` ở `/admin/news**` mang hai trường: `is_pinned` là giá trị đang hiển thị công khai (của tin), `version_is_pinned` là ghim của phiên bản mà bản ghi trả về mô tả (bản nháp: giá trị sẽ có hiệu lực khi phát hành). Lý do: bản trước ghi `news_article.is_pinned` thẳng từ `PATCH` bản nháp nên người soạn đổi được trang công khai mà không qua người phát hành. Phương án khác (thao tác ghim riêng cần `news.publish`) thêm một đường dẫn mà không giữ được lịch sử ai ghim ở phiên bản nào. |

---

### 3.25 Báo cáo định kỳ

Nhóm chức năng 9. Khác với báo cáo tra cứu ở mục 3.12: nhóm này là **kỳ báo cáo có thời hạn nộp**, có người lập, có người chốt.

| Phương thức | Đường dẫn | Vai trò | Mã quyền | Mô tả |
|---|---|---|---|---|
| GET | `/api/v1/admin/periodic-reports` | recv, verif, leader, admin, stat | `periodic_report.read` | Danh sách kỳ báo cáo và trạng thái nộp. |
| GET | `/api/v1/admin/periodic-reports/{id}` | recv, verif, leader, admin, stat | `periodic_report.read` | Chi tiết một kỳ: số liệu, người lập, người chốt, hạn nộp. |
| POST | `/api/v1/admin/periodic-reports/{id}/prepare` | verif, leader, stat | `periodic_report.prepare` | Lập hoặc chỉnh số liệu một kỳ. Thân `{notes?}`, `If-Match` (task T4.C2 phần D). |
| POST | `/api/v1/admin/periodic-reports/{id}/finalize` | leader | `periodic_report.finalize` | Chốt kỳ và ký phát hành. Ký số và Idempotency bắt buộc. Thân `{signature}` (task T4.C2 phần D). |
| POST | `/api/v1/admin/periodic-reports/{id}/adjustments` | verif, leader, stat | `periodic_report.prepare` | Lập bản điều chỉnh của kỳ đã chốt, bắt buộc `adjust_reason` (`QT-PP9`). Thêm ở task T4.C2 phần D, đề xuất. |
| GET | `/api/v1/admin/periodic-report-schedules` | admin | `periodic_report.read` | Cấu hình kỳ báo cáo và thời hạn nộp. |
| PUT | `/api/v1/admin/periodic-report-schedules/{code}` | admin | `periodic_report.schedule.update` | Sửa cấu hình kỳ và thời hạn nộp. |

| Quy tắc | Nội dung |
|---|---|
| QT-PP1 | `prepare` và `finalize` tách endpoint và tách quyền: người lập số liệu không tự chốt kỳ. Người chốt phải khác người lập; trùng thì trả `403 PUBLISH_SELF_APPROVAL_FORBIDDEN`. |
| QT-PP2 | `finalize` bắt buộc chữ ký số cá nhân (`AC-031`). Thiếu thì trả `AUTH_SIGNATURE_REQUIRED`. |
| QT-PP3 | Kỳ đã chốt **không sửa được**. Sửa số liệu sau khi chốt nghĩa là lập một bản điều chỉnh kỳ đó, giữ bản đã chốt trong lịch sử. `prepare` vào kỳ đã chốt trả `422 CASE_INVALID_TRANSITION`. |
| QT-PP4 | Số liệu của kỳ **chốt tại thời điểm `finalize`** và lưu thành bản ghi, không tính lại mỗi lần đọc. Nếu tính lại thì một kỳ đã nộp sẽ cho số khác khi dữ liệu nền thay đổi, và số đã báo cáo không khớp số hiện trên hệ thống. |
| QT-PP5 | `periodic_report.read` theo phạm vi với ba vai trò cán bộ; `role_statistics_officer` xem toàn thành phố nhưng chỉ số liệu tổng hợp. |
| QT-PP6 | Mỗi lần chốt kỳ ghi `audit_log` kèm người lập và người chốt, và ghi mốc lên sổ cái đang là primary của pha hiện tại (mục 3.13a). |
| QT-PP7 | Quá hạn nộp thì sinh cảnh báo cho lãnh đạo đơn vị và vào báo cáo vi phạm thời hạn. Hệ thống không tự chốt kỳ hộ. Cảnh báo là sự kiện `periodic_report.overdue` (mục 4.2; thêm ở task T4.C2 phần D, đề xuất của tài liệu): `reporting-service` phát một lần khi kỳ chuyển `overdue`, `notification-service` gửi lãnh đạo đơn vị theo `admin_unit_code` (kỳ cấp thành phố: người nhận toàn thành phố). |
| QT-PP8 | `[CẦN CHỐT]` Danh sách kỳ báo cáo định kỳ phải nộp, biểu mẫu từng kỳ, nơi nhận và thời hạn nộp. Ai trả lời: Sở Nông nghiệp và Môi trường, và Văn phòng Đăng ký đất đai thành phố. |
| QT-PP9 | Đề xuất của tài liệu (task T4.C2 phần D, từ báo cáo T4.1). Bản điều chỉnh (`QT-PP3`) tạo bằng `POST /admin/periodic-reports/{id}/adjustments` `{adjust_reason}` (tối thiểu 10 ký tự): kỳ gốc phải `finalized` và chưa có bản điều chỉnh đang lập, khác thì `422 CASE_INVALID_TRANSITION`. Dòng mới mang `adjusts_report_id`, `adjust_reason`, cùng lịch, kỳ, phạm vi, `due_at` của kỳ gốc, `status = preparing` (ngoài `uq_pr_period` vì có `adjusts_report_id`); đi tiếp `prepare`, `finalize` như kỳ thường. Bản điều chỉnh được chốt thì kỳ gốc chuyển `adjusted`, số liệu và chữ ký của kỳ gốc giữ nguyên. Bản điều chỉnh không chuyển `overdue`. |

---

### 3.26 Chín nhóm chức năng và mô hình dữ liệu

Chín nhóm ở mục 3.17 đến 3.25 đã có mã quyền chốt ở [phân quyền](06-phan-quyen.md) mục 2.7, nhưng **bảng lưu trữ của một số nhóm chưa có trong [mô hình dữ liệu](03-mo-hinh-du-lieu.md) và `../specs/schema.sql`**. Trạng thái hiện tại, để người lập trình không đi tìm bảng không có:

| Nhóm | Bảng đã có | Trạng thái |
|---|---|---|
| Bản đồ chuyển đổi địa chỉ (3.17) | `admin_unit_mapping` | Đủ bảng. |
| Nhật ký gọi kết nối (3.18) | `integration_endpoint`, `sync_job`, `sync_error_queue` | Đủ cho trạng thái đầu nối và phiên đồng bộ. Bảng lưu **từng lần gọi** chưa có. |
| Biểu mẫu và mẫu thông báo (3.19) | `notification.template_code`, `system_setting` nhóm `template` | Bảng biểu mẫu và bảng phiên bản biểu mẫu chưa có. |
| Phiên và thiết bị cán bộ (3.20) | `audit_log.session_id` | Bảng phiên cán bộ chưa có. |
| Yêu cầu của chủ thể dữ liệu (3.21) | `consent`, `report_export_request` | Bảng yêu cầu của chủ thể dữ liệu chưa có. |
| Thời hạn lưu trữ (3.22) | — | Chưa có bảng. |
| Chất lượng dữ liệu (3.23) | `sync_error_queue`, `parcel_sync_status` | Đủ cho bản ghi lệch. Bảng ngưỡng gắn cờ chưa có. |
| Tin tức và thông báo chính thức (3.24) | — | Chưa có bảng. |
| Báo cáo định kỳ (3.25) | `report_export_request` | Đủ cho yêu cầu kết xuất. Bảng kỳ báo cáo chưa có. |

Phần xác thực cán bộ ở mục 2.2 và 3.1 đã khớp lược đồ từ task T0.7: theo D-08 bảng `officer` không còn cột mật khẩu hay bí mật yếu tố thứ hai, có `external_id` và `identity_source` (mặc định `keycloak`), hai bảng lịch sử mật khẩu và mã dự phòng đã bỏ, `officer_second_factor` chỉ còn tham chiếu credential và xác nhận của lãnh đạo ([mô hình dữ liệu](03-mo-hinh-du-lieu.md) mục 5.3, 5.12).

`[CẦN CHỐT]` Các bảng còn thiếu phải thêm vào migration trong `db/` và chương 03 **trước** khi lập trình, theo quy ước "cần giá trị mới thì thêm vào schema và chương 03 trước rồi mới dùng". Chương này cố ý **không** đặt tên bảng cho phần còn thiếu, để không sinh ra một tên thứ hai lệch với tên sẽ chốt ở chương 03. Ai trả lời: người phụ trách chương 03 mô hình dữ liệu.

---

## 4. Webhook và sự kiện nội bộ

### 4.1 Webhook vào (hệ thống ngoài gọi sàn)

| Đường dẫn | Người gọi | Xác thực | Nội dung |
|---|---|---|---|
| `POST /api/v1/webhooks/payment-gateway` | Cổng thanh toán Dịch vụ công quốc gia | Chữ ký trên thân yêu cầu, danh sách IP nguồn | Kết quả thanh toán. |
| `POST /api/v1/webhooks/notary` | Tổ chức công chứng | mTLS và chữ ký | Hợp đồng đã công chứng: số hợp đồng, thời điểm, tệp đã ký số. |
| `POST /api/v1/webhooks/ilis` | VNPT iLIS | mTLS | Thông báo thay đổi hồ sơ địa chính, nếu iLIS hỗ trợ. `[CẦN CHỐT]` iLIS có cung cấp webhook không — VNPT và Văn phòng Đăng ký đất đai trả lời. |
| `POST /api/v1/webhooks/treasury` | Kho bạc Nhà nước | mTLS và chữ ký | Thông báo biến động tài khoản tạm giữ, nếu Kho bạc hỗ trợ. `[CẦN CHỐT]` Kho bạc chỉ cung cấp sao kê theo lịch hay có webhook — Kho bạc Nhà nước TP Cần Thơ trả lời. |

Quy tắc chung cho webhook vào:

| Quy tắc | Nội dung |
|---|---|
| QT-W1 | Xác minh chữ ký trước khi đọc nội dung. Chữ ký sai trả 401 và ghi `audit_log` mã `webhook.signature_invalid`. |
| QT-W2 | Mỗi webhook có trường tham chiếu duy nhất lưu với ràng buộc `UNIQUE`, để lần đến trùng bị bỏ qua về mặt nghiệp vụ. Lần đến trùng trả `200` (không phải lỗi) để bên gửi không thử lại. Với `/webhooks/ilis` (đề xuất của tài liệu, task T2.C1, theo hiện thực T1.7b): trường tham chiếu là `webhook_ref` (bắt buộc; tên trường còn `CC-08`), lần đầu trả `201` với `status = queued` và `sync_job_id`, lần trùng trả `200` với `status = duplicate`; lược đồ ở `contracts/openapi/integration-gateway.openapi.yaml`. |
| QT-W3 | Trả 200 nhanh (dưới 1 giây), ghi việc cần xử lý vào outbox trong cùng giao dịch nhận webhook rồi xử lý bất đồng bộ (sự kiện nghiệp vụ qua Kafka, mục 4.2), để hệ thống ngoài không thử lại vô ích. |
| QT-W4 | Nội dung thông báo lưu vào cột `jsonb` để truy vết, **sau khi che dữ liệu cá nhân**, không lưu bản thô (sửa ở task T2.C1 cho khớp `integration_webhook_receipt` của `db/land_parcel/migrations/V005__integration_sync.sql`: cột `payload_masked`, `CHECK (masking_applied = true)`; [mô hình dữ liệu](03-mo-hinh-du-lieu.md) mục 10.26, [bảo mật](09-bao-mat.md) mục 9.11). Bản trước ghi "nội dung thô lưu nguyên", trái với ràng buộc của bảng. Đề xuất của tài liệu. |
| QT-W5 | Đề xuất của tài liệu (task T3.C1). Ba webhook đối tác tài chính, công chứng dùng xác thực `webhookSignature` (HMAC trên thân, theo hiện thực T3.1; thuật toán thật: `CC-15`, `CC-16`, `CC-18`), lược đồ thân `PaymentWebhookPayload`, `TreasuryWebhookPayload`, `NotaryWebhookPayload`. Hợp lệ và không trùng thì ghi biên nhận và hàng outbox trong cùng giao dịch, phát `payment.gateway_result_received`, `treasury.statement_entry_received`, `notary.result_received` (mục 4.2). `/webhooks/treasury`, `/webhooks/notary` trả `201` kèm `{receipt_id, webhook_ref, status: received}`; lần đến trùng trả `200` với `status = duplicate` theo `QT-W2`. |

### 4.2 Sự kiện nội bộ

**Theo bản chốt** (bảng 13.3 ở [kế hoạch thực thi](13-ke-hoach-thuc-thi.md), theo bản Technical Design): sự kiện nghiệp vụ giữa các service đi **Kafka**; RabbitMQ chỉ dùng cho tác vụ nền và gửi thông báo. Bản trước của mục này cho sự kiện nghiệp vụ đi RabbitMQ; đã sửa ở task T0.7 (`EV-01`).

Đề xuất của tài liệu về cách hiện thực, hợp đồng máy đọc được ở `../contracts/events/catalog.yaml`:

| Nội dung | Đề xuất |
|---|---|
| Topic | Một topic cho mỗi tiền tố tên sự kiện: `gddd.domain.<tiền tố>`, ví dụ `gddd.domain.case`, `gddd.domain.audit`. Không gian tên `gddd.domain.*` tách khỏi topic CDC `gddd.<schema>.<bảng>` của Debezium ([tích hợp](05-tich-hop.md) mục 5.15) |
| Khoá phân vùng | Theo từng sự kiện ở `catalog.yaml` (`partition_key`), thường là khoá bản ghi gốc, để mọi sự kiện của một hồ sơ hay một thửa giữ đúng thứ tự |
| Nhóm tiêu thụ | Mỗi service tiêu thụ một nhóm, tên bằng tên service |
| Dead letter | Thất bại sau 5 lần thử lại thì chuyển sang topic `gddd.domain.dlt.<service tiêu thụ>` (`QT-E2`). Tên service giữ nguyên văn, kể cả hậu tố `-service`, ví dụ `gddd.domain.dlt.notification-service` (đề xuất của tài liệu, ghi ở `contracts/events/catalog.yaml`) |
| Số phân vùng, hệ số nhân bản, thời hạn giữ | `[CẦN CHỐT]` (`EV-02`). Ai trả lời: đơn vị quản trị hạ tầng của Sở Nông nghiệp và Môi trường |
| Phiên bản danh mục (`catalog_version` ở `catalog.yaml`) | Đề xuất của tài liệu (task T2.C1): tăng 1 khi danh mục đổi phá tương thích (xoá hoặc đổi tên sự kiện; đổi topic, khoá phân vùng, `aggregate_type` của sự kiện đã có; bỏ một phiên bản schema đang phát). Thêm sự kiện mới, thêm người tiêu thụ, thêm phiên bản schema phát song song theo QT-E4 thì **không** tăng; bên tiêu thụ bỏ qua sự kiện chưa biết. Hiện là `1`: từ T0.4 tới nay chỉ thêm sự kiện. `event_version` của từng sự kiện theo QT-E4, độc lập với số này |

Mẫu transactional outbox là bắt buộc: service ghi `outbox_event` trong schema của chính nó, trong cùng giao dịch nghiệp vụ; một job của chính service đọc và phát lên Kafka. Bảng `outbox_event` có đủ cột của vỏ chung dưới đây ([mô hình dữ liệu](03-mo-hinh-du-lieu.md) mục 10.9). `aggregate_id` là chuỗi: `uuid` dạng chuẩn, hoặc khoá text nguyên văn với bản ghi gốc khoá text như `integration_endpoint`.

Vỏ chung của mọi sự kiện:

```json
{
  "event_id": "01932bf0-b00b-7bc8-0901-122334455667",
  "event_name": "case.state_changed",
  "event_version": 1,
  "occurred_at": "2026-12-08T14:32:08+07:00",
  "aggregate_type": "transaction_case",
  "aggregate_id": "01932b90-4004-7d5e-bf60-718293a4b5c6",
  "actor": { "kind": "officer", "id": "01932b4f-2d88-7c04-b1a7-5e9d0c7f6a12", "label": "Trần Hải" },
  "request_id": "01JF8K2M4QX7V9ZB3N6T5R8W1A",
  "payload": {}
}
```

| Tên sự kiện | Phát khi | Người tiêu thụ | `payload` |
|---|---|---|---|
| `case.created` | Tạo hồ sơ nháp | audit | `case_id`, `case_code`, `case_type`, `parcel_code`, `admin_unit_code` |
| `case.submitted` | Công dân gửi hồ sơ | notification, case (SLA), audit, reporting | `case_id`, `case_code`, `submitted_at`, `current_step_due_at`, `registry_branch_id` |
| `case.state_changed` | Mọi lần chuyển trạng thái | notification, reporting, audit, listing | `case_id`, `case_code`, `from_state`, `to_state`, `step_no`, `action_code`, `reject_reason_code`, `current_step_due_at` |
| `case.assigned` | Phân công hoặc chuyển cán bộ | notification, reporting | `case_id`, `officer_id`, `assignment_reason`, `previous_officer_id` |
| `case.party_linked` | Gắn một bên giao dịch với tài khoản công dân theo băm số định danh (QT-C19; T3.C2, đề xuất, CC-204) | notification (công dân vừa được gắn) | `case_id`, `case_code`, `case_type`, `case_party_id`, `party_role`, `citizen_id`, `linked_at`, `admin_unit_code` |
| `case.sla_breached` | Vượt thời hạn bước hiện tại | notification (cán bộ phụ trách và lãnh đạo khu vực), reporting | `case_id`, `case_code`, `step_no`, `due_at`, `breach_days` |
| `case.supplement_requested` | Yêu cầu bổ sung | notification | `case_id`, `supplement_request_id`, `requested_document_types`, `due_at` |
| `case.supplement_expired` | Quá hạn 15 ngày | notification, case | `case_id`, `supplement_request_id` |
| `case.suspended` | Tạm dừng | notification, payment (xử lý tiền cọc) | `case_id`, `reason_code`, `related_restriction_id` |
| `case.rejected` | Từ chối | notification | `case_id`, `reject_reason_code`, `legal_basis`, `appeal_deadline_at` |
| `case.risk_flagged` | Sinh cờ rủi ro | notification (cán bộ), reporting | `case_id`, `flag_code`, `severity`, `detected_value`, `threshold_value` |
| `case.completed` | Hoàn tất đăng ký biến động (cấp Giấy chứng nhận mới với chuyển nhượng, tặng cho, thừa kế) | notification, reporting, listing | `case_id`, `case_type`, `new_certificate_id` (null với thế chấp, cho thuê: không cấp Giấy chứng nhận mới; đề xuất của tài liệu, task T3.C1), `completed_at` |
| `listing.published` | Công bố tin | reporting | `listing_id`, `case_id`, `price_vnd`, `admin_unit_code` |
| `listing.price_changed` | Đổi giá rao | notification (người đã lưu tin) | `listing_id`, `old_price_vnd`, `new_price_vnd` |
| `listing.delisted` | Gỡ tin | notification (người đã lưu tin) | `listing_id`, `delist_reason` |
| `parcel.synced` | Đồng bộ xong một thửa | — | `parcel_id`, `sync_status`, `changed_fields` |
| `parcel.locked` | Tạm khoá do lệch dữ liệu | notification (cán bộ), case, integration-gateway | `parcel_id`, `sync_status`, `sync_error_id` |
| `parcel.unlocked` | Mở lại sau khi xử lý lệch | notification | `parcel_id`, `resolved_by` |
| `parcel.trade_status_changed` | Trạng thái giao dịch của thửa đổi (QT-R8) | reporting (chỉ mục công khai), case | `parcel_id`, `admin_unit_code`, `from_status`, `to_status`, `trade_status_reason` (đề xuất của tài liệu, thêm ở task T2.C2) |
| `restriction.created` | Ghi nhận văn bản ngăn chặn | case (tự tạm dừng hồ sơ), notification, audit | `restriction_id`, `parcel_id`, `restriction_type`, `impact`, `affected_case_ids` (có thể rỗng; case tự tìm hồ sơ mở theo mã thửa) |
| `restriction.expiring` | Sắp hết hiệu lực trong 30 ngày | notification (cán bộ) | `restriction_id`, `effective_to` |
| `restriction.released` | Xác nhận gỡ chặn | case, notification | `restriction_id`, `parcel_id`, `released_by` |
| `payment.order_created` | Tạo đơn nộp tiền | notification | `payment_order_id`, `order_code`, `total_amount_vnd`, `transfer_memo` |
| `payment.settled` | Khoản đã nộp và đã đối soát | case (kiểm đủ nghĩa vụ hai bên), notification, reporting | `payment_order_id`, `payment_transaction_id`, `fee_item_ids`, `receipt_no`, `settled_at` |
| `payment.failed` | Nộp thất bại | notification | `payment_transaction_id`, `failure_code` |
| `payment.reconciliation_mismatch` | Lệch khi đối soát Kho bạc | notification (lãnh đạo), audit | `reconciliation_id`, `status`, `difference_vnd`, `treasury_ref` |
| `payment.gateway_result_received` | Nhận kết quả thanh toán hợp lệ từ Cổng thanh toán (tạm tin, chưa phải đã thu) | payment (cập nhật lần nộp ở trạng thái tạm tin) | `receipt_id`, `order_code`, `provider_txn_ref`, `amount_vnd`, `gateway_status`, `paid_at`, `channel`, `receipt_no`, `received_at` (đề xuất của tài liệu, task T3.C1; bên phát integration-gateway; khoản chỉ sang trạng thái đã nộp khi đối soát Kho bạc khớp, QT-F8) |
| `escrow.deposited` | Nộp cọc xong | case, notification | `escrow_deposit_id`, `case_id`, `amount_vnd`, `hold_until` |
| `escrow.overdue` | Quá 30 ngày chưa ký hợp đồng | notification (cán bộ và hai bên) | `escrow_deposit_id`, `case_id`, `hold_until` |
| `escrow.released` | Giải ngân cho bên bán | notification, reporting | `escrow_deposit_id`, `treasury_ref`, `amount_vnd` |
| `escrow.refunded` | Hoàn trả bên đặt cọc | notification, reporting | `escrow_deposit_id`, `treasury_ref`, `amount_vnd` |
| `escrow.disputed` | Chuyển sang tranh chấp | notification | `escrow_deposit_id`, `dispute_note` |
| `complaint.submitted` | Gửi phản ánh, kiến nghị, khiếu nại, tố cáo | notification (đơn vị được chuyển) | `complaint_id`, `complaint_code`, `complaint_type`, `due_at` |
| `complaint.answered` | Đã trả lời | notification (công dân) | `complaint_id`, `conclusion` |
| `complaint.due_soon` | Còn 3 ngày tới hạn trả lời | notification (cán bộ, lãnh đạo) | `complaint_id`, `due_at` |
| `privacy_request.due_soon` | Yêu cầu của chủ thể dữ liệu còn `reminder_before_hours` giờ tới hạn 72 giờ (QT-PR5; đề xuất của tài liệu, task T4.C0) | notification (cán bộ được giao, lãnh đạo đơn vị) | `request_id`, `request_code`, `due_at`, `admin_unit_code`, `assigned_officer_id` (thêm ở task T4.C2, đề xuất: cán bộ được giao nhận thông báo cùng lãnh đạo đơn vị) |
| `privacy_request.overdue` | Yêu cầu của chủ thể dữ liệu quá hạn 72 giờ chưa trả lời (QT-PR6; đề xuất của tài liệu, task T4.C0) | notification (lãnh đạo đơn vị), reporting (báo cáo vi phạm thời hạn) | `request_id`, `request_code`, `due_at`, `admin_unit_code`, `assigned_officer_id` (thêm ở task T4.C2, đề xuất: cán bộ được giao nhận thông báo cùng lãnh đạo đơn vị) |
| `periodic_report.overdue` | Kỳ báo cáo định kỳ quá hạn nộp mà chưa chốt (QT-PP7; đề xuất của tài liệu, task T4.C2) | notification (lãnh đạo đơn vị) | `periodic_report_id`, `schedule_code`, `period_label`, `due_at`, `admin_unit_code` |
| `sync.started` | Bắt đầu phiên đồng bộ | — | `sync_job_id`, `endpoint_code`, `job_type` |
| `sync.completed` | Kết thúc phiên đồng bộ | reporting | `sync_job_id`, `status`, `records_read`, `records_error` |
| `sync.failed` | Phiên đồng bộ lỗi | notification (quản trị hệ thống) | `sync_job_id`, `endpoint_code`, `error_summary` |
| `sync.error_queued` | Thêm bản ghi vào hàng đợi lỗi | notification (cán bộ địa chính), land-parcel | `sync_error_id`, `error_code`, `parcel_id`, `occurrence_count` |
| `sync.error_resolved` | Cán bộ đã quyết định xử lý một lỗi đồng bộ (QT-I6) | land-parcel (thực hiện QT-I2, QT-I3, QT-I4) | `sync_error_id`, `parcel_id`, `ilis_parcel_id`, `resolution_action`, `admin_unit_code`, `unlock_parcel` (đề xuất của tài liệu, thêm ở task T2.C2) |
| `ilis.parcel_snapshot_synced` | Lấy về ảnh dữ liệu của một thửa từ iLIS và đối chiếu không lệch | land-parcel (cập nhật bản sao đọc) | `ilis_parcel_id`, `parcel_id`, `sync_job_id`, `source_updated_at`, `fetched_at`, `parcel`, `certificates`, `land_users`, `restrictions` |
| `integration.degraded` | Độ trễ vượt ngưỡng cảnh báo hoặc bộ ngắt mạch mở | notification (quản trị hệ thống) | `endpoint_code`, `avg_latency_ms`, `circuit_state` |
| `treasury.statement_entry_received` | Nhận thông báo biến động tài khoản hợp lệ từ Kho bạc | payment (đối soát sớm một bút toán) | `receipt_id`, `treasury_ref`, `account_no`, `direction`, `amount_vnd`, `memo`, `value_date`, `occurred_at`, `received_at` (đề xuất của tài liệu, task T3.C1; bên phát integration-gateway; đối soát 06:00, 18:00 vẫn là nguồn đủ, CC-15) |
| `notary.result_received` | Nhận kết quả công chứng hợp lệ từ tổ chức công chứng | case (ghi kết quả công chứng, bước 6) | `receipt_id`, `case_code`, `dossier_ref`, `notary_ref`, `outcome`, `contract_no`, `notarized_at`, `notary_office`, `refusal_reason`, `document_digest`, `received_at` (đề xuất của tài liệu, task T3.C1; bên phát integration-gateway) |
| `tax.notice_received` | Cơ quan thuế ra thông báo nghĩa vụ tài chính hoặc từ chối tờ khai | case (ghi thông báo nghĩa vụ tài chính, bước 7) | `tracking_id`, `case_id`, `case_code`, `declaration_ref`, `declaration_id`, `outcome`, `tax_notice_no`, `determined_at`, `due_at`, `items`, `total_vnd`, `reject_reason`, `result_at` (đề xuất của tài liệu, task T3.C1; bên phát integration-gateway, tác vụ đồng bộ nghĩa vụ thuế; số thuế do cơ quan thuế xác định, sàn không tính lại) |
| `audit.entry_recorded` | Mọi hành động phải ghi nhật ký kiểm toán, trong cùng giao dịch với hành động | audit | `category`, `action_code`, `action_label`, `actor_role_code`, `target_type`, `target_id`, `target_label`, `result`, `admin_unit_code`, `client_ip`, `user_agent`, `session_id`, `details`, `is_sensitive`, `anchor_mode`, `ledger_record`, `source_service` (thêm ở task T2.C2, không bắt buộc trong v1) |
| `audit.anchor_confirmed` | Lô ghi mốc đã được xác nhận trên sổ cái | — | `anchor_id`, `network`, `tx_hash`, `block_number`, `event_count` |
| `audit.anchor_failed` | Lô ghi mốc chuyển `failed`: sai lệch toàn vẹn hoặc hợp đồng ghi mốc từ chối (revert); lô vẫn được kiểm lại, không bị bỏ | notification (quản trị hệ thống) | `anchor_id`, `network`, `last_error`, `retry_count` |
| `audit.ledger_primary_changed` | Lớp sổ cái đang là primary đã đổi (cutover theo lộ trình ở mục 3.13a) | notification (quản trị hệ thống và lãnh đạo đơn vị) | `from_network`, `to_network`, `changed_by`, `effective_at` |
| `security.alert_raised` | Đăng nhập sai liên tiếp, đăng nhập ngoài giờ, kết xuất hàng loạt bất thường; các mã đã có trong danh mục ở chương 09 mục 9.5: verification_code_scanning, ip_out_of_range, second_factor_reset, integration_verbose_logging_enabled, integration_verbose_logging_disabled, webhook_signature_invalid, ledger_unknown_anchor (liệt kê ở task T4.C0) | notification (lãnh đạo, quản trị hệ thống); blockchain (ghi `audit_log` để xem lại và ghi nhận đã xem, task T2.C3) | `alert_code`, `actor_label`, `client_ip_hash`, `details`, `admin_unit_code` (v2 từ task T2.C2: băm HMAC của IP thay IP dạng rõ, theo QT-VC6 và QT-E3; trường mã phường, xã tuỳ chọn thêm ở task T2.C5, đề xuất, tương thích ngược trong v2) |
| `security.session_revoked` | Phiên cán bộ bị thu hồi: thu hồi một phiên, mọi phiên, khoá tài khoản, đăng xuất | mọi service kiểm token cán bộ (danh sách thu hồi, QT-SS7), notification (chủ tài khoản, QT-SS8) | `sid`, `officer_id`, `revoked_until`, `revoked_by_self`, `reason`, `revoked_by` (đề xuất của tài liệu, thêm ở task T2.C2; trường cuối không bắt buộc, thêm ở task T2.C3. Cận trên chấp nhận được của thời điểm giữ trong danh sách thu hồi: hạn phiên cộng thời hạn access token) |
| `setting.changed` | Thay đổi cấu hình | audit, các service đọc lại cấu hình | `setting_key`, `old_value`, `new_value`, `changed_by_officer_id` |

Quy tắc tiêu thụ:

| Quy tắc | Nội dung |
|---|---|
| QT-E1 | Mọi consumer phải chịu được việc nhận trùng cùng `event_id` (xử lý một lần theo `event_id` lưu trong Redis 24 giờ). |
| QT-E2 | Thất bại sau 5 lần thử lại thì vào dead letter: sự kiện Kafka sang topic `gddd.domain.dlt.<service tiêu thụ>`, tác vụ RabbitMQ sang exchange `gddd.dlx`. Không bỏ thông điệp. `[CẦN CHỐT]` ai đọc dead letter và hiện ở màn hình nào (`EV-05`): bản trước ghi tiếp vào `sync_error_queue`, nhưng bảng đó chỉ dành cho lỗi đồng bộ có `endpoint_code`. Ai trả lời: kiến trúc trưởng dự án cùng Văn phòng Đăng ký đất đai. |
| QT-E3 | `payload` không chứa dữ liệu cá nhân dạng rõ: chỉ khoá đại diện và các trường đã che một phần. Consumer cần dữ liệu đầy đủ thì đọc lại từ cơ sở dữ liệu. |
| QT-E5 | `audit.entry_recorded` là đường **duy nhất** để service khác `blockchain-service` đưa một bản ghi vào `audit_log` (quyết định ngày 10/12/2026, [kế hoạch thực thi](13-ke-hoach-thuc-thi.md) mục 13.2). Service ghi sự kiện vào `outbox_event` trong cùng giao dịch với hành động; `aggregate_id` là mã bản ghi kiểm toán và thành `audit_log.id`. Với hành động thuộc danh sách bắt buộc ghi mốc ([bảo mật](09-bao-mat.md) mục 9.6), `ledger_record` phải khác `null`; schema chặn `null` khi `category = 'case_decision'`. Không có trường, cờ hay giá trị nào bỏ được việc ghi mốc. |
| QT-E4 | Thêm trường vào `payload` không tăng `event_version`. Xoá hoặc đổi nghĩa trường thì tăng `event_version` và phát song song hai phiên bản tối thiểu 3 tháng. |
