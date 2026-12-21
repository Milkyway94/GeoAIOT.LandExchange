# 10. Yêu cầu phi chức năng

Chương này trả lời câu hỏi: hệ thống phải nhanh đến đâu, chịu được quy mô nào, sẵn sàng bao nhiêu, sao lưu và giữ dữ liệu thế nào, theo dõi bằng chỉ số gì, và phải tham số hoá chỗ nào để nhân bản sang tỉnh khác. Nhân bản sang tỉnh khác là **yêu cầu của hợp đồng**, nên mục 10.8 là yêu cầu bắt buộc có tiêu chí nghiệm thu, không phải khuyến nghị. Người đọc chính là kiến trúc giải pháp, đội hạ tầng, và hội đồng nghiệm thu. Kiến trúc triển khai xem [kiến trúc](02-kien-truc.md); các biện pháp an toàn xem [bảo mật](09-bao-mat.md).

Chương này đã cập nhật theo kiến trúc đã chốt của chủ đầu tư: microservices với chín service, và sổ cái là mạng Hyperledger Besu riêng theo lộ trình hybrid hai pha (`ADR-001` và `ADR-005` trong [kiến trúc](02-kien-truc.md)). Phần hạ tầng mạng sổ cái nằm ở cuối mục 10.2, chỉ tiêu sẵn sàng của mạng đó ở mục 10.3, bộ công cụ giám sát ở mục 10.6.

Lưu ý quan trọng khi đọc: phần lớn con số trong chương này là **đề xuất theo thông lệ hệ thống dịch vụ công**, chưa được tỉnh xác nhận, và được đánh dấu `[CẦN CHỐT]`. Những con số về quy mô (số thửa đất, số hồ sơ, số người dùng đồng thời) **chưa có**, nên chương này viết dưới dạng công thức theo tham số chứ không đưa con số giả.

## 10.1. Yêu cầu hiệu năng

Cách đo: thời gian phản hồi đo ở phía người dùng (từ lúc gửi yêu cầu đến lúc nội dung chính hiển thị xong), trên đường truyền `[CẦN CHỐT]` (đề xuất: 10 Mbps tải xuống, độ trễ mạng 50 ms), với cơ sở dữ liệu ở mức tải trung bình giờ cao điểm. Chỉ tiêu nêu theo phân vị vị thứ 95 (p95) và p99; p50 không dùng làm chỉ tiêu nghiệm thu vì che mất trường hợp chậm.

| Loại thao tác | Màn hình đại diện | p95 đề xuất | p99 đề xuất | Ghi chú |
|---|---|---|---|---|
| Tra cứu danh sách tin rao bán (có bộ lọc) | Tra cứu, Hồ sơ giao dịch | 1,5 giây | 3 giây | Mỗi trang tối đa 50 bản ghi. Lọc theo phường, xã, loại đất, giá, diện tích |
| Mở chi tiết một bản ghi | Chi tiết thửa đất, Chi tiết hồ sơ | 1,5 giây | 3 giây | Phần bản đồ nhúng tải sau, không chặn phần chính |
| Tra cứu một thửa đất theo số tờ và số thửa | Tra cứu, bản điện thoại | 1 giây | 2 giây | Thao tác dùng nhiều nhất của công dân |
| Tải lớp bản đồ — thửa đất, ranh giới phường xã | Bản đồ đất đai | 1 giây cho khung hình đầu tiên ở mức thu phóng toàn thành phố; 500 ms cho mỗi ô ảnh (tile) sau đó | 2 giây / 1 giây | Dùng ô ảnh vector đã dựng trước. Không dựng ô ảnh theo yêu cầu ở mức thu phóng nhỏ |
| Tải lớp quy hoạch, lớp giá theo vùng | Bản đồ đất đai | 2 giây | 4 giây | Lớp bật theo yêu cầu, không tải mặc định |
| Nộp hồ sơ giao dịch (gửi biểu mẫu, chưa tính tải tệp) | Nộp hồ sơ giao dịch | 3 giây | 5 giây | Bao gồm tự kiểm 4 điều kiện Điều 55. Nếu cần gọi `ilis` thì gọi bất đồng bộ |
| Tải tệp giấy tờ | Nộp hồ sơ, Chi tiết hồ sơ | 10 giây cho tệp 5 MB | 20 giây | Có thanh tiến độ, cho phép tiếp tục khi gián đoạn |
| Thao tác duyệt, từ chối, yêu cầu bổ sung (có ký số) | Xác thực pháp lý | 3 giây sau khi nhận giá trị chữ ký | 5 giây | Thời gian người ký thao tác với thiết bị ký không tính vào chỉ tiêu |
| Thanh toán — tạo yêu cầu và chuyển sang cổng | Thanh toán | 2 giây | 4 giây | Phụ thuộc Cổng thanh toán Dịch vụ công quốc gia, hiện đo được 410 ms |
| Báo cáo tổng hợp (có sẵn trong kho phân tích) | Báo cáo và thống kê | 3 giây | 6 giây | Chạy trên ClickHouse, không chạy trên cơ sở dữ liệu nghiệp vụ |
| Báo cáo tổng hợp theo khoảng thời gian tuỳ chọn, phạm vi toàn thành phố | Báo cáo và thống kê | 10 giây | 20 giây | Vượt mức này thì chuyển sang chế độ tác vụ: thông báo khi xong |
| Kết xuất tệp trên 500 bản ghi | Báo cáo, Hồ sơ giao dịch | Không có chỉ tiêu phản hồi tức thời | — | Luôn là tác vụ bất đồng bộ, có thông báo khi tệp sẵn sàng. Lý do: còn chờ lãnh đạo phê duyệt |
| Tra cứu giá đất theo vùng giá trị | Tra giá đất | 1 giây | 2 giây | 486 vùng giá trị, dữ liệu ít thay đổi, nên đặt bộ nhớ đệm |

`[CẦN CHỐT]` Toàn bộ các mức trên là đề xuất của đơn vị tư vấn, cần tỉnh xác nhận thành chỉ tiêu nghiệm thu. Ai trả lời: Sở Nông nghiệp và Môi trường, tham vấn Văn phòng Đăng ký đất đai về mức chấp nhận được với cán bộ xử lý hồ sơ hằng ngày. Cần chốt trước khi nghiệm thu giai đoạn đầu, vì chỉ tiêu quyết định việc có phải đầu tư thêm bộ nhớ đệm, chỉ mục và kho phân tích riêng hay không.

Nguyên tắc thiết kế kèm theo, bắt buộc để đạt được các mức trên:
- Mọi lời gọi tới 8 đầu nối đều **bất đồng bộ**, không nằm trong đường phản hồi của một yêu cầu HTTP của người dùng. Đặc biệt với `tax` (hiện 1.840 ms) và `treasury` (620 ms).
- Mọi truy vấn danh sách đều có phân trang bắt buộc, không có endpoint trả về toàn bộ bản ghi.
- Báo cáo và thống kê đọc từ ClickHouse, không đọc từ PostgreSQL nghiệp vụ.
- Lớp bản đồ dùng ô ảnh dựng trước cho ranh giới hành chính và lớp quy hoạch (ít thay đổi); lớp tin rao bán dựng theo yêu cầu nhưng có bộ nhớ đệm ngắn.
- Danh mục ít thay đổi (103 phường xã, 28 chi nhánh, 486 vùng giá trị, bảng giá đất, hệ số K, biểu mẫu) đặt trong Redis với cơ chế vô hiệu hoá theo phiên bản.

## 10.2. Quy mô và dung lượng

Hai tham số biết chắc: **103 đơn vị hành chính cấp xã (31 phường, 72 xã)** và **28 chi nhánh Văn phòng Đăng ký đất đai (khu vực I–XXVIII)**. Mọi con số khác chưa có.

`[CẦN CHỐT]` Tỉnh cần cung cấp các tham số sau. Ai trả lời: Văn phòng Đăng ký đất đai TP Cần Thơ (các tham số về thửa đất và hồ sơ), Sở Nông nghiệp và Môi trường (các tham số về người dùng).

| Ký hiệu | Tham số | Nguồn |
|---|---|---|
| `P` | Tổng số thửa đất đã số hoá trên địa bàn 103 phường, xã | Văn phòng Đăng ký đất đai |
| `P_geom` | Số thửa đã có hình học (phục vụ lớp bản đồ) | Văn phòng Đăng ký đất đai. Màn hình Báo cáo hiện thể hiện tỷ lệ số hoá thửa đất là 55,09%, nhưng chưa biết mẫu số |
| `C_year` | Số hồ sơ giao dịch mỗi năm dự kiến xử lý qua sàn, **tính gộp cả năm hình thức giao dịch** | Văn phòng Đăng ký đất đai, theo số liệu các năm trước |
| `C_year_transfer` | Số hồ sơ **chuyển nhượng** mỗi năm | Văn phòng Đăng ký đất đai |
| `C_year_mortgage` | Số hồ sơ **thế chấp** mỗi năm | Văn phòng Đăng ký đất đai |
| `C_year_gift` | Số hồ sơ **tặng cho** mỗi năm | Văn phòng Đăng ký đất đai |
| `C_year_inherit` | Số hồ sơ **thừa kế** mỗi năm | Văn phòng Đăng ký đất đai |
| `C_year_lease` | Số hồ sơ **cho thuê** mỗi năm | Văn phòng Đăng ký đất đai |
| `C_peak_day` | Số hồ sơ nộp trong ngày cao điểm, gộp cả năm hình thức | Văn phòng Đăng ký đất đai |
| `U_citizen` | Số công dân có tài khoản dự kiến sau 12 tháng | Sở Nông nghiệp và Môi trường |
| `U_officer` | Số cán bộ nội bộ (hiện thiết kế có 47 tài khoản cán bộ) | Sở Nông nghiệp và Môi trường |
| `CCU` | Số người dùng đồng thời giờ cao điểm | Chưa có cơ sở suy ra; cần ước lượng từ cổng dịch vụ công hiện có của thành phố |
| `D_year` | Số giấy tờ tải lên mỗi hồ sơ và kích thước trung bình mỗi tệp | Văn phòng Đăng ký đất đai |

Lưu ý quan trọng khi lấy số: **giai đoạn 1 xử lý cả năm hình thức giao dịch** (chuyển nhượng, thế chấp, tặng cho, thừa kế, cho thuê), không chỉ chuyển nhượng. Số hồ sơ mỗi năm vì vậy lớn hơn hẳn so với phương án chỉ làm chuyển nhượng, và năm hình thức không giống nhau về khối lượng cũng không giống nhau về dung lượng mỗi hồ sơ:

| Hình thức | Khác biệt ảnh hưởng tới dung lượng |
|---|---|
| Chuyển nhượng | Hồ sơ đầy đủ nhất: có đặt cọc, có công bố tin rao bán, có nghĩa vụ tài chính của cả hai bên |
| Thế chấp | Không có bước đặt cọc, không có bước công bố tin rao bán, nên ít bản ghi lịch sử và ít chứng từ hơn. Nhưng số lượng thường cao, vì một thửa đất có thể thế chấp và giải chấp nhiều lần |
| Tặng cho | Gần với chuyển nhượng về thành phần hồ sơ, khác về nghĩa vụ tài chính |
| Thừa kế | Bảng bên tham gia có **nhiều người nhận**, nên `S_case` lớn hơn các hình thức khác đáng kể, và số giấy tờ kèm theo nhiều hơn |
| Cho thuê | Không có đặt cọc, không có công bố tin rao bán, nhưng có **mô hình thời hạn hợp đồng**, nên phát sinh bản ghi theo kỳ trong suốt thời hạn thuê chứ không kết thúc khi hồ sơ hoàn tất |

Vì vậy công thức dung lượng hồ sơ phải tính theo từng hình thức rồi cộng lại, không nhân một con số trung bình với `C_year`. Nếu tỉnh chỉ cung cấp được một con số gộp thì dùng `C_year` với một giá trị `S_case` trung bình, và ghi rõ rằng đó là ước lượng thô. **Tài liệu này không đặt tỷ lệ phân bổ giữa năm hình thức**, vì mọi tỷ lệ lúc này đều là số bịa; tỷ lệ là số tỉnh phải cung cấp.

### Công thức tính dung lượng

Ký hiệu dùng trong công thức: `S_x` là dung lượng một bản ghi loại `x`; `R` là hệ số dự phòng của cơ sở dữ liệu gồm chỉ mục, nhật ký ghi trước (WAL), và khoảng trống (đề xuất `R = 2,5`); `N` là số bản sao lưu giữ lại.

**1. Dữ liệu thửa đất (PostgreSQL + PostGIS)**

```
Dung lượng thuộc tính thửa đất = P × S_parcel × R
Dung lượng hình học thửa đất   = P_geom × S_geom × R
```

`S_parcel`: bản ghi thuộc tính thửa đất kèm Giấy chứng nhận và chủ sử dụng, đề xuất ước 2 KB.
`S_geom`: hình học một thửa dạng đa giác, đề xuất ước 1,5 KB (thửa đất đô thị ít đỉnh; thửa nông nghiệp có thể nhiều hơn).

**2. Hồ sơ giao dịch (PostgreSQL)**

```
Dung lượng hồ sơ mỗi năm = tổng theo từng hình thức f trong {transfer, mortgage, gift, inherit, lease} của
                           C_year_f × (S_case_f + S_case_history_f + S_case_docs_meta_f) × R

Nếu chỉ có số gộp:
Dung lượng hồ sơ mỗi năm = C_year × (S_case + S_case_history + S_case_docs_meta) × R
                           (ước lượng thô, dùng giá trị trung bình của cả năm hình thức)

Dung lượng tích luỹ      = Dung lượng hồ sơ mỗi năm × Số năm lưu trữ
```

`S_case`: bản ghi hồ sơ, các bên giao dịch, giá, nghĩa vụ tài chính, đề xuất ước 8 KB cho chuyển nhượng. Với **thừa kế** phải tăng theo số người nhận; với **thế chấp** và **cho thuê** thấp hơn vì không có đặt cọc.
`S_case_history`: nhật ký các bước, việc cần làm, thông báo, đề xuất ước 10 KB cho chuyển nhượng. Thế chấp và cho thuê bỏ bước đặt cọc và bước công bố tin rao bán nên thấp hơn.
`S_case_docs_meta`: siêu dữ liệu giấy tờ và chữ ký số, đề xuất ước 5 KB. Danh mục giấy tờ khác nhau theo từng hình thức, xem [nghiệp vụ](01-nghiep-vu.md).
`S_case_lease_term`: bản ghi theo kỳ của hợp đồng thuê trong suốt thời hạn (nhắc hạn, gia hạn, kết thúc). Khoản này **không có** ở bốn hình thức còn lại, và là khoản dung lượng tăng theo thời gian chứ không kết thúc khi hồ sơ hoàn tất. `[CẦN CHỐT]` thời hạn thuê phổ biến và số bản ghi theo kỳ của một hợp đồng thuê. Ai trả lời: Văn phòng Đăng ký đất đai thành phố.

Số năm lưu trữ là `[CẦN CHỐT]`, xem mục 10.5.

**3. Tệp giấy tờ (hệ thống lưu trữ đối tượng)**

```
Dung lượng tệp mỗi năm = C_year × Số tệp mỗi hồ sơ × Kích thước trung bình mỗi tệp
Dung lượng thực tế     = Dung lượng tệp mỗi năm × Hệ số nhân bản của hệ thống lưu trữ
```

Đây thường là khoản chiếm dung lượng lớn nhất. Lưu ý giảm nhẹ: giấy tờ nhân thân hai bên **không** phải nộp (lấy từ VNeID), nên số tệp mỗi hồ sơ thấp hơn thủ tục giấy. Giấy tờ bắt buộc nộp hiện chỉ có văn bản uỷ quyền (khi có uỷ quyền).

**4. Nhật ký kiểm toán (PostgreSQL, sau đó chuyển sang lưu trữ nguội)**

```
Số sự kiện mỗi năm      = Số sự kiện mỗi ngày × 365
Dung lượng nhật ký      = Số sự kiện mỗi năm × S_audit × R × Số năm lưu trực tuyến
```

`S_audit`: đề xuất ước 1 KB mỗi bản ghi. Số sự kiện mỗi ngày quan sát được trong thiết kế: 2.418 sự kiện trong một ngày ở quy mô hiện tại của bản mẫu.

**5. Dữ liệu phân tích (ClickHouse)**

```
Dung lượng ClickHouse = (Số bản ghi sự kiện nghiệp vụ mỗi năm × S_event × Số năm) / Hệ số nén
```

Hệ số nén của ClickHouse với dữ liệu dạng cột thường cao; đề xuất dùng hệ số nén 5 để ước lượng ban đầu, đo lại sau khi có dữ liệu thật.

**6. Nhật ký gọi API đối tác (`integration_call_log`)**

```
Dung lượng = Số lời gọi mỗi ngày × S_call_log × Số ngày lưu
```

Số lời gọi quan sát được trong thiết kế: 184.206 lời gọi trong 24 giờ. `S_call_log` đề xuất ước 0,5 KB (chỉ siêu dữ liệu, không ghi thân thông điệp theo quy tắc ở [bảo mật](09-bao-mat.md)).

**7. Sao lưu**

```
Dung lượng sao lưu = (Tổng dung lượng dữ liệu nóng) × N + Dung lượng nhật ký ghi trước giữa hai lần sao lưu
```

### Ví dụ minh hoạ

**Đây là ví dụ để minh hoạ cách dùng công thức, không phải số liệu của TP Cần Thơ.** Mọi tham số dưới đây là số giả định, đặt ra chỉ để kiểm tra công thức chạy ra kết quả hợp lý. Không dùng ví dụ này để lập dự toán.

Giả định (số giả): `P = 1.000.000` thửa; `P_geom = 550.000` thửa; `C_year = 30.000` hồ sơ mỗi năm gộp cả năm hình thức, dùng một giá trị trung bình để minh hoạ; 2 tệp mỗi hồ sơ, mỗi tệp 2 MB; 10.000 sự kiện nhật ký mỗi ngày; lưu hồ sơ 20 năm; lưu nhật ký trực tuyến 2 năm; `R = 2,5`.

| Khoản | Cách tính | Kết quả (số giả) |
|---|---|---|
| Thuộc tính thửa đất | 1.000.000 × 2 KB × 2,5 | 5 GB |
| Hình học thửa đất | 550.000 × 1,5 KB × 2,5 | 2,1 GB |
| Hồ sơ mỗi năm | 30.000 × 23 KB × 2,5 | 1,7 GB |
| Hồ sơ tích luỹ 20 năm | 1,7 GB × 20 | 34 GB |
| Tệp giấy tờ mỗi năm | 30.000 × 2 × 2 MB | 120 GB |
| Tệp giấy tờ 20 năm | 120 GB × 20 | 2,4 TB |
| Nhật ký kiểm toán 2 năm trực tuyến | 10.000 × 365 × 1 KB × 2,5 × 2 | 18 GB |

Nhận xét rút ra từ ví dụ (vẫn đúng dù thay số thật): **tệp giấy tờ chiếm phần lớn dung lượng**, còn dữ liệu quan hệ nhỏ. Hệ quả thiết kế: tệp phải lưu ở hệ thống lưu trữ đối tượng với chính sách phân tầng (tệp của hồ sơ đã hoàn tất chuyển sang tầng lưu trữ rẻ hơn), không lưu trong cơ sở dữ liệu. Phần dữ liệu quan hệ nhỏ đủ để nằm trọn trong bộ nhớ của máy chủ cơ sở dữ liệu, nên hiệu năng truy vấn phụ thuộc chỉ mục và truy vấn hơn là phụ thuộc phần cứng.

`[CẦN CHỐT]` Tỉnh cung cấp các tham số ở bảng đầu mục này để lập dự toán hạ tầng thật, trong đó phải có số hồ sơ mỗi năm **tách theo từng hình thức giao dịch**, không chỉ một con số gộp. Ai trả lời: Văn phòng Đăng ký đất đai TP Cần Thơ và Sở Nông nghiệp và Môi trường. Cho đến khi có số thật, mọi dự toán hạ tầng chỉ là ước lượng và không dùng để đấu thầu thiết bị.

### Hạ tầng mạng sổ cái Hyperledger Besu

Phần hạ tầng này tách riêng vì nó **không nằm trong cụm Kubernetes của sàn** và không do một đơn vị duy nhất vận hành: theo `ADR-005` ở [kiến trúc](02-kien-truc.md), mạng sổ cái gồm 4 validator do bốn cơ quan khác nhau vận hành cộng 1 boot node do đơn vị vận hành sàn giữ.

Cấu hình dưới đây là **số của bản chốt của chủ đầu tư**, không phải đề xuất của tài liệu này:

| Khoản | Số theo bản chốt |
|---|---|
| Số máy ảo | 4 validator + 1 boot node, tức 4–5 máy ảo |
| Cấu hình mỗi validator | 4 vCPU, 16 GB RAM, 500 GB SSD, Ubuntu 22.04 LTS, Besu v24.x |
| Chi phí mỗi node nếu dùng hạ tầng cho thuê | khoảng 100–200 USD/tháng |
| **Tổng chi phí hạ tầng sổ cái** | khoảng **500–1.000 USD/tháng, chưa tính nhân sự** |

Ba điều phải nói rõ khi lập dự toán:

1. Con số 500–1.000 USD/tháng là **chi phí hạ tầng**, không bao gồm nhân sự vận hành. Mỗi cơ quan vận hành validator cần đội kỹ thuật hoặc hợp đồng thuê ngoài; đó là khoản chi phí thường xuyên riêng.
2. Khoản này **cộng thêm** vào dự toán hạ tầng của sàn, không thay thế khoản nào. Phần hạ tầng của sàn ở giai đoạn này còn tăng thêm so với phương án monolith vì kiến trúc microservices có chín service, hai thực thể API Gateway, cụm Kafka, Data Lake, cùng Elasticsearch và Keycloak mà bản Technical Design đưa vào stack (xem [kiến trúc](02-kien-truc.md) mục 6.1).
3. Dung lượng 500 GB SSD mỗi node là dung lượng bản chốt nêu, **chưa được kiểm chứng bằng số liệu tải thật**. Mức tăng dữ liệu của một node Besu phụ thuộc số giao dịch mỗi ngày; chính sách ghi mốc theo lô 10 phút cộng ghi mốc tức thời ở `ADR-005` quyết định số đó. `[CẦN CHỐT]` số sự kiện cần ghi mốc mỗi ngày ở quy mô vận hành thật, để kiểm lại dung lượng node và thời điểm phải mở rộng ổ đĩa. Ai trả lời: Văn phòng Đăng ký đất đai TP Cần Thơ cung cấp số hồ sơ mỗi năm; từ đó tính được số sự kiện.

`[CẦN CHỐT]` Bốn cơ quan vận hành validator dùng hạ tầng cho thuê hay máy ảo trong trung tâm dữ liệu của thành phố, và cơ quan nào chịu khoản chi phí đó. Đây là câu hỏi dự toán và hành chính, không phải kỹ thuật. Ai trả lời: chủ đầu tư, UBND thành phố Cần Thơ.

## 10.3. Tính sẵn sàng

### Mục tiêu

| Thành phần | SLA đề xuất | Thời gian không khả dụng cho phép mỗi tháng |
|---|---|---|
| Cổng công dân (tra cứu, bản đồ) | 99,5% | khoảng 3 giờ 40 phút |
| Cổng công dân (nộp hồ sơ, thanh toán) | 99,5% trong giờ hành chính | khoảng 3 giờ 40 phút |
| Cổng quản trị | 99,9% trong giờ hành chính | khoảng 43 phút |
| Đồng bộ với 8 đầu nối | Không đặt SLA cho đầu nối (phụ thuộc đối tác); đặt SLA cho việc **không mất dữ liệu đồng bộ**: mọi thay đổi phải được đồng bộ trong chu kỳ tiếp theo | — |

`[CẦN CHỐT]` Mức SLA chính thức và cách đo (có loại trừ thời gian bảo trì theo kế hoạch không; có loại trừ sự cố của đối tác và của hạ tầng mạng thành phố không). Ai trả lời: Sở Nông nghiệp và Môi trường. Khác biệt giữa 99,5% và 99,9% là khác biệt lớn về chi phí hạ tầng (dự phòng nóng so với dự phòng nguội), nên phải chốt trước khi thiết kế hạ tầng chi tiết.

### Điểm quan trọng về thời hạn hành chính

**Thời hạn xử lý hồ sơ tính theo ngày làm việc, nên một lần không khả dụng ngắn không làm vi phạm thời hạn hành chính.** Cụ thể: thời hạn tiếp nhận hồ sơ là 1 ngày làm việc, xác thực pháp lý 3 ngày làm việc, công bố 1 ngày làm việc, đăng bộ 10 ngày làm việc. Hệ thống không khả dụng 2 giờ trong một ngày làm việc không làm hồ sơ quá hạn, vì thời hạn vẫn còn phần còn lại của ngày.

Hệ quả cho việc chọn mức SLA: không cần theo đuổi 99,99% cho cổng quản trị. Điều quan trọng hơn mức SLA là hai việc sau:

1. **Không mất dữ liệu đang nhập.** Cán bộ đang xác thực một hồ sơ, hệ thống mất kết nối, thì phần đã nhập và ghi chú phải còn sau khi khôi phục. Giải pháp: lưu nháp tự động ở phía máy khách và phía máy chủ.
2. **Đồng hồ thời hạn phải xử lý đúng khi hệ thống không khả dụng.** Nếu hệ thống không khả dụng cả ngày làm việc, các hồ sơ đến hạn trong ngày đó không được tự chuyển sang trạng thái quá hạn. Phải có cơ chế: quản trị hệ thống khai báo một khoảng thời gian là **thời gian không khả dụng của hệ thống**, và cơ chế tính thời hạn loại khoảng đó ra. Việc khai báo này ghi nhật ký kiểm toán và phải có người phê duyệt. Cách tính thời hạn chi tiết xem [nghiệp vụ](01-nghiep-vu.md).

`[CẦN CHỐT]` Cơ chế loại trừ thời gian không khả dụng khỏi đồng hồ thời hạn có được phép về mặt hành chính không, hay thời hạn vẫn đếm bình thường và cơ quan tự chịu? Ai trả lời: Sở Nông nghiệp và Môi trường, bộ phận pháp chế. Đây là quyết định hành chính, không phải quyết định kỹ thuật.

### Kiến trúc dự phòng

| Thành phần | Dự phòng đề xuất |
|---|---|
| Dịch vụ ứng dụng | Tối thiểu 2 bản chạy đồng thời trên 2 nút khác nhau, cân bằng tải, tự khởi động lại khi lỗi. Chạy trên Kubernetes với triển khai không gián đoạn (rolling update) |
| PostgreSQL | Một bản chính và tối thiểu một bản dự phòng đồng bộ (streaming replication), có cơ chế chuyển đổi khi lỗi. Bản dự phòng đặt ở khu vực hạ tầng khác với bản chính |
| ClickHouse | Dữ liệu phân tích dựng lại được từ PostgreSQL, nên mức dự phòng thấp hơn. Mất ClickHouse làm mất báo cáo tạm thời, không mất dữ liệu nghiệp vụ |
| Redis | Dữ liệu trong Redis là bộ nhớ đệm, dựng lại được. Không lưu dữ liệu duy nhất ở Redis. Mất Redis làm hệ thống chậm, không làm sai |
| RabbitMQ | Hàng đợi bền (durable), thông điệp bền, có bản sao. Theo bản Technical Design, RabbitMQ mang tác vụ nền và gửi thông báo (xem [kiến trúc](02-kien-truc.md) `ADR-006`). Mất thông điệp đồng bộ hay thông báo là mất việc phải làm, nên đây là thành phần cần dự phòng thật |
| Hệ thống lưu trữ đối tượng | Nhân bản tối thiểu 3 bản. Tệp giấy tờ của hồ sơ không dựng lại được |
| Dịch vụ bản đồ | Ô ảnh dựng trước lưu ở lưu trữ đối tượng, phục vụ qua mạng phân phối nội dung hoặc bộ nhớ đệm. Mất dịch vụ dựng ô ảnh không làm mất bản đồ đã dựng |
| Kafka và Debezium | Cụm nhiều node, thông điệp bền, có bản sao. Theo bản Technical Design, Kafka mang cả sự kiện nghiệp vụ giữa các service (gồm sự kiện dẫn tới ghi mốc sổ cái) lẫn CDC (xem [kiến trúc](02-kien-truc.md) `ADR-006`). Mất Kafka làm chậm việc đồng bộ giữa các service, ghi mốc sổ cái và đường nạp phân tích, nhưng không làm mất dữ liệu nghiệp vụ: sự kiện nằm chờ trong `outbox_event` của từng service và nguồn sự thật vẫn ở PostgreSQL. Khi Kafka trở lại, outbox phát tiếp và Debezium đọc tiếp từ vị trí đã ghi nhận trong WAL |
| Data Lake | Dữ liệu trong Data Lake dựng lại được từ PostgreSQL bằng cách chạy lại CDC toàn bộ. Mức dự phòng thấp hơn PostgreSQL |
| Elasticsearch 8 | Theo bản Technical Design, dùng làm chỉ mục tìm kiếm (xem [kiến trúc](02-kien-truc.md) `ADR-016`). Đề xuất: cụm tối thiểu 3 node để chịu mất 1 node. Chỉ mục dựng lại được từ PostgreSQL, nên mất Elasticsearch làm mất chức năng tìm kiếm tạm thời, không mất dữ liệu nghiệp vụ |
| Keycloak | Theo bản Technical Design, Keycloak tự host là nơi đăng nhập của cán bộ và nơi môi giới đăng nhập VNeID của công dân (xem [kiến trúc](02-kien-truc.md) `ADR-015`). Mất Keycloak là không ai đăng nhập mới được, nên đề xuất tối thiểu 2 bản chạy đồng thời và cơ sở dữ liệu của Keycloak có cùng mức dự phòng với PostgreSQL nghiệp vụ |
| Mạng sổ cái Besu | **4 validator, đồng thuận IBFT 2.0: cần ít nhất 3 node online để đạt đồng thuận, tức chịu lỗi 1 node.** Mất 2 node là mạng dừng ghi. Boot node không tham gia đồng thuận nên mất boot node không làm dừng ghi, chỉ làm node mới không tìm được mạng |
| Local Hash Store | Nằm trong PostgreSQL nên theo mức dự phòng của PostgreSQL. Từ Phase 2b là sổ cái dự phòng, vẫn phải ghi và vẫn phải sao lưu |


**Chỉ tiêu sẵn sàng của mạng sổ cái, bắt buộc từ Phase 2a.**

| Chỉ tiêu | Mức | Căn cứ |
|---|---|---|
| Số validator tối thiểu online | 3 trên 4 | IBFT 2.0 với 4 validator, theo bản chốt (`ADR-005`) |
| Số node được phép mất mà mạng vẫn ghi được | 1 | Hệ quả trực tiếp của mức trên |
| Hành vi khi mất từ 2 validator | Mạng dừng ghi. Hành động nghiệp vụ **không** bị chặn: bản ghi ghi mốc ở trạng thái `pending` trong hàng đợi, màn hình Tích hợp hệ thống báo tồn, và Local Hash Store vẫn ghi | `ADR-005`, chính sách ghi mốc |
| Thời gian tối đa được phép để một validator ngoại tuyến theo kế hoạch | `[CẦN CHỐT]` — phải nằm trong quy chế vận hành chung giữa bốn cơ quan. Ai trả lời: chủ đầu tư, trong quy chế vận hành mạng sổ cái | — |
| Cửa sổ nâng cấp phiên bản Besu | `[CẦN CHỐT]` — nâng cấp phải lần lượt từng node, không đồng thời, để luôn còn 3 node online. Ai trả lời: chủ đầu tư, trong quy chế vận hành | — |

Hai nghĩa vụ vận hành node phải có người chịu trách nhiệm trước khi lên Phase 2a, theo rủi ro bản chốt đã nêu: **quản lý khoá của validator** (khoá riêng của node, quy trình lưu và quay vòng, xử lý khi mất khoá) và **nâng cấp cùng giám sát từng node**. Không có hai việc này thì mạng bốn validator là bốn điểm lỗi không ai theo dõi, chứ không phải một hệ thống có dự phòng.

### RPO và RTO

| Nhóm dữ liệu | RPO đề xuất (mất dữ liệu tối đa) | RTO đề xuất (thời gian khôi phục) |
|---|---|---|
| Hồ sơ giao dịch, quyết định, nhật ký kiểm toán | 0 (không mất) — đạt bằng bản dự phòng đồng bộ và nhật ký ghi trước | 1 giờ |
| Tệp giấy tờ | 0 — đạt bằng nhân bản lưu trữ đối tượng | 2 giờ |
| Khoản thu, tiền cọc | 0 — và luôn có thể dựng lại bằng đối soát với Kho bạc, vì tiền không nằm ở sàn | 1 giờ |
| Dữ liệu thửa đất đồng bộ từ iLIS | 24 giờ — dựng lại được bằng chạy lại `ilis_full` | 4 giờ (bằng thời gian chạy lại đồng bộ) |
| Dữ liệu phân tích ClickHouse | 24 giờ — dựng lại được từ PostgreSQL | 8 giờ |
| Bộ nhớ đệm Redis | Không áp dụng | Ngay (tự dựng lại) |
| Sổ cái: bản ghi ghi mốc | 0 (không mất) — `blockchain_anchor` và `audit_log` nằm trong PostgreSQL, ghi mốc là bất đồng bộ nên bản ghi chờ không mất khi mạng sổ cái gián đoạn | Bằng thời gian khôi phục của mạng sổ cái; hàng đợi ghi mốc chạy tiếp sau khi mạng trở lại |
| Dữ liệu trên mạng Besu | Không áp dụng theo nghĩa thông thường: dữ liệu nằm trên 4 node độc lập, và mỗi mốc đều dựng lại được từ `audit_log` nếu cần ghi lại | `[CẦN CHỐT]` thời gian khôi phục một validator, theo quy chế vận hành giữa bốn cơ quan. Ai trả lời: chủ đầu tư |
| Kafka và Data Lake | 24 giờ — dựng lại được bằng chạy lại CDC từ PostgreSQL; sự kiện nghiệp vụ chưa phát vẫn nằm trong `outbox_event` | 8 giờ |
| Chỉ mục Elasticsearch | Không áp dụng — dựng lại được từ PostgreSQL | `[CẦN CHỐT]` theo thời gian dựng lại chỉ mục đo được trên dữ liệu thật |
| Tài khoản cán bộ trong Keycloak | 0 (không mất) — cơ sở dữ liệu của Keycloak sao lưu cùng mức PostgreSQL nghiệp vụ | 1 giờ, vì không đăng nhập được là không xử lý được hồ sơ |

`[CẦN CHỐT]` RPO và RTO chính thức. Ai trả lời: Sở Nông nghiệp và Môi trường. Lưu ý điểm thuận lợi: tiền không nằm ở sàn (giữ tại Kho bạc) và dữ liệu địa chính gốc nằm ở iLIS, nên thiệt hại dữ liệu khi có sự cố thấp hơn một hệ thống tự giữ cả hai.

### Cửa sổ bảo trì

Đề xuất: bảo trì theo kế hoạch trong khoảng 22:00–02:00, ngoài ngày làm việc. Tránh khung 02:00 (trùng `ilis_full`), 06:00 và 18:00 (trùng đối soát Kho bạc), 22:00 thứ Sáu (trùng đồng bộ lớp quy hoạch).

Thông báo trước: tối thiểu 48 giờ với bảo trì theo kế hoạch, hiển thị trên cổng công dân và gửi qua kênh thông báo đã đăng ký. Trong thời gian bảo trì, cổng công dân hiển thị trang thông báo nêu rõ thời điểm dự kiến hoạt động lại, không hiển thị lỗi kỹ thuật.

`[CẦN CHỐT]` Cửa sổ bảo trì được phép và yêu cầu thông báo trước bao lâu. Ai trả lời: Sở Nông nghiệp và Môi trường.

## 10.4. Sao lưu và phục hồi

| Đối tượng sao lưu | Phương thức | Tần suất | Lưu ở đâu | Giữ lại |
|---|---|---|---|---|
| PostgreSQL (nghiệp vụ, nhật ký kiểm toán) | Sao lưu đầy đủ + nhật ký ghi trước liên tục, cho phép khôi phục về một thời điểm bất kỳ (point-in-time recovery) | Đầy đủ: hằng ngày. Nhật ký ghi trước: liên tục | Hai nơi: hạ tầng chính và một nơi tách biệt về địa lý | `[CẦN CHỐT]` đề xuất: bản ngày giữ 30 ngày, bản tuần giữ 12 tuần, bản tháng giữ 24 tháng |
| Tệp giấy tờ (lưu trữ đối tượng) | Nhân bản và bật chế độ lưu phiên bản; thêm bản sao sang nơi tách biệt | Liên tục (nhân bản) + đồng bộ sang nơi dự phòng hằng ngày | Hai nơi | Theo thời hạn lưu trữ hồ sơ, xem mục 10.5 |
| ClickHouse | Sao lưu đầy đủ | Hằng tuần | Một nơi | 4 tuần. Dữ liệu dựng lại được nên không cần giữ lâu |
| Cơ sở dữ liệu của Keycloak (tài khoản cán bộ, cấu hình realm đang chạy) | Như PostgreSQL nghiệp vụ; cấu hình realm còn lưu dạng mã trong `infra/keycloak/` | Như PostgreSQL nghiệp vụ | Hai nơi | Như PostgreSQL nghiệp vụ |
| Cấu hình hệ thống (thời hạn, ngưỡng, quy tắc, danh mục, bảng giá đất, biểu mẫu) | Sao lưu cùng PostgreSQL, và lưu lịch sử thay đổi trong hệ thống | Cùng PostgreSQL | Cùng PostgreSQL | Cùng PostgreSQL |
| Cấu hình hạ tầng (Helm chart, ArgoCD, realm Keycloak dạng mã) | Lưu trong kho mã nguồn (`infra/`), tái lập được từ mã | Theo mỗi lần thay đổi | Kho mã nguồn | Toàn bộ lịch sử |
| Khoá mã hoá và khoá kết nối đối tác | Sao lưu riêng, theo quy trình của hệ thống quản lý khoá; **không** sao lưu cùng cơ sở dữ liệu | `[CẦN CHỐT]` theo quy trình quản lý khoá | Nơi lưu riêng, có kiểm soát truy cập nghiêm hơn dữ liệu | Theo quy trình quản lý khoá |
| Dữ liệu sổ cái | Sổ cái tự có cơ chế bản sao giữa các nút; thêm sao lưu nguội của trạng thái sổ cái | Hằng tuần | Hai nơi | 24 tháng |

Yêu cầu bắt buộc với sao lưu:
- Bản sao lưu được **mã hoá** khi lưu và khi truyền. Khoá giải mã bản sao lưu không lưu cùng bản sao lưu.
- Bản sao lưu ở nơi tách biệt phải **không ghi được từ hệ thống chính** (chống trường hợp mã độc mã hoá dữ liệu rồi mã hoá luôn cả bản sao lưu).
- Bản sao lưu chứa dữ liệu cá nhân, nên áp dụng cùng quy tắc kiểm soát truy cập như dữ liệu sản xuất. Không chuyển bản sao lưu xuống môi trường thử nghiệm mà chưa khử nhận dạng, xem [tích hợp](05-tich-hop.md) mục 5.14.

### Kiểm thử phục hồi định kỳ

Sao lưu chưa từng phục hồi thử thì coi như chưa có sao lưu. Chu kỳ kiểm thử đề xuất:

| Loại kiểm thử | Chu kỳ | Nội dung | Tiêu chí đạt |
|---|---|---|---|
| Phục hồi một bảng, một bản ghi | Hằng tháng | Lấy một bản sao lưu bất kỳ, phục hồi vào môi trường riêng, đối chiếu một số bản ghi | Dữ liệu khớp |
| Phục hồi toàn bộ cơ sở dữ liệu về một thời điểm | Hằng quý | Phục hồi điểm thời gian, kiểm tra tính toàn vẹn gồm chuỗi băm nhật ký kiểm toán | Khôi phục xong trong RTO đã cam kết, chuỗi băm nguyên vẹn |
| Diễn tập mất toàn bộ hạ tầng chính | Hằng năm | Dựng lại hệ thống từ sao lưu và từ mã cấu hình, ở hạ tầng dự phòng | Hệ thống hoạt động, đo được RTO và RPO thực tế |
| Phục hồi tệp giấy tờ | Hằng quý | Lấy mẫu tệp từ bản sao ở nơi dự phòng, kiểm tra băm | Băm khớp |

Mỗi lần kiểm thử lập biên bản ghi: thời điểm, người thực hiện, RTO đo được, RPO đo được, vấn đề phát hiện. Biên bản này là tài liệu phục vụ kiểm định an toàn thông tin, xem [bảo mật](09-bao-mat.md) mục 9.7.

## 10.5. Lưu trữ và huỷ dữ liệu

### Hồ sơ đã nộp là tài liệu lưu trữ nhà nước

Hồ sơ giao dịch đã nộp thuộc diện cơ quan có nghĩa vụ lưu trữ theo quy định lưu trữ nhà nước. Hệ quả: **không xoá theo yêu cầu của công dân**, kể cả khi công dân rút lại sự đồng ý. Cơ chế xử lý quyền yêu cầu xoá xem [bảo mật](09-bao-mat.md) mục 9.4.

`[CẦN CHỐT]` Thời hạn lưu trữ cụ thể của từng loại tài liệu trong hệ thống, theo **danh mục thời hạn bảo quản tài liệu của Sở**. Cần ít nhất: hồ sơ giao dịch chuyển nhượng; văn bản ngăn chặn; văn bản từ chối hồ sơ và hồ sơ khiếu nại; chứng từ thu nghĩa vụ tài chính và chứng từ tiền cọc; nhật ký kiểm toán. Ai trả lời: Sở Nông nghiệp và Môi trường, bộ phận lưu trữ, căn cứ danh mục thời hạn bảo quản đã ban hành. Tài liệu này **không đưa con số đoán**, vì xoá sớm tài liệu lưu trữ nhà nước là vi phạm, còn giữ quá lâu dữ liệu cá nhân cũng là vi phạm.

Khi có thời hạn, hệ thống thực hiện:
- Mỗi loại tài liệu có một bản ghi trong danh mục `retention_policy`: loại tài liệu, thời hạn, mốc bắt đầu tính (ngày hoàn tất hồ sơ, ngày quyết định, hay ngày kết thúc năm), hành động khi hết hạn (`archive` chuyển sang lưu trữ, `review` chờ xét, `destroy` tiêu huỷ).
- Hết hạn **không tự huỷ**. Hệ thống đưa vào danh sách chờ xét, cán bộ lưu trữ xác nhận, và việc tiêu huỷ ghi nhật ký kiểm toán kèm người quyết định và biên bản. Lý do: cùng nguyên tắc với việc hết hiệu lực không tự gỡ ngăn chặn.
- Hồ sơ đang có khiếu nại, tranh chấp, hoặc đang được cơ quan chức năng yêu cầu thì **giữ lại** dù đã hết thời hạn (gắn cờ `legal_hold`).

### Dữ liệu nhật ký

| Loại | Thời hạn trực tuyến đề xuất | Sau đó |
|---|---|---|
| Nhật ký kiểm toán nghiệp vụ (quyết định, duyệt, từ chối, sửa dữ liệu pháp lý, tài chính) | 24 tháng | Chuyển sang lưu trữ nguội, giữ cùng thời hạn với hồ sơ liên quan |
| Nhật ký đăng nhập và truy cập | 12 tháng | Chuyển sang lưu trữ nguội, giữ thêm `[CẦN CHỐT]` |
| `integration_call_log` (siêu dữ liệu lời gọi API) | 90 ngày | Xoá. Dữ liệu tổng hợp (số lời gọi, tỷ lệ thành công, độ trễ theo ngày) giữ 24 tháng trong ClickHouse |
| Log ứng dụng, log hạ tầng | 30 ngày | Xoá |
| Dấu vết theo dõi và chỉ số kỹ thuật | 14 ngày chi tiết, 13 tháng dạng tổng hợp | Xoá phần chi tiết |
| Tệp kết xuất đã sinh | `[CẦN CHỐT]`, đề xuất 7 ngày | Xoá tự động |

`[CẦN CHỐT]` Thời hạn lưu nhật ký theo yêu cầu của cấp độ an toàn hệ thống thông tin đã phê duyệt. Ai trả lời: Sở Nông nghiệp và Môi trường, sau khi có quyết định phê duyệt cấp độ (xem [bảo mật](09-bao-mat.md) mục 9.7).

### Dữ liệu tra cứu ẩn danh

Dữ liệu phục vụ thống kê, báo cáo và phân tích thị trường **không chứa dữ liệu cá nhân**. Quy tắc:

- Dữ liệu đưa vào ClickHouse đã **khử nhận dạng**: không có họ tên, số định danh cá nhân, ngày sinh, địa chỉ chi tiết, số điện thoại. Giữ: mã hồ sơ (dạng mã nội bộ), phường xã, loại đất, diện tích, giá, loại giao dịch, thời điểm, kết quả.
- Không dùng số định danh cá nhân làm khoá trong kho phân tích. Nếu cần theo dõi hành vi của một chủ thể (ví dụ cảnh báo gom đất: một cá nhân nhận chuyển nhượng trên 5 thửa trong 12 tháng), dùng mã giả danh (pseudonym) sinh từ băm có muối, muối lưu riêng ở hệ thống quản lý khoá. Việc quy ngược mã giả danh về người cụ thể chỉ làm được trong hệ thống nghiệp vụ, có quyền, và ghi nhật ký.
- Dữ liệu công bố công khai (số liệu trên trang chủ, báo cáo công khai) chỉ ở mức tổng hợp. **Áp ngưỡng tối thiểu**: không công bố ô số liệu có dưới `[CẦN CHỐT: bao nhiêu?]` giao dịch, vì ở các xã ít giao dịch, một ô có 1–2 giao dịch có thể suy ra được là giao dịch của ai. Đề xuất: ngưỡng 5. Ai trả lời: Sở Nông nghiệp và Môi trường.
- Dữ liệu tra cứu của công dân (ai tra thửa nào) lưu tối đa 90 ngày, dạng không gắn với người, chỉ phục vụ thống kê lượt tra cứu.

## 10.6. Giám sát và vận hành

### Bộ công cụ giám sát theo bản chốt

Bộ công cụ dưới đây là **quyết định của chủ đầu tư** (bảng công nghệ trong tài liệu phân tích đã chốt, xem [kiến trúc](02-kien-truc.md) mục 8.1), không phải đề xuất của tài liệu này:

| Việc | Công cụ theo bản chốt | Phạm vi dùng trong hệ thống |
|---|---|---|
| Thu thập và lưu chỉ số | **Prometheus** | Chỉ số của chín service (sáu service .NET và ba service Go theo bản Technical Design), hai thực thể API Gateway, Keycloak, PostgreSQL, Redis, Elasticsearch, RabbitMQ, Kafka, ClickHouse, và node Besu qua bộ xuất chỉ số của Besu |
| Hiển thị và cảnh báo | **Grafana** | Bảng điều khiển theo nhóm chỉ số ở các mục dưới; mỗi cảnh báo phải có người nhận xác định |
| Thu thập nhật ký kỹ thuật | **Loki** hoặc **ELK** | Nhật ký ứng dụng và hạ tầng. **Tách hoàn toàn** khỏi `audit_log` nghiệp vụ: nhật ký kỹ thuật xoá được theo thời hạn lưu, nhật ký kiểm toán thì không |
| Truy vết phân tán | **Jaeger** hoặc **OpenTelemetry** | Bắt buộc có từ đầu vì kiến trúc microservices: một thao tác duyệt hồ sơ đi qua nhiều service qua gRPC và Kafka, không có truy vết thì không tìm được chặng chậm. Mã truy vết phải đi qua cả lời gọi gRPC lẫn tiêu đề thông điệp Kafka và RabbitMQ |

`[CẦN CHỐT]` Chọn Loki hay ELK, và chọn Jaeger hay OpenTelemetry. Bản chốt nêu hai lựa chọn mỗi bên và chưa chọn; [kiến trúc](02-kien-truc.md) mục 8.2 có đề xuất của tài liệu này kèm lý do. Ai trả lời: chủ đầu tư, tham vấn đơn vị quản trị hạ tầng.

Nguyên tắc kèm theo, bắt buộc: **mỗi yêu cầu của người dùng có một mã truy vết (trace id) đi xuyên mọi service và xuất hiện trong nhật ký kỹ thuật của từng chặng.** Không có mã này thì mỗi lần điều tra một thao tác chậm phải đọc nhật ký của chín service rời nhau.

### Chỉ số kỹ thuật

| Nhóm | Chỉ số | Ngưỡng cảnh báo đề xuất |
|---|---|---|
| Khả dụng | Tỷ lệ yêu cầu thành công từng dịch vụ | Dưới 99% trong 5 phút |
| Hiệu năng | Thời gian phản hồi p95, p99 theo endpoint | p95 vượt chỉ tiêu ở mục 10.1 trong 10 phút |
| Lỗi | Tỷ lệ lỗi HTTP 5xx | Trên 1% trong 5 phút |
| Cơ sở dữ liệu | Số kết nối đang dùng, độ trễ sao chép sang bản dự phòng, truy vấn chậm, tỷ lệ phình bảng | Độ trễ sao chép trên 30 giây; truy vấn trên 3 giây |
| Hàng đợi | Số thông điệp tồn đọng từng hàng đợi, tuổi thông điệp cũ nhất | Tồn đọng tăng liên tục 15 phút; tuổi thông điệp trên 30 phút |
| Ghi mốc sổ cái | Số bản ghi `anchor_status = pending`, tuổi bản ghi chờ lâu nhất, tách theo `blockchain_anchor.network` để biết bản ghi thuộc sổ cái nào (quan trọng trong giai đoạn ghi kép ở Phase 2a theo `ADR-005`) | `[CẦN CHỐT]`, xem [bảo mật](09-bao-mat.md) mục 9.6 |
| Đầu nối | Trạng thái từng đầu nối, độ trễ p95, tỷ lệ thành công, thời điểm đồng bộ cuối | Độ trễ p95 trên 1.000 ms; một `sync_job` theo lịch không chạy đúng giờ |
| Lưu trữ | Dung lượng đã dùng của cơ sở dữ liệu và lưu trữ đối tượng, tốc độ tăng | Trên 75% dung lượng cấp |
| Sao lưu | Lần sao lưu thành công gần nhất, lần kiểm thử phục hồi gần nhất | Không có sao lưu thành công trong 26 giờ |
| Chứng thư | Ngày hết hạn chứng thư TLS, chứng thư kết nối đối tác, chứng thư số của cán bộ | Còn dưới 30 ngày |
| Kafka | Độ trễ tiêu thụ (consumer lag) theo từng topic, trạng thái Debezium connector, độ trễ khe sao chép logic của PostgreSQL | Khe sao chép logic tồn đọng tăng liên tục 15 phút (khe tồn đọng làm PostgreSQL giữ WAL và đầy ổ đĩa, nên đây là cảnh báo nghiêm trọng); Debezium connector ở trạng thái lỗi là cảnh báo ngay |
| ETL sang ClickHouse | Thời điểm chạy thành công gần nhất, thời lượng mỗi lần chạy, số bản ghi nạp | Không có lần chạy thành công trong chu kỳ `[CẦN CHỐT]` theo độ trễ báo cáo chốt ở `ADR-004` |
| Mạng sổ cái Besu | Số validator đang online, chiều cao khối mới nhất và độ lệch chiều cao giữa các node, số khối sinh ra trong 10 phút gần nhất, số kết nối peer của mỗi node, dung lượng ổ đĩa mỗi node | Dưới 3 validator online là cảnh báo mức cao nhất (mạng dừng ghi); một node lệch chiều cao khối quá `[CẦN CHỐT]` `CC-216` khối là node đó mất đồng bộ (đề xuất của tài liệu, task T5.4: 5 khối, tức 25 giây với chu kỳ khối 5 giây của mạng thử, giá trị `BESU_MAX_HEIGHT_LAG` của `infra/besu`; chưa đo trên mạng bốn cơ quan); ổ đĩa node trên 75% dung lượng. Nguồn số validator online của `GET /api/v1/admin/ledger/status`: [tích hợp](05-tich-hop.md) mục 5.19 quy tắc `besu_validators_online` |
| Ghi mốc tức thời | Thời gian từ lúc sự kiện thuộc danh sách `anchor_immediate` xảy ra đến lúc `blockchain_anchor.status = confirmed` | `[CẦN CHỐT]` — ngưỡng này phải chốt cùng ngưỡng ở dòng "Ghi mốc sổ cái" trên |
| Truy vết phân tán | Tỷ lệ yêu cầu có đủ chuỗi truy vết qua các service, số chặng gọi chéo service của một thao tác | Thao tác duyệt hồ sơ có số chặng gọi chéo vượt mức đã thiết kế là dấu hiệu gọi vòng giữa các service |

### Chỉ số đăng nhập và tài khoản cán bộ

Nhóm chỉ số riêng, bắt buộc có kể từ khi cán bộ đăng nhập bằng tài khoản trong realm cán bộ của Keycloak tự host theo bản Technical Design (xem [kiến trúc](02-kien-truc.md) `ADR-015` và [bảo mật](09-bao-mat.md) mục 9.2). Nguồn số liệu là sự kiện đăng nhập và sự kiện quản trị của Keycloak, đưa vào Prometheus. Đây là nhóm chỉ số phát hiện việc tài khoản cán bộ bị thử hoặc đã bị chiếm, nên cảnh báo gửi cho quản trị hệ thống và đầu mối an toàn thông tin, không gửi cho cán bộ nghiệp vụ.

| Chỉ số | Ý nghĩa | Ngưỡng cảnh báo đề xuất |
|---|---|---|
| Số lần đăng nhập sai mật khẩu, theo tài khoản và theo địa chỉ IP | Dấu hiệu thử mật khẩu | 5 lần liên tiếp trên một tài khoản là khoá tài khoản theo `AC-035`. Ngoài ra: một địa chỉ IP sai trên nhiều tài khoản khác nhau trong thời gian ngắn là dấu hiệu thử một mật khẩu phổ biến trên cả danh sách, phải cảnh báo riêng `[CẦN CHỐT: bao nhiêu tài khoản trong bao lâu?]` |
| Số lần sai yếu tố thứ hai | Mật khẩu có thể đã bị lộ mà yếu tố thứ hai chưa bị | Sai yếu tố thứ hai sau khi đã đúng mật khẩu là tình huống đáng chú ý hơn sai mật khẩu, nên cảnh báo ngay từ lần thứ hai trên cùng một tài khoản |
| Số lần đăng nhập, hoặc gọi API quản trị, **từ ngoài dải IP mạng cơ quan** | Có người đang thử vào cổng quản trị từ ngoài, hoặc cấu hình dải IP sai làm cán bộ không vào được | Bất kỳ lần nào cũng ghi nhật ký. Tăng đột biến là cảnh báo. Phân biệt rõ với sai mật khẩu, vì hai nguyên nhân khác nhau hoàn toàn |
| Số tài khoản cán bộ **đang bị khoá** và thời gian đang bị khoá | Vừa là chỉ số bảo mật vừa là chỉ số vận hành: cán bộ bị khoá là cán bộ không xử lý được hồ sơ, mà thời hạn hành chính vẫn đang đếm | Tăng nhiều tài khoản bị khoá trong thời gian ngắn là cảnh báo bảo mật; một tài khoản bị khoá quá `[CẦN CHỐT: bao nhiêu giờ?]` mà chưa mở là cảnh báo vận hành gửi lãnh đạo đơn vị |
| Số lần đăng nhập thành công từ địa chỉ IP hoặc thiết bị chưa từng ghi nhận | Dấu hiệu tài khoản đã bị dùng bởi người khác | Mỗi lần đều gắn nhãn cần xem xét theo `AC-036` |
| Số lần dùng mã dự phòng của yếu tố thứ hai | Mã dự phòng là đường đi vòng, không phải cách đăng nhập thường ngày | Mỗi lần là một cảnh báo |
| Số lần đặt lại mật khẩu và số lần đăng ký lại yếu tố thứ hai, theo người thực hiện | Phát hiện việc quản trị hệ thống đặt lại mật khẩu của tài khoản khác bất thường | Cảnh báo khi một người thực hiện vượt `[CẦN CHỐT: bao nhiêu lần trong bao lâu?]` |
| Số tài khoản có mật khẩu quá hạn đổi, và số tài khoản chưa đăng ký yếu tố thứ hai | Mức tuân thủ chính sách tài khoản | Khác 0 là phải xử lý. Tài khoản chưa đăng ký yếu tố thứ hai không vào được hệ thống, nên con số này đồng thời là số cán bộ chưa làm việc được |
| Số tài khoản **sắp hết hiệu lực** trong 30 ngày tới theo `AC-070`, và số tài khoản **không đăng nhập** quá hạn theo `AC-068` | Phát hiện tài khoản của người đã chuyển công tác mà chưa ai khoá | Gửi lãnh đạo đơn vị, không chỉ gửi quản trị hệ thống, vì người gia hạn là lãnh đạo đơn vị |
| Số phiên bị buộc đăng xuất bởi người khác | Theo dõi việc dùng quyền `session.revoke_any` | Mỗi lần ghi nhật ký; tăng đột biến là cảnh báo |

`[CẦN CHỐT]` Bốn ngưỡng trong bảng trên. Ai trả lời: bộ phận an toàn thông tin của Sở. Các ngưỡng này là tham số cấu hình, không viết cứng, nhưng phải có giá trị trước khi nghiệm thu vì cảnh báo không có ngưỡng là cảnh báo không hoạt động.

### Chỉ số nghiệp vụ

Những chỉ số này phản ánh công việc chứ không phản ánh máy, và quan trọng hơn với lãnh đạo đơn vị:

| Chỉ số | Ý nghĩa | Cảnh báo gửi cho |
|---|---|---|
| Số hồ sơ **quá hạn** theo từng bước và từng đơn vị | Vi phạm thời hạn hành chính | Cán bộ phụ trách và lãnh đạo khu vực (đã là quy tắc tự động trong thiết kế) |
| Số hồ sơ **sắp quá hạn** trong 24 giờ tới | Phòng ngừa | Cán bộ phụ trách |
| Số bản ghi trong **hàng đợi lỗi đồng bộ**, theo loại lỗi và tuổi bản ghi lâu nhất | Dữ liệu lệch chưa được xử lý; thửa đất đang bị tạm khoá giao dịch | Cán bộ xác thực theo địa bàn, lãnh đạo đơn vị nếu tồn trên `[CẦN CHỐT: bao nhiêu ngày?]` |
| Số giao dịch **lệch khi đối soát** Kho bạc | Tiền chưa khớp hồ sơ | Cán bộ phụ trách tài chính |
| Số tiền cọc **quá hạn giữ** (quá 30 ngày chưa ký hợp đồng) | Cần liên hệ hai bên trước khi xử lý | Cán bộ phụ trách, lãnh đạo đơn vị |
| Số hồ sơ **chờ công dân bổ sung** sắp hết thời hạn 15 ngày | Quá hạn thì hồ sơ bị trả lại | Hệ thống nhắc công dân; cán bộ theo dõi |
| Số hồ sơ **gắn cờ rủi ro**: khai giá thấp hơn bảng giá trên 10%, sang tay lại dưới 6 tháng, một cá nhân nhận trên 5 thửa trong 12 tháng | Dấu hiệu cần kiểm tra | Cán bộ xác thực, lãnh đạo đơn vị |
| Số hồ sơ **vượt ngưỡng 10 tỷ đồng** đang chờ duyệt cấp hai | Chờ lãnh đạo | Lãnh đạo đơn vị |
| Số yêu cầu **kết xuất trên 500 bản ghi** đang chờ phê duyệt | Chờ lãnh đạo | Lãnh đạo đơn vị |
| Số **khiếu nại, phản ánh, tố cáo** đang trong thời hạn trả lời (30 / 15 / 30 ngày) | Nghĩa vụ trả lời công dân | Cán bộ phụ trách, lãnh đạo đơn vị |
| Số **văn bản ngăn chặn sắp hết hiệu lực** trong 30 ngày tới | Hết hiệu lực không tự gỡ chặn, cán bộ phải xác nhận | Cán bộ xác thực theo địa bàn |
| Số **tài khoản chưa được rà soát** trong đợt rà soát quyền hiện hành | Nghĩa vụ rà soát 6 tháng | Quản trị hệ thống, lãnh đạo đơn vị |
| Số **cảnh báo bảo mật** chưa xử lý | Xem [bảo mật](09-bao-mat.md) mục 9.2 | Quản trị hệ thống |
| Tải việc của cán bộ: số hồ sơ đang giữ của mỗi người | Quy tắc tự cân đối tải kích hoạt khi một người vượt 120 hồ sơ | Lãnh đạo khu vực |
| Số **yêu cầu của chủ thể dữ liệu quá hạn** trả lời, và số sắp hết hạn trong 3 ngày tới | Thời hạn trả lời yêu cầu của chủ thể dữ liệu là nghĩa vụ pháp lý theo Nghị định 13/2023/NĐ-CP. Quá hạn là vi phạm, không chỉ là chậm trễ nội bộ | Cán bộ được phân công, lãnh đạo đơn vị. Quá hạn thì leo thang lên lãnh đạo Sở |
| Số **bản ghi chờ ánh xạ địa chỉ** (chưa xác định được đơn vị hành chính mới), theo tuổi bản ghi lâu nhất | Hồ sơ và thửa đất chờ ánh xạ đang gắn tạm đơn vị hành chính suy ra và được nhiều đơn vị cùng thấy (`AC-002`), nên tồn lâu là vừa chậm việc vừa mở rộng phạm vi dữ liệu quá mức cần thiết | Cán bộ xác thực theo địa bàn; lãnh đạo đơn vị nếu tồn trên `[CẦN CHỐT: bao nhiêu ngày?]` |
| Số **báo cáo định kỳ quá hạn nộp**, và số kỳ đang chờ chốt | Nghĩa vụ báo cáo của cơ quan ra bên ngoài | Cán bộ lập báo cáo, lãnh đạo đơn vị |
| Số **tài liệu đã đến hạn lưu trữ đang chờ xét** tiêu huỷ, theo tuổi | Hết hạn không tự huỷ: phải có người xét. Tồn đọng nghĩa là đang giữ dữ liệu cá nhân quá thời hạn, cũng là một dạng vi phạm | Cán bộ lưu trữ, lãnh đạo đơn vị |
| Số **bản nháp tin tức và biểu mẫu đang chờ phát hành**, theo tuổi | Thông báo chính thức soạn xong mà không ai phát hành thì công dân không nhận được thông tin | Lãnh đạo đơn vị (người có quyền phát hành) |
| Số **bản ghi lệch dữ liệu** trên màn hình chất lượng dữ liệu, theo loại lệch | Thửa đất lệch dữ liệu bị tạm khoá giao dịch, nên đây là chỉ số chặn việc của công dân | Cán bộ xác thực theo địa bàn |
| Số lượt **tra cứu mã xác minh thất bại** trên trang công khai, theo địa chỉ IP | Dấu hiệu dò quét mã. Xem [bảo mật](09-bao-mat.md) mục 9.11 | Quản trị hệ thống (đây là cảnh báo kỹ thuật, không phải cảnh báo nghiệp vụ) |

### Nguyên tắc cảnh báo

- Mỗi cảnh báo phải có **người nhận xác định** và **hành động cụ thể cần làm**. Cảnh báo không ai chịu trách nhiệm thì bỏ.
- Cảnh báo kỹ thuật gửi cho quản trị hệ thống; cảnh báo nghiệp vụ gửi cho cán bộ nghiệp vụ. Không trộn hai luồng. Cán bộ địa chính không nhận cảnh báo timeout.
- Phân mức: `info` (trong hệ thống), `warning` (trong hệ thống và email), `critical` (gọi đến người trực). Chỉ mức `critical` được phép đánh thức người ngoài giờ.
- Chống nhiễu: gộp cảnh báo cùng loại trong một khoảng thời gian; có thể tạm tắt một cảnh báo có thời hạn và có ghi lý do (việc tạm tắt ghi nhật ký).

`[CẦN CHỐT]` Có đội trực kỹ thuật ngoài giờ hành chính không, và liên hệ như thế nào? Ai trả lời: Sở Nông nghiệp và Môi trường. Nếu không có đội trực ngoài giờ, mức SLA 99,9% cho cổng quản trị không khả thi và phải điều chỉnh mục 10.3.

### Phân vùng theo tháng

**Đề xuất của tài liệu** (task T2.C2), chưa phải bản chốt. Bốn bảng phân vùng theo tháng (`blockchain.audit_log`, `notification.notification`, `land_parcel.integration_call_log`, `transaction.listing_view`) chỉ có phân vùng nạp sẵn cho vài tháng đầu; thiếu phân vùng thì câu ghi lỗi. Cơ chế:

- **Hàm tạo phân vùng** common.create_monthly_partition(bảng, ngày) và common.ensure_monthly_partitions(bảng, số tháng tới) (`db/common/migrations/V005__monthly_partitions.sql`). Ranh giới tháng theo giờ `Asia/Ho_Chi_Minh`, tên `<bảng>_<yyyy>m<mm>`. Mỗi service sở hữu bảng gọi hàm bọc của mình (blockchain.ensure_audit_log_partitions, notification.ensure_notification_partitions, land_parcel.ensure_integration_call_log_partitions, transaction.ensure_listing_view_partitions) **mỗi ngày một lần và khi khởi động**, tạo trước ba tháng; hàm trả số phân vùng đã tạo, gọi lại không tạo trùng. Không dùng pg_partman: bảng 13.3 không có phần mở rộng này, và cụm do Sở vận hành.
- **Phân vùng DEFAULT** cho mỗi bảng: nếu tác vụ không chạy, dòng rơi vào `<bảng>_default` thay vì lỗi ghi. Nhật ký kiểm toán không được mất dòng nào.
- **Cảnh báo**: phân vùng DEFAULT có dòng là sự cố vận hành, cảnh báo mức cao (mục 10.6 "Nguyên tắc cảnh báo"); số tháng đã có phân vùng phía trước dưới hai cũng cảnh báo.
- **Xử lý tay khi DEFAULT có dòng**: khi đó create_monthly_partition cho tháng trùng khoảng báo lỗi check_violation (PostgreSQL không cho tạo phân vùng khi DEFAULT đang giữ dòng thuộc khoảng mới), hàm không tự chuyển dòng. Người quản trị cụm, có biên bản: trong một giao dịch, tách bảng DEFAULT, tạo phân vùng tháng, chép dòng sang, gắn lại DEFAULT rỗng. Với `audit_log` phải kiểm lại chuỗi băm sau khi chép (mục [bảo mật](09-bao-mat.md) 9.5 "Chống sửa").

### Tài khoản CDC `gddd_cdc` ở môi trường thật

Đề xuất của tài liệu (task T4.C2 phần D, từ báo cáo T4.1). Migration `common` V002, V003 tạo vai trò `gddd_cdc` ở dạng `NOLOGIN` và không chứa mật khẩu. Ở môi trường thật, bước triển khai (không phải migration) mở đăng nhập: mật khẩu sinh và lưu trong kho bí mật của bản triển khai (điểm 16 mục 10.8.1, [bảo mật](09-bao-mat.md) mục 9.12), một tác vụ triển khai chạy bằng tài khoản quản trị cụm đọc bí mật đó và chạy `ALTER ROLE gddd_cdc WITH LOGIN PASSWORD ...` (cùng câu lệnh với `infra/etl/debezium/mo-dang-nhap-cdc.sh` ở máy phát triển), Debezium đọc cùng bí mật qua biến môi trường hoặc tệp gắn vào container. Không ghi mật khẩu vào Git, Helm values hay nhật ký; xoay mật khẩu bằng cùng tác vụ rồi khởi động lại Debezium. Việc dựng tác vụ này thuộc `platform-infra` (`infra/helm/`, task T4.8).

### Cấu hình cụm PostgreSQL ảnh hưởng tới ánh xạ lỗi

**Đề xuất của tài liệu** (task T1.C4, theo hiện thực `libs/dotnet/Gddd.Errors` ở task T1.2b), chưa phải bản chốt: cụm PostgreSQL nghiệp vụ giữ tham số lc_messages ở giá trị mặc định (`C` hoặc một locale tiếng Anh), không đổi sang tiếng Việt hay ngôn ngữ khác.

Lý do: khi chính sách hàng (lớp 2 phạm vi dữ liệu, [phân quyền](06-phan-quyen.md) mục 3.3) chặn một thao tác ghi, PostgreSQL trả SQLSTATE `42501` (insufficient_privilege), cùng mã với lỗi thiếu `GRANT`; không có SQLSTATE riêng cho chính sách hàng. Thư viện phân biệt hai trường hợp bằng thông điệp tiếng Anh của máy chủ có chứa "row-level security": có thì trả `DATA_SCOPE_DENIED`, không thì trả `PERMISSION_DENIED` ([API](04-api.md) mục 1.5).

Hệ quả nếu đổi tham số lc_messages: lỗi chính sách hàng rơi về `PERMISSION_DENIED`. Vẫn là HTTP 403 và thao tác vẫn bị chặn, nên không mở lỗ hổng; chỉ mất phân biệt "ngoài địa bàn" với "thiếu quyền" trên giao diện và trong nhật ký kỹ thuật. Kiểm khi nghiệm thu bản triển khai: câu lệnh SHOW lc_messages trên mỗi cụm.

## 10.7. Khả năng dùng được

### Trình duyệt và thiết bị

| Nền tảng | Yêu cầu hỗ trợ |
|---|---|
| Cổng công dân, máy tính | Chrome, Edge, Firefox, Safari — hai phiên bản chính mới nhất tại thời điểm nghiệm thu. Màn hình từ 1280px |
| Cổng công dân, điện thoại | Chrome trên Android, Safari trên iOS — hai phiên bản chính mới nhất. Khung 375–430px |
| Cổng công dân, máy tính bảng | 768–1024px |
| Cổng quản trị | Chrome, Edge — desktop-first, màn hình từ 1366px. Tối ưu cho 1440px và 1920px |

`[CẦN CHỐT]` Có phải hỗ trợ trình duyệt hoặc hệ điều hành cũ hơn không (thực tế một số máy tính tại cơ quan cấp xã có thể dùng Windows và trình duyệt cũ)? Ai trả lời: đơn vị quản lý hạ tầng của thành phố, sau khi kiểm kê thiết bị tại 103 điểm tiếp nhận cấp xã và 28 chi nhánh. Đây là thông tin cần có trước khi chọn mức tính năng JavaScript của frontend.

Không hỗ trợ: Internet Explorer.

### Băng thông thấp

Người dùng ở xã có thể dùng mạng chậm. Yêu cầu:
- Trang tra cứu và chi tiết thửa đất phải dùng được ở mức `[CẦN CHỐT]` (đề xuất: 1 Mbps). Nội dung chính hiển thị trước, bản đồ và ảnh tải sau.
- Kích thước tài nguyên tải lần đầu của cổng công dân: đề xuất dưới 500 KB sau nén cho mã và kiểu; ảnh tải chậm theo nhu cầu, có kích thước theo chiều rộng màn hình.
- Lớp ảnh vệ tinh của bản đồ **không bật mặc định**, vì tốn băng thông nhất.
- Mọi biểu mẫu dài có lưu nháp, để mất kết nối giữa lúc nhập không mất dữ liệu.
- Tải tệp giấy tờ trên mạng chậm: cho phép tiếp tục khi gián đoạn, hiển thị tiến độ, giới hạn kích thước tệp rõ ràng và nén ảnh ở phía máy khách trước khi tải lên.

### Tiếng Việt có dấu

- Mã hoá UTF-8 toàn hệ thống: cơ sở dữ liệu, API, tệp kết xuất, tên tệp tải lên, thư điện tử, SMS.
- Sắp xếp theo thứ tự chữ cái tiếng Việt (so sánh theo quy tắc ngôn ngữ Việt), không theo mã ký tự. Áp dụng cho danh sách 103 phường, xã, danh sách cán bộ, danh sách tin.
- Tìm kiếm **không phân biệt dấu và không phân biệt chữ hoa chữ thường**: nhập "ninh kieu" phải tìm ra "Ninh Kiều". Đồng thời phải tìm được khi nhập đủ dấu.
- Hiển thị: font Be Vietnam Pro hỗ trợ đầy đủ dấu tiếng Việt; kiểm tra các tổ hợp dấu khó (ấ, ể, ỡ, ựợ) không bị cắt ở các cỡ chữ nhỏ 11px và 12px của cổng quản trị.
- Tên riêng trong Giấy chứng nhận cũ có thể dùng cách viết dấu khác; chuẩn hoá dạng Unicode (NFC) khi lưu để so sánh được.

### In ấn biểu mẫu

- Mỗi biểu mẫu và văn bản cần in có **bản in riêng**, không dựa vào việc in trang web: giấy A4, lề đúng quy định về thể thức văn bản, không in thanh điều hướng và nút bấm, có mã hồ sơ và số trang ở mỗi trang.
- Những thứ cần in được: biên nhận hồ sơ, thông báo nghĩa vụ tài chính, thông báo từ chối hồ sơ (kèm lý do và căn cứ pháp lý), thông báo yêu cầu bổ sung, biên bản xử lý bản ghi lỗi đồng bộ, báo cáo thống kê, nhật ký xử lý hồ sơ.
- Bản in của văn bản gửi công dân có chữ ký số; bản giấy in ra có mã để kiểm tra lại bản điện tử.
- Tệp kết xuất PDF áp dụng quy tắc đóng dấu người kết xuất, xem [bảo mật](09-bao-mat.md) mục 9.9.

## 10.8. Khả năng bảo trì và nhân bản sang tỉnh khác

**Nhân bản sang tỉnh khác là yêu cầu của hợp đồng hiện tại, không phải định hướng.** Hệ quả: bảng dưới đây là **yêu cầu bắt buộc**, không phải khuyến nghị; phải có bộ dữ liệu của một địa phương thứ hai để kiểm thử (mục 10.8.2); và phải có tiêu chí nghiệm thu riêng cho khả năng nhân bản (mục 10.8.3). Mô hình nhân bản đã chốt là **một bản triển khai cho một tỉnh**, không đa tỉnh trong một cơ sở dữ liệu; lý do và phương án đã loại nằm ở `ADR-013` trong [kiến trúc](02-kien-truc.md), quy trình triển khai bản mới cho một tỉnh nằm ở mục 6.4 của chương đó.

Yêu cầu nền: **không có giá trị riêng của Cần Thơ nào viết cứng trong mã nguồn**, kể cả làm giá trị mặc định, kể cả trong dữ liệu mẫu của môi trường phát triển. Những chỗ sau bắt buộc tham số hoá, và mỗi dòng là một hạng mục kiểm được khi nghiệm thu.

### 10.8.1 Mười tám điểm bắt buộc tham số hoá

| # | Chỗ phải tham số hoá | Giá trị của Cần Thơ | Khác tỉnh ở điểm nào |
|---|---|---|---|
| 1 | **Danh mục hành chính, lưu theo phiên bản** | 103 đơn vị cấp xã (31 phường, 72 xã), phiên bản hiện hành theo Nghị quyết 1668/NQ-UBTVQH15 hiệu lực 01/7/2025 | Mỗi tỉnh có số lượng và tên đơn vị khác. Mỗi tỉnh có lịch sử sắp xếp riêng, nên bản đồ chuyển đổi địa chỉ cũ sang mới là dữ liệu riêng của tỉnh. Cơ chế lưu theo phiên bản giữ nguyên |
| 2 | **Cơ cấu đơn vị nghiệp vụ** | Văn phòng Đăng ký đất đai và 28 chi nhánh khu vực I–XXVIII | Số chi nhánh và cách chia khu vực khác nhau. Quan hệ "phường, xã nào thuộc chi nhánh nào" là dữ liệu, không phải code. Quy tắc tự phân công cán bộ theo địa bàn đọc từ bảng này |
| 3 | **Bảng giá đất, hệ số K, vùng giá trị** | Bảng giá áp dụng từ 01/01/2026; hệ số K đất ở đô thị 1,15; đất nông nghiệp 1,00; 486 vùng giá trị | Mỗi tỉnh ban hành bảng giá riêng, kỳ hiệu lực riêng, số vùng giá trị khác. Phải nhập được bảng giá kỳ mới mà không sửa code, và lưu theo kỳ để tra lại giá của giao dịch cũ |
| 4 | **Thời hạn từng bước (SLA nghiệp vụ)** | Bước 2: 1 ngày làm việc; bước 3: 3 ngày; bước 4: 1 ngày; bước 7: 10 ngày; bổ sung hồ sơ 15 ngày; giữ cọc 30 ngày; khiếu nại 30 ngày; phản ánh 15 ngày; tố cáo 30 ngày | Thời hạn theo quy định chung nhưng tỉnh có thể cam kết ngắn hơn. Phải cấu hình được trên màn hình Cài đặt, mỗi lần đổi ghi nhật ký kiểm toán và **không áp dụng hồi tố** với hồ sơ đã nộp |
| 5 | **Ngưỡng kiểm soát** | Duyệt hai cấp trên 10 tỷ đồng; cờ khai giá thấp 10%; cảnh báo sang tay dưới 6 tháng; gom đất trên 5 thửa/12 tháng; duyệt kết xuất trên 500 bản ghi; tự cân đối tải khi vượt 120 hồ sơ | Tỉnh khác có mặt bằng giá đất khác nên ngưỡng tiền phải khác. Đã là tham số trên màn hình Cài đặt, giữ nguyên cơ chế |
| 6 | **Biểu mẫu và văn bản** | Mẫu biên nhận, mẫu thông báo, danh mục lý do từ chối kèm căn cứ pháp lý | Thể thức và nội dung mẫu theo quy định của tỉnh. Biểu mẫu lưu dạng mẫu có biến thay thế, lưu theo phiên bản, nhập được qua màn hình Cài đặt |
| 7 | **Đầu nối iLIS của từng tỉnh** | VNPT iLIS tại Cần Thơ | Tỉnh khác có thể dùng iLIS với cấu hình khác, hoặc **hệ thống đăng ký đất đai khác** (ví dụ VBDLIS). Đây là điểm khác lớn nhất: phải có một interface nội bộ chung cho "hệ thống đăng ký đất đai", và mỗi tỉnh cài một adapter. Không được để dữ liệu nghiệp vụ phụ thuộc hình dạng API của iLIS |
| 8 | **Các đầu nối còn lại** | 7 đầu nối còn lại: `vneid`, `payment_gateway`, `treasury`, `tax`, `notary`, `court`, `business_registry` | `vneid` và `payment_gateway` là hệ thống quốc gia, dùng chung. `treasury`, `tax`, `notary` là đơn vị địa phương: địa chỉ, khoá và số tài khoản khác nhau — đã nằm trong `integration_endpoint` theo môi trường. Trạng thái "đã nối / chưa nối" cũng là dữ liệu theo tỉnh |
| 9 | **Số tài khoản Kho bạc và cơ cấu khoản thu** | Tài khoản tạm giữ của Kho bạc Nhà nước TP Cần Thơ; các khoản: thuế thu nhập cá nhân 2%, lệ phí trước bạ 0,5%, phí đăng ký biến động, phí thẩm định hồ sơ | Số tài khoản khác; mức phí địa phương (phí đăng ký biến động, phí thẩm định) do hội đồng nhân dân tỉnh quyết định nên khác nhau. Mức phí là dữ liệu cấu hình, không phải code |
| 10 | **Nhận diện và nội dung giới thiệu** | Tên "Sàn giao dịch đất đai thành phố Cần Thơ"; cơ quan chủ quản Sở Nông nghiệp và Môi trường; địa chỉ, tổng đài; ảnh thực tế về đô thị, sông nước Cần Thơ ở trang chủ | Tên, cơ quan, địa chỉ, tổng đài, ảnh địa phương đều là dữ liệu. Bảng màu và design token dùng chung, trừ khi tỉnh có bộ nhận diện riêng (xem [design system](08-design-system.md)) |
| 11 | **Điều khoản sử dụng, chính sách bảo mật, thông báo xử lý dữ liệu cá nhân** | Bản v1.0 áp dụng từ 01/01/2026, đơn vị vận hành là Sở Nông nghiệp và Môi trường TP Cần Thơ | Mỗi tỉnh ban hành bản riêng. Lưu theo phiên bản, nhập được qua màn hình Cài đặt, và theo dõi được ai đã đồng ý bản nào |
| 12 | **Múi giờ, định dạng số và tiền** | Giờ Việt Nam; dấu phẩy thập phân, dấu chấm phân nhóm nghìn; đơn vị đồng | Giống nhau giữa các tỉnh, nhưng vẫn khai báo ở tầng cấu hình chứ không viết cứng |
| 13 | **Danh mục giấy tờ theo từng hình thức giao dịch** | Năm hình thức: chuyển nhượng, thế chấp, tặng cho, thừa kế, cho thuê; mỗi hình thức một danh mục giấy tờ và một bảng chuyển trạng thái riêng | Hình thức giao dịch do luật quy định nên giống nhau giữa các tỉnh, nhưng danh mục giấy tờ cụ thể và biểu mẫu kèm theo do tỉnh ban hành. Danh mục phải là dữ liệu, không phải mã nguồn: thêm hoặc bớt một thành phần hồ sơ không được phải phát hành phiên bản mới |
| 14 | **Ma trận tương thích giữa các hồ sơ mở trên cùng một thửa đất** | Cặp hình thức nào mở được cùng lúc, cặp nào không, theo quyết định nghiệp vụ và chờ Văn phòng Đăng ký đất đai duyệt | Nguyên tắc pháp lý giống nhau, nhưng cách vận dụng ở từng tỉnh có thể khác (ví dụ chấp nhận cho thuê một phần thửa đang thế chấp hay không). Ma trận là dữ liệu cấu hình, nhưng việc **thực thi** nó ở cơ sở dữ liệu là mã nguồn dùng chung. Xem [nghiệp vụ](01-nghiep-vu.md) và [mô hình dữ liệu](03-mo-hinh-du-lieu.md) |
| 15 | **Dải IP mạng cơ quan và chính sách tài khoản cán bộ** | Dải IP của 28 chi nhánh và các điểm tiếp nhận tại 103 phường, xã; chính sách mật khẩu và phương án yếu tố thứ hai của Sở, khai báo trong realm cán bộ của Keycloak theo bản triển khai | Mỗi tỉnh có hạ tầng mạng khác và quy chế an toàn thông tin khác. Dải IP, độ dài mật khẩu tối thiểu, số lần sai trước khi khoá, chu kỳ đổi mật khẩu, số ngày không hoạt động thì tạm ngưng, thời hạn hiệu lực của tài khoản — tất cả là cấu hình. Phương án yếu tố thứ hai cũng là cấu hình, vì có tỉnh cấp được thiết bị khoá vật lý và có tỉnh không. Xem [phân quyền](06-phan-quyen.md) mục 5 |
| 16 | **Khoá mã hoá, khoá kết nối và mọi bí mật khác** | Khoá của bản triển khai Cần Thơ, nằm trong hệ quản lý khoá của bản đó | **Tách riêng tuyệt đối theo từng bản triển khai, không dùng chung giữa các tỉnh.** Không khoá nào nằm trong mã nguồn hay trong ảnh container. Danh sách đầy đủ ở [bảo mật](09-bao-mat.md) mục 9.12 |
| 17 | **Danh mục thời hạn lưu trữ tài liệu** | Theo danh mục thời hạn bảo quản tài liệu của Sở, hiện `[CẦN CHỐT]`, xem mục 10.5 | Mỗi tỉnh áp dụng danh mục thời hạn bảo quản của mình. Thời hạn là dữ liệu trong `retention_policy`, và hành động khi hết hạn (chuyển lưu trữ, chờ xét, tiêu huỷ) cũng là dữ liệu. Không viết cứng số năm ở đâu trong mã nguồn |
| 18 | **Cấu hình ghi mốc sổ cái** | Chọn cài đặt sổ cái theo pha của bản triển khai (Local Hash Store, mạng Besu riêng, hoặc NDAChain từ Phase 3); địa chỉ RPC và chain ID; địa chỉ smart contract; chu kỳ gom lô 10 phút; danh sách loại sự kiện ghi mốc ngay | Mỗi bản triển khai có mạng sổ cái riêng và khoá riêng; không bản nào ghi mốc lên sổ cái của bản khác. Lớp sổ cái đặt sau interface theo pattern Adapter/Strategy ở `ADR-005`, nên đổi cài đặt là đổi cấu hình, không sửa nghiệp vụ. Chu kỳ gom lô và danh sách sự kiện ghi mốc ngay là cấu hình |

### 10.8.2 Yêu cầu kiến trúc rút ra

1. **Một bản triển khai cho một tỉnh**, không thiết kế đa tỉnh trong một cơ sở dữ liệu. Lý do đầy đủ và các phương án đã loại nằm ở `ADR-013` trong [kiến trúc](02-kien-truc.md): dữ liệu đất đai thuộc thẩm quyền quản lý của từng tỉnh, trộn dữ liệu nhiều tỉnh trong một cơ sở dữ liệu tạo rủi ro phạm vi dữ liệu ở mức vượt thẩm quyền cơ quan, không chỉ vượt quyền người dùng. Hệ quả: không có cột định danh tỉnh trên các bảng nghiệp vụ. Nếu sau này cần báo cáo liên tỉnh, tổng hợp ở tầng phân tích riêng nhận số liệu đã khử nhận dạng từ từng bản triển khai.
2. **Toàn bộ cấu hình trên nằm trong cơ sở dữ liệu hoặc tệp cấu hình của bản triển khai**, không trong mã nguồn. Màn hình Cài đặt là nơi quản trị thay đổi được phần lớn trong số đó; phần còn lại (địa chỉ đầu nối, khoá) là cấu hình hạ tầng.
3. **Mọi thay đổi cấu hình ghi nhật ký kiểm toán kèm người thực hiện**, và có lịch sử thay đổi xem lại được — đã là nguyên tắc trên màn hình Cài đặt.
4. **Thay đổi cấu hình không áp dụng hồi tố** với hồ sơ đã nộp. Mỗi hồ sơ lưu phiên bản cấu hình đã áp dụng (thời hạn, ngưỡng, bảng giá, biểu mẫu), để sau này giải thích được vì sao hồ sơ đó được xử lý theo quy tắc đó.
5. **Kiểm thử phải có một bộ dữ liệu của địa phương thứ hai**, xem mục 10.8.3. Đây là yêu cầu bắt buộc, không phải việc làm thêm nếu có thời gian.
6. **Mã nguồn là một, dùng chung cho mọi bản triển khai.** Không nhánh riêng theo tỉnh, không ảnh container riêng theo tỉnh. Hai bản triển khai khác nhau chỉ ở dữ liệu trong cơ sở dữ liệu, ở lớp phủ cấu hình triển khai, và ở nội dung hệ quản lý khoá.
7. **Khoá và bí mật tách riêng theo từng bản triển khai**, xem điểm 16 ở mục 10.8.1 và [bảo mật](09-bao-mat.md) mục 9.12.

### 10.8.3 Bộ dữ liệu địa phương thứ hai

Mục đích: chứng minh hệ thống không viết cứng gì của Cần Thơ. Một bộ dữ liệu thứ hai là cách duy nhất chứng minh được điều đó; đọc mã nguồn không chứng minh được, vì một giá trị viết cứng chỉ lộ ra khi phải chạy với giá trị khác.

Yêu cầu với bộ dữ liệu này:

| Nội dung | Yêu cầu |
|---|---|
| Nguồn | Là bộ dữ liệu **giả lập**, không phải dữ liệu thật của một tỉnh khác, vì sàn không có thẩm quyền với dữ liệu tỉnh khác và vì dữ liệu thật kéo theo nghĩa vụ bảo vệ dữ liệu cá nhân |
| Phải khác Cần Thơ ở những điểm nào | Số và tên đơn vị cấp xã khác (phải khác cả về **số lượng**, không chỉ khác tên); số chi nhánh và cách chia khu vực khác; bảng giá đất và hệ số K khác; vùng giá trị khác về số lượng; thời hạn từng bước khác ít nhất ở một bước; ngưỡng tiền khác; biểu mẫu và danh mục lý do từ chối khác; tên cơ quan chủ quản và nhận diện khác; hệ quy chiếu dữ liệu không gian khác kinh tuyến trục; **hệ thống đăng ký đất đai nguồn khác iLIS** (dùng một adapter giả lập để chứng minh điểm 7 ở mục 10.8.1 thật sự thay được) |
| Phải có lịch sử sắp xếp đơn vị hành chính riêng | Bản đồ chuyển đổi địa chỉ cũ sang mới của địa phương thứ hai phải khác về cấu trúc, không chỉ khác về giá trị, để kiểm được rằng cơ chế lưu theo phiên bản không giả định một lần sắp xếp duy nhất |
| Phải có dữ liệu cả năm hình thức giao dịch | Bộ dữ liệu phải sinh được hồ sơ của cả năm hình thức, kể cả thừa kế nhiều người nhận và hợp đồng thuê có thời hạn |
| Cách nạp | Nạp bằng đúng các chức năng nhập danh mục và cấu hình mà tỉnh sẽ dùng, **không** bằng câu lệnh SQL viết tay. Nếu phải viết SQL để nạp được thì chức năng nhập còn thiếu |
| Chạy ở đâu | Một bản triển khai riêng trên môi trường kiểm thử, dùng cùng ảnh container với bản Cần Thơ, khoá riêng của môi trường kiểm thử |
| Giữ đến khi nào | Giữ trong suốt vòng đời dự án và chạy trong tích hợp liên tục, không phải dựng một lần để nghiệm thu rồi bỏ. Nếu chỉ chạy một lần thì sau vài tháng lại có giá trị viết cứng mới mà không ai biết |
| Nằm ở đâu trong kế hoạch | Là một hạng mục của chiến lược kiểm thử, xem [kế hoạch](11-ke-hoach.md). Phải dựng xong trước khi nghiệm thu giai đoạn, không để tới lúc nghiệm thu mới dựng |

### 10.8.4 Tiêu chí nghiệm thu khả năng nhân bản

Đây là bộ tiêu chí riêng cho khả năng nhân bản, tách khỏi các tiêu chí nghiệm thu khác. Đạt nghĩa là **đạt toàn bộ**, không tính theo tỷ lệ phần trăm, vì một điểm viết cứng còn lại là một điểm phải sửa mã nguồn khi triển khai cho tỉnh tiếp theo.

| Mã | Tiêu chí | Cách kiểm |
|---|---|---|
| `NB-01` | Triển khai được một bản mới cho địa phương thứ hai theo đúng 12 bước ở [kiến trúc](02-kien-truc.md) mục 6.4, **không sửa một dòng mã nguồn nào** | Thực hiện trước hội đồng nghiệm thu, đối chiếu mã nguồn trước và sau bằng công cụ quản lý phiên bản: không có thay đổi nào ngoài thư mục lớp phủ cấu hình triển khai |
| `NB-02` | Dùng **cùng một ảnh container** (cùng thẻ, cùng chữ ký) cho cả hai bản triển khai | So sánh giá trị băm của ảnh đang chạy ở hai bản |
| `NB-03` | Toàn bộ bộ kiểm thử tự động chạy xanh trên bản triển khai của địa phương thứ hai, **không bài kiểm thử nào phải sửa theo địa phương** | Chạy cùng một bộ kiểm thử trên hai bản triển khai |
| `NB-04` | Không có giá trị riêng của Cần Thơ nào trong mã nguồn | Tìm trong toàn bộ mã nguồn các giá trị: tên tỉnh và tên các đơn vị cấp xã, số 103, số 31, số 72, số 28, số 486, hệ số 1,15 và 1,00, ngưỡng 10 tỷ, tên cơ quan chủ quản, địa chỉ và số tổng đài. Mỗi kết quả tìm được phải giải trình được là chuỗi ngôn ngữ hay dữ liệu mẫu bị bỏ sót, và phải sửa. Bài kiểm này đưa vào tích hợp liên tục để không tái phát |
| `NB-05` | Đổi cấu hình của 18 điểm ở mục 10.8.1 không cần phát hành phiên bản mới | Với từng điểm, đổi giá trị trên màn hình Cài đặt hoặc trong cấu hình triển khai, rồi xác nhận hệ thống hoạt động theo giá trị mới mà không khởi động lại việc dựng ảnh |
| `NB-06` | Adapter hệ thống đăng ký đất đai thay được | Bản triển khai thứ hai chạy với adapter giả lập khác iLIS, và toàn bộ luồng nghiệp vụ vẫn chạy đúng. Dữ liệu nghiệp vụ không có trường nào mang hình dạng riêng của API iLIS |
| `NB-07` | Ba cài đặt `OfficerIdentityProvider` đều qua bộ kiểm thử hợp đồng chung | Xem `AC-062` ở [phân quyền](06-phan-quyen.md). Kiểm cả hai cài đặt chưa dùng |
| `NB-08` | Khoá và bí mật của hai bản triển khai không trùng nhau ở bất kỳ khoản nào | Đối chiếu danh sách ở [bảo mật](09-bao-mat.md) mục 9.12. Một khoản trùng là không đạt |
| `NB-09` | Dữ liệu của hai bản triển khai không nhìn thấy nhau | Kiểm bằng cách thử: tài khoản cán bộ của bản triển khai thứ hai gọi tới bản Cần Thơ phải thất bại ở tầng xác thực; không có đường mạng nào giữa hai vùng dữ liệu |
| `NB-10` | Có tài liệu triển khai cho tỉnh mới, đủ để một đội khác làm được | Tài liệu gồm: 12 bước ở mục 6.4, danh sách 18 điểm phải nạp, mẫu tệp nạp danh mục, và danh sách câu hỏi phải hỏi tỉnh tiếp nhận. Kiểm bằng cách để một người chưa tham gia dự án làm theo tài liệu |

`[CẦN CHỐT]` Địa phương thứ hai dùng cho bộ dữ liệu kiểm thử là một tỉnh giả lập hoàn toàn, hay mô phỏng theo một tỉnh cụ thể mà chủ đầu tư đã nhắm tới? Ai trả lời: chủ đầu tư. Nếu đã có tỉnh cụ thể thì bộ dữ liệu nên mô phỏng theo cơ cấu hành chính thật của tỉnh đó, vì như vậy vừa kiểm được khả năng nhân bản vừa chuẩn bị sẵn cho lần triển khai thật; nếu chưa có thì bộ dữ liệu giả lập phải cố ý khác Cần Thơ ở đủ các điểm nêu tại mục 10.8.3.

### 10.8.5 Khoá cấu hình nhận diện theo bản triển khai

Đề xuất của tài liệu (task T4.C4, từ báo cáo V4 lần 1 lỗi L4; hiện thực ở T4.20, T4.26, T4.27, T4.28, T4.29, T4.30). Yêu cầu nền ở đầu mục 10.8 và `NB-04` là quyết định đã có; bảng dưới chỉ là cách hiện thực đề xuất cho điểm 9 và điểm 10 của mục 10.8.1.

**Nguyên tắc:**

1. Không giá trị riêng địa phương nào (tên tỉnh, thành phố, tên cơ quan, số chi nhánh, địa chỉ, tổng đài, mã và tên tỉnh cũ trước sắp xếp, khung bản đồ, tên Kho bạc, lược đồ liên kết sâu của ứng dụng) viết cứng trong mã nguồn, kể cả làm giá trị mặc định trong mã. Giá trị nằm ở lớp phủ cấu hình của bản triển khai: `infra/helm/deployments/<bản>/` (khối `global.locality` cho web), tệp biến của ứng dụng điện thoại (`mobile/env/<bản>.env`), biến môi trường hoặc `appsettings` của bản triển khai cho service.
2. Thiếu khoá thì **hiển thị trung tính** ("Sàn giao dịch đất đai", "Văn phòng Đăng ký đất đai"; tổng đài, địa chỉ không hiển thị; khung bản đồ toàn quốc), không bịa giá trị. Ngoại lệ là khoá đi vào chứng từ tài chính: thiếu thì từ chối thao tác (bên dưới), không in chứng từ thiếu tên đơn vị nhận.
3. Tên khoá giống nhau giữa web, ứng dụng điện thoại và `notification-service` để một bộ giá trị dùng cho cả ba; ứng dụng điện thoại thêm tiền tố `EXPO_PUBLIC_` theo quy ước của Expo, `notification-service` thêm tiền tố `GDDD_` theo quy ước cấu hình của service Go.
4. Một ảnh container (web, service) và một mã nguồn ứng dụng điện thoại cho mọi bản triển khai (`NB-02`): web đọc khoá **lúc chạy**, không lúc build; ứng dụng điện thoại đọc lúc build vì mỗi bản phát hành lên cửa hàng ứng dụng là một gói riêng (`CC-231`).

| Thành phần | Khoá | Định dạng | Thiếu thì |
|---|---|---|---|
| Web (cổng công dân, cổng quản trị), đọc lúc chạy (`GeoAIOT.LandExchange.Frontend/src/lib/runtimeConfig.ts`) | `LOCALITY_NAME` | Tên địa phương, ví dụ "thành phố <tên>" | Tên sàn, tên Sở không kèm địa phương |
| | `REGISTRY_OFFICE_NAME` | Tên Văn phòng Đăng ký đất đai | "Văn phòng Đăng ký đất đai" ghép `LOCALITY_NAME` nếu có |
| | `SUPPORT_HOTLINE` | Tổng đài hỗ trợ (`CC-111`) | Không hiển thị |
| | `SUPPORT_ADDRESS` | Địa chỉ cơ quan, nơi tiếp công dân | Không hiển thị |
| | `LEGACY_PROVINCES` | `mã:tên,mã:tên` — địa bàn cấp tỉnh trước sắp xếp, mã khớp `admin_unit.legacy_province_code` | Rỗng; mã gặp trong dữ liệu mà không có tên thì hiện "Mã <mã>" |
| | `MAP_INITIAL_VIEW` | `kinh độ,vĩ độ,mức thu phóng` (chỉ cổng công dân) | Khung toàn quốc |
| | `MAP_INITIAL_BOUNDS` | `tây,nam,đông,bắc` (chỉ cổng công dân) | Suy từ `MAP_INITIAL_VIEW`; không có cả hai thì toàn quốc |
| Ứng dụng điện thoại, đọc lúc build (`mobile/src/lib/locality.ts`, `mobile/app.config.ts`) | `EXPO_PUBLIC_LOCALITY_NAME`, `EXPO_PUBLIC_REGISTRY_OFFICE_NAME`, `EXPO_PUBLIC_SUPPORT_HOTLINE`, `EXPO_PUBLIC_SUPPORT_ADDRESS`, `EXPO_PUBLIC_LEGACY_PROVINCES`, `EXPO_PUBLIC_MAP_INITIAL_VIEW`, `EXPO_PUBLIC_MAP_INITIAL_BOUNDS` | Như dòng web cùng tên | Như web |
| | `EXPO_PUBLIC_APP_SCHEME` | Lược đồ liên kết sâu (`redirect_uri` VNeID, địa chỉ quay về sau Cổng thanh toán; `CC-228`, `CC-229`) | Mã nguồn hiện còn mặc định là lược đồ của bản triển khai đầu tiên (`DEFAULT_APP_SCHEME`); việc còn lại của ứng dụng điện thoại: bỏ mặc định riêng địa phương (giá trị trung tính, hoặc dừng build khi thiếu khoá) |
| | `APP_SLUG`, `APP_BUNDLE_ID` | Slug Expo, định danh gói iOS/Android (`CC-231`) | Giá trị trung tính của mã nguồn |
| `transaction-service` | `Finance:TreasuryName` | Tên Kho bạc Nhà nước nhận tiền, in trên đơn nộp tiền và đặt cọc | Không có mặc định trong mã: cảnh báo lúc khởi động; tạo đơn nộp tiền, đặt cọc trả `503 INTEGRATION_NOT_CONNECTED` |
| `pricing-service`, `reporting-service` | `Gddd:LegacyProvinceNames` | Ánh xạ mã → tên địa bàn cấp tỉnh trước sắp xếp (khoá là mã, giá trị là tên) | Rỗng; hiển thị mã |
| `notification-service` (task T4.29) | `GDDD_LOCALITY_NAME`, `GDDD_LOCALITY_SHORT_NAME`, `GDDD_REGISTRY_OFFICE_NAME`, `GDDD_SUPPORT_HOTLINE` | Điền bốn biến cố định của mẫu thông báo `{{platform_name}}`, `{{platform_short_name}}`, `{{registry_office_name}}`, `{{support_hotline}}` (service điền từ cấu hình, mẫu không chứa giá trị riêng địa phương). Tên ngắn dùng cho SMS, Zalo; rỗng thì dùng tên đầy đủ. Không quá 200 ký tự, không chứa `{{` hay ký tự điều khiển | Giá trị trung tính ("Sàn giao dịch đất đai", "Sàn GDĐĐ", "Văn phòng Đăng ký đất đai", "tổng đài hỗ trợ của Văn phòng Đăng ký đất đai") |

Khoá cấu hình trên khác `system_setting.province_name` (cấu hình nghiệp vụ đọc qua `GET /admin/settings`). Hai nguồn cùng nói tên địa phương là trùng lặp có chủ ý ở giai đoạn này: khoá triển khai cần có trước khi cơ sở dữ liệu sẵn sàng (trang đăng nhập, mẫu thông báo lúc khởi động). Gộp về một nguồn hay không là việc của lần rà soát sau, không chặn nghiệm thu `NB-04`.

Hợp đồng (`contracts/openapi/`, `contracts/proto/`, `contracts/events/`) cũng không mang con số hay tên riêng của địa phương trong mô tả; ví dụ dữ liệu ghi rõ là giả lập (task T4.C4). Còn lại chưa trung tính: tên gốc module Go và `ErrorInfo.domain` `gddd-cantho` (`CẦN CHỐT: T0.5-GO-MODULE`, đổi cùng lúc với `go_package_prefix`).

## Lịch sử thay đổi

| Ngày | Thay đổi | Căn cứ |
|---|---|---|
| 10/12/2026 | Cập nhật các chỗ nhắc stack theo bản Technical Design của chủ đầu tư (xác nhận 10/12/2026): vai trò của Kafka và RabbitMQ ở bảng dự phòng; thêm Elasticsearch 8 và Keycloak tự host vào bảng dự phòng, RPO và RTO, sao lưu, giám sát; chỉ số đăng nhập cán bộ lấy từ Keycloak | [Kế hoạch thực thi](13-ke-hoach-thuc-thi.md) mục 13.1 và 13.3; [kiến trúc](02-kien-truc.md) `ADR-006`, `ADR-015`, `ADR-016`; task `T0.1` |
| 10/12/2026 | Thêm mục "Cấu hình cụm PostgreSQL ảnh hưởng tới ánh xạ lỗi" (giữ tham số lc_messages mặc định), đề xuất của tài liệu | Hiện thực `libs/dotnet/Gddd.Errors` task `T1.2b`; task `T1.C4` |
| 16/12/2026 | Thêm mục 10.8.5 "Khoá cấu hình nhận diện theo bản triển khai" (web, ứng dụng điện thoại, `transaction-service`, `pricing-service`, `reporting-service`, `notification-service`), đề xuất của tài liệu | Báo cáo V4 lần 1 lỗi L4; task `T4.C4` |
