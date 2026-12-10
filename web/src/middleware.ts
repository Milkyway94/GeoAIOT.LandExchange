import { NextResponse, type NextRequest } from "next/server";
import { isCitizenProtected } from "@/layout/routes";

// CẦN CHỐT: T2.1 — tên cookie phiên công dân do lớp xác thực (Keycloak realm công dân qua gateway) đặt.
const CITIZEN_SESSION_COOKIE = "san_citizen_session";

const PORTAL = process.env.NEXT_PUBLIC_PORTAL ?? "";

/**
 * 1. Tách hai đơn vị triển khai: admin-web chỉ phục vụ /admin, citizen-web không phục vụ /admin.
 * 2. Quy tắc chặn cổng công dân (docs/07 mục 5.1): route cần phiên mà chưa đăng nhập thì chuyển
 *    sang /dang-nhap kèm tham số quay lại. Kiểm quyền thật nằm ở API (8.6 F7).
 *    Phạm vi cổng quản trị (2FA, dải IP) do gateway và Keycloak thực thi, không ở đây.
 */
export function middleware(req: NextRequest) {
  const { pathname, search } = req.nextUrl;
  const isAdminPath = pathname === "/admin" || pathname.startsWith("/admin/");

  if (PORTAL === "citizen" && isAdminPath) {
    return new NextResponse(null, { status: 404 });
  }
  if (PORTAL === "admin" && !isAdminPath) {
    return NextResponse.redirect(new URL("/admin", req.url));
  }

  if (!isAdminPath && isCitizenProtected(pathname) && !req.cookies.has(CITIZEN_SESSION_COOKIE)) {
    const login = new URL("/dang-nhap", req.url);
    login.searchParams.set("quay_lai", `${pathname}${search}`);
    return NextResponse.redirect(login);
  }
  return NextResponse.next();
}

export const config = {
  // Bỏ qua tài nguyên tĩnh, tệp service worker của MSW và API.
  matcher: ["/((?!_next/|api/|mockServiceWorker\\.js|favicon\\.ico).*)"],
};
