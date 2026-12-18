# Bản demo Đặc khu Cô Tô (từ `docs/geo_coto/`)

Dữ liệu thửa sinh từ `docs/geo_coto/CoTo_BanDo_data.js` (lớp `coto:CoTo1`, 7.967 thửa, WGS84)
bằng `python3 -I infra/compose/gia-lap/tao-coto-sql.py` → `coto-du-lieu.sql` (đã commit sẵn).

Bật cho một máy phát triển/máy demo: thêm vào `.env.dev` (hoặc `.env`) rồi dựng lại từ đầu:

```dotenv
DEMO_LOCALITY=coto
LOCALITY_NAME=Cô Tô
LOCALITY_SHORT_NAME=Cô Tô
REGISTRY_OFFICE_NAME=Văn phòng Đăng ký đất đai TP. Quảng Ninh
LEGACY_PROVINCES=QN:Quảng Ninh
MAP_INITIAL_VIEW=107.866,21.097,11
MAP_INITIAL_BOUNDS=107.706,20.943,108.025,21.251
```

Ghi chú dữ liệu:

- Đơn vị: `QN` — Thành phố Quảng Ninh (cấp city, danh nghĩa cha) và `7192` — Đặc khu Cô Tô
  (`level='commune'`, `short_code='CT'`, đúng mã `maDVHCXa` trong dữ liệu nguồn). Lược đồ chưa
  có enum `special_zone` nên đặc khu lưu ở cấp tương đương xã/phường.
- Loại đất nguồn (mã TT27, có ghép như `ONT+CLN`) quy về 7 mã của lược đồ theo thứ tự ưu tiên
  ODT/ONT → TMD → SKC/nhóm công trình → LUA/LUC/LUK → CLN → NNP (xem `tao-coto-sql.py`).
  Bản gốc giữ `loaiDat` chỉ trong script; bản demo hiển thị loại đã quy đổi.
- Chỉ nạp đúng thuộc tính của shapefile/GeoJSON: tờ, số thửa, loại đất, diện tích, `TTDangKy`
  (giữ trong bảng tạm, không có cột đích), hình học; sau đó bản cập nhật TTC (nếu có tệp) bổ sung
  chủ sử dụng, Giấy chứng nhận và địa chỉ/loại đất/diện tích pháp lý. Hạn sử dụng `fixed_term` đặt
  mốc mẫu `2050-12-31`; `trade_status='tradable'` là giả định demo.
- Bảng giá đất mẫu cho Cô Tô nằm ở `coto-gia-dat.sql` (nạp tự động sau `coto-du-lieu.sql`): 7 vùng
  theo khu/thôn, 7 loại đất trong danh mục, 4 vị trí, hệ số K mẫu; kỳ ghi rõ "Bảng giá đất Đặc khu
  Cô Tô (dữ liệu mẫu)". **Toàn bộ giá và hệ số K là số mẫu trình diễn, không phải bảng giá hay
  hệ số chính thức** — thay bằng dữ liệu nguồn khi có. Vùng giá chưa có `geom` nên tra giá theo
  thửa trả `PRICE_REFERENCE_UNAVAILABLE` (đúng hợp đồng, không đoán vị trí).
- Đổi lại Cần Thơ: bỏ `DEMO_LOCALITY=coto` (và các biến địa phương) khỏi `.env.dev` rồi dựng
  lại volume PostgreSQL (`deploy_dev.sh` chọn xoá) — hai bộ seed không nạp chồng lên nhau.

## Bản đồ hiện trạng (WMS) và lớp thửa

- Web thêm lớp raster `htsdd` gọi WMS GeoServer của đơn vị (`docs/geo_coto`):
  `https://exchange.geoaiot.vn/geoserver/coto/wms?...` — nginx proxy cùng nguồn `/geoserver/` →
  `http://113.61.108.41:8080/geoserver/` (xem `nginx-exchange.geoaiot.vn.conf` / `nginx.conf`).
  Không gọi trực tiếp IP GeoServer từ trình duyệt để tránh CORS/mixed-content/CSP.
- Lớp vector `parcels` (MVT `/api/v1/tiles/parcels/{z}/{x}/{y}`) vẽ 7.967 thửa đã nạp từ
  `CoTo_BanDo_data.js`, hiển thị từ zoom 15; lớp WMS hiển thị từ zoom 10.
- Ảnh nền trang chủ đổi sang `web/public/images/trang-chu-ban-do-co-to.png` (bản đồ thửa đất dựng từ
  `CoTo_BanDo_data.js` theo phong cách trang GIS Cô Tô — `CoTo-GIS.html`).

## Tài khoản công dân đăng nhập bằng VNeID giả lập

`coto-vneid-demo.sql` nạp chủ sử dụng mẫu cho 9 thửa đất Cô Tô chưa có chủ trong seed, khớp với ba
công dân thêm trong `infra/mocks/vneid/data/citizens.json`. Trên trang đăng nhập VNeID giả lập chọn:

| Công dân chọn trên trang VNeID | Sub | Số định danh giả | Thửa đất trong "Thửa đất của tôi" |
|---|---|---|---|
| Phạm Văn An | `vneid-ct-0001` | `999100000001` | Tờ 195: thửa 1, 10, 11 |
| Hoàng Thị Bình | `vneid-ct-0002` | `999100000002` | Tờ 195: thửa 102, 103, 104 |
| Vũ Quốc Cường | `vneid-ct-0003` | `999100000003` | Tờ 195: thửa 105, 106, 107 |

Đây là nhân vật giả định phục vụ trình diễn (số `9991…`), không phải người thật và không phải chủ
sử dụng thật của các thửa đất trên.

(Chú thích thêm: đặt `Gddd__LegacyProvinceNames__QN=Quảng Ninh` để báo cáo hiển thị tên thay vì mã `QN`.)

## Cập nhật từ `docs/geo_coto/tổng hợp dữ liệu đã đẩy lên TTC.xlsx`

`python3 infra/compose/gia-lap/tao-coto-ttc-sql.py` sinh `coto-ttc.sql` (gitignore, chứa tên/địa chỉ
trong nguồn) từ sheet `Data_TongHop` (3.462 dòng; khớp 3.461 thửa theo `<tờ>-<thửa>`, 1 dòng
`113-33` không có trên bản đồ). Script cập nhật địa chỉ, loại đất chính, diện tích pháp lý, thời hạn
(ngày/năm/tháng/lâu dài), nguồn gốc, hình thức sử dụng, chủ sử dụng + vợ/chồng (chỉ bản che số giấy
tờ) và Giấy chứng nhận (serial/số vào sổ, ngày cấp, loại GCN). Thời hạn dạng "50 năm/20 năm" không
đủ mốc tính ngày nên giữ hạn mẫu cũ. `dev-seed` tự chạy `coto-ttc.sql` sau `coto-du-lieu.sql` nếu tệp có.
