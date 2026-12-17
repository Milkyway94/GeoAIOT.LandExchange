# Nghiệm thu lại phần ứng dụng di động — V4-mobile lần 2 (T4.42)

Ngày: 17/12/2026. Phạm vi: phần mobile sau khi T4.42 sửa 3 lỗi chặn của `reports/V4-mobile.md`.
Nhánh `v4/mobile-2` (worktree tách từ `main`, `git log` có `228f839 merge: moc-4 (T4.42 mobile) vào main`;
commit sửa là `6231872` — `fix(mobile): sửa 3 lỗi chặn V4-mobile — phí tạm tính, vùng chạm 44px, cỡ chữ 13px (T4.42)`).
Chỉ ghi `reports/V4-mobile-lan-2.md` và `reports/screens/V4-mobile-lan-2/*.png`; không sửa mã/tài liệu/hợp đồng; không push.

## Kết luận: **ĐẠT** (phần mobile)

Ba lỗi chặn của lần 1 (L1–L3) đã hết; không phát hiện lỗi chặn mới, không vi phạm luật cứng liên quan, không có
lỗi hợp đồng mới. Có các ghi chú G không chặn (mục 7).

| Lỗi lần 1 (reports/V4-mobile.md) | Sửa ở T4.42 | Kiểm lại lần 2 |
|---|---|---|
| **L1** — M-SubmitTransaction bước 2: "Phí và thuế tạm tính" đứng yên sau khi khai giá và lưu | `mobile/src/features/submit/SubmitScreen.tsx:121-122` thêm `invalidateQueries({ queryKey: ["fee-estimate", detail.id] })` | **Đạt**: sau khi nhập 3.950.000.000 và lưu, khối phí cập nhật thành Thuế TNCN 79.000.000 / Phí thẩm định 500.000 / Phí đăng ký biến động 350.000 / Lệ phí trước bạ 19.750.000 / Phần bạn nộp 79.850.000 |
| **L2** — vùng chạm dưới 44×44px (chip, ô tìm kiếm, ghim/cụm bản đồ) | `Chip.tsx` `minHeight/minWidth: TOUCH_MIN` (44) + `marginVertical: SPACE.s4` + `marginRight: SPACE.s8`; `SearchScreen.tsx` input `minHeight: TOUCH_MIN`; `MapScreen.tsx` pin `height: TOUCH_MIN`, `minWidth: 72` | **Đạt**: mọi chip lọc M-Search/M-MapSearch và chip M-Guide cao 44px, cách nhau 8px; ô tìm kiếm M-Search cao 44px; 5 ghim + 1 cụm bản đồ cao 44px; cả 15 màn `scrollWidth = 390` |
| **L3** — huy hiệu số việc trên tab "Hồ sơ" cỡ 12px dưới sàn 13px | `mobile/src/layout/TabBar.tsx` đổi `fontSize: 13, lineHeight: 15`; thêm `testID="tab-badge"` | **Đạt**: computed `font-size: 13px`, `line-height: 15px`; chữ `1` nằm trong huy hiệu, không bị cắt |

## 1. Lệnh build/test trong `mobile/`

Chạy trong `mobile/` trên nhánh `v4/mobile-2` (Node v22.22.0, npm 10.9.4):

| Lệnh | Kết quả nguyên văn / mã thoát |
|---|---|
| `npm ci` | `added 1428 packages, and audited 1429 packages in 36s` … `26 moderate severity vulnerabilities`; exit 0 |
| `npm run typecheck` | `tsc --noEmit` không output lỗi; exit 0 |
| `npm run lint` | `expo lint --max-warnings 0` không output lỗi/warning; exit 0 |
| `npx jest --clearCache` | `Cleared /tmp/jest_rs`; exit 0 |
| `npm test` | `Test Suites: 8 passed, 8 total` / `Tests: 83 passed, 83 total` / `Snapshots: 0 total` / `Time: 67.09 s`; exit 0 |
| `npm run bundle:android` | `_expo/static/js/android/entry-ca5bf162c54e844e331e6a1b3090cbcd.hbc (6.9MB)`; `Exported: dist/android`; exit 0 |
| `npm run bundle:ios` | `_expo/static/js/ios/entry-26981d0b4bbc9a9b8e5b0aa95430b4fd.hbc (6.9MB)`; `Exported: dist/ios`; exit 0 |
| `set -a; . env/trien-khai-mau.env; set +a; npm run export:web` | `web bundles (20)` … `Exported: dist/web`; exit 0 |

Kiểm địa danh trong bundle (bộ biến `env/trien-khai-mau.env`, `EXPO_PUBLIC_LOCALITY_NAME="Tỉnh Giả Lập"`):

```
$ grep -rIl "Cần Thơ" dist/web | wc -l
0
$ grep -o "<title>[^<]*</title>" dist/web/index.html
<title>Sàn GDĐĐ Tỉnh Giả Lập</title>
$ python3 -c "import glob; print(sum(open(p,'rb').read().count('Cần Thơ'.encode()) for p in glob.glob('dist/android/**/*.hbc',recursive=True)))"
0
$ python3 -c "import glob; print(sum(open(p,'rb').read().count('Cần Thơ'.encode()) for p in glob.glob('dist/ios/**/*.hbc',recursive=True)))"
0
```

(Số test tăng 79 → 83, đúng 4 test T4.42 thêm cho L1/L2/L3: 1 ở `citizen-screens.test.tsx`, 1 ở
`public-screens.test.tsx`, 2 ở `search-map.test.tsx`.)

## 2. Kiểm L1–L3 trên bản export web thật (Playwright chromium)

Dựng server tĩnh SPA-fallback cho `mobile/dist/web` (MSW bật sẵn vì `export:web` đặt
`EXPO_PUBLIC_API_MOCKING=enabled`). Phiên đăng nhập giữ trong bộ nhớ: bấm nút "Đăng nhập bằng VNeID" trên
`/dang-nhap` rồi điều hướng client-side bằng `history.pushState({}, '', route)` +
`window.dispatchEvent(new PopStateEvent('popstate'))`, không reload trang. Khung 390×844, `locale: vi-VN`,
`timezoneId: Asia/Ho_Chi_Minh`.

Lệnh dựng server và tái hiện (rút gọn; chạy ở gốc repo, `createRequire` trỏ tới `web/package.json` có `@playwright/test`):

```bash
cat > /tmp/server.mjs <<'EOF'
import http from 'node:http'; import fs from 'node:fs'; import path from 'node:path';
const root = process.argv[2], port = Number(process.argv[3]);
const types = { '.html':'text/html; charset=utf-8', '.js':'application/javascript', '.json':'application/json', '.png':'image/png', '.ico':'image/x-icon', '.ttf':'font/ttf' };
http.createServer((req, res) => {
  let p = decodeURIComponent(new URL(req.url, 'http://x').pathname);
  let f = path.join(root, p);
  if (!fs.existsSync(f) || fs.statSync(f).isDirectory()) f = path.join(root, 'index.html');
  fs.readFile(f, (e, d) => { if (e) { res.writeHead(404); return res.end(); } res.writeHead(200, {'Content-Type': types[path.extname(f)] || 'application/octet-stream', 'Cache-Control':'no-store'}); res.end(d); });
}).listen(port, '127.0.0.1');
EOF
node /tmp/server.mjs "$PWD/mobile/dist/web" 18190 &
```

### L1 — M-SubmitTransaction bước 2: phí và thuế cập nhật theo giá vừa lưu

Kịch bản Playwright: `/` → `tab-account` → "Đăng nhập bằng VNeID" → `login-vneid` → `tab-parcels` →
`submit-032-GL-2025` → `type-Chuyển nhượng` → `submit-step1` → `submit-price.fill('3950000000')` →
`submit-save` → chờ `price-check` + `fee-estimate`. Kết quả nguyên văn:

```
PRICE: Giá hợp lệ so với bảng giá đất | Bạn khai | 3,95 tỷ | Bảng giá × K | 4,06 tỷ | Chênh | −2,6% | Giá khai hợp lệ so với bảng giá đất nhân hệ số K (giả lập).
FEES : Phí và thuế tạm tính | Thuế thu nhập cá nhân | 79.000.000 | Phí thẩm định | 500.000 | Phí đăng ký biến động | 350.000 | Lệ phí trước bạ | 19.750.000 | Phần bạn nộp | 79.850.000
```

Kiểm đúng bảng: 3.950.000.000 × 2% = 79.000.000; 79.000.000 + 500.000 + 350.000 = 79.850.000;
3.950.000.000 × 0,5% = 19.750.000. Không còn giá trị cũ 850.000/0. Test Jest tương ứng đạt:
`nộp hồ sơ bước 2: lưu giá mới thì phí và thuế tạm tính tải lại theo giá vừa khai (L1)`.

### L2 — vùng chạm ≥ 44px, không tràn ngang

Đo `getBoundingClientRect()` + `getComputedStyle` trên bản export web thật:

```
SEARCH_MEASURE:
  filter-unit   x16  y128 105×44  minHeight 44px
  filter-type   x129 y128  87×44  minHeight 44px
  filter-price  x224 y128  84×44  minHeight 44px
  filter-area   x316 y128  91×44  minHeight 44px
  search-input  x57  y70  302×44  minHeight 44px  font-size 16px
  _viewport: innerWidth 390, docScrollWidth 390, bodyScrollWidth 390, docClientWidth 390

MAP_MEASURE:
  filter-unit/type/price/area: 105×44, 87×44, 84×44, 91×44
  map-pin (5): 78×44, 75×44, 78×44, 75×44, 91×44
  map-cluster (1): 78×44
  _viewport: innerWidth 390, docScrollWidth 390, bodyScrollWidth 390

GUIDE_MEASURE:
  proc-transfer     135×44
  proc-mortgage      94×44
  proc-gift          93×44
  proc-lease         92×44  (dòng 2, y=227; dòng 1 y=175 => cách dọc 8px)
  proc-inheritance   83×44
  _viewport: innerWidth 390, docScrollWidth 390, bodyScrollWidth 390
```

Khoảng cách ngang giữa các chip: unit x16 w105 → 121, type x129 (cách 8px); type 129+87=216 → price x224 (8px);
price 224+84=308 → area x316 (8px). Mọi chip có `minWidth: 44` trong `Chip.tsx` (đo thực tế 83–135px).
Cả 15 ảnh chụp đều có `documentElement.scrollWidth = body.scrollWidth = 390`.
Ngoài 19 phần tử của L1 lần trước (13 chip + 5 ghim + 1 cụm) và ô tìm kiếm, rà thêm toàn bộ phần tử tương tác
của 15 màn chỉ còn `TextLink`/liên kết chân trang 24–32px có `hitSlop={12}` (hiệu lực native 48px; ngoại lệ
đã ghi ở lần 1), không có vùng chạm hở nào khác dưới 44px.

### L3 — huy hiệu số việc trên tab "Hồ sơ"

Sau đăng nhập, trên `/tong-quan` đo `[data-testid="tab-badge"]`:

```
TABBAR_MEASURE:
  badge: { w: 20, h: 20, scrollW: 16, clientW: 16, scrollH: 16, clientH: 16 }
  text: { w: 6, h: 15, x: 283, y: 782.5 }
  computedFontSize: "13px", lineHeight: "15px", textContent: "1"
  textOverflow: false, clippedByBadge: false
  tabLabel: "1\nHồ sơ"
```

Cả 7 màn có phiên (và 15 ảnh) đều hiển thị huy hiệu `1` trên tab "Hồ sơ"; chữ 13px, không bị cắt. Test Jest
tương ứng đạt: `thanh tab: huy hiệu số việc dùng cỡ chữ sàn 13px (L3)`.

## 3. 15 ảnh `reports/screens/V4-mobile-lan-2/*.png` (390×844) và so artboard

Chụp Playwright chromium 390×844, `deviceScaleFactor=1`, `locale=vi-VN`, `Asia/Ho_Chi_Minh`, từ
`mobile/dist/web` với bộ biến `env/trien-khai-mau.env` (địa danh "Tỉnh Giả Lập"). 8 màn công khai mở trực tiếp;
7 màn cần phiên (M-CitizenDashboard, M-MyParcels, M-SubmitTransaction, M-CitizenCaseDetail, M-Payment,
M-Complaints, M-Account) đăng nhập bằng VNeID trên `/dang-nhap` rồi điều hướng client-side. M-SubmitTransaction
chụp ở bước 2/5 sau khi chọn "Chuyển nhượng", tạo nháp, nhập 3.950.000.000 và lưu.

| Ảnh | Route | Nội dung chính |
|---|---|---|
| `M-Main.png` | `/` | 6 phường, xã; "— giao dịch", "— đã số hoá"; 2 tin |
| `M-Login.png` | `/dang-nhap` | Chỉ nút VNeID; "Không có đăng nhập bằng mật khẩu" |
| `M-Search.png` | `/tra-cuu` | 4 chip lọc 44px, ô tìm kiếm 44px, 2 thửa |
| `M-MapSearch.png` | `/ban-do` | 4 chip, 5 ghim + 1 cụm 44px, 17 thửa trong khung nhìn |
| `M-PropertyDetail.png` | `/tin/0b6f4c1e-0000-4000-8000-000000000001` | `GL-HP-0001`, 4/4 khoản Điều 55 + kiểm bổ sung; "Đang chờ ghi mốc" |
| `M-LandPriceLookup.png` | `/gia-dat` | Bảng giá 4 vị trí, giá thực tế 7,80 / 9,15 / 11,20 |
| `M-Guide.png` | `/huong-dan` | 5 chip thủ tục 44px cách 8px, "Các bước và thời hạn", thành phần hồ sơ |
| `M-Legal.png` | `/dieu-khoan` | 3 tab, 6 điều giả lập, "chưa công bố ngày hiệu lực" |
| `M-CitizenDashboard.png` | `/tong-quan` | Chào Nguyễn Văn A, 4 việc, YC-CTDL-GL-0001 hạn 72 giờ, 5/2/1/2 |
| `M-MyParcels.png` | `/thua-dat-cua-toi` | 4 thửa `GL`, tổng 4, giao dịch được 1 |
| `M-SubmitTransaction.png` | `/ho-so/tao?thua=032-GL-2025` | Bước 2/5, giá 3,95 tỷ, 3/4 đạt; phí tạm tính trong DOM đã cập nhật 79.000.000 / 19.750.000 / 79.850.000 |
| `M-CitizenCaseDetail.png` | `/ho-so/GL-HS-0002` | Chờ bổ sung 1 giấy tờ, bước 3/8, khoản phải nộp chưa đến hạn, "Chưa có mã xác minh cho hồ sơ này" |
| `M-Payment.png` | `/ho-so/GL-HS-0001/thanh-toan` | "Chưa đến hạn nộp", khoản tạm tính, biên lai GL-BL-0001 |
| `M-Complaints.png` | `/phan-anh` | 3 loại, form gửi, 2 văn bản KN-GL |
| `M-Account.png` | `/tai-khoan` | Định danh che, liên hệ, dữ liệu của tôi (72 giờ), uỷ quyền, phiên |

So với `design/M-*.dc.html`: nội dung và các lệch đã ghi G ở `reports/V4-mobile.md` (G-01–G-09) giữ nguyên,
không lặp lại. Lệch **mới ghi nhận** (không chặn):

- **M-SubmitTransaction (khối "Phí và thuế tạm tính")**: sau khi sửa L1, khối hiện đúng số nhưng nhãn còn lệch
  artboard: (a) "Thuế thu nhập cá nhân" thay vì "Thuế TNCN (2%)"; (b) "Lệ phí trước bạ 19.750.000" nằm cùng
  dãy khoản của khối, không có chữ "do bên mua nộp" như artboard ("Lệ phí trước bạ 19.750.000 đ do bên mua nộp.").
  Nguyên nhân ở dữ liệu giả lập `handlers-citizen.ts` `feesFor`: các khoản thiếu `payer_party_id`/`is_mine`
  (hợp đồng `FeeItem` có hai trường này), nên `FeeEstimate` coi cả 4 khoản là của tôi; tổng "Phần bạn nộp
  79.850.000" vẫn đúng. Ghi G-10.
- **Kích thước vùng chạm so artboard**: chip M-Search/M-MapSearch/M-Guide cao 44px và cách 8px, ghim/cụm bản đồ
  cao 44px, huy hiệu tab 13px — khác kích thước vẽ trên artboard (chip ~padding 9px, badge 12px, ghim thấp hơn)
  nhưng đúng chuẩn bắt buộc của docs/08 mục 8.7–8.8 và 11.6 D2; không phải lệch lỗi. Ghi G-11.
- Các nội dung màn khác (M-Main, M-Login, M-Search, M-MapSearch, M-PropertyDetail, M-LandPriceLookup, M-Guide,
  M-Legal, M-CitizenDashboard, M-MyParcels, M-CitizenCaseDetail, M-Payment, M-Complaints, M-Account) giống
  hệt lần 1 ngoài thay đổi kích thước vùng chạm/huy hiệu ở trên (đối chiếu ảnh cũ: các màn không đổi nội dung,
  riêng M-Guide/M-MapSearch/M-Search đổi vùng chip/ghim).

## 4. Luật cứng và tiêu chí 11.4 / 11.6

- **VNeID-only (luật 4):** `/dang-nhap` không có `<input>` nào (`LOGIN_INPUTS []`), chỉ có nút back, đổi sáng/tối
  và nút `Đăng nhập bằng VNeID`; chữ "Không có đăng nhập bằng mật khẩu" hiển thị; không password/OTP/email đăng
  ký. Test Jest `đăng nhập chỉ có VNeID: không ô mật khẩu, không chữ ký số hay Cổng DVCQG` đạt.
- **Không ô tải giấy tờ nhân thân (luật 8):** quét 7 route có phiên đều có `input[type=file] = 0`,
  `input[type=password] = 0`; không màn nào hiện ô tải căn cước/CMND/hộ khẩu; `documents.ts` còn `IDENTITY_WORDS`
  lọc các loại giấy tờ nhân thân khỏi danh mục; M-Guide ghi "Giấy tờ nhân thân các bên — hệ thống tự lấy từ VNeID,
  công dân không phải nộp"; M-CitizenCaseDetail chỉ có "Giấy xác nhận tình trạng hôn nhân" (không phải giấy tờ
  nhân thân) và dòng "Giấy tờ nhân thân — từ VNeID".
- **Không mã ghi mốc giả (luật 6):** 15 màn không hiển thị mã xác minh/băm nào; M-PropertyDetail hiện "Đang chờ
  ghi mốc", M-CitizenCaseDetail hiện "Chưa có mã xác minh cho hồ sơ này" + "Mã xác minh sẽ hiển thị sau khi mốc
  được ghi xong"; `AnchorBlock` chỉ render mã khi `status=confirmed` và có `verification_code`, không có màn nào
  có cờ tắt ghi mốc. Ghi chú cũ G-08 (fixture giả lập `GL-HS-0005` có mã kèm hậu tố `-gia-lap`, không xuất hiện
  trong 15 ảnh) giữ nguyên, không chặn.
- **Thuật ngữ phường/xã:** grep 15 ảnh + `mobile/src`: không có "quận", "Cần Thơ" trong chữ hiển thị; "huyện"
  chỉ xuất hiện trong câu đúng quy định "Từ 01/7/2025 thủ tục đất đai nộp tại cấp xã, không còn cấp huyện." (M-Guide)
  và chú thích mã nguồn; dùng "thửa đất", "hồ sơ", "cán bộ", "công dân", "phường, xã"; ảnh theo bộ biến hiện
  "Tỉnh Giả Lập". Cả 15 ảnh `scrollWidth = 390`.
- **Phân biệt `rejected` / `returned`:** M-CitizenDashboard hiển thị riêng "Bị từ chối" (`GL-HS-0003`) và
  "Bị trả lại" (`GL-HS-0004`); test `hồ sơ bị từ chối (rejected) nêu quyền khiếu nại, khác hồ sơ trả lại` và
  `hồ sơ trả lại (returned) hướng dẫn nộp hồ sơ mới, không phải khiếu nại` đạt.
- **Hạn 72 giờ không nới được:** M-CitizenDashboard hiện "Yêu cầu về dữ liệu cá nhân — hạn trả lời 72 giờ"
  (`YC-CTDL-GL-0001`); M-Account hiện "Kết xuất dạng máy đọc được. Hạn trả lời 72 giờ kể từ khi tiếp nhận."
  Máy chủ tính `due_at` (fixture `deadline_hours: 72`); giao diện chỉ đếm ngày còn lại, không có cấu hình nới.
- **`system_admin` không đọc hồ sơ:** mobile không có route/màn quản trị; `grep -rn "/admin" mobile/src`
  ngoài thư mục generated chỉ có chú thích/mock path (chức năng giả lập không được gọi), không có màn xem dữ
  liệu hồ sơ của người khác — chỉ gọi `/me/*`, `/cases` của chính mình.
- **Khối AI (11.6 A8):** chỉ có ở M-PropertyDetail (`data-testid="wip-block"`), chữ "AI định giá / Đang phát
  triển / … / Ngoài phạm vi giai đoạn 1."; không có nút/liên kết/ô nhập (`buttons: 0`), không có số/percent/tên
  mô hình (chỉ số `1` trong "giai đoạn 1" được phép), `WipBlock` có `pointerEvents="none"`.
- **11.4 Giai đoạn 4:** phần "bản điện thoại cho công dân" đủ 15 màn/route; các mục khác của Giai đoạn 4 đã
  nghiệm thu ở `reports/V4-lan-2.md` (ĐẠT).
- **11.6 D2:** đạt cho các vùng chạm đã đo; còn các `TextLink`/liên kết chân trang có `hitSlop={12}` (hiệu lực
  native 48px) như lần 1.
- **11.6 B4 (12 điểm tham số hoá):** bundle `trien-khai-mau` có địa danh "Tỉnh Giả Lập", 0 chuỗi "Cần Thơ"
  trong web/android/ios.

## 5. Hợp đồng (chạy lại các script kiểm tĩnh)

```
$ python3 -I kiem-tra-ten.py
TONG SO DINH DANH CON LECH: 0            (exit 0)
$ python3 -I kiem-tra-doi-chieu.py
TONG SO CHO CON LECH: 0                  (exit 0)
$ python3 -I contracts/events/kiem-tra-su-kien.py
SẠCH                                     (exit 0)
$ python3 -I contracts/proto/kiem-tra-enum.py
DAT: moi enum proto khop 1-1 voi enum Postgres; khong co district; khong co co bo qua ghi moc. (exit 0)
$ python3 -I kiem-tra-ghi-moc-tuc-thoi.py
KET QUA: SACH                            (exit 0)
```

T4.42 chỉ sửa 8 tệp trong `mobile/`; không đổi `contracts/`, `db/`, `specs/`, `docs/`. Kết quả PostgreSQL/
OpenAPI/`buf` của Mốc 4 đã có ở `reports/V4-lan-2.md` (ĐẠT) không bị ảnh hưởng.

## 6. Ghi nhận (G), không chặn

- **G-01 đến G-09:** giữ nguyên như `reports/V4-mobile.md` (dữ liệu giả lập, địa danh theo bộ biến, M-Payment
  trạng thái mock, CC-132/CC-230/CC-134, M-MapSearch nền tile, M-CitizenCaseDetail hồ sơ thế chấp, nhãn nhỏ,
  mock anchor `GL-HS-0005`, mô phỏng trạng thái `?msw`). Không lặp lại chi tiết; không bắt các lệch này.
- **G-10 (nhãn khối phí M-SubmitTransaction):** "Thuế thu nhập cá nhân" vs "Thuế TNCN (2%)"; khoản "Lệ phí
  trước bạ 19.750.000" không ghi "do bên mua nộp" do mock `feesFor` thiếu `payer_party_id`/`is_mine`; số và tổng
  "Phần bạn nộp 79.850.000" đúng.
- **G-11 (kích thước vùng chạm so artboard):** chip 44px/cách 8px, ghim-cụm 44px, badge 13px lớn hơn nét vẽ
  artboard nhưng đúng chuẩn bắt buộc docs/08 8.7–8.8 và 11.6 D2.
- **G-12:** ngoài 19 phần tử L2 đã sửa, còn `TextLink` ("Tải", "Tổng đài", "Xem tất cả") và liên kết chân trang
  M-Main có DOM 24–32px nhưng `hitSlop={12}` (native 48px) — như ghi nhận lần 1.

## Cần sửa hợp đồng

Không phát hiện lỗi hợp đồng mới cho phạm vi mobile. Các điểm còn mở đã biết giữ nguyên: CC-103 (nguồn mã xác
minh), CC-132 (danh mục thủ tục/FAQ/điểm tiếp nhận), CC-230 (tệp kèm/lưu nháp phản ánh), CC-134 (ngày hiệu
lực/PDF văn bản), MOB-02 (ký số trên app hay web), MOB-03 (API base URL), CC-228 (scheme), CC-229 (return URL
thanh toán), CC-231 (tên gói/bundle id), D-07/CC-39 (tỷ lệ số hoá), CC-131 (chỉ số giao dịch trên sàn).

## CẦN CHỐT gặp phải

Không gặp điểm `[CẦN CHỐT]` mới. Các đánh dấu `CẦN CHỐT` trong mã mobile giữ nguyên (MOB-02, MOB-03, CC-228,
CC-229, CC-231, FOOTER-ADDR, CC-111, T4.7-LEGACY-PROVINCE-CODE).

## Dọn dẹp

- Đã dừng server tĩnh cổng 18190 và các tiến trình chromium của mình; xoá thư mục tạm `/tmp/v4mobile2-run`
  (kịch bản đo/chụp, log) sau khi ghi báo cáo.
- Chỉ còn thay đổi trong `reports/V4-mobile-lan-2.md` và `reports/screens/V4-mobile-lan-2/*.png` (15 ảnh).
  `mobile/node_modules`, `mobile/dist/*` là sản phẩm build đã được gitignore. Không push.
