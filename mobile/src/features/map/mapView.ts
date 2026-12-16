// Phép chiếu khung nhìn bản đồ đơn giản (kinh độ, vĩ độ → toạ độ khung vẽ) và thu phóng. Hàm thuần, có kiểm thử.
// Chỉ đặt ghim theo toạ độ máy chủ trả; không suy diễn pháp lý hay quy hoạch từ hình ảnh (8.6 F9).

export interface Bbox {
  w: number;
  s: number;
  e: number;
  n: number;
}

/**
 * Khung nhìn mặc định của bản đồ (độ kinh, vĩ). Đặt theo địa bàn bản triển khai qua EXPO_PUBLIC_MAP_DEFAULT_BBOX
 * ("tây,nam,đông,bắc"); chưa đặt hoặc sai mẫu thì dùng FALLBACK_BBOX.
 * CẦN CHỐT: MOB-04 — thư viện nền bản đồ trên ứng dụng (MapLibre Native với tile của sàn); tới khi chốt chỉ vẽ ghim.
 */
// Khung dự phòng khi bản triển khai chưa đặt EXPO_PUBLIC_MAP_DEFAULT_BBOX (khớp toạ độ dữ liệu giả lập src/mocks).
export const FALLBACK_BBOX: Bbox = { w: 105.35, s: 9.55, e: 106.05, n: 10.15 };

/** Đọc "tây,nam,đông,bắc"; sai mẫu, ngoài phạm vi toạ độ hoặc tây ≥ đông, nam ≥ bắc thì trả null. */
export function parseBbox(value: string | undefined): Bbox | null {
  const n = (value ?? "").split(",").map((x) => Number(x.trim()));
  if (n.length !== 4 || n.some((x) => !Number.isFinite(x))) return null;
  const [w, s, e, nn] = n as [number, number, number, number];
  if (w < -180 || e > 180 || s < -90 || nn > 90 || w >= e || s >= nn) return null;
  return { w, s, e, n: nn };
}

export const DEFAULT_BBOX: Bbox = parseBbox(process.env.EXPO_PUBLIC_MAP_DEFAULT_BBOX) ?? FALLBACK_BBOX;

export const MIN_SPAN_DEG = 0.02;
export const MAX_SPAN_DEG = 1.4;

export function bboxParam(b: Bbox): string {
  const r = (x: number) => Math.round(x * 10000) / 10000;
  return `${r(b.w)},${r(b.s)},${r(b.e)},${r(b.n)}`;
}

/** Mức thu phóng kiểu web Mercator ước theo độ rộng khung nhìn (máy chủ trả cụm khi zoom < 12). */
export function zoomOf(b: Bbox): number {
  const span = Math.max(b.e - b.w, 1e-6);
  return Math.max(0, Math.min(20, Math.round(Math.log2(360 / span))));
}

/** Thu (factor < 1) hoặc phóng (factor > 1) quanh tâm khung nhìn, giữ trong giới hạn. */
export function zoomBbox(b: Bbox, factor: number): Bbox {
  const cx = (b.w + b.e) / 2;
  const cy = (b.s + b.n) / 2;
  const span = Math.min(MAX_SPAN_DEG, Math.max(MIN_SPAN_DEG, (b.e - b.w) * factor));
  const ratio = (b.n - b.s) / (b.e - b.w);
  const half = span / 2;
  return { w: cx - half, e: cx + half, s: cy - half * ratio, n: cy + half * ratio };
}

/** Dời tâm khung nhìn về một điểm (khi chọn ghim). */
export function centerOn(b: Bbox, lon: number, lat: number): Bbox {
  const hw = (b.e - b.w) / 2;
  const hh = (b.n - b.s) / 2;
  return { w: lon - hw, e: lon + hw, s: lat - hh, n: lat + hh };
}

/** Toạ độ điểm trong khung vẽ rộng width, cao height. Ngoài khung nhìn trả null. */
export function project(b: Bbox, lon: number, lat: number, width: number, height: number): { x: number; y: number } | null {
  if (lon < b.w || lon > b.e || lat < b.s || lat > b.n) return null;
  return { x: ((lon - b.w) / (b.e - b.w)) * width, y: ((b.n - lat) / (b.n - b.s)) * height };
}

/** Khung nhỏ quanh một ghim để lấy đúng tin của thửa đó qua GET /listings?bbox=. */
export function pinBbox(lon: number, lat: number, radiusDeg = 0.002): string {
  return bboxParam({ w: lon - radiusDeg, e: lon + radiusDeg, s: lat - radiusDeg, n: lat + radiusDeg });
}
