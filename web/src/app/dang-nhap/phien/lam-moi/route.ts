import { NextResponse, type NextRequest } from "next/server";
import {
  REFRESH_COOKIE,
  REFRESH_MAX_AGE_SECONDS,
  SESSION_COOKIE,
  checkSession,
  nowSeconds,
  readJwtExp,
  safeReturnPath,
} from "@/features/citizen/session/session";
import { isSecureRequest, publicOrigin, publicUrl } from "@/lib/publicOrigin";

/**
 * Làm mới phiên công dân khi access_token (15 phút) hết hạn mà refresh_token (30 ngày) còn: middleware chuyển
 * về đây, route gọi POST /auth/refresh (docs/04 mục 2.3) rồi quay lại trang cũ. Token làm mới dùng một lần;
 * không làm mới được thì xoá phiên và đưa về trang đăng nhập VNeID.
 * API_INTERNAL_URL: địa chỉ gateway nhìn từ máy chủ web (không có tiền tố NEXT_PUBLIC_, không lộ ra trình duyệt).
 * Không đặt thì dùng cùng nguồn công khai với yêu cầu: {origin công khai}/api/v1 (T2.13f: origin lấy từ header
 * gateway chuyển tới, không từ địa chỉ máy chủ Next lắng nghe).
 */
function apiBase(req: NextRequest): string {
  return process.env.API_INTERNAL_URL ?? `${publicOrigin(req)}/api/v1`;
}

function toLogin(req: NextRequest, returnTo: string) {
  const login = publicUrl(req, "/dang-nhap");
  login.searchParams.set("quay_lai", returnTo);
  const res = NextResponse.redirect(login);
  res.cookies.delete(SESSION_COOKIE);
  res.cookies.delete(REFRESH_COOKIE);
  return res;
}

interface RefreshResponse {
  data?: { access_token?: unknown; refresh_token?: unknown };
}

export async function GET(req: NextRequest) {
  const returnTo = safeReturnPath(req.nextUrl.searchParams.get("quay_lai"));
  const refresh = req.cookies.get(REFRESH_COOKIE)?.value;
  if (!refresh) return toLogin(req, returnTo);

  let body: RefreshResponse;
  try {
    const r = await fetch(`${apiBase(req)}/auth/refresh`, {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify({ refresh_token: refresh }),
      cache: "no-store",
    });
    if (!r.ok) return toLogin(req, returnTo);
    body = (await r.json()) as RefreshResponse;
  } catch {
    return toLogin(req, returnTo);
  }

  const access = typeof body.data?.access_token === "string" ? body.data.access_token : "";
  const nextRefresh = typeof body.data?.refresh_token === "string" ? body.data.refresh_token : "";
  const now = nowSeconds();
  if (checkSession(access, now) !== "valid" || nextRefresh === "") return toLogin(req, returnTo);

  const res = NextResponse.redirect(publicUrl(req, returnTo));
  const base = { httpOnly: true, sameSite: "lax" as const, secure: isSecureRequest(req), path: "/" };
  res.cookies.set(SESSION_COOKIE, access, { ...base, maxAge: Math.max((readJwtExp(access) ?? now) - now, 0) });
  res.cookies.set(REFRESH_COOKIE, nextRefresh, { ...base, maxAge: REFRESH_MAX_AGE_SECONDS });
  return res;
}
