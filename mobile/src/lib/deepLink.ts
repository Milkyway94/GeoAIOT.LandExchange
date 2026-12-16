// Liên kết sâu của ứng dụng (lược đồ riêng của bản triển khai: EXPO_PUBLIC_APP_SCHEME, khai cùng giá trị ở app.config.ts
// "scheme"). Hai đường vào từ bên ngoài:
// - quay về sau đăng nhập VNeID: <lược đồ>://dang-nhap/xu-ly (docs/04 QT-VR7);
// - quay về sau Cổng thanh toán: tiền tố <lược đồ>://ho-so/ (docs/04 QT-F28, docs/05 mục 5.4).
// Tham số trên địa chỉ quay về không bao giờ là căn cứ đã thu tiền: màn thanh toán đọc lại GET /payment-orders/{id}.

import { LOCALITY } from "./locality";

/** Lược đồ riêng của ứng dụng, trùng app.config.ts "scheme" (cùng biến EXPO_PUBLIC_APP_SCHEME). CẦN CHỐT: CC-228. */
export const APP_SCHEME: string = LOCALITY.appScheme;

/**
 * Tiền tố return_url gửi cho POST /payment-orders/{id}/transactions; phải là một phần tử của
 * Payment:AllowedReturnUrlPrefixes ở transaction-service.
 * CẦN CHỐT: CC-229 — Cổng thanh toán có nhận địa chỉ quay về không phải https:// không (nếu không: App Link/Universal Link).
 */
export const PAYMENT_RETURN_PREFIX = `${APP_SCHEME}://ho-so/`;

/** Đường dẫn (không lược đồ) của redirect_uri VNeID, xem MOBILE_REDIRECT_URI ở lib/env.ts. */
const LOGIN_CALLBACK_PATH = "dang-nhap/xu-ly";

const CASE_CODE_RE = /^[A-Za-z0-9-]{1,64}$/;
const ORDER_ID_RE = /^[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}$/;
const RETURN_URL_MAX = 512;

/** Mã đơn nộp hợp lệ (UUID) lấy từ tham số route ?don=. */
export function isOrderId(value: string | null | undefined): value is string {
  return typeof value === "string" && ORDER_ID_RE.test(value);
}

/** return_url cho lần nộp trực tuyến: quay về đúng màn thanh toán của hồ sơ, kèm mã đơn nộp để đọc lại trạng thái. */
export function paymentReturnUrl(caseCode: string, orderId: string): string {
  const url = `${PAYMENT_RETURN_PREFIX}${encodeURIComponent(caseCode)}/thanh-toan?don=${encodeURIComponent(orderId)}`;
  if (url.length > RETURN_URL_MAX) throw new Error("Địa chỉ quay về quá dài");
  return url;
}

/** Bỏ lược đồ riêng hoặc dấu "/" đầu; đường dẫn từ nơi khác (http, exp...) trả null. */
function stripScheme(path: string): string | null {
  const own = `${APP_SCHEME}://`;
  if (path.startsWith(own)) return path.slice(own.length);
  if (path.startsWith("/") && !path.startsWith("//")) return path.slice(1);
  return null;
}

/** Tách phần đường dẫn và chuỗi truy vấn, bỏ phần sau "#". */
function splitPath(rest: string): { pathname: string; query: string } {
  const noHash = rest.split("#")[0] ?? "";
  const q = noHash.indexOf("?");
  return q < 0 ? { pathname: noHash, query: "" } : { pathname: noHash.slice(0, q), query: noHash.slice(q + 1) };
}

export interface PaymentReturn {
  caseCode: string;
  orderId: string | null;
}

/**
 * Đọc địa chỉ quay về sau Cổng thanh toán. Chỉ lấy mã hồ sơ và mã đơn nộp (để mở lại màn và hỏi máy chủ);
 * mọi tham số khác của Cổng thanh toán bị bỏ. Không khớp mẫu trả null.
 */
export function parsePaymentReturn(path: string): PaymentReturn | null {
  const rest = stripScheme(path);
  if (rest === null || /[\u0000-\u001f\u007f-\u009f\\]/.test(rest)) return null;
  const { pathname, query } = splitPath(rest);
  const m = /^ho-so\/([^/]+)\/thanh-toan\/?$/.exec(pathname);
  if (!m?.[1]) return null;
  let caseCode: string;
  try {
    caseCode = decodeURIComponent(m[1]);
  } catch {
    return null;
  }
  if (!CASE_CODE_RE.test(caseCode)) return null;
  const don = new URLSearchParams(query).get("don");
  return { caseCode, orderId: isOrderId(don) ? don : null };
}

/** Đường dẫn là địa chỉ quay về của VNeID (mang code, state — không đưa vào route). */
export function isLoginCallback(path: string): boolean {
  const rest = stripScheme(path);
  if (rest === null) return false;
  return splitPath(rest).pathname.replace(/\/$/, "") === LOGIN_CALLBACK_PATH;
}

/**
 * Viết lại liên kết sâu trước khi expo-router dựng route (src/app/+native-intent.tsx):
 * - địa chỉ quay về VNeID: phiên trình duyệt đăng nhập (openAuthSessionAsync) đã nhận code, không mở route nào
 *   mang code; mở nguội thì về màn đăng nhập sạch tham số.
 * - địa chỉ quay về sau thanh toán: dựng lại route nội bộ chỉ với mã hồ sơ và mã đơn nộp.
 * - còn lại: giữ nguyên.
 */
export function rewriteIncomingPath(path: string, initial: boolean): string | null {
  if (isLoginCallback(path)) return initial ? "/dang-nhap" : null;
  if (stripScheme(path)?.startsWith("ho-so/")) {
    const p = parsePaymentReturn(path);
    if (p) return `/ho-so/${encodeURIComponent(p.caseCode)}/thanh-toan${p.orderId ? `?don=${p.orderId}` : ""}`;
  }
  return path;
}
