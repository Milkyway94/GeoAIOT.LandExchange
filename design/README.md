# Thiết kế giao diện — 58 tệp artboard

Mỗi tệp `.dc.html` là một màn hình hoàn chỉnh, mở trực tiếp bằng trình duyệt được. Gói này
có **58 tệp: 43 bản máy tính và 15 bản điện thoại**. `canvas.json` mô tả vị trí và kích
thước các artboard trên bốn trang canvas:

| Trang | Số artboard | Nội dung |
|---|---|---|
| `public` | 22 | Cổng công dân |
| `admin` | 21 | Cổng quản trị |
| `mobile` | 15 | Bản điện thoại, khung 390px |
| `page-vzasin` | 1 | Artboard do người dùng tạo trên canvas, không kèm tệp trong gói này |

Tổng trên canvas là 59 artboard; 58 có tệp trong gói, artboard thứ 59 chỉ có trên artifact
gốc.

**Hệ thiết kế này là bản chuẩn**, chủ đầu tư chốt ngày 10/12/2026. Bản design system riêng
mang tên `CTLAND` đã bị thay thế, không dùng. Xem `docs/08-design-system.md` mục 8.0 về
những gì tuyệt đối không lấy lại từ bản đó.

## Hai điều cần biết khi mở tệp

**Ảnh không hiện.** Các artboard tham chiếu ảnh bằng đường dẫn `/_blob/<mã>` — đó là ảnh
đã tải lên máy chủ artifact, không kèm trong gói này. Mở tệp cục bộ sẽ thấy khung ảnh trống,
phần còn lại của thiết kế vẫn đúng. Xem bản đầy đủ có ảnh tại artifact gốc trên claude.ai.

**Số liệu là dữ liệu minh hoạ.** Mọi con số trên thiết kế (số hồ sơ, giá đất, số tiền, mã
giấy chứng nhận, tên người) đều là dữ liệu giả để minh hoạ bố cục, không phải số thật của
TP Cần Thơ. Không dùng làm cơ sở lập dự toán hay báo cáo.

## Dùng khi lập trình giao diện

Các trường hiển thị, trạng thái, nhãn và thông báo trên artboard là **yêu cầu đã chốt với
chủ đầu tư**. Khi dựng một màn hình, mở artboard tương ứng và lấy nội dung từ đó thay vì tự
nghĩ bố cục. `docs/07-man-hinh.md` có bảng tra từ tên tệp sang route và API.

Biến CSS, lớp thành phần và thang cỡ chữ dùng trong các tệp này được lập thành bảng ở
`docs/08-design-system.md`. Khối `<style>` ở đầu mỗi tệp là bản dùng chung, giống nhau giữa
các artboard cùng cổng.

## Tệp theo cổng

**Cổng công dân:** Main, Search, MapSearch, PropertyDetail, Login, Onboarding,
CitizenDashboard, MyParcels, SubmitTransaction, CitizenCaseDetail, Payment, LandPriceLookup,
Guide, Complaints, Account, Legal

**Cổng quản trị:** AdminDashboard, TransactionCases, CaseDetail, OfficerVerify, Restrictions,
LandParcelManagement, Escrow, UserManagement, Reports, AuditLog, Integrations, Settings

**Bản điện thoại:** tiền tố `M-`, 15 tệp
