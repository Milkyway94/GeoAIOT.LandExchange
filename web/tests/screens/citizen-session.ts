import type { Page } from "@playwright/test";

/**
 * Phiên công dân giả lập để qua middleware khi chụp ảnh với MSW: JWT không chữ ký, exp sau một giờ.
 * Middleware chỉ đọc exp; backend thật mới kiểm chữ ký. CẦN CHỐT: T2.1 — tên cookie phiên công dân.
 */
export function mockSessionJwt(ttlSeconds = 3600): string {
  const enc = (o: object) => Buffer.from(JSON.stringify(o)).toString("base64url");
  const exp = Math.floor(Date.now() / 1000) + ttlSeconds;
  return `${enc({ alg: "none", typ: "JWT" })}.${enc({ sub: "gia-lap", identity_provider: "vneid", vneid_level: "level_2", exp })}.gia-lap`;
}

export async function addCitizenSession(page: Page): Promise<void> {
  await page.context().addCookies([
    { name: "san_citizen_session", value: mockSessionJwt(), domain: "localhost", path: "/", httpOnly: true },
  ]);
}
