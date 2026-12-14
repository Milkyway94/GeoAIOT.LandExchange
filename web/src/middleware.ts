import { NextResponse, type NextRequest } from "next/server";
import { REFRESH_COOKIE, SESSION_COOKIE, checkSession, nowSeconds } from "@/features/citizen/session/session";
import { isCitizenProtected } from "@/layout/routes";
import { publicUrl } from "@/lib/publicOrigin";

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
    return NextResponse.redirect(publicUrl(req, "/admin"));
  }

  if (!isAdminPath && isCitizenProtected(pathname)) {
    // Phiên công dân (T2.8): cookie httpOnly do /dang-nhap/phien đặt; chỉ đọc hạn, chữ ký do API kiểm.
    const session = checkSession(req.cookies.get(SESSION_COOKIE)?.value, nowSeconds());
    if (session === "valid") return NextResponse.next();
    // Chuyển hướng dựng trên origin công khai (sau gateway), không trên req.url = địa chỉ Next lắng nghe (T2.13f).
    const target = publicUrl(req, req.cookies.has(REFRESH_COOKIE) ? "/dang-nhap/phien/lam-moi" : "/dang-nhap");
    target.searchParams.set("quay_lai", `${pathname}${search}`);
    return NextResponse.redirect(target);
  }
  return NextResponse.next();
}

export const config = {
  // Bỏ qua tài nguyên tĩnh, tệp service worker của MSW và API.
  matcher: ["/((?!_next/|api/|mockServiceWorker\\.js|favicon\\.ico).*)"],
};
