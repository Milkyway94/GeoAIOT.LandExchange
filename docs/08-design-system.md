# 08. Design system

Chương này trả lời câu hỏi: lập trình viên frontend lấy màu, cỡ chữ, khoảng cách, thành phần giao diện ở đâu, và giao diện phải đạt tiêu chí nào mới được nghiệm thu. Người đọc chính là lập trình viên frontend và người rà soát giao diện (design review). Toàn bộ giá trị trong chương này lấy từ 58 màn hình đã thiết kế (43 bản máy tính và 15 bản điện thoại), không phải đề xuất mới; chỗ nào là đề xuất hoặc chưa chốt đều được ghi rõ.

Phong cách định hướng: **Modern Civic Digital Platform** — chính thống, hướng chức năng, không phong cách startup, không template quản trị phổ thông. Nguyên tắc nền: chức năng trước trang trí; rõ ràng trước mới lạ; nhất quán trước phức tạp thị giác; phân cấp thông tin trước hiệu ứng.

## 8.0. Nguồn chuẩn về hệ thiết kế

**Chương này là nguồn chuẩn duy nhất về hệ thiết kế của hệ thống.** Chủ đầu tư đã chốt
ngày 10/12/2026: hệ thiết kế thể hiện trong chương này, cùng 58 tệp artboard trong
`design/`, là bản chuẩn. Giá trị màu, cỡ chữ, khoảng cách và tên class lấy ở đây, không
lấy ở nguồn khác.

Có một bản design system riêng mang tên **`CTLAND` ("Sàn Đất Đai Cần Thơ")** từng được
tạo ngày 05/12/2026 và cập nhật ngày 06/12/2026. **Bản đó đã bị thay thế, không dùng
nữa.** Nếu gặp nó thì bỏ qua, và tuyệt đối không lấy lại bốn quy định sau của nó, vì cả
bốn đều trái `design/UI_DESIGN_GUIDELINES.md` do chủ đầu tư đưa và trái QĐ-2 về khối AI:

- Hiệu ứng **glassmorphism** (`backdrop-filter: blur(16px)`, bề mặt `surface-glass`).
- **Gradient** làm nền hoặc nền thành phần.
- **Chatbot AI nổi** thường trực trên giao diện.
- **Mức độ tin cậy AI kèm phần trăm.** Khối AI thuộc trạng thái "đang phát triển" và
  không được chứa con số nào — xem mục 8.7a.

Bản `CTLAND` còn chứa ba lỗi về nội dung mà bộ tài liệu này đã sửa. Không được lấy lại:

| Lỗi trong bản `CTLAND` | Đúng phải là |
|---|---|
| Liệt kê 9 quận, huyện của Cần Thơ | Bỏ cấp huyện từ 01/7/2025 theo NQ 1668/NQ-UBTVQH15. Cần Thơ là thành phố trực thuộc trung ương, có 103 đơn vị cấp xã gồm 31 phường và 72 xã. Ninh Kiều, Cái Răng, Ô Môn, Thốt Nốt là **phường**. |
| Bốn điều kiện Điều 55 gồm "không bị hạn chế quyền" | Điều 55 Luật Kinh doanh bất động sản 2023 có đúng 4 khoản: có Giấy chứng nhận; đất không có tranh chấp đang được cơ quan có thẩm quyền thụ lý; quyền sử dụng đất không bị kê biên, không bị áp dụng biện pháp khác để bảo đảm thi hành án; trong thời hạn sử dụng đất. "Không bị hạn chế quyền" là **kiểm bổ sung thứ năm, không thuộc Điều 55**. |
| Máy trạng thái 8 trạng thái | Bộ trạng thái hồ sơ lấy từ enum `case_state` trong `db/common/migrations/V001__init.sql` (nguồn chuẩn) và `docs/03-mo-hinh-du-lieu.md`, có phân biệt `rejected` với `returned`. |

Phong cách chuẩn là **Modern Civic Digital Platform** mô tả ngay dưới đây, với màu chủ đạo
`--pri` là `#164E63`, không phải bảng màu Heritage Emerald của bản `CTLAND`.

## 8.1. Màu — design token và biến CSS

Thiết kế dùng semantic token, không viết mã màu trực tiếp trong thành phần. Mỗi token có một biến CSS tương ứng đã dùng trong cả 58 màn hình.

### Bảng 14 token màu (chế độ sáng)

| Design token | Biến CSS | Mã hex | Dùng cho |
|---|---|---|---|
| Primary | `--pri` | `#164E63` | Nhận diện hệ thống, hành động chính |
| Primary Hover | `--prih` | `#123D4D` | Trạng thái tương tác của hành động chính |
| Primary Light | `--pril` | `#EAF3F5` | Nền mục đang được chọn, nền dòng khi trỏ chuột |
| Accent | `--acc` | `#B58A42` | Điểm nhấn có giới hạn, không dùng cho hành động |
| Background | `--bg` | `#F5F7F8` | Nền tổng thể trang |
| Surface | `--sf` | `#FFFFFF` | Bề mặt nội dung: thẻ, bảng, thanh điều hướng |
| Text Primary | `--tx` | `#17212B` | Nội dung chính |
| Text Secondary | `--tx2` | `#52606D` | Nội dung phụ |
| Text Muted | `--tx3` | `#64748B` | Thông tin bổ trợ, nhãn, chú thích |
| Border | `--bd` | `#DDE3E8` | Đường phân cách, viền thành phần |
| Success | `--ok` | `#18794E` | Thành công, trạng thái đạt |
| Warning | `--warn` | `#A16207` | Cảnh báo, chờ xử lý |
| Error | `--err` | `#B42318` | Lỗi, từ chối, chưa kết nối |
| Info | `--info` | `#175CD3` | Thông tin nghiệp vụ |

### Biến phụ sinh ra từ 14 token trên

Thiết kế dùng thêm 7 biến nền nhạt và nền phụ, không phải token mới mà là dẫn xuất dùng làm nền cho nhãn trạng thái và vùng nhấn:

| Biến CSS | Giá trị (chế độ sáng) | Dùng cho |
|---|---|---|
| `--bg2` | `#EDF0F3` | Nền phụ, nền dòng tiêu đề bảng |
| `--bd2` | `#E8ECF0` | Đường kẻ giữa các dòng trong bảng và danh sách, nhạt hơn `--bd` |
| `--accl` | `#FDF8EE` | Nền vùng nhấn dùng màu Accent |
| `--okl` | `#ECFDF5` | Nền nhãn trạng thái thành công |
| `--warnl` | `#FFFBEB` | Nền nhãn trạng thái cảnh báo |
| `--errl` | `#FEF2F2` | Nền nhãn trạng thái lỗi |
| `--infol` | `#EFF6FF` | Nền nhãn trạng thái thông tin |
| `--pri15` | `rgba(22,78,99,.06)` | Nền rất nhạt khi trỏ chuột vào mục điều hướng |
| `--acc15` | `rgba(181,138,66,.08)` | Nền rất nhạt dùng với Accent |

Quy tắc dùng màu:
- Không viết mã màu trực tiếp trong thành phần. Mọi màu lấy qua biến CSS.
- Màu không bao giờ là phương tiện duy nhất biểu thị trạng thái. Nhãn trạng thái luôn có chữ (ví dụ "Ổn định", "Chậm", "Chưa kết nối"), chấm màu chỉ là dấu hiệu bổ trợ.
- Accent (`--acc`) không dùng cho nút hành động, chỉ dùng điểm nhấn. Mọi hành động chính dùng `--pri`.
- Không gradient trên nền trang, nút hay tiêu đề. Ngoại lệ đã có trong thiết kế: thanh tiến độ `.pb` dùng gradient giữa `--pri` và `--prih`, và ô biểu tượng hệ thống ở góc thanh điều hướng. Không mở rộng thêm ngoại lệ nào.

`[CẦN CHỐT]` Thành phố có bộ nhận diện chính thức cho hệ thống dịch vụ công không? Nếu có, bảng màu trên phải đối chiếu lại. Ai trả lời: Sở Nông nghiệp và Môi trường, phối hợp đơn vị quản lý nhận diện của UBND TP Cần Thơ.

## 8.2. Chế độ tối (dark mode)

**Cách thiết kế đã làm:** đặt thuộc tính `data-theme` với giá trị `light` hoặc `dark` trên cả `html` và `body`. Khai báo biến ở hai bộ chọn: `:root, body, [data-theme="light"], body[data-theme="light"]` cho chế độ sáng và `[data-theme="dark"], body[data-theme="dark"]` cho chế độ tối. Nút chuyển chế độ (`#thm-toggle`) đặt cả hai thuộc tính cùng lúc.

Chế độ tối **không mặc định**. Mặc định là chế độ sáng; chế độ tối chỉ bật khi người dùng chọn.

### Bảng giá trị chế độ tối

| Biến CSS | Chế độ sáng | Chế độ tối | Ghi chú |
|---|---|---|---|
| `--bg` | `#F5F7F8` | `#0f172a` | |
| `--bg2` | `#EDF0F3` | `#0c1322` | |
| `--sf` | `#FFFFFF` | `#1e293b` | |
| `--tx` | `#17212B` | `#f1f5f9` | |
| `--tx2` | `#52606D` | `#94a3b8` | |
| `--tx3` | `#64748B` | `#64748b` | Giữ nguyên |
| `--bd` | `#DDE3E8` | `#334155` | |
| `--bd2` | `#E8ECF0` | `#293548` | |
| `--pri` | `#164E63` | `#2dd4bf` | **Đổi tông, xem ghi chú dưới bảng** |
| `--prih` | `#123D4D` | `#5eead4` | Ở chế độ tối, hover sáng hơn chứ không tối hơn |
| `--pril` | `#EAF3F5` | `rgba(45,212,191,.08)` | |
| `--pri15` | `rgba(22,78,99,.06)` | `rgba(45,212,191,.04)` | |
| `--acc` | `#B58A42` | `#d4a853` | |
| `--accl` | `#FDF8EE` | `rgba(212,168,83,.08)` | |
| `--acc15` | `rgba(181,138,66,.08)` | `rgba(212,168,83,.05)` | |
| `--ok` | `#18794E` | `#34d399` | |
| `--okl` | `#ECFDF5` | `rgba(52,211,153,.1)` | |
| `--warn` | `#A16207` | `#fbbf24` | |
| `--warnl` | `#FFFBEB` | `rgba(251,191,36,.1)` | |
| `--err` | `#B42318` | `#f87171` | |
| `--errl` | `#FEF2F2` | `rgba(248,113,113,.1)` | |
| `--info` | `#175CD3` | `#60a5fa` | |
| `--infol` | `#EFF6FF` | `rgba(96,165,250,.1)` | |

**Ghi chú về Primary ở chế độ tối.** Ở chế độ tối, `--pri` đổi sang tông ngọc `#2dd4bf` chứ không giữ `#164E63`. Lý do: `#164E63` là màu xanh đậm, đặt trên nền tối `#1e293b` thì độ tương phản không đạt, chữ và viền dùng màu này trở nên không đọc được. Đây là quyết định có chủ ý, không phải lỗi đổi màu nhận diện: nhận diện giữ ở chế độ sáng (chế độ mặc định, cũng là chế độ dùng khi in và khi chụp ảnh tài liệu), chế độ tối ưu tiên đọc được.

Hệ quả kỹ thuật đã xử lý trong thiết kế: nút hành động chính (`.bp`) có chữ trắng trên nền `--pri` ở chế độ sáng, nhưng ở chế độ tối nền sáng nên chữ phải đổi sang màu nền tối. Thiết kế dùng quy tắc `[data-theme="dark"] .bp { color: #0f172a }`. Mọi thành phần có chữ trắng trên nền `--pri` phải xử lý tương tự.

Các biến bóng đổ cũng đổi theo chế độ: ở chế độ tối, độ mờ của bóng tăng (`rgba(0,0,0,.3)` thay vì `rgba(0,0,0,.05)`) vì bóng nhạt không nhìn thấy trên nền tối.

## 8.3. Typography

Font: **Be Vietnam Pro**, dự phòng `Inter`, `system-ui`, `sans-serif`. Khai báo một lần trên `body`, không khai báo lại trong thành phần. Không dùng quá hai họ font. Font chữ đơn cách (`.mono`) dùng `SF Mono`, `Consolas`, `monospace` — chỉ cho mã hồ sơ, mã lỗi, mã băm, số tài khoản.

### Thang cỡ chữ thực tế đã dùng

| Vai trò | Cỡ | Cân nặng | Ghi chú |
|---|---|---|---|
| Tiêu đề trang (cổng công dân) | 26–28px | 600–700 | |
| Số liệu lớn trên thẻ chỉ số | 25px | 700 | Luôn kèm `.tn` |
| Tiêu đề trang (cổng quản trị) | 18–20px | 600 | Nhỏ hơn cổng công dân vì thanh tiêu đề mỏng |
| Tiêu đề mục | 14–18px | 600 | Dùng class `.sec` cho mức 14px |
| Nội dung và nhãn trường | 13px | 400–500 | Cỡ nền của cổng công dân và cổng quản trị |
| Nội dung bảng (cổng quản trị) | 11–13px | 400–600 | 11px chỉ dùng ở bảng dày, xem mục 8.7 |
| Chú thích, nhãn phụ | 12px | 400 | |
| Nội dung trên điện thoại | 15–17px tiêu đề, 13–16px nội dung | 400–700 | Xem mục 8.7 |

Quy tắc:
- Dùng `.tn` (`font-variant-numeric: tabular-nums`) cho mọi số: tiền, diện tích, giá đất, số lượng, độ trễ, ngày tháng dạng số. Số thẳng cột là yêu cầu bắt buộc với bảng dữ liệu đất đai, không phải tuỳ chọn.
- Hạn chế viết hoa toàn bộ. Chỉ dùng cho nhãn thẻ chỉ số, kèm `letter-spacing: .04em`.
- Không dùng cân nặng dưới 400.
- Không thêm phụ đề vào mọi tiêu đề. Chỉ thêm khi phụ đề mang thông tin (ví dụ "8 đầu nối với hệ thống bên ngoài · hàng đợi lỗi cần cán bộ xử lý").

## 8.4. Khoảng cách, bán kính bo góc, bóng đổ

**Thang khoảng cách:** 4, 8, 12, 16, 20, 24, 32, 40, 48, 64px. Thiết kế hiện tại có một số giá trị lẻ (11px, 13px, 15px, 18px, 19px, 22px) do tinh chỉnh thị giác từng màn hình. Khi chuyển sang code, **chuẩn hoá về thang trên**, làm tròn tới giá trị gần nhất, trừ khi việc làm tròn phá vỡ căn chỉnh của một bảng cụ thể.

Kích thước thành phần:
| Thành phần | Chiều cao |
|---|---|
| Ô nhập liệu | 40–44px (36px ở bộ lọc dày của cổng quản trị) |
| Nút | 36–44px trên máy tính; 50px trên điện thoại (`.btn`) |
| Dòng bảng | 44–56px trên máy tính; bảng dày của cổng quản trị tối thiểu 40px |
| Thanh điều hướng dọc | 258px (trong khoảng 232–256px của hướng dẫn, làm tròn khi code về 256px). Một số artboard quản trị dùng 260px; thống nhất ở `CC-115` |

**Bán kính bo góc** — giá trị đã dùng, theo tần suất: 6px (phổ biến nhất, dùng cho nhãn trạng thái, ô nhập liệu, mục điều hướng), 8px (thẻ `.cd`, ô biểu tượng), 7px (nút), 10px (thẻ và nút trên điện thoại), 4px và 3px (thành phần nhỏ, thanh tiến độ), 2px (dấu hiệu rất nhỏ). Modal tối đa 12px. 16px và 20px chỉ dùng cho hai thành phần cố ý bo tròn: `.chip` (20px) và `.tabi` (16px) trên bản điện thoại.

Quy tắc: **không biến mọi nút, tab, ô nhập liệu, nhãn thành hình viên thuốc.** Hai ngoại lệ `.chip` và `.tabi` là thành phần của bản điện thoại, nơi bo tròn phục vụ vùng chạm, không phải trang trí.

**Bóng đổ — 3 mức:**

| Biến | Chế độ sáng | Chế độ tối | Dùng cho |
|---|---|---|---|
| `--sh1` | `0 1px 2px rgba(0,0,0,.05)` | `0 1px 2px rgba(0,0,0,.3)` | Thẻ `.cd` ở trạng thái nghỉ |
| `--sh2` | `0 2px 8px rgba(0,0,0,.06), 0 1px 2px rgba(0,0,0,.04)` | `0 2px 8px rgba(0,0,0,.3), 0 1px 2px rgba(0,0,0,.2)` | Nút khi trỏ chuột, thành phần nổi một lớp |
| `--sh3` | `0 4px 16px rgba(0,0,0,.08), 0 1px 3px rgba(0,0,0,.04)` | `0 4px 16px rgba(0,0,0,.35), 0 1px 3px rgba(0,0,0,.2)` | Lớp nổi cao nhất: menu thả xuống, modal |

Ưu tiên viền 1px và đường phân cách hơn bóng đổ. Bóng chỉ để thể hiện phân lớp, không để trang trí. Không bóng nhiều lớp quá 2 lớp, không glow.

## 8.5. Thư viện thành phần

Tên class dưới đây là tên đã dùng trong 58 màn hình. Khi chuyển sang component thật, giữ nguyên ý nghĩa, đổi tên theo quy ước của codebase nếu cần, nhưng không đổi hành vi.

### Thẻ

| Class | Công dụng | Biến thể | Trạng thái |
|---|---|---|---|
| `.cd` | Thẻ chứa một khối nội dung: nền `--sf`, viền 1px `--bd`, bo 8px, bóng `--sh1` | Thêm `border-left: 3px solid` màu ngữ nghĩa để đánh dấu khối cảnh báo (ví dụ khối "Hai đầu nối còn thiếu" dùng viền trái `--err`) | Không có trạng thái tương tác. Thẻ không phải là nút. |

Quy tắc: **không biến mọi thành phần thành thẻ, không lồng thẻ trong thẻ.** Bảng dữ liệu đặt trực tiếp trong một `.cd`, từng dòng không phải một thẻ riêng. Danh sách khoá-giá trị dùng `.lb`/`.vl`, không dùng một thẻ cho mỗi trường.

### Nhãn trạng thái

| Class | Công dụng |
|---|---|
| `.bd` | Nhãn trạng thái nền: `display:inline-flex`, cao 3px/10px padding, bo 6px, cỡ 12px, cân nặng 600 |
| `.bd-ok` | Nền `--okl`, chữ `--ok`. Trạng thái đạt, ổn định, đã hoàn thành |
| `.bd-w` | Nền `--warnl`, chữ `--warn`. Chờ xử lý, chậm, cần rà soát |
| `.bd-e` | Nền `--errl`, chữ `--err`. Lỗi, từ chối, chưa kết nối, đã khoá |
| `.bd-i` | Nền `--infol`, chữ `--info`. Thông tin nghiệp vụ, trạng thái trung tính đang diễn ra |

Quy tắc: nhãn trạng thái luôn chứa chữ. Không dùng nhãn chỉ có màu. Một dòng bảng không quá hai nhãn. Không dùng nhãn để trang trí tiêu đề.

### Số và mã

| Class | Công dụng |
|---|---|
| `.tn` | `font-variant-numeric: tabular-nums`. Bắt buộc với mọi số trong bảng, thẻ chỉ số và báo cáo |
| `.mono` | Font đơn cách. Dùng cho mã hồ sơ (`CT-NK-025-148`), mã lỗi (`e_mismatch_owner`), mã băm, số tài khoản, địa chỉ IP |

### Bảng

| Class | Công dụng | Trạng thái |
|---|---|---|
| `.tr` | Dòng bảng. Chuyển tiếp 0,15s; khi trỏ chuột đổi nền sang `--pril` | Nghỉ, trỏ chuột. Khi dòng được chọn, dùng nền `--pril` cố định |

Quy tắc bảng: tiêu đề cột nền `--bg`, chữ 12px `--tx3` cân nặng 600. Văn bản căn trái, số căn phải. Đường kẻ giữa các dòng dùng `--bd2` chứ không `--bd`. Tiêu đề dính (sticky) khi bảng dài. Phải có trạng thái đang tải, trạng thái rỗng và trạng thái lỗi — ba trạng thái này chưa xuất hiện trong bản thiết kế tĩnh, lập trình viên phải bổ sung. Hiển thị tổng số bản ghi ("Hiển thị 6 / 2.418 sự kiện"). Hạn chế nút hành động trên từng dòng, tối đa một nút chính.

### Bước và tab

| Class | Công dụng | Trạng thái |
|---|---|---|
| `.sn` | Mục điều hướng trong thanh dọc cổng quản trị: cao 9px/14px padding, bo 6px, 13px, cân nặng 500, chữ `--tx2` | Nghỉ; trỏ chuột (nền `--pri15`, chữ `--tx`); `.sn.on` đang chọn (nền `--pril`, chữ `--pri`, cân nặng 600) |
| `.tb` | Tab ngang trong một trang: padding 10px/3px, 13px, cân nặng 600, viền dưới 2px trong suốt | Nghỉ (chữ `--tx3`); `.tb.on` đang chọn (chữ `--pri`, viền dưới `--pri`) |
| `.chip` | Nút lọc dạng viên trên bản điện thoại: bo 20px, viền 1px `--bd`, 14px | Nghỉ; `.chip.on` đang chọn (nền `--pril`, viền `--pri`, chữ `--pri`, cân nặng 600) |

### Thanh tab dưới của bản điện thoại

| Class | Công dụng |
|---|---|
| `.tab` | Một trong 5 tab: xếp dọc biểu tượng và chữ, chữ 12px trên artboard (trái sàn 13px của mục 8.7; khung giao diện dùng 13px, chờ `CC-114`), `flex:1` chia đều chiều ngang. `.tab.on` đổi chữ sang `--pri`, cân nặng 700 |
| `.tabi` | Ô chứa biểu tượng của tab: 54×30px, bo 16px. `.tab.on .tabi` có nền `--pril` để chỉ tab đang chọn |
| `.tabb` | Dấu hiệu số việc chưa xử lý trên tab: tối thiểu 18px, bo 9px, nền `--err`, chữ trắng 12px, viền 2px màu `--sf` để tách khỏi biểu tượng |

5 tab: Trang chủ, Tra cứu, Thửa đất, Hồ sơ, Tài khoản. Chiều cao vùng chạm của mỗi `.tab` phải đạt tối thiểu 44px kể cả phần đệm, xem mục 8.8.

### Điều khiển khác

| Class | Công dụng | Biến thể, trạng thái |
|---|---|---|
| `.sw` | Công tắc bật/tắt: 34×19px, bo 10px, có chấm tròn trắng 15px | `.sw.on` nền `--ok`, chấm bên phải; `.sw.off` nền `--bd`, chấm bên trái. Phải có nhãn chữ bên cạnh, không dùng công tắc không nhãn |
| `.pb` | Thanh tiến độ: cao 6px, bo 3px, nền `--bd`, phần đã hoàn thành dùng gradient `--pri` → `--prih` | Phải kèm số phần trăm hoặc tỷ lệ dạng chữ bên cạnh |
| `.lb` | Nhãn của một trường trong danh sách khoá-giá trị: 12px, `--tx3`, lề dưới 4px | |
| `.vl` | Giá trị của trường: 13px, `--tx`, cân nặng 500 | |
| `.sec` | Tiêu đề mục trong thẻ: 14px, cân nặng 600, `--tx` | |
| `.btn` | Nút trên bản điện thoại: cao 50px, bo 10px, 16px, cân nặng 600 | `.btn-p` nền `--pri` chữ trắng (hành động chính); `.btn-s` nền `--sf`, viền `--bd`, chữ `--tx2` (hành động phụ) |
| `.scrollx` | Vùng cuộn ngang đã ẩn thanh cuộn (`scrollbar-width: none`). Dùng cho dải `.chip` và bảng rộng trên điện thoại | Phải có dấu hiệu thị giác cho biết còn nội dung bên phải (phần tử bị cắt một nửa hoặc lớp mờ ở mép), không được ẩn thanh cuộn mà không có dấu hiệu nào |

Nút trên máy tính dùng hai class song song với `.btn-p`/`.btn-s` của bản điện thoại: `.bp` (hành động chính, nền `--pri`, chữ trắng, hover sang `--prih` kèm `--sh2`) và `.bs` (hành động phụ, nền `--sf`, viền `--bd`, chữ `--tx2`, hover đổi viền và chữ sang `--pri`). Khi chuyển sang code, hợp nhất `.bp`/`.btn-p` và `.bs`/`.btn-s` thành một component Button có thuộc tính kích thước, chứ không giữ bốn class.

### Biểu tượng

Bộ biểu tượng: Lucide (hoặc một bộ thống nhất). Cỡ 13, 14, 15, 16, 18, 20, 24px; thiết kế dùng nhiều nhất 14px, 15px và 18px, với `stroke-width` 2 đến 2,2. Chỉ dùng biểu tượng hỗ trợ chức năng. Nút chỉ có biểu tượng phải có tooltip và nhãn cho trình đọc màn hình. **Không đặt biểu tượng cạnh mọi tiêu đề. Không đặt biểu tượng trong ô vuông nền pastel. Không dùng emoji thay biểu tượng.**

## 8.6. Checklist rà soát giao diện — Anti AI Slop

Đây là **tiêu chí nghiệm thu**, không phải gợi ý. Mỗi màn hình phải qua checklist này trước khi được coi là xong. Nội dung chép lại đầy đủ các điều cấm từ hướng dẫn thiết kế của chủ đầu tư, chuyển thành dạng rà soát.

### A. Màu sắc và hiệu ứng

| # | Điều cấm | Đạt / Không đạt |
|---|---|---|
| A1 | Không dùng gradient tím – xanh dương mặc định của sản phẩm AI | |
| A2 | Không dùng gradient tràn lan trên nền, nút hoặc tiêu đề | |
| A3 | Không glassmorphism, không backdrop blur | |
| A4 | Không neon, không decorative glow | |
| A5 | Không bóng đổ quá lớn hoặc nhiều lớp | |
| A6 | Không dùng màu trang trí thiếu ý nghĩa chức năng | |
| A7 | Không mặc định chế độ tối | |

### B. Bố cục

| # | Điều cấm | Đạt / Không đạt |
|---|---|---|
| B1 | Không biến mọi thành phần thành thẻ | |
| B2 | Không lồng thẻ trong thẻ khi không cần | |
| B3 | Không lạm dụng Bento Grid | |
| B4 | Không xếp hàng loạt thẻ chỉ số giống nhau | |
| B5 | Không dùng khoảng trắng quá lớn làm giảm mật độ thông tin | |
| B6 | Không để hero chiếm toàn màn hình | |
| B7 | Không căn giữa mọi nội dung, không đối xứng máy móc | |
| B8 | Không áp dụng cùng một layout cho mọi màn hình nghiệp vụ | |

### C. Thành phần giao diện

| # | Điều cấm | Đạt / Không đạt |
|---|---|---|
| C1 | Không bo góc quá lớn | |
| C2 | Không biến mọi nút, tab, ô nhập liệu, nhãn thành hình viên thuốc | |
| C3 | Không đặt biểu tượng trang trí cạnh mọi tiêu đề | |
| C4 | Không đặt biểu tượng trong ô vuông nền pastel | |
| C5 | Không lạm dụng nhãn, thẻ phân loại, nhãn chữ | |
| C6 | Không dùng emoji thay biểu tượng chức năng | |
| C7 | Không dùng minh hoạ 3D, robot, nhân vật AI, hình khối trừu tượng không liên quan | |
| C8 | Không thêm biểu đồ, chỉ số hoặc tiện ích chỉ để lấp đầy giao diện | |

### D. Nội dung

| # | Điều cấm | Đạt / Không đạt |
|---|---|---|
| D1 | Không dùng câu marketing sáo rỗng: "Kiến tạo tương lai", "Nâng tầm trải nghiệm", "Bứt phá giới hạn" và tương tự | |
| D2 | Không thêm phụ đề vào mọi tiêu đề | |
| D3 | Ưu tiên thuật ngữ tiếng Việt dễ hiểu | |
| D4 | Không tạo số liệu giả | |
| D5 | Không có nút không hoạt động | |
| D6 | Không có chức năng không gắn nghiệp vụ thực tế | |
| D7 | Không tự thêm trợ lý AI hoặc chatbot | |

### E. Rà soát tổng thể từng màn hình

| # | Tiêu chí | Đạt / Không đạt |
|---|---|---|
| E1 | Giao diện không giống SaaS template sinh tự động | |
| E2 | Không có thành phần trang trí vô ích | |
| E3 | Không lạm dụng thẻ, nhãn, biểu tượng, bo góc | |
| E4 | Màu sắc nhất quán | |
| E5 | Người dùng nhận biết ngay tác vụ chính | |
| E6 | Mật độ thông tin phù hợp nghiệp vụ đất đai | |
| E7 | Các thành phần tương tác hoạt động thực tế | |
| E8 | Đã loại bỏ thành phần dư thừa | |
| E9 | Thông tin pháp lý và trạng thái xác minh chính xác | |
| E10 | Đủ chuyên nghiệp để phục vụ chính quyền và người dân | |

### F. Điều cấm bổ sung ở tầng triển khai

| # | Điều cấm | Đạt / Không đạt |
|---|---|---|
| F1 | Không inline style tuỳ tiện; mọi giá trị lấy từ token | |
| F2 | Không component trùng lặp | |
| F3 | Không thêm thư viện chỉ để trang trí | |
| F4 | Không hardcode danh mục hành chính, quy hoạch, trạng thái nghiệp vụ | |
| F5 | Không thay dữ liệu thật bằng dữ liệu giả khi đã có API; dữ liệu minh hoạ phải đánh dấu rõ | |
| F6 | Mọi nút, bộ lọc, phân trang, tab, biểu mẫu hoạt động đúng | |
| F7 | Phân quyền thực thi ở backend, không chỉ ẩn trên giao diện | |
| F8 | Không tự tạo quốc huy, con dấu, logo cơ quan hoặc thông tin bảo trợ chưa xác thực | |
| F9 | Không suy diễn pháp lý hoặc quy hoạch từ hình ảnh bản đồ | |
| F10 | Không tự tạo trạng thái xác minh pháp lý, đủ điều kiện chuyển nhượng hoặc giao dịch thành công khi chưa được xác nhận | |

Nguyên tắc chốt khi còn do dự: nếu một thành phần không hỗ trợ nhận diện, điều hướng, truyền đạt thông tin hoặc thực hiện nghiệp vụ, thì bỏ nó đi.

## 8.7. Khác biệt có chủ ý giữa ba cổng

Ba cổng cùng dùng một bộ token nhưng khác nhau về mật độ thông tin và cỡ chữ. Khác biệt này là **quyết định có chủ ý**, không phải thiếu nhất quán.

| | Cổng công dân (máy tính) | Bản điện thoại | Cổng quản trị |
|---|---|---|---|
| Khung thiết kế | 1280–1440px | 390px | 1440px, desktop-first |
| Cỡ chữ sàn | **12px** | **13px** | **11px** ở bảng dày, 12px ở phần còn lại |
| Cỡ chữ nội dung | 13–14px | 15–16px | 12–13px |
| Tiêu đề trang | 26–28px | 21–25px | 18–20px |
| Chiều cao dòng bảng | 44–56px | Không dùng bảng; dùng thẻ danh sách | 40px ở bảng dày |
| Mật độ | Trung bình. Ưu tiên đọc và đối chiếu | Thấp. Một việc một màn hình | Cao. Nhiều dòng trên một màn hình |
| Điều hướng | Thanh ngang 6 mục | Thanh tab dưới 5 tab | Thanh dọc 258px, 11 mục + Cài đặt |
| Vùng chạm tối thiểu | Không áp dụng (chuột) | 44px | Không áp dụng (chuột) |

**Lý do cổng quản trị để 11px ở bảng dày.** Cán bộ xác thực xử lý nhiều hồ sơ trong một phiên làm việc và cần thấy nhiều dòng cùng lúc để đối chiếu, lọc và phân công. Cán bộ dùng màn hình lớn tại cơ quan, không dùng điện thoại. Nâng cỡ chữ bảng từ 11px lên 13px làm giảm số dòng nhìn thấy khoảng một phần ba, buộc cán bộ cuộn nhiều hơn và tăng thời gian xử lý mỗi hồ sơ. Màn hình Hồ sơ giao dịch, Người dùng và phân quyền, Nhật ký kiểm toán là những màn hình chịu ảnh hưởng nhất.

**Rủi ro của quyết định này.** Nếu thành phố áp một chuẩn tiếp cận chung cho cả cổng công dân và cổng quản trị (ví dụ yêu cầu cỡ chữ tối thiểu 14px theo một tiêu chuẩn tiếp cận thống nhất cho hệ thống thông tin của cơ quan nhà nước), thì:
- Cỡ chữ bảng cổng quản trị phải nâng lên, và **các bảng sẽ phải bớt cột** để vừa chiều ngang. Việc bớt cột là thay đổi thiết kế nghiệp vụ, không chỉ là thay đổi CSS: phải quyết định cột nào chuyển vào chi tiết hồ sơ, cột nào chuyển thành cột tuỳ chọn người dùng tự bật.
- Chi phí làm lại rơi vào các màn hình bảng nhiều cột: Hồ sơ giao dịch, Ngăn chặn và hạn chế quyền, Quản lý thửa đất và hồ sơ pháp lý, Tài chính và đặt cọc, Người dùng và phân quyền, Nhật ký kiểm toán.

`[CẦN CHỐT]` Thành phố có áp chuẩn cỡ chữ và tiếp cận chung cho cả cổng công dân và cổng quản trị, hay cho phép cổng quản trị theo chuẩn công cụ nội bộ? Nếu áp chung thì cỡ chữ tối thiểu là bao nhiêu? Ai trả lời: Sở Nông nghiệp và Môi trường, tham vấn đơn vị thẩm định hệ thống thông tin của thành phố. Phải chốt **trước** khi bắt đầu lập trình cổng quản trị, vì quyết định này ảnh hưởng số cột của mọi bảng.

Bản thiết kế điện thoại đã được rà soát và nâng về sàn 13px. Trong phần nội dung của 15 tệp thiết kế điện thoại nay còn **đúng một chỗ dùng 12px**: badge đếm số lớp bản đồ trên màn hình Bản đồ đất đai, theo đúng mẫu badge của thanh tab dưới trong tệp dùng chung. Khi lập trình, giữ sàn 13px cho mọi nội dung và chỉ cho phép ngoại lệ với badge đếm số.

## 8.7a. Trạng thái "đang phát triển"

Dùng cho chức năng đã có trên thiết kế để thể hiện lộ trình nhưng **ngoài phạm vi giai đoạn
1**, hiện áp cho ba khối trí tuệ nhân tạo trên 8 màn hình (xem quyết định QĐ-2).

| Class | Dùng cho |
|---|---|
| `.wip` | Khối đang phát triển, dạng thẻ |
| `.wip-in` | Biến thể nằm trong một dòng, dùng ở chân trang |
| `.bd.bd-n` | Nhãn trạng thái, nội dung cố định "Đang phát triển", có một chấm tròn rỗng |
| `.wip-ic` `.wip-ti` `.wip-tx` `.wip-sc` | Icon, tiêu đề, mô tả, dòng phạm vi trong khối |

```css
.bd-n{background:var(--bg2);color:var(--tx3);border:1px solid var(--bd2)}
.bd-n i{display:block;width:6px;height:6px;border-radius:50%;border:1.5px solid currentColor}
.wip{background:var(--bg);border:1px dashed var(--bd2);border-radius:8px;box-shadow:none;
     cursor:default;pointer-events:none}
.wip-in{display:inline-flex;align-items:center;gap:8px;cursor:default;pointer-events:none}
.wip *,.wip-in *{cursor:default}
.wip-ic{display:inline-flex;align-items:center;justify-content:center;flex-shrink:0;
        color:var(--tx3);opacity:.55}
.wip-ti{font-size:14px;font-weight:600;color:var(--tx3)}
.wip-tx{font-size:13px;color:var(--tx3);line-height:1.6}
.wip-sc{font-size:12px;color:var(--tx3);line-height:1.5}
```

Bản điện thoại ghi đè bốn giá trị để giữ sàn 13px: `.wip{border-radius:10px}`,
`.wip-ti{font-size:15px}`, `.wip-tx{font-size:13px}`, `.wip-sc{font-size:13px}`.

### Sáu quy tắc bắt buộc khi dùng

Đây là tiêu chí nghiệm thu, không phải khuyến nghị.

1. **Không có bất kỳ con số nào trong khối.** Không tên mô hình, không tỷ lệ chính xác,
   không khoảng giá ước tính, không số bản ghi đã xử lý. Khối mô tả **chức năng sẽ làm gì**,
   không mô tả nó làm tốt đến đâu. Lý do: con số đặt cạnh nhãn đang phát triển vẫn bị đọc
   thành cam kết nghiệm thu. Ngoại lệ duy nhất là chữ số trong chính câu bắt buộc ở quy tắc 4.
2. **Nhãn dùng `.bd.bd-n`**, nội dung đúng chữ "Đang phát triển", không mỗi màn một kiểu.
3. **Không thao tác được**: không `<button>`, `<a>`, `<input>`, `<select>`, không `onclick`,
   không `cursor:pointer`. Khối đặt `pointer-events:none`.
4. **Dòng phạm vi là đúng câu "Ngoài phạm vi giai đoạn 1."** Không viết "sắp ra mắt",
   không hẹn quý hay năm khi chưa có mốc chính thức.
5. **Phân biệt bằng mắt với khối đang chạy**: nền `var(--bg)` thay vì `var(--sf)`, viền nét
   đứt, bỏ bóng đổ. Khối đang chạy luôn nền bề mặt, viền liền, có bóng.
6. **Không hạ `opacity` lên chữ.** Làm mờ bằng màu chữ `var(--tx3)` và nền lùi. Hạ độ mờ
   lên chữ sẽ đẩy tương phản xuống dưới ngưỡng tiếp cận. `opacity` chỉ dùng cho icon, vì
   icon ở đây là trang trí, không chở thông tin.

### Khi nào gỡ khối

Khi chức năng vào phạm vi và chạy được thật: thay `.wip` bằng thẻ `.cd` thường, bỏ nhãn,
bỏ dòng phạm vi, và nối vào dữ liệu thật. Không để một khối vừa có nhãn đang phát triển
vừa hiển thị số liệu thật.

## 8.8. Tiếp cận (accessibility)

Mục tiêu: WCAG 2.2 mức AA.

**Tương phản tối thiểu.** Chữ thường (dưới 18,66px đậm hoặc dưới 24px thường) cần tỷ lệ tương phản tối thiểu 4,5:1 với nền. Chữ lớn và thành phần đồ hoạ cần tối thiểu 3:1. Viền ô nhập liệu và dấu hiệu trạng thái cần tối thiểu 3:1.

Hệ quả cần kiểm tra khi lập trình:
- `--tx3` (`#64748B`) trên `--sf` (`#FFFFFF`) đạt khoảng 4,8:1 — đạt cho chữ thường, nhưng ở cỡ 11px và 12px vẫn phải kiểm lại bằng công cụ đo thực tế.
- `--tx3` trên `--bg` (`#F5F7F8`) có tương phản thấp hơn so với trên `--sf`. Không dùng `--tx3` trên `--bg` cho thông tin quan trọng.
- Chữ trắng trên `--pri` (`#164E63`) đạt tương phản cao; chữ trắng trên `--acc` (`#B58A42`) không đạt — **không dùng chữ trắng trên nền Accent.**
- Ở chế độ tối, chữ `--pri` (`#2dd4bf`) trên `--sf` (`#1e293b`) phải kiểm lại; đây chính là lý do Primary đổi tông ở chế độ tối.
- Mọi nhãn trạng thái `.bd-*` phải kiểm tương phản cặp chữ/nền ở cả hai chế độ.

**Vùng chạm.** Trên điện thoại, mọi phần tử bấm được có vùng chạm tối thiểu 44×44px, kể cả phần đệm trong suốt. Áp dụng cho: 5 tab của thanh tab dưới, `.chip`, nút "Sửa" trong danh sách, liên kết trong văn bản dài, nút đóng của lớp nổi. Khoảng cách giữa hai vùng chạm liền nhau tối thiểu 8px.

**Không dùng màu một mình để truyền nghĩa.** Mọi trạng thái phải có chữ kèm theo. Chấm màu tròn 9px trên bảng trạng thái đầu nối là dấu hiệu bổ trợ cho nhãn chữ "Ổn định", "Chậm", "Chưa kết nối", không thay thế nhãn. Trong biểu đồ, phân biệt các chuỗi dữ liệu bằng nhãn trực tiếp hoặc kiểu đường, không chỉ bằng màu.

**Nhãn cho trường biểu mẫu.** Nhãn luôn hiển thị, không dùng placeholder thay nhãn. Mỗi ô nhập liệu có `label` gắn đúng `id`. Trường bắt buộc được đánh dấu rõ bằng chữ, không chỉ bằng dấu sao màu đỏ. Thông báo lỗi đặt ngay tại trường bị lỗi, có nội dung chữ nêu cách sửa, và được gắn với trường qua `aria-describedby`. Validation thất bại không được xoá dữ liệu người dùng đã nhập. Có cảnh báo khi rời trang mà chưa lưu.

**Thứ tự tiêu điểm.** Thứ tự tiêu điểm theo thứ tự đọc của trang, không nhảy. Vòng tiêu điểm (focus ring) luôn nhìn thấy, không bị `outline: none`, tương phản tối thiểu 3:1 với nền. Mọi thao tác làm được bằng chuột phải làm được bằng bàn phím, kể cả: chọn dòng bảng, mở chi tiết hồ sơ, thao tác trên bản đồ (phải có đường thay thế bằng bàn phím hoặc bằng danh sách cho mọi thông tin chỉ có trên bản đồ). Lớp nổi và modal giữ tiêu điểm bên trong, đóng được bằng phím Esc, và trả tiêu điểm về đúng phần tử đã mở nó. Có liên kết bỏ qua điều hướng (skip link) ở đầu mỗi trang.

**Khác.** Hạn chế animation; tôn trọng `prefers-reduced-motion`. Chuyển tiếp trong thiết kế hiện tại đều ngắn (0,15–0,2s), đạt yêu cầu. Nội dung tiếng Việt có dấu đầy đủ, khai báo `lang="vi"` trên `html`. Hỗ trợ người cao tuổi và người ít kinh nghiệm công nghệ: tránh thuật ngữ kỹ thuật trên cổng công dân, giải thích lý do khi hệ thống từ chối hoặc yêu cầu bổ sung.

`[CẦN CHỐT]` Hệ thống có phải đạt kiểm định tiếp cận của một đơn vị bên ngoài không, và theo tiêu chuẩn nào? Ai trả lời: Sở Nông nghiệp và Môi trường. Câu trả lời quyết định có cần đưa hạng mục kiểm định tiếp cận vào tiêu chí nghiệm thu ở [kế hoạch](11-ke-hoach.md) hay không.
