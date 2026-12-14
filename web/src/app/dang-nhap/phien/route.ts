import { NextResponse, type NextRequest } from "next/server";
import {
  REFRESH_COOKIE,
  REFRESH_MAX_AGE_SECONDS,
  SESSION_COOKIE,
  checkSession,
  nowSeconds,
  readJwtExp,
} from "@/features/citizen/session/session";
import { isSameOriginRequest, isSecureRequest } from "@/lib/publicOrigin";

/**
 * Phiên công dân phía web (T2.8). Token do realm công dân của Keycloak cấp qua POST /auth/vneid/callback
 * (docs/04 mục 2.1) được giữ trong cookie httpOnly, không ghi vào localStorage.
 *  - GET: trả access_token còn hạn để trang gắn header Authorization (chỉ giữ trong bộ nhớ).
 *  - POST: đặt cookie sau khi đổi mã uỷ quyền thành công.
 *  - DELETE: xoá cookie khi đăng xuất.
 * Chữ ký token không kiểm ở đây: gateway và service kiểm (8.6 F7). Route chỉ đọc `exp`.
 */

const NO_STORE = { "Cache-Control": "no-store" };

function envelope(status: number, code: string, message: string) {
  return NextResponse.json(
    { error: { code, message, request_id: "web-session", occurred_at: new Date().toISOString() } },
    { status, headers: NO_STORE },
  );
}

/**
 * Chặn đặt phiên từ trang khác (login CSRF): chỉ nhận yêu cầu cùng nguồn. So với origin công khai (sau gateway),
 * không so với `req.nextUrl.origin` vì đó là địa chỉ máy chủ Next lắng nghe (T2.13f).
 */
function isSameOrigin(req: NextRequest): boolean {
  return isSameOriginRequest(req);
}

function secure(req: NextRequest): boolean {
  return isSecureRequest(req);
}

export function GET(req: NextRequest) {
  const token = req.cookies.get(SESSION_COOKIE)?.value;
  if (checkSession(token, nowSeconds()) !== "valid" || !token) {
    return envelope(401, "AUTH_REQUIRED", "Chưa đăng nhập hoặc phiên đăng nhập đã hết hạn.");
  }
  const exp = readJwtExp(token) ?? 0;
  return NextResponse.json(
    { data: { access_token: token, expires_at: new Date(exp * 1000).toISOString() } },
    { headers: NO_STORE },
  );
}

interface SessionBody {
  access_token?: unknown;
  refresh_token?: unknown;
}

export async function POST(req: NextRequest) {
  if (!isSameOrigin(req)) return envelope(403, "PERMISSION_DENIED", "Yêu cầu không cùng nguồn.");
  let body: SessionBody;
  try {
    body = (await req.json()) as SessionBody;
  } catch {
    return envelope(400, "VALIDATION_FAILED", "Thân yêu cầu không hợp lệ.");
  }
  const access = typeof body.access_token === "string" ? body.access_token : "";
  const refresh = typeof body.refresh_token === "string" ? body.refresh_token : "";
  const now = nowSeconds();
  if (checkSession(access, now) !== "valid" || refresh === "") {
    return envelope(400, "VALIDATION_FAILED", "Token không hợp lệ hoặc đã hết hạn.");
  }
  const exp = readJwtExp(access) ?? now;
  const res = new NextResponse(null, { status: 204, headers: NO_STORE });
  const base = { httpOnly: true, sameSite: "lax" as const, secure: secure(req), path: "/" };
  res.cookies.set(SESSION_COOKIE, access, { ...base, maxAge: Math.max(exp - now, 0) });
  res.cookies.set(REFRESH_COOKIE, refresh, { ...base, maxAge: REFRESH_MAX_AGE_SECONDS });
  return res;
}

export function DELETE(req: NextRequest) {
  if (!isSameOrigin(req)) return envelope(403, "PERMISSION_DENIED", "Yêu cầu không cùng nguồn.");
  const res = new NextResponse(null, { status: 204, headers: NO_STORE });
  res.cookies.delete(SESSION_COOKIE);
  res.cookies.delete(REFRESH_COOKIE);
  return res;
}
