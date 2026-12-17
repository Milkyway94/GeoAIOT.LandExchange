# Nghiệm thu phần ứng dụng di động — Mốc 4 (T4.41, V4-mobile)

Ngày: 17/12/2026. Phạm vi: phần mobile còn lại của V4 lần 2 (`reports/V4-lan-2.md` mục G-02).
Nhánh `v4/mobile`, nền `aaa8a74` (HEAD trước khi ghi: `b44bce6`; worktree tách từ `main`, đã có
`aaa8a74`). Chỉ đọc/kiểm; chỉ ghi `reports/V4-mobile.md` và `reports/screens/V4-mobile/*.png`; không push.

## Kết luận: **KHÔNG ĐẠT** (phần mobile)

Còn 3 lỗi chặn ở T4.6 (`mobile/`): một lỗi nghiệp vụ ở M-SubmitTransaction và hai nhóm tiêu chí
M-18 / 11.6 D2 (vùng chạm 44px, cỡ chữ sàn 13px). Không có vi phạm luật cứng 1–12 trong 15 màn
đã chụp và không phát hiện lỗi hợp đồng mới.

### Lỗi chặn (đều do T4.6 — `mobile/`)

**L1 — M-SubmitTransaction bước 2: "Phí và thuế tạm tính" đứng yên sau khi khai giá và lưu.**
Sau khi nhập giá 3.950.000.000 đồng và bấm "Lưu và kiểm tra điều kiện", khối so giá cập nhật
(`Bạn khai 3,95 tỷ | Bảng giá × K 4,06 tỷ | Chênh −2,6%`) nhưng khối "Phí và thuế tạm tính" vẫn
hiển thị số tính từ lúc giá còn trống: `Thuế thu nhập cá nhân 0 | Phí thẩm định 500.000 |
Phí đăng ký biến động 350.000 | Lệ phí trước bạ 0 | Phần bạn nộp 850.000` (vẫn y nguyên sau 38 s).
Nguyên nhân: `mobile/src/features/submit/SubmitParts.tsx:76` dùng `queryKey: ["fee-estimate", caseId]`
(không gồm giá/version), còn `mobile/src/features/submit/SubmitScreen.tsx:117-121` chỉ
`invalidateQueries({ queryKey: ["case-draft", detail.id] })` và gọi `precheck`, không invalidate
`["fee-estimate", detail.id]`; `staleTime` 30 s nên không tự tải lại. số liệu tạm tính vì vậy
không phản ánh giá vừa khai (artboard M-SubmitTransaction: 79.000.000 / 19.750.000 / 79.850.000).

Tái hiện (chạy tại gốc repo; `mobile/dist/web` từ `export:web` với `env/trien-khai-mau.env`):

```bash
python3 -m http.server 18090 --directory mobile/dist/web &
cat > /tmp/repro-mobile.mjs <<'EOF'
import { createRequire } from 'module';
const require = createRequire(process.cwd() + '/web/package.json');
const { chromium } = require('@playwright/test');
const b = await chromium.launch();
const p = await (await b.newContext({ viewport: { width: 390, height: 844 }, locale: 'vi-VN', timezoneId: 'Asia/Ho_Chi_Minh' })).newPage();
const base = process.argv[2];
await p.goto(base + '/');
await p.getByTestId('tab-account').click();
await p.getByRole('button', { name: 'Đăng nhập bằng VNeID' }).click();
await p.getByTestId('login-vneid').click();
await p.locator('[data-testid="screen-account"]:visible').last().waitFor();
await p.locator('[data-testid="tab-parcels"]:visible').last().click();
await p.getByTestId('submit-032-GL-2025').click();
await p.getByTestId('type-Chuyển nhượng').click();
await p.getByTestId('submit-step1').click();
await p.getByTestId('submit-price').fill('3950000000');
await p.getByTestId('submit-save').click();
await p.getByTestId('price-check').waitFor();
await p.waitForTimeout(2000);
console.log('PRICE:', (await p.getByTestId('price-check').innerText()).replace(/\n/g, ' | '));
console.log('FEES :', (await p.getByTestId('fee-estimate').innerText()).replace(/\n/g, ' | '));
await b.close();
EOF
node /tmp/repro-mobile.mjs http://127.0.0.1:18090
```

Kết quả nguyên văn:

```
PRICE: Giá hợp lệ so với bảng giá đất | Bạn khai | 3,95 tỷ | Bảng giá × K | 4,06 tỷ | Chênh | −2,6% | Giá khai hợp lệ so với bảng giá đất nhân hệ số K (giả lập).
FEES : Phí và thuế tạm tính | Thuế thu nhập cá nhân | 0 | Phí thẩm định | 500.000 | Phí đăng ký biến động | 350.000 | Lệ phí trước bạ | 0 | Phần bạn nộp | 850.000
```

**L2 — Vùng chạm dưới 44×44px (M-18; 11.6 D2; docs/08 mục 8.8).**
Đo bằng Playwright trên bản export web (bộ chọn `[role=button],[role=link],[role=tab],[role=radio]...`):
- `.chip` lọc ở M-Search, M-MapSearch và chip hình thức ở M-Guide: cao **40px** (`mobile/src/design/components/Chip.tsx:28`
  `minHeight: TOUCH_MIN - 4`, không có `hitSlop`). Đo được: 4 chip ở M-Search (105×40, 87×40, 84×40,
  91×40), 4 chip ở M-MapSearch, 5 chip ở M-Guide (≥83×40).
- Ghim/cụm bản đồ M-MapSearch: cao **32px** (`mobile/src/features/map/MapScreen.tsx:170` `height: 32`,
  không có `hitSlop`). Đo được 5 ghim `Thửa giá ...` và 1 cụm `Cụm 12 thửa, phóng to để xem`
  (78×32, 75×32, 78×32, 75×32, 91×32, 78×32).
- Ngoài ra ô tìm kiếm M-Search cao 40px (design system cho ô nhập 40–44px nhưng 11.6 D2 ghi 44×44).
- `TextLink` (Tải, Tổng đài, Xem tất cả) và liên kết chân trang M-Main có DOM 24–32px nhưng có
  `hitSlop={12}` (hiệu lực native 48px, đạt nếu tính hitSlop); ghi nhận để không tính nhầm.
Tái hiện: dựng server như trên rồi đo các phần tử tương tác; kiểm mã nguồn:
`grep -n "minHeight: TOUCH_MIN - 4" mobile/src/design/components/Chip.tsx` →
`28:    minHeight: TOUCH_MIN - 4`; `grep -n "height: 32" mobile/src/features/map/MapScreen.tsx` →
`170:    height: 32`.

**L3 — Cỡ chữ 12px dưới mức sàn 13px (M-18; docs/08 mục 8.3, 8.7).**
Huy hiệu số việc cần làm trên thanh tab dưới (`Hồ sơ` hiện số `1`) dùng `fontSize: 12`
(`mobile/src/layout/TabBar.tsx:88` `tabbText: { ... fontSize: 12, lineHeight: 14 }`), trong khi
`mobile/src/design/tokens.ts` ghi `cap: 13` và "không dưới 13px". Tái hiện:
`grep -n "fontSize: 12" mobile/src/layout/TabBar.tsx` → `88:  tabbText: { color: "#FFFFFF", fontSize: 12, lineHeight: 14 },`;
`grep -rhoE "fontSize: [0-9]+" mobile/src | sort | uniq -c` →
`1 fontSize: 12`, `2 fontSize: 13`, `2 fontSize: 16`.

## 1. Lệnh đã chạy và kết quả

Chạy trong `mobile/`:

| Lệnh | Kết quả nguyên văn / mã thoát |
|---|---|
| `npm ci` | `added 1428 packages, and audited 1429 packages in 29s` … `26 moderate severity vulnerabilities`; exit 0 |
| `npm run typecheck` (`tsc --noEmit`) | không output; exit 0 |
| `npm run lint` (`expo lint --max-warnings 0`) | không lỗi/warning; exit 0 |
| `npx jest --clearCache && npm test` | `Cleared /tmp/jest_rs`; `Test Suites: 8 passed, 8 total`; `Tests: 79 passed, 79 total`; `Time: 27.054 s`; exit 0 |
| `npm run bundle:android` | `Exported: dist/android`; `android bundles (1): _expo/static/js/android/entry-d8fb3a8a19717ce0a545c5ba09376b4a.hbc (6.9MB)`; exit 0 |
| `npm run bundle:ios` | `Exported: dist/ios`; `ios bundles (1): _expo/static/js/ios/entry-d31ce2db6a26969c04f3e3608f9937ed.hbc (6.9MB)`; exit 0 |
| `set -a; . env/trien-khai-mau.env; set +a; npm run export:web` | `Exported: dist/web` (37 tệp JS/asset + `index.html`, `favicon.ico`, `metadata.json`); exit 0 |

Kiểm địa danh trong bundle (bộ biến `env/trien-khai-mau.env`, `EXPO_PUBLIC_LOCALITY_NAME="Tỉnh Giả Lập"`):

```
$ grep -rIl "Cần Thơ" dist/web | wc -l
0
$ grep -rIl -i "cantho" dist/web
dist/web/_expo/static/js/web/__common-922bb44513b2f7d2ab29dfe6ee3f6c40.js
$ grep -o "<title>[^<]*</title>" dist/web/index.html
<title>Sàn GDĐĐ Tỉnh Giả Lập</title>
$ grep -o 'T\u1ec9nh Gi\u1ea3 L\u1eadp' dist/web/_expo/static/js/web/__common-*.js | wc -l
4
$ python3 -c "import glob;print(sum(open(p,'rb').read().count('Cần Thơ'.encode()) for p in glob.glob('dist/android/**/*.hbc',recursive=True)))"
0
$ python3 -c "import glob;print(sum(open(p,'rb').read().count('Cần Thơ'.encode()) for p in glob.glob('dist/ios/**/*.hbc',recursive=True)))"
0
```

Chuỗi `cantho` duy nhất trong web nằm trong dữ liệu danh sách đuôi miền công cộng của gói bên thứ ba
`tldts` (phụ thuộc của `msw`: `node_modules/msw/node_modules/tldts/dist/...` có chuỗi
`...phuthocantho...`); bundle Android/iOS cũng có 1 chuỗi UTF-16LE `cantho` từ cùng dữ liệu `tldts`,
0 chuỗi `Cần Thơ`. Không có chuỗi địa danh trong mã ứng dụng.

## 2. Ảnh 15 màn (`reports/screens/V4-mobile/*.png`)

Chụp Playwright chromium 1.55.1, khung 390×844, `deviceScaleFactor=1`, từ `mobile/dist/web` (MSW giả lập,
`EXPO_PUBLIC_API_MOCKING=enabled`), locale `vi-VN`, `Asia/Ho_Chi_Minh`. Màn cần phiên: đăng nhập qua
`/dang-nhap?quay_lai=<route>`, bấm nút `Đăng nhập bằng VNeID` (MSW đóng vai Keycloak/VNeID, `code: gia-lap`).
M-SubmitTransaction chụp ở bước 2/5 sau khi chọn "Chuyển nhượng", tạo nháp, nhập giá 3.950.000.000 và lưu;
M-CitizenCaseDetail chụp `GL-HS-0002` (trạng thái chờ bổ sung); M-Payment chụp trạng thái mặc định
"Chưa đến hạn nộp" (mock chưa có `tax_notice`).

| Ảnh (390×844) | Route | Trạng thái / nội dung chính |
|---|---|---|
| `M-Main.png` | `/` | Trang chủ, "Sàn giao dịch đất đai Tỉnh Giả Lập", 6 phường, xã, "— giao dịch", "— đã số hoá", 2 tin |
| `M-Login.png` | `/dang-nhap` | Chỉ nút VNeID, "Không có đăng nhập bằng mật khẩu" |
| `M-Search.png` | `/tra-cuu` | Bộ lọc mặc định; 2 thửa đất giả lập |
| `M-MapSearch.png` | `/ban-do` | Lưới nền chưa có tile; 17 thửa trong khung nhìn; cụm 12 thửa; chú giải |
| `M-PropertyDetail.png` | `/tin/0b6f4c1e-0000-4000-8000-000000000001` | `GL-HP-0001`, Đã xác minh, 4/4 khoản Điều 55 + kiểm bổ sung; mốc "Đang chờ ghi mốc" |
| `M-CitizenDashboard.png` | `/tong-quan` | Chào Nguyễn Văn A, 4 việc cần làm, YC-CTDL-GL-0001 hạn 72 giờ, 5/2/1/2 |
| `M-MyParcels.png` | `/thua-dat-cua-toi` | 4 thửa `GL`, tổng 4, giao dịch được 1 |
| `M-SubmitTransaction.png` | `/ho-so/tao?thua=032-GL-2025` | Bước 2/5 · Giá và điều kiện, giá 3,95 tỷ, 3/4 đạt, phí tạm tính (L1) |
| `M-CitizenCaseDetail.png` | `/ho-so/GL-HS-0002` | Chờ bổ sung 1 giấy tờ, bước 3/8, Khoản phải nộp chưa đến hạn |
| `M-Payment.png` | `/ho-so/GL-HS-0001/thanh-toan` | "Chưa đến hạn nộp", khoản tạm tính, biên lai GL-BL-0001 |
| `M-LandPriceLookup.png` | `/gia-dat` | Bảng giá 4 vị trí, giá giao dịch thực tế 7,80 / 9,15 / 11,20 |
| `M-Guide.png` | `/huong-dan` | Tab Thủ tục hành chính: Các bước và thời hạn, Thành phần hồ sơ |
| `M-Complaints.png` | `/phan-anh` | 3 loại, form gửi, 2 văn bản đã gửi |
| `M-Account.png` | `/tai-khoan` | Thông tin định danh che, liên hệ, dữ liệu của tôi, uỷ quyền, phiên |
| `M-Legal.png` | `/dieu-khoan` | 3 tab, nội dung giả lập 6 điều, "chưa công bố ngày hiệu lực" |

## 3. So artboard (`design/M-*.dc.html`) — lệch trường, nhãn, trạng thái

Ngoài dữ liệu mẫu (tên/mã/số khác artboard vì mock) và địa danh theo bộ biến (`Tỉnh Giả Lập` thay
`Cần Thơ`), các chỗ lệch:

| Màn | Lệch so artboard |
|---|---|
| M-Main | "giao dịch" và "đã số hoá" hiện "—" (chưa có nguồn D-07/CC-39/CC-131); 6 phường, xã, 2 tin (mock vs 103/34); chân trang có "Hướng dẫn" thay "Tin tức" |
| M-Login | Cố ý bỏ "Chữ ký số / USB Token" và "Cổng Dịch vụ công quốc gia" (luật 4); tiêu đề "Cổng giao dịch đất đai chính quyền số" vs artboard "…bất động sản…"; hướng dẫn ghi "Công an phường, xã … hoặc đăng ký trên ứng dụng VNeID" vs artboard "Trung tâm Phục vụ hành chính công…"; thêm liên kết "Hướng dẫn giao dịch và thủ tục" |
| M-Search | Bộ lọc mặc định "Phường, xã / Loại đất / Mức giá / Diện tích" thay vì đã chọn "Phường Tân An / Đất ở / Dưới 3 tỷ" + "Lọc thêm"; 2 kết quả vs 34 |
| M-MapSearch | Chưa có nền tile (ghi rõ trên màn); chú giải mục 4 là "Cụm nhiều thửa" thay "Vùng quy hoạch"; 17 thửa vs 34; ghim/cụm chồng nhau, chưa có sheet chọn sẵn; không có mục "Lọc thêm" |
| M-PropertyDetail | Không có "1 / 7" ảnh; không có "+8,8% so bảng giá" (hiện "chưa đối chiếu"); mốc "Đang chờ ghi mốc" thay mã xác minh (đúng luật 6/CC-103); không có khối "Liên hệ"; đơn vị "Chi nhánh … (giả lập)" |
| M-CitizenDashboard | Dữ liệu mẫu: "Chào Nguyễn Văn A" (không "anh"), 5/2/1/2 vs 4/2/2/7, việc đầu là YC-CTDL-GL-0001 (72 giờ) thay hồ sơ cần bổ sung; có thêm "Bị trả lại" cho GL-HS-0004 |
| M-MyParcels | 4 thửa mã `GL` vs mã artboard; thửa 205-GL-2019 chỉ hiện lý do "Đang thế chấp…", không có nút "Nộp hồ sơ giao dịch"/"Hướng dẫn giải chấp"; thửa 091-GL-2025 hiện lý do quy hoạch |
| M-SubmitTransaction | Lệch thêm: nhãn bước "Giá và điều kiện" vs artboard "Thông tin giao dịch"; "Giá đề nghị (đồng) (bắt buộc)" + "9,40 tr/m²" vs "9,40 triệu/m²"; so giá 4,06 tỷ / −2,6% (mock) vs 3,53 tỷ / +11,9%; 3/4 đạt (khoản 2 `manual_check` hiện "Chưa xác định, cán bộ kiểm thủ công"); phí tạm tính sai do **L1** (0 / 0 / 850.000) |
| M-CitizenCaseDetail | Mock `GL-HS-0002` hình thức "Thế chấp" (artboard Chuyển nhượng, 8 bước); 6 bước hiển thị, bước 3/8; khối mốc "Chưa có mã xác minh cho hồ sơ này" (đúng luật 6, artboard không có khối); thiếu "Dự kiến hoàn thành"; "Hồ sơ đã nộp (5)" vs 6 |
| M-Payment | Mock chưa có thông báo thuế: trạng thái "Chưa đến hạn nộp", không có khối "Chọn cách nộp"/phương thức (artboard ở trạng thái đã có thông báo); không có thẻ "Hạn nộp"; biên lai chỉ của hồ sơ đang xem (docs/07 C-11 đề xuất dùng chung quy tắc web, chưa bắt buộc) |
| M-LandPriceLookup | "Đường giả lập số 1" vs "Đường Nguyễn Văn Cừ"; 4 giao dịch vs 12; thiếu câu "Giá thực tế cao hơn giá bảng khoảng 9%…" |
| M-Guide | Thiếu thẻ thủ tục có "Cơ quan giải quyết / Thời hạn / Phí, lệ phí" và mục câu hỏi thường gặp có câu hỏi; hiện "Các bước và thời hạn" + "Thành phần hồ sơ", không có mức phí; tab Câu hỏi thường gặp / Điểm tiếp nhận trống (CC-132) |
| M-Complaints | Không có ô chọn tệp ("Tài liệu kèm theo chưa gửi được qua ứng dụng…", CC-230); không có nút "Lưu nháp" (C-14 chưa có endpoint); thiếu "Cổng Dịch vụ công quốc gia" ở Kênh khác; 2 văn bản `KN-GL` (mock) |
| M-Account | Thiếu "Được phép giao dịch và ký số", "Xem dữ liệu", "Lịch sử tra cứu" (artboard); thêm câu "Bạn đăng nhập bằng VNeID; sàn không có mật khẩu riêng."; Tin đã lưu 2 vs 12; phiên bản 0.1.0 vs 1.0 |
| M-Legal | "Điều khoản sử dụng — chưa công bố ngày hiệu lực" và "Bản PDF chưa được công bố." (CC-134) thay "hiệu lực từ 01/01/2026" + "Tải bản PDF"; nội dung 6 điều là đoạn giả lập ngắn; "Phiên bản 2 · công bố ngày 01/06/2026" vs artboard v1.0/01/01/2026 |

## 4. Đối chiếu docs/07 và luật cứng

- **Đủ 15 màn/route:** tất cả route bảng docs/07 mục 4 có tệp/route trong `mobile/src/app/`: `/`,
  `/dang-nhap`, `/tra-cuu`, `/ban-do`, `/tin/[id]`, `/tong-quan`, `/thua-dat-cua-toi`, `/ho-so/tao`,
  `/ho-so/[case_code]`, `/ho-so/[case_code]/thanh-toan`, `/gia-dat`, `/huong-dan`, `/phan-anh`,
  `/tai-khoan`, `/dieu-khoan`.
- **Đăng nhập chỉ VNeID (luật 4):** `LoginScreen` chỉ có `login-vneid`, không ô mật khẩu/email/OTP/đăng ký;
  `grep -rnE "secureTextEntry|type=.?password|password" mobile/src mobile/tests` (trừ generated) chỉ còn
  chuỗi hiển thị "Không có đăng nhập bằng mật khẩu" và comment; `mobile/tests/public-screens.test.tsx:18`
  kiểm điều này.
- **Không ô tải giấy tờ nhân thân (luật 8):** không có `input type=file` cho căn cước/CMND/hộ khẩu;
  `documents.ts` có `IDENTITY_WORDS` lọc các từ `căn cước|chứng minh nhân dân|hộ khẩu|CCCD|CMND`;
  M-Submit/M-CaseDetail chỉ có chọn tệp cho giấy tờ hồ sơ (M-CitizenCaseDetail "Giấy xác nhận tình trạng
  hôn nhân") và dòng "Giấy tờ nhân thân — từ VNeID".
- **Không mã ghi mốc giả (luật 6):** M-PropertyDetail và M-CitizenCaseDetail hiển thị "Đang chờ ghi mốc" /
  "Chưa có mã xác minh cho hồ sơ này" + "Mã xác minh sẽ hiển thị sau khi mốc được ghi xong"; không có mã
  hex/tx hash. `AnchorBlock` chỉ hiện mã khi `status=confirmed` và có `verification_code`. Lưu ý G: fixture
  giả lập `GL-HS-0005` (`fixtures-citizen.ts:366`) có `verification_code: "GLxacminh0001hopLe-gia-lap"` (có
  nhãn "gia-lap"), không xuất hiện ở 15 ảnh đã chụp; nên rà lại theo CC-103 vì docs/07 C-04/C-10 nói
  không hiển thị mã giả.
- **Thuật ngữ:** không có "quận", "huyện" trong 15 màn trừ câu đúng quy định "Từ 01/7/2025 thủ tục đất đai
  nộp tại cấp xã, không còn cấp huyện." (M-Guide); không có "lô đất", "nhân viên", "người dùng" trong chữ
  hiển thị (chỉ trong comment); dùng "thửa đất", "hồ sơ", "cán bộ", "công dân", "tin rao bán", "phường, xã";
  không có "Cần Thơ" trong 15 màn.
- **`rejected` khác `returned`:** M-CitizenDashboard hiện "Bị từ chối" (GL-HS-0003) và "Bị trả lại"
  (GL-HS-0004) tách nhau; test `hồ sơ bị từ chối (rejected) ... khác hồ sơ trả lại` đạt.
- **Không có đường tắt ghi mốc / 72 giờ:** mobile chỉ gọi API và hiển thị; không có cờ tắt ghi mốc; yêu
  cầu chủ thể dữ liệu hiển thị "hạn trả lời 72 giờ" (M-CitizenDashboard `YC-CTDL-GL-0001`); test 79/79 đạt.
- **`system_admin` không đọc hồ sơ:** không có màn quản trị trong mobile; không có route admin; không có
  chức năng xem dữ liệu hồ sơ của người khác (chỉ API `/me/*`, `/cases` của chính mình).

## 5. Tiêu chí 11.4 / 11.6

- **11.4 Giai đoạn 4:** phần "bản điện thoại cho công dân" có đủ 15 màn và API công dân; các mục khác đã
  được V4 lần 2 nghiệm thu.
- **11.6 A1/M-18:** đạt phần chức năng/chuyển màn nhưng chưa đạt tiêu chí đo được về vùng chạm 44px (L2)
  và cỡ chữ sàn 13px (L3); M-SubmitTransaction có lỗi số liệu phí (L1).
- **11.6 A8:** khối AI chỉ có ở `M-PropertyDetail` (đúng artboard), trạng thái "Đang phát triển",
  "Ngoài phạm vi giai đoạn 1.", không có số/percent/model/button/link/input; `WipBlock` có `pointerEvents="none"`.
- **11.6 D2:** **KHÔNG ĐẠT** — đo được 19 phần tử dưới 44px (13 chip cao 40px + 6 ghim/cụm bản đồ cao 32px),
  chưa kể ô tìm kiếm M-Search 40px và các TextLink có `hitSlop` 12px; xem L2.
- **11.6 B4 (12 điểm tham số hoá):** L4 phía mobile đã kiểm: bundle `trien-khai-mau` không còn "Cần Thơ";
  giá trị địa phương lấy từ `EXPO_PUBLIC_*`; `LOCALITY` trong bundle có `T\u1ec9nh Gi\u1ea3 L\u1eadp`.

## 6. Ghi nhận (G), không chặn

- **G-01 (dữ liệu giả lập):** 15 màn chạy MSW; mọi số liệu/tên/mã `GL-*` là dữ liệu giả lập có nhãn
  "Dữ liệu giả lập" (hoặc `Dữ liệu giả lập` trong khối). Danh mục 6 phường, xã, 2 tin, 4 thửa, 5 hồ sơ
  khác artboard vì mock.
- **G-02 (địa danh theo bộ biến):** ảnh chụp với `env/trien-khai-mau.env` hiện "Tỉnh Giả Lập"; ảnh cũ
  `reports/screens/V4/mobile/` (V4 lần 1) hiện "Cần Thơ" — không dùng ảnh cũ.
- **G-03 (M-Payment trạng thái):** mock mặc định chưa có `tax_notice` nên không hiện "Chọn cách nộp";
  trạng thái nộp được kiểm bằng Jest (`citizen-screens.test.tsx`: 2 test `msw_fees=notice` đạt), không
  chụp được trên bản web vì `setMockScenarioFromSearch` chưa nối vào URL của app (chỉ dùng trong test).
- **G-04 (M-Guide/M-Complaints/M-Legal thiếu nguồn):** FAQ/điểm tiếp nhận (CC-132), tệp kèm và lưu nháp
  phản ánh (CC-230), ngày hiệu lực/PDF điều khoản (CC-134), chưa có endpoint/cột dữ liệu — giữ ghi chú
  `CẦN CHỐT` trong mã.
- **G-05 (M-MapSearch):** nền tile bản đồ chưa hiển thị trên ứng dụng; legend khác artboard ("Cụm nhiều
  thửa" thay "Vùng quy hoạch"); ghim/cụm chồng ở mức thu phóng mặc định (MOB-04); có 17 thửa/12 thửa mock.
- **G-06 (M-CitizenCaseDetail):** mock `GL-HS-0002` là thế chấp, artboard là chuyển nhượng; không có
  "Dự kiến hoàn thành"; khối mốc chờ hoạt động đúng; `M-Payment` biên lai lọc theo hồ sơ hiện tại (đề
  xuất của docs/07 C-11 chưa chốt cho mobile).
- **G-07 (thuật ngữ/label nhỏ):** M-Login "đất đai" vs artboard "bất động sản"; M-Submit "Giá và điều
  kiện" vs "Thông tin giao dịch"; M-Main "Hướng dẫn" vs "Tin tức"; M-Guide thiếu mức phí/Cơ quan giải quyết;
  M-Account thiếu "Lịch sử tra cứu" (không có nguồn); M-Legal dùng nội dung giả lập ngắn. Tất cả là khác
  nhãn/nội dung so artboard, không chặn.
- **G-08 (mock anchor `GL-HS-0005`):** fixture hồ sơ hoàn tất có mã xác minh giả lập có nhãn `-gia-lap`
  (`fixtures-citizen.ts:366`); `AnchorBlock` không sinh mã khi chưa có xác nhận. Cần rà lại theo CC-103
  trước khi dùng ngoài giả lập.
- **G-09 (mô phỏng trạng thái):** `?msw=...`/`?msw_fees=notice` hiện chỉ có test dùng; bản export web
  luôn chạy kịch bản `normal`. Nếu muốn chụp mọi trạng thái trên web, cần nối `setMockScenarioFromSearch`
  vào URL (không thuộc yêu cầu T4.6).

## Cần sửa hợp đồng

- Không phát hiện lỗi hợp đồng mới cho phạm vi mobile. Các điểm còn mở đã biết: CC-103 (nguồn mã xác
  minh), CC-132 (danh mục thủ tục/FAQ/điểm tiếp nhận), CC-230 (tệp kèm/lưu nháp phản ánh), CC-134 (ngày
  hiệu lực/PDF văn bản), MOB-02 (ký số trên app hay web), MOB-03 (API base URL), CC-228 (scheme),
  CC-229 (return URL thanh toán), CC-231 (tên gói/bundle id), D-07/CC-39 (tỷ lệ số hoá), CC-131 (chỉ số
  giao dịch trên sàn). Không sửa `contracts/`, `db/`, `specs/`, `docs/`.

## Dọn dẹp

- Đã dừng server tĩnh (cổng 18090), xoá thư mục tạm `scratchpad/v4mobile` (script chụp/đo), xoá thư
  mục gõ nhầm ngoài repo; chỉ còn thay đổi trong `reports/V4-mobile.md` và
  `reports/screens/V4-mobile/*.png` (5 ảnh cập nhật). Không push.
