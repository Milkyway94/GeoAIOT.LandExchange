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

/** Chỉ nhận đường dẫn nội bộ để tránh chuyển hướng mở (open redirect). */
export function safeReturnPath(value: string | null | undefined): string {
  if (!value || !value.startsWith("/") || value.startsWith("//") || value.startsWith("/\\")) {
    return DEFAULT_RETURN_PATH;
  }
  return value;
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
