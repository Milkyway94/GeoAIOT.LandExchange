// Route và điều hướng theo docs/07 (mục 2, 3, 5, 6.1). Đường dẫn giao diện tiếng Việt không dấu.

export type OfficerRole = "receiving_officer" | "verification_officer" | "unit_leader" | "system_admin";

export interface ScreenInfo {
  /** Mã màn hình trong docs/07, ví dụ "C-02". */
  code: string;
  title: string;
  artboard: string;
}

export interface CitizenNavItem {
  href: string;
  label: string;
  /** Dùng cho thanh tab dưới trên điện thoại (5 tab, 8.5). */
  mobileLabel?: string;
}

/** Thanh ngang 7 mục của cổng công dân (docs/07 mục 2). */
export const CITIZEN_NAV: readonly CitizenNavItem[] = [
  { href: "/", label: "Trang chủ", mobileLabel: "Trang chủ" },
  { href: "/tra-cuu", label: "Tra cứu", mobileLabel: "Tra cứu" },
  { href: "/ban-do", label: "Bản đồ" },
  { href: "/so-cai", label: "Sổ cái" },
  { href: "/thua-dat-cua-toi", label: "Thửa đất của tôi", mobileLabel: "Thửa đất" },
  // Route /ho-so là đề xuất của tài liệu (docs/07 C-07, task T1.C2); artboard riêng còn CẦN CHỐT: CC-116.
  { href: "/ho-so", label: "Hồ sơ của tôi", mobileLabel: "Hồ sơ" },
  { href: "/huong-dan", label: "Hướng dẫn" },
];

/** Thanh tab dưới 5 tab trên điện thoại: Trang chủ, Tra cứu, Thửa đất, Hồ sơ, Tài khoản (8.5). */
export const CITIZEN_TABS: readonly { href: string; label: string }[] = [
  ...CITIZEN_NAV.filter((n) => n.mobileLabel).map((n) => ({ href: n.href, label: n.mobileLabel as string })),
  { href: "/tai-khoan", label: "Tài khoản" },
];

/** Route cổng công dân yêu cầu phiên đăng nhập (docs/07 mục 5.1, quy tắc chặn). */
export const CITIZEN_PROTECTED_PREFIXES: readonly string[] = [
  "/tong-quan",
  "/thua-dat-cua-toi",
  "/ho-so",
  "/phan-anh",
  "/tai-khoan",
  "/hoan-thien-ho-so",
];

/** Mục điều hướng đang chọn; "/admin" và "/" chỉ khớp chính nó. */
export function isActive(pathname: string, href: string): boolean {
  if (href === "/" || href === "/admin") return pathname === href;
  return pathname === href || pathname.startsWith(`${href}/`);
}

export function isCitizenProtected(pathname: string): boolean {
  return CITIZEN_PROTECTED_PREFIXES.some((p) => pathname === p || pathname.startsWith(`${p}/`));
}

/** Tám màn công khai đã dựng ở T1.10 (docs/07 mục 2). */
export const CITIZEN_PUBLIC_BUILT: Readonly<Record<string, ScreenInfo>> = {
  "tra-cuu": { code: "C-02", title: "Tra cứu bất động sản", artboard: "Search.dc.html" },
  "ban-do": { code: "C-03", title: "Bản đồ đất đai", artboard: "MapSearch.dc.html" },
  tin: { code: "C-04", title: "Chi tiết thửa đất và tin rao bán", artboard: "PropertyDetail.dc.html" },
  "gia-dat": { code: "C-12", title: "Tra cứu giá đất và quy hoạch", artboard: "LandPriceLookup.dc.html" },
  "huong-dan": { code: "C-13", title: "Hướng dẫn và thủ tục", artboard: "Guide.dc.html" },
  "dieu-khoan": { code: "C-16", title: "Điều khoản và chính sách", artboard: "Legal.dc.html" },
  "tin-tuc": { code: "C-22", title: "Tin tức và thông báo", artboard: "News.dc.html" },
  "so-cai": { code: "C-23", title: "Sổ cái minh bạch", artboard: "—" },
};

/** Màn công khai của cổng công dân chưa dựng — hiển thị trạng thái "chưa dựng". */
export const CITIZEN_PUBLIC_SCREENS: Readonly<Record<string, ScreenInfo>> = {
  "tra-cuu-ma-xac-minh": { code: "C-21", title: "Tra cứu mã xác minh", artboard: "VerifyCode.dc.html" },
};

/** Màn cần đăng nhập của cổng công dân chưa dựng trong khung. */
export const CITIZEN_PRIVATE_SCREENS: Readonly<Record<string, ScreenInfo>> = {
  "tong-quan": { code: "C-07", title: "Bảng điều khiển công dân", artboard: "CitizenDashboard.dc.html" },
  "thua-dat-cua-toi": { code: "C-08", title: "Thửa đất của tôi", artboard: "MyParcels.dc.html" },
  "phan-anh": { code: "C-14", title: "Phản ánh, kiến nghị, khiếu nại", artboard: "Complaints.dc.html" },
  "tai-khoan": { code: "C-15", title: "Tài khoản", artboard: "Account.dc.html" },
  "ho-so/chon-hinh-thuc": {
    code: "C-17",
    title: "Chọn hình thức giao dịch",
    artboard: "TransactionTypeSelect.dc.html",
  },
};

export type AdminIcon =
  | "dashboard"
  | "cases"
  | "verify"
  | "restrict"
  | "parcel"
  | "finance"
  | "users"
  | "reports"
  | "audit"
  | "integrations"
  | "settings";

export interface AdminNavItem extends ScreenInfo {
  href: string;
  /** Nhãn trên thanh dọc theo AdminDashboard.dc.html. */
  label: string;
  icon: AdminIcon;
  /** Vai trò vào được theo docs/07 mục 3 (cột "Vai trò vào được"). */
  roles: readonly OfficerRole[];
}

const ALL_OFFICERS: readonly OfficerRole[] = [
  "receiving_officer",
  "verification_officer",
  "unit_leader",
  "system_admin",
];

/**
 * Thanh dọc cổng quản trị: 11 mục kể cả Cài đặt (docs/07 mục 3, 8.7).
 * Ẩn mục theo vai trò chỉ là thể hiện; quyền thực thi ở backend (8.6 F7).
 */
export const ADMIN_NAV: readonly AdminNavItem[] = [
  { href: "/admin", label: "Tổng quan", icon: "dashboard", code: "A-01", title: "Tổng quan hệ thống", artboard: "AdminDashboard.dc.html", roles: ALL_OFFICERS },
  { href: "/admin/ho-so", label: "Hồ sơ giao dịch", icon: "cases", code: "A-02", title: "Danh sách hồ sơ giao dịch", artboard: "TransactionCases.dc.html", roles: ["receiving_officer", "verification_officer", "unit_leader"] },
  { href: "/admin/xac-thuc", label: "Xác thực pháp lý", icon: "verify", code: "A-04", title: "Xác thực pháp lý", artboard: "OfficerVerify.dc.html", roles: ["verification_officer", "unit_leader"] },
  { href: "/admin/ngan-chan", label: "Ngăn chặn & hạn chế", icon: "restrict", code: "A-05", title: "Ngăn chặn và hạn chế quyền", artboard: "Restrictions.dc.html", roles: ["verification_officer", "unit_leader"] },
  { href: "/admin/thua-dat", label: "Thửa đất & GCN", icon: "parcel", code: "A-06", title: "Quản lý thửa đất và hồ sơ pháp lý", artboard: "LandParcelManagement.dc.html", roles: ["verification_officer", "unit_leader"] },
  { href: "/admin/tai-chinh", label: "Tài chính & đặt cọc", icon: "finance", code: "A-07", title: "Tài chính và đặt cọc", artboard: "Escrow.dc.html", roles: ["verification_officer", "unit_leader"] },
  { href: "/admin/nguoi-dung", label: "Người dùng", icon: "users", code: "A-08", title: "Người dùng và phân quyền", artboard: "UserManagement.dc.html", roles: ["system_admin", "unit_leader"] },
  { href: "/admin/bao-cao", label: "Báo cáo & thống kê", icon: "reports", code: "A-09", title: "Báo cáo và thống kê", artboard: "Reports.dc.html", roles: ALL_OFFICERS },
  { href: "/admin/nhat-ky", label: "Nhật ký kiểm toán", icon: "audit", code: "A-10", title: "Nhật ký kiểm toán và bảo mật", artboard: "AuditLog.dc.html", roles: ["unit_leader", "system_admin"] },
  { href: "/admin/tich-hop", label: "Tích hợp hệ thống", icon: "integrations", code: "A-11", title: "Tích hợp hệ thống", artboard: "Integrations.dc.html", roles: ["system_admin", "unit_leader", "verification_officer"] },
  // verification_officer thêm ở T2.11: hàng đợi lỗi đồng bộ (parcel.sync.resolve, docs/06 mục 2.2 "Phạm vi") chỉ
  // nằm ở A-11 và A-06 dẫn sang đây; bảng route docs/07 chưa liệt kê vai trò này (báo cáo T2.11, cần sửa hợp đồng).
  { href: "/admin/cai-dat", label: "Cài đặt", icon: "settings", code: "A-12", title: "Cài đặt hệ thống", artboard: "Settings.dc.html", roles: ["system_admin"] },
];

/** Màn con A-13..A-22 không chiếm mục trên thanh dọc (docs/07 mục 3). */
export const ADMIN_SUB_SCREENS: readonly (ScreenInfo & { href: string; roles: readonly OfficerRole[] })[] = [
  { href: "/admin/ban-do-dia-chi", code: "A-13", title: "Bản đồ chuyển đổi địa chỉ hành chính", artboard: "AddressMapping.dc.html", roles: ALL_OFFICERS },
  { href: "/admin/nhat-ky-ket-noi", code: "A-14", title: "Nhật ký gọi kết nối", artboard: "ApiCallLog.dc.html", roles: ["unit_leader", "system_admin"] },
  { href: "/admin/bieu-mau", code: "A-15", title: "Biểu mẫu và mẫu thông báo", artboard: "FormTemplates.dc.html", roles: ALL_OFFICERS },
  { href: "/admin/phien-dang-nhap", code: "A-16", title: "Phiên và thiết bị của cán bộ", artboard: "OfficerSessions.dc.html", roles: ALL_OFFICERS },
  { href: "/admin/yeu-cau-du-lieu", code: "A-17", title: "Yêu cầu của chủ thể dữ liệu", artboard: "DataSubjectRequests.dc.html", roles: ["verification_officer", "unit_leader", "system_admin"] },
  { href: "/admin/thoi-han-luu-tru", code: "A-18", title: "Thời hạn lưu trữ dữ liệu", artboard: "RetentionPolicy.dc.html", roles: ["verification_officer", "unit_leader", "system_admin"] },
  { href: "/admin/chat-luong-du-lieu", code: "A-19", title: "Chất lượng dữ liệu địa chính", artboard: "DataQuality.dc.html", roles: ALL_OFFICERS },
  { href: "/admin/bao-cao-dinh-ky", code: "A-20", title: "Báo cáo định kỳ theo biểu mẫu", artboard: "PeriodicReports.dc.html", roles: ALL_OFFICERS },
  { href: "/admin/tin-tuc", code: "A-21", title: "Quản lý tin tức và thông báo", artboard: "NewsAdmin.dc.html", roles: ["unit_leader", "system_admin"] },
  // A-22 (docs/07, đề xuất của tài liệu ở T4.C3): không có artboard, không có mục điều hướng, vào từ A-01 và A-03.
  // CẦN CHỐT: CC-236. Vai trò theo complaint.handle (identity V001); system_admin không có (AC-010).
  { href: "/admin/phan-anh", code: "A-22", title: "Xử lý phản ánh, kiến nghị, khiếu nại, tố cáo", artboard: "Chưa có artboard (CC-236)", roles: ["receiving_officer", "verification_officer", "unit_leader"] },
];

export const OFFICER_ROLE_LABEL: Record<OfficerRole, string> = {
  receiving_officer: "Cán bộ tiếp nhận",
  verification_officer: "Cán bộ xác thực",
  unit_leader: "Lãnh đạo đơn vị",
  system_admin: "Quản trị hệ thống",
};

export function canAccess(roles: readonly string[], allowed: readonly OfficerRole[]): boolean {
  return roles.some((r) => (allowed as readonly string[]).includes(r));
}

/**
 * Tìm màn quản trị theo đường dẫn (mục trên thanh dọc hoặc màn con). Đường dẫn con như
 * /admin/ho-so/:case_code hay /admin/xac-thuc/:case_code nhận tiêu đề và vai trò của màn cha.
 */
export function findAdminScreen(pathname: string) {
  const all = [...ADMIN_NAV, ...ADMIN_SUB_SCREENS];
  const exact = all.find((s) => s.href === pathname);
  if (exact) return exact;
  return all
    .filter((s) => s.href !== "/admin" && pathname.startsWith(`${s.href}/`))
    .sort((a, b) => b.href.length - a.href.length)[0];
}
