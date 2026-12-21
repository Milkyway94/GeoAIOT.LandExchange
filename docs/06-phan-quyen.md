# Chương 06 — Vai trò, phân quyền và phạm vi dữ liệu

File này trả lời câu hỏi: hệ thống có những vai trò nào, vai trò nào làm được việc gì, cán bộ đăng nhập bằng cách nào, cán bộ thấy được dữ liệu của địa bàn nào, và việc kiểm tra quyền thực hiện ở đâu trong luồng xử lý một yêu cầu. Người cần đọc: lập trình viên tầng API, người thiết lập hệ thống cho đơn vị nghiệp vụ, và bộ phận an toàn thông tin khi nghiệm thu.

Tên vai trò, tên trường và tên enum lấy từ [chương tổng quan](00-tong-quan.md) mục Thuật ngữ. Điều kiện trạng thái hồ sơ cho từng hành động lấy từ [chương nghiệp vụ](01-nghiep-vu.md) mục 3.2.

---

## 1. Danh sách vai trò

**Theo bản chốt** (D-01, kết quả ghi ngày 10/12/2026 ở [kế hoạch thực thi](13-ke-hoach-thuc-thi.md) mục 13.2): hệ thống dùng bộ vai trò của bộ tài liệu này — bốn vai trò cán bộ `receiving_officer`, `verification_officer`, `unit_leader`, `system_admin`, cùng công dân, người đại diện tổ chức và cán bộ thống kê — và bộ **90 mã quyền** theo bản chốt D-01 ở mục 2.8 (hiện có 94 mã sau bốn mã đề xuất thêm ở task T3.C1 và luồng uỷ quyền công dân). **Không dùng** các vai trò Broker, ProvinceAdmin, Auditor của bản Technical Design. Các vai trò Citizen, LandOfficer, SystemAdmin của bản Technical Design không phải tên dùng trong mã nguồn; tên dùng là tên ở mục 1.1 đến 1.3 và trong bảng `role` của `../specs/schema.sql`.

D-01 chốt bộ vai trò, không trả lời câu hỏi chi tiết về cán bộ thống kê ở mục 1.3: vai trò đó vẫn chưa có dòng trong bảng `role` và chưa có dòng gán quyền, xem mục 2.8.

### 1.1 Bốn vai trò cán bộ

| Vai trò | Mã | Đơn vị | Việc chính |
|---|---|---|---|
| Cán bộ tiếp nhận | `receiving_officer` | UBND cấp xã, qua Trung tâm Phục vụ hành chính công | Tiếp nhận hồ sơ ở bước 2, yêu cầu bổ sung khi thiếu thành phần hồ sơ, từ chối khi không thuộc thẩm quyền |
| Cán bộ xác thực | `verification_officer` | Chi nhánh Văn phòng Đăng ký đất đai khu vực I–XXVIII | Xác thực pháp lý ở bước 3, kiểm 4 điều kiện Điều 55, duyệt, từ chối, yêu cầu bổ sung, chuyển cán bộ, ghi nhận ngăn chặn, đăng bộ ở bước 7 |
| Lãnh đạo đơn vị | `unit_leader` | Chi nhánh Văn phòng Đăng ký đất đai, Văn phòng Đăng ký đất đai thành phố, Sở Nông nghiệp và Môi trường | Duyệt hồ sơ vượt ngưỡng giá trị, phê duyệt kết xuất trên 500 bản ghi, phân công và cân đối tải, nhận cảnh báo leo thang |
| Quản trị hệ thống | `system_admin` | Sở Nông nghiệp và Môi trường | Quản lý người dùng và phân quyền, cấu hình SLA và ngưỡng kiểm soát, danh mục hành chính, bảng giá đất, đầu nối. **Không được xem nội dung hồ sơ nghiệp vụ** |

### 1.2 Hai vai trò bên dân

| Vai trò | Mã | Danh tính | Việc chính |
|---|---|---|---|
| Công dân | `citizen` | VNeID mức 2 | Khai và gửi hồ sơ cho thửa đất mình đứng tên, đặt cọc, nộp nghĩa vụ tài chính, theo dõi hồ sơ, gửi phản ánh và khiếu nại, quản lý uỷ quyền và dữ liệu cá nhân |
| Người đại diện tổ chức | `organization_rep` | VNeID mức 2 gắn định danh tổ chức mức 2 | Như công dân, nhưng thực hiện cho thửa đất đứng tên tổ chức. Bắt buộc dùng định danh tổ chức từ 01/7/2025 |

Bảng `role` trong `../specs/schema.sql` chỉ nạp bốn mã vai trò cán bộ ở mục 1.1. Ba mã `citizen`, `organization_rep` và `service_account` không có dòng trong bảng `role`: bên dân nhận diện bằng `actor_kind = 'citizen'` cùng `citizen.represented_organization_id`, còn tài khoản dịch vụ nhận diện bằng `actor_kind = 'system'`. Không sinh mã nguồn tra ba mã này trong bảng `role`.

Người được uỷ quyền không phải một vai trò riêng. Người được uỷ quyền đăng nhập bằng VNeID của chính mình với vai trò `citizen`, và thao tác trên thửa đất của người uỷ quyền trong phạm vi `delegation` còn hiệu lực. Xem mục 6.

### 1.3 Vai trò hệ thống

| Vai trò | Mã | Dùng cho |
|---|---|---|
| Tài khoản dịch vụ | `service_account` | Tiến trình nền của sàn: đối soát Kho bạc, đồng bộ iLIS, chạy kiểm điều kiện tự động, chuyển trạng thái theo thời hạn, ghi mốc lên lớp sổ cái đang là primary, gửi thông báo |

Quy tắc với `service_account`:

- Mỗi tiến trình nền có một tài khoản dịch vụ riêng, phạm vi quyền hẹp nhất đủ làm việc của nó. Không dùng một tài khoản dịch vụ chung cho mọi tiến trình.
- Không đăng nhập qua giao diện được; chỉ xác thực bằng khoá dịch vụ, có thời hạn và quay vòng được. Đề xuất của tài liệu: mỗi tài khoản dịch vụ là một client riêng trong realm cán bộ của Keycloak, lấy token bằng luồng client credentials (mục 5.3).
- Mọi hành động của tài khoản dịch vụ ghi nhật ký kiểm toán với `actor_role_code = service_account` và tên tiến trình, để phân biệt với hành động của người.
- Tài khoản dịch vụ **không được** thực hiện các hành vi mà nghiệp vụ yêu cầu ký số của người: duyệt, từ chối, sửa dữ liệu pháp lý, gỡ chặn, ra lệnh giải ngân.

`[CẦN CHỐT]` Màn hình `UserManagement.dc.html` thể hiện bốn cột vai trò: Quản trị viên, Cán bộ xác thực, Cán bộ thống kê, Công dân — không có Cán bộ tiếp nhận và Lãnh đạo đơn vị, nhưng lại có Cán bộ thống kê (đơn vị Chi cục Thống kê, phạm vi toàn thành phố, chỉ số liệu tổng hợp, không xem được thông tin cá nhân chủ sử dụng). Câu hỏi: hệ thống có bao nhiêu vai trò cán bộ chính thức, và Cán bộ thống kê là vai trò thứ năm hay là một cấu hình phạm vi dữ liệu của vai trò khác. Ai trả lời: Sở Nông nghiệp và Môi trường cùng Văn phòng Đăng ký đất đai thành phố. Trong khi chờ, tài liệu này giữ bốn vai trò cán bộ theo bản chốt D-01 và mô tả Cán bộ thống kê (`statistics_officer`) như một vai trò dự kiến ở mục 2, cột riêng. D-01 đã đưa cán bộ thống kê vào bộ vai trò nhưng không chốt phạm vi quyền và đơn vị của vai trò này, nên câu hỏi ở đây vẫn mở.

### 1.4 Vai trò và năm hình thức giao dịch

Giai đoạn 1 xử lý cả năm hình thức giao dịch: chuyển nhượng, thế chấp, tặng cho, thừa kế, cho thuê. Máy trạng thái và danh mục giấy tờ khác nhau theo từng hình thức, xem [chương nghiệp vụ](01-nghiep-vu.md).

Câu hỏi phải trả lời cho ma trận quyền: một cán bộ có quyền `case.approve` thì có tự động duyệt được cả năm hình thức, hay quyền phải tách theo hình thức giao dịch?

**Khuyến nghị của tài liệu này: không tách quyền theo hình thức giao dịch ở tầng vai trò, mà thêm một chiều giới hạn thứ ba là "hình thức giao dịch được giao", độc lập với vai trò và với phạm vi dữ liệu.**

Lý do không tách ở tầng vai trò:

- Nhân lên vai trò theo hình thức giao dịch sẽ tạo ra số vai trò bằng 4 nhân 5 và làm bảng ánh xạ vai trò với quyền không đọc được nữa.
- Năng lực xử lý theo hình thức giao dịch là việc phân công nhân sự của đơn vị, không phải thuộc tính của vai trò. Thừa kế và tặng cho khó hơn chuyển nhượng về mặt pháp lý, nhưng ai được giao xử lý loại nào là quyết định của lãnh đạo chi nhánh và thay đổi theo thời gian.
- Nếu đưa vào vai trò thì mỗi lần đơn vị đổi phân công lại phải sửa cấu hình vai trò, là việc của quản trị hệ thống, trong khi đây phải là việc của lãnh đạo đơn vị.

Cách thực hiện khuyến nghị:

| Nội dung | Thiết kế |
|---|---|
| Nơi lưu | Bảng `officer_assigned_case_type` ([mô hình dữ liệu](03-mo-hinh-du-lieu.md) mục 5.15): một dòng cho mỗi cặp tài khoản và hình thức giao dịch. Mặc định khi tạo tài khoản là nạp đủ năm dòng |
| Ai đặt | Lãnh đạo đơn vị, không phải quản trị hệ thống. Thay đổi ghi nhật ký kiểm toán |
| Áp ở đâu | Chặng 2 trong luồng kiểm quyền ở mục 7.1, ngay sau khi kiểm mã quyền và trước khi kiểm phạm vi dữ liệu. Thất bại trả 403 |
| Áp cho hành động nào | Chỉ các hành động mang tính quyết định: `case.intake`, `case.verify.claim`, `case.eligibility.decide`, `case.approve`, `case.approve.dual`, `case.reject`. Các hành động đọc không áp giới hạn này, vì cán bộ vẫn phải tra cứu được hồ sơ của hình thức khác trên cùng thửa đất (một thửa được có nhiều hồ sơ mở theo ma trận tương thích, xem [chương nghiệp vụ](01-nghiep-vu.md)) |
| Hệ quả vận hành | Phải có báo cáo "hình thức giao dịch nào trong địa bàn nào không có cán bộ nào được giao", nếu không sẽ có hồ sơ không ai nhận được việc |

`[CẦN CHỐT]` Đơn vị có muốn giới hạn cán bộ theo hình thức giao dịch hay cho mọi cán bộ xác thực xử lý cả năm hình thức? Ai trả lời: Văn phòng Đăng ký đất đai thành phố. Nếu câu trả lời là không giới hạn thì bảng `officer_assigned_case_type` vẫn giữ trong lược đồ với giá trị mặc định là đủ năm dòng, để sau bật được mà không sửa nghiệp vụ.

---

## 2. Ma trận quyền

Giá trị trong ô:

| Ký hiệu | Nghĩa |
|---|---|
| Có | Được phép, không giới hạn phạm vi địa bàn |
| Phạm vi | Được phép, chỉ với dữ liệu thuộc đơn vị hành chính phụ trách |
| Của mình | Chỉ với dữ liệu của chính mình hoặc được uỷ quyền |
| Duyệt | Được phép nhưng phải có phê duyệt của lãnh đạo đơn vị trước khi hoàn tất |
| Tổng hợp | Chỉ xem số liệu tổng hợp, không xem bản ghi chi tiết và không xem thông tin cá nhân |
| Không | Không được phép |

### 2.1 Hồ sơ giao dịch

| Chức năng | Mã quyền | `receiving_officer` | `verification_officer` | `unit_leader` | `system_admin` | `statistics_officer` | `citizen` | `organization_rep` |
|---|---|---|---|---|---|---|---|---|
| Xem danh sách hồ sơ | `case.list` | Phạm vi | Phạm vi | Phạm vi | Không | Tổng hợp | Của mình | Của mình |
| Xem chi tiết hồ sơ | `case.read` | Phạm vi | Phạm vi | Phạm vi | Không | Không | Của mình | Của mình |
| Tạo và gửi hồ sơ | `case.create` | Không | Không | Không | Không | Không | Của mình | Của mình |
| Rút hồ sơ | `case.withdraw` | Không | Không | Không | Không | Không | Của mình | Của mình |
| Tiếp nhận hồ sơ (bước 2) | `case.intake` | Phạm vi | Không | Phạm vi | Không | Không | Không | Không |
| Nhận việc xác thực (bước 3) | `case.verify.claim` | Không | Phạm vi | Phạm vi | Không | Không | Không | Không |
| Kết luận điều kiện Điều 55 | `case.eligibility.decide` | Không | Phạm vi | Phạm vi | Không | Không | Không | Không |
| Duyệt hồ sơ | `case.approve` | Không | Phạm vi | Phạm vi | Không | Không | Không | Không |
| Duyệt hồ sơ vượt ngưỡng giá trị | `case.approve.dual` | Không | Không | Phạm vi | Không | Không | Không | Không |
| Bắt đầu và hoàn tất đăng ký biến động (bước 7; đề xuất của tài liệu, task T3.C1) | `case.register` | Không | Phạm vi | Phạm vi | Không | Không | Không | Không |
| Từ chối hồ sơ | `case.reject` | Phạm vi | Phạm vi | Phạm vi | Không | Không | Không | Không |
| Yêu cầu bổ sung | `case.request_supplement` | Phạm vi | Phạm vi | Phạm vi | Không | Không | Không | Không |
| Chuyển cán bộ khác | `case.reassign` | Không | Phạm vi | Phạm vi | Không | Không | Không | Không |
| Phân công hàng loạt, cân đối tải | `case.bulk_assign` | Không | Không | Phạm vi | Không | Không | Không | Không |
| Ghi chú nội bộ (không gửi công dân) | `case.internal_note` | Phạm vi | Phạm vi | Phạm vi | Không | Không | Không | Không |
| Tạm dừng và gỡ tạm dừng hồ sơ | `case.suspend` | Không | Phạm vi | Phạm vi | Không | Không | Không | Không |
| Tải giấy tờ đính kèm của hồ sơ | `case.document.download` | Phạm vi | Phạm vi | Phạm vi | Không | Không | Của mình | Của mình |
| In hồ sơ | `case.print` | Phạm vi | Phạm vi | Phạm vi | Không | Không | Của mình | Của mình |

### 2.2 Thửa đất, ngăn chặn, tin rao bán

| Chức năng | Mã quyền | `receiving_officer` | `verification_officer` | `unit_leader` | `system_admin` | `statistics_officer` | `citizen` | `organization_rep` |
|---|---|---|---|---|---|---|---|---|
| Xem thửa đất và Giấy chứng nhận | `parcel.read` | Phạm vi | Phạm vi | Phạm vi | Không | Tổng hợp | Của mình | Của mình |
| Sửa dữ liệu pháp lý thửa đất | `parcel.legal.update` | Không | Phạm vi | Phạm vi | Không | Không | Không | Không |
| Xác nhận đơn vị hành chính cho địa chỉ cũ | `parcel.admin_unit.resolve` | Không | Phạm vi | Phạm vi | Không | Không | Không | Không |
| Chạy đồng bộ iLIS thủ công | `parcel.sync.trigger` | Không | Phạm vi | Phạm vi | Có | Không | Không | Không |
| Xử lý hàng đợi lỗi đồng bộ | `parcel.sync.resolve` | Không | Phạm vi | Phạm vi | Không | Không | Không | Không |
| Ghi nhận văn bản ngăn chặn | `restriction.create` | Không | Phạm vi | Phạm vi | Không | Không | Không | Không |
| Xác nhận gỡ chặn | `restriction.release` | Không | Phạm vi | Phạm vi | Không | Không | Không | Không |
| Xem tin rao bán công khai | `listing.read_public` | Có | Có | Có | Có | Có | Có | Có |
| Gỡ tin rao bán | `listing.delist` | Không | Phạm vi | Phạm vi | Không | Không | Của mình | Của mình |

### 2.3 Tài chính

| Chức năng | Mã quyền | `receiving_officer` | `verification_officer` | `unit_leader` | `system_admin` | `statistics_officer` | `citizen` | `organization_rep` |
|---|---|---|---|---|---|---|---|---|
| Xem tiền cọc đang giữ | `escrow.read` | Không | Phạm vi | Phạm vi | Không | Tổng hợp | Của mình | Của mình |
| Ra lệnh giải ngân cọc | `escrow.release_order` | Không | Phạm vi | Phạm vi | Không | Không | Không | Không |
| Ra lệnh hoàn trả cọc | `escrow.refund_order` | Không | Phạm vi | Phạm vi | Không | Không | Không | Không |
| Ghi nhận mở, đóng tranh chấp tiền cọc (đề xuất của tài liệu, task T3.C1) | `escrow.dispute.record` | Không | Phạm vi | Phạm vi | Không | Không | Không | Không |
| Gán thủ công giao dịch nộp tiền lệch | `escrow.manual_match` | Không | Phạm vi | Phạm vi | Không | Không | Không | Không |
| Chạy đối soát Kho bạc | `treasury.reconcile.run` | Không | Không | Phạm vi | Có | Không | Không | Không |
| Xem bảng đối soát | `treasury.reconcile.read` | Không | Phạm vi | Phạm vi | Không | Tổng hợp | Không | Không |
| Nộp nghĩa vụ tài chính | `payment.submit` | Không | Không | Không | Không | Không | Của mình | Của mình |

### 2.4 Báo cáo, kết xuất, nhật ký

| Chức năng | Mã quyền | `receiving_officer` | `verification_officer` | `unit_leader` | `system_admin` | `statistics_officer` | `citizen` | `organization_rep` |
|---|---|---|---|---|---|---|---|---|
| Xem báo cáo thống kê | `report.read` | Phạm vi | Phạm vi | Phạm vi | Không | Có | Không | Không |
| Kết xuất tới 500 bản ghi | `export.small` | Phạm vi | Phạm vi | Phạm vi | Không | Tổng hợp | Của mình | Của mình |
| Kết xuất trên 500 bản ghi | `export.large` | Duyệt | Duyệt | Duyệt | Không | Duyệt | Không | Không |
| Phê duyệt yêu cầu kết xuất lớn | `export.approve` | Không | Không | Phạm vi | Không | Không | Không | Không |
| Xem nhật ký kiểm toán | `audit.read` | Không | Không | Phạm vi | Có | Không | Không | Không |
| Kết xuất nhật ký kiểm toán | `audit.export` | Không | Không | Duyệt | Duyệt | Không | Không | Không |
| Xem nhật ký của chính mình | `audit.read_own` | Có | Có | Có | Có | Có | Của mình | Của mình |
| Xem cảnh báo bảo mật | `security.alert.read` | Không | Không | Phạm vi | Có | Không | Không | Không |

`audit.read_own` cho xem dòng nhật ký do chính người gọi thực hiện (`actor_officer_id` là người gọi), gồm cả bằng chứng ghi mốc của dòng đó qua `GET /api/v1/admin/audit-logs/{id}/proof` (task T2.C8, đề xuất của tài liệu; không thêm mã quyền mới). Cán bộ xác thực có `parcel.sync.resolve` nhưng không có `audit.read` vẫn mở được bằng chứng quyết định xử lý lỗi đồng bộ của chính mình; quyết định của cán bộ khác thì cần `audit.read` theo phạm vi ([API](04-api.md) mục 3.13).

### 2.5 Quản trị hệ thống

| Chức năng | Mã quyền | `receiving_officer` | `verification_officer` | `unit_leader` | `system_admin` | `statistics_officer` | `citizen` | `organization_rep` |
|---|---|---|---|---|---|---|---|---|
| Xem danh sách người dùng | `user.list` | Không | Không | Phạm vi | Có | Không | Không | Không |
| Tạo, sửa, khoá tài khoản cán bộ | `user.manage` | Không | Không | Không | Có | Không | Không | Không |
| Gán vai trò và phạm vi dữ liệu | `user.scope.assign` | Không | Không | Không | Có | Không | Không | Không |
| Mở đợt rà soát quyền định kỳ | `user.review.open` | Không | Không | Không | Có | Không | Không | Không |
| Cấu hình SLA và ngưỡng kiểm soát | `config.business_rule` | Không | Không | Không | Có | Không | Không | Không |
| Cấu hình quy tắc tự động | `config.automation` | Không | Không | Không | Có | Không | Không | Không |
| Nhập phiên bản danh mục hành chính mới | `config.admin_unit` | Không | Không | Không | Có | Không | Không | Không |
| Nhập bảng giá đất kỳ mới | `config.land_price` | Không | Không | Không | Có | Không | Không | Không |
| Cấu hình biểu mẫu và văn bản | `config.template` | Không | Không | Không | Có | Không | Không | Không |
| Cấu hình đầu nối và lịch đồng bộ | `config.integration` | Không | Không | Không | Có | Không | Không | Không |
| Xem nhật ký gọi API đầu nối | `integration.log.read` | Không | Không | Phạm vi | Có | Không | Không | Không |
| Xem danh sách, cấu hình và trạng thái đầu nối (đề xuất của tài liệu, task T3.C1) | `integration.read` | Không | Không | Có | Có | Không | Không | Không |

Với `integration.log.read`, "Phạm vi" của `unit_leader` áp cho nhật ký gọi từng lần; lịch sử phiên đồng bộ (`GET /api/v1/admin/sync-jobs`, bảng `sync_job`) trả toàn thành phố vì phiên là việc kỹ thuật của một đầu nối, không gắn phường, xã và không chứa hồ sơ nghiệp vụ hay dữ liệu cá nhân. Đây là đề xuất của tài liệu (task T2.C6), chờ `CC-184`.

#### Ba mã thêm ở task T3.C1 (đề xuất của tài liệu)

Hiện thực đợt 3a mượn ba mã có sẵn vì hợp đồng chưa có mã riêng: bước 7 mượn `case.approve` (mã `CẦN CHỐT: T3.2-PERM-REGISTRATION`), ghi nhận tranh chấp tiền cọc mượn `escrow.release_order` (`T3.2-PERM-DISPUTE`), đọc `/api/v1/admin/integrations` mượn `integration.log.read` (`T3.1-INTEGRATIONS-READ-PERMISSION`). Task T3.C1 thêm ba mã riêng, nạp ở `identity` V005; ba mã cũ giữ nguyên nghĩa. Đây là đề xuất của tài liệu, không phải bản chốt; ai trả lời và câu hỏi ở `CC-198` ([việc cần chốt](12-viec-can-chot.md)).

| Mã | Lý do tách | Gán (đề xuất) |
|---|---|---|
| `case.register` | Duyệt hồ sơ (bước 3, quyết định về điều kiện) và đăng ký biến động (bước 7, cập nhật sổ địa chính, cấp Giấy chứng nhận) là hai quyết định khác nhau, có thể do hai bộ phận khác nhau của Văn phòng Đăng ký làm. | `verification_officer`, `unit_leader`, Phạm vi |
| `escrow.dispute.record` | Ghi nhận tranh chấp **không** phải lệnh về tiền: không giải ngân, không hoàn trả, chỉ ghi trạng thái và căn cứ. Sàn không phán quyết tranh chấp (ràng buộc 5); đóng tranh chấp phải kèm thoả thuận của hai bên đã công chứng hoặc bản án, quyết định của toà, và chữ ký số. | `verification_officer`, `unit_leader`, Phạm vi |
| `integration.read` | Danh sách đầu nối và cấu hình (lịch đồng bộ, ngưỡng cảnh báo) không chứa nhật ký gọi và không chứa dữ liệu nghiệp vụ; tách để lãnh đạo đơn vị xem được trạng thái đầu nối mà không cần quyền xem nhật ký gọi. | `unit_leader` Có, `system_admin` Có |

#### Cấu hình lớp sổ cái: dùng `config.automation`, không có mã quyền riêng

Sổ cái có ba lớp theo một lộ trình — `local_hash_chain`, `besu`, `ndachain` — và đúng một lớp là primary ở mỗi thời điểm (xem [tích hợp](05-tich-hop.md) mục 5.19). Hai khoá cấu hình chọn lớp, `ledger_primary_network` và `ledger_secondary_network`, nằm trong `group_code = 'automation'` của bảng `system_setting`, nên mã quyền là **`config.automation`** — mã đã có ở bảng trên. **Không thêm mã quyền mới**: dữ liệu nạp `permission` trong `../db/identity/migrations/V001__init.sql` (bản gộp `../specs/schema.sql` mục 12.4) là nguồn chuẩn cho bộ mã quyền và nó không có mã nào riêng cho lớp sổ cái.

`config.automation` ở đây là quyền **chọn lớp**, không phải quyền **tắt ghi mốc**. Nó cho phép đổi lớp primary và đổi lớp ghi kép; nó **không** cho phép, và **không có mã quyền nào trong bộ mã quyền hiện hành cho phép**:

| Điều không có mã quyền nào cho phép | Lý do |
|---|---|
| Tắt ghi mốc với thao tác **duyệt** hồ sơ | Quyết định hành chính. Không có khoá cấu hình nào bật tắt việc ghi mốc: đây là hành vi cố định của mã, nên không có gì để cấp quyền (xem [API](04-api.md) mục 3.15 `QT-S2`). Khoá `anchor_immediate` không bớt được ba loại quyết định pháp lý, chặn cả ở tầng cơ sở dữ liệu |
| Tắt ghi mốc với thao tác **từ chối** hồ sơ | Như trên. `rejected` kéo theo quyền khiếu nại 30 ngày của công dân, nên mốc từ chối là bằng chứng của chính công dân |
| Tắt ghi mốc với thao tác **sửa dữ liệu pháp lý** | Như trên |
| Ngừng ghi lên lớp vừa thôi làm primary | Lớp cũ chuyển sang `anchor_role = 'archive'` và **vẫn ghi**, không ngừng. Enum `anchor_role` không có giá trị nào nghĩa là "đã tắt" |
| Xoá hoặc sửa một bản ghi `blockchain_anchor` hay `audit_log` | Trigger cơ sở dữ liệu chặn `UPDATE` và `DELETE`; tài khoản ứng dụng chỉ có `INSERT` và `SELECT` |

`config.automation` đã gắn `is_sensitive = true`. Việc đổi lớp vẫn cần **hai người**: quản trị hệ thống đề nghị, lãnh đạo đơn vị phê duyệt, vì hai khoá này có `requires_leader_approval = true`. Phê duyệt đó đi theo cơ chế phê duyệt cấu hình chung, không qua một mã quyền riêng. Đây là cùng một nguyên tắc tách người với `AC-006`: người thực hiện và người phê duyệt là hai người.

Quyền **đọc** trạng thái các lớp sổ cái (`GET /api/v1/admin/ledger/status`) dùng `audit.read`, vì màn hình Nhật ký kiểm toán phải hiện được lớp nào đang primary và hàng đợi còn tồn bao nhiêu. Cũng không cần mã mới.

Một hệ quả phải nói rõ: vì không có mã quyền riêng, **`config.automation` là mã duy nhất kiểm được việc đổi lớp sổ cái**. Ai có mã đó thì đổi được cả lớp sổ cái và các quy tắc tự động khác. `[CẦN CHỐT]` Có cần tách mã quyền riêng cho lớp sổ cái không? Tách thì kiểm soát chặt hơn nhưng phải thêm một mã vào `../specs/schema.sql` mục 12.4 và hai dòng vào mục 12.5, và bộ mã đi từ 90 lên 91. Ai trả lời: Sở Nông nghiệp và Môi trường cùng bộ phận an toàn thông tin.

### 2.6 Tài khoản và dữ liệu cá nhân của bên dân

| Chức năng | Mã quyền | Cán bộ các vai trò | `system_admin` | `citizen` / `organization_rep` |
|---|---|---|---|---|
| Xem thông tin định danh của mình | `account.identity.read` | Của mình | Của mình | Của mình, chỉ đọc, nguồn VNeID |
| Sửa thông tin liên hệ | `account.contact.update` | Của mình | Của mình | Của mình |
| Xem danh sách dữ liệu hệ thống đang lưu về mình | `privacy.data.read` | Của mình | Của mình | Của mình |
| Yêu cầu kết xuất bản sao dữ liệu của mình | `privacy.data.export` | Của mình | Của mình | Của mình |
| Rút lại sự đồng ý cho mục đích không bắt buộc | `privacy.consent.withdraw` | Của mình | Của mình | Của mình |
| Gửi yêu cầu xoá dữ liệu | `privacy.data.erase_request` | Của mình | Của mình | Của mình, trừ dữ liệu thuộc diện lưu trữ nhà nước |
| Quản lý uỷ quyền | `authorization.manage` | Không | Không | Của mình |
| Xác nhận văn bản công chứng của uỷ quyền công dân (đề xuất của tài liệu, `QT-ID7`, `QT-ID8`) | `delegation.verify` | Có (`verification_officer`, `unit_leader`) | Không | Không |
| Gửi phản ánh, khiếu nại, tố cáo | `complaint.create` | Không | Không | Của mình |
| Xử lý phản ánh, khiếu nại, tố cáo | `complaint.handle` | Phạm vi, theo phân công | Không | Không |

### 2.7 Chín nhóm chức năng bổ sung

Chín nhóm chức năng dưới đây thuộc phạm vi giai đoạn 1 và đang được thiết kế trong đợt này. Mỗi chức năng phải có mã quyền riêng; không gộp vào một quyền "quản trị nội dung" chung, vì các nhóm này có mức nhạy cảm rất khác nhau.

| Nhóm | Chức năng | Mã quyền | `receiving_officer` | `verification_officer` | `unit_leader` | `system_admin` | `statistics_officer` | `citizen` / `organization_rep` |
|---|---|---|---|---|---|---|---|---|
| Bản đồ chuyển đổi địa chỉ | Xem bản đồ chuyển đổi địa chỉ cũ sang đơn vị hành chính mới | `admin_unit_mapping.read` | Phạm vi | Phạm vi | Phạm vi | Có | Không | Không |
| Bản đồ chuyển đổi địa chỉ | Thêm, sửa một dòng ánh xạ địa chỉ | `admin_unit_mapping.update` | Không | Phạm vi | Phạm vi | Không | Không | Không |
| Bản đồ chuyển đổi địa chỉ | Nhập phiên bản bản đồ chuyển đổi mới theo lô | `admin_unit_mapping.import` | Không | Không | Không | Có | Không | Không |
| Nhật ký gọi kết nối | Xem nhật ký gọi kết nối tới hệ thống ngoài | `integration.log.read` | Không | Không | Phạm vi | Có | Không | Không |
| Nhật ký gọi kết nối | Bật ghi tạm nội dung thông điệp để gỡ lỗi | `integration.log.verbose_enable` | Không | Không | Duyệt | Duyệt | Không | Không |
| Nhật ký gọi kết nối | Kết xuất nhật ký gọi kết nối | `integration.log.export` | Không | Không | Duyệt | Duyệt | Không | Không |
| Quản lý biểu mẫu | Xem danh sách biểu mẫu và mẫu thông báo | `template.read` | Có | Có | Có | Có | Không | Không |
| Quản lý biểu mẫu | Soạn và sửa bản nháp biểu mẫu | `template.draft` | Không | Không | Không | Có | Không | Không |
| Quản lý biểu mẫu | Phát hành phiên bản biểu mẫu | `template.publish` | Không | Không | Có | Không | Không | Không |
| Phiên và thiết bị cán bộ | Xem danh sách phiên và thiết bị của chính mình | `session.read_own` | Có | Có | Có | Có | Có | Của mình |
| Phiên và thiết bị cán bộ | Đăng xuất từ xa phiên của chính mình | `session.revoke_own` | Có | Có | Có | Có | Có | Của mình |
| Phiên và thiết bị cán bộ | Xem phiên và thiết bị của tài khoản cán bộ khác | `session.read_any` | Không | Không | Phạm vi | Có | Không | Không |
| Phiên và thiết bị cán bộ | Buộc đăng xuất phiên của tài khoản cán bộ khác | `session.revoke_any` | Không | Không | Phạm vi | Có | Không | Không |
| Yêu cầu của chủ thể dữ liệu | Xem danh sách yêu cầu của chủ thể dữ liệu | `privacy.request.list` | Không | Không | Phạm vi | Không | Không | Của mình |
| Yêu cầu của chủ thể dữ liệu | Xử lý và trả lời một yêu cầu | `privacy.request.handle` | Không | Phạm vi, theo phân công | Phạm vi | Không | Không | Không |
| Yêu cầu của chủ thể dữ liệu | Quyết định từ chối yêu cầu xoá vì thuộc diện lưu trữ nhà nước | `privacy.request.refuse` | Không | Không | Phạm vi | Không | Không | Không |
| Thời hạn lưu trữ | Xem danh mục thời hạn lưu trữ và danh sách tài liệu đến hạn (từ task T4.C1, đề xuất: `system_admin` chỉ thấy danh mục, danh sách đến hạn và cờ giữ lại trả rỗng do chính sách hàng, `QT-RT12`, `CC-227`) | `retention.read` | Không | Phạm vi | Phạm vi | Có | Không | Không |
| Thời hạn lưu trữ | Sửa danh mục thời hạn lưu trữ | `retention.policy.update` | Không | Không | Không | Có | Không | Không |
| Thời hạn lưu trữ | Xác nhận tiêu huỷ tài liệu đã đến hạn; đặt và gỡ cờ giữ lại vì lý do pháp lý của hồ sơ (thêm ở task T4.C1, đề xuất, `CC-226`) | `retention.destroy.confirm` | Không | Không | Duyệt | Không | Không | Không |
| Chất lượng dữ liệu | Xem màn hình chất lượng dữ liệu và danh sách bản ghi lệch | `data_quality.read` | Phạm vi | Phạm vi | Phạm vi | Có | Tổng hợp | Không |
| Chất lượng dữ liệu | Xử lý một bản ghi lệch dữ liệu | `data_quality.resolve` | Không | Phạm vi | Phạm vi | Không | Không | Không |
| Chất lượng dữ liệu | Cấu hình ngưỡng gắn cờ lệch dữ liệu | `data_quality.threshold.update` | Không | Không | Không | Có | Không | Không |
| Tin tức và thông báo chính thức | Xem tin đã phát hành | `news.read_public` | Có | Có | Có | Có | Có | Có |
| Tin tức và thông báo chính thức | Soạn và sửa bản nháp tin | `news.draft` | Không | Không | Có | Có | Không | Không |
| Tin tức và thông báo chính thức | Phát hành, thu hồi, gỡ tin | `news.publish` | Không | Không | Có | Không | Không | Không |
| Báo cáo định kỳ | Xem danh sách kỳ báo cáo và trạng thái nộp | `periodic_report.read` | Phạm vi | Phạm vi | Phạm vi | Có | Có | Không |
| Báo cáo định kỳ | Lập và chỉnh số liệu một kỳ báo cáo | `periodic_report.prepare` | Không | Phạm vi | Phạm vi | Không | Có | Không |
| Báo cáo định kỳ | Chốt kỳ và ký phát hành báo cáo | `periodic_report.finalize` | Không | Không | Phạm vi | Không | Không | Không |
| Báo cáo định kỳ | Cấu hình kỳ báo cáo và thời hạn nộp | `periodic_report.schedule.update` | Không | Không | Không | Có | Không | Không |

Trang tra cứu mã xác minh cho công dân **không có mã quyền** vì là trang công khai không cần đăng nhập. Yêu cầu bảo mật riêng của trang này xem [bảo mật](09-bao-mat.md).

Quy tắc kèm theo nhóm chức năng mới:

| Mã | Quy tắc |
|---|---|
| `AC-006` | Quản lý tin tức và quản lý biểu mẫu tách làm hai quyền: soạn (`news.draft`, `template.draft`) và phát hành (`news.publish`, `template.publish`). **Người soạn không tự phát hành được.** Hệ thống chặn trường hợp người phát hành là chính người soạn bản nháp đó, kể cả khi tài khoản đó có cả hai quyền |
| `AC-007` | Mỗi lần phát hành hoặc thu hồi một tin, một biểu mẫu ghi nhật ký kiểm toán với cả hai người: người soạn và người phát hành. Tin đã phát hành không sửa trực tiếp; sửa nghĩa là tạo bản nháp phiên bản mới rồi phát hành lại, bản cũ giữ trong lịch sử |
| `AC-008` | Quản trị hệ thống soạn được bản nháp biểu mẫu và tin (việc kỹ thuật, không phải nội dung nghiệp vụ) nhưng **không phát hành được**. Phát hành là quyền của lãnh đạo đơn vị. Đây là trường hợp áp dụng nguyên tắc tách biệt quyền ở mục 4, không phải ngoại lệ |
| `AC-008a` | **Quản trị hệ thống không có `privacy.request.list`.** Danh sách yêu cầu của chủ thể dữ liệu chứa tên và số định danh của người gửi, nên cấp quyền này cho quản trị hệ thống sẽ trái `AC-013`. Vai trò quản trị hệ thống chỉ cấu hình được danh mục trường dữ liệu cá nhân, không xem được yêu cầu của người cụ thể. Quyền này gắn `is_sensitive = true` trong bảng `permission` |
| `AC-009` | `session.revoke_any` và `privacy.request.handle` là hai quyền đọc được dấu vết làm việc và dữ liệu cá nhân của người khác. Mỗi lần dùng ghi nhật ký kiểm toán ở mức bản ghi, nêu rõ tài khoản bị tác động hoặc chủ thể dữ liệu được xem |

### 2.8 Bộ mã quyền chuẩn và nơi nạp

Trước đợt này có **hai** bộ mã quyền trong bộ tài liệu: bộ chi tiết ở các ma trận từ mục 2.1 đến 2.7 của chương này, và một bộ gọn hơn nạp sẵn trong `../specs/schema.sql` gồm 28 mã, dạng case.view, case.receive, listing.manage, parcel.edit, audit.view, setting.manage. Khoảng 120 chỗ lệch nhau. Sáu mã vừa nêu viết không có dấu nháy vì chúng **đã bị bỏ**, không còn là định danh của hệ thống. Sinh mã từ chương này sẽ kiểm một mã, còn migration nạp một mã khác, nên lỗi chỉ phát ra lúc chạy chứ không phát ra lúc dịch.

**Bộ dùng là bộ của chương này, theo bản chốt D-01** ([kế hoạch thực thi](13-ke-hoach-thuc-thi.md) mục 13.2, ghi ngày 10/12/2026). Lý do tài liệu đã nêu khi đề xuất bộ này, trước khi có D-01, theo thứ tự quan trọng:

1. **Bộ gọn không diễn đạt được phân biệt phạm vi mà chương này đã quy định.** Mục 2.7 và `QT-SS1` ở [đặc tả API](04-api.md) mục 3.20 quy định cán bộ xem phiên của **chính mình** là một quyền khác với xem phiên của **người khác**, và hai quyền này **không suy ra lẫn nhau**. Bộ gọn chỉ có một mã xem phiên nên không có cách nào kiểm được phân biệt đó ngoài việc viết điều kiện rẽ nhánh trong mã nghiệp vụ, tức là đưa một quy tắc phân quyền ra khỏi tầng phân quyền. Cùng lý do với `audit.read` và `audit.read_own`.
2. **Bộ gọn thiếu toàn bộ 29 mã của chín nhóm chức năng** ở mục 2.7, là chín nhóm đã thuộc phạm vi hợp đồng.
3. **Bộ gọn gộp soạn với phát hành.** Hai mã đã bỏ là listing.manage và setting.manage, mỗi mã là quyền "quản lý" một đối tượng. Gộp như vậy thì `AC-006` (người soạn không tự phát hành) không diễn đạt được bằng mã quyền, trong khi đó là một trong những ràng buộc kiểm soát nội bộ chặt nhất của hệ thống.
4. **Bộ chi tiết đã là bộ mà hai tệp khác dùng.** [Đặc tả API](04-api.md) mục 3.17 đến 3.25 và `../specs/openapi.yaml` đều ghi mã theo bộ này. Chọn bộ gọn sẽ phải sửa ba tệp thay vì một.

Cái mất của lựa chọn này: bộ này có 90 mã gốc (93 sau task T3.C1, 94 từ luồng uỷ quyền công dân) thay vì 28, nên bảng gán quyền dài hơn và màn hình ma trận vai trò phải nhóm theo module mới đọc được. Đổi lại, mỗi ô trong bảy ma trận ở trên tương ứng đúng một mã, không có ô nào phải diễn giải.

#### Quy tắc đặt mã

| Quy tắc | Nội dung |
|---|---|
| `PM-1` | Dạng `<đối tượng>.<hành động>`, tiếng Anh snake_case. Thêm một mức nữa khi hành động có biến thể cần quyền riêng: `case.approve` và `case.approve.dual`, `parcel.sync.trigger` và `parcel.sync.resolve`. |
| `PM-2` | Phân biệt phạm vi bằng hậu tố trong chính mã, không bằng tham số: `_own` chỉ dữ liệu của chính người đang đăng nhập, `_any` dữ liệu của người khác, `_public` vùng không cần đăng nhập. Quyền `_any` **không** ngầm bao gồm quyền `_own`. |
| `PM-3` | Soạn và phát hành là hai mã khác nhau: `template.draft` với `template.publish`, `news.draft` với `news.publish`. Không có mã "quản lý" gộp cả hai, và không có tham số `publish` trên endpoint soạn. Cùng nguyên tắc với `periodic_report.prepare` và `periodic_report.finalize`. |
| `PM-4` | Đọc tách khỏi ghi, và trong nhóm đọc thì danh sách tách khỏi chi tiết khi hai mức có phạm vi khác nhau: `case.list` cho `statistics_officer` là mức tổng hợp, còn `case.read` thì vai trò đó không có. |
| `PM-5` | Mã quyền **không** mang tên vai trò và **không** mang tên màn hình. Một mã quyền mô tả một hành động trên một đối tượng; ai làm được là việc của bảng gán quyền. |
| `PM-6` | Phạm vi địa bàn, bước phê duyệt và giới hạn hình thức giao dịch **không** nằm trong mã quyền. Ô "Phạm vi", "Duyệt", "Tổng hợp" trong bảy ma trận đều thành một dòng gán quyền; ba chiều giới hạn kia kiểm ở chặng sau trong luồng mục 7.1. |

#### Phân bố theo module

Giá trị cột `module` của bảng `permission` trùng tên dịch vụ ở [kiến trúc](02-kien-truc.md) mục 4, để biết mỗi mã do service nào thực thi.

| Module | Số mã | Nhóm mã |
|---|---|---|
| `case` | 21 | `case.*`, `complaint.*`, và quyền xem danh tính người tố cáo |
| `parcel` | 7 | `parcel.*`, `restriction.*` |
| `listing` | 2 | `listing.*` |
| `payment` | 8 | `escrow.*`, `treasury.*`, `payment.*` |
| `reporting` | 8 | `report.*`, `export.*`, `periodic_report.*` |
| `audit` | 4 | `audit.*`, `security.alert.read` |
| `identity` | 12 | `user.*`, `account.*`, `authorization.manage`, `delegation.verify`, `session.*` |
| `settings` | 19 | `config.*`, `admin_unit_mapping.*`, `integration.read`, `integration.log.*`, `retention.*`, `data_quality.*` |
| `content` | 6 | `template.*`, `news.*` |
| `privacy` | 7 | `privacy.*` |
| **Tổng** | **94** | |

Cột `is_sensitive` của bảng `permission` bật với mọi mã dẫn tới một quyết định hành chính, một thay đổi dữ liệu pháp lý, một lệnh về tiền, một lần đọc dữ liệu của người khác, hoặc một lần phát hành văn bản của cơ quan. Mọi lần dùng mã có `is_sensitive = true` ghi nhật ký kiểm toán ở mức bản ghi.

#### Nơi nạp và cách kiểm

| Nơi | Nội dung |
|---|---|
| `../specs/schema.sql` mục 12.4 | Nạp đủ **94 mã**, mỗi mã một dòng, kèm `module` và `is_sensitive`: 90 mã ở `identity` V001, ba mã thêm ở `identity` V005 (task T3.C1), một mã `delegation.verify` ở `identity` V006 (luồng uỷ quyền công dân, đề xuất của tài liệu). Không có bộ mã nào khác trong lược đồ. Cấu hình lớp sổ cái **không** thêm mã nào vào bộ này; xem mục 2.5. |
| `../specs/schema.sql` mục 12.5 | Nạp **198 dòng** gán quyền cho bốn vai trò cán bộ, dẫn trực tiếp từ bảy ma trận ở trên: `receiving_officer` 28 dòng, `verification_officer` 52 dòng, `unit_leader` 75 dòng, `system_admin` 43 dòng (190 dòng ở `identity` V001 cộng sáu dòng ở V005, task T3.C1, cộng hai dòng ở V006, luồng uỷ quyền công dân). Đã đối chiếu từng ô của bảy ma trận với bản nạp ngày 10/12/2026: khớp đủ, không thừa không thiếu. Con số 43 dòng cho `system_admin` từng ghi ở đây là số cũ, trước khi bỏ `privacy.request.list` khỏi vai trò này theo `AC-008a`. |
| Năm mã chỉ của bên dân | `case.create`, `case.withdraw`, `payment.submit`, `complaint.create`, `authorization.manage` **không có dòng gán nào**, vì bảng `role` chỉ chứa bốn vai trò cán bộ. Quyền của công dân kiểm theo quyền sở hữu bản ghi và theo uỷ quyền, xem mục 7.1. |
| Vai trò thứ năm | `statistics_officer` còn `[CẦN CHỐT]` (xem [mô hình dữ liệu](03-mo-hinh-du-lieu.md) mục 5.4) nên **chưa có dòng gán nào**. Các ô "Tổng hợp" và "Có" của vai trò này trong bảy ma trận là đề xuất, chưa phải dữ liệu nạp. Ai trả lời: Sở Nông nghiệp và Môi trường. |
| Kiểm tự động | Mọi mã quyền nhắc trong chương này và trong [màn hình](07-man-hinh.md) phải có trong bản nạp ở mục 12.4. Đây là một bước kiểm trong tích hợp liên tục, không phải việc rà bằng mắt. |

---

## 3. Phạm vi dữ liệu

### 3.1 Mô hình

Phạm vi dữ liệu là giới hạn thứ hai, độc lập với quyền theo hành động. Một cán bộ có quyền `case.read` vẫn chỉ đọc được hồ sơ thuộc địa bàn mình phụ trách. Hai cơ chế không thay thế nhau.

| Trường | Ý nghĩa |
|---|---|
| `officer_data_scope.scope_kind` | `city` (toàn thành phố), `branch` (theo chi nhánh khu vực), `admin_unit` (theo từng phường, xã cụ thể), `self` (chỉ dữ liệu của chính mình) |
| `officer_data_scope.admin_unit_code` | Phường, xã được phép, với `scope_kind = admin_unit`. Cán bộ phụ trách nhiều phường, xã thì có nhiều dòng `officer_data_scope` |
| `officer_data_scope.registry_branch_id` | Chi nhánh khu vực, với `scope_kind = branch`. Hệ thống suy ra danh sách phường, xã từ `registry_branch_coverage` |
| `officer_data_scope.allow_personal_data` | `false` nghĩa là chỉ xem số liệu tổng hợp, không xem bản ghi chi tiết, không xem thông tin cá nhân chủ sử dụng |

Phạm vi mặc định theo vai trò:

| Vai trò | `scope_kind` mặc định |
|---|---|
| `receiving_officer` | `admin_unit`, gồm các phường, xã mà UBND cấp xã đó phụ trách |
| `verification_officer` | `branch`, theo chi nhánh khu vực được giao |
| `unit_leader` | `branch` nếu là lãnh đạo chi nhánh; `city` nếu là lãnh đạo Văn phòng Đăng ký đất đai thành phố hoặc lãnh đạo Sở |
| `system_admin` | Không áp dụng cho dữ liệu nghiệp vụ, vì không có quyền đọc hồ sơ. Áp dụng `city` cho dữ liệu cấu hình và người dùng |
| `statistics_officer` | `city` kèm `allow_personal_data = false` |
| `citizen`, `organization_rep` | `self`, mở rộng theo `delegation` còn hiệu lực |

Lý do bắt buộc: nếu không giới hạn phạm vi, một cán bộ cấp xã xem được dữ liệu đất đai của toàn bộ dân cư thành phố. Đây là dữ liệu cá nhân thuộc diện bảo vệ theo Nghị định 13/2023/NĐ-CP.

### 3.2 Cách thực thi

Phạm vi dữ liệu phải thực thi ở tầng truy vấn, không chỉ ở giao diện. Ba lớp bắt buộc:

**Lớp 1 — bộ lọc bắt buộc ở tầng truy cập dữ liệu.** Mọi truy vấn tới các bảng có dữ liệu địa bàn (`transaction_case`, `land_parcel`, `certificate`, `listing`, `parcel_restriction`, `escrow_deposit`, `complaint`) đi qua một lớp duy nhất tự thêm điều kiện lọc từ ngữ cảnh người dùng. Không có đường nào truy vấn trực tiếp các bảng này mà bỏ qua lớp đó.

```
-- ví dụ điều kiện tự thêm cho scope_kind = branch
WHERE transaction_case.admin_unit_code IN (
    SELECT admin_unit_code FROM registry_branch_coverage
    WHERE branch_id = :current_officer_registry_branch_id
)
```

**Lớp 1 với công dân và đường công khai** — **đề xuất của tài liệu** theo hiện thực của `libs/dotnet/Gddd.DataScope` ở task T1.2b, chưa phải bản chốt. Điều kiện lọc ở trên dựa vào địa bàn của cán bộ; công dân và người xem công khai không có địa bàn, nên:

- **Công dân** (`app.actor_kind = citizen`): bộ lọc mặc định của lớp 1 **không trả** bản ghi có dữ liệu địa bàn. Truy vấn của công dân tự lọc theo chủ thể (hồ sơ mình lập hoặc mình là một bên, khiếu nại mình gửi, thửa mình đứng tên) bằng điều kiện tường minh viết trong truy vấn, bỏ qua bộ lọc mặc định có chủ đích; lớp 2 (`RLS-04`, mục 3.3) chặn lại nếu điều kiện đó viết sai. Lớp 1 **không kiểm việc ghi** của công dân vì không biết chủ sở hữu của bản ghi; chính sách hàng `RLS-04` quyết, bị chặn thì trả `DATA_SCOPE_DENIED`.
- **Đường công khai** (`app.actor_kind = public`, `AC-004`): lớp 1 **chặn mọi thao tác ghi** (`PERMISSION_DENIED`) trước khi tới cơ sở dữ liệu; đọc chỉ qua hai view công khai của lớp 2 (`RLS-05`).

**Lớp 2 — chính sách ở cơ sở dữ liệu.** Bật row level security trên các bảng trên, với chính sách đọc theo biến phiên chứa danh sách `admin_unit_code` được phép. Lớp này là lưới an toàn khi lớp 1 bị bỏ sót, và chặn cả truy cập trực tiếp bằng công cụ quản trị cơ sở dữ liệu. Cách hiện thực (task T1.C1): mục 3.3.

**Lớp 3 — kiểm thử.** Mỗi endpoint đọc dữ liệu nghiệp vụ phải có ít nhất một kiểm thử tự động: cán bộ thuộc địa bàn A gọi tới bản ghi của địa bàn B phải nhận mã lỗi không tìm thấy (không phải mã lỗi không có quyền, để không tiết lộ sự tồn tại của bản ghi).

Quy tắc bổ sung:

| Mã | Quy tắc |
|---|---|
| `AC-001` | Mã `admin_unit_code` của hồ sơ lấy theo đơn vị hành chính nơi có thửa đất, không theo nơi thường trú của công dân |
| `AC-002` | Khi thửa đất chưa xác định được đơn vị hành chính mới (hàng đợi `e_addr_unresolved`), hồ sơ gắn tạm `admin_unit_code` suy từ bản đồ chuyển đổi và được đánh dấu `admin_unit_provisional = true`. Cán bộ của **mọi** đơn vị ứng viên đều thấy được hồ sơ này, để có người xử lý; mọi lượt xem đều ghi nhật ký |
| `AC-003` | Với `allow_personal_data = false`, tầng truy vấn chỉ trả về dữ liệu đã nhóm, và chặn mọi trường thuộc nhóm dữ liệu cá nhân: họ tên, số định danh cá nhân, ngày sinh, địa chỉ chi tiết, số điện thoại, email. Chặn ở tầng truy vấn, không ở tầng hiển thị |
| `AC-004` | Danh sách tin rao bán công khai không áp phạm vi dữ liệu, vì là dữ liệu công khai. Nhưng dữ liệu cá nhân của người đăng không nằm trong phần công khai |
| `AC-005` | Thay đổi phạm vi dữ liệu của một tài khoản có hiệu lực ngay, không chờ người dùng đăng nhập lại. Phiên đang mở phải nạp lại ngữ cảnh quyền |

### 3.3 Lớp 2 ở cơ sở dữ liệu: tài khoản theo service và chính sách hàng

Thêm ở task T1.C1. Phần **theo bản chốt**: mỗi service một tài khoản cơ sở dữ liệu, chỉ quyền trên schema của mình, ngoại lệ vùng `shared` (`ADR-001` hệ quả 1 và 2 ở [kiến trúc](02-kien-truc.md), D-03 ở [kế hoạch thực thi](13-ke-hoach-thuc-thi.md) mục 13.2); lớp 2 bắt buộc theo mục 3.2 và ràng buộc 9, 10 của `CLAUDE.md`. Mọi tên vai trò, tên biến phiên, danh sách bảng và cột công khai dưới đây là **đề xuất của tài liệu**, nguồn chuẩn là `db/common/migrations/V002__roles.sql` và tệp truy cập của từng schema; ma trận quyền ở `../db/README.md` mục "Tài khoản cơ sở dữ liệu".

**Biến phiên.** Service đặt sáu biến đầu **mỗi giao dịch** bằng hàm set_config với tham số thứ ba là `true` (tương đương `SET LOCAL`), từ cùng ngữ cảnh mà lớp 1 dùng (kết quả `GetOfficerAccessContext` của `identity-service`, nên `AC-005` giữ nguyên ở lớp 2):

```
app.actor_kind             officer | citizen | system | public
app.actor_id               uuid cán bộ hoặc công dân; rỗng với system, public
app.roles                  mảng mã vai trò, cú pháp mảng PostgreSQL, ví dụ {verification_officer}
app.admin_unit_codes       mảng mã phường, xã được phép, đã giải từ chi nhánh
app.city_wide              on | off
app.can_view_case_content  on | off   (role.can_view_case_content)
```

Biến `SET LOCAL` hết hiệu lực khi giao dịch kết thúc, nên an toàn với PgBouncer chế độ giao dịch. Thiếu biến thì không thấy dòng nào (đóng mặc định); mảng sai cú pháp thì câu truy vấn lỗi.

**Thư viện đặt biến phiên** — **đề xuất của tài liệu** theo hiện thực task T1.2b (chi tiết ở `../db/README.md` mục "Gddd.DataScope phải đặt biến phiên thế nào"): `ScopedDbContext` gắn interceptor chạy set_config đầu mỗi giao dịch và tự bọc giao dịch quanh câu lệnh chạy ngoài giao dịch tường minh. Với **công dân**, `app.actor_kind = citizen` và `app.actor_id` là mã công dân; các biến phạm vi để rỗng hoặc `off`, quyền đọc ghi do `RLS-04` quyết. Với **đường công khai**, thư viện chạy lệnh SET LOCAL ROLE sang vai trò gddd_public_read trong cùng giao dịch trước khi đặt biến, `app.actor_kind = public`; vai trò này chỉ đọc hai view (`RLS-05`), mọi ghi bị chặn ở cả hai lớp. Lỗi `42501` của cơ sở dữ liệu ánh xạ về mã chương 04, không lộ 500: thông điệp chính sách hàng ("row-level security") thành `DATA_SCOPE_DENIED`, `42501` khác thành `PERMISSION_DENIED`. Việc nhận theo thông điệp đòi cụm giữ tham số lc_messages mặc định ([phi chức năng](10-phi-chuc-nang.md)).

**Quy tắc chính sách** (34 bảng từ task T4.C1, đếm trên cơ sở dữ liệu nạp thật; 32 trước T4.C1, cộng `retention_due_item`, `retention_legal_hold` theo địa bàn, ràng buộc 10; `ENABLE` và `FORCE ROW LEVEL SECURITY`, danh sách ở [mô hình dữ liệu](03-mo-hinh-du-lieu.md) mục 2.7):

| Mã | Quy tắc |
|---|---|
| `RLS-01` | Cán bộ có mã quyền đọc nội dung hồ sơ thấy `transaction_case` khi `admin_unit_code` thuộc phạm vi, hoặc hồ sơ có `admin_unit_provisional = true` và phạm vi giao với `admin_unit_candidate_codes` (`AC-002`). Tiến trình nền (`app.actor_kind = system`) theo cùng quy tắc với phạm vi toàn thành phố |
| `RLS-02` | Phiên mang vai trò `system_admin` không thấy dòng nào của bảng nội dung hồ sơ, thửa đất, Giấy chứng nhận, chủ sử dụng, ngăn chặn, kể cả khi dữ liệu phạm vi ghi sai thành toàn thành phố (ràng buộc 9, `AC-010`). Phiên cán bộ không có `app.roles` cũng không thấy gì |
| `RLS-03` | Bảng con của hồ sơ (bên tham gia, chi tiết, lịch sử, tài chính, tin rao bán) thừa hưởng phạm vi của `transaction_case`; bảng con của thửa đất (`certificate`, `parcel_restriction`, `parcel_owner`) thừa hưởng phạm vi của `land_parcel`, và `parcel_owner` (dữ liệu cá nhân) còn đòi quyền đọc nội dung hồ sơ (`AC-003`) |
| `RLS-04` | Công dân: hồ sơ mình lập hoặc mình là một bên; khiếu nại mình gửi; tin đã lưu của mình; chủ sử dụng, Giấy chứng nhận, ngăn chặn của thửa mình đứng tên. Người được uỷ quyền thấy hồ sơ chính mình lập; phạm vi `delegation` còn hiệu lực rộng hơn thế chưa xét ở lớp 2 mà ở lớp 1 (mục 6) |
| `RLS-05` | Đường công khai (`AC-004`): tin rao bán `published`, chưa xoá mềm, đọc được với mọi phiên có `app.actor_kind`; thửa đất đọc được với `public` và `citizen`. Cột công khai lấy qua hai view dưới vai trò chỉ đọc view |
| `RLS-06` | Hàm kiểm ràng buộc liên dòng (ma trận tương thích, đủ bên tham gia, tổng phần nhận thừa kế, thời hạn thuê) không chịu chính sách hàng: chạy bằng quyền của một vai trò riêng chỉ đọc đúng bảng cần, để phiên có phạm vi hẹp không lách được ma trận tương thích |
| `RLS-07` | Hàng đợi lỗi đồng bộ `sync_error_queue` (thêm ở task T2.C2, đề xuất của tài liệu theo ràng buộc 9, 10): cán bộ thấy lỗi có `admin_unit_code` thuộc phạm vi hoặc có đơn vị ứng viên giao phạm vi (`AC-002`); lỗi chưa biết địa bàn chỉ cán bộ toàn thành phố thấy; `system_admin` không thấy dòng nào (bảng chứa tên chủ sử dụng); tiến trình nền của `integration-gateway` và `land-parcel-service` (`app.actor_kind = system`) đọc ghi không theo địa bàn. Mã quyền đọc là `parcel.sync.resolve` (mục 2.2) |

Tên vai trò và view (đề xuất):

```
svc_identity, svc_land_parcel, svc_transaction, svc_pricing, svc_blockchain,
svc_notification, svc_reporting, svc_document, svc_integration_gateway
                    chín tài khoản ứng dụng: LOGIN, không chủ bảng, không SUPERUSER, không BYPASSRLS
gddd_owner          chủ mọi schema và bảng, không đăng nhập; công cụ di trú SET ROLE sang
gddd_integrity      chủ các hàm SECURITY DEFINER kiểm ràng buộc liên dòng, BYPASSRLS, không đăng nhập
gddd_public_read    chỉ SELECT trên shared.public_land_parcel, transaction.public_listing,
                    land_parcel.public_parcel_geometry, land_parcel.public_admin_unit (T1.C5)
```

Không vai trò nào ở trên có quyền `TEMP` trên cơ sở dữ liệu (task T2.C1, `QD-TEMP-01`, quyết định của người điều hành dự án ngày 12/12/2026, không phải của chủ đầu tư): `PUBLIC` bị thu `TEMPORARY`, không cấp lại cho ai vì không service nào dùng bảng tạm. Tài khoản ứng dụng không tạo được hàm tạm để rò rỉ giá trị qua điều kiện của view công khai; tuỳ chọn chặn đẩy điều kiện (barrier) của view vẫn giữ theo luật ở `db/README.md` mục "Thay đổi ở T1.C8".

`[CẦN CHỐT]` `CC-168` Danh sách cột công khai của hai view (mã `T1.C1-PUBLIC-COLUMNS`; số `CC-168` gán ở task T2.C3, kèm câu hỏi riêng về `case_code` và `certificate_no` trên tin rao bán: ví dụ ở [API](04-api.md) mục 3.3 có hai trường này nhưng view công khai không có). Tài liệu đề xuất tối thiểu: thửa đất gồm mã thửa, số tờ, số thửa, phường xã, địa chỉ, loại đất, diện tích, loại thời hạn, tình trạng quy hoạch, trạng thái giao dịch, diện tích bị quy hoạch (thêm ở T2.C1); tin rao bán gồm mọi cột hiển thị trên tin trừ mã hồ sơ, số điện thoại đã che chỉ khi người đăng cho phép. Ai trả lời: Văn phòng Đăng ký đất đai thành phố.

`[CẦN CHỐT]` `AC-011` đòi một tài khoản cơ sở dữ liệu riêng cho chức năng quản trị (mã `T1.C1-AC011`). Lược đồ hiện có chín tài khoản theo service; chức năng quản trị chạy trong `identity-service` và các service khác bằng tài khoản của service đó, và lớp 2 chặn `system_admin` bằng biến `app.roles` (`RLS-02`). Câu hỏi: có cần tài khoản thứ mười riêng cho quản trị (một service mở hai kết nối) hay chặn theo vai trò ở lớp 2 là đủ. Ai trả lời: bộ phận an toàn thông tin của Sở.

Giới hạn, ghi để không hiểu nhầm: biến phiên do service đặt, nên lớp 2 chặn lỗi quên lọc ở lớp 1 và chặn người cầm tài khoản ứng dụng mà không đặt biến, nhưng không chặn một service bị chiếm quyền tự đặt biến khác đi. Chặn đó là việc của chặng 1 và 2 (mục 7.1) cùng việc tách tài khoản theo service.

---

## 4. Tách biệt quyền quản trị hệ thống

Nguyên tắc: quản trị hệ thống cấu hình được hệ thống nhưng không đọc được nội dung hồ sơ nghiệp vụ. Mục đích là để người có quyền kỹ thuật cao nhất không đồng thời có quyền xem dữ liệu cá nhân của công dân.

### 4.1 Cách thực thi

| Mã | Biện pháp |
|---|---|
| `AC-010` | `system_admin` không được gán bất kỳ quyền nào trong nhóm `case.*`, `parcel.read`, `escrow.read`, `complaint.handle`. Kiểm tra bằng một bài kiểm thử cố định trên bảng ánh xạ vai trò và quyền: nếu ai đó thêm quyền này cho vai trò quản trị, bộ kiểm thử phải thất bại |
| `AC-011` | Tài khoản cơ sở dữ liệu mà ứng dụng dùng cho các chức năng quản trị là một tài khoản riêng, chỉ có quyền trên các bảng cấu hình, người dùng, đầu nối và nhật ký. Không có quyền `SELECT` trên các bảng nghiệp vụ chứa dữ liệu cá nhân |
| `AC-012` | Một người không được giữ đồng thời `system_admin` và bất kỳ vai trò nghiệp vụ nào. Hệ thống chặn gán hai vai trò xung đột cho cùng một tài khoản |
| `AC-013` | Báo cáo và màn hình thống kê mà quản trị hệ thống xem được chỉ chứa số liệu tổng hợp, không có mã hồ sơ, không có tên người, không có số định danh |

### 4.2 Truy cập khẩn cấp

Có trường hợp phải cho quản trị hệ thống xem dữ liệu nghiệp vụ để xử lý sự cố, ví dụ một hồ sơ kẹt do lỗi kỹ thuật. Cơ chế gọi là truy cập khẩn cấp, không phải một quyền thường trực.

| Mã | Quy tắc |
|---|---|
| `AC-020` | Truy cập khẩn cấp phải được một lãnh đạo đơn vị phê duyệt trước, trong hệ thống, với lý do bằng văn bản và mã hồ sơ hoặc mã đối tượng cụ thể |
| `AC-021` | Quyền cấp ra có thời hạn tối đa 4 giờ và chỉ phạm vi tới đối tượng đã nêu, không phải toàn bộ dữ liệu `[CẦN CHỐT]` — thời hạn 4 giờ là đề xuất của tài liệu này. Ai trả lời: bộ phận an toàn thông tin của Sở |
| `AC-022` | Mỗi lượt đọc trong phiên khẩn cấp ghi một bản ghi `audit_log` riêng với `access_mode = emergency`, kèm mã phê duyệt, người phê duyệt, lý do, danh sách trường đã đọc |
| `AC-023` | Phiên khẩn cấp phát sinh cảnh báo bảo mật ngay lúc mở, gửi lãnh đạo Sở và bộ phận an toàn thông tin, không chờ tới kỳ rà soát |
| `AC-024` | Mốc mở và mốc đóng phiên khẩn cấp ghi lên lớp sổ cái đang là primary của pha hiện tại |
| `AC-025` | Trong phiên khẩn cấp, quyền chỉ là đọc. Không có đường nào cho quản trị hệ thống duyệt, từ chối, sửa dữ liệu pháp lý hay ra lệnh về tiền |
| `AC-026` | Báo cáo hằng tháng liệt kê toàn bộ phiên khẩn cấp, gửi lãnh đạo Sở; phiên không có phê duyệt tương ứng là một phát hiện phải giải trình |

---

## 5. Xác thực cán bộ và chính sách bảo mật tài khoản

### 5.1 Quyết định của chủ đầu tư

**Theo bản chốt** (D-08, chủ đầu tư chốt ngày 10/12/2026, xem [kế hoạch thực thi](13-ke-hoach-thuc-thi.md) mục 13.2 và bảng stack ở mục 13.3):

| Bên | Cách đăng nhập theo bản chốt |
|---|---|
| Cán bộ | Đăng nhập cổng quản trị qua **Keycloak tự host**, realm riêng cho cán bộ, **xác thực hai yếu tố bắt buộc**, **giới hạn dải IP** mạng cơ quan. Không dùng VNeID cho cán bộ |
| Công dân, người đại diện tổ chức | **Chỉ đăng nhập bằng VNeID.** Keycloak đứng giữa làm IdP môi giới: realm công dân không có form mật khẩu, không có đăng ký bằng thư điện tử, không có OTP SMS làm yếu tố chính |

Quyết định này **thay** phần "mật khẩu cán bộ lưu trong cơ sở dữ liệu của chính sàn" của quyết định ngày 09/12/2026 (QĐ-4). D-08 nhắc lại ba điểm đã có ở QĐ-4: cán bộ không dùng VNeID, hai yếu tố bắt buộc, giới hạn dải IP. Các biện pháp bù ở mục 5.5 đến 5.8 là đề xuất của tài liệu, giữ lại từ thiết kế theo QĐ-4 và chuyển nơi thực thi sang Keycloak khi phù hợp. Phần thay đổi: **cơ sở dữ liệu nghiệp vụ của sàn không còn chứa mật khẩu, giá trị băm mật khẩu, khoá yếu tố thứ hai hay mã dự phòng của cán bộ.** Những thứ đó nằm trong Keycloak và cơ sở dữ liệu riêng của Keycloak.

Hệ quả cho người lập trình:

- Không service nào trong chín service tự kiểm mật khẩu hay mã yếu tố thứ hai của cán bộ. Service chỉ nhận token do Keycloak cấp và xác minh token đó.
- Lược đồ đã sửa theo D-08 ở task T0.7 (nguồn chuẩn `db/identity/migrations/V001__init.sql`, bản gộp `../specs/schema.sql`): không còn cột mật khẩu, bảng lịch sử mật khẩu, bảng mã dự phòng hay trạng thái phiên chưa hoàn tất; chk_officer_credential buộc mọi tài khoản có `external_id`. Kết quả từng điểm ở mục 5.10.

Màn hình `Login.dc.html` hiện có bốn đường đăng nhập. Theo bản chốt, cổng quản trị chỉ còn **một** đường là đăng nhập qua realm cán bộ của Keycloak, trên trang của Keycloak. Dùng tên đăng nhập và mật khẩu làm yếu tố thứ nhất là đề xuất của tài liệu; D-08 chốt Keycloak và hai yếu tố, không chốt yếu tố thứ nhất. Đường "VNeID" và đường "Cổng Dịch vụ công quốc gia" **bỏ khỏi cổng quản trị**. Chữ ký số và USB Token không phải đường đăng nhập mà là công cụ ký khi duyệt hồ sơ (`AC-031`), phải thể hiện đúng như vậy trên giao diện.

### 5.2 Hai cổng, hai realm, hai cách xác thực

| | Cổng công dân | Cổng quản trị |
|---|---|---|
| Ai dùng | `citizen`, `organization_rep` | Bốn vai trò cán bộ |
| Realm Keycloak | Realm công dân. Tên realm đề xuất: `citizens` | Realm cán bộ. Tên realm đề xuất: `officers` |
| Cách xác thực | **Chỉ VNeID mức 2**, Keycloak môi giới sang VNeID. Realm tắt đăng nhập bằng mật khẩu, tắt tự đăng ký, tắt quên mật khẩu, tắt xác nhận thư điện tử. Không có yếu tố OTP SMS làm yếu tố chính | Tài khoản trong realm cán bộ: tên đăng nhập, mật khẩu, và yếu tố thứ hai bắt buộc. Realm tắt tự đăng ký |
| Nguồn danh tính | Cơ sở dữ liệu quốc gia về dân cư, qua VNeID. Sàn và Keycloak không sửa được dữ liệu định danh | Quyết định phân công của cơ quan, do quản trị hệ thống nhập vào sàn qua `identity-service` |
| Mạng truy cập | Internet | Chỉ dải IP mạng cơ quan đã khai báo, kể cả các trang đăng nhập của realm cán bộ |

Hai realm là hai miền tách biệt hoàn toàn: khoá ký token riêng, phiên riêng, chính sách riêng. Token cấp ở realm công dân **không** dùng được ở bất kỳ đường dẫn `/api/v1/admin/**` nào, và ngược lại. API Gateway kiểm bên phát hành (`iss`) của token theo cụm định tuyến, không chỉ kiểm chữ ký.

Vì sao hai cổng khác nhau, phải giải thích được khi nghiệm thu:

- Phía công dân, danh tính là **danh tính pháp lý của một con người** và đã có một nguồn duy nhất do nhà nước cấp. Sàn tự cấp tài khoản cho công dân sẽ tạo ra một hệ định danh thứ hai không ai công nhận, và kéo theo nghĩa vụ làm xác minh nhân thân mà sàn không có thẩm quyền làm. Keycloak ở realm công dân chỉ là bộ môi giới, không phải nơi giữ danh tính.
- Phía cán bộ, thứ cần xác thực không phải "người này là ai" mà **"người này có đang được cơ quan phân công việc đó hay không"**. Thông tin đó nằm ở quyết định hành chính của cơ quan, không nằm ở VNeID. VNeID xác minh được danh tính nhưng không nói được một người còn làm ở chi nhánh nào, nên dù dùng VNeID cho cán bộ thì vẫn phải có một bảng phân công trong sàn.
- Khác biệt về rủi ro: tài khoản công dân chỉ đọc và sửa dữ liệu của chính người đó; tài khoản cán bộ duyệt được hồ sơ của người khác. Mức bảo vệ không thể như nhau, nên cách xác thực cũng không như nhau.

Tuyên bố "VNeID là cách đăng nhập duy nhất" trong các chương khác **chỉ áp dụng cho bên dân**, không áp dụng cho cán bộ. Chỗ nào còn viết chung cho cả hệ thống là viết sai.

### 5.3 Keycloak xác thực và cấp vai trò; sàn thực thi phân quyền

**Ranh giới theo bản chốt:** Keycloak là nơi xác thực. **Phân quyền thực thi trong sàn.** Phần dưới đây là cách chia việc tài liệu đề xuất để giữ đúng ranh giới đó và giữ ràng buộc 9 và 10 trong `CLAUDE.md`.

| Việc | Keycloak làm | Sàn làm (`identity-service` và service sở hữu dữ liệu) |
|---|---|---|
| Xác minh mật khẩu, yếu tố thứ hai, khoá tài khoản khi thử sai | Có | Không |
| Cấp token có chữ ký, thời hạn phiên Keycloak | Có | Không |
| Ghi vai trò vào token (realm role) | Có, theo ánh xạ ở bảng dưới | Quyết định ai có vai trò nào, xem quy tắc `KC-02` |
| Ánh xạ vai trò sang 94 mã quyền | **Không** | Có, bằng bảng `role_permission`, kiểm ở chặng 2 mục 7.1 |
| Phạm vi dữ liệu theo đơn vị hành chính (`officer_data_scope`) | **Không** | Có, ở tầng truy vấn và row level security, chặng 3 mục 7.1 |
| Giới hạn hình thức giao dịch được giao (`officer_assigned_case_type`) | **Không** | Có, chặng 2 mục 7.1 |
| Tách quyền quản trị hệ thống khỏi nội dung hồ sơ (mục 4) | **Không** | Có, ở tầng truy vấn và ở tài khoản cơ sở dữ liệu riêng (`AC-010`, `AC-011`) |
| Trạng thái tài khoản theo nghiệp vụ: hết hiệu lực, tạm ngưng do không hoạt động, thu hồi | Nhận lệnh vô hiệu tài khoản từ `identity-service` | Quyết định và ghi nhật ký kiểm toán |
| Giới hạn dải IP | Không dựa vào Keycloak | Có, ở gateway và lớp ứng dụng, mục 5.6 |

Vì sao phạm vi dữ liệu và tách quyền quản trị **không** đẩy xuống Keycloak:

1. **`AC-005` đòi thay đổi phạm vi có hiệu lực ngay.** Token đã cấp mang giá trị tại lúc cấp; nếu phạm vi nằm trong token thì một cán bộ vừa bị thu hẹp địa bàn vẫn đọc được địa bàn cũ tới khi token hết hạn. Phạm vi đọc từ `officer_data_scope` ở mỗi yêu cầu thì không có khoảng trống đó.
2. **Ràng buộc 10 trong `CLAUDE.md` đòi thực thi ở tầng truy vấn.** Một thuộc tính trong token chỉ là đầu vào; điều kiện lọc và chính sách row level security mới là nơi thực thi. Đưa danh sách phường, xã vào token cũng làm token phình theo số đơn vị hành chính và lộ phạm vi phân công ra phía trình duyệt.
3. **Ràng buộc 9 trong `CLAUDE.md` không được phụ thuộc vào cấu hình của một hệ thống khác.** Người quản trị Keycloak gán nhầm một vai trò là chuyện xảy ra được; tầng truy vấn vẫn phải chặn `system_admin` đọc nội dung hồ sơ dù token nói gì.

#### Ánh xạ vai trò sang Keycloak

Tên vai trò giữ đúng như bảng `role` trong `../db/identity/migrations/V001__init.sql` và chương này mục 1. Không đổi tên, không thêm vai trò của bản Technical Design (xem quyết định D-01 ở đầu mục 1).

| Vai trò của sàn | Realm | Hình thức trong Keycloak | Ghi chú |
|---|---|---|---|
| `receiving_officer` | Cán bộ | Realm role cùng tên | |
| `verification_officer` | Cán bộ | Realm role cùng tên | |
| `unit_leader` | Cán bộ | Realm role cùng tên | |
| `system_admin` | Cán bộ | Realm role cùng tên | `AC-012` chặn giữ đồng thời với vai trò nghiệp vụ; kiểm ở `identity-service` khi gán, không trông vào Keycloak |
| `statistics_officer` | Cán bộ | **Chưa tạo** | Vai trò này chưa có dòng trong bảng `role` và chưa có dòng gán quyền (mục 2.8). Chỉ tạo realm role khi bảng `role` có dòng tương ứng |
| `citizen`, `organization_rep` | Công dân | Không có realm role nghiệp vụ | Bên dân nhận diện bằng `actor_kind = 'citizen'` và `citizen.represented_organization_id`, như mục 1.2. Token realm công dân chỉ mang định danh, không mang vai trò |
| `service_account` | Cán bộ | Client riêng cho từng tiến trình nền, cấp token bằng luồng client credentials (đề xuất) | Không có realm role nghiệp vụ. Quy tắc ở mục 1.3 giữ nguyên |

Đề xuất của tài liệu về nhóm (group) Keycloak: **không dùng group để biểu diễn đơn vị hành chính hay chi nhánh.** Nếu đơn vị vận hành muốn dùng group để gom tài khoản cho dễ quản lý, group không được mang thuộc tính nào mà sàn đọc để lọc dữ liệu.

#### Quy tắc

| Mã | Quy tắc |
|---|---|
| `KC-01` | Service xác minh token bằng khoá công khai của realm (JWKS), kiểm `iss`, `aud`, thời hạn, và kiểm realm đúng với cụm định tuyến. Gateway kiểm trước, service kiểm lại; gateway không đọc mã quyền, theo `QT-GW1` ở [API](04-api.md) mục 1.9 |
| `KC-02` | Đề xuất của tài liệu: **nguồn chuẩn của việc gán vai trò là `officer_role` trong sàn.** Gán và thu hồi vai trò chỉ đi qua `identity-service` (quyền `user.scope.assign`), được kiểm `AC-012` và ghi nhật ký theo `AC-059`, rồi `identity-service` đẩy sang Keycloak qua API quản trị của Keycloak. Không gán vai trò nghiệp vụ trực tiếp trên bảng điều khiển của Keycloak. Một tác vụ đối soát định kỳ so realm role trong Keycloak với `officer_role`; lệch là cảnh báo bảo mật, không tự sửa theo chiều nào |
| `KC-03` | Chặng 2 lấy vai trò từ token nhưng chỉ chấp nhận khi phiên (`officer_session.sid` trùng `sid` của Keycloak) **đã được mở** và chưa bị thu hồi. Phiên chỉ mở ở `GET /api/v1/admin/me`; token có `sid` chưa có phiên bị từ chối `401 AUTH_REQUIRED`, client gọi `/admin/me` trước (đề xuất của tài liệu, task T2.C12, [API](04-api.md) `QT-A20`). Mọi thay đổi vai trò, phạm vi hay trạng thái tài khoản thu hồi phiên ở cả Keycloak và sàn ngay lúc đổi, với `end_reason = 'permission_changed'` hoặc `'account_revoked'`. Như vậy `AC-005` giữ được mà không phải chờ token hết hạn |
| `KC-04` | Chỉ `identity-service` giữ thông tin client có quyền gọi API quản trị của Keycloak. Không service nào khác gọi API quản trị của Keycloak, và không service nào đọc cơ sở dữ liệu của Keycloak. Kiểm bằng quy tắc phụ thuộc trong tích hợp liên tục |
| `KC-05` | Người quản trị hạ tầng Keycloak (realm quản trị gốc của Keycloak) **không** phải vai trò `system_admin` của sàn và không được giữ vai trò nghiệp vụ nào. Tài khoản quản trị gốc chỉ dùng cho việc hạ tầng, có hai yếu tố, chỉ truy cập từ vùng quản trị hạ tầng. Mọi sự kiện quản trị của Keycloak (đổi người dùng, đổi vai trò, đổi luồng xác thực, đổi chính sách) phải bật ghi và chuyển vào nhật ký kiểm toán của sàn, vì người giữ quyền này đặt lại được mật khẩu và yếu tố thứ hai của bất kỳ cán bộ nào |
| `AC-063` | Tài khoản cán bộ trong sàn luôn có cột định danh ngoài (`officer.external_id`) và cột nguồn danh tính (`officer.identity_source`). Theo D-08, `external_id` giữ định danh người dùng của Keycloak (giá trị `sub` của token realm cán bộ), là khoá nối giữa token và bản ghi `officer`. Từ task T0.7 enum `officer_identity_source` có giá trị `keycloak` làm mặc định, và ràng buộc chk_officer_credential buộc mọi tài khoản có `external_id`, cấm nguồn `platform_db` (mục 5.10). Không sinh mã ghi một giá trị nguồn danh tính chưa có trong lược đồ |

Đường đổi nguồn danh tính về sau: nếu cơ quan muốn liên kết thư mục người dùng (LDAP hoặc tương đương) hay hệ thống đăng nhập một lần của thành phố, việc đó làm **trong Keycloak** (liên kết thư mục người dùng, hoặc thêm một IdP môi giới cho realm cán bộ), không sửa service nào. Đây là đề xuất của tài liệu thay cho interface `OfficerIdentityProvider` với ba cài đặt ở bản trước của mục này: interface đó được thiết kế khi sàn tự kiểm mật khẩu, và không còn cần khi Keycloak đã đứng ở ranh giới xác thực.

### 5.4 Mật khẩu cán bộ: nằm trong Keycloak, không nằm trong cơ sở dữ liệu nghiệp vụ

| Nội dung | Yêu cầu |
|---|---|
| Nơi lưu | Trong Keycloak, ở cơ sở dữ liệu riêng của Keycloak. Đề xuất của tài liệu: cơ sở dữ liệu này đặt trong vùng dữ liệu (xem [bảo mật](09-bao-mat.md) mục 9.8), tách khỏi tám lược đồ nghiệp vụ, có tài khoản truy cập riêng mà không service nghiệp vụ nào được cấp. **Không có cột mật khẩu nào trong cơ sở dữ liệu nghiệp vụ của sàn** |
| Thuật toán băm | Cấu hình trong chính sách mật khẩu của realm cán bộ. Đề xuất của tài liệu: chọn Argon2 trong chính sách mật khẩu của realm, nếu bản Keycloak triển khai hỗ trợ; nếu không thì dùng thuật toán mặc định của bản đó và ghi rõ trong hồ sơ cấp độ. Cấm cấu hình thuật toán băm thông thường (SHA-256, SHA-512, MD5 không có hàm dẫn xuất khoá). Tham số chi phí đo trên máy chủ thật |
| Khoá phụ ngoài cơ sở dữ liệu | Bản trước của mục này yêu cầu một khoá phụ dùng chung lưu ngoài cơ sở dữ liệu. Keycloak không có cơ chế này sẵn; tài liệu **không** đề xuất tự viết phần mở rộng băm cho Keycloak. Rủi ro còn lại ghi ở [bảo mật](09-bao-mat.md) mục 9.2 |
| Chính sách độ mạnh | Đặt trong chính sách mật khẩu của realm cán bộ: độ dài tối thiểu, loại ký tự, không chứa tên đăng nhập, không trùng mật khẩu cũ, danh sách mật khẩu bị cấm. Giá trị cụ thể vẫn `[CẦN CHỐT]` ở mục 5.9 |
| Không ai xem được | Không có đường nào trong sàn trả về mật khẩu hay giá trị băm của nó, vì sàn không giữ. Quản trị hệ thống chỉ **yêu cầu đặt lại** qua `identity-service`; `identity-service` gọi Keycloak đặt mật khẩu tạm và buộc đổi ở lần đăng nhập sau. Mỗi lần đặt lại ghi nhật ký kiểm toán và thông báo cho chủ tài khoản |
| Cấm trong nhật ký và log | Mật khẩu, giá trị băm, mã xác thực một lần, token không bao giờ xuất hiện trong bất kỳ loại log nào, kể cả log của Keycloak. Xem quy tắc ghi log ở [chương bảo mật](09-bao-mat.md) mục 9.4 |
| Thông điệp lỗi | Trang đăng nhập của realm cán bộ trả cùng một thông điệp cho sai tên đăng nhập và sai mật khẩu |
| Đường dự phòng | Đề xuất của tài liệu: **không** giữ đường đăng nhập dự phòng bằng mật khẩu lưu trong cơ sở dữ liệu nghiệp vụ của sàn. Đường dự phòng như vậy dựng lại đúng tài sản mà D-08 đã bỏ đi. Keycloak không khả dụng thì cán bộ không đăng nhập được; xem `[CẦN CHỐT]` ở mục 5.9 |

### 5.5 Xác thực hai yếu tố

| Nội dung | Yêu cầu |
|---|---|
| Bắt buộc | **Mọi** tài khoản trong realm cán bộ, không trừ tài khoản nào, kể cả tài khoản quản trị hệ thống và tài khoản dùng để nghiệm thu. Luồng xác thực của realm cán bộ đặt yếu tố thứ hai là bắt buộc, không có nhánh điều kiện nào bỏ qua được. Ràng buộc `CHECK (mfa_enabled = true)` trên bảng `officer` giữ nguyên như một khẳng định: sàn không có tài khoản cán bộ nào được miễn |
| Mật khẩu không được là yếu tố duy nhất | Keycloak chỉ cấp token khi đã qua cả hai yếu tố. Mọi trạng thái chưa hoàn tất (chưa qua yếu tố thứ hai, chưa đăng ký yếu tố thứ hai, phải đổi mật khẩu) diễn ra trên trang của Keycloak, trước khi có token, nên không có token nào gọi được API nghiệp vụ trong các trạng thái đó |
| Lần đầu | Tài khoản mới được Keycloak buộc đổi mật khẩu tạm rồi đăng ký yếu tố thứ hai (hành động bắt buộc của Keycloak) trước khi cấp token đầu tiên |
| Mã dự phòng | Nếu dùng, là mã dự phòng của Keycloak, giá trị rõ chỉ hiện một lần. Dùng một mã dự phòng phát sinh cảnh báo bảo mật và buộc đăng ký lại yếu tố thứ hai. Nếu bản Keycloak triển khai không hỗ trợ mã dự phòng ở mức chính thức thì không dùng, và khôi phục đi theo dòng "Khôi phục" dưới đây |
| Giới hạn thử | Nhập sai yếu tố thứ hai cũng tính vào ngưỡng khoá tài khoản ở `AC-035`. Phải có kiểm thử chứng minh cấu hình chống dò của realm cán bộ đếm cả lần sai yếu tố thứ hai, không chỉ đọc cấu hình |
| Khôi phục | Mất thiết bị chứa yếu tố thứ hai thì quản trị hệ thống yêu cầu đặt lại qua `identity-service`, và `identity-service` chỉ gọi Keycloak xoá yếu tố cũ sau khi đã có xác nhận của lãnh đạo đơn vị của người đó. Không đặt lại yếu tố thứ hai trên bảng điều khiển của Keycloak (`KC-02`, `KC-05`). Ràng buộc cơ sở dữ liệu ghi nhận xác nhận của lãnh đạo hiện nằm trên `officer_second_factor`, xem mục 5.10 |

### 5.6 Giới hạn dải IP mạng cơ quan

| Nội dung | Yêu cầu |
|---|---|
| Phạm vi áp dụng | Toàn bộ cổng quản trị: giao diện quản trị, mọi đường dẫn `/api/v1/admin/**`, **và mọi đường dẫn của realm cán bộ trên Keycloak** (trang đăng nhập, điểm cấp token, điểm làm mới token). Không có endpoint quản trị nào nằm ngoài giới hạn này, và không service nào trong chín service được phơi trực tiếp ra ngoài cụm gateway quản trị |
| Chặn ở hai lớp | Lớp **API Gateway** của cụm quản trị (Kong hoặc Apache APISIX, xem [API](04-api.md) mục 1.9), đặt cả trước Keycloak với các đường dẫn của realm cán bộ; và lớp ứng dụng khi kiểm phiên (chặng 1 ở mục 7.1). Một lớp bị cấu hình sai thì lớp còn lại vẫn chặn. Đây là ngoại lệ có chủ ý của nguyên tắc "không đặc tả trùng": giới hạn dải IP là biện pháp chặn, không phải logic nghiệp vụ. Không dựa vào Keycloak để chặn IP |
| Áp cả trong phiên | Kiểm địa chỉ IP ở mọi yêu cầu, không chỉ lúc đăng nhập. Phiên đang mở mà địa chỉ IP ra ngoài dải cho phép thì khoá phiên ngay ở cả sàn và Keycloak, phát sinh cảnh báo: `officer_session.client_ip_in_allowlist` chuyển `false`, phiên kết thúc với `end_reason = 'ip_out_of_range'` |
| Danh sách dải IP | Là dữ liệu cấu hình theo bản triển khai, không viết cứng. Nguồn chuẩn cho lớp ứng dụng là bảng `admin_ip_allowlist`, lịch sử thay đổi ở bảng bất biến `admin_ip_allowlist_history`; khoá `system_setting` `officer_ip_allowlist` giữ cho lớp chặn ở mạng lúc dựng bản triển khai, và `officer.allowed_ip_cidrs` chỉ thu hẹp thêm cho một tài khoản. Mọi thay đổi cần hai người xác nhận — ràng buộc buộc người phê duyệt khác người đề nghị — ghi nhật ký kiểm toán và phát sinh cảnh báo bảo mật, vì mở rộng dải IP là cách đơn giản nhất để vô hiệu hoá biện pháp này |
| Nhật ký | Mỗi lần từ chối vì ngoài dải IP ghi một bản ghi nhật ký riêng, phân biệt với đăng nhập sai mật khẩu, và đưa vào chỉ số giám sát ở [chương phi chức năng](10-phi-chuc-nang.md) mục 10.6 |
| Hệ quả vận hành phải nói rõ | Cán bộ không làm việc được từ nhà hay từ thiết bị cá nhân ngoài mạng cơ quan. Nếu có điểm tiếp nhận cấp xã dùng đường Internet thường thì cán bộ ở đó không vào được hệ thống, và phải có giải pháp thay thế trước khi triển khai, xem [chương bảo mật](09-bao-mat.md) mục 9.8 |

### 5.7 Chính sách tài khoản cán bộ

Cột "Thực thi ở" là đề xuất của tài liệu về nơi đặt từng chính sách sau D-08.

| Mã | Chính sách | Chi tiết bắt buộc | Thực thi ở |
|---|---|---|---|
| `AC-030` | Xác thực hai yếu tố cho mọi tài khoản cán bộ | Bắt buộc, không tài khoản nào được miễn. Chi tiết ở mục 5.5. Mật khẩu một mình không bao giờ đủ để vào hệ thống | Luồng xác thực realm cán bộ |
| `AC-031` | Ký số cá nhân khi duyệt hồ sơ | Dùng chữ ký số cá nhân, không dùng mật khẩu thay thế. Áp dụng cho: duyệt, từ chối, kết luận điều kiện Điều 55, gỡ chặn, sửa dữ liệu pháp lý, ra lệnh giải ngân và hoàn trả. Việc đăng nhập qua Keycloak **không** làm giảm yêu cầu này: đăng nhập là để vào hệ thống, ký số là để chịu trách nhiệm về một quyết định | Service sở hữu dữ liệu, chặng 4 |
| `AC-032` | Phê duyệt trước khi kết xuất hàng loạt | Trên 500 bản ghi phải có phê duyệt của lãnh đạo đơn vị. Số bản ghi tính trên kết quả thực tế, không trên tham số yêu cầu | `reporting-service` |
| `AC-033` | Giới hạn dải IP nội bộ | Chi tiết ở mục 5.6 | Gateway và lớp ứng dụng |
| `AC-034` | Rà soát quyền định kỳ | Chu kỳ 6 tháng. Kỳ gần nhất ghi nhận trên hệ thống là 15/09/2026, kỳ tiếp theo 15/03/2027. Hệ thống hiển thị số tài khoản chưa được rà soát và cho mở đợt rà soát. Đợt rà soát phải đối chiếu danh sách tài khoản đang hoạt động với danh sách nhân sự thực tế của đơn vị, không chỉ rà soát vai trò. Đợt rà soát đối chiếu thêm realm role trong Keycloak với `officer_role` (`KC-02`) | `identity-service` |
| `AC-035` | Tự khoá sau đăng nhập sai liên tiếp | Khoá tài khoản sau 5 lần sai liên tiếp, tính cả lần sai mật khẩu và lần sai yếu tố thứ hai, phát sinh cảnh báo bảo mật kèm tài khoản và địa chỉ IP. Mở khoá là thao tác của quản trị hệ thống qua `identity-service`, ghi nhật ký. Ngoài ra áp giới hạn tần suất theo địa chỉ IP ở gateway trước Keycloak | Cấu hình chống dò của realm cán bộ, cộng gateway |
| `AC-036` | Cảnh báo đăng nhập ngoài giờ hành chính và từ địa chỉ IP lạ | Không chặn tự động, nhưng gắn nhãn "cần xem xét" và đưa vào danh sách cảnh báo bảo mật | `identity-service`, từ sự kiện đăng nhập của Keycloak |
| `AC-037` | Cảnh báo kết xuất bất thường | Vượt ngưỡng số bản ghi kết xuất trong một phiên làm việc thì phát sinh cảnh báo `[CẦN CHỐT]` — ngưỡng cụ thể cho cảnh báo kết xuất bất thường trong một phiên. Màn hình `AuditLog.dc.html` nêu một ví dụ 2.400 bản ghi trong một phiên nhưng không nêu ngưỡng. Ai trả lời: bộ phận an toàn thông tin của Sở | `reporting-service` |
| `AC-038` | Thu hồi quyền khi cán bộ chuyển công tác hoặc nghỉ việc | Chi tiết ở mục 5.8 | `identity-service`, rồi Keycloak |
| `AC-039` | Không dùng tài khoản dùng chung | Mỗi cán bộ một tài khoản, gắn với một số định danh cá nhân. Hệ thống chặn hai tài khoản cán bộ cùng số định danh đang hoạt động | `identity-service` |
| `AC-064` | Độ mạnh mật khẩu | Độ dài tối thiểu, yêu cầu về loại ký tự, và danh sách mật khẩu bị cấm là tham số của chính sách mật khẩu realm cán bộ, kiểm ở **phía máy chủ** Keycloak chứ không chỉ ở giao diện. Bắt buộc có: chặn mật khẩu phổ biến, chặn mật khẩu chứa tên đăng nhập, chặn trùng với mật khẩu cũ trong một số lần gần nhất. Chặn mật khẩu chứa họ tên của chính người đó: đề xuất kiểm bằng danh sách cấm hoặc phần mở rộng chính sách; nếu bản Keycloak triển khai không làm được thì ghi rõ là chưa đáp ứng. Giá trị cụ thể ở mục 5.9 | Chính sách mật khẩu realm cán bộ |
| `AC-065` | Buộc đổi mật khẩu lần đầu | Mật khẩu đặt khi tạo tài khoản hoặc khi đặt lại là mật khẩu tạm, buộc đổi ngay trong lần đăng nhập đầu bằng hành động bắt buộc của Keycloak. Trước khi đổi, Keycloak không cấp token | Keycloak |
| `AC-066` | Đổi mật khẩu định kỳ | Có chu kỳ buộc đổi trong chính sách mật khẩu realm, kèm nhắc trước khi hết hạn. Lưu ý khi chốt chu kỳ: buộc đổi quá dày làm cán bộ chọn mật khẩu dễ đoán theo quy luật, nên chu kỳ phải đi kèm `AC-064` và `AC-030` mới có tác dụng. Giá trị cụ thể ở mục 5.9 | Chính sách mật khẩu realm cán bộ |
| `AC-067` | Lịch sử mật khẩu | Chặn dùng lại một số mật khẩu gần nhất bằng chính sách lịch sử mật khẩu của realm. Không ai xem được lịch sử đó | Chính sách mật khẩu realm cán bộ |
| `AC-068` | Tài khoản không hoạt động | Tài khoản không đăng nhập trong một khoảng thời gian thì tự chuyển sang `account_status = 'suspended'` và bị vô hiệu trong Keycloak, phải có xác nhận của lãnh đạo đơn vị mới mở lại. `officer.last_login_at` cập nhật từ sự kiện đăng nhập của Keycloak | `identity-service`, rồi Keycloak |
| `AC-069` | Không có tài khoản mặc định | Không có tài khoản nào có mật khẩu mặc định, kể cả trong Keycloak. Tài khoản quản trị khởi tạo của Keycloak dùng cho việc dựng hệ thống phải xoá hoặc vô hiệu sau khi tạo tài khoản quản trị hạ tầng có tên người (`KC-05`). Tài khoản `system_admin` đầu tiên của sàn tạo bằng một thao tác khởi tạo có ghi nhật ký, mật khẩu tạm, buộc đổi và đăng ký yếu tố thứ hai ngay lần đăng nhập đầu. Bộ kiểm thử phải có bài kiểm chứng rằng sau khi khởi tạo không có tài khoản nào, ở cả hai realm và ở realm quản trị gốc, dùng được bằng mật khẩu đã biết | Keycloak và quy trình khởi tạo |

### 5.8 Thu hồi quyền khi cán bộ chuyển công tác hoặc nghỉ việc

**Đây là một quy trình hành chính, phải có người thực hiện. Hệ thống không tự biết một cán bộ đã nghỉ việc.** Keycloak không thay đổi điều này: tài khoản trong realm cán bộ vẫn do sàn tạo, không liên kết với thư mục nhân sự của cơ quan. Phải nói rõ với chủ đầu tư, không được viết như thể hệ thống tự xử lý.

Quy trình bắt buộc:

| Bước | Việc | Người làm |
|---|---|---|
| 1 | Có quyết định điều động, chuyển công tác, nghỉ việc, hoặc nghỉ hưu | Cơ quan ra quyết định |
| 2 | Thông báo cho quản trị hệ thống kèm số và ngày quyết định, trong cùng ngày quyết định có hiệu lực | Bộ phận tổ chức nhân sự của đơn vị |
| 3 | Phân công lại toàn bộ hồ sơ mà cán bộ đó đang giữ, **trước khi** khoá tài khoản. Không để hồ sơ không có người xử lý, vì thời hạn hành chính với công dân vẫn đang đếm | Lãnh đạo đơn vị |
| 4 | Qua `identity-service`: đặt `officer.account_status = 'revoked'`, thu hồi toàn bộ vai trò và phạm vi dữ liệu, thu hồi mọi phiên đang mở trong `officer_session` với `end_reason = 'account_revoked'`; `identity-service` vô hiệu người dùng trong realm cán bộ, đăng xuất mọi phiên Keycloak và xoá các yếu tố thứ hai đã đăng ký | Quản trị hệ thống |
| 5 | Ghi nhật ký kiểm toán kèm số và ngày quyết định làm căn cứ | Hệ thống, tự động theo thao tác bước 4 |
| 6 | Đối chiếu trong đợt rà soát quyền 6 tháng: so danh sách tài khoản đang hoạt động với danh sách nhân sự thực tế, và so trạng thái tài khoản trong sàn với trạng thái người dùng trong Keycloak | Quản trị hệ thống và lãnh đạo đơn vị |

Biện pháp bù vì quy trình này phụ thuộc con người:

| Mã | Biện pháp |
|---|---|
| `AC-070` | Tài khoản cán bộ **có thời hạn**, không vô thời hạn. Mỗi tài khoản có ngày hết hiệu lực ở `officer.account_valid_to`, mặc định theo chu kỳ rà soát quyền; đến ngày đó mà lãnh đạo đơn vị không gia hạn thì tài khoản tự tạm ngưng ở sàn và bị vô hiệu trong Keycloak. Đây là cách biến một việc dễ bị quên (thu hồi) thành một việc phải làm chủ động (gia hạn) |
| `AC-071` | Hệ thống có báo cáo "tài khoản còn hoạt động theo đơn vị", kết xuất được để bộ phận tổ chức nhân sự đối chiếu, và báo cáo "tài khoản không đăng nhập trên n ngày" theo `AC-068` |
| `AC-072` | Khoá tài khoản **không** xoá tài khoản và không xoá nhật ký, ở cả sàn và Keycloak (người dùng Keycloak bị vô hiệu, không bị xoá). Dấu vết của mọi hành động người đó đã làm giữ nguyên, vì nhật ký kiểm toán là chứng cứ cho quyết định hành chính |
| `AC-073` | Rủi ro còn lại, ghi nhận công khai: trong khoảng từ lúc một cán bộ thực tế không còn thẩm quyền đến lúc có người khoá tài khoản, tài khoản đó vẫn duyệt được hồ sơ nếu truy cập từ mạng cơ quan. Đề xuất của tài liệu để thu hẹp khoảng trống: liên kết realm cán bộ của Keycloak với thư mục người dùng của cơ quan khi cơ quan có thư mục đó; khi ấy tài khoản bị vô hiệu ở thư mục là mất quyền đăng nhập ngay, và việc này không sửa service nào (mục 5.3). Xem [chương bảo mật](09-bao-mat.md) mục 9.2 |

### 5.9 Điểm phải chốt trước khi lập trình phần xác thực

`[CẦN CHỐT]` **Chính sách mật khẩu cụ thể của Sở.** Cần đủ sáu giá trị: độ dài tối thiểu; yêu cầu về loại ký tự (hoặc chính sách chỉ yêu cầu độ dài, không yêu cầu loại ký tự); số lần sai liên tiếp trước khi khoá (tài liệu đang dùng 5 theo `AC-035`); chu kỳ buộc đổi mật khẩu theo `AC-066`; số mật khẩu gần nhất không được dùng lại theo `AC-067`; và số ngày không đăng nhập thì tạm ngưng tài khoản theo `AC-068`. Ai trả lời: Sở Nông nghiệp và Môi trường, bộ phận an toàn thông tin, theo quy chế an toàn thông tin của Sở nếu đã ban hành. Tài liệu này không đặt số thay, vì đây là chính sách của cơ quan chứ không phải tham số kỹ thuật. Sau D-08, các giá trị này nạp vào chính sách mật khẩu và cấu hình chống dò của realm cán bộ.

`[CẦN CHỐT]` **Yếu tố thứ hai dùng gì**: ứng dụng sinh mã trên điện thoại theo chuẩn thời gian (TOTP), thiết bị khoá vật lý (FIDO2 hoặc WebAuthn), hay tin nhắn gửi mã? Ai trả lời: Sở Nông nghiệp và Môi trường cùng bộ phận an toàn thông tin. Những điểm cần cân nhắc khi chốt, nêu để người quyết định có đủ thông tin:

| Phương án | Điểm mạnh | Điểm yếu |
|---|---|---|
| Ứng dụng sinh mã (TOTP) | Không chi phí thiết bị, không phụ thuộc mạng di động, hoạt động ở nơi không có tín hiệu | Cán bộ phải dùng điện thoại cá nhân, hoặc cơ quan phải cấp thiết bị. Đổi điện thoại là một lần đăng ký lại |
| Thiết bị khoá vật lý | Mức bảo vệ cao nhất, chống được việc lừa lấy mã | Chi phí thiết bị cho toàn bộ cán bộ, phải có quy trình cấp, thu hồi, xử lý khi mất |
| Tin nhắn gửi mã | Cán bộ không phải cài gì, dễ triển khai nhất | Yếu nhất trong ba phương án: mã đi qua mạng di động, có rủi ro bị chuyển hướng tin nhắn; phụ thuộc vùng phủ sóng và dịch vụ gửi tin nhắn; có chi phí theo lượt gửi. Keycloak cũng không có sẵn yếu tố này, phải thêm phần mở rộng |

Phải chốt trước khi lập trình phần xác thực, và không được để công cụ sinh mã tự chọn. Luồng xác thực realm cán bộ phải cho phép nhiều phương án cùng tồn tại (ví dụ ứng dụng sinh mã là mặc định, thiết bị khoá vật lý cho tài khoản quản trị và lãnh đạo). Lưu ý: tin nhắn gửi mã ở đây chỉ là phương án cho **cán bộ**; với công dân, OTP SMS không bao giờ là yếu tố chính.

`[CẦN CHỐT]` **Khi Keycloak không khả dụng.** Theo đề xuất ở mục 5.4, không có đường đăng nhập dự phòng bằng mật khẩu trong cơ sở dữ liệu nghiệp vụ, nên Keycloak ngừng là toàn bộ cán bộ ngừng đăng nhập (phiên đã mở vẫn chạy tới khi token hết hạn). Câu hỏi: mức sẵn sàng yêu cầu cho Keycloak (chạy cụm nhiều nút hay một nút), và có cần quy trình truy cập khẩn cấp có giám sát khi Keycloak ngừng hay chấp nhận ngừng xử lý hồ sơ trong thời gian đó? Ai trả lời: Sở Nông nghiệp và Môi trường cùng bộ phận an toàn thông tin. Thời hạn hành chính với công dân vẫn đếm trong lúc ngừng, nên câu trả lời ảnh hưởng tới nghĩa vụ của cơ quan.

### 5.10 Lược đồ và đặc tả API sau khi khớp D-08 (task T0.7)

Bản trước của mục này liệt kê bảy điểm lược đồ và đặc tả API chưa khớp D-08. Người giữ hợp đồng đã sửa cả bảy ở task T0.7, sửa thẳng vào `V001` của `db/identity` vì lược đồ chưa phát hành (`db/README.md`). Bảng dưới ghi kết quả, để người đọc chương này không phải dò lại lịch sử:

| Điểm | Đã sửa thành |
|---|---|
| Enum `officer_identity_source` | Thêm giá trị `keycloak`, làm mặc định của `officer.identity_source`. Giá trị `platform_db` giữ trong enum nhưng ràng buộc cấm dùng; xem `[CẦN CHỐT]` T0.7-OFFICER-SOURCE ở [mô hình dữ liệu](03-mo-hinh-du-lieu.md) mục 5.3 |
| Ràng buộc chk_officer_credential | Mọi tài khoản phải có `external_id` (bằng claim `sub` của Keycloak) và không được mang nguồn `platform_db` |
| Cột mật khẩu và bí mật yếu tố thứ hai trên `officer` | Bỏ hẳn, cùng hai ràng buộc về thuật toán và tham số băm. Sàn không lưu mật khẩu hay khoá TOTP của cán bộ ở bất kỳ dạng nào |
| Hai bảng lịch sử mật khẩu và mã dự phòng | Bỏ; chức năng do chính sách mật khẩu và credential của realm cán bộ đảm nhận |
| Bảng `officer_second_factor` | Bỏ cột khoá; còn `credential_ref` trỏ tới credential trong Keycloak, trạng thái, người vô hiệu, xác nhận của lãnh đạo. Ràng buộc chk_osf_reset_confirmed siết thêm: người vô hiệu khác chính chủ thì lãnh đạo xác nhận phải có đủ người, thời điểm và phải khác người vô hiệu (mục 5.5) |
| Trạng thái phiên chưa hoàn tất | Bỏ enum trạng thái phiên và cột tương ứng trên `officer_session`. Bước chưa hoàn tất diễn ra trên trang của Keycloak; `officer_session.sid` trùng `sid` của Keycloak (`KC-03`) |
| Đường dẫn xác thực cán bộ | Bỏ bảy đường dẫn đăng nhập, yếu tố thứ hai, mã dự phòng, đổi mật khẩu, đăng ký yếu tố thứ hai; giữ đặt lại mật khẩu và đặt lại yếu tố thứ hai của quản trị, hai đường này gọi API quản trị của Keycloak ([API](04-api.md) mục 2.2, 3.1) |

---

## 6. Uỷ quyền của công dân

### 6.1 Mô hình dữ liệu khái niệm

Chi tiết bảng và trường ở [chương mô hình dữ liệu](03-mo-hinh-du-lieu.md). Ở đây nêu khái niệm và quy tắc.

`delegation`:

| Thành phần | Nội dung |
|---|---|
| Người uỷ quyền | Số định danh cá nhân, lấy từ VNeID. Phải là người đứng tên trên Giấy chứng nhận của thửa đất trong phạm vi uỷ quyền |
| Người được uỷ quyền | Số định danh cá nhân, lấy từ VNeID. Phải đã có tài khoản trên sàn và đã hoàn thiện hồ sơ |
| Phạm vi | `scope_parcel_id` cho thửa đất cụ thể, và `scope_actions` cho danh sách hành động được phép |
| Hiệu lực | `valid_from`, `valid_to`. Bắt buộc có ngày kết thúc |
| Căn cứ | Tệp văn bản uỷ quyền có chữ ký số của tổ chức công chứng. Bắt buộc, không lưu được nếu thiếu |
| Trạng thái | `delegation_status`: `pending_verification`, `active`, `expired`, `revoked` |
| Thu hồi | `revoked_at`, `revoke_reason`. Cán bộ kiểm tra văn bản uỷ quyền ghi ở `verified_by` và `verified_at` (quyền `delegation.verify`, đề xuất của tài liệu; xem `AC-047`) |

### 6.2 Phạm vi uỷ quyền

| Nhóm hành động | Mã | Ghi chú |
|---|---|---|
| Tra cứu và theo dõi hồ sơ của thửa đất | — | Mức thấp nhất, đi kèm mọi uỷ quyền còn hiệu lực, không cần giá trị riêng trong `scope_actions` |
| Khai và gửi hồ sơ giao dịch | `submit_case` | Người được uỷ quyền ký số bằng chữ ký số của chính mình, hệ thống ghi rõ hành động thực hiện theo uỷ quyền |
| Nộp nghĩa vụ tài chính | `pay_fee` | |
| Nhận và phản hồi yêu cầu bổ sung | `upload_document` | |
| Rút hồ sơ | `[CẦN CHỐT]` chưa có giá trị trong `scope_actions` | Phải nêu rõ trong văn bản uỷ quyền, không mặc định đi kèm `submit_case`. Cần chốt: có thêm giá trị `withdraw_case` vào `delegation.scope_actions` hay không. Ai trả lời: Văn phòng Đăng ký đất đai thành phố |

### 6.3 Quy tắc

| Mã | Quy tắc |
|---|---|
| `AC-040` | Uỷ quyền phải có văn bản công chứng. Đây là giấy tờ duy nhất sàn yêu cầu nộp, vì nội dung uỷ quyền không có trong cơ sở dữ liệu quốc gia |
| `AC-041` | Uỷ quyền phải có thời hạn kết thúc. Không có uỷ quyền vô thời hạn trên sàn |
| `AC-042` | Hết hạn thì tự chuyển `expired`, quyền mất hiệu lực ngay, không chờ cán bộ xác nhận |
| `AC-043` | Người uỷ quyền thu hồi được bất kỳ lúc nào. Thu hồi có hiệu lực ngay với các hành động chưa thực hiện; không làm mất hiệu lực hành động đã thực hiện hợp pháp trước đó |
| `AC-044` | Hồ sơ do người được uỷ quyền gửi hiển thị rõ cả hai người: người có quyền sử dụng đất và người thực hiện theo uỷ quyền. Nhật ký kiểm toán ghi cả hai |
| `AC-045` | Người được uỷ quyền không được uỷ quyền lại cho người thứ ba trên sàn |
| `AC-046` | Hồ sơ đang mở do người được uỷ quyền gửi, nếu uỷ quyền bị thu hồi hoặc hết hạn giữa luồng: hồ sơ không bị dừng, nhưng các hành động tiếp theo chỉ người có quyền sử dụng đất hoặc người được uỷ quyền mới thực hiện được. Hệ thống thông báo cho cả hai bên |
| `AC-047` | Uỷ quyền mới cần cán bộ kiểm tra văn bản công chứng trước khi `active` `[CẦN CHỐT]` — uỷ quyền có cần cán bộ xét không, hay tự có hiệu lực ngay sau khi tải văn bản có chữ ký số hợp lệ của tổ chức công chứng. Việc này ảnh hưởng tới việc có cần trạng thái `pending_review` hay không. Hiện thực tạm theo đề xuất của tài liệu (theo `QT-ID8`, task hiện thực luồng uỷ quyền công dân): cán bộ có mã quyền `delegation.verify` (`verification_officer`, `unit_leader`) xác nhận văn bản công chứng qua `POST /api/v1/admin/delegations/{id}/verify`, ghi `verified_by`/`verified_at` rồi chuyển `pending_verification` → `active`; vẫn chờ Văn phòng Đăng ký đất đai thành phố trả lời (`CC-83`) để chốt có cần bước cán bộ xét hay không. Ai trả lời: Văn phòng Đăng ký đất đai thành phố |

---

## 7. Kiểm tra quyền ở tầng API

### 7.1 Thứ tự kiểm

Mọi yêu cầu tới API nghiệp vụ **đi qua API Gateway trước** (Kong hoặc Apache APISIX; không service nào phơi trực tiếp ra ngoài), rồi qua đúng bốn chặng dưới đây, theo thứ tự này. Không được đổi thứ tự và không được bỏ chặng nào. Gateway lo xác thực token, giới hạn tần suất, định tuyến và ghi nhật ký truy cập; bốn chặng dưới đây là việc của service — phân chia đầy đủ ở [API](04-api.md) mục 1.9.

```mermaid
flowchart LR
    A["Yêu cầu vào<br/>qua API Gateway"] --> B["1. Xác thực<br/>token Keycloak hợp lệ,<br/>phiên chưa thu hồi,<br/>IP trong dải cho phép"]
    B --> C["2. Vai trò và quyền<br/>vai trò có mã quyền tương ứng<br/>với hành động không"]
    C --> D["3. Phạm vi dữ liệu<br/>bản ghi có thuộc admin_unit_code<br/>được phép không"]
    D --> E["4. Trạng thái hồ sơ<br/>hành động có hợp lệ với<br/>trạng thái hiện tại không"]
    E --> F["Thực hiện, ghi nhật ký,<br/>ghi mốc lên sổ cái primary nếu là quyết định"]
    B -->|"thất bại"| X1["401 — chưa xác thực"]
    C -->|"thất bại"| X2["403 — không có quyền"]
    D -->|"thất bại"| X3["404 — không tìm thấy"]
    E -->|"thất bại"| X4["409 — xung đột trạng thái"]
```

| Chặng | Kiểm gì | Kiểm ở đâu | Mã lỗi khi thất bại |
|---|---|---|---|
| 1. Xác thực | Token do Keycloak cấp, đúng realm của cụm định tuyến, chữ ký hợp lệ và chưa hết hạn; phiên chưa bị thu hồi; với tài khoản cán bộ thì địa chỉ IP thuộc dải cho phép, tài khoản không bị khoá, không tạm ngưng, không quá hạn hiệu lực. Hai yếu tố và buộc đổi mật khẩu đã được Keycloak kiểm trước khi cấp token, xem mục 5.5 | Chia hai phần, không làm trùng: **API Gateway** kiểm chữ ký, bên phát hành và thời hạn của token theo khoá công khai của realm, và kiểm dải IP của cụm quản trị; **`identity-service`** kiểm trạng thái phiên và trạng thái tài khoản. Việc xác minh thông tin đăng nhập là của Keycloak, xem mục 5.3. Gateway **không** đọc mã quyền và **không** đọc phạm vi dữ liệu, xem [API](04-api.md) mục 1.9 quy tắc `QT-GW1` | 401 |
| 2. Vai trò và quyền | Vai trò hiện tại có mã quyền ứng với hành động, theo ma trận ở mục 2. Với các hành động quyết định, kiểm thêm giới hạn hình thức giao dịch được giao, xem mục 1.4 | **Trong service sở hữu dữ liệu**, không ở gateway. Khai báo trên từng endpoint, kiểm bằng guard chung; không viết điều kiện phân quyền rải rác trong hàm nghiệp vụ. Hệ quả: một đường dẫn đã qua gateway vẫn có thể trả 403, và đó là đúng thiết kế | 403 |
| 3. Phạm vi dữ liệu | Bản ghi đích thuộc phạm vi dữ liệu của người dùng; với bên dân thì bản ghi thuộc chính mình hoặc thuộc uỷ quyền còn hiệu lực | Tầng truy cập dữ liệu, bằng điều kiện lọc tự thêm; thêm chính sách row level security ở cơ sở dữ liệu làm lưới an toàn | 404, cố ý không dùng 403 để không tiết lộ sự tồn tại của bản ghi |
| 4. Trạng thái hồ sơ | Hành động có nằm trong bảng chuyển trạng thái của [chương nghiệp vụ](01-nghiep-vu.md) mục 3.2 với trạng thái hiện tại không | Tầng nghiệp vụ, trong cùng giao dịch cơ sở dữ liệu với việc ghi thay đổi | 409 |

### 7.2 Quy tắc bổ sung

| Mã | Quy tắc |
|---|---|
| `AC-050` | Không bao giờ dựa vào việc giao diện ẩn một nút để coi là đã phân quyền. Mỗi endpoint tự kiểm đủ bốn chặng |
| `AC-051` | Với các hành động yêu cầu ký số (`AC-031`), chặng 4 phải xác minh chữ ký số trước khi ghi thay đổi. Chữ ký không hợp lệ trả `403 AUTH_SIGNATURE_INVALID`; không kiểm được (dịch vụ kiểm chữ ký không trả kết luận) trả `502 INTEGRATION_UNAVAILABLE` và không ghi thay đổi. Cách gọi kiểm: [API](04-api.md) mục 3.6 `QT-SIG1`–`QT-SIG5`. Sửa ở task T2.C10 (đề xuất của tài liệu): bản trước ghi "trả 422", lệch mã `AUTH_SIGNATURE_INVALID` 403 đã có ở [API](04-api.md) mục 1.5 từ task T2.C3 |
| `AC-052` | Hành động làm thay đổi trạng thái hồ sơ phải là bất biến theo khoá tự sinh của yêu cầu (idempotency key), để một lần bấm hai lần không sinh hai lần chuyển trạng thái |
| `AC-053` | Ghi nhật ký kiểm toán nằm trong cùng giao dịch cơ sở dữ liệu với hành vi nghiệp vụ. Nếu ghi nhật ký thất bại thì hành vi nghiệp vụ cũng không được cam kết |
| `AC-054` | Ghi mốc lên sổ cái là tác vụ bất đồng bộ có hàng đợi bền và cơ chế thử lại, trên lớp nào đang là primary cũng vậy. Nếu ghi mốc chưa thành công, bản ghi phải nằm trong danh sách chờ ghi mốc và hiển thị được cho lãnh đạo; không được âm thầm bỏ qua, và giao diện không được hiển thị "đã ghi mốc" |
| `AC-055` | Mọi endpoint kết xuất phải đếm số bản ghi của kết quả trước khi sinh tệp, và chuyển sang luồng chờ phê duyệt nếu vượt 500 |
| `AC-056` | Mọi lần đọc dữ liệu cá nhân của công dân bởi cán bộ đều ghi nhật ký kiểm toán ở mức bản ghi, không chỉ ghi lần đăng nhập |
| `AC-058` | Các đường dẫn xác thực của realm cán bộ trên Keycloak (đăng nhập, xác minh yếu tố thứ hai, đổi mật khẩu, cấp và làm mới token) không đi qua bốn chặng trên vì chưa có phiên, nhưng phải có bộ kiểm soát riêng: giới hạn tần suất theo địa chỉ IP ở gateway trước Keycloak, chống dò theo tài khoản ở Keycloak, kiểm dải IP mạng cơ quan trước khi Keycloak xử lý thông tin đăng nhập, và ghi nhật ký kiểm toán mọi lần thành công cũng như thất bại từ sự kiện đăng nhập của Keycloak |
| `AC-059` | Mọi thay đổi trên tài khoản cán bộ (tạo, khoá, mở khoá, đặt lại mật khẩu, đổi vai trò, đổi phạm vi dữ liệu, đổi giới hạn hình thức giao dịch, đăng ký lại yếu tố thứ hai) ghi nhật ký kiểm toán ở mức bản ghi kèm người thực hiện và căn cứ. Không có đường nào sửa trực tiếp bảng tài khoản cán bộ, hay sửa người dùng và vai trò trong realm cán bộ của Keycloak, mà không đi qua đường này (`KC-02`, `KC-05`) |
| `AC-060` | **Vai trò ghi vào `actor_role_code`** (`case_state_history.actor_role_code`, `audit_log.actor_role_code` và sự kiện kiểm toán tương ứng) là **vai trò thẩm quyền của thao tác**, không phải vai trò đầu tiên của tài khoản. Đề xuất của tài liệu (task T2.C10, từ báo cáo V2 ghi nhận G4), không phải bản chốt. Quy tắc chọn: lấy mã quyền mà chặng 2 đã kiểm cho thao tác (ví dụ `case.approve`, `case.approve.dual`, `case.reject`); trong các vai trò đang hiệu lực của tài khoản, chọn vai trò **đầu tiên theo thứ tự cố định** `receiving_officer`, `verification_officer`, `unit_leader`, `statistics_officer`, `system_admin` mà có mã quyền đó theo `role_permission` (ma trận mục 2). Danh sách quyền theo từng vai trò lấy từ `identity-service` (danh sách mã quyền theo từng vai trò trong thông điệp `OfficerRole` của gói `gddd.identity.v1`, thêm ở T2.C10), không viết cứng trong service. Thứ tự đi từ vai trò hẹp tới vai trò rộng để cùng một thao tác ghi cùng một vai trò bất kể tài khoản có thêm vai trò nào; thẩm quyền riêng của lãnh đạo đã có mã quyền riêng (`case.approve.dual`, `case.bulk_assign`) nên vẫn ghi đúng `unit_leader`. Không vai trò nào có mã quyền thì thao tác đã bị chặn ở chặng 2, không có gì để ghi. Bên dân: `citizen`, hoặc `organization_rep` khi thao tác nhân danh tổ chức. Cách nhận biết "nhân danh tổ chức" (task T2.C11, đề xuất, từ báo cáo T2.6f): `AccessService.ResolveCitizenBySubject` trả `represented_organization_id` của công dân, **và** bên tham gia hồ sơ mà công dân đó đứng tên trong thao tác là tổ chức (`case_party.party_kind = organization`) có `organization_id` bằng giá trị đó; thiếu một trong hai thì ghi `citizen`. Ghi chú ở task T2.C12 (báo cáo V2 lần 3): đặc tả hiện **chưa có đường tạo** `case_party` tổ chức mang `organization_id`: thân `PATCH /api/v1/cases/{id}` khai bên tổ chức bằng `party_kind = organization` và `tax_code`, không có `organization_id`, và `transaction-service` không tra mã số thuế ra tổ chức, nên trong Mốc 2 điều kiện thứ hai không bao giờ đúng, nhánh `organization_rep` không xảy ra và mọi thao tác bên dân ghi `citizen`; khi thêm đường khai bên tổ chức (cùng việc đối chiếu Cơ sở dữ liệu quốc gia về doanh nghiệp, `CC-20`) thì quy tắc trên áp nguyên. Khi `identity-service` chưa trả danh sách mã quyền theo vai trò (`OfficerRole.permission_codes` rỗng ở mọi vai trò, ví dụ bản `identity-service` cũ hơn T2.5f): tài khoản có đúng một vai trò đang hiệu lực thì ghi vai trò đó; nhiều vai trò thì ghi `null`, không đoán (task T2.C11 ghi lại cách `transaction-service` đã làm ở T2.6f). Tài khoản dịch vụ và tác vụ nền (ví dụ hết hạn bổ sung chuyển `returned`): `service_account` (mục 1.3). Ví dụ: cán bộ có `receiving_officer` và `verification_officer` duyệt hồ sơ thì ghi `verification_officer` (vai trò tiếp nhận không có `case.approve`); cán bộ có `verification_officer` và `unit_leader` duyệt hồ sơ không vượt ngưỡng thì ghi `verification_officer`, duyệt cấp hai thì ghi `unit_leader` |
| `AC-057` | Danh sách quyền của một vai trò là dữ liệu cấu hình, không viết cứng trong mã nguồn; nhưng bảng ánh xạ vai trò và quyền phải có bộ kiểm thử cố định cho các ràng buộc tách biệt quyền ở mục 4 |

Tham chiếu tên endpoint cụ thể: xem [chương đặc tả API](04-api.md) và [chương màn hình](07-man-hinh.md).
