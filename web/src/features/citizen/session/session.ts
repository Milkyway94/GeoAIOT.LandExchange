// Phiên công dân phía web (docs/04 mục 2.1, 2.3). Hàm thuần, chạy được ở middleware (Edge), route handler và trình duyệt.
// Token do realm công dân của Keycloak cấp; chữ ký kiểm ở gateway và service (8.6 F7), web chỉ đọc hạn `exp`
// để quyết định chuyển hướng, không dùng nội dung token để cấp quyền.

// CẦN CHỐT: T2.1 — tên cookie phiên công dân. Giữ tên đã dùng từ khung T1.5.
export const SESSION_COOKIE = "san_citizen_session";
export const REFRESH_COOKIE = "san_citizen_refresh";

/** Thời hạn refresh_token của realm công dân: 30 ngày (docs/04 mục 2.3). Cookie không sống lâu hơn token. */
export const REFRESH_MAX_AGE_SECONDS = 30 * 24 * 60 * 60;

/** Đường mặc định sau khi đăng nhập. */
export const DEFAULT_RETURN_PATH = "/tong-quan";

/** Độ dài tối đa của đích quay lại (docs/04 QT-VR4). */
export const MAX_RETURN_PATH_LENGTH = 512;

/** Route đăng nhập và các route con: không làm đích quay lại để tránh vòng lặp (QT-VR4). */
const LOGIN_ROUTE = "/dang-nhap";

/** Origin giả dùng khi kiểm ở nơi không có window (middleware, route handler): chỉ để so cùng origin. */
const CHECK_ORIGIN = "http://cong-cong-dan.invalid";

// Ký tự điều khiển C0, DEL và C1 (U+0000–U+001F, U+007F–U+009F).
// eslint-disable-next-line no-control-regex
const CONTROL_CHARS = /[\u0000-\u001f\u007f-\u009f]/;

/** Số lớp mã hoá phần trăm tối đa được giải; còn mã hoá sau từng ấy lớp thì coi là không hợp lệ. */
const MAX_DECODE_ROUNDS = 4;

/** Giải mã phần trăm lặp đến khi ổn định (`%252F` → `%2F` → `/`). Lỗi giải mã hoặc quá số lớp thì trả null. */
function decodeFully(value: string): string | null {
  let current = value;
  for (let i = 0; i < MAX_DECODE_ROUNDS; i += 1) {
    let next: string;
    try {
      next = decodeURIComponent(current);
    } catch {
      return null;
    }
    if (next === current) return current;
    current = next;
  }
  return null;
}

function isLoginRoute(decodedPathname: string): boolean {
  const p = decodedPathname.toLowerCase();
  return p === LOGIN_ROUTE || p.startsWith(`${LOGIN_ROUTE}/`);
}

/** Luật hình thức QT-VR4 trên một chuỗi đường dẫn: đúng một `/` đầu, không `\`, không ký tự điều khiển. */
function passesShapeRules(path: string): boolean {
  if (!path.startsWith("/") || path.startsWith("//")) return false;
  return !path.includes("\\") && !CONTROL_CHARS.test(path);
}

/** Phân tích `path` theo `base`; chỉ nhận khi vẫn cùng origin. */
function parseSameOrigin(path: string, base: URL): URL | null {
  try {
    const url = new URL(path, base);
    return url.origin === base.origin ? url : null;
  } catch {
    return null;
  }
}

/**
 * Kiểm đích quay lại, chống chuyển hướng mở (docs/04 QT-VR4): chỉ nhận đường dẫn nội bộ của cổng công dân — bắt đầu
 * bằng đúng một `/`, không có `\`, không có ký tự điều khiển, không lược đồ hay máy chủ, phân tích bằng
 * `new URL(path, origin)` vẫn cùng origin, dài tối đa 512 ký tự, không trỏ tới `/dang-nhap` và route con. Không đạt
 * thì trả `/tong-quan`. Gọi cả lúc lưu (trang `/dang-nhap`) lẫn lúc dùng (`/dang-nhap/xu-ly`).
 *
 * G-VR4-DOTSEG (T2.13f): luật được kiểm lại trên đường dẫn **đã chuẩn hoá** (dot-segment `/./`, `/../` đã gộp) và
 * trên bản **giải mã phần trăm nhiều lớp** của nó (`%2F`, `%252F`, `%2e`), rồi trả về đường dẫn đã chuẩn hoá
 * (`pathname + search + hash`) thay vì chuỗi gốc — nên không còn đích nào bắt đầu bằng `//` sau chuẩn hoá.
 */
export function safeReturnPath(value: string | null | undefined, origin: string = CHECK_ORIGIN): string {
  if (!value || value.length > MAX_RETURN_PATH_LENGTH) return DEFAULT_RETURN_PATH;
  if (!passesShapeRules(value)) return DEFAULT_RETURN_PATH;
  let base: URL;
  try {
    base = new URL(origin);
  } catch {
    return DEFAULT_RETURN_PATH;
  }
  const url = parseSameOrigin(value, base);
  if (!url) return DEFAULT_RETURN_PATH;
  const normalized = `${url.pathname}${url.search}${url.hash}`;
  if (normalized.length > MAX_RETURN_PATH_LENGTH || !passesShapeRules(url.pathname)) return DEFAULT_RETURN_PATH;
  // Giải mã nhiều lớp rồi chuẩn hoá lại: bản giải mã cũng phải qua đủ luật (chặn `/%2F%2Fevil`, `/%2e%2e//evil`...).
  const decoded = decodeFully(url.pathname);
  if (decoded === null || !passesShapeRules(decoded)) return DEFAULT_RETURN_PATH;
  const reparsed = parseSameOrigin(decoded, base);
  if (!reparsed || !passesShapeRules(reparsed.pathname)) return DEFAULT_RETURN_PATH;
  if (isLoginRoute(decoded) || isLoginRoute(reparsed.pathname)) return DEFAULT_RETURN_PATH;
  return normalized;
}

function base64UrlDecode(part: string): string | null {
  try {
    const b64 = part.replace(/-/g, "+").replace(/_/g, "/");
    const padded = b64 + "=".repeat((4 - (b64.length % 4)) % 4);
    return atob(padded);
  } catch {
    return null;
  }
}

/** Đọc `exp` (giây) của JWT; không phải JWT hoặc thiếu `exp` thì trả null. Không kiểm chữ ký. */
export function readJwtExp(token: string | null | undefined): number | null {
  if (!token) return null;
  const parts = token.split(".");
  if (parts.length !== 3 || !parts[1]) return null;
  const json = base64UrlDecode(parts[1]);
  if (json === null) return null;
  try {
    const payload: unknown = JSON.parse(json);
    if (typeof payload !== "object" || payload === null) return null;
    const exp = (payload as { exp?: unknown }).exp;
    return typeof exp === "number" && Number.isFinite(exp) ? exp : null;
  } catch {
    return null;
  }
}

export type SessionCheck = "valid" | "expired" | "missing";

/** Phân loại cookie phiên: không có hoặc không đọc được hạn thì coi như chưa đăng nhập. */
export function checkSession(token: string | null | undefined, nowSeconds: number): SessionCheck {
  const exp = readJwtExp(token);
  if (exp === null) return "missing";
  return exp > nowSeconds ? "valid" : "expired";
}

export function nowSeconds(): number {
  return Math.floor(Date.now() / 1000);
}
