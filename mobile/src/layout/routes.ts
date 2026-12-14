// Route của bản điện thoại: cùng route với màn hình máy tính tương ứng (docs/07 mục 4), không có route riêng.
export const ROUTES = {
  home: "/",
  login: "/dang-nhap",
  search: "/tra-cuu",
  map: "/ban-do",
  listing: (id: string) => `/tin/${encodeURIComponent(id)}`,
  dashboard: "/tong-quan",
  myParcels: "/thua-dat-cua-toi",
  submit: "/ho-so/tao",
  caseDetail: (code: string) => `/ho-so/${encodeURIComponent(code)}`,
  payment: (code: string) => `/ho-so/${encodeURIComponent(code)}/thanh-toan`,
  landPrice: "/gia-dat",
  guide: "/huong-dan",
  complaints: "/phan-anh",
  account: "/tai-khoan",
  legal: "/dieu-khoan",
} as const;

export type TabKey = "home" | "search" | "parcels" | "cases" | "account";

export const TABS: readonly { key: TabKey; label: string; href: string }[] = [
  { key: "home", label: "Trang chủ", href: ROUTES.home },
  { key: "search", label: "Tra cứu", href: ROUTES.search },
  { key: "parcels", label: "Thửa đất", href: ROUTES.myParcels },
  { key: "cases", label: "Hồ sơ", href: ROUTES.dashboard },
  { key: "account", label: "Tài khoản", href: ROUTES.account },
];

/**
 * Đích quay lại sau đăng nhập: chỉ nhận route nội bộ của ứng dụng (bắt đầu bằng đúng một "/", không "\\", không
 * trỏ về /dang-nhap), giống luật QT-VR4 của cổng web. Không đạt thì về /tong-quan.
 */
export function safeReturnRoute(value: string | null | undefined): string {
  const fallback = ROUTES.dashboard;
  if (!value || value.length > 512) return fallback;
  if (!value.startsWith("/") || value.startsWith("//") || value.includes("\\")) return fallback;
  if (/[\u0000-\u001f\u007f-\u009f]/.test(value)) return fallback;
  let decoded: string;
  try {
    decoded = decodeURIComponent(value);
  } catch {
    return fallback;
  }
  if (decoded.startsWith("//") || decoded.includes("\\") || /^\/[a-z][a-z0-9+.-]*:/i.test(decoded)) return fallback;
  const lower = decoded.toLowerCase();
  if (lower === ROUTES.login || lower.startsWith(`${ROUTES.login}/`) || lower.startsWith(`${ROUTES.login}?`)) return fallback;
  return value;
}
