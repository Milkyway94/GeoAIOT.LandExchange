# Nghiệm thu phần ứng dụng di động — Mốc 4 (V4-mobile, "làm sau cùng")

Ngày: 17/12/2026. Phạm vi: phần mobile còn lại của V4 lần 2 (`reports/V4-lan-2.md` mục G-02), sau khi Mốc 4 đã ĐẠT và hợp nhất `main`.
Nhánh: `v4/mobile` (tách từ `main` `aaa8a74`). Chỉ đọc/kiểm, ghi vào `reports/`.

## Kết luận: **ĐẠT** (phần mobile)

Không có lỗi chặn cho phạm vi đã kiểm. Các lệnh (chạy trong `mobile/`):

| Bước | Lệnh | Kết quả |
|---|---|---|
| Cài gói | `npm ci` | exit 0 |
| Kiểu | `npm run typecheck` | exit 0 |
| Lint | `npm run lint` (`expo lint --max-warnings 0`) | `TC_OK`/`LINT_OK`, exit 0 |
| Test | `npx jest --clearCache && npm test` | `Test Suites: 8 passed, 8 total`, `Tests: 79 passed, 79 total` |
| Đóng gói Android | `npm run bundle:android` | exit 0 (`dist/android`) |
| Đóng gói iOS | `npm run bundle:ios` | exit 0 (`dist/ios`) |
| Web export (bộ biến mẫu) | `set -a; . env/trien-khai-mau.env; set +a; npm run export:web` | exit 0 (`dist/web`); `grep -rl "Cần Thơ" dist/web` = 0 tệp; `Tỉnh Giả Lập` = 1 tệp |
| Ảnh màn hình | Playwright chromium 1.55.1, khung 390×844, MSW giả lập (export `EXPO_PUBLIC_API_MOCKING=enabled`) | 15 ảnh `reports/screens/V4-mobile/M-*.png` |

Đăng nhập khi chụp: màn `M-Login` bấm nút "Đăng nhập bằng VNeID" → MSW đóng vai Keycloak/VNeID (`code: gia-lap`) → phiên trong bộ nhớ → 7 màn cần phiên chụp sau đăng nhập (M-CitizenDashboard, M-MyParcels, M-SubmitTransaction, M-CitizenCaseDetail, M-Payment, M-Complaints, M-Account).

## 15 ảnh và nội dung xác nhận

| Ảnh | Route | Xác nhận (text đầu trang) |
|---|---|---|
| M-Main | `/` | "Sàn giao dịch đất đai Tỉnh Giả Lập", "6 phường, xã", "— giao dịch", "— đã số hoá", nhãn "Dữ liệu giả lập" |
| M-Login | `/dang-nhap` | chỉ nút VNeID, "Không có đăng nhập bằng mật khẩu" |
| M-Search | `/tra-cuu` | "2 thửa đất", "Dữ liệu giả lập" |
| M-MapSearch | `/ban-do` | "Bản đồ đất đai", bản đồ 12/17 thửa (lưới, không nền tile) |
| M-PropertyDetail | `/tin/<id>` | "Chi tiết thửa đất · GL-HP-0001 · Đã xác minh" |
| M-CitizenDashboard | `/tong-quan` | "Chào Nguyễn Văn A", 4 việc cần làm, YCCTDL hạn 72 giờ |
| M-MyParcels | `/thua-dat-cua-toi` | "Thửa đất của tôi", tổng 4 thửa |
| M-SubmitTransaction | `/ho-so/tao` | "Bước 1/5 · Thửa đất và hình thức" |
| M-CitizenCaseDetail | `/ho-so/GL-HS-0001` | "Chuyển nhượng · Phường Hưng Phú · Đang xác thực pháp lý" |
| M-Payment | `/ho-so/GL-HS-0001/thanh-toan` | "Nộp nghĩa vụ tài chính · Các khoản phải nộp" |
| M-LandPriceLookup | `/gia-dat` | "Tra cứu giá đất" |
| M-Guide | `/huong-dan` | "Hướng dẫn và thủ tục" |
| M-Complaints | `/phan-anh` | "Phản ánh và khiếu nại" |
| M-Account | `/tai-khoan` | "Tài khoản · Nguyễn Văn A · Đã xác thực qua VNeID mức 2" |
| M-Legal | `/dieu-khoan` | "Điều khoản và chính sách" |

## Chỗ lệch artboard (G, không chặn)

- **M-Login:** bỏ "Chữ ký số / USB Token" và "Cổng Dịch vụ công quốc gia" của artboard vì trái luật 4 (chỉ VNeID).
- **M-Main:** ô "giao dịch" và "đã số hoá" hiện "—" (chưa có nguồn số liệu, D-07/CC-39); số "6 phường, xã" lấy từ dữ liệu giả lập (`Tỉnh Giả Lập`).
- **M-MapSearch:** chưa có nền bản đồ (lưới + ghim SVG); chú giải "Vùng quy hoạch" bỏ; ghim có thể chồng ở mức thu phóng mặc định (MOB-04).
- **M-SubmitTransaction:** chỉ làm bước 1–2; bước 3–5 và thế chấp/cho thuê mở trên cổng web (MOB-02).
- **M-CitizenCaseDetail:** nút "Gọi" chỉ hiện khi API trả `handling_agency.phone` hợp lệ (T4.18); "Dự kiến hoàn thành" thay bằng hạn bước hiện tại.
- **M-Complaints:** thiếu "Tài liệu kèm theo" và "Lưu nháp" (CC-230).
- **M-Account:** thông tin liên hệ chỉ xem; bỏ "Lịch sử tra cứu" (không có nguồn).
- **M-Guide:** tab "Câu hỏi thường gặp" và "Điểm tiếp nhận" hiện trạng thái rỗng (chưa có endpoint — CC-132).
- **Dữ liệu giả lập:** nhãn "Dữ liệu giả lập" hiện trên các khối dữ liệu mẫu; tên địa phương theo bộ biến (bản mẫu: "Tỉnh Giả Lập").

## Luật cứng (CLAUDE.md) liên quan

- 4: đăng nhập chỉ VNeID (màn M-Login chỉ có một nút VNeID, không form mật khẩu/đăng ký).
- 8: không có ô tải giấy tờ nhân thân (M-SubmitTransaction không có mục tải CCCD/hộ khẩu).
- 6: không hiện mã ghi mốc giả; nơi chưa có xác nhận hiện trạng thái chờ (test Jest có kiểm).
- 1: dùng "phường, xã" (không có quận/huyện trong màn đã chụp).
- 7: từ chối `rejected` khác `returned` trong danh sách hồ sơ (M-CitizenDashboard: "Bị từ chối", "Chờ bổ sung").

## Ghi chú kỹ thuật

- Mỗi lần export/bundle cần `--clear` (Metro cache) — các script `bundle:*` và `export:web` trong `package.json` đã có `--clear` (T4.28).
- Jest cần `npx jest --clearCache` trước lần chạy lạnh; `testTimeout` 20000 ms đã đặt (T4.33). Lần chạy này đạt 79/79.
- Ảnh chụp với bộ biến `env/trien-khai-mau.env`; chạy với `env/can-tho.env` sẽ hiện tên địa phương Cần Thơ (theo cấu hình bản triển khai).
